using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Magnifier.Lens;
using Serilog;

namespace Magnifier.Platform.Mac;

/// <summary>
/// Drives the lens on macOS: a main-queue timer reads the pointer, decides what is under it and repositions the
/// lens. Following the pointer only moves the source rectangle over the newest frame, so tracking never waits for
/// capture. Lifecycle changes run on the thread pool under <see cref="_gate"/>; everything in Tick is main thread.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class MacLensPlatform : ILensPlatform, IDisposable
{
	private const ulong TickNanoseconds = 8_000_000;
	private const ulong TickLeewayNanoseconds = 1_000_000;

	private static readonly TimeSpan IdleRefresh = TimeSpan.FromMilliseconds(100);
	private static readonly TimeSpan ExitCheckInterval = TimeSpan.FromSeconds(1);
	private static readonly TimeSpan SwitchRetryDelay = TimeSpan.FromSeconds(2);

	// Long enough to ignore a popup or tooltip the pointer only brushes, each of which would otherwise cost a restart.
	private static readonly TimeSpan SwitchSettleDelay = TimeSpan.FromMilliseconds(200);
	private static volatile MacLensPlatform? _ticking;

	private readonly ILogger _logger;
	private readonly SemaphoreSlim _gate = new(1, 1);
	private readonly Stopwatch _clock = Stopwatch.StartNew();

	private volatile bool _active;
	private volatile WindowCapture? _capture;
	private volatile bool _switching;
	private volatile LensOptions? _pendingOptions;
	private volatile bool _forgetPicked;
	private PickedWindow? _picked;
	private uint _pinnedWindow;
	private TargetApplications? _targets;
	private LensOptions? _options;
	private LensWindow? _lens;
	private nint _timer;

	private WindowCapture? _shownCapture;
	private LensPoint _lastPointer;
	private TimeSpan _lastRefresh;
	private TimeSpan _lastExitCheck;
	private uint _hitWindow;
	private bool _hitIsTarget;
	private uint _failedWindow;
	private TimeSpan _failedAt;
	private uint _switchCandidate;
	private TimeSpan _switchCandidateSince;

	public MacLensPlatform(ILogger logger)
	{
		_logger = logger.ForContext<MacLensPlatform>();
	}

	public bool IsActive => _active || _pendingOptions is not null;

	public async Task<LensStartResult> StartAsync(string target, LensOptions options, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken);
		try
		{
			await StopCoreAsync();

			var targets = TargetApplications.Find(target);
			if (targets.ProcessIds.Count == 0)
			{
				targets.Dispose();
				return LensStartResult.TargetNotRunning;
			}

			try
			{
				return await StartCoreAsync(targets, options, cancellationToken);
			}
			finally
			{
				// Only following an application's windows needs them after this point.
				if (!ReferenceEquals(_targets, targets))
				{
					targets.Dispose();
				}
			}
		}
		finally
		{
			_gate.Release();
		}
	}

	public async Task StopAsync()
	{
		await _gate.WaitAsync();
		try
		{
			await StopCoreAsync();
		}
		finally
		{
			_gate.Release();
		}
	}

	public void Dispose()
	{
		ForgetPicked();
		_gate.Dispose();
	}

	private async Task<LensStartResult> StartCoreAsync(TargetApplications targets, LensOptions options, CancellationToken cancellationToken)
	{
		await MacMainThread.EnsureStartedAsync().WaitAsync(cancellationToken);

		// With the grant the lens can follow every window of the application straight away. Without it the plugin
		// never asks for it: the picker gets to one window with the user's explicit choice instead.
		if (!NativeApi.CGPreflightScreenCaptureAccess())
		{
			return await StartWithPickerAsync(targets, options);
		}

		var (windows, error) = await ShareableWindows.GetAsync();
		if (windows is null)
		{
			return error is { IsPermissionDenied: true } ? await StartWithPickerAsync(targets, options) : FailureFrom(error);
		}

		using (windows)
		{
			var candidates = windows.Windows
				.Where(window => targets.ProcessIds.Contains(window.OwnerPid) && window.Layer == WindowServer.NormalLayer)
				.ToList();
			if (candidates.Count == 0)
			{
				return LensStartResult.NoVisibleWindow;
			}

			cancellationToken.ThrowIfCancellationRequested();

			// Fails now, while the press can still report it, instead of when the pointer first enters the window.
			var (first, scale) = await MacMainThread.InvokeAsync(() => (ChooseInitialWindow(candidates), BackingScale()));
			var (capture, captureError) = await WindowCapture.StartAsync(first, scale, _logger);
			if (capture is null)
			{
				return captureError is { IsPermissionDenied: true } ? await StartWithPickerAsync(targets, options) : FailureFrom(captureError);
			}

			_capture = capture;
		}

		_targets = targets;
		await BeginLensAsync(options, 0);
		return LensStartResult.Started;
	}

	private async Task BeginLensAsync(LensOptions options, uint pinnedWindow)
	{
		_options = options;
		_pinnedWindow = pinnedWindow;
		await MacMainThread.InvokeAsync(() =>
		{
			_lens = new LensWindow(options);
			_shownCapture = null;
			_hitWindow = 0;
			_hitIsTarget = false;
			_failedWindow = 0;
			_lastRefresh = TimeSpan.Zero;
			_lastExitCheck = _clock.Elapsed;
			StartTimer();
		});

		_active = true;
	}

	/// <summary>
	/// Reuses the window already chosen in this process when it is still there, so later presses toggle straight
	/// away. Otherwise opens the picker and returns without waiting: the choice can take longer than the host lets
	/// an invocation run, so the lens starts from the picker's callback instead.
	/// </summary>
	private async Task<LensStartResult> StartWithPickerAsync(TargetApplications targets, LensOptions options)
	{
		if (!ContentPicker.IsAvailable)
		{
			// Before macOS 14 there is no picker, and the grant is the only way in.
			await MacMainThread.InvokeAsync(() => NativeApi.CGRequestScreenCaptureAccess());
			_logger.Warning("Screen Recording has not been granted, and this macOS version has no window picker.");
			return LensStartResult.PermissionDenied;
		}

		if (_picked is { } picked && targets.ProcessIds.Contains(picked.OwnerPid))
		{
			if (await StartPickedAsync(picked, options))
			{
				return LensStartResult.Started;
			}

			ForgetPicked();
		}

		_pendingOptions = options;
		await MacMainThread.InvokeAsync(() => ContentPicker.Present(
			filter => _ = HandlePickedAsync(filter),
			() =>
			{
				_logger.Information("No window was chosen in the picker.");
				_pendingOptions = null;
			}));
		return LensStartResult.AwaitingSelection;
	}

	private async Task<bool> StartPickedAsync(PickedWindow picked, LensOptions options)
	{
		if (!WindowServer.TryGetInfo(picked.WindowId, out var info))
		{
			return false;
		}

		var scale = await MacMainThread.InvokeAsync(BackingScale);
		var (capture, error) = await WindowCapture.StartAsync(picked.Filter, picked.WindowId, info.Bounds.Width, info.Bounds.Height, scale, _logger);
		if (capture is null)
		{
			_logger.Warning("Could not capture the chosen window: {Code} {Message}", error?.Code, error?.Message);
			return false;
		}

		_capture = capture;
		await BeginLensAsync(options, picked.WindowId);
		return true;
	}

	/// <summary>Runs on the picker's thread, owning the retained filter it is handed.</summary>
	private async Task HandlePickedAsync(nint filter)
	{
		await _gate.WaitAsync();
		try
		{
			// No pending press means the user changed the selection from the menu bar while the lens was on.
			var options = _pendingOptions ?? (_active ? _options : null);
			_pendingOptions = null;
			if (options is null || !ContentPicker.TryResolveWindow(filter, out var windowId, out var ownerPid))
			{
				_logger.Warning("Ignoring a picker selection: {Reason}", options is null ? "the lens is off" : "its window could not be identified");
				Objc.Release(filter);
				return;
			}

			await StopCoreAsync();
			ForgetPicked();
			_picked = new PickedWindow(filter, windowId, ownerPid);
			if (!await StartPickedAsync(_picked, options))
			{
				ForgetPicked();
			}
		}
		catch (Exception ex)
		{
			_logger.Error(ex, "Could not start the lens on the chosen window.");
		}
		finally
		{
			_gate.Release();
		}
	}

	private void ForgetPicked()
	{
		if (_picked is { } picked)
		{
			_picked = null;
			Objc.Release(picked.Filter);
		}
	}

	private LensStartResult FailureFrom(NativeError? error)
	{
		if (error is { IsPermissionDenied: true })
		{
			return LensStartResult.PermissionDenied;
		}

		_logger.Error("Could not start capturing: {Code} {Message}", error?.Code, error?.Message);
		return LensStartResult.Failed;
	}

	/// <summary>The window under the pointer when that is a candidate, otherwise the largest one.</summary>
	private static ShareableWindow ChooseInitialWindow(List<ShareableWindow> candidates)
	{
		using var pool = new AutoreleaseScope();
		WindowServer.PointerLocation(out var location);
		var hit = WindowServer.WindowAt(location, 0);
		foreach (var candidate in candidates)
		{
			if (candidate.Id == hit)
			{
				return candidate;
			}
		}

		return candidates.MaxBy(window => window.Frame.Width * window.Frame.Height);
	}

	/// <summary>A first guess; frames report the real factor, and <see cref="Tick"/> corrects the stream from it.</summary>
	private static double BackingScale()
	{
		using var pool = new AutoreleaseScope();
		var screen = Objc.Send(Objc.Class("NSScreen"), Objc.Sel("mainScreen"));
		return screen == 0 ? 2 : Objc.SendDouble(screen, Objc.Sel("backingScaleFactor"));
	}

	private async Task StopCoreAsync()
	{
		_active = false;
		if (_pendingOptions is not null)
		{
			_pendingOptions = null;
			await MacMainThread.InvokeAsync(ContentPicker.Dismiss);
		}

		if (_forgetPicked)
		{
			_forgetPicked = false;
			ForgetPicked();
		}

		var capture = _capture;
		_capture = null;

		if (_lens is not null || _timer != 0)
		{
			await MacMainThread.InvokeAsync(() =>
			{
				StopTimer();
				_lens?.Dispose();
				_lens = null;
				_shownCapture = null;
			});
		}

		if (capture is not null)
		{
			await capture.StopAsync();
		}

		_targets?.Dispose();
		_targets = null;
		_options = null;
		_pinnedWindow = 0;
	}

	private unsafe void StartTimer()
	{
		_ticking = this;
		_timer = NativeApi.dispatch_source_create(NativeApi.TimerSourceType, 0, 0, NativeApi.MainQueue);
		NativeApi.dispatch_source_set_timer(_timer, 0, TickNanoseconds, TickLeewayNanoseconds);
		NativeApi.dispatch_source_set_event_handler_f(_timer, (nint)(delegate* unmanaged<nint, void>)&OnTimer);
		NativeApi.dispatch_resume(_timer);
	}

	private void StopTimer()
	{
		if (_timer == 0)
		{
			return;
		}

		_ticking = null;
		NativeApi.dispatch_source_cancel(_timer);
		NativeApi.dispatch_release(_timer);
		_timer = 0;
	}

	[UnmanagedCallersOnly]
	private static void OnTimer(nint context)
	{
		var platform = _ticking;
		if (platform is null)
		{
			return;
		}

		try
		{
			using var pool = new AutoreleaseScope();
			platform.Tick();
		}
		catch (Exception ex)
		{
			// Nothing above a native callback can catch this, and letting it escape ends the process.
			platform._logger.Error(ex, "The lens could not update.");
		}
	}

	private void Tick()
	{
		var lens = _lens;
		if (lens is null)
		{
			return;
		}

		var now = _clock.Elapsed;
		if (now - _lastExitCheck >= ExitCheckInterval)
		{
			_lastExitCheck = now;
			if (_targets is { AnyRunning: false })
			{
				_logger.Information("The target application quit, stopping the lens.");
				EndFromTick(lens);
				return;
			}
		}

		var capture = _capture;
		if (capture is { StoppedByItself: true, StoppedByUser: true })
		{
			// The system's own control has to win: capturing again here would undo what the user just asked for.
			_logger.Information("The capture was stopped from the system control, stopping the lens.");
			EndFromTick(lens);
			return;
		}

		if (!ReferenceEquals(capture, _shownCapture))
		{
			// A new stream shows another window, whose content must not appear until its own first frame.
			lens.ClearFrame();
			_shownCapture = capture;
			_lastRefresh = TimeSpan.Zero;
		}

		var frame = capture?.TakeFrame();
		var pointer = WindowServer.PointerLocation(out var cocoaPointer);

		// Nothing moved and nothing new to show: skip the window server queries until the next idle refresh, which
		// is what notices a window moving under a still pointer.
		if (frame is null && pointer == _lastPointer && now - _lastRefresh < IdleRefresh)
		{
			return;
		}

		_lastPointer = pointer;
		_lastRefresh = now;
		lens.SetFrame(frame);

		if (capture is { StoppedByItself: true })
		{
			if (_pinnedWindow != 0)
			{
				// The chosen window is gone, and only the picker can reach another one.
				_logger.Information("The chosen window closed, stopping the lens.");
				_forgetPicked = true;
				EndFromTick(lens);
				return;
			}

			RequestSwitch(0);
		}

		var hit = WindowServer.WindowAt(cocoaPointer, lens.IsVisible ? lens.Number : 0);
		if (hit != _hitWindow)
		{
			_hitWindow = hit;
			_hitIsTarget = _pinnedWindow != 0
				? hit == _pinnedWindow
				: WindowServer.TryGetInfo(hit, out var hitInfo)
					&& hitInfo.Layer == WindowServer.NormalLayer
					&& _targets is not null
					&& _targets.ProcessIds.Contains(hitInfo.OwnerPid);
		}

		if (!_hitIsTarget)
		{
			lens.Hide();
			return;
		}

		if (capture is null || capture.WindowId != hit)
		{
			lens.Hide();
			if (hit != _switchCandidate)
			{
				_switchCandidate = hit;
				_switchCandidateSince = now;
			}

			if (now - _switchCandidateSince >= SwitchSettleDelay)
			{
				RequestSwitch(hit);
			}

			return;
		}

		if (!lens.HasFrame || !WindowServer.TryGetInfo(hit, out var info) || _options is not { } options)
		{
			lens.Hide();
			return;
		}

		if (frame is not null)
		{
			capture.SyncSize(info.Bounds.Width, info.Bounds.Height, frame.Metrics.ScaleFactor);
		}

		lens.Show(LensGeometry.Compute(pointer, info.Bounds, options.EffectiveWidth, options.EffectiveHeight, options.Zoom));
	}

	private void EndFromTick(LensWindow lens)
	{
		StopTimer();
		lens.Hide();
		_active = false;
		_ = StopAsync();
	}

	private void RequestSwitch(uint windowId)
	{
		if (_switching || (windowId == _failedWindow && windowId != 0 && _clock.Elapsed - _failedAt < SwitchRetryDelay))
		{
			return;
		}

		_switching = true;
		_ = SwitchAsync(windowId);
	}

	/// <summary>Moves the one stream to another window; zero just ends a stream the system already stopped.</summary>
	private async Task SwitchAsync(uint windowId)
	{
		await _gate.WaitAsync();
		try
		{
			if (!_active)
			{
				return;
			}

			if (windowId == 0)
			{
				await StopCurrentCaptureAsync();
			}
			else
			{
				await StartWindowAsync(windowId);
			}
		}
		catch (Exception ex)
		{
			_logger.Error(ex, "Could not switch the capture to window {WindowId}.", windowId);
			MarkFailed(windowId);
		}
		finally
		{
			_switching = false;
			_gate.Release();
		}
	}

	private async Task StopCurrentCaptureAsync()
	{
		var current = _capture;
		_capture = null;
		if (current is not null)
		{
			await current.StopAsync();
		}
	}

	private async Task StartWindowAsync(uint windowId)
	{
		var (windows, error) = await ShareableWindows.GetAsync();
		if (windows is null)
		{
			_logger.Warning("Could not list windows: {Code} {Message}", error?.Code, error?.Message);
			MarkFailed(windowId);
			return;
		}

		using (windows)
		{
			foreach (var window in windows.Windows)
			{
				if (window.Id != windowId)
				{
					continue;
				}

				// Only now, once the new window is known to exist, is giving up the current stream worthwhile.
				await StopCurrentCaptureAsync();
				var scale = await MacMainThread.InvokeAsync(BackingScale);
				var (capture, captureError) = await WindowCapture.StartAsync(window, scale, _logger);
				if (capture is null)
				{
					_logger.Warning("Could not capture window {WindowId}: {Code} {Message}", windowId, captureError?.Code, captureError?.Message);
					MarkFailed(windowId);
				}

				_capture = capture;
				return;
			}
		}

		MarkFailed(windowId);
	}

	private void MarkFailed(uint windowId)
		=> MacMainThread.Post(() =>
		{
			_failedWindow = windowId;
			_failedAt = _clock.Elapsed;
		});
}

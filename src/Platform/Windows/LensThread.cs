using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Magnifier.Lens;
using Serilog;

namespace Magnifier.Platform.Windows;

/// <summary>
/// One running lens: its own thread owns the click-through window and the DWM thumbnail, and follows the pointer
/// once per composition. A thumbnail has the compositor draw the source window directly, so nothing is copied, no
/// permission is involved, and there is no capture border. Everything but the constructor and
/// <see cref="RequestStop"/> runs on that thread.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class LensThread
{
	private const string ClassName = "MagnifierLens";
	private const int CornerDiameter = 32;
	private const uint BackgroundColor = 0x00211F1F; // 0x00BBGGRR

	private static readonly TimeSpan IdleRefresh = TimeSpan.FromMilliseconds(100);
	private static readonly TimeSpan ExitCheckInterval = TimeSpan.FromSeconds(1);
	private static readonly Lazy<nint> WindowClassClaim = new(RegisterWindowClass);

	private readonly TargetProcesses _targets;
	private readonly LensOptions _options;
	private readonly ILogger _logger;
	private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

	private volatile bool _stopRequested;
	private volatile bool _running;
	private nint _lens;
	private nint _thumbnail;
	private nint _source;
	private bool _visible;
	private POINT _lastPointer;
	private TimeSpan _lastRefresh;
	private TimeSpan _lastExitCheck;
	private nint _hitWindow;
	private bool _hitIsTarget;
	private LensRect _lastFrame;

	public LensThread(TargetProcesses targets, LensOptions options, ILogger logger)
	{
		_targets = targets;
		_options = options;
		_logger = logger;
	}

	/// <summary>True until the lens ends, including when the target application has quit by itself.</summary>
	public bool IsRunning => _running;

	/// <summary>Completes with whether the window could be created.</summary>
	public Task<bool> Ready => _ready.Task;

	public Task Finished => _finished.Task;

	public void Start()
	{
		_running = true;
		var thread = new Thread(Run) { IsBackground = true, Name = "Magnifier lens" };
		thread.Start();
	}

	public void RequestStop() => _stopRequested = true;

	private static nint RegisterWindowClass()
	{
		var windowClass = new WNDCLASSEXW
		{
			Size = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
			WindowProcedure = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW"),
			Instance = Win32.GetModuleHandleW(null),
			Background = Win32.CreateSolidBrush(BackgroundColor),
			ClassName = Marshal.StringToHGlobalUni(ClassName),
		};

		if (Win32.RegisterClassExW(ref windowClass) == 0 && (uint)Marshal.GetLastPInvokeError() != Win32.ErrorClassAlreadyExists)
		{
			throw new InvalidOperationException($"Could not register the lens window class: {Marshal.GetLastPInvokeError()}");
		}

		return windowClass.Instance;
	}

	private void Run()
	{
		try
		{
			// Per thread, so nothing else in the process changes: coordinates here are physical pixels on every monitor.
			Win32.SetThreadDpiAwarenessContext(Win32.PerMonitorAwareV2);
			_lens = CreateLensWindow();
			_ready.TrySetResult(_lens != 0);

			while (_lens != 0 && !_stopRequested)
			{
				PumpMessages();
				if (!Tick())
				{
					break;
				}

				// Paces the loop to the compositor. It only fails if composition is unavailable, so never spin on it.
				if (Win32.DwmFlush() < 0)
				{
					Thread.Sleep(8);
				}
			}
		}
		catch (Exception ex)
		{
			// Nothing above this thread can catch it, and letting it escape ends the process.
			_logger.Error(ex, "The lens stopped unexpectedly.");
			_ready.TrySetResult(false);
		}
		finally
		{
			try
			{
				ReleaseThumbnail();
				if (_lens != 0)
				{
					Win32.DestroyWindow(_lens);
				}

				_targets.Dispose();
			}
			catch (Exception ex)
			{
				_logger.Error(ex, "Could not release the lens.");
			}

			_running = false;
			_finished.TrySetResult();
		}
	}

	private nint CreateLensWindow()
	{
		var instance = WindowClassClaim.Value;
		var window = Win32.CreateWindowExW(
			Win32.WsExLayered | Win32.WsExTransparent | Win32.WsExNoActivate | Win32.WsExTopmost | Win32.WsExToolWindow,
			ClassName,
			"Magnifier",
			Win32.WsPopup,
			0,
			0,
			(int)_options.EffectiveWidth,
			(int)_options.EffectiveHeight,
			0,
			0,
			instance,
			0);

		if (window == 0)
		{
			_logger.Error("Could not create the lens window: {Error}", Marshal.GetLastPInvokeError());
			return 0;
		}

		// A layered window shows nothing until told how; together with transparent it is what lets clicks through.
		Win32.SetLayeredWindowAttributes(window, 0, 255, Win32.LayeredAlpha);
		return window;
	}

	private static void PumpMessages()
	{
		while (Win32.PeekMessageW(out var message, 0, 0, 0, Win32.PeekRemove))
		{
			Win32.DispatchMessageW(ref message);
		}
	}

	/// <summary>Returns false when the lens should end.</summary>
	private bool Tick()
	{
		var now = _clock.Elapsed;
		if (now - _lastExitCheck >= ExitCheckInterval)
		{
			_lastExitCheck = now;
			if (!_targets.AnyRunning)
			{
				_logger.Information("The target application quit, stopping the lens.");
				return false;
			}
		}

		if (!Win32.GetCursorPos(out var pointer))
		{
			return true;
		}

		// Nothing moved: skip the window queries until the next refresh, which notices a window moving under a still
		// pointer. The compositor keeps the thumbnail's content current by itself.
		if (pointer.X == _lastPointer.X && pointer.Y == _lastPointer.Y && now - _lastRefresh < IdleRefresh)
		{
			return true;
		}

		_lastPointer = pointer;
		_lastRefresh = now;

		var hit = Win32.GetAncestor(Win32.WindowFromPoint(pointer), Win32.AncestorRoot);
		if (hit != _hitWindow && hit != _lens)
		{
			_hitWindow = hit;
			_hitIsTarget = IsTargetWindow(hit);
		}

		if (!_hitIsTarget || !EnsureThumbnail(_hitWindow) || !TryGetSourceOrigin(_hitWindow, out var window))
		{
			Hide();
			return true;
		}

		var scale = MonitorScale(pointer);
		var placement = LensGeometry.AlignToPixels(
			LensGeometry.Compute(new LensPoint(pointer.X, pointer.Y), window, _options.EffectiveWidth * scale, _options.EffectiveHeight * scale, _options.Zoom),
			_options.Zoom);
		Show(placement);
		return true;
	}

	/// <summary>
	/// Ordinary windows only: a menu, tooltip or dialog over the score is not what the thumbnail shows, so the lens
	/// hides for them, just as it does for another application.
	/// </summary>
	private bool IsTargetWindow(nint window)
	{
		if (window == 0
			|| Win32.GetWindow(window, Win32.WindowOwner) != 0
			|| (Win32.GetWindowLongPtr(window, Win32.ExStyleIndex) & (nint)Win32.WsExToolWindow) != 0)
		{
			return false;
		}

		_ = Win32.GetWindowThreadProcessId(window, out var processId);
		return _targets.ProcessIds.Contains(processId);
	}

	private bool EnsureThumbnail(nint source)
	{
		if (_thumbnail != 0 && source == _source)
		{
			return true;
		}

		ReleaseThumbnail();
		var result = Win32.DwmRegisterThumbnail(_lens, source, out _thumbnail);
		if (result < 0)
		{
			_logger.Warning("Could not create a thumbnail of window {Window}: {Result}", source, result);
			_thumbnail = 0;
			return false;
		}

		_source = source;
		return true;
	}

	/// <summary>
	/// Reads the rectangle thumbnail coordinates are relative to. That is the window including its invisible resize
	/// borders or excluding them, depending on the window, so it is told apart by the size the thumbnail reports.
	/// </summary>
	private bool TryGetSourceOrigin(nint source, out LensRect window)
	{
		window = default;
		if (!Win32.GetWindowRect(source, out var rect) || Win32.DwmQueryThumbnailSourceSize(_thumbnail, out var size) < 0)
		{
			return false;
		}

		var hasFrame = Win32.DwmGetWindowAttribute(source, Win32.ExtendedFrameBounds, out var frame, Marshal.SizeOf<RECT>()) >= 0;
		var origin = hasFrame && size.Width == frame.Right - frame.Left && size.Height == frame.Bottom - frame.Top ? frame : rect;
		window = new LensRect(origin.Left, origin.Top, size.Width, size.Height);
		return true;
	}

	private static double MonitorScale(POINT pointer)
	{
		var monitor = Win32.MonitorFromPoint(pointer, Win32.MonitorNearest);
		return Win32.GetDpiForMonitor(monitor, Win32.MonitorEffectiveDpi, out var dpi, out _) >= 0 ? dpi / Win32.DefaultDpi : 1;
	}

	private void Show(LensPlacement placement)
	{
		if (placement.Source.IsEmpty || placement.Destination.IsEmpty)
		{
			Hide();
			return;
		}

		var frame = placement.Frame;
		if (frame.Width != _lastFrame.Width || frame.Height != _lastFrame.Height)
		{
			ApplyShape(frame);
		}

		var properties = new DWM_THUMBNAIL_PROPERTIES
		{
			Flags = Win32.ThumbnailDestination | Win32.ThumbnailSource | Win32.ThumbnailOpacity | Win32.ThumbnailVisible | Win32.ThumbnailClientAreaOnly,
			Destination = ToRect(placement.Destination),
			Source = ToRect(placement.Source),
			Opacity = 255,
			Visible = 1,
			SourceClientAreaOnly = 0,
		};
		if (Win32.DwmUpdateThumbnailProperties(_thumbnail, ref properties) < 0)
		{
			Hide();
			return;
		}

		if (!_visible || frame != _lastFrame)
		{
			Win32.SetWindowPos(_lens, Win32.Topmost, (int)frame.X, (int)frame.Y, (int)frame.Width, (int)frame.Height, Win32.SwpNoActivate | Win32.SwpShowWindow);
			_visible = true;
			_lastFrame = frame;
		}
	}

	private void ApplyShape(LensRect frame)
	{
		var width = (int)frame.Width;
		var height = (int)frame.Height;
		var diameter = _options.Shape == LensShape.Circle ? Math.Min(width, height) : CornerDiameter;

		// The system owns the region once it is set, so it is not ours to delete.
		_ = Win32.SetWindowRgn(_lens, Win32.CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter), true);
	}

	private void Hide()
	{
		if (_visible)
		{
			_visible = false;
			Win32.ShowWindow(_lens, Win32.ShowHide);
		}
	}

	private void ReleaseThumbnail()
	{
		if (_thumbnail != 0)
		{
			_ = Win32.DwmUnregisterThumbnail(_thumbnail);
			_thumbnail = 0;
			_source = 0;
		}
	}

	private static RECT ToRect(LensRect rect) => new()
	{
		Left = (int)rect.X,
		Top = (int)rect.Y,
		Right = (int)rect.Right,
		Bottom = (int)rect.Bottom,
	};
}

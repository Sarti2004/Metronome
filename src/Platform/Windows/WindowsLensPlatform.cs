using System.Runtime.Versioning;
using Magnifier.Lens;
using Serilog;

namespace Magnifier.Platform.Windows;

/// <summary>Starts and stops the lens on Windows. See <see cref="LensThread"/> for the lens itself.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsLensPlatform : ILensPlatform, IDisposable
{
	private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);

	private readonly ILogger _logger;
	private readonly SemaphoreSlim _gate = new(1, 1);
	private volatile LensThread? _lens;

	public WindowsLensPlatform(ILogger logger)
	{
		_logger = logger.ForContext<WindowsLensPlatform>();
	}

	public bool IsActive => _lens is { IsRunning: true };

	public async Task<LensStartResult> StartAsync(string target, LensOptions options, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken);
		try
		{
			await StopCoreAsync();

			var targets = TargetProcesses.Find(target);
			if (targets.ProcessIds.Count == 0)
			{
				targets.Dispose();
				return LensStartResult.TargetNotRunning;
			}

			if (!HasVisibleWindow(targets))
			{
				targets.Dispose();
				return LensStartResult.NoVisibleWindow;
			}

			// The thread owns the targets from here, and releases them however it ends.
			var lens = new LensThread(targets, options, _logger);
			_lens = lens;
			lens.Start();
			if (await lens.Ready)
			{
				return LensStartResult.Started;
			}

			await StopCoreAsync();
			return LensStartResult.Failed;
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

	public void Dispose() => _gate.Dispose();

	private async Task StopCoreAsync()
	{
		var lens = _lens;
		_lens = null;
		if (lens is not null)
		{
			lens.RequestStop();
			try
			{
				await lens.Finished.WaitAsync(StopTimeout);
			}
			catch (TimeoutException)
			{
				// It still cleans up whenever its wait returns, and a press must not hang on it until then.
				_logger.Warning("The lens did not confirm it stopped within {Timeout}.", StopTimeout);
			}
		}
	}

	private static bool HasVisibleWindow(TargetProcesses targets)
	{
		var found = false;
		Win32.EnumWindows(
			(window, context) =>
			{
				if (Win32.IsWindowVisible(window) && !Win32.IsIconic(window))
				{
					_ = Win32.GetWindowThreadProcessId(window, out var processId);
					found = targets.ProcessIds.Contains(processId);
				}

				return !found;
			},
			0);
		return found;
	}
}

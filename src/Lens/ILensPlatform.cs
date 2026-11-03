namespace Magnifier.Lens;

internal enum LensStartResult
{
	Started,

	/// <summary>The user is choosing a window in a system dialog, and the lens starts once they have.</summary>
	AwaitingSelection,
	TargetNotRunning,
	NoVisibleWindow,
	PermissionDenied,
	Unsupported,
	Failed,
}

/// <summary>Finds the target's windows, captures them and draws the click-through lens.</summary>
internal interface ILensPlatform
{
	/// <summary>
	/// True from the moment a start has been accepted, including while the user is still choosing a window. False
	/// once stopped, including when the target application has quit by itself.
	/// </summary>
	bool IsActive { get; }

	Task<LensStartResult> StartAsync(string target, LensOptions options, CancellationToken cancellationToken);

	/// <summary>Hides the lens and releases every capture resource. Safe to call when already stopped.</summary>
	Task StopAsync();
}

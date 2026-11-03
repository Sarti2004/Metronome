namespace Magnifier.Lens;

/// <summary>
/// The plugin's one lens. Invocations dispatch concurrently, so commands are serialized here: two quick presses
/// have to toggle on and then off, not race each other into the platform.
/// </summary>
internal sealed class MagnifierSession(ILensPlatform platform) : IDisposable
{
	private readonly SemaphoreSlim _gate = new(1, 1);
	private string? _target;
	private LensOptions? _options;

	public bool IsActive => platform.IsActive;

	public async Task<LensStartResult> ToggleAsync(string target, LensOptions options, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken);
		try
		{
			if (platform.IsActive)
			{
				await platform.StopAsync();
				return LensStartResult.Started;
			}

			return await StartCoreAsync(target, options, cancellationToken);
		}
		finally
		{
			_gate.Release();
		}
	}

	public async Task<LensStartResult> StartAsync(string target, LensOptions options, CancellationToken cancellationToken)
	{
		await _gate.WaitAsync(cancellationToken);
		try
		{
			// Already showing exactly this: a legitimate no-op, and restarting would make the lens flicker.
			if (platform.IsActive && _target == target && _options == options)
			{
				return LensStartResult.Started;
			}

			return await StartCoreAsync(target, options, cancellationToken);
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
			await platform.StopAsync();
		}
		finally
		{
			_gate.Release();
		}
	}

	public void Dispose() => _gate.Dispose();

	private async Task<LensStartResult> StartCoreAsync(string target, LensOptions options, CancellationToken cancellationToken)
	{
		var result = await platform.StartAsync(target, options, cancellationToken);
		if (result is LensStartResult.Started or LensStartResult.AwaitingSelection)
		{
			_target = target;
			_options = options;
		}

		return result;
	}
}

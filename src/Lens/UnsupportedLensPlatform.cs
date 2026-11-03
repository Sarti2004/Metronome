namespace Magnifier.Lens;

/// <summary>Reports that this operating system has no lens implementation.</summary>
internal sealed class UnsupportedLensPlatform : ILensPlatform
{
	public bool IsActive => false;

	public Task<LensStartResult> StartAsync(string target, LensOptions options, CancellationToken cancellationToken)
		=> Task.FromResult(LensStartResult.Unsupported);

	public Task StopAsync() => Task.CompletedTask;
}

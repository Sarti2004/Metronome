using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;
using Magnifier.Actions;
using Magnifier.Lens;
using Serilog;

namespace Magnifier;

/// <summary>The plugin's one integration. It provides the magnifier's deck actions.</summary>
internal sealed class PluginIntegration : IPluginIntegration
{
	private readonly ILogger _logger;
	private readonly MagnifierSession _session;

	public PluginIntegration(ILogger logger, MagnifierSession session)
	{
		_logger = logger.ForContext<PluginIntegration>();
		_session = session;
		Actions = [new ToggleMagnifierAction(session)];
	}

	public IReadOnlyList<IActionDefinition> Actions { get; }

	public Task InitializeAsync(IIntegrationContext context)
	{
		_logger.Information("Initialized.");
		return Task.CompletedTask;
	}

	/// <summary>Releases the capture when the session ends, so nothing keeps recording while detached.</summary>
	public Task ShutdownAsync() => _session.StopAsync();
}

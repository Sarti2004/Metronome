using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using MacroDeck.Plugin.Hosting.Transport;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;
using MacroDeck.Sdk.Events;
using MacroDeck.Sdk.Ui;
using MacroDeck.Sdk.Widgets;
using MacroDeck.Ui.Model.Resources;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Runtime;
using MacroDeck.Ui.Widgets;
using Metronome.Actions;
using Serilog;

namespace Metronome;

/// <summary>
/// The plugin's one integration. It provides the metronome deck widget; add actions to
/// <see cref="Actions"/>, and opt into a capability by implementing its interface here
/// (<c>IVariableProvider</c>, <c>IEventProvider</c>, <c>IConfigFlowProvider</c>, and so on).
/// </summary>
public sealed class PluginIntegration : IPluginIntegration, IWidgetTypeProvider, IUiProvider, IEventProvider
{
	private const string BackgroundResource = "brushed-metal";

	private static readonly WidgetTypeDescriptor MetronomeType = new(
		"metronome",
		Strings.Widgets.Metronome.Name(),
		Strings.Widgets.Metronome.Description(),
		DefaultData: JsonSerializer.Serialize(new Dictionary<string, string> { [ClickSounds.DataKey] = ClickSounds.Default }),
		DataSchema: ClickSounds.DataSchema,
		HasConfiguration: true,
		Metadata: null);

	private readonly ILogger _logger;
	private readonly ConcurrentDictionary<Guid, int> _tempos = new();
	private readonly Lock _openWidgetsGate = new();
	private readonly Dictionary<Guid, OpenWidget> _openWidgets = [];
	private readonly ClickPlayer _clickPlayer;
	private readonly ImageGenerator _imageGenerator;
	private volatile string? _metronomeTypeId;
	private volatile UiResource? _background;
	private volatile IEventPublisher? _events;

	// Built by DI, so anything the container knows can be taken here: IHttpClientFactory, IOptions<T>,
	// PluginMetadata, IPluginCatalogNotifier.
	public PluginIntegration(ILogger logger, ClickPlayer clickPlayer, ImageGenerator imageGenerator)
	{
		_logger = logger.ForContext<PluginIntegration>();
		_clickPlayer = clickPlayer;
		_imageGenerator = imageGenerator;
		Actions = [new SetTempoAction(this), new StartStopAction(this), new CountDownAction(this)];
	}

	public IReadOnlyList<IActionDefinition> Actions { get; }

	public IReadOnlyList<EventDefinition> EventDefinitions { get; } = [CountDownAction.FinishedEvent];


	public string ProviderName => "Metronome";

	public IReadOnlyList<UiSurfaceDeclaration> Surfaces { get; } =
	[
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Widget, SessionMode = UiSessionModes.Shared },
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Preview, SessionMode = UiSessionModes.Shared },
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Config, SessionMode = UiSessionModes.Exclusive },
		new UiSurfaceDeclaration { Kind = UiSurfaceKinds.Dialog, SessionMode = UiSessionModes.Exclusive },
	];

	/// <summary>
	/// Runs once the session is established, and again after a non-resume reconnect or a configuration
	/// change, so it has to be safe to run repeatedly against an already-initialized process.
	/// </summary>
	public async Task InitializeAsync(IIntegrationContext context)
	{
		_imageGenerator.Attach(context.UiResources);
		_events = context.Events;
		try
		{
			var image = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Assets", "brushed-metal.jpg"));
			_background = await context.UiResources.RegisterAsync(BackgroundResource, image, "image/jpeg", CancellationToken.None);
		}
		catch (Exception ex) when (ex is IOException or UiResourceException or HostInvocationException)
		{
			_logger.Warning(ex, "Could not register the metronome background, widgets render without it.");
		}

		_logger.Information("Initialized.");
	}

	public async Task InitializeAsync(IWidgetTypeProviderContext context, CancellationToken cancellationToken)
	{
		var registration = await context.RegisterWidgetTypeAsync(MetronomeType, cancellationToken);
		_metronomeTypeId = registration.WidgetTypeId;
	}

	public IReadOnlyList<WidgetTypeDescriptor> GetWidgetTypes() => [MetronomeType];

	public Task<IUiSession?> CreateSessionAsync(UiSessionRequest request, CancellationToken cancellationToken)
	{
		var surface = request.Surface;
		if (IsMetronomeConfig(surface))
		{
			surface.Attributes.TryGetValue(UiConfigSurfaceAttributes.WidgetData, out var data);
			var config = MetronomeConfigView.Build(data, _clickPlayer);
			return Task.FromResult<IUiSession?>(new ViewSession(new UiView(surface, config)));
		}

		if (CountDownView.IsFor(surface))
		{
			return Task.FromResult<IUiSession?>(new ViewSession(new UiView(surface, CountDownView.Build(surface))));
		}

		var isMetronome = surface.Kind is UiSurfaceKinds.Widget or UiSurfaceKinds.Preview
			&& surface.Attributes.TryGetValue(UiWidgetSurfaceAttributes.WidgetType, out var type)
			&& type.GetString() == _metronomeTypeId;
		if (!isMetronome)
		{
			return Task.FromResult<IUiSession?>(null);
		}
		
		var widgetId = UiWidgetSurface.WidgetId(surface);
		var sound = ClickSounds.Read(UiWidgetSurface.Data(surface));
		if (surface.Kind != UiSurfaceKinds.Widget)
		{
			var preview = CreateWidget(widgetId, sound);
			var previewRoot = preview.Build(_background, UiWidgetSafeArea.For(surface));
			return Task.FromResult<IUiSession?>(new ViewSession(new UiView(surface, previewRoot), preview));
		}

		var widget = OpenSharedWidget(widgetId, sound, out var lease);
		ViewSession? session = null;
		var countDown = UiEventHandler.On(UiComponentEvents.LongPress, () => _ = OpenCountDownAsync(session?.Origin, widget));
		var root = widget.Build(_background, UiWidgetSafeArea.For(surface), countDown);
		session = new ViewSession(new UiView(surface, root), lease);
		return Task.FromResult<IUiSession?>(session);
	}

	internal void StartCountDown(IReadOnlyList<MetronomeWidget> widgets, int clicks)
		=> _ = PublishWhenCountedDownAsync([.. widgets.Select(widget => widget.CountDownAsync(clicks))]);

	private async Task PublishWhenCountedDownAsync(Task<bool>[] countDowns)
	{
		var finished = await Task.WhenAll(countDowns);
		if (finished.Any(done => done))
		{
			_events?.Publish(CountDownAction.FinishedEvent.Id);
		}
	}

	private async Task OpenCountDownAsync(IUiEventOrigin? origin, MetronomeWidget widget)
	{
		if (origin is null)
		{
			return;
		}

		var result = await origin.ShowModalAsync<string>(CountDownView.Modal(widget.CountDownClicks));
		if (result.Cancelled || !GetOpenWidgets().Contains(widget))
		{
			return;
		}

		var value = double.TryParse(result.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : double.NaN;
		if (CountDownAction.Validate(value, out var clicks) is { } failure)
		{
			await origin.ReportFailureAsync(failure);
			return;
		}

		widget.CountDownClicks = clicks;
		StartCountDown([widget], clicks);
	}

	internal IReadOnlyList<MetronomeWidget> GetOpenWidgets()
	{
		lock (_openWidgetsGate)
		{
			return [.. _openWidgets.Values.Select(open => open.Widget)];
		}
	}

	private MetronomeWidget CreateWidget(Guid? widgetId, string sound)
	{
		var tempo = widgetId is { } id && _tempos.TryGetValue(id, out var saved) ? saved : MetronomeWidget.DefaultTempo;
		return new MetronomeWidget(
			tempo,
			value =>
			{
				if (widgetId is { } key)
				{
					_tempos[key] = value;
				}
			},
			_clickPlayer,
			sound,
			_imageGenerator.GetAsync);
	}

	// muliple widget goes out of sync.
	private MetronomeWidget OpenSharedWidget(Guid? widgetId, string sound, out IDisposable lease)
	{
		var key = widgetId ?? Guid.NewGuid();
		lock (_openWidgetsGate)
		{
			if (!_openWidgets.TryGetValue(key, out var open))
			{
				open = new OpenWidget(CreateWidget(widgetId, sound));
				_openWidgets[key] = open;
			}

			open.Widget.SetSound(sound);
			open.Sessions++;
			lease = new Lease(this, key);
			return open.Widget;
		}
	}

	private void CloseSharedWidget(Guid key)
	{
		MetronomeWidget? closed = null;
		lock (_openWidgetsGate)
		{
			if (_openWidgets.TryGetValue(key, out var open) && --open.Sessions == 0)
			{
				_openWidgets.Remove(key);
				closed = open.Widget;
			}
		}

		closed?.Dispose();
	}

	private bool IsMetronomeConfig(UiSurface surface)
		=> surface.Kind == UiSurfaceKinds.Config
			&& surface.Attributes.TryGetValue(UiConfigSurfaceAttributes.EntryPoint, out var entryPoint)
			&& entryPoint.GetString() == UiConfigEntryPoints.WidgetConfig
			&& surface.Attributes.TryGetValue(UiConfigSurfaceAttributes.WidgetType, out var type)
			&& type.GetString() == _metronomeTypeId;

	public Task ShutdownAsync() => Task.CompletedTask;

	private sealed class OpenWidget(MetronomeWidget widget)
	{
		public MetronomeWidget Widget { get; } = widget;

		public int Sessions { get; set; }
	}

	private sealed class Lease(PluginIntegration owner, Guid key) : IDisposable
	{
		private int _released;

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _released, 1) == 0)
			{
				owner.CloseSharedWidget(key);
			}
		}
	}
}

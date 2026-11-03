using MacroDeck.Localization;
using MacroDeck.Sdk.Actions;
using Magnifier.Lens;

namespace Magnifier.Actions;

internal sealed class ToggleMagnifierAction(MagnifierSession session) : IActionDefinition, IStateProviderActionDefinition
{
	private const string CommandParameter = "command";
	private const string TargetParameter = "target";
	private const string ZoomParameter = "zoom";
	private const string ShapeParameter = "shape";
	private const string WidthParameter = "width";
	private const string HeightParameter = "height";

	private const string Toggle = "toggle";
	private const string Start = "start";
	private const string Stop = "stop";
	private const string RoundedRectangle = "rounded-rectangle";
	private const string Circle = "circle";
	private const string DefaultTarget = "Dorico*";

	private const string OnState = "on";
	private const string OffState = "off";

	private static readonly IReadOnlyList<ActionStateDefinition> States =
	[
		new ActionStateDefinition(OnState, Strings.Actions.ToggleMagnifier.States.On()),
		new ActionStateDefinition(OffState, Strings.Actions.ToggleMagnifier.States.Off()),
	];

	public string Id => "toggle-magnifier";

	public LocalizedText Name => Strings.Actions.ToggleMagnifier.Name();

	public LocalizedText Description => Strings.Actions.ToggleMagnifier.Description();

	public TimeSpan StatePollInterval => TimeSpan.FromSeconds(1);

	public IReadOnlyList<ActionParameter> Parameters { get; } =
	[
		ActionParameter.Choice(CommandParameter,
			[
				new ActionParameterOption { Value = Toggle, Label = Strings.Actions.ToggleMagnifier.Commands.Toggle() },
				new ActionParameterOption { Value = Start, Label = Strings.Actions.ToggleMagnifier.Commands.Start() },
				new ActionParameterOption { Value = Stop, Label = Strings.Actions.ToggleMagnifier.Commands.Stop() },
			],
			label: Strings.Actions.ToggleMagnifier.Command.Label(),
			defaultValue: Toggle,
			required: true),
		ActionParameter.Text(TargetParameter,
			label: Strings.Actions.ToggleMagnifier.Target.Label(),
			description: Strings.Actions.ToggleMagnifier.Target.Description(),
			defaultValue: DefaultTarget,
			required: true),
		ActionParameter.Slider(ZoomParameter,
			LensOptions.MinZoom,
			LensOptions.MaxZoom,
			label: Strings.Actions.ToggleMagnifier.Zoom.Label(),
			defaultValue: LensOptions.DefaultZoom,
			step: 0.25),
		ActionParameter.Choice(ShapeParameter,
			[
				new ActionParameterOption { Value = RoundedRectangle, Label = Strings.Actions.ToggleMagnifier.Shapes.RoundedRectangle() },
				new ActionParameterOption { Value = Circle, Label = Strings.Actions.ToggleMagnifier.Shapes.Circle() },
			],
			label: Strings.Actions.ToggleMagnifier.Shape.Label(),
			defaultValue: RoundedRectangle,
			required: true),
		ActionParameter.Number(WidthParameter,
			label: Strings.Actions.ToggleMagnifier.Width.Label(),
			min: LensOptions.MinSize,
			max: LensOptions.MaxSize,
			step: 10,
			defaultValue: LensOptions.DefaultWidth,
			required: true),
		ActionParameter.Number(HeightParameter,
			label: Strings.Actions.ToggleMagnifier.Height.Label(),
			min: LensOptions.MinSize,
			max: LensOptions.MaxSize,
			step: 10,
			defaultValue: LensOptions.DefaultHeight,
			required: true),
	];

	public IActionExecutor CreateExecutor() => new Executor(session);

	public Task<ActionStateSnapshot?> GetActionStateAsync(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken)
		=> Task.FromResult<ActionStateSnapshot?>(new ActionStateSnapshot(States, session.IsActive ? OnState : OffState));

	private sealed class Executor(MagnifierSession session) : IActionExecutor
	{
		public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			var command = context.Parameters.GetValueOrDefault(CommandParameter) as string ?? Toggle;
			if (command is not (Toggle or Start or Stop))
			{
				return Invalid(Strings.Actions.ToggleMagnifier.Command.Label());
			}

			if (command == Stop)
			{
				await session.StopAsync();
				return ActionResult.Success();
			}

			var target = context.Parameters.GetValueOrDefault(TargetParameter) as string ?? DefaultTarget;
			if (string.IsNullOrWhiteSpace(target))
			{
				return Invalid(Strings.Actions.ToggleMagnifier.Target.Label());
			}

			var shape = (context.Parameters.GetValueOrDefault(ShapeParameter) as string ?? RoundedRectangle) switch
			{
				RoundedRectangle => (LensShape?)LensShape.RoundedRectangle,
				Circle => LensShape.Circle,
				_ => null,
			};
			if (shape is null)
			{
				return Invalid(Strings.Actions.ToggleMagnifier.Shape.Label());
			}

			if (!TryReadNumber(context, ZoomParameter, LensOptions.DefaultZoom, LensOptions.MinZoom, LensOptions.MaxZoom, out var zoom))
			{
				return Invalid(Strings.Actions.ToggleMagnifier.Zoom.Label());
			}

			if (!TryReadNumber(context, WidthParameter, LensOptions.DefaultWidth, LensOptions.MinSize, LensOptions.MaxSize, out var width))
			{
				return Invalid(Strings.Actions.ToggleMagnifier.Width.Label());
			}

			if (!TryReadNumber(context, HeightParameter, LensOptions.DefaultHeight, LensOptions.MinSize, LensOptions.MaxSize, out var height))
			{
				return Invalid(Strings.Actions.ToggleMagnifier.Height.Label());
			}

			var options = new LensOptions(zoom, width, height, shape.Value);
			var result = command == Start
				? await session.StartAsync(target, options, context.CancellationToken)
				: await session.ToggleAsync(target, options, context.CancellationToken);

			return result switch
			{
				LensStartResult.Started => ActionResult.Success(),
				LensStartResult.AwaitingSelection => ActionResult.Accepted(Strings.Status.ChooseWindow()),
				LensStartResult.TargetNotRunning => ActionResult.Failed(ActionErrorCodes.NotFound, Strings.Errors.TargetNotRunning()),
				LensStartResult.NoVisibleWindow => ActionResult.Failed(ActionErrorCodes.NotFound, Strings.Errors.NoVisibleWindow()),
				LensStartResult.PermissionDenied => ActionResult.Failed(ActionErrorCodes.PermissionDenied, Strings.Errors.PermissionDenied()),
				LensStartResult.Unsupported => ActionResult.Failed(ActionErrorCodes.Unavailable, Strings.Errors.Unsupported()),
				_ => ActionResult.Failed(ActionErrorCodes.ProviderError, Strings.Errors.StartFailed()),
			};
		}

		private static ActionResult Invalid(LocalizedText label)
			=> ActionResult.Failed(ActionErrorCodes.InvalidParameter, MacroDeckStrings.Validation.InvalidValue(label));

		private static bool TryReadNumber(ActionExecutionContext context, string name, double fallback, double min, double max, out double value)
		{
			value = fallback;
			var raw = context.Parameters.GetValueOrDefault(name);
			if (raw is null)
			{
				return true;
			}

			if (raw is not double number || !double.IsFinite(number) || number < min || number > max)
			{
				return false;
			}

			value = number;
			return true;
		}
	}
}

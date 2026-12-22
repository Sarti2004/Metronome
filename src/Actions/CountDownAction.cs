using MacroDeck.Localization;
using MacroDeck.Sdk.Actions;
using MacroDeck.Sdk.Events;

namespace Metronome.Actions;

internal sealed class CountDownAction(PluginIntegration integration) : IActionDefinition
{
	public const int DefaultClicks = 4;
	public const int MinClicks = 1;
	public const int MaxClicks = 7200;
	private const string ClicksParameter = "clicks";

	public static EventDefinition FinishedEvent { get; } = new()
	{
		Id = "count-down-finished",
		Name = Strings.Events.CountDownFinished.Name(),
		Description = Strings.Events.CountDownFinished.Description(),
	};

	public string Id => "count-down";

	public LocalizedText Name => Strings.Actions.CountDown.Name();

	public LocalizedText Description => Strings.Actions.CountDown.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } =
	[
		ActionParameter.Number(ClicksParameter,
			label: Strings.Actions.CountDown.Clicks.Label(),
			min: MinClicks,
			max: MaxClicks,
			step: 1,
			defaultValue: DefaultClicks,
			required: true),
	];

	public IActionExecutor CreateExecutor() => new Executor(integration);

	/// Reads a clicks value, returning the reason it is unusable or null when it is fine.
	internal static LocalizedText? Validate(double value, out int clicks)
	{
		var label = Strings.Actions.CountDown.Clicks.Label();
		clicks = double.IsFinite(value) ? (int)Math.Round(value) : 0;
		if (!double.IsFinite(value))
		{
			return MacroDeckStrings.Validation.InvalidValue(label);
		}

		if (clicks < MinClicks)
		{
			return MacroDeckStrings.Validation.AtLeast(label, MinClicks);
		}

		return clicks > MaxClicks ? MacroDeckStrings.Validation.AtMost(label, MaxClicks) : null;
	}

	private sealed class Executor(PluginIntegration integration) : IActionExecutor
	{
		public Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			var value = context.Parameters.GetValueOrDefault(ClicksParameter) is double number ? number : double.NaN;
			if (Validate(value, out var clicks) is { } failure)
			{
				return Task.FromResult(ActionResult.Failed(ActionErrorCodes.InvalidParameter, failure));
			}

			var widgets = integration.GetOpenWidgets();
			if (widgets.Count == 0)
			{
				return Task.FromResult(ActionResult.Failed(ActionErrorCodes.NotFound, Strings.Actions.NoOpenMetronome()));
			}

			integration.StartCountDown(widgets, clicks);
			return ActionResult.SucceededTask;
		}
	}
}

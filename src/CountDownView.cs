using System.Globalization;
using System.Text.Json;
using MacroDeck.Sdk.Ui;
using MacroDeck.Ui.Components;
using MacroDeck.Ui.Dsl;
using MacroDeck.Ui.Model.Surfaces;
using MacroDeck.Ui.Runtime;
using Metronome.Actions;

namespace Metronome;

public static class CountDownView
{
	public const string ViewId = "count-down";
	private const string ClicksKey = "clicks";
	private const string RunTextColor = "#1c1c1e";
	private static readonly UiSize LabelSize = UiSize.Capped(0.055, 14);
	private static readonly UiSize FieldSize = UiSize.Capped(0.07, 18);
	private static readonly UiSize RunSize = UiSize.Capped(0.065, 16);

	public static ModalDefinition Modal(int clicks) => new()
	{
		ViewId = ViewId,
		Title = Strings.Widgets.Metronome.CountDown.Title(),
		Data = new Dictionary<string, JsonElement> { [ClicksKey] = JsonSerializer.SerializeToElement(clicks) },
	};

	public static bool IsFor(UiSurface surface)
		=> surface.Kind == UiSurfaceKinds.Dialog
			&& surface.Attributes.TryGetValue(UiDialogSurfaceAttributes.ViewId, out var viewId)
			&& viewId.GetString() == ViewId;

	public static UiElement Build(UiSurface surface)
	{
		var clicks = new UiState<string>(ReadClicks(surface).ToString(CultureInfo.InvariantCulture));
		return new UiStack
		{
			Key = "count-down",
			Fill = true,
			Justify = UiComponentJustify.Center,
			Align = UiComponentAlignments.Center,
			Padding = UiSize.FromBasis(0.06),
			Children =
			[
				// A column of fixed reach, so a wide dialog box centres a compact form rather than stretching it.
				new UiModifier
				{
					Key = "form-frame",
					Frame = new UiFrame { Width = UiLength.OfParent(1), MaxWidth = UiLength.OfBasis(1.2) },
					Child = new UiStack
					{
						Key = "form",
						Gap = UiSize.FromBasis(0.045),
						Children =
						[
							new UiTextRun
							{
								Key = "clicks-label",
								Text = Strings.Actions.CountDown.Clicks.Label(),
								Size = LabelSize,
								Role = UiComponentTextRoles.Secondary,
								Shadow = false,
							},
							new UiTextField
							{
								Key = ClicksKey,
								Text = UiValue.From(() => clicks.Value),
								Size = FieldSize,
								Events =
								[
									UiEventHandler.On(UiComponentEvents.Adjust, data => Edit(data, clicks)),
									UiEventHandler.On(UiComponentEvents.Change, data => Edit(data, clicks)),
								],
							},
							RunKey(clicks),
						],
					},
				},
			],
		};
	}

	private static UiModifier RunKey(UiState<string> clicks) => new()
	{
		Key = "run-frame",
		Frame = new UiFrame { Height = UiLength.OfBasis(0.17) },
		Radius = UiSize.FromBasis(0.03),
		Background = MetronomeWidget.AccentColor,
		Child = new UiButton
		{
			Key = "run",
			Answer = UiValue.From(() => clicks.Value.Trim()),
			Background = MetronomeWidget.AccentColor,
			Direction = UiComponentDirections.Horizontal,
			Justify = UiComponentJustify.Center,
			Align = UiComponentAlignments.Center,
			Gap = UiSize.FromBasis(0.025),
			Events = [UiEventHandler.On(UiComponentEvents.Press, () => { })],
			Children =
			[
				new UiIcon { Key = "run-icon", Icon = UiIcons.Play, Size = RunSize, Color = RunTextColor },
				new UiTextRun
				{
					Key = "run-label",
					Text = Strings.Widgets.Metronome.CountDown.Run(),
					Size = RunSize,
					Weight = UiComponentTextWeights.SemiBold,
					Color = RunTextColor,
					Shadow = false,
				},
			],
		},
	};

	private static void Edit(UiEventData data, UiState<string> clicks)
	{
		if (data.TryGetString(out var text))
		{
			clicks.Value = text;
		}
	}

	private static int ReadClicks(UiSurface surface)
		=> surface.Attributes.TryGetValue(UiDialogSurfaceAttributes.Data, out var data)
			&& data.ValueKind == JsonValueKind.Object
			&& data.TryGetProperty(ClicksKey, out var value)
			&& value.TryGetInt32(out var clicks)
				? clicks
				: CountDownAction.DefaultClicks;
}

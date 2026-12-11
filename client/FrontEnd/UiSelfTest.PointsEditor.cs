using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;

namespace SmClient.FrontEnd;

/// <summary>
/// classic-ui-1210 M5: HUD edit mode's own controls in the menus' text ramp (the approved HUD editor detail board): the bar's name is a header, its hint the small level in sentence case; the CAPTURE
/// POINTS panel has its tag line and title, group headers in Oswald, the note over the plates, RESET POINTS on the left and CANCEL / SAVE on the right, every plate holding its word with even side room
/// and everything inside the panel. CANCEL leaves the settings as they were.
/// </summary>
public sealed partial class UiSelfTest
{
    async Task PointsEditorChecks()
    {
        if (UiText.Old) return;
        _front.ShowOptions(OptionsView.Hud);
        await Frames(4);
        var options = _front.Options!;
        var before = HudOptions.Current.Points;
        options.OpenEditLayoutForTest(false, points: true);
        await Frames(6);
        var view = GetTree().Root.FindChild("HudEditView", true, false) as HudEditView;
        try
        {
            Check("M5 points editor: edit mode opens with the CAPTURE POINTS panel", view is not null && view.PointsPanelOpen);
            if (view is null || !view.PointsPanelOpen) return;
            var title = view.FindChild("EditTitle", true, false) as Label;
            var hint = view.FindChild("EditHint", true, false) as Label;
            Check("M5 points editor: the bar's name is a header (Oswald, header size)", title is not null && title.GetThemeFont("font") == UiText.FontOf(UiText.Role.Header) && title.GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Header),
                $"{title?.GetThemeFont("font")?.ResourceName} {title?.GetThemeFontSize("font_size")}");
            Check("M5 points editor: the bar's hint is small and in sentence case", hint is not null && hint.GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Small) && hint.Text.StartsWith("Drag to move.", StringComparison.Ordinal), hint?.Text);
            var panel = view.FindChild("PointsPanel", true, false) as Control;
            var ptitle = view.FindChild("PointsTitle", true, false) as Label;
            var tag = view.FindChild("PointsTag", true, false) as Label;
            var note = view.FindChild("PointsNote", true, false) as Label;
            Check("M5 points editor: tag line, title and note in their roles", ptitle is not null && tag is not null && note is not null
                && ptitle.GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Title) && tag.GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Tag) && note.Text == HudEditView.NoteText,
                $"{ptitle?.GetThemeFontSize("font_size")} {tag?.GetThemeFontSize("font_size")} {note?.Text}");
            var rows = view.FindChild("PointsRows", true, false) as Control;
            var heads = rows?.GetChildren().OfType<Label>().Where(l => l.Name != "PointsColourHint").ToList() ?? new();
            Check("M5 points editor: the seven group headers are Oswald capitals at the header size", heads.Count == 7 && heads.All(l => l.GetThemeFont("font") == UiText.FontOf(UiText.Role.Header) && l.GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Header) && l.Text == l.Text.ToUpperInvariant()),
                string.Join(",", heads.Select(l => $"{l.Text}:{l.GetThemeFontSize("font_size")}")));
            var plates = new[] { "PointsReset", "PointsCancel", "PointsSave" }.Select(n => view.FindChild(n, true, false) as Button).ToList();
            // The plates' layout only bites at its design width (a real window): the headless self-test window is too small for a 780-unit panel (it shrinks to 46 % of the window).
            bool roomy = panel is not null && panel.Size.X >= 0.95f * 780f * view.Size.Y / 1080f;
            if (!roomy) { Check("M5 points editor: plate layout (skipped: window too small for the panel's design width)", true, $"{panel?.Size.X:0} of {780f * view.Size.Y / 1080f:0}"); }
            bool order = !roomy || plates.All(b => b is not null) && plates[0]!.Position.X + plates[0]!.Size.X < plates[1]!.Position.X && plates[1]!.Position.X + plates[1]!.Size.X < plates[2]!.Position.X;
            Check("M5 points editor: RESET POINTS left, CANCEL then SAVE right", order, string.Join(" ", plates.Select(b => b is null ? "-" : $"{b.Name}@{b.Position.X:0}+{b.Size.X:0}")));
            if (roomy && panel is not null && plates.All(b => b is not null))
            {
                var cramped = plates.Where(b =>
                {
                    float w = b!.GetThemeFont("font").GetStringSize(b.Text, HorizontalAlignment.Left, -1, b.GetThemeFontSize("font_size")).X;
                    return b.Size.X - w < 2.2f * b.GetThemeFontSize("font_size") - 2f || b.Position.X < 0f || b.Position.X + b.Size.X > panel.Size.X + 0.5f;
                }).Select(b => b!.Text).ToList();
                Check("M5 points editor: every plate holds its word with the even inset on both sides, inside the panel", cramped.Count == 0, string.Join(",", cramped));
                float leftRoom = plates[0]!.Position.X, rightRoom = panel.Size.X - plates[2]!.Position.X - plates[2]!.Size.X;
                Check("M5 points editor: the plates' row has equal room at both ends", Mathf.Abs(leftRoom - rightRoom) <= 1f, $"{leftRoom:0.0} vs {rightRoom:0.0}");
            }
            if (roomy && hint is not null)
            {
                // Review C1 / N7: the hint (the same words in a match) fits the room between the bar's name and its plates.
                float hw = hint.GetThemeFont("font").GetStringSize(hint.Text, HorizontalAlignment.Left, -1, hint.GetThemeFontSize("font_size")).X;
                Check("M5 points editor: the bar's hint fits its room", hw <= hint.Size.X + 0.5f, $"{hw:0} of {hint.Size.X:0}");
                // Review C2: the longest row label ("Capturing: Enemy") clears the value column with the text inset to spare.
                // The real labels: every steel label in the rows at its own size against the column (in a match the rows keep the theme's size).
                var labels = view.FindChild("PointsRows", true, false)!.FindChildren("*", "Label", true, false).OfType<Label>().Where(l => l.ThemeTypeVariation == Steel.LabelType && l.HorizontalAlignment != HorizontalAlignment.Right).ToList();
                var tight = labels.Where(l => l.GetThemeFont("font").GetStringSize(l.Text, HorizontalAlignment.Left, -1, l.GetThemeFontSize("font_size")).X + 0.8f * l.GetThemeFontSize("font_size") > view.LabelColumn + 0.5f).Select(l => l.Text).ToList();
                Check("M5 points editor: every row label leaves the inset before its value", labels.Count > 0 && tight.Count == 0, $"{labels.Count} labels, column {view.LabelColumn:0}; tight: {string.Join(",", tight)}");
            }
            plates[1]?.EmitSignal(BaseButton.SignalName.Pressed);   // CANCEL
            await Frames(3);
            Check("M5 points editor: CANCEL closes the panel and leaves the point settings", !view.PointsPanelOpen && HudOptions.Current.Points == before);
        }
        finally
        {
            if (view is not null && IsInstanceValid(view)) (view.FindChild("EditCancel", true, false) as Button)?.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(3);
            _front.ShowMainMenu();
            await Frames(3);
        }
    }
}

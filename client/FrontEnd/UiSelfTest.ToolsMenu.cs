using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmNet;
using SmSim;

namespace SmClient.FrontEnd;

// tuning-panel M1-T3 (owner card 2026-12-19; mockup v2): the F7 tools menu and the gameplay tuning panel, built off the match (a synthetic default config through the preview link; no server):
// the menu's rows and gating, F7 from a window back to the menu, the panel opaque, its search placeholder not clipped, Body & regen's rows, Changed only, search, read-only mirrors, the
// Advanced switch, the TUNED badge.
public sealed partial class UiSelfTest
{
    async Task ToolsMenuChecks()
    {
        // ---- the menu ----
        var model = new ToolsMenuModel();
        bool devTools = false;
        string? Blocked(ToolWindow w) => w == ToolWindow.Sound || devTools ? null : "needs a --dev-tools server";
        var picked = ToolWindow.None;
        var menu = new ToolsMenu(model, Blocked, w => { if (model.Pick(w, Blocked)) picked = w; });
        AddChild(menu);
        try
        {
            await Frames(2);
            menu.Refresh();
            Check("tools menu: hidden until F7", menu.Frame is { Visible: false });
            model.PressF7(Blocked);
            menu.Refresh();
            await Frames(2);
            Check("tools menu: F7 shows it at the corner the developer windows use", menu.Frame is { Visible: true } f && f.Position == new Vector2(8, 8), $"{menu.Frame?.Position}");
            Check("tools menu: three rows in order", menu.Rows.Select(r => r.Button.Text).SequenceEqual(["1  Gameplay tuning", "2  Animation cancel matrix", "3  Sound mix"]), string.Join(" / ", menu.Rows.Select(r => r.Button.Text)));
            Check("tools menu: without --dev-tools tuning and the cancel matrix are disabled with the reason",
                menu.Rows[0].Button.Disabled && menu.Rows[1].Button.Disabled && !menu.Rows[2].Button.Disabled && menu.Rows[0].Status.Text == "needs a --dev-tools server", menu.Rows[0].Status.Text);
            menu.Rows[0].Button.EmitSignal(BaseButton.SignalName.Pressed);
            Check("tools menu: a disabled row cannot be picked", picked == ToolWindow.None && model.MenuOpen);
            Check("tools menu: the focus starts on the first row that can be picked", model.Focus == 2, $"focus {model.Focus}");
            menu.Rows[2].Button.EmitSignal(BaseButton.SignalName.Pressed);
            menu.Refresh();
            Check("tools menu: picking Sound mix closes the menu and shows it", picked == ToolWindow.Sound && !model.MenuOpen && model.Shown == ToolWindow.Sound && menu.Frame is { Visible: false });
            model.PressF7(Blocked);
            menu.Refresh();
            Check("tools menu: F7 from a window brings the menu back over it", model.MenuOpen && model.Behind == ToolWindow.Sound && model.Shown == ToolWindow.None && menu.Rows[2].Status.Text == "open");
            model.PressF7(Blocked);
            Check("tools menu: F7 again returns to the window", !model.MenuOpen && model.Shown == ToolWindow.Sound);
            devTools = true;
            model.PressF7(Blocked);
            menu.Refresh();
            Check("tools menu: with --dev-tools every row can be picked", menu.Rows.All(r => !r.Button.Disabled) && menu.Rows[2].Status.Text == "open");
            Check("tools menu: the input guard holds while the menu or a window is up", model.TakesInput);
            model.PressEscape(); model.PressEscape();
            Check("tools menu: Esc closes the menu, then the window", !model.TakesInput);
            var fit = menu.Rows.Select(r => r.Status).Where(l => l.GetMinimumSize().X > l.Size.X + 0.5f || l.GetThemeFont("font").GetStringSize(l.Text, HorizontalAlignment.Left, -1, l.GetThemeFontSize("font_size")).X > l.Size.X + 0.5f).ToList();
            Check("tools menu: the status texts fit", fit.Count == 0, string.Join(", ", fit.Select(l => l.Text)));
        }
        finally { menu.QueueFree(); }

        // ---- the panel (preview link over a default config) ----
        var config = new SimConfig();
        var link = new LocalTuneLink(config);
        var panel = new TuningPanel(() => link, null, () => { });
        var badge = new TunedBadge();
        AddChild(panel); AddChild(badge);
        try
        {
            await Frames(2);
            panel.SetOpen(true);
            panel.Press("tab:BodyRegen");
            await Frames(3);
            Check("tuning panel: opaque", panel.Frame?.GetThemeStylebox("panel") is StyleBoxFlat { BgColor.A: 1f });
            var search = panel.SearchBox!;
            float need = search.GetThemeFont("font").GetStringSize(search.PlaceholderText, HorizontalAlignment.Left, -1, search.GetThemeFontSize("font_size")).X;
            Check("tuning panel: the search placeholder is not clipped", search.PlaceholderText == "Search all tabs" && need + 16 <= search.Size.X, $"text {need:F0} px in {search.Size.X:F0} px");
            Check("tuning panel: Body & regen lists its six rows", panel.DrawnRows.Count == 6 && panel.DrawnRows.All(r => r.Editable), $"{panel.DrawnRows.Count} rows");
            Check("tuning panel: the preview says it sends nothing", panel.StatusText.Contains("preview only"), panel.StatusText);
            panel.Press("set:body/marine/health_max=" + (config.HealthMax + 25f).ToString(System.Globalization.CultureInfo.InvariantCulture));
            panel.Sync();
            await Frames(2);
            Check("tuning panel: an edit is held and marked", link.TuneSet.Count == 1 && panel.DrawnRows.First(r => r.Row.Key == "body/marine/health_max").Changed);
            panel.Press("changed:on"); panel.Sync(); await Frames(2);
            Check("tuning panel: Changed only lists the edited row", panel.DrawnRows.Count == 1, $"{panel.DrawnRows.Count} rows");
            panel.Press("changed:off"); panel.Press("search:regeneration"); await Frames(2);
            Check("tuning panel: search finds the four regeneration rows", panel.DrawnRows.Count == 4, $"{panel.DrawnRows.Count} rows");
            panel.Press("search:"); panel.Press("tab:Scoring"); await Frames(2);
            Check("tuning panel: Scoring shows the host rules read-only", panel.DrawnRows.Count > 0 && panel.DrawnRows.All(r => !r.Editable), $"{panel.DrawnRows.Count} rows");
            Check("tuning panel: a read-only mirror refuses an edit", !panel.Press("set:scoring/respawn_time=1") || link.TuneSet.Count == 1);
            panel.Press("advanced:on"); await Frames(2);
            Check("tuning panel: the Advanced switch is one global switch", panel.Model.Advanced);
            panel.Press("advanced:off");
            badge.Show(link.TuneSet.Count, preview: true, hudShown: true);
            await Frames(1);
            Check("tuning panel: the TUNED badge shows the count", badge.Plate is { Visible: true } && badge.Text == "TUNED 1 (preview)", badge.Text);
            badge.Show(link.TuneSet.Count, preview: true, hudShown: false);
            Check("tuning panel: the badge hides with the HUD", badge.Plate is { Visible: false });
            panel.Press("resetall"); panel.Sync(); await Frames(1);
            badge.Show(link.TuneSet.Count, preview: true, hudShown: true);
            Check("tuning panel: RESET ALL clears the edits and the badge", link.TuneSet.IsEmpty && badge.Plate is { Visible: false });
            panel.PadPress(JoyButton.RightShoulder);
            Check("tuning panel: RB moves to the next tab", panel.Model.Tab == TuneTab.Weapons, panel.Model.Tab.ToString());
        }
        finally { panel.QueueFree(); badge.QueueFree(); }
    }
}

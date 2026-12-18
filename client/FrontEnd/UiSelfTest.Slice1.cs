using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmContent.Customization;

namespace SmClient.FrontEnd;

// ui-slice1-build-1208 (owner-approved plates 2 to 4, decisions item 13): the Classic Armoury's empty-slot glyphs, compact cards and labels; the Options value column, recessed fields, dark EDIT LAYOUT, focus ring and
// scroll bar on all six tabs (saved values untouched); the pause menu's plate rows and focus; the Armoury's controller flow in a match and in the front end (UI-PAD). Skipped under --old-ui-slice1.
public sealed partial class UiSelfTest
{
    async Task Slice1Checks()
    {
        if (UiSlice1.Old) { GD.Print("ui slice 1 checks skipped (--old-ui-slice1)"); return; }
        await Slice1PauseChecks();
        await Slice1OptionsChecks();
        await Slice1ArmouryChecks();
        await Slice1PadChecks();
    }

    static IEnumerable<T> Under<T>(Node root) where T : Node
    {
        foreach (var c in root.GetChildren())
        {
            if (c is T t) yield return t;
            foreach (var d in Under<T>(c)) yield return d;
        }
    }

    // ---- plate 4: the pause menu ----

    async Task Slice1PauseChecks()
    {
        var esc = new MatchMenu(() => { }, () => { }, () => { }, () => { }) { Visible = false };
        _front.AddChild(esc);
        try
        {
            esc.Open(alive: true);
            await Frames(8);
            if (!esc.UsesConcept) { Check("slice1 pause: the concept frame is on", false); return; }
            float f = esc.PanelScale * ConceptPanelPage.FrameW / 1776f;   // window px per 1080p px of the approved frame
            var rows = new[] { "MenuLoadout", "MenuOptions", "MenuLeavematch" }.Select(n => esc.FindChild(n, true, false) as Button).ToList();
            string sizes = string.Join(" ", rows.Select(b => b is null ? "-" : $"{b.Size.X / f:0}x{b.Size.Y / f:0}@{b.GlobalPosition.Y / f:0}"));
            Check("slice1 pause: LOADOUT, OPTIONS, LEAVE MATCH are 724 x 81 plates (1080p px)", rows.All(b => b is not null && Mathf.Abs(b.Size.X / f - 724f) <= 4f && Mathf.Abs(b.Size.Y / f - 81f) <= 3f), sizes);
            Check("slice1 pause: the rows stand 110 px apart", rows.All(b => b is not null) && Mathf.Abs((rows[1]!.GlobalPosition.Y - rows[0]!.GlobalPosition.Y) / f - 110f) <= 3f && Mathf.Abs((rows[2]!.GlobalPosition.Y - rows[1]!.GlobalPosition.Y) / f - 110f) <= 3f, sizes);
            Check("slice1 pause: the rows are centred in the window", rows.All(b => b is not null && Mathf.Abs(b.GlobalPosition.X + b.Size.X / 2f - esc.Size.X / 2f) <= 3f));
            Check("slice1 pause: the rows wear the dark Options plate and the plate lettering", rows.All(b => b!.GetThemeStylebox("normal") is PaintedButtons.CapStyle { Texture: not null } && b.GetThemeFontSize("font_size") == UiType.Px(UiType.Plate)));
            var heading = Under<Label>(esc).FirstOrDefault(l => SmClient.Customizer.UiText.SameText(l.Text, "MATCH MENU") && l.Visible);
            if (SmClient.Customizer.UiText.Old)
                Check("slice1 pause: MATCH MENU is centred under PAUSED", heading is { HorizontalAlignment: HorizontalAlignment.Center } && Mathf.Abs(heading.GlobalPosition.X + heading.Size.X / 2f - esc.Size.X / 2f) <= 4f, heading?.HorizontalAlignment.ToString() ?? "no heading");
            else
                Check("slice1 pause: no MATCH MENU subtitle under PAUSED (owner, 2026-12-10)", heading is null, heading?.Text ?? "none");
            Check("slice1 pause: the dim is 50 %", esc.GetChild(0) is ColorRect { Color.A: var a } && Mathf.IsEqualApprox(a, MatchMenu.DimAlpha) && Mathf.IsEqualApprox(MatchMenu.DimAlpha, 0.5f));
            Check("slice1 pause: alive, the focus is RESUME", GetViewport().GuiGetFocusOwner()?.Name == "MenuResume", GetViewport().GuiGetFocusOwner()?.Name ?? "none");
            esc.Visible = false; await Frames(2);
            esc.Open(alive: false); await Frames(4);
            Check("slice1 pause: dead, the focus is LOADOUT", GetViewport().GuiGetFocusOwner()?.Name == "MenuLoadout", GetViewport().GuiGetFocusOwner()?.Name ?? "none");
            // The other panel pages keep their own layout (the shared page changes only where a page asks).
            Check("slice1 pause: only the pause menu asks for the fixed plate rows", esc.FixedPlateRows != Vector4.Zero && Under<ConceptPanelPage>(_front).Where(p => p != esc && p is not GameSettingsPage and not MatchRulesPage and not OnlineMenuPage and not PublicLobbyPage and not PrivateLobbyPage and not ConnectingPage).All(p => p.FixedPlateRows == Vector4.Zero && !p.CentredHeading),
                string.Join(",", Under<ConceptPanelPage>(_front).Where(p => p != esc && p.FixedPlateRows != Vector4.Zero).Select(p => p.Name)));
            // Review 4 (ui-slice1 repair): an added mode's extra row and a long banner (SET ACTIVE's note) close the gaps, then the plates, up rather than push the banner under a scroll bar. Two extra rows with a three-line banner still need the scroll bar at 1080p: the plates stop at their lettering's own height (known limit).
            for (int i = 0; i < 1; i++) esc.AddRow("EXTRA ROW " + (i + 1), () => { });
            esc.Banner = "RESPAWN IN 7\nTACTICAL MARINE (CUSTOM 3) IS YOUR ACTIVE LOADOUT: YOU RESPAWN WITH IT AS SOON AS THE TIMER ALLOWS, AND IT STAYS ACTIVE FOR EVERY LATER RESPAWN OF THIS MATCH";
            esc.Visible = false; await Frames(2);
            esc.Open(alive: true); await Frames(8);
            var scroll = Under<ScrollContainer>(esc).FirstOrDefault();
            var banner = esc.FindChild("MatchBanner", true, false) as Control;
            var plates = Under<Button>(esc).Where(b => b.Visible && (b.Name == "MenuLoadout" || b.Name == "MenuOptions" || b.Name == "MenuLeavematch" || b.Text.StartsWith("EXTRA ROW", StringComparison.OrdinalIgnoreCase))).ToList();   // the plate rows (RESUME is the tray's main action)
            Check("slice1 pause: an added row and a long banner fit without a scroll bar, the banner inside the rows area, the plates 724 wide and no taller than 81",
                scroll is not null && banner is not null && scroll.VerticalScrollMode == ScrollContainer.ScrollMode.ShowNever && banner.GetGlobalRect().End.Y <= scroll.GetGlobalRect().End.Y + 1f
                && plates.Count >= 4 && plates.All(b => Mathf.Abs(b.Size.X / f - 724f) <= 4f && b.Size.Y / f <= 84f && b.Size.Y / f >= 40f),
                $"mode {scroll?.VerticalScrollMode}, banner end {banner?.GetGlobalRect().End.Y:0} vs rows end {scroll?.GetGlobalRect().End.Y:0}, plates {string.Join(" ", plates.Select(b => $"{b.Name}:{b.Size.X / f:0}x{b.Size.Y / f:0}"))}");
        }
        finally { _front.RemoveChild(esc); esc.QueueFree(); }
    }

    // ---- plate 3: Options, all six tabs ----

    async Task Slice1OptionsChecks()
    {
        string dir = _services.SettingsDirectory;
        byte[]? Read(string name) { string p = Path.Combine(dir, name); return File.Exists(p) ? File.ReadAllBytes(p) : null; }
        _services.FlushSave(); HudOptions.FlushSave();
        var savedBefore = (Read("frontend.json"), Read("hud.json"));
        _front.ShowOptions(OptionsView.Graphics);
        await Frames(6);
        var options = _front.Options!;
        try
        {
            foreach (var tab in new[] { OptionsView.Graphics, OptionsView.Sound, OptionsView.Controls, OptionsView.Interface, OptionsView.Hud, OptionsView.Crosshair })
            {
                options.ShowTab(tab);
                await Frames(6);
                var choices = options.Grid.GetChildren().OfType<UiKit.MenuChoice>().ToList();
                var sliders = options.Grid.GetChildren().OfType<UiKit.MenuSlider>().ToList();
                Check($"slice1 options {tab}: every choice and slider shows its focus as a ring", choices.All(c => c.FocusRing) && sliders.All(x => x.FocusRing), $"{choices.Count(c => !c.FocusRing)} choices, {sliders.Count(x => !x.FocusRing)} sliders without");
                // One control x and one value edge per column (columns told apart by the row's x).
                var starts = new List<(float Col, float X)>(); var edges = new List<(float Col, float X)>();
                foreach (var c in choices) starts.Add((Mathf.Round(c.GlobalPosition.X), c.GlobalPosition.X + c.ConceptControlRect.Position.X));
                foreach (var x in sliders)
                {
                    starts.Add((Mathf.Round(x.GlobalPosition.X), x.GlobalPosition.X + x.ConceptTrackRect.Position.X));
                    if (x.GetChildren().OfType<Label>().FirstOrDefault(l => l.HorizontalAlignment == HorizontalAlignment.Right) is { } v) edges.Add((Mathf.Round(x.GlobalPosition.X), v.GlobalPosition.X + v.Size.X));
                }
                bool OneX(List<(float Col, float X)> list) => list.GroupBy(p => p.Col).All(g => g.Max(p => p.X) - g.Min(p => p.X) <= 1.5f);
                string Spread(List<(float Col, float X)> list) => string.Join(" ", list.GroupBy(p => p.Col).Select(g => $"{g.Key:0}:{g.Min(p => p.X):0}-{g.Max(p => p.X):0}"));
                Check($"slice1 options {tab}: every control of a column starts at one x", OneX(starts), Spread(starts));
                Check($"slice1 options {tab}: every slider value of a column is right-aligned at one edge", sliders.Count == 0 || (edges.Count == sliders.Count && OneX(edges)), $"{edges.Count}/{sliders.Count} {Spread(edges)}");
                // Review 1 (ui-slice1 repair): every slider's value is whole: its text ends inside its row and inside the scroll area, and starts after the track ("100%" read "10" at every size).
                var cut = new List<string>();
                var listRect = (options.List as Control)?.GetGlobalRect() ?? new Rect2();
                foreach (var x in sliders)
                {
                    if (x.GetChildren().OfType<Label>().FirstOrDefault(l => l.HorizontalAlignment == HorizontalAlignment.Right) is not { } v) continue;
                    float end = v.GetGlobalRect().End.X, width = v.GetThemeFont("font").GetStringSize(v.Text, HorizontalAlignment.Left, -1, v.GetThemeFontSize("font_size")).X;
                    float trackEnd = x.GlobalPosition.X + x.ConceptTrackRect.End.X;
                    if (end > x.GetGlobalRect().End.X + 1f || end > listRect.End.X + 1f || end - width < trackEnd - 1f) cut.Add($"{v.Text}: {end - width:0}-{end:0} track {trackEnd:0} row {x.GetGlobalRect().End.X:0} (size {x.Size.X:0}, min {x.CustomMinimumSize.X:0}, combined {x.GetCombinedMinimumSize().X:0}, value box {v.Position.X:0}+{v.Size.X:0}) list {listRect.End.X:0}");
                }
                Check($"slice1 options {tab}: every slider value shows whole, inside its row and the scroll area, clear of the track", cut.Count == 0, string.Join("; ", cut));
                await ValueColumnChecks(options, tab, sliders);
                var open = FindButton(options, b => b.Text.Equals(tab, StringComparison.OrdinalIgnoreCase) && b.ThemeTypeVariation == Steel.TabType);
                Check($"slice1 options {tab}: the open tab's focus is a ring, not its gold plate", open is not null && open.ButtonPressed && open.GetThemeStylebox("focus") is StyleBoxFlat);
                Check($"slice1 options {tab}: the scroll bar is the painted one", options.List is ScrollContainer sc && sc.GetVScrollBar().HasMeta("ui_slice1_bar"));
                if (tab == OptionsView.Hud)
                {
                    var edit = FindButton(options, b => b.Name == "EditLayoutButton");
                    Check("slice1 options HUD: EDIT LAYOUT rests dark, gold on press", edit is not null && edit.GetThemeStylebox("normal") is PaintedButtons.CapStyle n && edit.GetThemeStylebox("pressed") is PaintedButtons.CapStyle p && n.Texture != p.Texture);
                    var fields = new Control?[] { options.FindChild("HudShareCode", true, false) as Control, options.FindChild("HudProfileName", true, false) as Control, FindButton(options, b => b.Name == "HideHudKeyButton") };
                    Check("slice1 options HUD: the share code, profile name and Hide HUD key share the recessed field", fields.All(c => c is not null && c.HasMeta("ui_slice1_recess")), string.Join(",", fields.Select(c => c?.Name + ":" + c?.HasMeta("ui_slice1_recess"))));
                    var plates = new[] { "HudProfileSave", "HudProfileLoad", "HudProfileDelete", "HudShareCopy", "HudSharePaste" }.Select(nm => FindButton(options, b => b.Name == nm)).ToList();
                    Check("slice1 options HUD: the profile and share actions are equal plates, COPY under SAVE and PASTE under LOAD", plates.All(b => b is not null) && plates.Max(b => b!.Size.X) - plates.Min(b => b!.Size.X) <= 1f
                        && Mathf.Abs(plates[3]!.GlobalPosition.X - plates[0]!.GlobalPosition.X) <= 1f && Mathf.Abs(plates[4]!.GlobalPosition.X - plates[1]!.GlobalPosition.X) <= 1f,
                        string.Join(" ", plates.Select(b => b is null ? "-" : $"{b.GlobalPosition.X:0}/{b.Size.X:0}")));
                    var name = options.FindChild("HudProfileName", true, false) as Control;
                    Check("slice1 options HUD: the name field is as tall as the plates", name is not null && plates[0] is not null && Mathf.Abs(name.Size.Y - plates[0]!.Size.Y) <= 1f, $"{name?.Size.Y:0} vs {plates[0]?.Size.Y:0}");
                }
                if (tab == OptionsView.Crosshair)
                    Check("slice1 options CROSSHAIR: the share code is the recessed field and the live preview is there", options.FindChild("ShareCode", true, false) is Control code && code.HasMeta("ui_slice1_recess") && options.FindChild("CrosshairPreview", true, false) is Control { Visible: true });
            }
            ValueColumnNegativeControls();
            // Keyboard focus on a row: the ring, never the gold plate of the open tab.
            options.ShowTab(OptionsView.Hud); await Frames(4);
            var scale = options.FindChild("HudScaleSlider", true, false) as Control;
            scale?.GrabFocus(); await Frames(2);
            Check("slice1 options: the keyboard focus can sit on HUD SCALE while HUD stays the open tab", scale is not null && scale.HasFocus() && FindButton(options, b => SmClient.Customizer.UiText.SameText(b.Text, "HUD"))!.ButtonPressed);
        }
        finally
        {
            options.ShowTab(OptionsView.Graphics);
            _front.ShowMainMenu();
            await Frames(3);
        }
        _services.FlushSave(); HudOptions.FlushSave();
        var savedAfter = (Read("frontend.json"), Read("hud.json"));
        bool Same(byte[]? x, byte[]? y) => x is null ? y is null : y is not null && x.AsSpan().SequenceEqual(y);
        Check("slice1 options: walking the six tabs leaves the saved values as they were (frontend.json, hud.json)", Same(savedBefore.Item1, savedAfter.Item1) && Same(savedBefore.Item2, savedAfter.Item2));
    }

    /// <summary>
    /// shared-menu-1217, strengthened by release-aids-61 (review C2/C3): the sliders each Options tab must have, by name in grid order, and the tab's intended number of columns, stated here and not read from the
    /// page (both profiles give the same; the lead 60 Stack 20 and shared-menu-1217 runs listed these).
    /// </summary>
    static (string[] Names, int Columns) ExpectedSliders(string tab) => tab switch
    {
        OptionsView.Graphics => (["RenderScaleSliderRow", "FovSliderRow", "FovShiftSliderRow", "BrightnessSliderRow"], 1),
        OptionsView.Sound => (["MasterVolumeSliderRow", "MusicVolumeSliderRow", "EffectsVolumeSliderRow", "VoiceVolumeSliderRow"], 2),
        OptionsView.Controls => (["MouseSensitivitySliderRow", "AimSensitivitySliderRow", "PadLookSliderRow", "PadAimSliderRow"], 1),
        OptionsView.Interface => (["CameraShakeSliderRow", "ScreenFlashesSliderRow"], 1),
        OptionsView.Hud => (["HudScaleSliderRow", "HudOpacitySliderRow", "DamageVignetteSliderRow", "KillFeedLinesSliderRow", "KillFeedTimeSliderRow", "HudScaleKillFeedRow", "HudScaleScoreBoxRow",
            "HudScaleWeaponBoxRow", "HudScaleHitMarkersRow", "HudScaleDamageDirectionRow", "HudScaleNameTagsRow", "HudScalePointMarkersRow"], 1),
        OptionsView.Crosshair => (["XhOpacitySliderRow", "XhSizeSliderRow", "XhThicknessSliderRow", "XhGapSliderRow", "XhRotationSliderRow", "XhTopArmSliderRow", "XhBottomArmSliderRow", "XhLeftArmSliderRow",
            "XhRightArmSliderRow", "XhOutlineThicknessSliderRow", "XhOutlineOpacitySliderRow", "XhDotSizeSliderRow", "XhDotOpacitySliderRow", "XhHitMarkerSizeSliderRow"], 1),
        _ => ([], 1),
    };

    /// <summary>
    /// One slider row's value as measured: its name, intended column (grid index modulo the intended columns, not its x), track start, value box's right edge, text start, track end, row and list ends, how many
    /// right-aligned labels it has; release-aids-61 (review C1): the value's font size and the size it must have, whether it is shown, whether it clips, and its box's text width against the text's own width.
    /// </summary>
    internal readonly record struct ValueRow(string Name, int Column, float Start, float Edge, float TextStart, float TrackEnd, float RowEnd, float ListEnd, int RightLabels,
        int FontSize = 0, int WantSize = 0, bool Shown = true, bool Clips = false, float BoxWidth = float.PositiveInfinity, float TextWidth = 0f);

    /// <summary>
    /// shared-menu-1217 (release-aids-61: review C1-C3): the faults of one tab's slider values, "" when none. The measured sliders are exactly the expected names (none missing, none extra, none twice), the page
    /// lays the tab out in its intended number of columns, every slider has one right-aligned value label at the value size, shown, not clipping, its box at least as wide as its text (0.5), and per intended column
    /// the track starts and the value edges are each within 1.5; a value ends no later than its row and the scroll area (+1) and its text begins no earlier than the track's end (-1).
    /// </summary>
    internal static string ValueColumnFaults(IReadOnlyList<ValueRow> rows, IReadOnlyList<string> expected, int wantColumns, int columns)
    {
        var f = new List<string>();
        var missing = expected.Where(n => !rows.Any(r => r.Name == n)).ToList();
        var extra = rows.Select(r => r.Name).Where(n => !expected.Contains(n)).Distinct().ToList();
        if (missing.Count > 0) f.Add($"missing {string.Join(",", missing)}");
        if (extra.Count > 0) f.Add($"not expected {string.Join(",", extra)}");
        if (expected.Count == 0 && rows.Count == 0) f.Add("no sliders expected or measured");
        foreach (var g in rows.GroupBy(r => r.Name).Where(g => g.Count() > 1)) f.Add($"{g.Key} measured {g.Count()} times");
        if (columns != wantColumns) f.Add($"{columns} columns laid out, {wantColumns} intended");
        foreach (var r in rows)
        {
            if (r.RightLabels != 1) { f.Add($"{r.Name}: {r.RightLabels} right-aligned value labels"); continue; }
            if (r.FontSize != r.WantSize) f.Add($"{r.Name}: value at size {r.FontSize}, not {r.WantSize}");
            if (!r.Shown) f.Add($"{r.Name}: value hidden");
            if (r.Clips) f.Add($"{r.Name}: value clips its text");
            if (r.BoxWidth + 0.5f < r.TextWidth) f.Add($"{r.Name}: value box {r.BoxWidth:0.00} narrower than its text {r.TextWidth:0.00}");
            if (r.Edge > r.RowEnd + 1f || r.Edge > r.ListEnd + 1f) f.Add($"{r.Name}: value ends at {r.Edge:0.00}, past its row {r.RowEnd:0.00} or the list {r.ListEnd:0.00}");
            if (r.TextStart < r.TrackEnd - 1f) f.Add($"{r.Name}: text from {r.TextStart:0.00} runs into the track ending {r.TrackEnd:0.00}");
        }
        foreach (var g in rows.Where(r => r.RightLabels == 1).GroupBy(r => r.Column).OrderBy(g => g.Key))
        {
            float ss = g.Max(r => r.Start) - g.Min(r => r.Start), es = g.Max(r => r.Edge) - g.Min(r => r.Edge);
            if (ss > 1.5f) f.Add($"column {g.Key}: track starts {ss:0.00} apart ({string.Join(" ", g.Select(r => $"{r.Name}:{r.Start:0.0}"))})");
            if (es > 1.5f) f.Add($"column {g.Key}: value edges {es:0.00} apart ({string.Join(" ", g.Select(r => $"{r.Name}:{r.Edge:0.0}"))})");
        }
        return string.Join("; ", f);
    }

    /// <summary>shared-menu-1217: measures every slider value of the open tab, at rest and scrolled to the end of the list, by intended column (the tab's stated count, release-aids-61).</summary>
    async Task ValueColumnChecks(OptionsView options, string tab, List<UiKit.MenuSlider> sliders)
    {
        var (expected, wantCols) = ExpectedSliders(tab);
        int cols = Math.Max(1, (options.Grid as GridContainer)?.Columns ?? 1);
        var order = options.Grid.GetChildren().OfType<Control>().ToList();
        var sc = options.List as ScrollContainer;
        int wantSize = UiType.Px(UiType.Value);
        foreach (string phase in new[] { "at rest", "scrolled to the end" })
        {
            if (phase != "at rest") { if (sc is null) break; sc.ScrollVertical = (int)sc.GetVScrollBar().MaxValue; await Frames(3); }
            float listEnd = options.List.GetGlobalRect().End.X;
            var rows = sliders.Select(x =>
            {
                var rights = x.GetChildren().OfType<Label>().Where(l => l.HorizontalAlignment == HorizontalAlignment.Right).ToList();
                float trackEnd = x.GlobalPosition.X + x.ConceptTrackRect.End.X, start = x.GlobalPosition.X + x.ConceptTrackRect.Position.X;
                int column = order.IndexOf(x) % wantCols;
                if (rights.Count != 1) return new ValueRow(x.Name, column, start, float.NaN, float.NaN, trackEnd, x.GetGlobalRect().End.X, listEnd, rights.Count);
                var v = rights[0]; var box = v.GetGlobalRect();
                int size = v.GetThemeFontSize("font_size");
                float width = v.GetThemeFont("font").GetStringSize(v.Text, HorizontalAlignment.Left, -1, size).X;
                var style = v.GetThemeStylebox("normal");
                float textEnd = box.End.X - (style?.ContentMarginRight ?? 0f);
                float inner = box.Size.X - (style?.GetMinimumSize().X ?? 0f);
                return new ValueRow(x.Name, column, start, box.End.X, textEnd - width, trackEnd, x.GetGlobalRect().End.X, listEnd, 1, size, wantSize, v.IsVisibleInTree(), v.ClipText, inner, width);
            }).ToList();
            string faults = ValueColumnFaults(rows, expected, wantCols, cols);
            GD.Print($"slice1 options {tab} values ({phase}): {string.Join(" ", rows.Select(r => $"{r.Name}[c{r.Column}] {r.TextStart:0.0}-{r.Edge:0.0} track {r.Start:0.0}-{r.TrackEnd:0.0} row {r.RowEnd:0.0} size {r.FontSize} box {r.BoxWidth:0.0}/{r.TextWidth:0.0}"))} list {listEnd:0.0}; columns {cols} of {wantCols}");
            Check($"slice1 options {tab}: every slider value, by intended column, shares one right edge and one track start, whole and clear of the track ({phase})", faults == "", faults);
        }
        if (sc is not null) { sc.ScrollVertical = 0; await Frames(2); }
    }

    /// <summary>shared-menu-1217 (release-aids-61: C1-C3 controls added): the value check's negative controls on synthetic rows: each fault, at its exact boundary, must be caught; the good columns must pass.</summary>
    void ValueColumnNegativeControls()
    {
        // Two columns of two: tracks from 100 and 400, values ending at 300 and 600 with text from 250 and 550, tracks ending at 240 and 540, rows ending at 305 and 605, the list at 610; values at size 24, 50 wide in 60.
        ValueRow R(string n, int c) => c == 0 ? new(n, 0, 100f, 300f, 250f, 240f, 305f, 610f, 1, 24, 24, true, false, 60f, 50f) : new(n, 1, 400f, 600f, 550f, 540f, 605f, 610f, 1, 24, 24, true, false, 60f, 50f);
        List<ValueRow> Good() => [R("A", 0), R("B", 1), R("C", 0), R("D", 1)];
        string[] names = ["A", "B", "C", "D"];
        void Expect(string name, List<ValueRow> rows, bool ok, string[]? expected = null, int columns = 2)
        {
            string f = ValueColumnFaults(rows, expected ?? names, 2, columns);
            Check($"slice1 options value negative control: {name}", (f == "") == ok, f == "" ? "passed" : f);
        }
        List<ValueRow> With(int i, Func<ValueRow, ValueRow> change) { var g = Good(); g[i] = change(g[i]); return g; }
        Expect("aligned columns pass", Good(), true);
        Expect("an edge 1.5 off passes", With(2, r => r with { Edge = 301.5f, TextStart = 251.5f }), true);
        Expect("an edge 1.51 off is caught", With(2, r => r with { Edge = 301.51f, TextStart = 251.51f }), false);
        Expect("a track start 1.51 off is caught", With(2, r => r with { Start = 101.51f }), false);
        Expect("a missing row is caught", [R("A", 0), R("B", 1), R("C", 0)], false);
        Expect("a row measured twice is caught", [R("A", 0), R("B", 1), R("C", 0), R("C", 0)], false);
        Expect("a row of the second column misgrouped into the first is caught (it is not a column of its own)", With(3, r => r with { Column = 0 }), false);
        Expect("a value ending 1 past its row passes", With(0, r => r with { RowEnd = 299f }), true);
        Expect("a value ending 1.01 past its row is caught (overrun)", With(0, r => r with { RowEnd = 298.99f }), false);
        Expect("a value ending 1.01 past the scroll area is caught", With(1, r => r with { ListEnd = 598.99f }), false);
        Expect("text 1 into the track passes", With(0, r => r with { TrackEnd = 251f }), true);
        Expect("text 1.01 into the track is caught (collision)", With(0, r => r with { TrackEnd = 251.01f }), false);
        Expect("a slider with no right-aligned value is caught", With(0, r => r with { RightLabels = 0 }), false);
        Expect("a slider with two right-aligned values is caught", With(0, r => r with { RightLabels = 2 }), false);
        // release-aids-61 (review C1): font shrink, a hidden value and clipping.
        Expect("a value one size smaller is caught (font shrink)", With(0, r => r with { FontSize = 23 }), false);
        Expect("a hidden value is caught", With(1, r => r with { Shown = false }), false);
        Expect("a value that clips its text is caught", With(2, r => r with { Clips = true }), false);
        Expect("a box 0.5 narrower than its text passes", With(3, r => r with { BoxWidth = 49.5f }), true);
        Expect("a box 0.51 narrower than its text is caught (clipped)", With(3, r => r with { BoxWidth = 49.49f }), false);
        // release-aids-61 (review C2/C3): identity by the expected names, and the intended column count.
        Expect("a renamed slider is caught (missing and not expected)", With(3, r => r with { Name = "E" }), false);
        Expect("an extra slider is caught", [.. Good(), R("E", 0)], false);
        Expect("a tab that lost every slider is caught", [], false);
        Expect("a tab with no slider expected or measured is caught (no silent pass)", [], false, expected: []);
        Expect("one column laid out where two are intended is caught", Good(), false, columns: 1);
        Expect("a column per row is caught", Good(), false, columns: 4);
    }

    // ---- plate 2: the Classic Armoury ----

    async Task Slice1ArmouryChecks()
    {
        if (_services.Session is not { } session || _services.Catalog is not { } catalog) return;
        var creator = _front.Creator!;
        _front.ShowCreator();
        await Frames(6);
        if (!creator.ArmouryOn) { Check("slice1 armoury: the concept layout is on", false); return; }
        const int wv = 9, plain = 10;   // two scratch slots, dropped again at the end (Revert)
        try
        {
            session.Edit(p => LoadoutEdits.Create(p, wv, "tactical", catalog).Profile);
            session.Edit(p => LoadoutEdits.SetPerk(p, wv, 1, SmSim.Loadouts.SecondWeaponPerk, catalog).Profile);
            session.Edit(p => LoadoutEdits.Create(p, plain, "tactical", catalog).Profile);
            Check("slice1 armoury: the fixture is a Tactical with Weapon Versatility (perk 2) and one with no perk 2", session.Working.ClassAt(wv)?.Perk(1) is { } pk && pk.Contains("secondary", StringComparison.OrdinalIgnoreCase) && session.Working.ClassAt(plain)?.Perk(1) is null,
                $"{session.Working.ClassAt(wv)?.Perk(1)} / {session.Working.ClassAt(plain)?.Perk(1)}");
            creator.OpenSelection(Selection.CustomSlot(wv));
            creator.ShowArmTab(false);
            await Frames(8);
            var cards = Enumerable.Range(0, 12).Select(i => FindButton(creator, b => b.Name == "ArmSlot" + i)).Where(b => b is not null).Select(b => b!).ToList();
            Texture2D? Pic(Button b) => b.GetChildren().OfType<TextureRect>().FirstOrDefault()?.Texture;
            Button? Card(string slot) => cards.FirstOrDefault(b => b.Text.StartsWith(slot + ":", StringComparison.Ordinal));
            var second = Card("SECOND PRIMARY (KEY 3)");
            Check("slice1 armoury: seven cards with the label SECOND PRIMARY (KEY 3)", cards.Count == 7 && second is not null, string.Join(" | ", cards.Select(b => b.Text)));
            Check("slice1 armoury: the empty second primary wears the pack's empty-second-ranged glyph, NONE dimmed", second is not null && Pic(second) == ConceptArt.Get(EmptySlotGlyphs.SecondRanged)
                && second.GetChildren().OfType<Label>().Any(l => SmClient.Customizer.UiText.SameText(l.Text, "NONE") && l.GetThemeColor("font_color").V < 0.7f));
            var glyphs = EmptySlotGlyphs.All.Select(ConceptArt.Get).ToHashSet();
            Check("slice1 armoury: no other card of that loadout shows an empty glyph (primary, sidearm, melee, equipment, both perks chosen or default)", cards.Where(b => b != second).All(b => !glyphs.Contains(Pic(b))), string.Join(",", cards.Where(b => b != second && glyphs.Contains(Pic(b))).Select(b => b.Text)));
            // Text inside the inner bevel (review 3 and owner item 26, "Plate size"): the letters of the caption and of the item name (cap top to baseline) stay between the rims, one above the other,
            // and the item name keeps at least today's size (the shared fit); only the slot label may step down.
            string Bevel(Button b)
            {
                if (!b.HasMeta(CreatorView.ArmBevelMeta) || b.GetChildren().OfType<Label>().ToList() is not [var c1, var v1]) return "no compact text";
                var bevel = (Vector2)b.GetMeta(CreatorView.ArmBevelMeta); var cb = CreatorView.ArmGlyphBand(c1); var vb = CreatorView.ArmGlyphBand(v1);
                int fit = (int)v1.GetMeta(CreatorView.ArmFitSizeMeta, 0), size = v1.GetThemeFontSize("font_size");
                bool ok = cb.Top >= bevel.X - 0.5f && vb.Bottom <= bevel.Y + 0.5f && cb.Bottom < vb.Top && size >= fit && fit > 0;
                return ok ? "" : $"{b.Text}: cap {cb.Top:0.0}-{cb.Bottom:0.0} value {vb.Top:0.0}-{vb.Bottom:0.0} bevel {bevel.X:0.0}-{bevel.Y:0.0} size {size}/{fit}";
            }
            Check("slice1 armoury: seven cards keep the label and item name letters inside the inner bevel, one above the other, the name at least today's size", cards.Count == 7 && cards.All(b => Bevel(b) == ""),
                string.Join("; ", cards.Select(Bevel).Where(x => x != "")) + $" (sizes {string.Join("/", cards.Take(1).SelectMany(b => b.GetChildren().OfType<Label>()).Select(l => l.GetThemeFontSize("font_size")))})");
            // A perk slot with nothing chosen: the open four-point badge (card and rail tile).
            creator.OpenSelection(Selection.CustomSlot(plain));
            creator.ShowArmTab(false);   // the rail tiles live on the CLASS tab
            await Frames(8);
            cards = Enumerable.Range(0, 12).Select(i => FindButton(creator, b => b.Name == "ArmSlot" + i)).Where(b => b is not null).Select(b => b!).ToList();
            var perk2 = Card("PERK 2"); var tile2 = FindButton(creator, b => b.Name == "ArmTile2");
            Check("slice1 armoury: six cards keep the letters inside the bevel too", cards.Count == 6 && cards.All(b => Bevel(b) == ""), string.Join("; ", cards.Select(Bevel).Where(x => x != "")));
            // Owner item 27 (2026-12-09, "badge when empty"): an empty perk slot shows the four-point badge, as built; the No Perk icon stays only in the picker's explicit NO PERK choice (no separate explicit-none state).
            Check("slice1 armoury: an unassigned perk 2 shows the empty-perk glyph (the \"?\" since 2026-12-10), not the No Perk icon (owner item 27)", perk2 is not null && Pic(perk2) == ConceptArt.Get(EmptySlotGlyphs.Perk) && Pic(perk2) != ConceptArt.Get("no-perk"));
            Check("slice1 armoury: ... on the rail tile too", tile2 is not null && tile2.GetChildren().OfType<TextureRect>().Any(t => t.Texture == ConceptArt.Get(EmptySlotGlyphs.Perk)),
                tile2 is null ? "no tile" : $"{tile2.Text} vis {tile2.IsVisibleInTree()} pics {string.Join(",", tile2.GetChildren().OfType<TextureRect>().Select(t => t.Texture is null ? "null" : $"{t.Texture.GetWidth()}x{t.Texture.GetHeight()}"))} want {ConceptArt.Get(EmptySlotGlyphs.Perk)?.GetWidth()}");
            Check("slice1 armoury: perk 1 (the class default) keeps its own picture", Card("PERK 1") is { } p1 && !glyphs.Contains(Pic(p1)));
            Check("slice1 armoury: a Tactical without Weapon Versatility has no second primary card", Card("SECOND PRIMARY (KEY 3)") is null && cards.Count == 6, cards.Count.ToString());
            // Review low 7: a slot with no class has no perk slot to call empty: its rail tiles keep today's picture, never the badge.
            int none = Enumerable.Range(1, CustomizationProfile.MaxCustomClasses).FirstOrDefault(i => session.Working.ClassAt(i) is null);
            if (none > 0)
            {
                creator.OpenSelection(Selection.CustomSlot(none)); creator.ShowArmTab(false); await Frames(8);
                var tiles = Enumerable.Range(1, 2).Select(i => FindButton(creator, b => b.Name == "ArmTile" + i)).ToList();
                Check("slice1 armoury: an empty custom slot's perk tiles show no empty-perk badge", tiles.All(t => t is null || !t.GetChildren().OfType<TextureRect>().Any(r => r.Texture == ConceptArt.Get(EmptySlotGlyphs.Perk))));
            }
        }
        finally
        {
            session.Revert();
            creator.OpenSelection(Selection.DefaultFor(ProfileStore.FirstRole(catalog)));
            await Frames(4);
        }
    }

    // ---- decisions item 13: the Armoury's controller flow (UI-PAD) ----

    async Task Slice1PadChecks()
    {
        if (_services.Session is not { } session || _services.Catalog is not { } catalog) return;
        var creator = _front.Creator!;
        _front.ShowCreator();
        await Frames(6);
        var defaults = Selection.DefaultFor(ProfileStore.FirstRole(catalog));
        int empty = Enumerable.Range(1, CustomizationProfile.MaxCustomClasses).FirstOrDefault(i => session.Working.ClassAt(i) is null);
        var activated = new List<Selection>(); var deployed = new List<Selection>();
        try
        {
            // Front end: Start saves, X copies (a prompt), never SET ACTIVE or DEPLOY.
            creator.OpenSelection(defaults); await Frames(3);
            Check("slice1 pad: the front end is not a match", !creator.InMatch);
            session.Edit(p => LoadoutEdits.Create(p, empty, "tactical", catalog).Profile);
            await SendPad(JoyButton.Start); await Frames(3);
            Check("slice1 pad: in the front end Start saves", !session.Dirty);
            session.Edit(p => LoadoutEdits.Clear(p, empty).Profile); session.Save();
            await SendPad(JoyButton.X); await Frames(4);
            var prompt = Under<Label>(creator.GetTree().Root).FirstOrDefault(l => l.Text.Contains("Copy to a slot", StringComparison.OrdinalIgnoreCase) && l.IsVisibleInTree());
            Check("slice1 pad: in the front end X opens Copy", prompt is not null);
            if (prompt is not null)
            {
                await SendKey(Key.Escape); await Frames(3);
                if (IsInstanceValid(prompt) && prompt.IsVisibleInTree() && FindButton(creator.GetTree().Root, b => b.Text.Equals("CANCEL", StringComparison.OrdinalIgnoreCase) && b.IsVisibleInTree()) is { } cancel) { cancel.EmitSignal(BaseButton.SignalName.Pressed); await Frames(3); }
                Check("slice1 pad: the Copy prompt closes again", !IsInstanceValid(prompt) || !prompt.IsVisibleInTree());
            }
            // Plate 5: the pad hint strip, shown while the pad is the device in use (the pad presses above made it so).
            string Hints() => string.Join(",", creator.PadHintStrip?.GetChildren().OfType<HBoxContainer>().Select(i => i.GetNodeOrNull<Label>("Text")?.Text + (i.Modulate.A < 0.9f ? "(dim)" : "")) ?? []);
            creator.OpenSelection(defaults); await Frames(2);
            await SendPad(JoyButton.LeftStick); await Frames(4);   // the Esc above made the keyboard the device in use; a press with no job hands it back to the pad
            Check("slice1 pad hints: in the front end the strip reads X COPY, START SAVE, Y RENAME, B BACK (RENAME dimmed on DEFAULTS, SAVE with nothing to save)", creator.PadHintStrip is { Visible: true } && Hints() == "COPY,SAVE(dim),RENAME(dim),BACK", Hints());
            Check("slice1 pad hints: the glyphs are the install's prompts", creator.PadHintStrip?.GetChildren().OfType<HBoxContainer>().All(i => i.GetNodeOrNull<TextureRect>("Glyph")?.Texture is AtlasTexture) == true);
            Check("slice1 pad hints: while the pad is in use BACK drops (Esc)", !creator.BackShown.Contains("(Esc)", StringComparison.OrdinalIgnoreCase) && creator.BackShown.Length > 0, creator.BackShown);
            if (creator.PadHintStrip is { } strip) Check("slice1 pad hints: the strip sits under BACK, right-aligned, inside the window", strip.GetGlobalRect().End.Y <= creator.GetViewportRect().Size.Y + 1f && strip.GetGlobalRect().Position.Y > creator.GetViewportRect().Size.Y * 0.8f, strip.GetGlobalRect().ToString());
            await SendKey(Key.Shift); await Frames(4);
            Check("slice1 pad hints: a key press hides the strip and BACK reads (Esc) again", creator.PadHintStrip is not { Visible: true } && creator.BackShown.Contains("(Esc)", StringComparison.OrdinalIgnoreCase), creator.BackShown);
            // In a match.
            creator.Activate = s => { activated.Add(s); return "ACTIVE"; };
            creator.Deploy = s => deployed.Add(s);
            creator.OpenInMatch();
            await Frames(10);
            var active = LoadoutEdits.Active(session.Working, catalog, out _);
            Check("slice1 pad: in a match LOADOUT opens the SLOTS tab on the active loadout", creator.Open == active && FindButton(creator, b => b.Name == "ArmToolRename") is { Visible: true }, $"{creator.Open} vs {active}");
            Check("slice1 pad: ... with the focus on the active slot's chip", GetViewport().GuiGetFocusOwner() is Button chip && Ancestors(chip).Any(n => n is SlotStrip), GetViewport().GuiGetFocusOwner()?.Name ?? "none");
            creator.OpenSelection(defaults); await Frames(3);
            await SendPad(JoyButton.X); await Frames(3);
            Check("slice1 pad hints: in a match the strip reads X SET ACTIVE, START DEPLOY, Y RENAME, B BACK", creator.PadHintStrip is { Visible: true } && Hints() == "SET ACTIVE,DEPLOY,RENAME(dim),BACK", Hints());
            Check("slice1 pad: in a match X is SET ACTIVE (on DEFAULTS it only sets active)", activated.Count == 1 && activated[0] == defaults && deployed.Count == 0 && !session.Dirty, $"{activated.Count} {deployed.Count} dirty {session.Dirty}");
            await SendPad(JoyButton.Start); await Frames(3);
            Check("slice1 pad: in a match Start is DEPLOY (the plate's path)", deployed.Count == 1 && deployed[0] == defaults);
            creator.OpenSelection(Selection.CustomSlot(empty)); await Frames(3);
            await SendPad(JoyButton.Start); await Frames(2);
            await SendPad(JoyButton.X); await Frames(2);
            Check("slice1 pad: on an empty slot Start and X do nothing but the message", deployed.Count == 1 && activated.Count == 1);
            creator.OpenSelection(defaults); await Frames(3);
            await SendPad(JoyButton.RightShoulder); await Frames(2);
            Check("slice1 pad: the shoulders keep their job in a match (no SET ACTIVE or DEPLOY)", deployed.Count == 1 && activated.Count == 1);
        }
        finally
        {
            creator.Activate = null; creator.Deploy = null;
            creator.Say("", 0);   // the empty-slot hint must not linger into the later text audit
            if (session.Dirty) session.Revert();
            creator.OpenSelection(defaults);
            _front.ShowMainMenu();
            await Frames(3);
        }
    }

    static IEnumerable<Node> Ancestors(Node n) { for (var p = n.GetParent(); p is not null; p = p.GetParent()) yield return p; }
}

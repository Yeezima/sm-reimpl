using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>
/// seize-point-hud-1208 (owner 2026-12-08 item 17: "ensure all of these things can be tweaked in the hud editor"; item 18 "glow, bar, scale, position"; mockup v3 plate 3): HUD edit mode's CAPTURE POINTS
/// panel, opened with POINTS on the point markers' part panel. Its rows edit <see cref="PointHudSettings"/> live on the working layout (the HUD draws them at once: in a match the real points, from the
/// menu the sample frame's near, far, edge and partial capture points); SAVE stores them in the HUD settings (and so in the profile), CANCEL puts back what the panel opened with, RESET POINTS the approved
/// defaults. The rows are the Options page's steel sliders and choices, in edit mode's dark gold-framed panel.
/// </summary>
public sealed partial class HudEditView
{
    Control? _pointsPanel;
    float _pointsButtonX;   // classic-ui-1210 M5: where the part panel's words end (the POINTS plate goes there)
    PointHudSettings _pointsOpened = PointHudSettings.Default;
    Button? _pointsButton;

    /// <summary>Whether the CAPTURE POINTS panel is open (the sample frame then shows the four sample points).</summary>
    public bool PointsPanelOpen => _pointsPanel is not null;

    /// <summary>The swatches a colour slot can take (TEAM: the HUD team colour).</summary>
    static readonly (string Name, uint Colour)[] Swatches =
    [
        ("TEAM", 0u), ("GOLD", 0xFACC1FFF), ("RED", 0xE6122CFF), ("BLUE", 0x4499FFFF), ("ORANGE", 0xFF9500FF), ("CYAN", 0x00DFC8FF), ("MAGENTA", 0xFF00FFFF), ("LIME", 0x40FF00FF), ("WHITE", 0xFFFFFFFF),
    ];

    internal static readonly Dictionary<PointSlot, string> SlotNames = new()
    {
        [PointSlot.HeldOurs] = "Held: ours", [PointSlot.HeldEnemy] = "Held: enemy", [PointSlot.CaptureOurs] = "Capturing: ours", [PointSlot.CaptureEnemy] = "Capturing: enemy",   // no "Blink colour" (lead 52 item 32)
    };

    /// <summary>
    /// Screenshot aid (<c>--menu-screen hud-edit-points[-end]</c>, in a match <c>--hud-edit-demo points[-end]</c>; classic-ui-1210 M5): POINT MARKERS picked and its CAPTURE POINTS panel open;
    /// with <paramref name="end"/> its rows scrolled to the end (LOOK and COLOURS).
    /// </summary>
    public void DemoPoints(bool end = false)
    {
        _selected = HudPart.PointMarkers;
        OpenPointsPanel();
        if (end && _pointsUi is { } ui) GetTree().CreateTimer(0.5).Timeout += () => { if (IsInstanceValid(ui.Scroll)) ui.Scroll.ScrollVertical = (int)ui.Scroll.GetVScrollBar().MaxValue; };
    }

    void OpenPointsPanel()
    {
        if (_pointsPanel is not null) return;
        _pointsOpened = _work.Points;
        BuildPointsPanel();
        GD.Print("hud edit mode: capture points panel open");
    }

    void BuildPointsPanel()
    {
        _pointsPanel?.QueueFree();
        var panel = new Control { Name = "PointsPanel", MouseFilter = MouseFilterEnum.Stop };
        panel.Draw += () =>
        {
            var r = new Rect2(Vector2.Zero, panel.Size);
            panel.DrawRect(r, new Color(0.02f, 0.02f, 0.022f, 0.95f)); panel.DrawRect(r.Grow(-1f), Gold, false, 2f);
            // classic-ui-1210 M5 (board point-editor): a hairline under the title block and over the plates.
            if (_pointsUi is { } u && !UiText.Old)
            {
                var line = new Color(UiText.HeaderGold, 0.35f);
                float x0 = u.Scroll.Position.X, x1 = u.Scroll.Position.X + u.Scroll.Size.X;
                panel.DrawLine(new Vector2(x0, u.Scroll.Position.Y - 6f * K), new Vector2(x1, u.Scroll.Position.Y - 6f * K), line, 1f);   // re-review R-N4: scaled
                panel.DrawLine(new Vector2(x0, u.Note.Position.Y + u.Note.Size.Y + 6f * K), new Vector2(x1, u.Note.Position.Y + u.Note.Size.Y + 6f * K), line, 1f);
            }
        };
        var tag = new Label { Name = "PointsTag", Text = "CLASSIC PVP / HUD EDITOR", VerticalAlignment = VerticalAlignment.Center, Visible = !UiText.Old };
        var title = new Label { Name = "PointsTitle", Text = "CAPTURE POINTS", VerticalAlignment = VerticalAlignment.Center };
        var note = new Label { Name = "PointsNote", Text = UiText.Old ? "" : NoteText, VerticalAlignment = VerticalAlignment.Center, ClipText = true };
        var scroll = new ScrollContainer { Name = "PointsScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var rows = new VBoxContainer { Name = "PointsRows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 2);
        if (UiText.Old) scroll.AddChild(rows);
        else
        {
            // classic-ui-1210 M5: the values keep the text inset clear of the scroll bar.
            var margin = new MarginContainer { Name = "PointsRowsMargin", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            margin.AddThemeConstantOverride("margin_right", Mathf.RoundToInt(EditText.Inset(EditText.PlateSize(K))));
            margin.AddChild(rows);
            scroll.AddChild(margin);
        }
        var p = _work.Points;
        void Head(string text)
        {
            // classic-ui-1210 M5: a group header of the ramp (Oswald capitals, header gold); the row face at 20 units before M5 (--old-menu-text).
            var l = new Label { Text = text, VerticalAlignment = VerticalAlignment.Bottom };
            if (UiText.Old) { l.CustomMinimumSize = new Vector2(0f, 34f); l.AddThemeFontOverride("font", UiKit.ConceptFont()); l.AddThemeFontSizeOverride("font_size", 20); l.AddThemeColorOverride("font_color", Gold); }
            else { UiText.Apply(l, UiText.Role.Header); l.CustomMinimumSize = new Vector2(0f, UiText.Px(UiText.Role.Header) + 22f * K); }
            rows.AddChild(l);
        }
        string Pct(double v) => $"{Math.Round(v * 100):0}%";
        string Px(double v) => UiText.Old ? $"{v:+0;-0;0} px" : $"{v:0} px";   // classic-ui-1210 M5 (review N4): no plus sign, as the board writes "24 px"
        // Re-review R-N5: every row's own label is measured once the rows exist (no hand-written list), then the columns are applied to all of them.
        var labels = new List<string>();
        var steelRows = new List<Control>();
        void Slider(string label, double min, double max, double step, double value, Func<double, string> fmt, Func<PointHudSettings, double, PointHudSettings> set, string name)
        {
            var r = new UiKit.MenuSlider(label, min, max, step, value, fmt, v => EditPoints(s => set(s, v)), name);
            labels.Add(label); steelRows.Add(r); rows.AddChild(r);
        }
        void Choice(string label, string[] values, int index, Func<PointHudSettings, int, PointHudSettings> set)
        {
            var r = new UiKit.MenuChoice(label, values, index, i => EditPoints(s => set(s, i)));
            labels.Add(label); steelRows.Add(r); rows.AddChild(r);
        }
        Head("WORLD STANDARD");
        Slider("Standard scale", PointHudSettings.MinScale, PointHudSettings.MaxScale, PointHudSettings.ScaleStep, p.StandardScale, Pct, (s, v) => s with { StandardScale = (float)v }, "PointStandardScale");
        Slider("Label offset", PointHudSettings.MinOffset, PointHudSettings.MaxOffset, 1, p.LabelOffset, Px, (s, v) => s with { LabelOffset = (float)v }, "PointLabelOffset");
        Head("GLOW");
        Slider("Height", PointHudSettings.MinBeam, PointHudSettings.MaxBeam, PointHudSettings.BeamStep, p.BeamHeight, Pct, (s, v) => s with { BeamHeight = (float)v }, "PointBeamHeight");
        Slider("Width", PointHudSettings.MinBeam, PointHudSettings.MaxBeam, PointHudSettings.BeamStep, p.BeamWidth, Pct, (s, v) => s with { BeamWidth = (float)v }, "PointBeamWidth");
        Slider("Intensity", 0, 1, PointHudSettings.BeamStep, p.BeamIntensity, Pct, (s, v) => s with { BeamIntensity = (float)v }, "PointBeamIntensity");
        Head("SCREEN EDGE");
        Slider("Marker scale", PointHudSettings.MinScale, PointHudSettings.MaxScale, PointHudSettings.ScaleStep, p.EdgeScale, Pct, (s, v) => s with { EdgeScale = (float)v }, "PointEdgeScale");
        Slider("Edge inset", PointHudSettings.MinInset, PointHudSettings.MaxInset, 2, p.EdgeInset, Px, (s, v) => s with { EdgeInset = (float)v }, "PointEdgeInset");
        Head("CAPTURE PROGRESS");
        Slider("Bar scale", PointHudSettings.MinScale, PointHudSettings.MaxScale, PointHudSettings.ScaleStep, p.BarScale, Pct, (s, v) => s with { BarScale = (float)v }, "PointBarScale");
        Slider("Bar offset", PointHudSettings.MinOffset, PointHudSettings.MaxOffset, 1, p.BarOffset, Px, (s, v) => s with { BarOffset = (float)v }, "PointBarOffset");
        Head("SCORE ROW");
        Slider("Position X", -PointHudSettings.MaxRowOffset, PointHudSettings.MaxRowOffset, 2, p.RowX, Px, (s, v) => s with { RowX = (float)v }, "PointRowX");
        Slider("Position Y", -PointHudSettings.MaxRowOffset, PointHudSettings.MaxRowOffset, 2, p.RowY, Px, (s, v) => s with { RowY = (float)v }, "PointRowY");
        Slider("Row scale", PointHudSettings.MinScale, PointHudSettings.MaxScale, PointHudSettings.ScaleStep, p.RowScale, Pct, (s, v) => s with { RowScale = (float)v }, "PointRowScale");
        Choice("Visibility", ["OFF", "ON"], p.RowVisible ? 1 : 0, (s, i) => s with { RowVisible = i == 1 });
        Head("LOOK");
        Slider("Wear", 0, 1, PointHudSettings.BeamStep, p.Wear, Pct, (s, v) => s with { Wear = (float)v }, "PointWear");
        Slider("Pulse speed",PointHudSettings.MinBlink, PointHudSettings.MaxBlink, 0.1, p.BlinkSpeed, Pct, (s, v) => s with { BlinkSpeed = (float)v }, "PointBlinkSpeed");
        Head("COLOURS");
        if (!UiText.Old)
        {
            // classic-ui-1210 M5: the header's old bracket as a hint line under it (the ramp keeps headers to a name).
            var hint = UiText.Apply(new Label { Name = "PointsColourHint", Text = "Team: the colours of Options, HUD, Team colours.", AutowrapMode = TextServer.AutowrapMode.WordSmart }, UiText.Role.Small);
            rows.AddChild(hint);
        }
        else ((Label)rows.GetChild(rows.GetChildCount() - 1)).Text = "COLOURS (TEAM: OPTIONS, HUD, TEAM COLOURS)";
        var names = Array.ConvertAll(Swatches, w => w.Name);
        foreach (var slot in PointHudSettings.EditorColourSlots)
        {
            int at = Math.Max(0, Array.FindIndex(Swatches, w => w.Colour != 0 && (w.Colour | 0xFF) == (p.Override(slot) | 0xFF)));
            var captured = slot;
            Choice(SlotNames[slot], names, p.Override(slot) == 0 ? 0 : at, (s, i) => s.WithOverride(captured, Swatches[i].Colour));
        }
        _labelColumn = UiText.Old ? 250f : MathF.Ceiling(LongestRowLabel(labels) + 0.8f * RowPx);
        foreach (var r in steelRows)
            if (r is UiKit.MenuSlider sl) sl.UseSteel(LabelColumn, ValueColumn);
            else if (r is UiKit.MenuChoice ch) ch.UseSteel(LabelColumn);
        var reset = Plate("Reset points", ResetPoints, "PointsReset", false);
        var cancel = Plate("Cancel", CancelPoints, "PointsCancel", false);
        var save = Plate("Save", SavePoints, "PointsSave", true);
        foreach (var c in new Control[] { tag, title, scroll, note, reset, cancel, save }) panel.AddChild(c);
        AddChild(panel);
        _pointsPanel = panel;
        _pointsUi = (tag, title, scroll, note, reset, cancel, save);
        Refresh();
    }

    /// <summary>The rows' label and value columns (classic-ui-1210 M5: room for the ramp's row words, "Capturing: Enemy" the longest; 250 / 90 before M5) in this view's pixels.</summary>
    internal float LabelColumn => _labelColumn;
    float _labelColumn = 250f;
    float ValueColumn => UiText.Old ? 90f : 124f * RowPx / UiType.Value;

    /// <summary>
    /// The rows' own text size in this view's pixels (the steel rows take it from the menu theme, which a match does not scale with the view: about 30 px at 1600 x 900 in a match, 25 window px
    /// from the menu); the label and value columns follow it, not the view (the M5 capture in a match showed "Capturing: Enemy" cut by a column scaled with the view).
    /// </summary>
    internal static int RowPx => Math.Max(8, UiKit.Theme.GetFontSize("font_size", Steel.LabelType));

    /// <summary>The widest of the panel's own row labels at <see cref="RowPx"/> ("Capturing: Enemy" today; re-review R-N5: the labels the rows were built with, not a written list).</summary>
    internal static float LongestRowLabel(IEnumerable<string> labels)
    {
        var font = UiText.FontOf(UiText.Role.Row);
        float w = 0f;
        foreach (var t in labels) w = MathF.Max(w, font.GetStringSize(UiText.Row(t), HorizontalAlignment.Left, -1, RowPx).X);
        return w;
    }

    /// <summary>The panel's width (classic-ui-1210 M5: 780 units for the ramp's rows; 640 before M5), at most 46 % of the screen.</summary>
    float PointsPanelWidth(float k, float w) => MathF.Min(UiText.Old ? 640f * k : 810f * MathF.Max(k, RowPx / (float)UiType.Value), w * 0.46f);

    /// <summary>The note over the plates (board point-editor: "Preview values use the local HUD profile.").</summary>
    internal const string NoteText = "Preview values use the local HUD profile.";

    (Label Tag, Label Title, ScrollContainer Scroll, Label Note, Button Reset, Button Cancel, Button Save)? _pointsUi;

    void EditPoints(Func<PointHudSettings, PointHudSettings> change)
    {
        _work = _work with { Points = change(_work.Points).Clamped() };
        HudOptions.Preview(_work);
    }

    void ResetPoints()
    {
        _work = _work with { Points = PointHudSettings.Default };
        HudOptions.Preview(_work);
        BuildPointsPanel();   // the rows show the defaults
    }

    void CancelPoints()
    {
        _work = _work with { Points = _pointsOpened };
        HudOptions.Preview(_work);
        ClosePointsPanel();
    }

    /// <summary>SAVE: the point settings go into the saved HUD settings at once (and so into the saved HUD profiles and the share code, version 2 since batch 8); the rest of the layout still waits for DONE.</summary>
    void SavePoints()
    {
        var points = _work.Points;
        HudOptions.Set(s => s with { Points = points });
        HudOptions.Preview(_work);
        GD.Print("hud edit mode: capture point settings saved");
        ClosePointsPanel();
    }

    void ClosePointsPanel()
    {
        _pointsPanel?.QueueFree();
        _pointsPanel = null; _pointsUi = null;
        Refresh();
    }

    /// <summary>Lays the CAPTURE POINTS panel out on the right (plate 3) and the POINTS button on the point markers' part panel.</summary>
    void PlacePoints(float k, int plateSize)
    {
        _pointsButton ??= MakePointsButton();
        _pointsButton.Visible = _selected == HudPart.PointMarkers && _pointsPanel is null;
        if (_pointsButton.Visible)
        {
            if (UiText.Old) { _pointsButton.Position = new Vector2(500f * k, (50f * k - 34f * k) / 2f); StylePlate(_pointsButton, new Vector2(120f * k, 34f * k), plateSize, k); }
            else
            {
                float bh = MathF.Round(1.6f * plateSize);
                _pointsButton.Position = new Vector2(_pointsButtonX, (_panel.Size.Y - bh) / 2f);
                StylePlate(_pointsButton, new Vector2(EditText.PlateWidth(_pointsButton, plateSize, EditText.Inset(plateSize)), bh), plateSize, k);
            }
        }
        if (_pointsPanel is not { } panel || _pointsUi is not { } ui) return;
        float w = Size.X, h = Size.Y;
        float pw = PointsPanelWidth(k, w), top = BarHeight * k + 18f * k;
        panel.Position = new Vector2(w - pw - 30f * k, top); panel.Size = new Vector2(pw, h - top - 24f * k);
        if (UiText.Old) PlacePointsOld(ui, k, pw, plateSize);
        else PlacePointsRamp(ui, k, pw, plateSize);
        panel.QueueRedraw();
    }

    /// <summary>
    /// classic-ui-1210 M5 (the approved HUD editor detail board, point-editor.svg, in the menus' ramp): the tag line and the title at the top, the rows under a hairline, the note and the plates at the
    /// bottom: RESET POINTS on the left, CANCEL and SAVE (gold) on the right, each plate as wide as its word plus the even inset on both sides. The side margins equal the text inset.
    /// </summary>
    void PlacePointsRamp((Label Tag, Label Title, ScrollContainer Scroll, Label Note, Button Reset, Button Cancel, Button Save) ui, float k, float pw, int plateSize)
    {
        var panel = _pointsPanel!;
        float inset = 0.8f * plateSize;   // the ramp's text inset (20 px at 25 px rows)
        int tagSize = UiText.Px(UiText.Role.Tag), titleSize = UiText.Px(UiText.Role.Title), noteSize = UiText.Px(UiText.Role.Small);
        EditText.Role(ui.Tag, UiText.Role.Tag);
        EditText.Role(ui.Title, UiText.Role.Title);
        EditText.Role(ui.Note, UiText.Role.Small);
        float tagH = tagSize + 8f * k, titleH = titleSize + 10f * k;   // review N6: every gap scales with the view
        ui.Tag.Position = new Vector2(inset, 14f * k); ui.Tag.Size = new Vector2(pw - 2f * inset, tagH);
        ui.Title.Position = new Vector2(inset, ui.Tag.Position.Y + tagH); ui.Title.Size = new Vector2(pw - 2f * inset, titleH);
        UiText.InkCentre(ui.Title, UiText.FontOf(UiText.Role.Title), titleSize);
        float bh = MathF.Round(plateSize * 1.6f), by = panel.Size.Y - bh - inset;
        float Wide(Button b) => EditText.PlateWidth(b, plateSize, inset);
        float gap = 12f * k, wr = Wide(ui.Reset), wc = Wide(ui.Cancel), ws = MathF.Max(Wide(ui.Save), wc);
        wc = ws;   // CANCEL and SAVE share a width (the board's pair)
        ui.Reset.Position = new Vector2(inset, by); StylePlate(ui.Reset, new Vector2(wr, bh), plateSize, k);
        ui.Save.Position = new Vector2(pw - inset - ws, by); StylePlate(ui.Save, new Vector2(ws, bh), plateSize, k);
        ui.Cancel.Position = new Vector2(ui.Save.Position.X - gap - wc, by); StylePlate(ui.Cancel, new Vector2(wc, bh), plateSize, k);
        float noteH = noteSize + 10f * k, noteY = by - 18f * k - noteH;
        ui.Note.Position = new Vector2(inset, noteY); ui.Note.Size = new Vector2(pw - 2f * inset, noteH);
        UiText.InkCentre(ui.Note, UiText.FontOf(UiText.Role.Small), noteSize);
        float sy = ui.Title.Position.Y + titleH + 12f * k;
        ui.Scroll.Position = new Vector2(inset, sy); ui.Scroll.Size = new Vector2(pw - 2f * inset, MathF.Max(0f, noteY - 12f * k - sy));
    }

    /// <summary>The panel's layout before M5 (<c>--old-menu-text</c>): the title over the rows, three equal plates across the bottom.</summary>
    void PlacePointsOld((Label Tag, Label Title, ScrollContainer Scroll, Label Note, Button Reset, Button Cancel, Button Save) ui, float k, float pw, int plateSize)
    {
        var panel = _pointsPanel!;
        ui.Title.AddThemeFontOverride("font", UiKit.ConceptFont()); ui.Title.AddThemeFontSizeOverride("font_size", Mathf.Max(8, Mathf.RoundToInt(30f * k))); ui.Title.AddThemeColorOverride("font_color", Ink);
        ui.Title.Position = new Vector2(22f * k, 8f * k); ui.Title.Size = new Vector2(pw - 44f * k, 48f * k);
        float bh = 40f * k, by = panel.Size.Y - bh - 16f * k, bw = (pw - 4f * 18f * k) / 3f;
        ui.Reset.Position = new Vector2(18f * k, by); ui.Cancel.Position = new Vector2(36f * k + bw, by); ui.Save.Position = new Vector2(54f * k + 2f * bw, by);
        foreach (var b in new[] { ui.Reset, ui.Cancel, ui.Save }) StylePlate(b, new Vector2(bw, bh), plateSize, k);
        ui.Scroll.Position = new Vector2(22f * k, 62f * k); ui.Scroll.Size = new Vector2(pw - 44f * k, by - 74f * k);
    }

    Button MakePointsButton()
    {
        var b = Plate("Points", OpenPointsPanel, "PartPoints", true);
        _panel.AddChild(b);
        return b;
    }

    /// <summary>
    /// classic-ui-1210 M5 (board point-editor's SAMPLE FRAME): a caption over each sample point saying what it shows (NEAR, FAR, SCREEN EDGE, PARTIAL CAPTURE with its fill), drawn by the view in
    /// virtual units over the sample HUD; the places follow <see cref="SamplePoints"/>. Not under <c>--old-menu-text</c> (the frame before M5 had none) or in a live match (real points).
    /// </summary>
    void SampleCaptions(float vw)
    {
        if (UiText.Old || _inMatch) return;
        var c = new Color(UiText.HeaderGold, 0.95f);
        foreach (var (at, text) in SampleCaptionPlaces(vw, _work.Points)) Tag(at, text, c);
    }

    /// <summary>
    /// Where the sample captions stand (bottom-left corners, virtual units) and what they say; the sample points' own places are in <see cref="SamplePoints"/>. Review N3: the captions under a
    /// standard follow its scale and the bar's offset, FAR stands beside its small standard (clear of its word), and the enemy-held point is named for what it shows.
    /// </summary>
    internal static (Vector2 At, string Text)[] SampleCaptionPlaces(float vw, PointHudSettings p)
    {
        float s = p.StandardScale, under = 70f * s + MathF.Max(0f, p.BarOffset) * s + 34f;
        return
        [
            (new Vector2(vw * 0.18f - 78f, 420f + under), "NEAR, CAPTURE 60%"),
            (new Vector2(vw * 0.36f + 40f * s, 380f + 12f), "FAR"),
            (new Vector2(p.EdgeInset, 520f - 70f), "SCREEN EDGE"),
            (new Vector2(vw * 0.27f - 88f, 640f + under), "ENEMY HELD, 35% TAKEN"),
        ];
    }

    /// <summary>The sample frame's points while the panel is open (plate 3): near (60 % being taken by us), far, one pinned to the left edge, and an enemy-held partial capture.</summary>
    static void SamplePoints(Hud.Frame f, float vw, float k)
    {
        f.PointBeamPreview = true;
        f.Points.Add(new Hud.Point { Letter = "A", Owner = Hud.Rel.None, OwnerTeam = Team.None, Side = Hud.Rel.Own, Progress = 0.6f, Screen = new Vector2(vw * 0.18f, 420f) * k, Distance = 12f });
        f.Points.Add(new Hud.Point { Letter = "B", Owner = Hud.Rel.None, OwnerTeam = Team.None, Screen = new Vector2(vw * 0.36f, 380f) * k, Distance = 80f });
        f.Points.Add(new Hud.Point { Letter = "C", Owner = Hud.Rel.Own, OwnerTeam = Team.SpaceMarines, Progress = 1f, Screen = new Vector2(-400f, 520f) * k, Distance = 40f });
        f.Points.Add(new Hud.Point { Letter = "D", Owner = Hud.Rel.Enemy, OwnerTeam = Team.Chaos, Progress = 0.65f, Screen = new Vector2(vw * 0.27f, 640f) * k, Distance = 20f });
    }
}

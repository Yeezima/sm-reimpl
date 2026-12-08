using System;
using System.Collections.Generic;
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
    PointHudSettings _pointsOpened = PointHudSettings.Default;
    Button? _pointsButton;

    /// <summary>Whether the CAPTURE POINTS panel is open (the sample frame then shows the four sample points).</summary>
    public bool PointsPanelOpen => _pointsPanel is not null;

    /// <summary>The swatches a colour slot can take (TEAM: the HUD team colour).</summary>
    static readonly (string Name, uint Colour)[] Swatches =
    [
        ("TEAM", 0u), ("GOLD", 0xFACC1FFF), ("RED", 0xE6122CFF), ("BLUE", 0x4499FFFF), ("ORANGE", 0xFF9500FF), ("CYAN", 0x00DFC8FF), ("MAGENTA", 0xFF00FFFF), ("LIME", 0x40FF00FF), ("WHITE", 0xFFFFFFFF),
    ];

    static readonly Dictionary<PointSlot, string> SlotNames = new()
    {
        [PointSlot.HeldOurs] = "Held: ours", [PointSlot.HeldEnemy] = "Held: enemy", [PointSlot.CaptureOurs] = "Capturing: ours", [PointSlot.CaptureEnemy] = "Capturing: enemy", [PointSlot.Flash] = "Blink colour",
    };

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
        panel.Draw += () => { var r = new Rect2(Vector2.Zero, panel.Size); panel.DrawRect(r, new Color(0.02f, 0.02f, 0.022f, 0.95f)); panel.DrawRect(r.Grow(-1f), Gold, false, 2f); };
        var title = new Label { Name = "PointsTitle", Text = "CAPTURE POINTS", VerticalAlignment = VerticalAlignment.Center };
        var scroll = new ScrollContainer { Name = "PointsScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var rows = new VBoxContainer { Name = "PointsRows", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(rows);
        var p = _work.Points;
        void Head(string text)
        {
            var l = new Label { Text = text, CustomMinimumSize = new Vector2(0f, 34f), VerticalAlignment = VerticalAlignment.Bottom };
            l.AddThemeFontOverride("font", UiKit.ConceptFont()); l.AddThemeFontSizeOverride("font_size", 20); l.AddThemeColorOverride("font_color", Gold);
            rows.AddChild(l);
        }
        string Pct(double v) => $"{Math.Round(v * 100):0}%";
        string Px(double v) => $"{v:+0;-0;0} px";
        void Slider(string label, double min, double max, double step, double value, Func<double, string> fmt, Func<PointHudSettings, double, PointHudSettings> set, string name)
            => rows.AddChild(new UiKit.MenuSlider(label, min, max, step, value, fmt, v => EditPoints(s => set(s, v)), name).UseSteel(250f, 90f));
        void Choice(string label, string[] values, int index, Func<PointHudSettings, int, PointHudSettings> set)
            => rows.AddChild(new UiKit.MenuChoice(label, values, index, i => EditPoints(s => set(s, i))).UseSteel(250f));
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
        Slider("Blink speed", PointHudSettings.MinBlink, PointHudSettings.MaxBlink, 0.1, p.BlinkSpeed, Pct, (s, v) => s with { BlinkSpeed = (float)v }, "PointBlinkSpeed");
        Head("COLOURS (TEAM: OPTIONS, HUD, TEAM COLOURS)");
        var names = Array.ConvertAll(Swatches, w => w.Name);
        foreach (var slot in PointHudSettings.ColourSlots)
        {
            int at = Math.Max(0, Array.FindIndex(Swatches, w => w.Colour != 0 && (w.Colour | 0xFF) == (p.Override(slot) | 0xFF)));
            var captured = slot;
            Choice(SlotNames[slot], names, p.Override(slot) == 0 ? 0 : at, (s, i) => s.WithOverride(captured, Swatches[i].Colour));
        }
        var reset = Plate("Reset points", ResetPoints, "PointsReset", false);
        var cancel = Plate("Cancel", CancelPoints, "PointsCancel", false);
        var save = Plate("Save", SavePoints, "PointsSave", true);
        foreach (var c in new Control[] { title, scroll, reset, cancel, save }) panel.AddChild(c);
        AddChild(panel);
        _pointsPanel = panel;
        _pointsUi = (title, scroll, reset, cancel, save);
        Refresh();
    }

    (Label Title, ScrollContainer Scroll, Button Reset, Button Cancel, Button Save)? _pointsUi;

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

    /// <summary>SAVE: the point settings go into the saved HUD settings at once (and so into the saved HUD profiles; the share code does not carry the point settings or the icon choice, review L2); the rest of the layout still waits for DONE.</summary>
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
        if (_pointsButton.Visible) { _pointsButton.Position = new Vector2(500f * k, (50f * k - 34f * k) / 2f); StylePlate(_pointsButton, new Vector2(120f * k, 34f * k), plateSize, k); }
        if (_pointsPanel is not { } panel || _pointsUi is not { } ui) return;
        float w = Size.X, h = Size.Y;
        float pw = MathF.Min(640f * k, w * 0.46f), top = BarHeight * k + 18f * k;
        panel.Position = new Vector2(w - pw - 30f * k, top); panel.Size = new Vector2(pw, h - top - 24f * k);
        ui.Title.AddThemeFontOverride("font", UiKit.ConceptFont()); ui.Title.AddThemeFontSizeOverride("font_size", Mathf.Max(8, Mathf.RoundToInt(30f * k))); ui.Title.AddThemeColorOverride("font_color", Ink);
        ui.Title.Position = new Vector2(22f * k, 8f * k); ui.Title.Size = new Vector2(pw - 44f * k, 48f * k);
        float bh = 40f * k, by = panel.Size.Y - bh - 16f * k, bw = (pw - 4f * 18f * k) / 3f;
        ui.Reset.Position = new Vector2(18f * k, by); ui.Cancel.Position = new Vector2(36f * k + bw, by); ui.Save.Position = new Vector2(54f * k + 2f * bw, by);
        foreach (var b in new[] { ui.Reset, ui.Cancel, ui.Save }) StylePlate(b, new Vector2(bw, bh), plateSize, k);
        ui.Scroll.Position = new Vector2(22f * k, 62f * k); ui.Scroll.Size = new Vector2(pw - 44f * k, by - 74f * k);
        panel.QueueRedraw();
    }

    Button MakePointsButton()
    {
        var b = Plate("Points", OpenPointsPanel, "PartPoints", true);
        _panel.AddChild(b);
        return b;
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

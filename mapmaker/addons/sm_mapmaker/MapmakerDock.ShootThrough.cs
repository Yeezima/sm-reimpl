using System.Collections.Generic;
using System.Linq;
using Godot;
using SmMapmaker;

namespace SmMapmakerEditor;

/// <summary>
/// The Object tab's Shoot-through section (mapmaker-cover-mark-1210; mockups 1 and 2 approved by the owner 2026-12-10): how many of the selected objects are shoot-through, one button that says what
/// it will do with the Shift+C hint on it, a warning line when a marked object does nothing, and the map's totals. Only the dock's existing text levels: head, hint, body, warning colour, button.
/// </summary>
public partial class MapmakerDock
{
    /// <summary>The Check list's warning colour (yellow), used for the section's warning line.</summary>
    public static readonly Color WarnColour = new(1f, 0.82f, 0.35f);

    readonly Label _shootState = new() { Name = "MapmakerShootState", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(250, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill };
    readonly Label _shootWarn = new() { Name = "MapmakerShootWarning", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(250, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
    readonly Button _shootButton = new() { Name = "MapmakerShootButton", SizeFlagsHorizontal = SizeFlags.ExpandFill };
    readonly Label _shootButtonText = new() { Name = "Text", VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
    readonly Label _shootButtonKey = new() { Name = "Key", Text = "Shift+C", VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
    readonly HBoxContainer _shootButtonRow = new() { Name = "Row", Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
    Label? _shootMap;

    /// <summary>Test aids: the section's texts and the button.</summary>
    public string ShootStateText => _shootState.Text;
    public string ShootWarningText => _shootWarn.Visible ? _shootWarn.Text : "";
    public string ShootButtonText => _shootButtonText.Text;
    public bool ShootButtonDisabled => _shootButton.Disabled;
    public string ShootMapText => _shootMap?.Text ?? "";
    public void TestPressShootButton() => _shootButton.EmitSignal(BaseButton.SignalName.Pressed);
    /// <summary>Test aid: the section's controls (the screenshot crops to them).</summary>
    /// <summary>Test aid: scrolls the Object tab so the section is in view.</summary>
    public void TestScrollToShoot() { for (Node? n = _shootButton; n is not null; n = n.GetParent()) if (n is ScrollContainer sc) { sc.EnsureControlVisible(_shootMap?.GetParent<Control>() ?? (Control)_shootButton); sc.ScrollVertical += 40; break; } }
    /// <summary>Test aid: puts the keyboard into the Object tab's Name field (typing there must keep Shift+C), or takes it out.</summary>
    public void TestFocusName(bool on) { if (on) _name.GrabFocus(); else { _name.ReleaseFocus(); Refresh(); } }
    public Rect2 ShootSectionRect() => _shootState.GetGlobalRect().Merge(_shootButton.GetGlobalRect()).Merge(_shootMap?.GetGlobalRect() ?? _shootButton.GetGlobalRect());

    void ShootThroughSection(VBoxContainer v)
    {
        Section(v, "Shoot-through", "Lascannon, stalker bolter and Kraken bolt shots pass through marked objects, as through Classic's crates. The orange outline shows the shape those shots meet.");
        v.AddChild(_shootState);
        _shootWarn.AddThemeColorOverride("font_color", WarnColour);
        v.AddChild(_shootWarn);
        _shootButtonKey.AddThemeColorOverride("font_color", HintColour);
        _shootButtonKey.AddThemeFontSizeOverride("font_size", 12);
        _shootButtonRow.AddThemeConstantOverride("separation", 6);
        _shootButtonRow.AddChild(_shootButtonText);
        _shootButtonRow.AddChild(_shootButtonKey);
        _shootButtonRow.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _shootButton.AddChild(_shootButtonRow);
        _shootButton.TooltipText = "Marks the selected objects shoot-through, or takes the mark off when all of them are marked. Shift+C over the 3D view does the same; Ctrl+Z undoes.";
        _shootButton.Pressed += () => _plugin.ToggleShootThrough();
        v.AddChild(_shootButton);
        // the map's totals behind a small orange square (the outline's colour): a hint-level line
        var swatch = new Panel { CustomMinimumSize = new Vector2(10, 10), SizeFlagsVertical = SizeFlags.ShrinkBegin, MouseFilter = Control.MouseFilterEnum.Ignore };
        swatch.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0), BorderColor = MapmakerPlugin.OutlineColour, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1 });
        _shootMap = Hint("");
        _shootMap.Name = "MapmakerShootMap";
        var row = new HBoxContainer { Name = "MapmakerShootMapRow" };
        row.AddThemeConstantOverride("separation", 6);
        var swatchBox = new MarginContainer { SizeFlagsVertical = SizeFlags.ShrinkBegin, MouseFilter = Control.MouseFilterEnum.Ignore };
        swatchBox.AddThemeConstantOverride("margin_top", 4);   // level with the first line of a wrapped hint
        swatchBox.AddChild(swatch);
        row.AddChild(swatchBox);
        row.AddChild(_shootMap);
        v.AddChild(row);
    }

    /// <summary>The section for the current selection (called from <see cref="Refresh"/>).</summary>
    void RefreshShootThrough(MapSession? s, List<string> selected)
    {
        var selection = s is null ? new ShootThrough.Selection([], []) : ShootThrough.Expand(s.Document, selected);
        int n = selection.Targets.Count, marked = selection.Marked;
        string state = n == 0 ? "" : marked == 0 ? (n == 1 ? "The selected object is not shoot-through." : $"None of the {n} selected objects is shoot-through.")
            : marked == n ? (n == 1 ? "The selected object is shoot-through." : n == 2 ? "Both selected objects are shoot-through." : $"All {n} selected objects are shoot-through.")
            : $"{marked} of {n} selected objects {(marked == 1 ? "is" : "are")} shoot-through.";
        if (selection.Skipped.Count == 1) state += $" {ShootThrough.Label(selection.Skipped[0].Object)} cannot be: {selection.Skipped[0].Reason}.";
        else if (selection.Skipped.Count > 1) state += $" {selection.Skipped.Count} selected objects cannot be: they have nothing for shots to meet.";
        if (selected.Count == 0 || s is null) state = "Select objects, then press Shift+C over the 3D view or use this button.";
        _shootState.Text = state.Trim();
        // a marked SM1 placement, model or prefab instance that is hidden has no collision, so its mark does nothing until it is shown; a hidden block, ramp, column or invisible wall
        // still collides (the compile has no visibility test for pieces), so it stays solid and shoot-through and gets no warning (review S4)
        List<MapObject> hidden = s is null ? [] : selection.Targets.Where(t => t.ShootThrough && t.Piece is null && Hidden(s.Document, t)).ToList();
        _shootWarn.Visible = hidden.Count > 0;
        _shootWarn.Text = hidden.Count == 0 ? "" : $"{ShootThrough.Names(hidden)} {(hidden.Count == 1 ? "is" : "are")} hidden, so the mark does nothing until {(hidden.Count == 1 ? "it is" : "they are")} shown.";
        _shootButtonText.Text = selection.Empty || selection.TurnsOn ? (n > 1 ? $"Make all {n} shoot-through" : "Make shoot-through") : "Remove shoot-through";
        _shootButton.Disabled = selection.Empty;
        _shootButtonRow.Modulate = new Color(1, 1, 1, selection.Empty ? 0.5f : 1f);
        // the button's height from its row (it has no text of its own) plus its frame, as a plain button of the dock
        var frame = _shootButton.GetThemeStylebox("normal");
        _shootButton.CustomMinimumSize = new Vector2(0, _shootButtonRow.GetCombinedMinimumSize().Y + (frame?.GetMinimumSize().Y ?? 8f));
        var (total, boxes) = s is null ? (0, 0) : ShootThrough.Totals(s.Document);
        if (_shootMap is not null) _shootMap.Text = $"In this map: {total} shoot-through object{(total == 1 ? "" : "s")}" + (boxes > 0 ? $", {boxes} orange cover box{(boxes == 1 ? "" : "es")}." : ".");
    }

    static bool Hidden(MapDocument doc, MapObject o)
    {
        int guard = 0;
        for (var cur = o; cur is not null && guard++ < 1000; cur = cur.Parent is { } p ? doc.Find(p) : null)
            if (!cur.Visible) return true;
        return false;
    }
}

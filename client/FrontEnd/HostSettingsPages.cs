using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmContent;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>
/// classic-ui-1210 M1: one row of the approved host screens (GAME SETTINGS and MATCH RULES boards, agent-coordination specifications/2026-12-08-classic-online/host-review): the painted steel plate the width of the
/// row, the label at the left, the value centred between its two arrows at the right, and on MATCH RULES a gold bar and a Reset plate when the rule is not the original's. Even padding (owner, 2026-12-10): the
/// label starts as far inside the plate as the last arrow (or the Reset plate) ends from its right edge, and the text is ink-centred on the plate's height. Left / right (keys, pad) and the arrows step the value;
/// Enter steps on. The plate is gold under the focus or the pointer, with dark ink. Ours.
/// </summary>
public sealed partial class HostRuleRow : Button
{
    readonly Label _label = new() { Name = "Label", MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center, ClipText = false };
    readonly Label _value = new() { Name = "Value", MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, ClipText = false };
    readonly Func<int, string> _words;
    int[] _values;
    int _index;
    bool _hover, _changed;
    float _valueColumn, _resetW, _s = 1f;

    /// <summary>The step chosen (an index into the values) by the player: (row, new index).</summary>
    public Action<HostRuleRow, int>? Stepped;
    /// <summary>The row's Reset plate (MATCH RULES), or null.</summary>
    public Button? Reset { get; }
    public string Key { get; }
    public string LabelText => _label.Text;
    public string ValueText => _value.Text;
    public int Index => _index;
    public IReadOnlyList<int> Values => _values;

    public HostRuleRow(string key, string label, int[] values, int index, Func<int, string> words, bool withReset)
    {
        Key = key; _values = values; _words = words; _index = Math.Clamp(index, 0, Math.Max(0, values.Length - 1));
        Name = "Rule" + key.Replace("-", "");
        FocusMode = FocusModeEnum.All;
        Text = "";
        _label.Text = UiText.Row(label);
        AddChild(_label); AddChild(_value);
        if (withReset)
        {
            Reset = new Button { Name = "Reset", Text = UiText.Row("Reset"), FocusMode = FocusModeEnum.All, Visible = false };
            AddChild(Reset);
        }
        FocusEntered += Paint; FocusExited += Paint;
        MouseEntered += () => { _hover = true; Paint(); }; MouseExited += () => { _hover = false; Paint(); };
        Show();
    }

    /// <summary>New steps (the score limit row when the mode changes) and the index shown.</summary>
    public void SetValues(int[] values, int index) { _values = values; _index = Math.Clamp(index, 0, Math.Max(0, values.Length - 1)); Show(); }
    public void SetIndex(int index) { _index = Math.Clamp(index, 0, Math.Max(0, _values.Length - 1)); Show(); }
    public void SetChanged(bool changed) { _changed = changed; if (Reset is not null) Reset.Visible = changed; Layout(); QueueRedraw(); }
    public bool Changed => _changed;

    void Show() { _value.Text = _values.Length == 0 ? "" : UiText.Value(Words(_values[_index])); QueueRedraw(); }

    /// <summary>The widest value of this row's steps in the value face (the page sets one value column for all its rows).</summary>
    public float WidestValue(UiText.Role role = UiText.Role.Value)
    {
        var font = UiText.FontOf(role); int size = UiText.Px(role); float w = 0f;
        // Every step would be slow for the long lists (a score limit has a hundred): the first, last, default-ish middle and the shown one bound it well enough with the widest digits.
        foreach (int v in _values.Length <= 24 ? _values : new[] { _values[0], _values[^1], _values[_values.Length / 2], _values[_index] })
            w = Mathf.Max(w, font.GetStringSize(UiText.Value(Words(v)), HorizontalAlignment.Left, -1, size).X);
        return w;
    }

    /// <summary>Lays the row out: <paramref name="valueColumn"/> the room between the arrows for the value (px), <paramref name="resetW"/> the Reset plate's width (0: none), <paramref name="s"/> the frame's lettering scale.</summary>
    public void Configure(float valueColumn, float resetW, float s, UiText.Role role = UiText.Role.Row, float insetFactor = 1f)
    {
        _valueColumn = valueColumn; _resetW = resetW; _s = s; _role = role; _insetFactor = insetFactor;
        foreach (var l in new[] { _label, _value })
        {
            l.AddThemeFontOverride("font", UiText.FontOf(role));
            l.AddThemeFontSizeOverride("font_size", UiText.Px(role));
        }
        PaintedButtons.Apply(this, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(0f), new PaintedButtons.Pad(0f), s, true, paintedText: false, noGlow: true);
        if (GetThemeStylebox("pressed") is { } gold) { AddThemeStyleboxOverride("hover", gold); AddThemeStyleboxOverride("hover_pressed", gold); }
        if (Reset is not null) { HostScreens.StyleSmallPlate(Reset, s); Reset.AddThemeFontOverride("font", UiText.FontOf(role)); Reset.AddThemeFontSizeOverride("font_size", UiText.Px(role)); }
        Layout();
        Paint();
    }

    /// <summary>The inset of text from the plate's ends: the plate's height (the painted chamfer and rim take most of it; the approved board's 43 px on a 44 px row).</summary>
    float Inset => Mathf.Round(Size.Y * _insetFactor);
    UiText.Role _role = UiText.Role.Row;
    float _insetFactor = 1f;

    /// <summary>The width the row needs at a role with its Reset plate showing: inset, label, gap, arrows round the value column, gap, Reset, inset (the page's fit check).</summary>
    public float NeedWidth(UiText.Role role, float valueColumn, float resetW, float height, float insetFactor)
    {
        float inset = Mathf.Round(height * insetFactor), gap = UiType.Snap(12);
        var font = UiText.FontOf(role); int size = UiText.Px(role);
        float arrow = font.GetStringSize(RightArrow, HorizontalAlignment.Left, -1, size).X;
        float label = font.GetStringSize(_labelBase.Length > 0 ? _labelBase : _label.Text, HorizontalAlignment.Left, -1, size).X;
        return inset + label + gap + arrow + valueColumn + arrow + (resetW > 0f ? gap + resetW : 0f) + inset;
    }

    /// <summary>The arrows' glyph and its width.</summary>
    const string LeftArrow = "‹", RightArrow = "›";
    float ArrowW => UiText.FontOf(_role).GetStringSize(RightArrow, HorizontalAlignment.Left, -1, UiText.Px(_role)).X;

    /// <summary>The x of the right arrow's right edge and of the left arrow's left edge (row pixels).</summary>
    (float LeftArrowX, float RightArrowEnd) Arrows()
    {
        float gap = UiType.Snap(12);
        float end = Size.X - Inset - (_resetW > 0f && _changed ? _resetW + gap : 0f);   // the Reset plate (a changed rule) takes the right end; the arrows move left of it (the approved board)
        float left = end - ArrowW - _valueColumn - ArrowW;
        return (left, end);
    }

    void Layout()
    {
        if (Size.X <= 0f) return;
        var (left, end) = Arrows();
        float off = UiText.CentreOffset(UiText.FontOf(_role), UiText.Px(_role));
        _label.Position = new Vector2(Inset, off); _label.Size = new Vector2(Mathf.Max(10f, left - Inset - UiType.Snap(12)), Size.Y);
        _value.Position = new Vector2(left + ArrowW, off); _value.Size = new Vector2(_valueColumn, Size.Y);
        _value.SetMeta(UiTextAudit.PadBoxMeta, new Rect2(0f, -off, _valueColumn, Size.Y));   // the padding check measures the value in the row's height between its arrows (the label itself is moved by the ink offset)
        if (Reset is not null)
        {
            float h = Mathf.Round(Size.Y - 2f * UiType.Snap(3));
            Reset.Position = new Vector2(Size.X - Inset - _resetW, (Size.Y - h) / 2f); Reset.Size = new Vector2(_resetW, h);   // its right edge as far in as the label starts
        }
        SetMeta(UiTextAudit.PadBoxMeta, new Rect2(Vector2.Zero, Size));
    }

    void Paint()
    {
        bool lit = (HasFocus() || _hover) && !Disabled;
        var ink = Disabled ? UiText.Off : lit ? UiText.InkOnGold : UiText.Bone;
        _label.AddThemeColorOverride("font_color", ink); _value.AddThemeColorOverride("font_color", ink);
        SetMeta(UiTextAudit.PadInkMeta, ink);   // the padding check measures the whole row: the label's inset against the last arrow's
        QueueRedraw();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) Layout();
    }

    public override void _Draw()
    {
        bool lit = (HasFocus() || _hover) && !Disabled;
        var ink = Disabled ? UiText.Off : lit ? UiText.InkOnGold : UiText.Bone;
        var font = UiText.FontOf(_role); int size = UiText.Px(_role);
        float baseline = UiText.InkCentreY(font, size, 0f, Size.Y);
        var (left, end) = Arrows();
        DrawString(font, new Vector2(left, baseline), LeftArrow, HorizontalAlignment.Left, -1, size, ink);
        DrawString(font, new Vector2(end - ArrowW, baseline), RightArrow, HorizontalAlignment.Left, -1, size, ink);
        if (_changed)
        {
            // The changed mark: a gold bar inside the plate's left end (the approved board), with the Reset plate as its word. It stands in the middle of the label's inset, equal air on both sides, so it never
            // touches the first letter (M1 review repairs); the labels stay in one column with the unchanged rows'.
            float h = Size.Y * 0.56f, w = Mathf.Max(2f, Mathf.Round(3f * _s));
            DrawRect(new Rect2(Mathf.Round((Inset - w) / 2f), (Size.Y - h) / 2f, w, h), lit ? UiText.InkOnGold : UiText.GoldPlate);
        }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click)
        {
            var (left, end) = Arrows();
            if (click.Position.X >= left - 8f && click.Position.X <= left + ArrowW + 8f) { Step(-1); AcceptEvent(); return; }
            if (click.Position.X >= end - ArrowW - 8f && click.Position.X <= end + 8f) { Step(1); AcceptEvent(); return; }
        }
        if (e.IsActionPressed("ui_left")) { Step(-1); AcceptEvent(); }
        else if (e.IsActionPressed("ui_right") || (e.IsActionPressed("ui_accept") && e is not InputEventMouse)) { Step(1); AcceptEvent(); }
    }

    /// <summary>Steps the value as the player does (wrapping).</summary>
    public void Step(int direction)
    {
        if (Disabled || _values.Length < 2) return;
        _index = (_index + direction + _values.Length) % _values.Length;
        Show();
        Stepped?.Invoke(this, _index);
    }
}

/// <summary>classic-ui-1210 M1: the shared pieces of the two host screens.</summary>
public static class HostScreens
{
    /// <summary>The approved boards' frame at 1600 x 900: the painted panel at (20, 0) and 2.1196 board pixels per v2 pixel. A board rectangle in v2 pixels.</summary>
    public static Rect2 V(float x, float y, float w, float h) => new((x - 20f) / BoardScale, y / BoardScale, w / BoardScale, h / BoardScale);
    public const float BoardScale = 1560f / 736f;

    /// <summary>A small plate (Load, Save As, Copy, Reset): the painted dark plate, gold under the focus, its word centred in the row face.</summary>
    public static void StyleSmallPlate(Button b, float s)
    {
        b.Alignment = HorizontalAlignment.Center; b.ClipText = false;
        b.AddThemeFontOverride("font", UiText.FontOf(UiText.Role.Row));
        b.AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Row));
        b.AddThemeConstantOverride("outline_size", 0);
        if (PaintedButtons.Apply(b, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(0f), new PaintedButtons.Pad(0f), s, true, paintedText: false, noGlow: true))
        {
            if (b.GetThemeStylebox("pressed") is { } gold) { b.AddThemeStyleboxOverride("hover", gold); b.AddThemeStyleboxOverride("hover_pressed", gold); }
            ZeroSides(b);
        }
        Ink(b);
    }

    /// <summary>The same for another page's plate.</summary>
    public static void ZeroSidesOf(Button b) => ZeroSides(b);

    /// <summary>No side margins (the plate is sized to its word plus the one inset); above and below only the face's ink offset, so the capitals sit in the plate's middle.</summary>
    static void ZeroSides(Button b)
    {
        float d = UiText.CentreOffset(UiText.RowFont, UiText.Px(UiText.Role.Row));
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed", "focus", "disabled" })
            if (b.GetThemeStylebox(st) is { } box) { box.ContentMarginLeft = box.ContentMarginRight = 0f; box.ContentMarginTop = Mathf.Max(0f, 2f * d); box.ContentMarginBottom = Mathf.Max(0f, -2f * d); }
    }

    /// <summary>A footer plate (Accept, Cancel, Back to Game Settings): the frame tray's painted plate, its word centred.</summary>
    public static void StyleFooterPlate(Button b, float s)
    {
        b.Alignment = HorizontalAlignment.Center; b.ClipText = false;
        b.AddThemeFontOverride("font", UiText.FontOf(UiText.Role.Row));
        b.AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Row));
        b.AddThemeConstantOverride("outline_size", 0);
        if (PaintedButtons.Apply(b, "opt-apply-dark", "opt-apply-gold", new PaintedButtons.Pad(0f), new PaintedButtons.Pad(0f), s, true, paintedText: false, noGlow: true))
        {
            if (b.GetThemeStylebox("pressed") is { } gold) { b.AddThemeStyleboxOverride("hover", gold); b.AddThemeStyleboxOverride("hover_pressed", gold); }
            ZeroSides(b);
        }
        Ink(b);
    }

    /// <summary>Bone on steel, ink on gold (hover and focus are the gold plate), the off grey when disabled.</summary>
    public static void Ink(Button b)
    {
        b.AddThemeColorOverride("font_color", UiText.Bone);
        foreach (var c in new[] { "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, UiText.InkOnGold);
        b.AddThemeColorOverride("font_disabled_color", UiText.Off);
    }

    /// <summary>A text field of the screens: the steel recess, gold under the focus, the value face.</summary>
    public static void StyleField(LineEdit le, float s)
    {
        le.AddThemeFontOverride("font", UiText.FontOf(UiText.Role.Value));
        le.AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Value));
        float inset = UiText.Inset * 0.6f;
        le.AddThemeStyleboxOverride("normal", new Steel.SteelStyle(Steel.Kind.Recess, 5f, inset, 0f));
        le.AddThemeStyleboxOverride("focus", new Steel.SteelStyle(Steel.Kind.CardGold, 5f, inset, 0f));
        le.AddThemeColorOverride("font_color", UiText.Bone); le.AddThemeColorOverride("font_placeholder_color", UiText.Muted);
        le.AddThemeColorOverride("caret_color", UiText.GoldPlate); le.AddThemeColorOverride("selection_color", new Color(0.52f, 0.52f, 0.48f, 0.45f));
    }

    /// <summary>A label in a role, placed in a page rectangle and ink-centred on its height.</summary>
    public static void Place(Label l, Rect2 r, UiText.Role role)
    {
        l.AddThemeFontOverride("font", UiText.FontOf(role));
        l.AddThemeFontSizeOverride("font_size", UiText.Px(role));
        l.VerticalAlignment = VerticalAlignment.Center;
        float off = UiText.CentreOffset(UiText.FontOf(role), UiText.Px(role));
        l.Position = r.Position + new Vector2(0f, off); l.Size = r.Size;
    }
}

/// <summary>
/// classic-ui-1210 M1: GAME SETTINGS (the owner-approved board 05, 2026-12-10): the host's pre-launch editor over the Host page. Ten rows on the left (mode, map and the eight common rules), the chosen map's
/// preview on the right (its name and "Preview unavailable": this build has no map pictures), MORE MATCH RULES under it, ACCEPT and CANCEL in the frame's tray. It edits a draft
/// (<see cref="HostSettingsSession"/>): Accept commits it for the next hosted match, Cancel (or Esc / B) discards it. Values are centred between their arrows. Ours.
/// </summary>
public sealed partial class GameSettingsPage : ConceptPanelPage
{
    readonly HostSettingsSession _session;
    readonly Func<IReadOnlyList<HostMapChoices.Choice>> _maps;
    readonly Action _accepted, _cancelled, _moreRules;
    readonly List<HostRuleRow> _rows = new();
    readonly PreviewFrame _preview = new() { Name = "MapPreview", MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _previewName = new() { Name = "PreviewName", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _previewNote = new() { Name = "PreviewNote", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _moreNote = new() { Name = "MoreRulesNote", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
    public Button More { get; }
    public Button Accept { get; }
    public Button Cancel { get; }
    public IReadOnlyList<HostRuleRow> Rows2 => _rows;

    public GameSettingsPage(HostSettingsSession session, Func<IReadOnlyList<HostMapChoices.Choice>> maps, Action accepted, Action cancelled, Action moreRules)
        : base("GameSettingsMenu", "Host local lobby", "Game settings")
    {
        _session = session; _maps = maps; _accepted = accepted; _cancelled = cancelled; _moreRules = moreRules;
        FrameFillY = 0.996f; FrameFillX = 0.975f; CentredHeading = true;
        foreach (var def in HostSettingsRows.GameSettings)
        {
            var row = new HostRuleRow(def.Key, def.Label, [], 0, _ => "", withReset: false);
            row.Stepped = OnStep;
            _rows.Add(row); AddChild(row);
        }
        AddChild(_preview); _preview.AddChild(_previewName); _preview.AddChild(_previewNote);
        _previewNote.Text = UiText.Small("Preview unavailable");
        More = new Button { Name = "MoreMatchRules", Text = UiText.Row("More match rules"), FocusMode = FocusModeEnum.All };
        More.Pressed += () => _moreRules();
        AddChild(More);
        _moreNote.Text = UiText.Small("Presets, share codes and advanced settings");
        AddChild(_moreNote);
        Accept = new Button { Name = "Accept", Text = UiText.Row("Accept"), FocusMode = FocusModeEnum.All };
        Accept.Pressed += () => { _session.Accept(); _accepted(); };
        Cancel = new Button { Name = "Cancel", Text = UiText.Row("Cancel"), FocusMode = FocusModeEnum.All };
        Cancel.Pressed += () => { _session.Cancel(); _cancelled(); };
        AddChild(Accept); AddChild(Cancel);
        Refresh();
    }

    /// <summary>Puts every row in step with the draft (the score limit row follows the draft's mode).</summary>
    public void Refresh()
    {
        var maps = _maps();
        foreach (var row in _rows)
        {
            var def = HostSettingsRows.GameSettings.First(d => d.Key == row.Key);
            if (def.Key == HostSettingsRows.GameTypeKey)
                row.SetValuesWords([0, 1], _session.DraftMode == ServerLaunch.ModeSeize ? 1 : 0, v => v == 1 ? "Seize Ground" : "Annihilation");
            else if (def.Key == HostSettingsRows.MapKey)
            {
                int at = Math.Max(0, maps.ToList().FindIndex(c => c.Value == _session.DraftMap));
                row.SetValuesWords(Enumerable.Range(0, Math.Max(1, maps.Count)).ToArray(), at, v => maps.Count == 0 ? "Manufactorum" : maps[v].Label);
                row.Disabled = maps.Count < 2;
            }
            else
            {
                var id = _session.RuleOf(def); var e = RuleCatalog.Of(id);
                var steps = HostRuleSteps.Shown(HostRuleSteps.Of(e), _session.DraftRules[id], out int at);   // an off-list value (a share code) shows as it is until it is stepped
                row.SetValuesWords(steps, at, v => HostRuleWords.Format(e, v));
                row.SetChanged(false);
                row.SetLabelMark(_session.DraftRules[id] != e.Default);
            }
        }
        string map = maps.Count == 0 ? "Manufactorum" : maps.FirstOrDefault(c => c.Value == _session.DraftMap).Label ?? maps[0].Label;
        _previewName.Text = UiText.Value(map);
        _styled = false; QueueSort();
    }

    void QueueSort() => CallDeferred(nameof(PlaceAgain));
    void PlaceAgain() => Place();

    void OnStep(HostRuleRow row, int index)
    {
        var def = HostSettingsRows.GameSettings.First(d => d.Key == row.Key);
        if (def.Key == HostSettingsRows.GameTypeKey) { _session.SetMode(index == 1 ? ServerLaunch.ModeSeize : ServerLaunch.ModeAnnihilation); Refresh(); return; }
        if (def.Key == HostSettingsRows.MapKey) { var maps = _maps(); if (maps.Count > 0) _session.SetMap(maps[index].Value); Refresh(); return; }
        var id = _session.RuleOf(def);
        if (!_session.TrySet(id, row.Values[index], out string refused)) GD.Print("host settings: refused " + refused);
        Refresh();
    }

    bool _styled;
    float _styledS;

    protected override bool PlaceOwn(Func<Rect2, Rect2> R, float s)
    {
        if (!_styled || !Mathf.IsEqualApprox(_styledS, s)) { _styled = true; _styledS = s; }
        // The ten rows: the board's 775 x 44 plates at a pitch of 45 from y 263.
        float valueColumn = 0f;
        foreach (var row in _rows) valueColumn = Mathf.Max(valueColumn, row.WidestValue());
        valueColumn += 2f * UiType.Snap(24);   // at least 20 window pixels between the value and each arrow (owner, M0)
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = R(HostScreens.V(181f, 263f + 45f * i, 775f, 44f));
            _rows[i].Position = r.Position; _rows[i].Size = r.Size; _rows[i].CustomMinimumSize = Vector2.Zero;
            _rows[i].Configure(valueColumn, 0f, s);
        }
        var p = R(HostScreens.V(990f, 267f, 424f, 277f));
        _preview.Position = p.Position; _preview.Size = p.Size;
        HostScreens.Place(_previewName, new Rect2(0f, p.Size.Y / 2f - UiText.Px(UiText.Role.Row) * 1.1f, p.Size.X, UiText.Px(UiText.Role.Row) * 1.2f), UiText.Role.Row);
        _previewName.AddThemeColorOverride("font_color", UiText.Bone);
        HostScreens.Place(_previewNote, new Rect2(0f, p.Size.Y / 2f + UiText.Px(UiText.Role.Small) * 0.25f, p.Size.X, UiText.Px(UiText.Role.Small) * 1.4f), UiText.Role.Small);
        _previewNote.AddThemeColorOverride("font_color", UiText.Muted);
        var m = R(HostScreens.V(995f, 582f, 415f, 42f));
        More.Position = m.Position; More.Size = m.Size;
        StyleMore(s);
        // The note under MORE MATCH RULES stays inside the frame (M1 review repairs): the More plate's width, wrapped to a second line when the hint level needs it (never stepped down: one level per kind of text).
        HostScreens.Place(_moreNote, R(HostScreens.V(995f, 632f, 415f, 64f)), UiText.Role.Small);
        _moreNote.AutowrapMode = TextServer.AutowrapMode.WordSmart; _moreNote.VerticalAlignment = VerticalAlignment.Top;
        _moreNote.AddThemeColorOverride("font_color", UiText.Muted);
        var a = R(HostScreens.V(535f, 765f, 232f, 61f)); var c = R(HostScreens.V(833f, 765f, 232f, 61f));
        Accept.Position = a.Position; Accept.Size = a.Size; Cancel.Position = c.Position; Cancel.Size = c.Size;
        HostScreens.StyleFooterPlate(Accept, s); HostScreens.StyleFooterPlate(Cancel, s);
        return true;
    }

    void StyleMore(float s)
    {
        More.Alignment = HorizontalAlignment.Center; More.ClipText = false;
        More.AddThemeFontOverride("font", UiText.FontOf(UiText.Role.Row));
        More.AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Row));
        More.AddThemeConstantOverride("outline_size", 0);
        // The gold plate at rest (the board's one gold call to action); the focus is the gold ring over it.
        if (PaintedButtons.Apply(More, "opt-apply-dark", "opt-apply-gold", new PaintedButtons.Pad(0f), new PaintedButtons.Pad(0f), s, false, paintedText: false, goldRest: true, noGlow: true))
            HostScreens.ZeroSidesOf(More);
        foreach (var col in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" }) More.AddThemeColorOverride(col, UiText.InkOnGold);
    }

    /// <summary>The first row takes the focus when the page opens.</summary>
    public void FocusFirst() => _rows.FirstOrDefault(r => !r.Disabled)?.FocusLater();
}

public sealed partial class HostRuleRow
{
    /// <summary>Replaces the steps and the words of a row whose meaning changes with the draft (the mode, the map, the score limit's mode).</summary>
    public void SetValuesWords(int[] values, int index, Func<int, string> words)
    {
        _wordsOverride = words;
        SetValues(values, index);
    }

    Func<int, string>? _wordsOverride;
    string Words(int v) => (_wordsOverride ?? _words)(v);
    string _labelBase = "";

    /// <summary>GAME SETTINGS marks a rule that is not the original's with "*" after its label (W4b's changed-value mark; MATCH RULES uses the gold bar and Reset).</summary>
    public void SetLabelMark(bool changed)
    {
        if (_labelBase.Length == 0) _labelBase = _label.Text;
        _label.Text = changed ? _labelBase + " *" : _labelBase;
    }
}

/// <summary>
/// classic-ui-1210 M1: MATCH RULES (the owner-approved board 11, 2026-12-10), opened from GAME SETTINGS' MORE MATCH RULES on the same draft. Presets (the built-in Original first, saved ones after; Load applies
/// the chosen one to the draft, Save As names the draft, Delete removes a saved one: a built-in cannot be deleted) and the share code (rules only: Copy, Paste, or type one and press Enter) above the rules;
/// "N rules changed" and Reset All. The rules this build applies in the board's groups (Limits; Armour and Loadout; Capture Timings, Seize Ground only); the score limit row is the draft mode's own (each mode keeps
/// its value). A changed rule shows a gold bar and its own Reset. The variants that are catalogued but not wired are listed as unavailable. Back to Game Settings (or Esc / B) keeps the draft. Ours.
/// </summary>
public sealed partial class MatchRulesPage : ConceptPanelPage
{
    readonly HostSettingsSession _session;
    readonly RulePresetStore? _store;
    readonly Action _back;
    readonly Action<string, bool> _say;
    readonly List<(HostRuleRow Row, HostSettingsRow Def)> _rows = new();
    readonly Label _presetLabel = new() { Name = "PresetLabel", MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _codeLabel = new() { Name = "ShareCodeLabel", MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _changed = new() { Name = "RulesChanged", HorizontalAlignment = HorizontalAlignment.Right, MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _limits = new() { Name = "GroupLimits", MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _armour = new() { Name = "GroupArmour", MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _capture = new() { Name = "GroupCapture", MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _seizeOnly = new() { Name = "SeizeOnlyTag", HorizontalAlignment = HorizontalAlignment.Right, MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _variants = new() { Name = "Variants", MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _variantsState = new() { Name = "VariantsState", HorizontalAlignment = HorizontalAlignment.Right, MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _note = new() { Name = "ScoreNote", MouseFilter = MouseFilterEnum.Ignore };
    readonly ColorRect _rule = new() { Name = "Divider", MouseFilter = MouseFilterEnum.Ignore, Color = new Color(0.55f, 0.55f, 0.52f, 0.35f) };
    public OptionButton Preset { get; } = new() { Name = "PresetChooser", FocusMode = FocusModeEnum.All };
    public LineEdit ShareCode { get; } = new() { Name = "ShareCode", MaxLength = 80, FocusMode = FocusModeEnum.All, SelectAllOnFocus = true };
    public Button Load { get; }
    public Button SaveAs { get; }
    public Button Delete { get; }
    public Button Copy { get; }
    public Button Paste { get; }
    public Button ResetAll { get; }
    public Button Back { get; }
    public IEnumerable<HostRuleRow> RuleRows => _rows.Select(r => r.Row);
    /// <summary>The level the rule rows are lettered at (the row level, or one step down when a row does not fit its plate).</summary>
    public UiText.Role RowRole { get; private set; } = UiText.Role.Row;
    public string ChangedText => _changed.Text;

    public MatchRulesPage(HostSettingsSession session, RulePresetStore? store, Action back, Action<string, bool> say) : base("MatchRulesMenu", "Host local lobby", "Match rules")
    {
        _session = session; _store = store; _back = back; _say = say;
        FrameFillY = 0.996f; FrameFillX = 0.975f; CentredHeading = true;
        _presetLabel.Text = UiText.Row("Preset"); _codeLabel.Text = UiText.Row("Share code");
        _limits.Text = UiText.Caps("Limits"); _armour.Text = UiText.Caps("Armour and loadout"); _capture.Text = UiText.Caps("Capture timings"); _seizeOnly.Text = UiText.Caps("Seize Ground only");
        _variants.Text = UiText.Row("Variants"); _variantsState.Text = UiText.Small("Unavailable in this build");
        _note.Text = UiText.Small("Score Limit follows the mode. Each mode keeps its own value.");
        foreach (var l in new Control[] { _presetLabel, _codeLabel, _changed, _rule, _limits, _armour, _capture, _seizeOnly, _variants, _variantsState, _note }) AddChild(l);
        ShareCode.PlaceholderText = UiText.Small("Enter a rules code");
        ShareCode.TextSubmitted += t => ApplyCode(t);
        Preset.FitToLongestItem = false; Preset.ClipText = true;
        AddChild(Preset); AddChild(ShareCode);
        Button Plate(string name, string text, Action press) { var b = new Button { Name = name, Text = UiText.Row(text), FocusMode = FocusModeEnum.All }; b.Pressed += press; AddChild(b); return b; }
        Load = Plate("LoadPreset", "Load", LoadPreset);
        SaveAs = Plate("SavePreset", "Save as", SavePreset);
        Delete = Plate("DeletePreset", "Delete", DeletePreset);
        Copy = Plate("CopyCode", "Copy", () => { DisplayServer.ClipboardSet(RuleShareCode.Encode(_session.DraftRules)); _say("Share code copied (rules only).", false); });
        Paste = Plate("PasteCode", "Paste", () => ApplyCode(DisplayServer.ClipboardGet()));
        ResetAll = Plate("ResetAllRules", "Reset all", () => SetRules(RuleSet.Default, "Every rule is back to the original."));
        Back = new Button { Name = "BackToGameSettings", Text = UiText.Row("Back to game settings"), FocusMode = FocusModeEnum.All };
        Back.Pressed += () => _back();
        AddChild(Back);
        Preset.ItemSelected += _ => RefreshPresetButtons();
        foreach (var def in HostSettingsRows.Limits.Concat(HostSettingsRows.ArmourAndLoadout).Concat(HostSettingsRows.CaptureTimings))
        {
            var row = new HostRuleRow(def.Key, def.Label, [], 0, _ => "", withReset: true);
            row.Stepped = OnStep;
            var d = def;
            row.Reset!.Pressed += () => { var id = _session.RuleOf(d); _session.TrySet(id, RuleCatalog.Of(id).Default, out _); Refresh(); row.FocusLater(); };
            _rows.Add((row, def)); AddChild(row);
        }
        FillPresets();
        Refresh();
    }

    /// <summary>The page's heading: where the rules apply and the draft's mode.</summary>
    void RefreshHeading() => Heading = "Host local lobby  /  " + HostRuleWords.ModeName(_session.DraftMode);

    void FillPresets(string? select = null)
    {
        Preset.Clear();
        var list = _store?.List() ?? [.. RulePresets.BuiltIn.Select(b => new RulePreset(b.Name, b.Rules, true))];
        int pick = 0;
        for (int i = 0; i < list.Count; i++)
        {
            bool usable = list[i].Rules.Validate(out _);
            Preset.AddItem(usable ? list[i].Name : list[i].Name + " (" + UiText.Small("unavailable") + ")", i);
            Preset.SetItemMetadata(i, list[i].Name);
            Preset.SetItemDisabled(i, !usable);   // a built-in this build cannot host yet (Lethal: variant rules) is listed, unavailable, with a word
            if (select is not null && string.Equals(list[i].Name, select, StringComparison.OrdinalIgnoreCase)) pick = i;
        }
        if (list.Count > 0) Preset.Select(pick);
        RefreshPresetButtons();
    }

    string? SelectedPreset => Preset.Selected >= 0 ? Preset.GetItemMetadata(Preset.Selected).AsString() : null;

    void RefreshPresetButtons()
    {
        string? name = SelectedPreset;
        Delete.Disabled = name is null || RulePresets.IsBuiltIn(name);   // Original (and every built-in) cannot be deleted
        Load.Disabled = name is null || Preset.IsItemDisabled(Preset.Selected);
    }

    void LoadPreset()
    {
        if (SelectedPreset is not { } name || _store?.Find(name) is not { } preset && RulePresets.BuiltIn.All(b => !string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase))) return;
        var rules = _store?.Find(name)?.Rules ?? RulePresets.BuiltIn.First(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)).Rules;
        SetRules(rules, $"Preset '{name}' loaded.");
    }

    void SavePreset()
    {
        if (_store is null) return;
        UiKit.Dialog.Prompt(this, this, "Save preset", "Name these rules.", SelectedPreset is { } n && !RulePresets.IsBuiltIn(n) ? n : "", ["Save", "Cancel"], (i, name) =>
        {
            if (i != 0) { Load.FocusLater(); return; }
            if (_store.Save(name, _session.DraftRules, out string error)) { FillPresets(name.Trim()); _say($"Preset '{name.Trim()}' saved.", false); }
            else _say("Not saved: " + error + ".", true);
            SaveAs.FocusLater();
        });
    }

    void DeletePreset()
    {
        if (_store is null || SelectedPreset is not { } name) return;
        if (_store.Delete(name, out string error)) { FillPresets(); _say($"Preset '{name}' deleted.", false); }
        else _say("Not deleted: " + error + ".", true);
        Preset.FocusLater();
    }

    void ApplyCode(string? code)
    {
        if (!RuleShareCode.TryDecode(code?.Trim(), out var rules, out string error)) { _say("Not a share code: " + error, true); return; }
        SetRules(rules, "Share code applied: " + rules.Describe() + ".");
    }

    void SetRules(RuleSet rules, string message)
    {
        if (!_session.TrySetRules(rules, out string refused)) { _say("Those rules cannot be hosted by this build: " + refused, true); return; }
        Refresh();
        _say(message, false);
    }

    /// <summary>UI self-test and test aid: sets the draft's rules as a share code would, without the clipboard.</summary>
    public void ApplyRulesForTest(RuleSet rules) => SetRules(rules, "test rules");

    void OnStep(HostRuleRow row, int index)
    {
        var def = _rows.First(r => r.Row == row).Def;
        var id = _session.RuleOf(def);
        if (!_session.TrySet(id, row.Values[index], out string refused)) _say(refused, true);
        Refresh();
    }

    /// <summary>Puts every row, the share code and the count in step with the draft.</summary>
    public void Refresh()
    {
        foreach (var (row, def) in _rows)
        {
            var id = _session.RuleOf(def); var e = RuleCatalog.Of(id);
            var steps = HostRuleSteps.Shown(HostRuleSteps.Of(e), _session.DraftRules[id], out int at);   // an off-list value (a share code) shows as it is until it is stepped
            row.SetValuesWords(steps, at, v => HostRuleWords.Format(e, v));
            row.SetChanged(_session.DraftRules[id] != e.Default);
        }
        _changed.Text = _session.DraftRules.IsDefault ? UiText.Small("No rules changed") : UiText.Small(HostRuleWords.ChangedText(_session.DraftRules));
        if (!ShareCode.HasFocus()) ShareCode.Text = _session.DraftRules.IsDefault ? "" : RuleShareCode.Encode(_session.DraftRules);
        ResetAll.Disabled = _session.DraftRules.IsDefault;
        RefreshHeading();
        CallDeferred(nameof(PlaceAgain));
    }

    void PlaceAgain() => Place();

    protected override bool PlaceOwn(Func<Rect2, Rect2> R, float s)
    {
        int rowPx = UiText.Px(UiText.Role.Row), headPx = UiText.Px(UiText.Role.Header);
        // The preset bar and the share code bar (the board's y 246 and 296), their words and plates measured: a plate is its word plus the one inset each side, never narrower than the board's.
        float gap = UiType.Snap(12);
        float PlateW(Button b, float min) => Mathf.Max(min, UiText.FontOf(UiText.Role.Row).GetStringSize(b.Text, HorizontalAlignment.Left, -1, rowPx).X + 2f * UiText.Inset);
        var bar1 = R(HostScreens.V(185f, 246f, 1230f, 40f)); var bar2 = R(HostScreens.V(185f, 296f, 1230f, 40f));
        float labelW = Mathf.Max(UiText.Width(UiText.Role.Row, "Preset"), UiText.Width(UiText.Role.Row, "Share code")) + 2f * gap;
        HostScreens.Place(_presetLabel, new Rect2(bar1.Position, new Vector2(labelW, bar1.Size.Y)), UiText.Role.Row);
        HostScreens.Place(_codeLabel, new Rect2(bar2.Position, new Vector2(labelW, bar2.Size.Y)), UiText.Role.Row);
        _presetLabel.AddThemeColorOverride("font_color", UiText.HeaderGold); _codeLabel.AddThemeColorOverride("font_color", UiText.HeaderGold);
        float x = bar1.Position.X + labelW;
        float fieldH = Mathf.Round(bar1.Size.Y * 0.95f);
        var presetW = R(HostScreens.V(0f, 0f, 280f, 0f)).Size.X;
        Preset.Position = new Vector2(x, bar1.Position.Y + (bar1.Size.Y - fieldH) / 2f); Preset.Size = new Vector2(presetW, fieldH);
        StyleChooser(s);
        x += presetW + gap;
        foreach (var b in new[] { Load, SaveAs, Delete }) { float w = PlateW(b, R(HostScreens.V(0f, 0f, 108f, 0f)).Size.X); b.Position = new Vector2(x, bar1.Position.Y); b.Size = new Vector2(w, bar1.Size.Y); HostScreens.StyleSmallPlate(b, s); x += w + gap; }
        HostScreens.Place(_changed, new Rect2(x, bar1.Position.Y, bar1.End.X - x, bar1.Size.Y), UiText.Role.Row);
        _changed.AddThemeColorOverride("font_color", UiText.HeaderGold);
        // Share code: the field up to the copy and paste plates; Reset All at the right end.
        float resetAllW = PlateW(ResetAll, R(HostScreens.V(0f, 0f, 175f, 0f)).Size.X);
        ResetAll.Position = new Vector2(bar2.End.X - resetAllW, bar2.Position.Y); ResetAll.Size = new Vector2(resetAllW, bar2.Size.Y); HostScreens.StyleSmallPlate(ResetAll, s);
        float copyW = PlateW(Copy, R(HostScreens.V(0f, 0f, 108f, 0f)).Size.X), pasteW = PlateW(Paste, R(HostScreens.V(0f, 0f, 108f, 0f)).Size.X);
        float fx = bar2.Position.X + labelW, fieldEnd = bar2.End.X - resetAllW - gap * 3f - pasteW - gap - copyW - gap;
        ShareCode.Position = new Vector2(fx, bar2.Position.Y + (bar2.Size.Y - fieldH) / 2f); ShareCode.Size = new Vector2(Mathf.Max(80f, fieldEnd - fx), fieldH);
        HostScreens.StyleField(ShareCode, s);
        Copy.Position = new Vector2(fieldEnd + gap, bar2.Position.Y); Copy.Size = new Vector2(copyW, bar2.Size.Y); HostScreens.StyleSmallPlate(Copy, s);
        Paste.Position = new Vector2(Copy.Position.X + copyW + gap, bar2.Position.Y); Paste.Size = new Vector2(pasteW, bar2.Size.Y); HostScreens.StyleSmallPlate(Paste, s);
        var divider = R(HostScreens.V(185f, 351f, 1230f, 1f)); _rule.Position = divider.Position; _rule.Size = new Vector2(divider.Size.X, Mathf.Max(1f, Mathf.Round(UiType.Snap(2) * 0.5f)));
        // The two columns of rules: Limits left; Armour and Loadout, then Capture Timings right. Rows at the board's 575 x 35 and pitch 39.
        // The rows' lettering: the row level when every row fits its plate with its Reset showing, else the group steps down one level (the ramp's fit rule, M0: "a label too long for its plate steps down one level as a group").
        float rowH = R(HostScreens.V(0f, 0f, 0f, 35f)).Size.Y, rowW = R(HostScreens.V(0f, 0f, 595f, 0f)).Size.X;
        const float insetFactor = 0.8f;   // the board's label inset (about 25 of a 30 px row): room for the changed rule's gold bar clear of the letters (M1 review repairs; 0.6 before)
        float ResetW(UiText.Role role) => Mathf.Max(R(HostScreens.V(0f, 0f, 83f, 0f)).Size.X * (role == UiText.Role.Row ? 1f : 0.85f), UiText.Width(role, "Reset") + 2f * UiText.Inset * 0.6f);
        float Column(HostRuleRow row, UiText.Role role) => row.WidestValue(role) + 2f * UiType.Snap(24);   // at least 20 window pixels between the value and each arrow
        RowRole = _rows.All(r => r.Row.NeedWidth(UiText.Role.Row, Column(r.Row, UiText.Role.Row), ResetW(UiText.Role.Row), rowH, insetFactor) <= rowW) ? UiText.Role.Row : UiText.Role.Small;
        float resetW = ResetW(RowRole);
        HostScreens.Place(_limits, R(HostScreens.V(185f, 358f, 595f, 30f)), UiText.Role.Header);
        HostScreens.Place(_armour, R(HostScreens.V(820f, 358f, 595f, 30f)), UiText.Role.Header);
        HostScreens.Place(_capture, R(HostScreens.V(820f, 549f, 595f, 30f)), UiText.Role.Header);
        HostScreens.Place(_seizeOnly, R(HostScreens.V(820f, 549f, 595f, 30f)), UiText.Role.Tag);
        foreach (var l in new[] { _limits, _armour, _capture, _seizeOnly }) l.AddThemeColorOverride("font_color", UiText.HeaderGold);
        int li = 0, ai = 0, ci = 0;
        foreach (var (row, def) in _rows)
        {
            Rect2 r;
            if (HostSettingsRows.Limits.Contains(def)) r = HostScreens.V(185f, 391f + 39f * li++, 595f, 35f);
            else if (HostSettingsRows.ArmourAndLoadout.Contains(def)) r = HostScreens.V(820f, 391f + 39f * ai++, 595f, 35f);
            else r = HostScreens.V(820f, 584f + 39f * ci++, 595f, 35f);
            var pr = R(r);
            row.Position = pr.Position; row.Size = pr.Size;
            row.Configure(Column(row, RowRole), resetW, s, RowRole, insetFactor);
        }
        HostScreens.Place(_variants, R(HostScreens.V(185f, 670f, 595f, 30f)), UiText.Role.Row);
        HostScreens.Place(_variantsState, R(HostScreens.V(820f, 670f, 595f, 30f)), UiText.Role.Small);
        HostScreens.Place(_note, R(HostScreens.V(185f, 700f, 1230f, 26f)), UiText.Role.Small);
        _variants.AddThemeColorOverride("font_color", UiText.Muted); _variantsState.AddThemeColorOverride("font_color", UiText.Muted); _note.AddThemeColorOverride("font_color", UiText.Muted);
        var back = R(HostScreens.V(600f, 768f, 400f, 62f));
        Back.Position = back.Position; Back.Size = back.Size; HostScreens.StyleFooterPlate(Back, s);
        _ = headPx;
        return true;
    }

    void StyleChooser(float s)
    {
        Preset.AddThemeFontOverride("font", UiText.FontOf(UiText.Role.Value));
        Preset.AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Value));
        float inset = UiText.Inset * 0.6f;
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" }) Preset.AddThemeStyleboxOverride(st, new Steel.SteelStyle(Steel.Kind.Recess, 5f, inset, 0f));
        Preset.AddThemeStyleboxOverride("focus", new Steel.SteelStyle(Steel.Kind.Rim, 5f, inset, 0f));
        foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" }) Preset.AddThemeColorOverride(c, UiText.Bone);
        Preset.Alignment = HorizontalAlignment.Left;
        if (Preset.GetPopup() is { } pop) { pop.AddThemeFontOverride("font", UiText.FontOf(UiText.Role.Value)); pop.AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Value)); }
    }

    /// <summary>The first rule row takes the focus when the page opens.</summary>
    public void FocusFirst() => _rows.FirstOrDefault().Row?.FocusLater();
}

/// <summary>The map preview's quiet frame (the approved board's missing-thumbnail state): a dark panel, a fine steel line and four corner marks; the map's name and "Preview unavailable" sit in it.</summary>
public sealed partial class PreviewFrame : Control
{
    public override void _Draw()
    {
        var r = new Rect2(Vector2.Zero, Size);
        DrawRect(r, new Color(0.085f, 0.082f, 0.075f, 0.94f));
        float w = Mathf.Max(1f, Mathf.Round(Size.Y / 260f));
        DrawRect(r.Grow(-w / 2f), new Color(0.47f, 0.46f, 0.42f, 0.55f), false, w);
        float inset = Size.Y * 0.06f, arm = Size.Y * 0.05f; var c = new Color(0.62f, 0.61f, 0.57f, 0.8f);
        foreach (var (x, y, dx, dy) in new[] { (inset, inset, 1f, 1f), (Size.X - inset, inset, -1f, 1f), (inset, Size.Y - inset, 1f, -1f), (Size.X - inset, Size.Y - inset, -1f, -1f) })
        {
            DrawLine(new Vector2(x, y), new Vector2(x + arm * dx, y), c, w);
            DrawLine(new Vector2(x, y), new Vector2(x, y + arm * dy), c, w);
        }
    }

    public override void _Notification(int what) { if (what == NotificationResized) QueueRedraw(); }
}

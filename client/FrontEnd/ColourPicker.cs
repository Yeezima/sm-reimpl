using System;
using System.Collections.Generic;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;

namespace SmClient.FrontEnd;

/// <summary>
/// crosshair-1201 (owner-approved mockup r2, image 02; ours, client only): the shared colour picker of the Options menu. A panel that opens over the rows column with a saturation / brightness square, a hue bar and
/// an alpha bar, the NEW and CURRENT chips, a hex field (<c>#RRGGBBAA</c>), eight presets and the last eight colours picked (kept in <c>frontend.json</c>), OK and CANCEL. Every change is passed to the page at
/// once (its preview follows); CANCEL, Esc or the pad's B put the colour it opened with back. Reusable: the crosshair rows open it, the HUD's team colours can too (<see cref="Open"/>).
/// <para>
/// Keys and pad: the arrows move the focus between the parts; on the square or a bar, Enter / A starts adjusting it (its marker turns gold, the arrows then move the marker) and Enter / A or Esc / B ends it. The
/// mouse drags the markers directly. A colour typed into the hex field applies as soon as it reads as one (<see cref="ColourValue.TryParseHex"/>); a field that does not read keeps the colour.
/// </para>
/// </summary>
public sealed partial class ColourPicker : Control
{
    /// <summary>The mockup's panel (UI pixels at 1080p); every part is laid out in these units and scaled to the panel's size.</summary>
    const float DesignW = 837f, DesignH = 514f;

    readonly Func<IReadOnlyList<uint>> _recent;
    readonly Action<uint> _remember;
    readonly Label _title = new() { Name = "PickerTitle", MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
    readonly Label _note = new() { Name = "PickerNote", MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center, Text = "THE PREVIEW FOLLOWS AS YOU PICK. ESC CANCELS." };
    readonly Dictionary<string, Label> _captions = new();
    readonly PickArea _square, _hue, _alpha;
    readonly LineEdit _hex = new() { Name = "PickerHex", MaxLength = 9, SelectAllOnFocus = true, ContextMenuEnabled = false };
    readonly Swatch[] _presets = new Swatch[8], _last = new Swatch[ColourValue.RecentCount];
    readonly Button _ok, _cancel;
    Action<uint>? _preview, _accept;
    Action? _cancelled;
    uint _current;
    float _h, _s, _v, _a = 1f;
    bool _alphaOn = true, _typing;
    /// <summary>The exact colour last set from the hex field, a swatch or the opening colour (the hue / saturation / value keep it only to a step); cleared by a drag or an arrow.</summary>
    uint? _exact;

    /// <summary>The colour the picker shows now (straight alpha).</summary>
    public uint NewColour => _exact is { } x ? (_alphaOn ? x : ColourValue.WithAlpha(x, 255)) : ColourValue.FromHsv(_h, _s, _v, _alphaOn ? _a : 1f);
    /// <summary>The colour it opened with.</summary>
    public uint CurrentColour => _current;
    public bool IsOpen => Visible;
    public LineEdit HexField => _hex;
    public Button OkButton => _ok;
    public Button CancelButton => _cancel;

    /// <param name="recent">The last colours picked, newest first.</param>
    /// <param name="remember">Called with the colour on OK (the page saves it into the recent list).</param>
    public ColourPicker(Func<IReadOnlyList<uint>> recent, Action<uint> remember)
    {
        _recent = recent; _remember = remember;
        Name = "ColourPicker";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        foreach (var l in new[] { _title, _note }) AddChild(l);
        foreach (var c in new[] { "SATURATION / BRIGHTNESS", "HUE", "ALPHA", "NEW", "CURRENT", "HEX", "PRESETS", "LAST 8" })
        {
            var l = new Label { Text = c, Name = "Caption" + c.Replace(" ", "").Replace("/", ""), MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
            _captions[c] = l; AddChild(l);
        }
        _square = new PickArea(this, PickArea.Part.Square) { Name = "PickerSquare" };
        _hue = new PickArea(this, PickArea.Part.Hue) { Name = "PickerHue" };
        _alpha = new PickArea(this, PickArea.Part.Alpha) { Name = "PickerAlpha" };
        AddChild(_square); AddChild(_hue); AddChild(_alpha);
        _hex.TextChanged += t => { if (ColourValue.TryParseHex(t, out var c)) { _typing = true; SetColour(c, fromHex: true); _typing = false; } Paint(); };
        _hex.TextSubmitted += t => { if (ColourValue.TryParseHex(t, out var c)) SetColour(c); _hex.Text = ColourValue.Hex(NewColour); };
        _hex.FocusExited += () => _hex.Text = ColourValue.Hex(NewColour);
        AddChild(_hex);
        for (int i = 0; i < _presets.Length; i++) { int k = i; _presets[i] = new Swatch(() => ColourValue.PickerPresets[k], c => SetColour(c)) { Name = "Preset" + i }; AddChild(_presets[i]); }
        for (int i = 0; i < _last.Length; i++) { int k = i; _last[i] = new Swatch(() => k < _recent().Count ? _recent()[k] : null, c => SetColour(c)) { Name = "Last" + i }; AddChild(_last[i]); }
        _ok = UiKit.SteelButton("OK", Accept, "Keeps this colour", "PickerOk", minHeight: 40);
        _cancel = UiKit.SteelButton("Cancel", Cancel, "Puts the colour back as it was (Esc)", "PickerCancel", minHeight: 40);
        AddChild(_ok); AddChild(_cancel);
        Resized += Layout;
    }

    /// <summary>
    /// Opens the picker on <paramref name="current"/> under <paramref name="title"/> (e.g. CROSSHAIR COLOUR). <paramref name="preview"/> gets every change (and the old colour back on CANCEL),
    /// <paramref name="accept"/> the colour on OK. Without <paramref name="alpha"/> the alpha bar rests and the colour stays opaque.
    /// </summary>
    public void Open(string title, uint current, Action<uint> preview, Action<uint> accept, Action? cancel = null, bool alpha = true)
    {
        _title.Text = title.ToUpperInvariant();
        _current = current; _preview = preview; _accept = accept; _cancelled = cancel; _alphaOn = alpha;
        var (h, s, v) = ColourValue.ToHsv(current);
        _h = h; _s = s; _v = v; _a = ColourValue.A(current) / 255f;
        _exact = current;
        _alpha.Visible = true; _alpha.FocusMode = alpha ? FocusModeEnum.All : FocusModeEnum.None; _alpha.Modulate = alpha ? Colors.White : new Color(1f, 1f, 1f, 0.35f);
        _hex.Text = ColourValue.Hex(NewColour);
        Visible = true;
        Style();
        Layout();
        Paint();
        Wire();
        _square.FocusLater();
    }

    /// <summary>OK: the colour is kept and remembered.</summary>
    public void Accept()
    {
        if (!Visible) return;
        if (ColourValue.TryParseHex(_hex.Text, out var typed) && typed != NewColour) SetColour(typed);
        uint c = NewColour;
        Visible = false;
        _remember(c);
        _accept?.Invoke(c);
    }

    /// <summary>CANCEL (Esc, pad B): the colour it opened with is put back.</summary>
    public void Cancel()
    {
        if (!Visible) return;
        Visible = false;
        _preview?.Invoke(_current);
        _cancelled?.Invoke();
    }

    void SetColour(uint c, bool fromHex = false)
    {
        var (h, s, v) = ColourValue.ToHsv(c);
        if (s > 1e-4f && v > 1e-4f) _h = h;   // a grey or black keeps the hue the bar shows
        if (v > 1e-4f) _s = s;
        _v = v; _a = _alphaOn ? ColourValue.A(c) / 255f : 1f;
        _exact = c;
        Changed(fromHex);
    }

    void Changed(bool fromHex = false)
    {
        if (!fromHex && !_typing) _hex.Text = ColourValue.Hex(NewColour);
        Paint();
        _preview?.Invoke(NewColour);
    }

    void Paint()
    {
        QueueRedraw(); _square.QueueRedraw(); _hue.QueueRedraw(); _alpha.QueueRedraw();
        foreach (var s in _presets) s.QueueRedraw();
        foreach (var s in _last) s.Refresh();
    }

    public override void _Input(InputEvent e)
    {
        if (!IsVisibleInTree()) return;
        if (PadHost.IsBack(e))
        {
            GetViewport().SetInputAsHandled();
            if (GetViewport().GuiGetFocusOwner() is PickArea { Adjusting: true } area) { area.Adjusting = false; area.QueueRedraw(); return; }
            Cancel();
        }
    }

    // ---- layout and look ----

    float K => Mathf.Min(Size.X / DesignW, Size.Y / DesignH);

    Rect2 D(float x, float y, float w, float h) { float k = K; var o = (Size - new Vector2(DesignW, DesignH) * k) / 2f; return new Rect2(o + new Vector2(x, y) * k, new Vector2(w, h) * k); }

    void Place(Control c, Rect2 r) { c.Position = r.Position; c.Size = r.Size; }

    void Style()
    {
        var font = UiKit.ConceptFont();
        _title.AddThemeFontOverride("font", font); _title.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Label)); _title.AddThemeColorOverride("font_color", new Color(0.93f, 0.92f, 0.89f));
        foreach (var l in _captions.Values) { l.AddThemeFontOverride("font", font); l.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Caption)); l.AddThemeColorOverride("font_color", Steel.TextDim); }
        _note.AddThemeFontOverride("font", font); _note.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Caption)); _note.AddThemeColorOverride("font_color", Steel.TextDim);
        _hex.AddThemeFontOverride("font", font); _hex.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Value));
        foreach (var (name, colour) in new[] { ("font_color", new Color(0.93f, 0.92f, 0.89f)), ("font_uneditable_color", Steel.TextDim), ("caret_color", Steel.GoldHi), ("selection_color", new Color(0.66f, 0.40f, 0.07f, 0.7f)) }) _hex.AddThemeColorOverride(name, colour);
        StyleBoxFlat Field(Color edge) => new() { BgColor = new Color(0.02f, 0.02f, 0.02f, 0.96f), BorderColor = edge, BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2, ContentMarginLeft = 14, ContentMarginRight = 10 };
        _hex.AddThemeStyleboxOverride("normal", Field(new Color(0.42f, 0.42f, 0.40f)));
        _hex.AddThemeStyleboxOverride("focus", Field(Steel.Gold));
        foreach (var (b, gold) in new[] { (_ok, true), (_cancel, false) })
        {
            b.CustomMinimumSize = Vector2.Zero;
            b.AddThemeFontOverride("font", font); b.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Plate));
            float s = K * 0.53f;   // the plates' art at about the Options page's scale (the page's 465-high reference over this panel's 514)
            if (PaintedButtons.Apply(b, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(3, 4, 3, 4), new PaintedButtons.Pad(3, 4, 3, 5), s, true, paintedText: false, goldRest: gold, noGlow: false))
            {
                var light = new Color(0.84f, 0.83f, 0.80f); var dark = new Color(0.10f, 0.06f, 0.02f);
                foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color" }) b.AddThemeColorOverride(c, gold ? dark : light);
                foreach (var c in new[] { "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, dark);
            }
        }
    }

    void Layout()
    {
        if (!Visible) return;
        Place(_title, D(24, 6, 600, 50));
        Place(_square, D(20, 78, 304, 304));
        Place(_hue, D(342, 78, 38, 304));
        Place(_alpha, D(398, 78, 38, 304));
        Place(_captions["SATURATION / BRIGHTNESS"], D(22, 388, 300, 26));
        Place(_captions["HUE"], D(334, 388, 54, 26)); _captions["HUE"].HorizontalAlignment = HorizontalAlignment.Center;
        Place(_captions["ALPHA"], D(390, 388, 54, 26)); _captions["ALPHA"].HorizontalAlignment = HorizontalAlignment.Center;
        Place(_captions["NEW"], D(467, 78, 132, 26));
        Place(_captions["CURRENT"], D(617, 78, 132, 26));
        Place(_captions["HEX"], D(467, 180, 200, 26));
        Place(_hex, D(466, 208, 284, 48));
        Place(_captions["PRESETS"], D(467, 268, 200, 26));
        Place(_captions["LAST 8"], D(467, 338, 200, 26));
        for (int i = 0; i < 8; i++) Place(_presets[i], D(467 + 36 * i, 296, 30, 30));
        for (int i = 0; i < _last.Length; i++) Place(_last[i], D(467 + 36 * i, 366, 30, 30));
        Place(_note, D(22, 446, 420, 34));
        Place(_ok, D(458, 440, 150, 48));
        Place(_cancel, D(626, 440, 188, 48));
        _hex.AddThemeConstantOverride("minimum_character_width", 0);
        QueueRedraw();
    }

    /// <summary>The focus moves between the parts with the arrows and never leaves the picker.</summary>
    void Wire()
    {
        void N(Control c, Control? left, Control? right, Control? up, Control? down)
        {
            c.FocusNeighborLeft = c.GetPathTo(left ?? c); c.FocusNeighborRight = c.GetPathTo(right ?? c);
            c.FocusNeighborTop = c.GetPathTo(up ?? c); c.FocusNeighborBottom = c.GetPathTo(down ?? c);
            c.FocusNext = c.GetPathTo(right ?? down ?? c); c.FocusPrevious = c.GetPathTo(left ?? up ?? c);
        }
        Control alphaOrHue = _alphaOn ? _alpha : _hue;
        var lasts = new List<Swatch>();
        foreach (var s in _last) if (s.FocusMode != FocusModeEnum.None) lasts.Add(s);
        N(_square, null, _hue, null, _ok);
        N(_hue, _square, _alphaOn ? _alpha : _hex, null, _ok);
        if (_alphaOn) N(_alpha, _hue, _hex, null, _ok);
        N(_hex, alphaOrHue, null, null, _presets[0]);
        for (int i = 0; i < 8; i++)
            N(_presets[i], i == 0 ? alphaOrHue : _presets[i - 1], i == 7 ? null : _presets[i + 1], _hex, i < lasts.Count ? lasts[i] : lasts.Count > 0 ? lasts[^1] : _ok);
        for (int i = 0; i < lasts.Count; i++)
            N(lasts[i], i == 0 ? alphaOrHue : lasts[i - 1], i == lasts.Count - 1 ? null : lasts[i + 1], _presets[Math.Min(i, 7)], _ok);
        Control above = lasts.Count > 0 ? lasts[0] : _presets[0];
        N(_ok, _square, _cancel, above, null);
        N(_cancel, _ok, null, lasts.Count > 0 ? lasts[^1] : _presets[7], null);
    }

    public override void _Draw()
    {
        // The panel: a dark recess with a steel edge, the header's rule under the title, the NEW and CURRENT chips.
        var all = new Rect2(Vector2.Zero, Size);
        DrawRect(all, new Color(0.035f, 0.033f, 0.03f, 0.985f));
        DrawRect(all, new Color(0.36f, 0.35f, 0.33f), false, 2f);
        var rule = D(0, 58, DesignW, 2); DrawRect(new Rect2(new Vector2(2f, rule.Position.Y), new Vector2(Size.X - 4f, Mathf.Max(1f, rule.Size.Y))), new Color(0.30f, 0.29f, 0.27f));
        Chip(D(467, 106, 132, 58), NewColour);
        Chip(D(617, 106, 132, 58), _current);
    }

    void Chip(Rect2 r, uint c)
    {
        Checker(this, r, Mathf.Max(4f, r.Size.Y / 6f));
        var (cr, cg, cb, ca) = ColourValue.Floats(c);
        DrawRect(r, new Color(cr, cg, cb, ca));
        DrawRect(r, new Color(0.30f, 0.29f, 0.27f), false, 1f);
    }

    /// <summary>A grey checkerboard (under a colour with alpha).</summary>
    internal static void Checker(CanvasItem ci, Rect2 r, float cell)
    {
        ci.DrawRect(r, new Color(0.62f, 0.62f, 0.62f));
        int nx = Mathf.CeilToInt(r.Size.X / cell), ny = Mathf.CeilToInt(r.Size.Y / cell);
        for (int y = 0; y < ny; y++)
            for (int x = (y & 1); x < nx; x += 2)
            {
                var p = r.Position + new Vector2(x * cell, y * cell);
                ci.DrawRect(new Rect2(p, new Vector2(Mathf.Min(cell, r.End.X - p.X), Mathf.Min(cell, r.End.Y - p.Y))), new Color(0.40f, 0.40f, 0.40f));
            }
    }

    // ---- the square and the bars ----

    /// <summary>The saturation / brightness square, the hue bar or the alpha bar: drawn, dragged with the mouse, adjusted with the arrows after Enter / A.</summary>
    sealed partial class PickArea : Control
    {
        public enum Part { Square, Hue, Alpha }
        readonly ColourPicker _p;
        readonly Part _part;
        bool _drag;
        public bool Adjusting;

        public PickArea(ColourPicker p, Part part)
        {
            _p = p; _part = part;
            FocusMode = FocusModeEnum.All; MouseFilter = MouseFilterEnum.Stop;
            FocusEntered += QueueRedraw; FocusExited += () => { Adjusting = false; QueueRedraw(); };
        }

        public override void _GuiInput(InputEvent e)
        {
            switch (e)
            {
                case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb:
                    _drag = mb.Pressed; if (mb.Pressed) { GrabFocus(); Pick(mb.Position); } AcceptEvent(); return;
                case InputEventMouseMotion mm when _drag:
                    Pick(mm.Position); AcceptEvent(); return;
            }
            if (e.IsActionPressed("ui_accept")) { Adjusting = !Adjusting; QueueRedraw(); AcceptEvent(); return; }
            if (!Adjusting) return;
            float step = 1f / 100f;
            int dx = e.IsActionPressed("ui_right", true) ? 1 : e.IsActionPressed("ui_left", true) ? -1 : 0, dy = e.IsActionPressed("ui_down", true) ? 1 : e.IsActionPressed("ui_up", true) ? -1 : 0;
            if (dx == 0 && dy == 0) return;
            switch (_part)
            {
                case Part.Square: _p._s = Math.Clamp(_p._s + dx * step, 0f, 1f); _p._v = Math.Clamp(_p._v - dy * step, 0f, 1f); break;
                case Part.Hue: _p._h = ((_p._h - (dy != 0 ? dy : -dx) * step) % 1f + 1f) % 1f; break;
                default: _p._a = Math.Clamp(_p._a - (dy != 0 ? dy : -dx) * step, 0f, 1f); break;
            }
            _p._exact = null;
            _p.Changed();
            AcceptEvent();
        }

        void Pick(Vector2 at)
        {
            float x = Math.Clamp(at.X / Mathf.Max(1f, Size.X), 0f, 1f), y = Math.Clamp(at.Y / Mathf.Max(1f, Size.Y), 0f, 1f);
            switch (_part)
            {
                case Part.Square: _p._s = x; _p._v = 1f - y; break;
                case Part.Hue: _p._h = Math.Min(0.99999f, 1f - y); break;
                default: _p._a = 1f - y; break;
            }
            _p._exact = null;
            _p.Changed();
        }

        static Color C(uint c) { var (r, g, b, a) = ColourValue.Floats(c); return new Color(r, g, b, a); }

        public override void _Draw()
        {
            var r = new Rect2(Vector2.Zero, Size);
            Vector2 tl = r.Position, tr = new(r.End.X, r.Position.Y), br = r.End, bl = new(r.Position.X, r.End.Y);
            bool hot = HasFocus();
            var gold = Steel.Gold;
            switch (_part)
            {
                case Part.Square:
                {
                    var hueC = C(ColourValue.FromHsv(_p._h, 1f, 1f));
                    DrawPolygon([tl, tr, br, bl], [Colors.White, hueC, hueC, Colors.White]);
                    DrawPolygon([tl, tr, br, bl], [new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), Colors.Black, Colors.Black]);
                    var m = new Vector2(_p._s * Size.X, (1f - _p._v) * Size.Y);
                    float rad = Mathf.Max(5f, Size.X * 0.022f);
                    DrawArc(m, rad + 1.5f, 0f, Mathf.Tau, 24, Colors.Black, 2f, true);
                    DrawArc(m, rad, 0f, Mathf.Tau, 24, Adjusting ? gold : Colors.White, 2f, true);
                    break;
                }
                case Part.Hue:
                {
                    int n = 6;
                    for (int i = 0; i < n; i++)
                    {
                        float y0 = Size.Y * i / n, y1 = Size.Y * (i + 1) / n;
                        Color c0 = C(ColourValue.FromHsv(1f - (float)i / n, 1f, 1f)), c1 = C(ColourValue.FromHsv(1f - (float)(i + 1) / n + (i == n - 1 ? 0.00001f : 0f), 1f, 1f));
                        DrawPolygon([new(0, y0), new(Size.X, y0), new(Size.X, y1), new(0, y1)], [c0, c0, c1, c1]);
                    }
                    Handle((1f - _p._h) * Size.Y);
                    break;
                }
                default:
                {
                    Checker(this, r, Mathf.Max(4f, Size.X / 4f));
                    var (cr, cg, cb, _) = ColourValue.Floats(ColourValue.FromHsv(_p._h, _p._s, _p._v));
                    DrawPolygon([tl, tr, br, bl], [new Color(cr, cg, cb, 1f), new Color(cr, cg, cb, 1f), new Color(cr, cg, cb, 0f), new Color(cr, cg, cb, 0f)]);
                    Handle((1f - _p._a) * Size.Y);
                    break;
                }
            }
            DrawRect(r, hot ? gold : new Color(0.30f, 0.29f, 0.27f), false, hot ? 2f : 1f);
        }

        void Handle(float y)
        {
            float h = Mathf.Max(5f, Size.X * 0.16f);
            var rect = new Rect2(-3f, Mathf.Clamp(y, 0f, Size.Y) - h / 2f, Size.X + 6f, h);
            DrawRect(rect, Colors.Black, false, 3f);
            DrawRect(rect, Adjusting ? Steel.Gold : Colors.White, false, 1.5f);
        }
    }

    /// <summary>One preset or recent-colour square: a click, Enter or A picks it. An empty recent slot is drawn dim and takes no focus.</summary>
    sealed partial class Swatch : Button
    {
        readonly Func<uint?> _colour;

        public Swatch(Func<uint?> colour, Action<uint> pick)
        {
            _colour = colour;
            FocusMode = FocusModeEnum.All; Flat = true; Text = "";
            foreach (var s in new[] { "normal", "hover", "pressed", "focus", "disabled", "hover_pressed" }) AddThemeStyleboxOverride(s, new StyleBoxEmpty());
            Pressed += () => { if (_colour() is { } c) pick(c); };
            FocusEntered += QueueRedraw; FocusExited += QueueRedraw; MouseEntered += QueueRedraw; MouseExited += QueueRedraw;
        }

        /// <summary>Takes the focus only when it holds a colour.</summary>
        public void Refresh() { FocusMode = _colour() is null ? FocusModeEnum.None : FocusModeEnum.All; Disabled = _colour() is null; QueueRedraw(); }

        public override void _Draw()
        {
            var r = new Rect2(Vector2.Zero, Size);
            if (_colour() is not { } c) { DrawRect(r, new Color(0.08f, 0.08f, 0.075f)); DrawRect(r, new Color(0.22f, 0.21f, 0.20f), false, 1f); return; }
            Checker(this, r, Mathf.Max(3f, Size.X / 4f));
            var (cr, cg, cb, ca) = ColourValue.Floats(c);
            DrawRect(r, new Color(cr, cg, cb, ca));
            bool hot = HasFocus() || IsHovered();
            DrawRect(r, hot ? Steel.GoldHi : new Color(0.30f, 0.29f, 0.27f), false, hot ? 2.5f : 1f);
        }
    }
}

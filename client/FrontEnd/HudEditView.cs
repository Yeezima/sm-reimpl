using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>
/// HUD edit mode (owner 2026-12-01, mockup r2 06a / 06b, approved; ours): the HUD tab's EDIT LAYOUT. In a match it opens over the live game; from the menu over a sample frame that shows every element
/// (a real <see cref="Hud"/> fed sample data). Drag a movable part (vitals, score box, weapon box, match bar, prompts, kill feed) to move it; its corner handle sizes it; name tags, point markers, hit markers
/// and damage direction are size-only (dashed boxes). Moves snap to a 60-unit grid, the centre lines, the screen edges and the other parts' edges (a cyan guide says which); Shift turns snapping off. The
/// selected part's panel has RESET and its size; the bar has RESET ALL, CANCEL and DONE (Esc cancels, Enter is DONE); the bar drops to the bottom while a drag passes under it. Parts stay inside the screen;
/// a drop is stored relative to the nearest screen edges (<see cref="HudLayout.Anchor"/>). While open the HUD draws the working layout (<see cref="HudOptions.Preview"/>); DONE saves it into the settings
/// (and so into the profile and share code), CANCEL drops it.
/// </summary>
public sealed partial class HudEditView : Control
{
    static readonly HudPart[] Movable = [HudPart.Vitals, HudPart.ScoreBox, HudPart.WeaponBox, HudPart.MatchBar, HudPart.Prompts, HudPart.KillFeed];
    static readonly HudPart[] SizeOnly = [HudPart.NameTags, HudPart.PointMarkers, HudPart.HitMarkers, HudPart.DamageDirection];
    const float BarHeight = 58f, Handle = 14f;
    static readonly Color Line = new(0.88f, 0.86f, 0.78f, 0.85f), Gold = new(0.98f, 0.80f, 0.30f), Cyan = new(0.25f, 0.92f, 1f), Ink = new(0.93f, 0.92f, 0.89f);

    readonly bool _inMatch;
    readonly Action _closed;
    readonly HudSettings _original;
    HudSettings _work;
    CanvasLayer? _layer;
    Hud? _sample;
    ColorRect? _backdrop;
    HudPart? _selected, _drag;
    bool _resizing;
    Vector2 _dragFrom;
    HudRect _dragBox;
    List<HudSnap> _guides = new();
    double _time, _hitAt;
    readonly Control _bar = new() { Name = "EditBar", MouseFilter = MouseFilterEnum.Stop };
    readonly Label _title = new() { Name = "EditTitle", Text = "EDIT HUD LAYOUT", VerticalAlignment = VerticalAlignment.Center };
    readonly Label _hint = new() { Name = "EditHint", VerticalAlignment = VerticalAlignment.Center, ClipText = true };
    readonly Button _resetAll, _cancel, _done;
    readonly Control _panel = new() { Name = "PartPanel", MouseFilter = MouseFilterEnum.Stop, Visible = false };
    readonly Label _panelName = new() { Name = "PartName", VerticalAlignment = VerticalAlignment.Center }, _panelSize = new() { Name = "PartSize", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _reset, _minus, _plus;

    /// <summary>The layout being edited (the self-test and the screenshot aid read it).</summary>
    public HudSettings Working => _work;

    HudEditView(bool inMatch, string? gameDir, Action closed, ContentExtras content)
    {
        Name = "HudEditView";
        _inMatch = inMatch; _closed = closed;
        _original = HudOptions.Current; _work = _original;
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.All;
        SetAnchorsPreset(LayoutPreset.FullRect);
        if (!inMatch)
        {
            // The sample frame: a dark stand-in for the game behind a real HUD fed every element.
            // (Both go under the view, in its layer: the view's own drawing, the boxes and guides, stays on top; Open adds them.)
            _backdrop = new ColorRect { Name = "SampleBackdrop", Color = new Color(0.05f, 0.055f, 0.06f, 0.86f), MouseFilter = MouseFilterEnum.Ignore };
            _backdrop.SetAnchorsPreset(LayoutPreset.FullRect);
            // seize-point-hud-1208 review M1: the point icons follow the run's content profile (faithful: ORIGINAL only); Content stays none so added content's HUD hooks stay off in the sample.
            _sample = new Hud { GameDir = gameDir, Name = "SampleHud", PointsFaithful = PointHudRules.Faithful(content) };
        }
        _hint.Text = HintText(inMatch);
        _resetAll = Plate("Reset all", ResetAll, "EditResetAll", false);
        _cancel = Plate("Cancel", Cancel, "EditCancel", false);
        _done = Plate("Done", Done, "EditDone", true);
        foreach (var c in new Control[] { _title, _hint, _resetAll, _cancel, _done }) _bar.AddChild(c);
        _reset = Plate("Reset", ResetSelected, "PartReset", false);
        _minus = Plate("-", () => StepSelected(-1), "PartMinus", false);
        _plus = Plate("+", () => StepSelected(1), "PartPlus", false);
        foreach (var c in new Control[] { _panelName, _reset, _minus, _panelSize, _plus }) _panel.AddChild(c);
        AddChild(_bar); AddChild(_panel);
        _bar.Draw += () => _bar.DrawRect(new Rect2(Vector2.Zero, _bar.Size), new Color(0.015f, 0.015f, 0.016f, 0.92f));
        _panel.Draw += () => { var r = new Rect2(Vector2.Zero, _panel.Size); _panel.DrawRect(r, new Color(0.02f, 0.02f, 0.022f, 0.94f)); _panel.DrawRect(r.Grow(-1f), Gold, false, 2f); };
        HudOptions.Preview(_work);
    }

    /// <summary>Opens edit mode over everything (its own layer on the window's root); <paramref name="closed"/> runs after DONE or CANCEL.</summary>
    public static HudEditView Open(Node from, bool inMatch, string? gameDir, Action closed, ContentExtras content)
    {
        var view = new HudEditView(inMatch, gameDir, closed, content);
        var layer = new CanvasLayer { Name = "HudEditLayer", Layer = 70 };
        var root = new Control { Name = "HudEditRoot", Theme = UiKit.Theme, MouseFilter = MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        if (view._backdrop is not null) root.AddChild(view._backdrop);
        if (view._sample is not null) root.AddChild(view._sample);
        root.AddChild(view);
        layer.AddChild(root);
        view._layer = layer;
        from.GetTree().Root.AddChild(layer);
        // Review M1: the layer lives on the window's root, so it goes with its owner (respawn, disconnect, back to the menu): the working layout is dropped and the owner's callback never runs.
        Action gone = view.Abandon;
        from.TreeExiting += gone;
        view._unhook = () => { if (IsInstanceValid(from)) from.TreeExiting -= gone; };
        view.CallDeferred(Control.MethodName.GrabFocus);
        GD.Print($"hud edit mode: open ({(inMatch ? "live match" : "sample frame")})");
        return view;
    }

    /// <summary>
    /// The bar's hint. classic-ui-1210 M5 (owner 2026-12-10, "make all of the text consistent throughout the options"): the ramp's small level in sentence case; capitals as before under
    /// <c>--old-menu-text</c>.
    /// </summary>
    internal static string HintText(bool inMatch)
    {
        if (UiText.Old) return (inMatch ? "LIVE MATCH." : "SAMPLE FRAME: EVERY ELEMENT SHOWN.") + "   DRAG TO MOVE.   CORNER HANDLE: SIZE.   HOLD SHIFT: NO SNAPPING.";
        return "Drag to move.  Corner handle: size.  Shift: no snapping.";   // the same in a match and over the sample frame (review C1: a leading live-match note ran past the bar's room at 16:9); the self-test checks it fits
    }

    Button Plate(string text, Action press, string name, bool gold)
    {
        var b = UiKit.SteelButton(text, press, null, name, minHeight: 40);
        b.SetMeta("hud_gold", gold);
        return b;
    }

    // ---- geometry ----

    float K => Size.Y > 0f ? Size.Y / HudLayout.RefHeight : 1f;
    float Vw => Size.X / K;
    Vector2 ToVirtual(Vector2 p) => p / K;
    Rect2 ToScreen(HudRect r) => new(r.X * K, r.Y * K, r.W * K, r.H * K);

    HudPlacement Placement(HudPart p) => HudLayout.Place(p, _work.Part(p), _work.PartScale(p), Vw, HudLayout.RefHeight, _work.FeedLines);
    HudRect BoxOf(HudPart p) => Placement(p).Box;

    /// <summary>The corner handle: at the top corner away from the screen edge the part is held to (a right-held part's on its left).</summary>
    HudRect HandleOf(HudPart p)
    {
        var b = BoxOf(p);
        var l = _work.Part(p);
        float ax = l.Moved ? l.Ax : HudLayout.Def(p).Ax;
        float hx = ax >= 1f ? b.X : b.Right;
        return new HudRect(hx - Handle / 2f, b.Y - Handle / 2f, Handle, Handle);
    }

    static bool Inside(HudRect r, Vector2 v) => v.X >= r.X && v.X <= r.Right && v.Y >= r.Y && v.Y <= r.Bottom;

    HudPart? Hit(Vector2 v, out bool handle)
    {
        handle = false;
        var order = new List<HudPart>();
        if (_selected is { } sel) order.Add(sel);
        order.AddRange(SizeOnly); order.AddRange(Movable.Reverse());
        foreach (var p in order) if (Inside(Grow(HandleOf(p), 4f), v)) { handle = true; return p; }
        foreach (var p in order) if (HudLayout.Def(p).Movable && Inside(BoxOf(p), v)) return p;
        return null;
    }

    static HudRect Grow(HudRect r, float d) => new(r.X - d, r.Y - d, r.W + 2f * d, r.H + 2f * d);

    // ---- input ----

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } down:
            {
                var v = ToVirtual(down.Position);
                var part = Hit(v, out bool handle);
                _selected = part;
                if (part is { } p)
                {
                    _drag = p; _resizing = handle || !HudLayout.Def(p).Movable;
                    if (!handle && !HudLayout.Def(p).Movable) _drag = null;   // a size-only part moves only by its handle
                    _dragFrom = v; _dragBox = BoxOf(p);
                }
                AcceptEvent(); Refresh();
                break;
            }
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }:
                if (_drag is not null) { _drag = null; _guides.Clear(); Refresh(); }
                AcceptEvent();
                break;
            case InputEventMouseMotion motion when _drag is { } p:
            {
                var v = ToVirtual(motion.Position);
                bool snap = !Input.IsKeyPressed(Key.Shift);
                if (_resizing) Resize(p, v);
                else MoveTo(p, _dragBox.X + v.X - _dragFrom.X, _dragBox.Y + v.Y - _dragFrom.Y, snap);
                AcceptEvent();
                break;
            }
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } key || !IsVisibleInTree()) return;
        switch (key.Keycode)
        {
            case Key.Escape: Cancel(); break;
            case Key.Enter or Key.KpEnter: Done(); break;
            case Key.Left or Key.Right or Key.Up or Key.Down when _selected is { } p && HudLayout.Def(p).Movable:
            {
                float step = key.ShiftPressed ? 10f : 1f;
                var b = BoxOf(p);
                float dx = key.Keycode == Key.Left ? -step : key.Keycode == Key.Right ? step : 0f, dy = key.Keycode == Key.Up ? -step : key.Keycode == Key.Down ? step : 0f;
                MoveTo(p, b.X + dx, b.Y + dy, false);
                break;
            }
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }

    /// <summary>Screenshot aid: the weapon box picked up and held where its bottom edge snaps level with the match bar's (the drag's guide and the WAS HERE outline show).</summary>
    public void DemoDrag()
    {
        var p = HudPart.WeaponBox;
        _selected = p; _drag = p; _resizing = false;
        _dragBox = BoxOf(p);
        var bar = BoxOf(HudPart.MatchBar);
        _dragFrom = new Vector2(_dragBox.CentreX, _dragBox.CentreY);
        MoveTo(p, Vw / 2f + 60f, bar.Bottom - _dragBox.H + 4f, true);
        GD.Print($"hud edit mode: demo drag (guides {string.Join(", ", _guides.Select(g => g.Reason))})");
    }

    /// <summary>Moves a part's box to (<paramref name="x"/>, <paramref name="y"/>) (snapped unless Shift), kept inside the screen, stored relative to the nearest edges.</summary>
    public void MoveTo(HudPart p, float x, float y, bool snap)
    {
        var b = BoxOf(p);
        _guides.Clear();
        if (snap)
        {
            var others = Movable.Where(o => o != p && _work.PartShown(o)).Select(BoxOf).ToList();
            var (sx, sy, guides) = HudLayout.Snap(x, y, b.W, b.H, others, Vw);
            x = sx; y = sy; _guides = guides;
        }
        var box = HudLayout.Clamp(new HudRect(x, y, b.W, b.H), Vw);
        _work = _work.WithPart(p, HudLayout.Anchor(box, Vw, HudLayout.RefHeight, _work.Part(p).Scale));
        HudOptions.Preview(_work);
        Refresh();
    }

    void Resize(HudPart p, Vector2 v)
    {
        var b = BoxOf(p);
        var l = _work.Part(p);
        float ax = l.Moved ? l.Ax : HudLayout.Def(p).Ax;
        // The edge away from the handle stays; a centre-held part grows both ways, so its width is twice the distance from its centre.
        float w = ax >= 1f ? b.Right - v.X : ax <= 0f ? v.X - b.X : 2f * MathF.Abs(v.X - b.CentreX);
        SetScale(p, HudLayout.ScaleFromWidth(p, MathF.Max(8f, w), _work.Scale, Vw, HudLayout.RefHeight, _work.FeedLines));
    }

    void SetScale(HudPart p, float scale)
    {
        _work = _work.WithPartScale(p, scale);
        HudOptions.Preview(_work);
        Refresh();
    }

    void StepSelected(int dir)
    {
        if (_selected is not { } p) return;
        SetScale(p, _work.Part(p).Scale + dir * HudSettings.PartScaleStep);
    }

    void ResetSelected()
    {
        if (_selected is not { } p) return;
        _work = _work.WithPart(p, HudPartLayout.Default);
        HudOptions.Preview(_work);
        Refresh();
    }

    void ResetAll()
    {
        _work = _work.WithLayoutReset();
        HudOptions.Preview(_work);
        Refresh();
    }

    void Done()
    {
        HudOptions.Preview(null);
        HudOptions.Set(_ => _work);
        GD.Print("hud edit mode: done (layout saved)");
        Close();
    }

    void Cancel()
    {
        HudOptions.Preview(null);
        GD.Print("hud edit mode: cancelled");
        Close();
    }

    void Close()
    {
        _finished = true;
        Unhook();
        if (_layer is not null && IsInstanceValid(_layer)) _layer.QueueFree();
        _closed();
    }

    /// <summary>The owner left the tree under edit mode: the layout is dropped, the layer freed, no callback (it would reach a freed object).</summary>
    void Abandon()
    {
        Unhook();
        if (!_finished && IsInstanceValid(this)) { _finished = true; HudOptions.Preview(null); GD.Print("hud edit mode: closed with its owner (layout dropped)"); }
        if (_layer is not null && IsInstanceValid(_layer)) _layer.QueueFree();
    }

    void Unhook() { var u = _unhook; _unhook = null; u?.Invoke(); }

    Action? _unhook;
    bool _finished;

    /// <summary>Left without DONE or CANCEL (the match ended under it): the working layout is dropped.</summary>
    public override void _ExitTree() { if (!_finished) { HudOptions.Preview(null); _finished = true; } }

    // ---- per frame ----

    public override void _Process(double delta)
    {
        _time += delta;
        if (_sample is not null) FillSample();
        Place();
        QueueRedraw();
    }

    void Refresh() { Place(); QueueRedraw(); }

    /// <summary>The bar (top, or bottom while a drag passes under it) and the selected part's panel (over its box, or under it near the top).</summary>
    void Place()
    {
        float k = K, w = Size.X;
        bool down = _drag is { } d && BoxOf(d).Y < BarHeight + 8f;
        _bar.Position = new Vector2(0f, down ? Size.Y - BarHeight * k : 0f); _bar.Size = new Vector2(w, BarHeight * k);
        int plateSize = EditText.PlateSize(k);
        EditText.Title(_title, k);
        EditText.Hint(_hint, k);
        _title.Position = new Vector2(26f * k, 0f); _title.Size = new Vector2(250f * k, BarHeight * k);
        float bw = UiText.Old ? 168f * k : MathF.Max(168f * k, new[] { _resetAll, _cancel, _done }.Max(b => EditText.PlateWidth(b, plateSize, EditText.Inset(plateSize)))), bh = UiText.Old ? 38f * k : MathF.Min(BarHeight * k - 10f * k, MathF.Round(1.6f * plateSize)), gap = 14f * k, by = (BarHeight * k - bh) / 2f;
        _done.Position = new Vector2(w - 60f * k - bw, by); _cancel.Position = new Vector2(_done.Position.X - gap - bw, by); _resetAll.Position = new Vector2(_cancel.Position.X - gap - bw, by);
        foreach (var b in new[] { _resetAll, _cancel, _done }) StylePlate(b, new Vector2(bw, bh), plateSize, k);
        // classic-ui-1210 M5: the hint starts one text inset after the bar's name (its measured width), not at a fixed 300.
        float hintX = UiText.Old ? 300f * k : _title.Position.X + EditText.Measure(_title) + 2f * EditText.Inset(plateSize);
        _hint.Position = new Vector2(hintX, 0f); _hint.Size = new Vector2(Mathf.Max(0f, _resetAll.Position.X - hintX - 20f * k), BarHeight * k);
        _bar.QueueRedraw();
        // The selected part's panel.
        if (_selected is { } p && (UiText.Old || _pointsPanel is null || p != HudPart.PointMarkers))   // classic-ui-1210 M5: POINT MARKERS' own panel waits under CAPTURE POINTS (board point-editor); other parts keep theirs (review N1)
        {
            _panel.Visible = true;
            var box = ToScreen(BoxOf(p));
            _pointsButton ??= MakePointsButton();
            bool pointsRoom = p == HudPart.PointMarkers && _pointsPanel is null;   // seize-point-hud-1208: room for POINTS
            _panelName.Text = HudLayout.Def(p).Label; _panelSize.Text = $"{Math.Round(_work.Part(p).Scale * 100f):0}%";
            EditText.PartName(_panelName, plateSize); EditText.PartValue(_panelSize, plateSize);
            float pw, ph;
            if (UiText.Old)
            {
                pw = (pointsRoom ? 640f : 500f) * k; ph = 50f * k;
                _panelName.Position = new Vector2(16f * k, 0f); _panelName.Size = new Vector2(170f * k, ph);
                float sb = 46f * k, rb = 110f * k, bt = (ph - 34f * k) / 2f;
                _reset.Position = new Vector2(190f * k, bt); StylePlate(_reset, new Vector2(rb, 34f * k), plateSize, k);
                _minus.Position = new Vector2(310f * k, bt); StylePlate(_minus, new Vector2(sb, 34f * k), plateSize, k);
                _panelSize.Position = new Vector2(358f * k, 0f); _panelSize.Size = new Vector2(80f * k, ph);
                _plus.Position = new Vector2(446f * k, bt); StylePlate(_plus, new Vector2(sb, 34f * k), plateSize, k);
                _pointsButtonX = 500f * k;
            }
            else
            {
                // classic-ui-1210 M5: laid out along the measured words (the ramp's row and header sizes), one text inset between pieces and at both ends.
                float inset = EditText.Inset(plateSize), bhh = MathF.Round(1.6f * plateSize);
                ph = bhh + inset; float bt = (ph - bhh) / 2f, x = inset;
                float nameW = EditText.Measure(_panelName);
                _panelName.Position = new Vector2(x, 0f); _panelName.Size = new Vector2(nameW + 2f, ph); x += nameW + inset;
                float rw = EditText.PlateWidth(_reset, plateSize, inset), sq = bhh;
                _reset.Position = new Vector2(x, bt); StylePlate(_reset, new Vector2(rw, bhh), plateSize, k); x += rw + inset / 2f;
                _minus.Position = new Vector2(x, bt); StylePlate(_minus, new Vector2(sq, bhh), plateSize, k); x += sq;
                float sizeW = EditText.MeasureText(_panelSize, "100%") + inset;
                _panelSize.Position = new Vector2(x, 0f); _panelSize.Size = new Vector2(sizeW, ph); _panelSize.HorizontalAlignment = HorizontalAlignment.Center; x += sizeW;
                _plus.Position = new Vector2(x, bt); StylePlate(_plus, new Vector2(sq, bhh), plateSize, k); x += sq + inset;
                _pointsButtonX = x;
                if (pointsRoom && _pointsButton is { } pb) x += EditText.PlateWidth(pb, plateSize, inset) + inset;
                pw = x;
            }
            float py = box.Position.Y - ph - 34f * k;
            if (py < (down ? 0f : BarHeight * k) + 4f) py = box.End.Y + 22f * k;
            // classic-ui-1210 M5: never a clamp whose top is under its floor (the measured panel can be wider than a tiny window: the UI self-test's headless one).
            float px = MathF.Max(4f, MathF.Min(box.Position.X, w - pw - 4f));
            _panel.Position = new Vector2(px, MathF.Max(4f, MathF.Min(py, Size.Y - ph - 4f))); _panel.Size = new Vector2(pw, ph);
            _panel.QueueRedraw();
        }
        else _panel.Visible = false;
        PlacePoints(k, plateSize);   // seize-point-hud-1208: the POINTS button and the CAPTURE POINTS panel (HudEditView.Points.cs)
    }

    static void StylePlate(Button b, Vector2 size, int fontSize, float k)
    {
        b.CustomMinimumSize = Vector2.Zero; b.Size = size;
        b.AddThemeFontOverride("font", EditText.PlateFont); b.AddThemeFontSizeOverride("font_size", fontSize);
        if (!UiText.Old) UiText.CentrePlate(b);
        if (Mathf.IsEqualApprox((float)b.GetMeta("edit_k", 0f), k)) return;
        b.SetMeta("edit_k", k);
        bool gold = (bool)b.GetMeta("hud_gold", false);
        float s = k * 2.488f / 1f;   // the Options page's scale at this height (grid px per concept px at 1080p is 2.49)
        if (ConceptArt.Get("opt-plate-blank") is not null && ConceptArt.Get("opt-plate-gold-blank") is not null)
        {
            PaintedButtons.Apply(b, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(3, 4, 3, 4), new PaintedButtons.Pad(3, 4, 3, 5), s, true, paintedText: false, goldRest: gold, noGlow: false);
            var light = new Color(0.84f, 0.83f, 0.80f); var dark = new Color(0.10f, 0.06f, 0.02f);
            foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color" }) b.AddThemeColorOverride(c, gold ? dark : light);
            foreach (var c in new[] { "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, dark);
        }
    }

    // ---- drawing ----

    public override void _Draw()
    {
        float k = K, vw = Vw, vh = HudLayout.RefHeight;
        DrawSetTransformMatrix(new Transform2D(0f, new Vector2(k, k), 0f, Vector2.Zero));
        float px = 1f / k;   // one window pixel in virtual units (crisp lines)
        // The grid and the centre lines.
        var grid = new Color(1f, 1f, 1f, 0.07f);
        for (float x = HudLayout.Grid; x < vw; x += HudLayout.Grid) DrawLine(new Vector2(x, 0f), new Vector2(x, vh), grid, px);
        for (float y = HudLayout.Grid; y < vh; y += HudLayout.Grid) DrawLine(new Vector2(0f, y), new Vector2(vw, y), grid, px);
        Dashed(new Vector2(vw / 2f, 0f), new Vector2(vw / 2f, vh), new Color(Gold, 0.7f), 2f * px, 14f);
        Dashed(new Vector2(0f, vh / 2f), new Vector2(vw, vh / 2f), new Color(Gold, 0.7f), 2f * px, 14f);
        // Where the dragged part was.
        if (_drag is { } dragged && !_resizing)
        {
            DashedRect(_dragBox, new Color(1f, 1f, 1f, 0.55f), 1.5f * px);
            Tag(new Vector2(_dragBox.Right, _dragBox.Y), "WAS HERE", new Color(1f, 1f, 1f, 0.7f), alignRight: true);
        }
        // The size-only parts' samples (damage direction draws its own arc; the others are drawn by the HUD).
        foreach (var p in SizeOnly) DrawPart(p, px);
        foreach (var p in Movable) DrawPart(p, px);
        if (PointsPanelOpen) SampleCaptions(vw);   // classic-ui-1210 M5: what each sample point shows (HudEditView.Points.cs)
        // Snap guides.
        foreach (var g in _guides)
        {
            if (g.Vertical) DrawLine(new Vector2(g.At, 0f), new Vector2(g.At, vh), Cyan, 2f * px);
            else DrawLine(new Vector2(0f, g.At), new Vector2(vw, g.At), Cyan, 2f * px);
        }
        if (_guides.Count > 0 && _drag is { } d2)
        {
            var b = BoxOf(d2);
            var g = _guides[^1];
            var at = g.Vertical ? new Vector2(g.At + 8f, Math.Clamp(b.Bottom + 30f, 80f, vh - 20f)) : new Vector2(Math.Clamp(b.X - 380f, 10f, vw - 260f), g.At + 30f);
            Tag(at, "SNAP: " + g.Reason, Cyan, filled: true);
        }
    }

    void DrawPart(HudPart p, float px)
    {
        var def = HudLayout.Def(p);
        var b = BoxOf(p);
        bool on = _work.PartShown(p), sel = _selected == p;
        var col = sel ? Gold : on ? Line : new Color(0.6f, 0.6f, 0.6f, 0.6f);
        if (p == HudPart.DamageDirection && on) DamageSample(b);
        if (def.Movable) DrawRect(new Rect2(b.X, b.Y, b.W, b.H), col, false, (sel ? 2.5f : 1.5f) * px);
        else DashedRect(b, col, (sel ? 2.5f : 1.5f) * px);
        string label = def.Movable ? $"{def.Label} {Math.Round(_work.Part(p).Scale * 100f):0}%" : $"{def.Label}  SIZE ONLY";
        if (!on) label += "  (OFF)";
        bool tagBelow = b.Y < BarHeight + 30f && def.Movable;
        Tag(tagBelow ? new Vector2(b.X, b.Bottom + 28f) : new Vector2(b.X, b.Y - 4f), label, col);
        // The corner handle.
        var h = HandleOf(p);
        DrawRect(new Rect2(h.X, h.Y, h.W, h.H), sel ? Gold : new Color(0.04f, 0.04f, 0.04f, 0.9f));
        DrawRect(new Rect2(h.X, h.Y, h.W, h.H), sel ? new Color(0.2f, 0.12f, 0f) : Line, false, 1.5f * px);
    }

    /// <summary>The damage direction's sample: the red edge arc at its size (the flash's band).</summary>
    void DamageSample(HudRect b)
    {
        float k = _work.PartScale(HudPart.DamageDirection);
        var c = new Vector2(b.CentreX, b.Bottom + 30f);
        DrawArc(c, 90f, -2.5f, -0.64f, 28, new Color(0.9f, 0.1f, 0.08f, 0.85f), 6f + 8f * k, true);
    }

    void Tag(Vector2 bottomLeft, string text, Color col, bool alignRight = false, bool filled = false)
    {
        // classic-ui-1210 M5: the sample frame's tags at the ramp's tag level (Oswald capitals, 18 units); the row face at 20 units before M5 under --old-menu-text.
        Font font = UiText.Old ? UiKit.ConceptFont() : UiText.HeadFont; int size = UiText.Old ? 20 : UiType.Small;
        if (!UiText.Old) text = text.ToUpperInvariant();
        float w = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X + 14f, h = UiText.Old ? 24f : size + 8f;
        float x = alignRight ? bottomLeft.X - w : bottomLeft.X;
        var r = new Rect2(x, bottomLeft.Y - h, w, h);
        DrawRect(r, filled ? new Color(0.02f, 0.10f, 0.12f, 0.92f) : new Color(0.02f, 0.02f, 0.022f, 0.85f));
        DrawRect(r, col, false, 1.2f / K);
        DrawString(font, new Vector2(x + 7f, UiText.Old ? bottomLeft.Y - 6f : UiText.InkCentreY(font, size, r.Position.Y, h)), text, HorizontalAlignment.Left, -1, size, filled ? Cyan : col == Gold ? Gold : Ink);
    }

    void Dashed(Vector2 a, Vector2 b, Color c, float width, float dash)
    {
        float len = a.DistanceTo(b);
        if (len <= 0f) return;
        var dir = (b - a) / len;
        for (float t = 0f; t < len; t += dash * 2f) DrawLine(a + dir * t, a + dir * MathF.Min(len, t + dash), c, width);
    }

    void DashedRect(HudRect r, Color c, float width)
    {
        Dashed(new Vector2(r.X, r.Y), new Vector2(r.Right, r.Y), c, width, 8f);
        Dashed(new Vector2(r.Right, r.Y), new Vector2(r.Right, r.Bottom), c, width, 8f);
        Dashed(new Vector2(r.Right, r.Bottom), new Vector2(r.X, r.Bottom), c, width, 8f);
        Dashed(new Vector2(r.X, r.Bottom), new Vector2(r.X, r.Y), c, width, 8f);
    }

    // ---- the sample frame ----

    bool _sampleKills;

    /// <summary>Feeds the sample HUD every element: the vitals, the team score (Seize Ground, three points), the weapon box, the kill feed, the warm-up banner, a name tag and the point markers, a hit marker each second.</summary>
    void FillSample()
    {
        var hud = _sample!;
        float k = K, vw = Vw;
        var f = new Hud.Frame
        {
            InGame = true, Alive = true, Health = 786, HealthMax = 1000, Shield = 600, ShieldMax = 1000, OwnTeam = Team.SpaceMarines, Teams = true, OwnScore = 786, EnemyScore = 576, ScoreLimit = 1000,
            Clock = "4:10", Banner = "WARMUP - waiting for both sides", HasWeapon = true, WeaponName = "Bolter", WeaponWargear = "sm_mp_ranged_bolter", Clip = 24, ClipMax = 30, Reserve = 270, ReserveMax = 300,
            HasGrenade = true, GrenadeName = "Frag grenade", GrenadeWargear = "sm_mp_eq_frag_grenade", Grenades = 2, Seize = true, ReticleScale = 1f,
        };
        if (PointsPanelOpen) SamplePoints(f, vw, k);
        string[] letters = PointsPanelOpen ? [] : ["A", "B", "C"];
        Hud.Rel[] owners = [Hud.Rel.Own, Hud.Rel.None, Hud.Rel.Enemy];
        var marker = BoxOf(HudPart.PointMarkers);
        for (int i = 0; i < letters.Length; i++)
            f.Points.Add(new Hud.Point { Letter = letters[i], Owner = owners[i], OwnerTeam = owners[i] == Hud.Rel.Own ? Team.SpaceMarines : owners[i] == Hud.Rel.Enemy ? Team.Chaos : Team.None, Side = Hud.Rel.None, Progress = owners[i] == Hud.Rel.None ? 0f : 1f,
                Screen = new Vector2(marker.CentreX - 66f + 66f * i, marker.Y + 58f) * k, Distance = 30f + 10f * i });
        f.Decorators.Add(new Hud.Decorator { Name = "Heretic Varak", Rel = Hud.Rel.Enemy, Team = Team.Chaos, Screen = new Vector2(BoxOf(HudPart.NameTags).CentreX, BoxOf(HudPart.NameTags).Bottom - 8f) * k, Distance = 12f });
        f.Decorators.Add(new Hud.Decorator { Name = "Brother Titus", Rel = Hud.Rel.Own, Team = Team.SpaceMarines, Screen = new Vector2(vw * 0.25f, 470f) * k, Distance = 14f });
        _ = marker;
        hud.Data = f;
        if (!_sampleKills)
        {
            _sampleKills = true;
            _sampleKillsAt = _time;
            for (int i = 0; i < HudSettings.MaxFeedLines; i++)
                hud.AddKill(i % 2 == 0 ? new Hud.Kill("Brother Cassian", Hud.Rel.Own, "bolter", i == 0 ? "Heretic Varak" : "Heretic Skarn", Hud.Rel.Enemy, "", "sm_mp_ranged_bolter")
                                       : new Hud.Kill("Heretic Malgor", Hud.Rel.Enemy, "chainsword", "Brother Titus", Hud.Rel.Own, "", "sm_mp_melee_chainsword"));
        }
        if (_time - _hitAt > 1.0) { _hitAt = _time; hud.ShowHitMarker(false); }
        // The feed movie keeps a line for its time: the sample's lines are renewed before they go (by elapsed time, at any frame rate; review nit).
        if (_time - _sampleKillsAt >= Math.Max(2.0, _work.FeedSeconds - 0.6)) _sampleKills = false;
    }

    double _sampleKillsAt;
}

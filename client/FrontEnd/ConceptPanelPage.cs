using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;

namespace SmClient.FrontEnd;

/// <summary>
/// The shared page of every menu that is not the main menu, Options or the Armoury (ui/overhaul): the Options frame of the concept (panel 04, <c>overlay-panel.png</c>: the same painted steel, stone and crest, the title plate
/// blank) with the page's title in live text on the plate, taller than the concept's (a vertical slice of the plain interior is mirrored in, so the stone and steel stay continuous) so a long page fits in two columns, and the page's
/// own rows inside it. The rows are the old pages' (same controls, same handlers): <see cref="Style"/> gives them the concept's lettering (<see cref="UiKit.ConceptFont"/>, one size per level), its pill, switch and plate art.
/// Ours (docs/ui-overhaul.md).
/// </summary>
public partial class ConceptPanelPage : UiKit.MenuPage
{
    /// <summary>Overlay geometry in v2 pixels, overlay-local: the picture's size, the rows area's left, top and width, the bottom of the rows area at the concept's height, the title plate.</summary>
    const float OverlayW = 736f, OverlayH = 342f, RowsX = 79.4f, RowsY = 124f, RowsW = 580f, RowsBottom = 262f;
    static readonly Rect2 TitleRect = new(268f, 41f, 198f, 33f);

    /// <summary>The title plate of the shared frame in the picture's own v2 pixels (Options places its live title with it).</summary>
    public static Rect2 TitleRectV2 => TitleRect;
    /// <summary>The picture's width in v2 pixels.</summary>
    public const float FrameW = OverlayW;

    /// <summary>A live title on the frame's plate: the page lettering at the title level, embossed like the painted plate (Options and the panel pages).</summary>
    public static void StyleTitle(Label plate, string text)
    {
        plate.Text = text.ToUpperInvariant(); plate.Visible = true;
        plate.HorizontalAlignment = HorizontalAlignment.Center; plate.VerticalAlignment = VerticalAlignment.Center; plate.MouseFilter = MouseFilterEnum.Ignore;
        plate.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        plate.AddThemeFontOverride("font", UiKit.TitleFace());
        SteelBackdrop.EmbossTitle(plate);
    }

    /// <summary>The title's size: the title level, smaller only when the words do not fit the plate (<paramref name="room"/> px).</summary>
    public static void FitTitle(Label plate, float room)
    {
        var font = UiKit.TitleFace();
        int size = UiType.Px(UiType.Title);
        while (size > 8 && font.GetStringSize(plate.Text, HorizontalAlignment.Left, -1, size).X > room) size--;
        plate.AddThemeFontSizeOverride("font_size", UiType.Snap(size));
        UiText.InkCentre(plate, font, UiType.Snap(size));   // classic-ui-1210 M1: the capitals in the plate's middle
    }

    readonly TextureRect _overlay = new() { Name = "PanelOverlay", MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, TextureFilter = TextureFilterEnum.LinearWithMipmaps };
    readonly ColorRect _dim = new() { Name = "PanelDim", Color = new Color(0f, 0f, 0f, 0.38f), MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _plate = new() { Name = "PanelTitle", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
    readonly int _slices;   // inserted copies of the slice: 0 or 2 (even, so the mirrored joins stay continuous)
    readonly bool _concept;
    float _styledScale; int _styledKey;
    string _titleText = "";

    /// <summary>The frame at the window's scale the last time it was placed (the self-test and the capture read it): px per v2 pixel.</summary>
    public float PanelScale { get; private set; }
    public Rect2 RowsRect => _scroll.GetRect();
    public bool UsesConcept => _concept;

    public ConceptPanelPage(string name, string heading, string? title = null, int slices = 2, float dim = 0.38f) : base(name, heading)
    {
        _slices = slices <= 0 ? 0 : 2;
        _concept = ConceptArt.Get("overlay-panel") is not null;
        _titleText = (title ?? heading).ToUpperInvariant();
        if (!_concept) return;   // without the art the old page stays as it was
        _title.Visible = false; _heading.Visible = false;
        _dim.Color = new Color(0f, 0f, 0f, dim);
        AddChild(_dim); MoveChild(_dim, 0);
        AddChild(_overlay); MoveChild(_overlay, 1);
        _overlay.Texture = PanelFrame.Texture("overlay-panel", _slices);
        _plate.Text = _titleText;
        _plate.AddThemeFontOverride("font", UiKit.TitleFace());
        SteelBackdrop.EmbossTitle(_plate);
        AddChild(_plate);
        _scroll.ClipContents = true;
        _scroll.VerticalScrollMode = ScrollContainer.ScrollMode.Auto;
        Rows.CompactGaps = true; Rows.ColumnGap = 0f;
        MoveChild(_scroll, -1);
    }

    float ExtraV2 => PanelFrame.ExtraV2(_slices);

    /// <summary>How much of the window's height and width the frame may fill (0.95 and 0.96: every page; the approved host boards draw it at 0.996 and 0.975, 1560 x 896 at 1600 x 900).</summary>
    public float FrameFillY { get; set; } = 0.95f;
    public float FrameFillX { get; set; } = 0.96f;

    /// <summary>The frame's extra height (v2 pixels) of the inserted slices: a page laying out its own controls adds it below the rows area's top.</summary>
    protected float FrameExtraV2 => ExtraV2;

    /// <summary>
    /// classic-ui-1210 M1: a page that places its own controls on the frame (<paramref name="R"/> maps a rectangle in the frame picture's v2 pixels to the page; <paramref name="s"/> is the lettering's scale) returns true, and the
    /// shared row styling and docking are skipped. False (every other page): the rows are styled and docked as before.
    /// </summary>
    protected virtual bool PlaceOwn(Func<Rect2, Rect2> R, float s) => false;

    protected override void Place()
    {
        if (_concept is false || _plate is null || _overlay is null) { base.Place(); return; }
        float totalH = OverlayH + ExtraV2;
        float sv = Mathf.Max(0.2f, Mathf.Min(Size.Y * FrameFillY / totalH, Size.X * FrameFillX / OverlayW));
        PanelScale = sv;
        var o = new Vector2((Size.X - OverlayW * sv) / 2f, (Size.Y - totalH * sv) / 2f);
        _sv = sv; _frameOrigin = o;
        _dim.Position = Vector2.Zero; _dim.Size = Size;
        _overlay.Position = o; _overlay.Size = new Vector2(OverlayW, totalH) * sv;
        Rect2 R(Rect2 r) => new(o + r.Position * sv, r.Size * sv);
        var t = R(TitleRect);
        _plate.Position = t.Position; _plate.Size = t.Size;
        float s = sv * 15f / 14f;   // the lettering's units ("grid" pixels: v2 x 14/15)
        FitPlate(s, t.Size.X * 0.92f);
        // The strip under the title (where Options keeps its tabs) carries the page's heading line: where this page is.
        var strip = R(new Rect2(RowsX, 88f, RowsW, 23f));
        bool show = Heading.Length > 0;
        _heading.Visible = show;
        if (show)
        {
            _heading.Position = strip.Position; _heading.Size = strip.Size;
            _heading.VerticalAlignment = VerticalAlignment.Center; _heading.HorizontalAlignment = CentredHeading ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            _heading.AddThemeFontOverride("font", UiKit.TitleFace());   // classic-ui-1210 M1: the one header style (Oswald capitals, 25 px gold at 1600 x 900)
            _heading.AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Header));
            _heading.AddThemeColorOverride("font_color", UiText.Header);
            _heading.ClipText = true;
        }
        var rows = R(new Rect2(RowsX, RowsY, RowsW, RowsBottom - RowsY + ExtraV2));
        _rowsOrigin = rows.Position;
        if (PlaceOwn(R, s)) return;   // classic-ui-1210 M1: a page that lays out its own controls on the frame (the host screens)
        Style(s, rows.Size);
        Dock(R, s);
        if (_foot is { } foot) { foot.Position = new Vector2(24f, Size.Y - foot.GetCombinedMinimumSize().Y - 14f); foot.Size = new Vector2(Mathf.Min(Size.X - 48f, 1100f), foot.GetCombinedMinimumSize().Y); }
    }

    /// <summary>
    /// A page with the approved fixed rows of the pause menu (ui-slice1-build-1208, plate 4, <c>match-menu.layout.json</c>): plate rows <c>X</c> wide and <c>Y</c> tall at a pitch of <c>Z</c>, the first one's top <c>W</c> below the
    /// frame's top, all in 1920 x 1080 pixels of the frame there (1776 px wide), one column centred in the frame. Zero (the default): the page's own layout. Ours.
    /// </summary>
    public Vector4 FixedPlateRows { get; set; }
    /// <summary>The heading line (MATCH MENU) centred under the title instead of at the strip's left (plate 4).</summary>
    public bool CentredHeading { get; set; }
    /// <summary>The frame's width in 1080p pixels at the approved geometry (match-menu.layout.json frame rect).</summary>
    const float FixedFrameW1080 = 1776f;
    bool Fixed => FixedPlateRows != Vector4.Zero;
    float _sv;
    Vector2 _frameOrigin;

    /// <summary>Texts (any case) of the rows that become the page's main action in the bottom tray; the first one that is shown wins (the Host page's HOST A MATCH, then JOIN YOUR SERVER).</summary>
    public string[] PrimaryTexts { get; set; } = [];

    static void Collect(Node n, List<Button> into)
    {
        foreach (var c in n.GetChildren())
        {
            if (c is Button b) into.Add(b);
            else if (c is not Label and not LineEdit) Collect(c, into);
        }
    }

    float _dockScale; int _dockKey;

    /// <summary>A disabled plate takes no focus: Godot draws the focus box over a focused disabled button, which showed the gold plate under the grey disabled ink (Opus reviews 2 to 4).</summary>
    public override void _Process(double delta)
    {
        if (!_concept || !Visible) return;
        var buttons = new List<Button>(); Collect(Rows, buttons);
        foreach (var b in buttons)
        {
            var want = b.Disabled ? FocusModeEnum.None : FocusModeEnum.All;
            if (b.FocusMode != want) b.FocusMode = want;
            if (b.Disabled && b.HasFocus()) b.ReleaseFocus();
        }
    }

    /// <summary>
    /// One BACK and one main action on every page (Opus review 1): BACK is the concept's own BACK plate at the screen's bottom right, exactly where Options puts it; the main action is the gold plate in the frame's bottom tray, where
    /// Options has APPLY. Both stay the page's own buttons (same handlers, same focus chain); they only leave the column (a top-level control is not laid out by it).
    /// </summary>
    void Dock(Func<Rect2, Rect2> R, float s)
    {
        var buttons = new List<Button>(); Collect(Rows, buttons);
        var back = buttons.FirstOrDefault(b => b.Text.Equals("BACK", StringComparison.OrdinalIgnoreCase));
        Button? main = null;
        foreach (var t in PrimaryTexts) { main = buttons.FirstOrDefault(b => b.Visible && b.Text.Equals(t, StringComparison.OrdinalIgnoreCase)); if (main is not null) break; }
        bool restyle = !Mathf.IsEqualApprox(_dockScale, s) || _dockKey != UiType.Key; _dockScale = s; _dockKey = UiType.Key;
        if (back is not null) DockBack(back, Size);
        if (main is not null)
        {
            var r = R(new Rect2(295f, 274.5f + ExtraV2, 146.5f, 28f));
            main.TopLevel = true; main.CustomMinimumSize = Vector2.Zero;
            main.Position = r.Position; main.Size = r.Size;
            if (restyle || main.GetMeta("dock_s", 0f).AsSingle() != s)
            {
                main.SetMeta("dock_s", s);
                PaintedButtons.Apply(main, "opt-apply-dark", "opt-apply-gold", new PaintedButtons.Pad(3, 4, 3, 4), new PaintedButtons.Pad(3, 4, 3, 5), s, true, paintedText: false, goldRest: false, noGlow: true);   // steel until focused: one gold cue on the page, not two (Opus review 2)
                DockText(main, s, goldRest: false, goldOnFocus: true);
            }
        }
    }

    /// <summary>The concept's BACK plate at the bottom right of a window of <paramref name="size"/>, where Options puts it (shared by every page and the keybinds).</summary>
    public static void DockBack(Button back, Vector2 size)
    {
        var ps = UiTextureBuilder.V2Screen;
        float sS = Mathf.Min(size.Y / ps.Size.Y, size.X / ps.Size.X);
        var o2 = (size - ps.Size * sS) / 2f;
        var g = UiTextureBuilder.G(UiTextureBuilder.V2Back);
        back.TopLevel = true; back.CustomMinimumSize = Vector2.Zero;
        back.Position = o2 + g.Position * sS; back.Size = g.Size * sS;
        if (back.GetMeta("dock_s", 0f).AsSingle() == sS && back.GetMeta("dock_k", 0).AsInt32() == UiType.Key) return;
        back.SetMeta("dock_s", sS); back.SetMeta("dock_k", UiType.Key);
        PaintedButtons.Apply(back, "opt-back-dark", "opt-back-dark", new PaintedButtons.Pad(0, 0, 0, 0), new PaintedButtons.Pad(0, 0, 0, 0), sS, false, paintedText: false, noGlow: false);
        DockText(back, sS, goldRest: false);
    }

    internal static void DockText(Button b, float s, bool goldRest, bool goldOnFocus = false)
    {
        b.Alignment = HorizontalAlignment.Center; b.ClipText = false;
        b.AddThemeFontOverride("font", UiKit.ConceptFont());
        b.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Plate));
        b.AddThemeConstantOverride("outline_size", 0);
        var ink = goldRest ? Dark : Light;
        foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, ink);
        if (goldOnFocus) foreach (var c in new[] { "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, Dark);   // dark ink wherever the plate is gold
        b.AddThemeColorOverride("font_disabled_color", Steel.TextOff);
        foreach (var l in b.GetChildren().OfType<Label>()) l.Visible = false;
    }

    void FitPlate(float s, float room) => FitTitle(_plate, room);

    /// <summary>The page's title (the plate's live text).</summary>
    public string PlateTitle { get => _titleText; set { _titleText = value.ToUpperInvariant(); if (_plate is not null) { _plate.Text = _titleText; QueueSortPlate(); } } }
    void QueueSortPlate() => CallDeferred(nameof(PlaceDeferred));
    void PlaceDeferred() => Place();

    /// <summary>Rows were added after the page was laid out (an added mode's <c>MatchMenu.AddRow</c>): the next layout styles every row again, so the new ones wear the plate too (ui-slice1 repair).</summary>
    protected void RowsChanged() { _styledScale = 0f; QueueSortPlate(); }

    static Color Light => UiText.Old ? new Color(0.84f, 0.83f, 0.80f) : UiText.Bone;   // classic-ui-1210 M1: bone on steel, ink on gold
    static Color Dark => UiText.Old ? new Color(0.10f, 0.06f, 0.02f) : UiText.InkOnGold;

    /// <summary>One column narrower than the rows area and centred in it (the page's rows fit one column), or the whole width in two columns.</summary>
    /// <summary>The rows' pitch on these pages in lettering units (the concept's Options rows are 31.2; a little tighter so the longest page, HOST, fits two columns without scrolling).</summary>
    const float PagePitch = 25.5f;
    bool _narrow;
    float _narrowW;
    Vector2 _rowsOrigin;

    /// <summary>Gives every row of the page the concept's look at scale <paramref name="s"/> (px per grid pixel): choices as the Options rows, buttons as the concept's plates, notes and fields in the one lettering.</summary>
    void Style(float s, Vector2 area)
    {
        foreach (var n in _notes.Keys.ToList()) FitNote(n);
        if (Mathf.IsEqualApprox(_styledScale, s) && _styledKey == UiType.Key && Mathf.IsEqualApprox((float)GetMeta("styled_w", 0f), area.X)) { PlaceRows(area); return; }
        _styledScale = s; _styledKey = UiType.Key; SetMeta("styled_w", area.X);
        float pitchG = PagePitch, pitch = pitchG * s;
        // The pause menu's approved rows (plate 4): the row's height and the gap under it from the layout, in this window's pixels (1080p pixels x frame scale).
        float f1080 = OverlayW * _sv / FixedFrameW1080;
        float fixedH = FixedPlateRows.Y * f1080, fixedGap = (FixedPlateRows.Z - FixedPlateRows.Y) * f1080;
        var all = new List<Control>(); var columns = new List<UiKit.MenuColumn> { Rows };
        void Walk(Node n)
        {
            foreach (var c in n.GetChildren())
            {
                if (c is UiKit.MenuColumn mc) columns.Add(mc);
                if (c is Control ctl) all.Add(ctl);
                if (c is not Button and not Label and not LineEdit) Walk(c);
            }
        }
        Walk(Rows);
        var choices = all.OfType<UiKit.MenuChoice>().ToList();
        float labelW = choices.Count == 0 ? 0f : Mathf.Max(104f * s, choices.Max(c => c.ConceptLabelWidth(s)) + 10f * s);
        float ctlW = choices.Count == 0 ? 0f : choices.Max(c => c.ConceptControlWidth(s));
        float gap = 18f * s, pad = 14f * s;
        float narrowW = Mathf.Min(area.X - pad, Mathf.Max(330f * s, labelW + ctlW + 24f * s));
        // First try one narrow column; when its rows are taller than the area they flow into two columns across the whole width.
        _narrow = true; _narrowW = narrowW;
        for (int pass = 0; pass < 2; pass++)
        {
            float colW = _narrow ? narrowW : (area.X - gap - pad) / 2f;
            foreach (var mc in columns) { mc.RowHeight = pitch; mc.RowGap = 0f; mc.CompactGaps = true; mc.ColumnGap = gap; mc.WrapHeight = _narrow ? 0f : Mathf.Max(pitch * 4f, area.Y - 4f * s); }
            if (Fixed) { Rows.RowHeight = fixedH; Rows.RowGap = fixedGap; Rows.WrapHeight = 0f; colW = FixedPlateRows.X * f1080; _narrowW = colW; }
            foreach (var c in all)
            {
                switch (c)
                {
                    case UiKit.MenuChoice ch: ch.ConceptPitch = pitchG; ch.FixedPill = true; ch.UseConcept(s, labelW, Mathf.Max(ctlW, Mathf.Min(colW - labelW, ctlW * 1.3f))); break;
                    case Button b when b.ThemeTypeVariation == UiKit.MenuButtonType: StylePlate(b, s, Fixed ? fixedH : pitch); break;
                    case LineEdit le: StyleField(le, s, pitch, choices.Count == 0 ? 0f : labelW, colW); break;
                    case Label l: StyleLabel(l, s, colW); break;
                }
                if (c.HasMeta(UiKit.MenuColumn.GapMeta)) c.CustomMinimumSize = new Vector2(0f, pitch * 0.3f);
            }
            foreach (var mc in columns) mc.UpdateMinimumSize();
            float total = Rows.ContentHeight();
            if (OS.GetCmdlineUserArgs().Contains("--panel-debug")) GD.Print($"panel {Name}: s {s:0.00} pass {pass} narrow {_narrow} total {total:0} area {area.X:0}x{area.Y:0} rows {all.Count} min width {Rows.GetCombinedMinimumSize().X:0}");
            _total = total;
            if (Fixed || !_narrow || total <= area.Y - 2f * s) break;
            _narrow = false;
        }
        PlaceRows(area);
    }

    float _total;

    void PlaceRows(Vector2 area)
    {
        // One narrow column sits in the middle of the frame (across and down); two columns fill the width from the top.
        _total = Rows.ContentHeight();
        float h = _narrow ? Mathf.Min(area.Y, _total + 6f) : area.Y;
        float dy = _narrow ? Mathf.Max(0f, (area.Y - h) / 2f) : 0f;
        _scroll.Position = new Vector2(_rowsOrigin.X + (_narrow ? (area.X - _narrowW) / 2f : 0f), _rowsOrigin.Y + dy);
        _scroll.Size = new Vector2(_narrow ? _narrowW : area.X, h);
        if (Fixed)
        {
            // Plate 4: one column centred in the frame, its first row at the layout's top; it may run down to the rows area's bottom.
            float f1080 = OverlayW * _sv / FixedFrameW1080, top = _frameOrigin.Y + FixedPlateRows.W * f1080, room = Mathf.Max(0f, _rowsOrigin.Y + area.Y - top);
            FitFixedRows(room - 6f, f1080);
            h = Mathf.Min(room, _total + 6f);
            _scroll.Position = new Vector2(_frameOrigin.X + (OverlayW * _sv - _narrowW) / 2f, top);
            _scroll.Size = new Vector2(_narrowW, h);
        }
        // A scroll bar only when the rows really are taller than the room (a layout rounding never shows one).
        _scroll.VerticalScrollMode = Rows.ContentHeight() > h + 4f ? ScrollContainer.ScrollMode.Auto : ScrollContainer.ScrollMode.ShowNever;
    }

    /// <summary>
    /// Review 4 (Fable, ui-slice1 repair): the pause menu's fixed rows when more rows (an added mode's <c>MatchMenu.AddRow</c>) or a longer banner (SET ACTIVE's note) than the approved 110 px pitch leaves room for:
    /// first the gaps between the rows close up (never under 6 px at 1080p), then the plates grow shorter (never under 0.62 of the approved height: 50 px at 1080p, room for the 35 px lettering), before a scroll bar shows. With the approved rows (Classic) nothing
    /// changes: 724 x 81 at 110 px. Every value is worked out from the approved geometry, never from the layout as it stands, so a layout pass cannot flip between two fits. Ours.
    /// </summary>
    void FitFixedRows(float room, float f1080)
    {
        float plate0 = FixedPlateRows.Y * f1080, gap0 = (FixedPlateRows.Z - FixedPlateRows.Y) * f1080, gapMin = Mathf.Min(gap0, 6f * f1080), plateMin = 0.62f * plate0;
        var shown = Rows.GetChildren().OfType<Control>().Where(c => c.Visible && !c.TopLevel).ToList();
        var plates = shown.OfType<Button>().Where(b => b.ThemeTypeVariation == UiKit.MenuButtonType).ToList();
        var others = shown.Where(c => c is not Button { ThemeTypeVariation: var t } || t != UiKit.MenuButtonType).Select(c => (Gap: c.HasMeta(UiKit.MenuColumn.GapMeta), H: c.HasMeta(UiKit.MenuColumn.GapMeta) ? c.GetCombinedMinimumSize().Y : c is Label l ? LabelHeight(l) : c.GetCombinedMinimumSize().Y)).ToList();
        // A plate never shrinks below its own lettering and art margins (a button cannot be smaller than that, whatever its minimum size says).
        foreach (var b in plates) plateMin = Mathf.Max(plateMin, Mathf.Min(plate0, b.GetThemeFont("font").GetHeight(b.GetThemeFontSize("font_size")) + (b.GetThemeStylebox("normal")?.GetMinimumSize().Y ?? 0f)));
        int n = Mathf.Max(0, shown.Count - 1);
        float Content(float gap, float plate) => plates.Count * plate + others.Sum(o => o.Gap ? o.H : Mathf.Max(plate, o.H)) + gap * n;
        float gapFit = gap0, plateFit = plate0;
        if (Content(gap0, plate0) > room && n > 0) gapFit = Mathf.Max(gapMin, gap0 - (Content(gap0, plate0) - room) / n);
        if (Content(gapFit, plate0) > room)
        {
            float lo = plateMin, hi = plate0;
            for (int i = 0; i < 16; i++) { float mid = (lo + hi) / 2f; if (Content(gapFit, mid) > room) hi = mid; else lo = mid; }
            plateFit = lo;
        }
        bool changed = false;
        if (Mathf.Abs(Rows.RowGap - gapFit) > 0.5f) { Rows.RowGap = gapFit; changed = true; }
        if (Mathf.Abs(Rows.RowHeight - plateFit) > 0.5f) { Rows.RowHeight = plateFit; changed = true; }
        foreach (var b in plates) if (Mathf.Abs(b.CustomMinimumSize.Y - plateFit) > 0.5f) { b.CustomMinimumSize = new Vector2(b.CustomMinimumSize.X, plateFit); changed = true; }
        if (changed) _total = Rows.ContentHeight();
    }

    /// <summary>A text row's own height at its width (its wrapped lines), independent of the row height it is given.</summary>
    static float LabelHeight(Label l) => l.GetCombinedMinimumSize().Y;

    void StylePlate(Button b, float s, float pitch)
    {
        b.Alignment = HorizontalAlignment.Center;
        b.ClipText = false;
        b.CustomMinimumSize = new Vector2(0f, pitch);
        b.AddThemeFontOverride("font", UiKit.ConceptFont());
        b.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Plate));
        b.AddThemeConstantOverride("outline_size", 0);
        // The plate hugs its row (a 1 px margin), so neighbouring plates meet without overlapping.
        if (!PaintedButtons.Apply(b, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(3, -0.5f, 3, -0.5f), new PaintedButtons.Pad(3, -0.5f, 3, 0f), s, true, paintedText: false, noGlow: true)) return;
        // Hover and focus are both the gold plate, so the ink is dark on both (the review: light ink on a gold plate under the pointer).
        if (b.GetThemeStylebox("pressed") is { } gold) { b.AddThemeStyleboxOverride("hover", gold); b.AddThemeStyleboxOverride("hover_pressed", gold); }
        b.AddThemeColorOverride("font_color", Light);
        foreach (var c in new[] { "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, Dark);
        b.AddThemeColorOverride("font_disabled_color", Steel.TextOff);
        // Counters and value labels a page hangs on a button (the Host panel's bot counts) keep the lettering.
        foreach (var l in b.GetChildren().OfType<Label>()) StyleLabel(l, s, 0f);
    }

    void StyleField(LineEdit le, float s, float pitch, float labelW, float colW)
    {
        le.AddThemeFontOverride("font", UiKit.ConceptFont());
        le.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Value));
        var recess = new Steel.SteelStyle(Steel.Kind.Recess, 5f, 10f * s, 2f * s);
        var focus = new Steel.SteelStyle(Steel.Kind.CardGold, 5f, 10f * s, 2f * s);
        le.AddThemeStyleboxOverride("normal", recess); le.AddThemeStyleboxOverride("focus", focus);   // steel rim at rest, gold under the focus (Opus review 3)
        le.AddThemeColorOverride("font_color", Light); le.AddThemeColorOverride("font_selected_color", Light); le.AddThemeColorOverride("selection_color", new Color(0.52f, 0.52f, 0.48f, 0.45f));
        le.AddThemeColorOverride("caret_color", Steel.GoldHi);
        le.OffsetTop = (pitch - UiKit.ConceptPillH * s) / 2f; le.OffsetBottom = -(pitch - UiKit.ConceptPillH * s) / 2f;
        if (le.GetParent() is Control own)
        {
            // With no option rows to line up with (the join address) the field starts right after its own label.
            float lw = 0f; var lf = UiKit.ConceptFont();
            foreach (var l in own.GetChildren().OfType<Label>()) lw = Mathf.Max(lw, lf.GetStringSize(l.Text, HorizontalAlignment.Left, -1, UiType.Px(UiType.Label)).X + 14f * s);
            labelW = Mathf.Max(labelW, Mathf.Max(lw, 70f * s));
        }
        if (le.GetParent() is Control row) { row.CustomMinimumSize = new Vector2(0f, pitch); le.OffsetLeft = labelW + 8f * s; le.OffsetRight = le.OffsetLeft + Mathf.Max(60f * s, Mathf.Min(150f * s, colW - labelW - 16f * s)); }
    }

    void StyleLabel(Label l, float s, float width)
    {
        bool onButton = l.GetParent() is Button;
        bool rowLabel = !onButton && l.GetParent() is Control p && p is not UiKit.MenuColumn;
        l.AddThemeFontOverride("font", UiKit.ConceptFont());
        l.AddThemeFontSizeOverride("font_size", UiType.Px(onButton ? UiType.Value : rowLabel ? UiType.Label : UiType.Caption));   // notes are the caption level
        l.VerticalAlignment = VerticalAlignment.Center;
        if (onButton) { l.SetAnchorsPreset(LayoutPreset.FullRect); l.ClipText = true; l.OffsetLeft = 0; l.OffsetTop = 0; l.OffsetBottom = 0; l.HorizontalAlignment = HorizontalAlignment.Right; l.OffsetRight = -UiText.Inset * 1.6f; return; }   // classic-ui-1210 M1: the counter spans the plate (it had no width before) and ends one plate inset from the right
        if (rowLabel) { l.ClipText = true; return; }
        // A note: wraps inside its column; its row grows to the lines it needs.
        l.AddThemeFontOverride("font", UiKit.NoteFont());   // open tracking for running capitals
        l.ClipText = false; l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        // classic-ui-1210 M1: a note keeps its own width (the column may lay it out wider than it was measured for, which ran a long note past the frame) with the one inset on each side.
        if (!UiText.Old) l.SizeFlagsHorizontal = _narrow ? SizeFlags.ShrinkCenter : SizeFlags.ShrinkBegin;
        _notes[l] = Mathf.Max(60f, width - (UiText.Old ? 6f * s : 2f * UiText.Inset));
        FitNote(l);
    }

    /// <summary>The notes of the page and the width each wraps at (the text may change while the page is open).</summary>
    readonly Dictionary<Label, float> _notes = new();

    /// <summary>Gives a wrapping note the height its words need at its column's width (a label reports its wrapped height only after it has been laid out, too late for the page's measuring).</summary>
    void FitNote(Label l)
    {
        if (!_notes.TryGetValue(l, out float w) || !IsInstanceValid(l)) return;
        string up = UiText.Small(l.Text);
        if (l.Text != up) l.Text = up;   // one case per level: notes are sentence case since classic-ui-1210 M1 (capitals under --old-menu-text)
        l.HorizontalAlignment = _narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        var font = UiKit.ConceptFont(); int size = l.GetThemeFontSize("font_size");
        float h = font.GetMultilineStringSize(l.Text, HorizontalAlignment.Left, w, size, -1, TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Mandatory).Y;
        l.CustomMinimumSize = new Vector2(w, h + 4f);
    }
}

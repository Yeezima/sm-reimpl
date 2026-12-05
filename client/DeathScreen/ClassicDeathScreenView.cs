using System;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmClient.Looks;
using SmSim;

namespace SmClient;

/// <summary>
/// Death screen M3b (owner rounds 5 and 6 of 2026-12-01: "copy the original layout"; Classic PvP, Faithful and Extended): the original's death screen drawn with our own pieces. Left: the spawn list
/// (the spawn room's timer, the rows on the armoury's painted rows, gold for the picked row with the pick key's cap beside it, the rule broken by the points' timer, greyed points the side does not hold);
/// right: the killer card (a red banner fading at both ends with the killer's name or the no-killer wording, the painted armour and health meters with their numbers, three item rows on the armoury's
/// bevelled tiles with the install's pictures); bottom right: the ARMORY button (the kit's dark plate; a click opens the loadout picker, the loadout key still works). No centre text. Every position
/// comes from <see cref="ClassicDeathLayout"/> (HUD virtual units, 1080 high); text is Oswald (<see cref="UiKit.ConceptFont"/>) at <see cref="UiType.Px"/> of its level. The HUD's bar, kill feed and
/// score box are not touched. No original bytes: the plates are the menu kit's, the pictures are read from the install at run time.
/// </summary>
public sealed partial class ClassicDeathScreenView : Control
{
    /// <summary>What to draw this frame (null: nothing but a late error).</summary>
    public ClassicDeathInputs? Inputs { get; set; }
    /// <summary>A loadout error after the respawn (no screen up): drawn alone at the old place (<see cref="DeathScreenLayout.LateError"/>); empty: none.</summary>
    public string LateError { get; set; } = "";
    /// <summary>The HUD whose art (feed pictures, the install's item pictures) the card shows.</summary>
    public Hud? Art { get; set; }
    /// <summary><c>--death-screen-demo</c>: a "PLACEHOLDER DEMONSTRATION" caption (the values are made up).</summary>
    public bool DemoCaption { get; set; }
    /// <summary>Raised by a click on the ARMORY button (the mouse must be free: the button takes the click only then).</summary>
    public event Action? ArmoryPressed;

    /// <summary>
    /// The HUD options (owner 2026-12-01: the HUD scale covers the death screen; batch 4 follow-up): the screen is drawn at the global HUD scale, or as near to it toward 100 % as fits the window
    /// clear of the HUD where the HUD draws its parts (<see cref="ClassicDeathLayout.FitScale"/>, worked out once per window size and settings); each text at its level's size times the drawn scale.
    /// The HUD's reward lines while dead follow the Prompts part's placement (<see cref="HudRewardValues"/>).
    /// </summary>
    public HudSettings Hud { get; set; } = HudSettings.Default;

    /// <summary>The asked global HUD scale (a shorthand over <see cref="Hud"/>; the UI self-test sets it).</summary>
    public float HudScale { get => Hud.Scale; set => Hud = Hud with { Scale = value }; }

    /// <summary><c>--old-death-positions</c>: the original's places for the spawn list and the killer card (before the owner's alignment of 2026-12-05; <see cref="DeathHud.OldPositions"/>).</summary>
    public bool OldPositions { get; set; }

    /// <summary>
    /// The cursor is free over the screen (owner 2026-12-05, <see cref="DeathCursor"/>): the pickable row under it is outlined (<see cref="HoverRow"/>). The click itself is taken by the game view
    /// (<see cref="RowUnder"/>), so the wheel and the keys keep their way there.
    /// </summary>
    public bool CursorRows { get; set; }
    /// <summary>Test aid (<c>--death-screen-demo</c>'s "hover" card): a row drawn as hovered without a cursor (-1: none).</summary>
    public int DemoHover { get; set; } = -1;
    /// <summary>The pickable row under the free cursor (-1: none).</summary>
    public int HoverRow { get; private set; } = -1;

    public ClassicDeathLayoutResult? LastLayout { get; private set; }
    (Vector2 Size, HudSettings? Hud, bool Old) _fitKey = (Vector2.Zero, null, false);
    DeathHud _fitHud;
    float _fitted = 1f;
    /// <summary>The drawn HUD scale of what is being drawn (text sizes multiply by it).</summary>
    float _k = 1f;
    // Review nit: the layout of the current Inputs for the current window size, shared by _Process (the ARMORY hit box) and _Draw (computed once per Inputs, not twice a frame).
    ClassicDeathInputs? _layoutInputs;
    Vector2 _layoutSize;

    static readonly Color Shadow = new(0f, 0f, 0f, 0.85f), RuleColour = new(0.78f, 0.76f, 0.7f, 0.55f), ErrorRed = new(1f, 0.47f, 0.42f);
    static readonly Color PickedText = new(0.1f, 0.07f, 0.02f), RowText = new(0.74f, 0.73f, 0.7f), RowLit = new(1f, 0.97f, 0.88f), RowOff = new(0.4f, 0.4f, 0.39f);
    static readonly Color BannerRed = new(0.8f, 0.2f, 0.05f), HealthRed = new(0.95f, 0.12f, 0.08f), MeterTrack = new(0.12f, 0.12f, 0.12f, 1f), ArmourFill = new(0.4f, 1f, 0.9f), HealthFill = new(0.86f, 0.04f, 0.04f);

    FontVariation? _font;
    float _scale = 1f;
    StyleBoxTexture? _meter;
    int _meterKey = -1;
    readonly Control _armoryHit;
    bool _armoryHover;

    public ClassicDeathScreenView()
    {
        Name = "ClassicDeathScreen";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;   // the kit's art has mipmaps (CrispArt)
        _armoryHit = new Control { Name = "ArmoryHit", MouseFilter = MouseFilterEnum.Stop, Visible = false, MouseDefaultCursorShape = CursorShape.PointingHand };
        _armoryHit.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) { _armoryHit.AcceptEvent(); ArmoryPressed?.Invoke(); }
        };
        _armoryHit.MouseEntered += () => _armoryHover = true;
        _armoryHit.MouseExited += () => _armoryHover = false;
        AddChild(_armoryHit);
    }

    public override void _Ready() => _font = UiKit.ConceptFont();

    /// <summary>
    /// The mouse's last place from its motion events (viewport pixels, the same coordinates as a click's), or null: none since the mouse was last captured, so the OS cursor's place is read. The
    /// hover follows the events a click also uses, so it outlines exactly the row a click there would pick (and an injected motion, the <c>--death-cursor-test</c> aid's, is seen as a person's is).
    /// </summary>
    Vector2? _motionAt;

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouseMotion motion && Input.MouseMode != Input.MouseModeEnum.Captured) _motionAt = motion.Position;
    }

    /// <summary>The cursor left the window (or the window lost focus, Alt-Tab): no row stays outlined; the next motion inside brings the hover back.</summary>
    public override void _Notification(int what)
    {
        base._Notification(what);
        if (what is (int)NotificationWMMouseExit or (int)NotificationWMWindowFocusOut) _motionAt = OutsideWindow;
    }

    /// <summary>A place no row is ever under (the cursor outside the window).</summary>
    static readonly Vector2 OutsideWindow = new(-1e6f, -1e6f);

    /// <summary>Where the free cursor is for the hover (<see cref="_motionAt"/>, else the OS cursor's place).</summary>
    public Vector2 MouseAt() => _motionAt ?? GetViewport().GetMousePosition();

    public override void _Process(double delta)
    {
        // The ARMORY button takes a click only while the mouse is free (a captured mouse turns the death camera).
        bool armory = false;
        if (Visible && Inputs is { Armory.Length: > 0 } && Input.MouseMode != Input.MouseModeEnum.Captured && CurrentLayout() is { } layout)
            foreach (var a in layout.Of(ClassicItemKind.Armory)) { var r = Px(a.Box); _armoryHit.Position = r.Position; _armoryHit.Size = r.Size; armory = true; }
        if (_armoryHit.Visible != armory) { _armoryHit.Visible = armory; if (!armory) _armoryHover = false; }
        // Owner 2026-12-05: the free cursor outlines the pickable row under it (the hit boxes are the rows' drawn boxes, scaled and moved).
        int hover = -1;
        if (Input.MouseMode == Input.MouseModeEnum.Captured) _motionAt = null;
        if (Visible && CursorRows && Inputs?.List is { } rows && Input.MouseMode != Input.MouseModeEnum.Captured)
            hover = RowUnder(MouseAt()) is var n && n >= 0 && n < rows.Rows.Count && rows.Rows[n].Pickable ? n : -1;
        if (DemoHover >= 0) hover = DemoHover;
        if (hover != HoverRow)
        {
            HoverRow = hover;
            Input.SetDefaultCursorShape(hover >= 0 ? Input.CursorShape.PointingHand : Input.CursorShape.Arrow);
        }
        QueueRedraw();
    }

    /// <summary>The view leaves the tree (the match closes or the client quits): the pointing hand never outlives it.</summary>
    public override void _ExitTree()
    {
        if (HoverRow >= 0) Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
        HoverRow = -1;
        base._ExitTree();
    }

    /// <summary>Test aid (<c>--death-cursor-test</c>): the centre of a drawn spawn-list row in viewport pixels, or null when it is not drawn.</summary>
    public Vector2? RowCentre(int index)
    {
        if (!Visible || CurrentLayout() is not { } layout) return null;
        foreach (var row in layout.Of(ClassicItemKind.Row))
            if (row.Index == index) { var r = Px(row.Box); return r.Position + r.Size / 2f; }
        return null;
    }

    /// <summary>The spawn-list row under a point of the viewport (its pixels), or -1: nothing drawn, no list, or between the rows (<see cref="ClassicDeathLayout.RowAt"/>).</summary>
    public int RowUnder(Vector2 viewportPos)
    {
        if (!Visible || Inputs?.List is null || CurrentLayout() is not { } layout || _scale <= 0f) return -1;
        return ClassicDeathLayout.RowAt(layout, viewportPos.X / _scale, viewportPos.Y / _scale);
    }

    /// <summary>A text's width in virtual units at a level, as the view draws it (the layout's measure).</summary>
    public float MeasureVirtual(string text, int level)
    {
        if (_font is null || text.Length == 0) return 0f;
        return _font.GetStringSize(text, HorizontalAlignment.Left, -1, UiType.Px(level)).X / MathF.Max(0.01f, _scale);
    }

    /// <summary>Lays out <paramref name="input"/> for the current window (the view's own measure) at the drawn HUD scale; null before the view is in the tree.</summary>
    public ClassicDeathLayoutResult? LayoutFor(ClassicDeathInputs input)
    {
        var size = GetViewportRect().Size;
        if (size.Y <= 0f || _font is null) return null;
        _scale = size.Y / 1080f;
        float k = FittedScale(size);
        return ClassicDeathLayout.Compute(size.X / _scale, 1080f, input, MeasureVirtual, _fitHud, k);
    }

    /// <summary>The HUD scale the screen is drawn at in a window of <paramref name="size"/> (fitted once per size and wanted scale; 1 before the font is loaded).</summary>
    public float FittedScale(Vector2 size)
    {
        if (size.Y <= 0f) return 1f;
        var hud = Hud;
        if (ReferenceEquals(_fitKey.Hud, hud) && _fitKey.Size == size && _fitKey.Old == OldPositions) return _fitted;
        float vw = size.X / (size.Y / 1080f);
        _fitHud = DeathHud.At(vw, 1080f, hud, OldPositions);
        if (_fitHud.Scale == 1f) { _fitted = 1f; _fitKey = (size, hud, OldPositions); return 1f; }
        if (_font is null) return _fitted;
        _scale = size.Y / 1080f;
        ulong t0 = Time.GetTicksUsec();
        _fitted = ClassicDeathLayout.FitScale(vw, 1080f, _fitHud, MeasureVirtual);
        _fitKey = (size, hud, OldPositions);
        GD.Print($"death screen: HUD scale {_fitHud.Scale:P0} drawn at {_fitted:P0} in {size.X:F0} x {size.Y:F0} ({(Time.GetTicksUsec() - t0) / 1000.0:F1} ms)");
        return _fitted;
    }

    /// <summary>The layout of <see cref="Inputs"/> for the current window (also <see cref="LastLayout"/>), computed once per new Inputs or window size; null without inputs or before the view is in the tree.</summary>
    ClassicDeathLayoutResult? CurrentLayout()
    {
        if (Inputs is not { } input) return null;
        var size = GetViewportRect().Size;
        if (LastLayout is not null && ReferenceEquals(input, _layoutInputs) && size == _layoutSize && LastLayout.HudScale == FittedScale(size)) return LastLayout;
        if (LayoutFor(input) is not { } layout) return null;
        (_layoutInputs, _layoutSize, LastLayout) = (input, size, layout);
        return layout;
    }

    /// <summary>The reward zone for the current window (<see cref="ClassicDeathLayout.RewardsZone"/>), whether or not the screen is drawn yet; null before the view is in the tree.</summary>
    public DeathBox? RewardsZone()
    {
        var size = GetViewportRect().Size;
        if (size.Y <= 0f) return null;
        float k = FittedScale(size);
        return ClassicDeathLayout.RewardsZone(size.X / (size.Y / 1080f), 1080f, k, _fitHud);
    }

    /// <summary>
    /// The values the HUD draws its reward lines and banner with while dead (Hud.Data's DeadRewardTop, DeadMovieRewardShift, DeadBannerLowest): the reward zone taken back through the Prompts part's
    /// placement, which the HUD draws them in (batch 4 review S1); null before the view is in the tree.
    /// </summary>
    public (float Top, float MovieShift, float BannerLowest, float Dx, int MaxLines)? HudRewardValues()
    {
        var size = GetViewportRect().Size;
        if (size.Y <= 0f) return null;
        float k = FittedScale(size), vw = size.X / (size.Y / 1080f);
        return ClassicDeathLayout.HudRewardValues(ClassicDeathLayout.RewardsAt(vw, 1080f, k, _fitHud), _fitHud.Prompts, vw);
    }

    public override void _Draw()
    {
        if (Inputs is null) LastLayout = null;
        if (_font is not null && GetViewportRect().Size is { Y: > 0f } size)
        {
            _scale = size.Y / 1080f;
            if (Inputs is { } input && CurrentLayout() is { } layout)
            {
                _k = layout.HudScale;
                foreach (var item in layout.Items) DrawItem(item, input);
            }
            else if (LateError.Length > 0)
            {
                // HUD scale: the late error line about its top centre (the old hint's place).
                _k = FittedScale(size);
                float cx = size.X / _scale / 2f;
                foreach (var item in DeathScreenLayout.LateError(size.X / _scale, LateError, MeasureVirtual))
                    Text(item.Text, ClassicDeathLayout.ScaleAbout(item.Box, cx, DeathScreenLayout.LateErrorTop, _k), item.Level, ErrorRed, outline: true);
            }
            _k = 1f;
            if (DemoCaption)
            {
                const string caption = "PLACEHOLDER DEMONSTRATION: MADE-UP VALUES";
                float w = MeasureVirtual(caption, ClassicDeathLayout.Small);
                Text(caption, new DeathBox(size.X / _scale - 24f - w, 1040f, size.X / _scale - 24f, 1063f), ClassicDeathLayout.Small, Steel.TextDim, outline: true);
            }
        }
    }

    Rect2 Px(DeathBox b) => new(MathF.Round(b.X0 * _scale), MathF.Round(b.Y0 * _scale), MathF.Round(b.W * _scale), MathF.Round(b.H * _scale));

    void DrawItem(ClassicItem item, ClassicDeathInputs input)
    {
        var list = input.List;
        var row = list is not null && item.Index >= 0 && item.Index < list.Rows.Count ? list.Rows[item.Index] : default;
        var card = input.Card;
        switch (item.Kind)
        {
            case ClassicItemKind.HomeTimer:
            case ClassicItemKind.PointTimer:
                Text(item.Text, item.Box, item.Level, Colors.White, outline: true);
                break;
            case ClassicItemKind.Rule:
                DrawRect(new Rect2(MathF.Round(item.Box.X0 * _scale), MathF.Round((item.Box.Y0 + item.Box.Y1) / 2f * _scale), MathF.Round(item.Box.W * _scale), MathF.Max(1f, MathF.Round(_scale))), RuleColour);
                break;
            case ClassicItemKind.Row:
                DrawRow(Px(item.Box), row);
                if (item.Index == HoverRow) DrawHover(Px(item.Box), HoverRoom(item.Index, Px(item.Box)));
                break;
            case ClassicItemKind.RowMarker:
                DrawMarker(Px(item.Box), row.Pickable ? (row.Ready ? Steel.Gold : RowText) : RowOff);
                break;
            case ClassicItemKind.RowText:
                Text(item.Text, item.Box, item.Level, row.Picked ? PickedText : !row.Pickable ? RowOff : row.Ready ? RowLit : RowText, outline: !row.Picked);
                break;
            case ClassicItemKind.PickKey:
            case ClassicItemKind.ArmoryKey:
            case ClassicItemKind.HintKey:
                DrawKeyCap(item);
                break;
            case ClassicItemKind.HintText:
                Text(item.Text, item.Box, item.Level, Steel.Text, outline: true);
                break;
            case ClassicItemKind.ErrorLine:
                Text(item.Text, item.Box, item.Level, ErrorRed, outline: true);
                break;
            case ClassicItemKind.Banner:
                DrawBanner(Px(item.Box));
                break;
            case ClassicItemKind.BannerText:
                Text(item.Text, item.Box, item.Level, Colors.White, outline: true);
                break;
            case ClassicItemKind.VitalsIcon:
                if (item.Index == 0) DrawShield(Px(item.Box)); else DrawCross(Px(item.Box));
                break;
            case ClassicItemKind.VitalsMeter:
                if (card?.Vitals is { } v) DrawMeter(Px(item.Box), item.Index == 0 ? v.ArmourFraction : v.HealthFraction, item.Index == 0 ? ArmourFill : HealthFill);
                break;
            case ClassicItemKind.VitalsNumber:
                Text(item.Text, item.Box, item.Level, item.Index == 0 ? Steel.Gold : HealthRed, outline: true);
                break;
            case ClassicItemKind.KillerSlain:
                Text(item.Text, item.Box, item.Level, HealthRed, outline: true);
                break;
            case ClassicItemKind.ItemTile:
                var items = DeathCardRules.Items(card);
                DrawItemTile(Px(item.Box), item.Index < items.Count ? items[item.Index] : null, card?.KillerTeam == Team.Chaos, card?.Equipment is not null && item.Index == 0);
                break;
            case ClassicItemKind.ItemText:
                Text(item.Text, item.Box, item.Level, Colors.White, outline: true);
                break;
            case ClassicItemKind.Armory:
                Plate(_armoryHover ? "button-gold" : "button-dark", Px(item.Box), 40f, 14f, Colors.White);
                break;
            case ClassicItemKind.ArmoryText:
                Text(item.Text, item.Box, item.Level, _armoryHover ? PickedText : Colors.White, outline: !_armoryHover);
                break;
        }
    }

    /// <summary>A spawn row: the armoury's gold row for the picked one (its glow drawn past the bar), else its dark row; a point the side does not hold darker, a lit row brighter.</summary>
    void DrawRow(Rect2 r, SpawnRow row)
    {
        if (row.Picked)
        {
            float k = r.Size.Y / 102f;   // the gold art carries its glow: its body is as high as the dark row's
            var grown = new Rect2(r.Position - new Vector2(30f * k, 13f * k), r.Size + new Vector2(60f * k, 26f * k));
            if (!Plate("arm-row-gold", grown, 56f, 34f, Colors.White, artH: 128f)) DrawRect(r, Steel.Gold);
            return;
        }
        var mod = !row.Pickable ? new Color(0.55f, 0.55f, 0.55f, 0.92f) : row.Ready ? new Color(1.25f, 1.2f, 1.1f) : Colors.White;
        if (!Plate("arm-row-dark", r, 40f, 20f, mod)) { DrawRect(r, new Color(0.06f, 0.055f, 0.05f, 0.92f)); DrawRect(r, RuleColour, false, MathF.Max(1f, _scale)); }
    }

    /// <summary>A painted piece as a nine-patch (<see cref="CrispArt.Patch"/>): the caps scaled with the rectangle's height. False when the art is missing.</summary>
    bool Plate(string name, Rect2 r, float marginX, float marginY, Color mod, float artH = 0f)
    {
        if (ConceptArt.Get(name) is not { } tex) return false;
        float k = r.Size.Y / (artH > 0f ? artH : tex.GetHeight());
        CrispArt.Patch(this, tex, r, marginX, marginX, marginY, marginY, k, mod);
        return true;
    }

    /// <summary>
    /// The pixels free above and below a row before its neighbours' boxes (each gap less 1 pixel: only one row is outlined at a time, so the frame may take nearly the whole gap), at most 4 design
    /// units scaled: at the normal gap (<see cref="ClassicDeathLayout.RowGap"/>, 6) the approved look, 2 out and 2 wide.
    /// </summary>
    float HoverRoom(int index, Rect2 bar)
    {
        float room = 4f * _scale;
        if (CurrentLayout() is not { } layout) return room;
        foreach (var other in layout.Of(ClassicItemKind.Row))
        {
            if (other.Index == index - 1) room = MathF.Min(room, MathF.Floor(bar.Position.Y - Px(other.Box).End.Y) - 1f);
            else if (other.Index == index + 1) room = MathF.Min(room, MathF.Floor(Px(other.Box).Position.Y - bar.End.Y) - 1f);
        }
        return MathF.Max(0f, room);
    }

    /// <summary>
    /// The hover outline (owner 2026-12-05; ours): a gold frame on whole pixels, the same width on every side (crisp and symmetric, as the UI's other outlines), so the picked row's own glow and
    /// the dark rows' edges keep showing: 2 design units of gap and 2 of line outside the bar, shrunk to <paramref name="room"/> (<see cref="HoverRoom"/>) so that it never reaches a neighbouring
    /// row at the minimum gap (<see cref="ClassicDeathLayout.MinGap"/>); with under 2 pixels free the line goes on the bar's own edge (inside it).
    /// </summary>
    void DrawHover(Rect2 bar, float room)
    {
        float w = MathF.Max(1f, MathF.Round(2f * _scale)), gap = MathF.Max(1f, MathF.Round(2f * _scale));
        if (gap + w > room)
        {
            w = MathF.Max(1f, MathF.Floor(room / 2f));
            gap = MathF.Max(0f, room - w);
            if (room < 2f) { w = 1f; gap = -1f; }   // no room: a 1-pixel line just inside the bar
        }
        var r = new Rect2(bar.Position - new Vector2(gap + w, gap + w), bar.Size + new Vector2(2f * (gap + w), 2f * (gap + w)));
        DrawRect(new Rect2(r.Position, new Vector2(r.Size.X, w)), Steel.Gold);                                      // top
        DrawRect(new Rect2(r.Position.X, r.End.Y - w, r.Size.X, w), Steel.Gold);                                    // bottom
        DrawRect(new Rect2(r.Position.X, r.Position.Y + w, w, r.Size.Y - 2f * w), Steel.Gold);                      // left
        DrawRect(new Rect2(r.End.X - w, r.Position.Y + w, w, r.Size.Y - 2f * w), Steel.Gold);                       // right
    }

    /// <summary>The small downward triangle at a row's left (ours, drawn: the original's marker shape).</summary>
    void DrawMarker(Rect2 r, Color c)
    {
        var pts = new[] { r.Position, new Vector2(r.End.X, r.Position.Y), new Vector2(r.Position.X + r.Size.X / 2f, r.End.Y) };
        DrawColoredPolygon(pts, c);
    }

    /// <summary>The key cap (hint style B, owner-approved): the kit's <c>tab-dark</c> plate, the key's label in Small, centred.</summary>
    void DrawKeyCap(ClassicItem item)
    {
        var r = Px(item.Box);
        if (!Plate("tab-dark", r, 30f, 12f, Colors.White)) { DrawRect(r, new Color(0.08f, 0.08f, 0.08f, 0.95f)); DrawRect(r, RuleColour, false, MathF.Max(1f, _scale)); }
        Centred(item.Text, item.Box, item.Level, Steel.Text);
    }

    /// <summary>The killer's banner: red-orange, fading out at both ends, with a lighter line along its top and bottom (ours, after the original's look).</summary>
    void DrawBanner(Rect2 r)
    {
        float x0 = r.Position.X, x1 = r.End.X, xm0 = x0 + r.Size.X * 0.22f, xm1 = x1 - r.Size.X * 0.22f, y0 = r.Position.Y, y1 = r.End.Y;
        var solid = new Color(BannerRed, 0.92f);
        var clear = new Color(BannerRed, 0f);
        void Quad(float a, float b, float top, float bottom, Color ca, Color cb) =>
            DrawPolygon([new Vector2(a, top), new Vector2(b, top), new Vector2(b, bottom), new Vector2(a, bottom)], [ca, cb, cb, ca]);
        Quad(x0, xm0, y0, y1, clear, solid);
        Quad(xm0, xm1, y0, y1, solid, solid);
        Quad(xm1, x1, y0, y1, solid, clear);
        float line = MathF.Max(1f, MathF.Round(2f * _scale));
        var edge = new Color(1f, 0.55f, 0.3f, 0.8f);
        var edgeClear = new Color(edge, 0f);
        foreach (float ly in new[] { y0, y1 - line })
        {
            Quad(x0, xm0, ly, ly + line, edgeClear, edge);
            Quad(xm0, xm1, ly, ly + line, edge, edge);
            Quad(xm1, x1, ly, ly + line, edge, edgeClear);
        }
    }

    /// <summary>The armour icon: a gold shield (drawn; ours).</summary>
    void DrawShield(Rect2 r)
    {
        var c = r.GetCenter();
        float w = r.Size.X * 0.42f, h = r.Size.Y * 0.48f;
        Vector2[] pts = [c + new Vector2(-w, -h), c + new Vector2(w, -h), c + new Vector2(w, h * 0.15f), c + new Vector2(0f, h), c + new Vector2(-w, h * 0.15f)];
        DrawColoredPolygon(pts, Steel.Gold);
        DrawPolyline([.. pts, pts[0]], Shadow, MathF.Max(1f, _scale));
    }

    /// <summary>The health icon: a red cross (drawn; ours).</summary>
    void DrawCross(Rect2 r)
    {
        var c = r.GetCenter();
        float a = r.Size.X * 0.46f, t = r.Size.X * 0.16f;
        DrawRect(new Rect2(c.X - a, c.Y - t, 2f * a, 2f * t), HealthRed);
        DrawRect(new Rect2(c.X - t, c.Y - a, 2f * t, 2f * a), HealthRed);
    }

    /// <summary>
    /// A painted vitals meter (as the M4 panel's): the armoury's <c>arm-meter-track</c> scaled to the meter's height, its channel filled to <paramref name="fraction"/> in the HUD's armour or health colour;
    /// a plain dark track when the art is missing.
    /// </summary>
    void DrawMeter(Rect2 r, float fraction, Color fill)
    {
        float k = r.Size.Y / 22f;
        int key = Mathf.RoundToInt(k * 200f);
        if (key != _meterKey)
        {
            _meterKey = key;
            _meter = UiKit.ConceptScaled("arm-meter-track", k) is { } art ? new StyleBoxTexture
            {
                Texture = art, DrawCenter = true,
                TextureMarginLeft = 8f * k, TextureMarginRight = 10f * k, TextureMarginTop = 0f, TextureMarginBottom = 0f,
                AxisStretchHorizontal = StyleBoxTexture.AxisStretchMode.Stretch, AxisStretchVertical = StyleBoxTexture.AxisStretchMode.Stretch,
            } : null;
        }
        Rect2 channel;
        if (_meter is not null && r.Size.X >= 20f * k)
        {
            _meter.Draw(GetCanvasItem(), r);
            channel = new Rect2(r.Position + new Vector2(MathF.Round(4f * k), MathF.Round(9f * k)), new Vector2(r.Size.X - MathF.Round(12f * k), r.Size.Y - MathF.Round(10f * k)));   // the art's channel: 4, 9 and 112 x 12 (review fix)
        }
        else { DrawRect(r, MeterTrack); channel = r.Grow(-2f); }
        float f = Math.Clamp(fraction, 0f, 1f);
        if (f <= 0f || channel.Size.X <= 0f || channel.Size.Y <= 0f) return;
        var bar = new Rect2(channel.Position, new Vector2(MathF.Max(1f, MathF.Round(channel.Size.X * f)), channel.Size.Y));
        DrawRect(bar, fill);
        DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X, MathF.Max(1f, MathF.Round(bar.Size.Y * 0.35f)))), new Color(1f, 1f, 1f, 0.18f));
    }

    /// <summary>
    /// An item row's tile: the armoury's bevelled tile, then the install's own front-end picture of the perk or equipment item (as the armoury shows it; for equipment the kill feed's picture without one;
    /// for a perk the engraved perk glyph without one); an empty slot shows the armoury's No Perk art.
    /// </summary>
    void DrawItemTile(Rect2 r, DeathCardPerk? item, bool chaos, bool equipment)
    {
        if (!Plate("arm-tile-dark", r, 64f, 64f, Colors.White)) { DrawRect(r, new Color(0.02f, 0.02f, 0.02f, 0.9f)); DrawRect(r, new Color(Steel.Gold, 0.6f), false, MathF.Max(1f, _scale)); }
        var inner = r.Grow(-MathF.Round(r.Size.X * 0.14f));
        if (item is null) return;
        if (item.Empty)
        {
            if (ConceptArt.Get("no-perk") is { } none) DrawTextureRect(none, Fit(inner, none.GetSize()), false);
            return;
        }
        if (item.Picture.Length > 0 && Art?.PerkPicture(item.Picture, chaos) is { } picture) { DrawTextureRect(picture, Fit(inner, picture.GetSize()), false); return; }
        if (equipment && item.Picture.Length > 0 && Art?.FeedPiece(item.Picture) is { } piece) { Piece(piece, Fit(inner, piece.Region.Size), Colors.White); return; }
        EngravedGlyphs.Register();
        if (ConceptArt.Get("glyph-perk") is { } glyph) DrawTextureRect(glyph, Fit(inner, glyph.GetSize()), false, new Color(2.1f, 1.9f, 1.5f));
    }

    static Rect2 Fit(Rect2 box, Vector2 size)
    {
        if (size.X <= 0f || size.Y <= 0f) return box;
        float s = MathF.Min(box.Size.X / size.X, box.Size.Y / size.Y);
        var d = size * s;
        return new Rect2(box.Position + (box.Size - d) / 2f, d);
    }

    void Piece(Hud.ArtPiece p, Rect2 dest, Color modulate)
    {
        if (!p.FlipX && !p.FlipY) { DrawTextureRectRegion(p.Texture, dest, p.Region, modulate); return; }
        DrawSetTransformMatrix(new Transform2D(new Vector2(p.FlipX ? -1f : 1f, 0f), new Vector2(0f, p.FlipY ? -1f : 1f), dest.GetCenter()));
        DrawTextureRectRegion(p.Texture, new Rect2(-dest.Size / 2f, dest.Size), p.Region, modulate);
        DrawSetTransformMatrix(Transform2D.Identity);
    }

    /// <summary>A level's pixel size times the drawn HUD scale (whole pixels; the layout's boxes are scaled by the same factor).</summary>
    int Px(int level) => _k == 1f ? UiType.Px(level) : Math.Max(1, (int)MathF.Round(UiType.Px(level) * _k));

    /// <summary>A line of text left-aligned in its box, vertically centred on the box's line (whole pixels); <paramref name="outline"/> adds the dark outline the lines wear over the scene.</summary>
    void Text(string text, DeathBox box, int level, Color colour, bool outline = false)
    {
        if (_font is null || text.Length == 0) return;
        int px = Px(level);
        var pos = new Vector2(MathF.Round(box.X0 * _scale), Baseline(box, px));
        if (outline) DrawStringOutline(_font, pos, text, HorizontalAlignment.Left, -1, px, Math.Max(2, px / 7), Shadow);
        DrawString(_font, pos, text, HorizontalAlignment.Left, -1, px, colour);
    }

    void Centred(string text, DeathBox box, int level, Color colour)
    {
        if (_font is null || text.Length == 0) return;
        int px = Px(level);
        float w = _font.GetStringSize(text, HorizontalAlignment.Left, -1, px).X;
        DrawString(_font, new Vector2(MathF.Round((box.X0 + box.X1) / 2f * _scale - w / 2f), Baseline(box, px)), text, HorizontalAlignment.Left, -1, px, colour);
    }

    float Baseline(DeathBox box, int px)
    {
        float ascent = _font!.GetAscent(px), descent = _font.GetDescent(px);
        return MathF.Round((box.Y0 + box.Y1) / 2f * _scale + (ascent - descent) / 2f);
    }
}

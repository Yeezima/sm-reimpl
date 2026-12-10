using System;
using System.Collections.Generic;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>
/// The first-start NICKNAME prompt (batch 11, owner cards 38 and 39, 2026-12-09, plate 3; ours): a menu window over the main menu, lightly softened and dimmed behind it so the menu stays legible, in plate 3's frame
/// (review repair: the Armoury rail's thin steel ring, <c>frame-options</c>, round a dark floor, with the shared frame's own title plate and winged skull cut from <c>overlay-panel</c>; no rule under the title, no strip
/// above the bottom edge, no stone pillars), the live title on the plate: one line, "OTHER PLAYERS SEE THIS NAME IN WARFRONT AND CLASSIC PVP."; the focused field (<see cref="NicknameField"/>, editing at once);
/// CONFIRM (the gold plate) and SKIP (the dark plate), equal and centred, on the menus' clean blank plates (<c>opt-plate-gold-blank</c>, <c>opt-plate-blank</c>: the APPLY and REVERT art without the corner fragment
/// and the baked shadow, which only blend in on the Options frame); and the small line "SKIP KEEPS YOUR PLAYER NUMBER. ASKED ONCE; CHANGE IT ANY TIME IN OPTIONS, INTERFACE.". Enter or pad A in the field confirms; Esc or pad B
/// while typing puts the field back, otherwise skips. Asked once (<see cref="NicknamePromptRule"/>): the asked flag is saved when it opens. It covers only the main menu: Warfront's first run and the loading come after it.
/// </summary>
public sealed partial class NicknamePromptView : Control
{
    public const string Info = "OTHER PLAYERS SEE THIS NAME IN WARFRONT AND CLASSIC PVP.";
    public const string Note = "SKIP KEEPS YOUR PLAYER NUMBER. ASKED ONCE; CHANGE IT ANY TIME IN OPTIONS, INTERFACE.";

    /// <summary>
    /// The window in v2 pixels (the menus' frame pixels), measured on plate 3: the ring's outer size and thickness, the lines' centres, the field and the plates (from the ring's top edge). The title plate stands
    /// centred on the ring's top edge at <see cref="TitleScale"/> times its size on the shared frame (plate 3's plate is larger than OPTIONS').
    /// </summary>
    const float FrameW = 680f, FrameH = 296f, RingW = 14f, InfoY = 60f, FieldW = 380f, FieldH = 38f, FieldY = 84f, PlateW = 216f, PlateH = 42f, PlateGap = 38f, PlateY = 161f, NoteY = 238f;
    const float TitleScale = 1.18f, TitleDrop = 2f;
    /// <summary>The cut of the shared frame's title plate and winged skull, in its v2 pixels: the region, the plate's outline (a hexagon; its centre on the frame's middle) and the wings' box.</summary>
    static readonly Rect2I TitleCut = new(236, 8, 264, 78);
    static readonly Vector2[] TitlePlateOutline = [new(242f, 62f), new(263.5f, 37f), new(472.5f, 37f), new(494f, 62f), new(472f, 81f), new(264f, 81f)];
    static readonly Rect2 TitleWings = new(289f, 0f, 158f, 40f);
    const float TitleCentreX = 368f, TitleCentreY = 59f;
    /// <summary>How far the title plate and its skull rise above the ring's top edge, in v2 pixels (for the window's fit to the screen).</summary>
    static float TitleRise => (TitleCentreY - TitleCut.Position.Y) * TitleScale + TitleDrop;
    static ImageTexture? _titleArt;

    readonly CustomizerServices _services;
    readonly Action _closed;
    readonly ColorRect _blur = new() { Name = "NicknamePromptBlur", MouseFilter = MouseFilterEnum.Ignore };
    readonly Panel _floor = new() { Name = "NicknamePromptFloor", MouseFilter = MouseFilterEnum.Stop };
    readonly Panel _frame = new() { Name = "NicknamePromptFrame", MouseFilter = MouseFilterEnum.Ignore, TextureFilter = TextureFilterEnum.LinearWithMipmaps };
    readonly TextureRect _crest = new() { Name = "NicknamePromptTitlePlate", MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, TextureFilter = TextureFilterEnum.LinearWithMipmaps };
    readonly Label _title = new() { Name = "NicknamePromptTitle" };
    readonly Label _info = new() { Name = "NicknamePromptInfo", Text = Info, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _note = new() { Name = "NicknamePromptNote", Text = Note, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
    readonly Button _confirm = new() { Name = "NicknameConfirm", Text = "CONFIRM", FocusMode = FocusModeEnum.All };
    readonly Button _skip = new() { Name = "NicknameSkip", Text = "SKIP", FocusMode = FocusModeEnum.All };
    float _placedScale;
    int _placedKey;

    public NicknameField Field { get; } = new();
    public Button ConfirmButton => _confirm;
    public Button SkipButton => _skip;
    public Label InfoLabel => _info;
    public Label NoteLabel => _note;
    public Label TitleLabel => _title;
    public Control FrameRect => _frame;
    /// <summary>The title plate and winged skull cut from <c>overlay-panel</c> (the self-test checks it is drawn and holds the title: the cut is tied to that art's pixel layout).</summary>
    public TextureRect Crest => _crest;
    /// <summary>How the prompt was closed: "confirm" or "skip" (null while open; the self-test reads it).</summary>
    public string? Answer { get; private set; }

    public NicknamePromptView(CustomizerServices services, Action closed)
    {
        _services = services; _closed = closed;
        Name = "NicknamePrompt";
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        // The main menu behind the window, lightly softened and dimmed so it stays legible (plate 3; review repair: was mip 3.5 at 0.62, which left nothing readable).
        _blur.Material = new ShaderMaterial { Shader = new Shader { Code = "shader_type canvas_item;\nuniform sampler2D scr : hint_screen_texture, filter_linear_mipmap;\nvoid fragment() { vec3 c = textureLod(scr, SCREEN_UV, 1.0).rgb; COLOR = vec4(c * 0.72, 1.0); }" } };
        _blur.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_blur);
        _floor.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.07f, 0.068f, 0.066f) });   // plate 3's dark interior
        AddChild(_floor);
        AddChild(_frame);
        _crest.Texture = TitleArt();
        AddChild(_crest);
        ConceptPanelPage.StyleTitle(_title, "NICKNAME");
        AddChild(_title);
        foreach (var l in new[] { _info, _note }) { l.AddThemeFontOverride("font", UiKit.ConceptFont()); l.AddThemeConstantOverride("outline_size", 0); AddChild(l); }
        _info.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Value)); _info.AddThemeColorOverride("font_color", new Color(0.93f, 0.92f, 0.89f));
        _note.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Caption)); _note.AddThemeColorOverride("font_color", Steel.TextDim);
        Field.Text = services.Settings.Options.Nickname;
        AddChild(Field);
        AddChild(_confirm); AddChild(_skip);
        _confirm.Pressed += Confirm;
        _skip.Pressed += Skip;
        Field.Submitted += Confirm;   // Enter or pad A while typing: the name is kept and confirmed
        Resized += Place;
    }

    public override void _Ready()
    {
        Place();
        Callable.From(() => { if (!IsInstanceValid(this) || Answer is not null) return; Field.StartEdit(); }).CallDeferred();   // plate 3: the field has the focus and the caret
    }

    /// <summary>The window centred at about half the screen's width (plate 3: about 1000 px of a 1920 px screen, the ring a little below the middle), every part on the window's own grid.</summary>
    void Place()
    {
        if (Size.X < 8f || Size.Y < 8f) return;
        float sv = Mathf.Max(0.2f, Mathf.Min(Size.X * 0.52f / FrameW, Size.Y * 0.62f / (FrameH + TitleRise)));
        var o = new Vector2(Mathf.Round((Size.X - FrameW * sv) / 2f), Mathf.Round((Size.Y - FrameH * sv) / 2f + 12f * sv));
        Rect2 R(Rect2 r) => new(o + r.Position * sv, r.Size * sv);
        _frame.Position = o; _frame.Size = new Vector2(FrameW, FrameH) * sv;
        float ring = RingW * sv;
        if (ConceptArt.Get("frame-options") is { } ringArt)   // the Armoury rail's ring (CreatorView.Armoury): one continuous thin steel border with its corner caps
        {
            var corner = ConceptArt.OptionsCorner;
            _frame.AddThemeStyleboxOverride("panel", new PaintedButtons.CapStyle { Texture = ringArt, Caps = new PaintedButtons.CapArt(corner.X, corner.Y, corner.X, corner.Y, 0f, 0f), FixedK = ring / ConceptArt.OptionsRing.X, DrawCenter = false });
        }
        else _frame.AddThemeStyleboxOverride("panel", new StyleBoxFlat { DrawCenter = false, BorderColor = new Color(0.55f, 0.55f, 0.56f), BorderWidthLeft = 3, BorderWidthTop = 3, BorderWidthRight = 3, BorderWidthBottom = 3 });
        float inset = Mathf.Max(0f, ring - 2f);   // the floor runs under the ring's inner edge: no gap at any scale
        _floor.Position = o + new Vector2(inset, inset); _floor.Size = _frame.Size - new Vector2(2f * inset, 2f * inset);
        // The title plate and skull: centred on the ring's top edge (plate 3), the live title on the plate's own text area (the shared frame's TitleRectV2).
        float ts = TitleScale * sv;
        var plateCentre = new Vector2(o.X + FrameW * sv / 2f, o.Y + TitleDrop * sv);
        var cutOrigin = plateCentre - new Vector2(TitleCentreX - TitleCut.Position.X, TitleCentreY - TitleCut.Position.Y) * ts;
        _crest.Position = cutOrigin; _crest.Size = new Vector2(TitleCut.Size.X, TitleCut.Size.Y) * ts; _crest.Visible = _crest.Texture is not null;
        var tr = ConceptPanelPage.TitleRectV2;
        var t = new Rect2(cutOrigin + (tr.Position - new Vector2(TitleCut.Position.X, TitleCut.Position.Y)) * ts, tr.Size * ts);
        FitTitle(t);
        float lineH = 30f;
        var info = R(new Rect2(40f, InfoY - lineH / 2f, FrameW - 80f, lineH)); _info.Position = info.Position; _info.Size = info.Size;
        var note = R(new Rect2(40f, NoteY - lineH / 2f, FrameW - 80f, lineH)); _note.Position = note.Position; _note.Size = note.Size;
        var field = R(new Rect2((FrameW - FieldW) / 2f, FieldY, FieldW, FieldH));
        float s = sv * 15f / 14f;   // the frame's v2 pixels as the menus' grid units (as the Armoury prompt)
        Field.Style(sv);
        Field.CustomMinimumSize = Vector2.Zero; Field.Position = field.Position; Field.Size = field.Size;
        if (Mathf.IsEqualApprox(_placedScale, sv) && _placedKey == UiType.Key) { PlacePlates(o, sv); return; }
        _placedScale = sv; _placedKey = UiType.Key;
        var fit = new List<(Control, string, float)>();
        foreach (var (b, gold) in new[] { (_confirm, true), (_skip, false) })
        {
            // The menus' clean blank plates (as OPTIONS' row plates and the HUD editor's): the APPLY and REVERT art carries a neighbour's fragment in its corner and a baked shadow that only the Options frame hides.
            PaintedButtons.Apply(b, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(3, 4, 3, 4), new PaintedButtons.Pad(3, 4, 3, 5), s, true, paintedText: false, goldRest: gold, noGlow: true);
            if (gold) b.AddThemeStyleboxOverride("focus", new StyleBoxFlat { BgColor = Colors.Transparent, DrawCenter = false, BorderColor = new Color(1f, 0.86f, 0.4f), BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
                CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3, CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3, ExpandMarginLeft = 0.5f * s, ExpandMarginRight = 0.5f * s, ExpandMarginTop = 1f * s, ExpandMarginBottom = 1f * s });   // the gold ring on the plate's own edge (the Armoury prompt's)
            ConceptPanelPage.DockText(b, s, gold, goldOnFocus: !gold);
            fit.Add((b, b.Text, (PlateW * sv - b.GetThemeStylebox("normal").GetMinimumSize().X) * 0.92f));
        }
        PaintedButtons.FitGroup(fit, UiType.Plate);   // one size for both
        PlacePlates(o, sv);
        // Focus: the field over the two plates, the plates side by side; nothing leads out of the window.
        Field.FocusNeighborBottom = Field.GetPathTo(_confirm); Field.FocusNeighborTop = Field.GetPathTo(Field); Field.FocusNeighborLeft = Field.GetPathTo(Field); Field.FocusNeighborRight = Field.GetPathTo(Field);
        Field.FocusNext = Field.GetPathTo(_confirm); Field.FocusPrevious = Field.GetPathTo(_skip);
        _confirm.FocusNeighborRight = _confirm.GetPathTo(_skip); _confirm.FocusNeighborLeft = _confirm.GetPathTo(_confirm); _confirm.FocusNeighborTop = _confirm.GetPathTo(Field); _confirm.FocusNeighborBottom = _confirm.GetPathTo(_confirm);
        _skip.FocusNeighborLeft = _skip.GetPathTo(_confirm); _skip.FocusNeighborRight = _skip.GetPathTo(_skip); _skip.FocusNeighborTop = _skip.GetPathTo(Field); _skip.FocusNeighborBottom = _skip.GetPathTo(_skip);
        _confirm.FocusNext = _confirm.GetPathTo(_skip); _skip.FocusNext = _skip.GetPathTo(Field); _confirm.FocusPrevious = _confirm.GetPathTo(Field); _skip.FocusPrevious = _skip.GetPathTo(_confirm);
    }

    /// <summary>
    /// The shared frame's title plate and winged skull (<c>overlay-panel</c>, its blank plate), cut out once: the region <see cref="TitleCut"/> with an alpha of the plate's hexagon (1 px antialiased at the picture's
    /// 4x) joined with the wings' box, so neither the frame's top bar beside the plate nor its interior under it comes along. Null when the picture is missing.
    /// </summary>
    static ImageTexture? TitleArt()
    {
        if (_titleArt is not null) return _titleArt;
        if (ConceptArt.Get("overlay-panel") is not { } tex) return null;
        const float px = PanelFrame.PxPerV2;
        var src = (Image)tex.GetImage().Duplicate(); src.Decompress();
        if (src.HasMipmaps()) src.ClearMipmaps();
        src.Convert(Image.Format.Rgba8);
        var cut = src.GetRegion(new Rect2I((int)(TitleCut.Position.X * px), (int)(TitleCut.Position.Y * px), (int)(TitleCut.Size.X * px), (int)(TitleCut.Size.Y * px)));
        int w = cut.GetWidth(), h = cut.GetHeight();
        byte[] data = cut.GetData();
        var poly = TitlePlateOutline;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float vx = TitleCut.Position.X + (x + 0.5f) / px, vy = TitleCut.Position.Y + (y + 0.5f) / px;
                float inside = float.MaxValue;   // the distance inside the convex outline (v2 pixels; negative outside)
                for (int i = 0; i < poly.Length; i++)
                {
                    var a = poly[i]; var e = poly[(i + 1) % poly.Length] - a;
                    inside = Mathf.Min(inside, (e.X * (vy - a.Y) - e.Y * (vx - a.X)) / e.Length());
                }
                float cover = Mathf.Clamp(inside * px + 0.5f, 0f, 1f);
                if (TitleWings.HasPoint(new Vector2(vx, vy))) cover = 1f;
                int k = (y * w + x) * 4 + 3;
                data[k] = (byte)Mathf.RoundToInt(data[k] * cover);
            }
        var img = Image.CreateFromData(w, h, false, Image.Format.Rgba8, data);
        img.GenerateMipmaps();
        return _titleArt = ImageTexture.CreateFromImage(img);
    }

    /// <summary>
    /// The title on the frame's painted plate: the largest size of the table (title, primary, plate) whose capitals fill at most 60 % of the plate's height (this window's plate is smaller than OPTIONS'),
    /// centred on the plate even when the line is taller than it.
    /// </summary>
    void FitTitle(Rect2 plate)
    {
        var font = UiKit.ConceptFont();
        int size = UiType.Px(UiType.Plate);
        foreach (int unit in new[] { UiType.Title, UiType.Primary, UiType.Plate })
        {
            int px = UiType.Px(unit);
            if (font.GetStringSize(_title.Text, HorizontalAlignment.Left, -1, px).X <= plate.Size.X * 0.92f && px * 0.72f <= plate.Size.Y * 0.6f) { size = px; break; }
        }
        _title.AddThemeFontSizeOverride("font_size", UiType.Snap(size));
        float h = Mathf.Max(plate.Size.Y, font.GetHeight(UiType.Snap(size)));
        _title.Size = new Vector2(plate.Size.X, h);
        _title.Position = new Vector2(plate.Position.X, Mathf.Round(plate.Position.Y + (plate.Size.Y - h) / 2f));
    }

    void PlacePlates(Vector2 o, float sv)
    {
        const float mid = FrameW / 2f;
        foreach (var (b, x) in new[] { (_confirm, mid - PlateGap / 2f - PlateW), (_skip, mid + PlateGap / 2f) })
        {
            b.CustomMinimumSize = Vector2.Zero;
            b.Position = o + new Vector2(x, PlateY) * sv; b.Size = new Vector2(PlateW, PlateH) * sv;
        }
    }

    /// <summary>Esc or pad B: while typing, the field goes back to what it held (and the focus to CONFIRM); otherwise SKIP.</summary>
    public override void _Input(InputEvent e)
    {
        if (Answer is not null || !IsVisibleInTree() || !PadHost.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        if (Field.Editing) { Field.CancelEdit(); _confirm.GrabFocus(); }
        else Skip();
    }

    /// <summary>CONFIRM: the typed name (cleaned; empty keeps the player number) is saved with the options.</summary>
    public void Confirm()
    {
        if (Answer is not null) return;
        string name = PlayerNameText.Clean(Field.Text);
        _services.UpdateSettings(x => x with { Options = x.Options with { Nickname = name, NicknameAsked = true } });
        Close("confirm");
    }

    /// <summary>SKIP: the name stays as it was (empty: the player number); the prompt is not asked again.</summary>
    public void Skip()
    {
        if (Answer is not null) return;
        _services.UpdateSettings(x => x with { Options = x.Options with { NicknameAsked = true } });
        Close("skip");
    }

    void Close(string answer)
    {
        Answer = answer;
        _services.SaveNow();
        GD.Print($"nickname prompt: {answer} ({(_services.Settings.Options.Nickname.Length > 0 ? "a name is set" : "no name: the player number")})");
        _closed();
        QueueFree();
    }
}

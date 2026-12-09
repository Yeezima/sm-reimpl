using System;
using System.Collections.Generic;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>
/// The first-start NICKNAME prompt (batch 11, owner cards 38 and 39, 2026-12-09, plate 3; ours): a menu window over the main menu, out of focus behind it, in the Armoury prompt's frame style (the shared painted frame,
/// <c>overlay-panel</c>, the live title on its plate): one line, "OTHER PLAYERS SEE THIS NAME IN WARFRONT AND CLASSIC PVP."; the focused field (<see cref="NicknameField"/>, editing at once); CONFIRM (the gold plate)
/// and SKIP (the dark plate), equal and centred; and the small line "SKIP KEEPS YOUR PLAYER NUMBER. ASKED ONCE; CHANGE IT ANY TIME IN OPTIONS, INTERFACE.". Enter or pad A in the field confirms; Esc or pad B
/// while typing puts the field back, otherwise skips. Asked once (<see cref="NicknamePromptRule"/>): the asked flag is saved when it opens. It covers only the main menu: Warfront's first run and the loading come after it.
/// </summary>
public sealed partial class NicknamePromptView : Control
{
    public const string Info = "OTHER PLAYERS SEE THIS NAME IN WARFRONT AND CLASSIC PVP.";
    public const string Note = "SKIP KEEPS YOUR PLAYER NUMBER. ASKED ONCE; CHANGE IT ANY TIME IN OPTIONS, INTERFACE.";

    /// <summary>The window in the shared frame's own v2 pixels (two slices taller than the Armoury prompt's, for the four lines): the frame, the field, the plates and the lines' centres.</summary>
    /// <summary>Everything stands below the frame's rule (v2 y 116) and above its bottom strip (y 347 with the two slices), as plate 3 has the line well under the title plate.</summary>
    const float FrameW = 736f, FieldW = 408f, FieldH = 40f, FieldY = 170f, InfoY = 146f, PlateW = 224f, PlateH = 42f, PlateGap = 40f, PlateY = 244f, NoteY = 318f;
    const int Slices = 2;
    static float FrameH => PanelFrame.OverlayH + PanelFrame.ExtraV2(Slices);

    readonly CustomizerServices _services;
    readonly Action _closed;
    readonly ColorRect _blur = new() { Name = "NicknamePromptBlur", MouseFilter = MouseFilterEnum.Ignore };
    readonly TextureRect _frame = new() { Name = "NicknamePromptFrame", MouseFilter = MouseFilterEnum.Stop, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, TextureFilter = TextureFilterEnum.LinearWithMipmaps };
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
    /// <summary>How the prompt was closed: "confirm" or "skip" (null while open; the self-test reads it).</summary>
    public string? Answer { get; private set; }

    public NicknamePromptView(CustomizerServices services, Action closed)
    {
        _services = services; _closed = closed;
        Name = "NicknamePrompt";
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        // The main menu out of focus behind the window (plate 3): the screen's high mip, darkened (the Armoury's blur, a little darker).
        _blur.Material = new ShaderMaterial { Shader = new Shader { Code = "shader_type canvas_item;\nuniform sampler2D scr : hint_screen_texture, filter_linear_mipmap;\nvoid fragment() { vec3 c = textureLod(scr, SCREEN_UV, 3.5).rgb; COLOR = vec4(c * 0.62, 1.0); }" } };
        _blur.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_blur);
        _frame.Texture = PanelFrame.Texture("overlay-panel", Slices);
        AddChild(_frame);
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

    /// <summary>The window centred at about half the screen's width (plate 3: about 1000 px of a 1920 px screen), every part on the frame's own grid.</summary>
    void Place()
    {
        if (Size.X < 8f || Size.Y < 8f) return;
        float sv = Mathf.Max(0.2f, Mathf.Min(Size.X * 0.575f / FrameW, Size.Y * 0.6f / FrameH));   // about 1100 px of a 1920 px screen (plate 3: about 1000; the shared frame's plate is smaller than the mockup's)
        var o = new Vector2(Mathf.Round((Size.X - FrameW * sv) / 2f), Mathf.Round((Size.Y - FrameH * sv) / 2f));
        Rect2 R(Rect2 r) => new(o + r.Position * sv, r.Size * sv);
        _frame.Position = o; _frame.Size = new Vector2(FrameW, FrameH) * sv;
        var t = R(ConceptPanelPage.TitleRectV2);
        FitTitle(t);
        float lineH = 30f;
        var info = R(new Rect2(60f, InfoY - lineH / 2f, FrameW - 120f, lineH)); _info.Position = info.Position; _info.Size = info.Size;
        var note = R(new Rect2(60f, NoteY - lineH / 2f, FrameW - 120f, lineH)); _note.Position = note.Position; _note.Size = note.Size;
        var field = R(new Rect2((FrameW - FieldW) / 2f, FieldY, FieldW, FieldH));
        float s = sv * 15f / 14f;   // the frame's v2 pixels as the menus' grid units (as the Armoury prompt)
        Field.Style(sv);
        Field.CustomMinimumSize = Vector2.Zero; Field.Position = field.Position; Field.Size = field.Size;
        if (Mathf.IsEqualApprox(_placedScale, sv) && _placedKey == UiType.Key) { PlacePlates(o, sv); return; }
        _placedScale = sv; _placedKey = UiType.Key;
        var fit = new List<(Control, string, float)>();
        foreach (var (b, gold) in new[] { (_confirm, true), (_skip, false) })
        {
            PaintedButtons.Apply(b, "opt-apply-dark", "opt-apply-gold", new PaintedButtons.Pad(3, 4, 3, 4), new PaintedButtons.Pad(3, 4, 3, 5), s, true, paintedText: false, goldRest: gold, noGlow: true);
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

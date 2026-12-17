using System;
using System.Collections.Generic;
using Godot;

namespace SmClient.Customizer;

/// <summary>
/// The row controls drawn as the concept's panel 04 draws them (phase 4b, docs/ui-concept-textures.md "Phase 4b"): the arrow pill, the OFF / ON switch and the amber slider are the concept's own pixels
/// (opt-pill, opt-switch-off, opt-switch-on, opt-slider-track / -fill / -knob), the label is live Oswald at the concept's cap height. All sizes are the concept's own pixels times <c>s</c> (the window's scale);
/// behaviour, focus, keys and handlers are the steel rows' own. Ours.
/// </summary>
public static partial class UiKit
{
    /// <summary>The concept's own sizes in its 780 x 440 screen: row pitch, label and value fonts, control heights and widths, in concept pixels.</summary>
    public const float ConceptRowPitch = 31.2f, ConceptLabelFont = 14.3f, ConceptValueFont = 12.6f, ConceptPillW = 116.2f, ConceptPillH = 21f, ConceptSwitchW = 74.7f, ConceptSwitchH = 22f, ConceptSliderH = 17.7f;

    static readonly Dictionary<(string, int), ImageTexture> ScaledArt = new();

    /// <summary>A painted piece resampled by <paramref name="k"/> (the 4x art at the window's scale: <c>s / 4</c>), cached; a nine-patch does not scale its corners, so the corners are made the right size here.</summary>
    public static ImageTexture? ConceptScaled(string name, float k)
    {
        int key = Mathf.RoundToInt(k * 200f);
        if (ScaledArt.TryGetValue((name, key), out var cached)) return cached;
        if (ConceptArt.Get(name) is not { } tex) return null;
        var img = (Image)tex.GetImage().Duplicate(); img.Decompress();
        if (img.HasMipmaps()) img.ClearMipmaps();
        img.Resize(Mathf.Max(2, Mathf.RoundToInt(img.GetWidth() * key / 200f)), Mathf.Max(2, Mathf.RoundToInt(img.GetHeight() * key / 200f)), Image.Interpolation.Lanczos);
        return ScaledArt[(name, key)] = ImageTexture.CreateFromImage(img);
    }

    static FontVariation? _conceptFont;
    /// <summary>
    /// The menus' row lettering: since classic-ui-1210 M1 the ramp's row face, DejaVu Sans Bold at its natural width (<see cref="UiText.RowFont"/>); under <c>--old-menu-text</c> the concept's lettering of before,
    /// Oswald squeezed to 84 % in width (<see cref="ConceptFontOld"/>).
    /// </summary>
    public static FontVariation ConceptFont() => UiText.Old ? ConceptFontOld() : UiText.RowFont;

    /// <summary>The concept's row lettering of before M1: Oswald squeezed to 84 % in width (the concept's face is narrower than Oswald at the same cap height).</summary>
    public static FontVariation ConceptFontOld() => _conceptFont ??= new FontVariation { BaseFont = Steel.CondensedFont(), VariationTransform = new Transform2D(new Vector2(0.84f, 0f), new Vector2(0f, 1f), Vector2.Zero), VariationEmbolden = 0.32f, SpacingGlyph = -1 };

    /// <summary>A bare slider (the emblem importer's zoom) in the Options slider's own art at the window's scale <paramref name="s"/> (px per concept pixel): channel, amber fill and knob; the slider keeps its range, keys and focus.</summary>
    public static void ConceptSliderStyle(HSlider slider, float s)
    {
        float k = s * UiTextureBuilder.GridPerV2 / 4f;
        if (ConceptScaled("opt-slider-track", k) is not { } track || ConceptScaled("opt-slider-fill", k) is not { } fill) return;
        float h = ConceptSliderH * s;
        StyleBoxTexture Box(Texture2D tex, float ml, float mr, Color mod, float el, float er) => new()
        {
            Texture = tex, TextureMarginLeft = ml * k, TextureMarginRight = mr * k, TextureMarginTop = 6 * k, TextureMarginBottom = 6 * k, ModulateColor = mod,
            AxisStretchHorizontal = StyleBoxTexture.AxisStretchMode.Stretch, AxisStretchVertical = StyleBoxTexture.AxisStretchMode.Stretch,
            ContentMarginTop = h / 2f, ContentMarginBottom = h / 2f, ExpandMarginLeft = el, ExpandMarginRight = er,
        };
        slider.AddThemeStyleboxOverride("slider", Box(track, 56, 64, Colors.White, 7f * s, 7.5f * s));
        slider.AddThemeStyleboxOverride("grabber_area", Box(fill, 22, 6, Colors.White, 0f, 0f));
        slider.AddThemeStyleboxOverride("grabber_area_highlight", Box(fill, 22, 6, ConceptArt.Warm, 0f, 0f));
        slider.AddThemeIconOverride("grabber", MenuSlider.ConceptKnob(s, false)); slider.AddThemeIconOverride("grabber_highlight", MenuSlider.ConceptKnob(s, true)); slider.AddThemeIconOverride("grabber_disabled", MenuSlider.ConceptKnob(s, false));
    }

    /// <summary>The face of a page title on its plate and of every header: Oswald capitals (classic-ui-1210 M1 ramp); the squeezed concept face under <c>--old-menu-text</c>.</summary>
    public static Font TitleFace() => UiText.Old ? ConceptFontOld() : UiText.HeadFont;

    static FontVariation? _noteFont;
    /// <summary>The lettering of notes and hints: the ramp's row face since M1 (sentence case); under <c>--old-menu-text</c> the running capitals of before (<see cref="NoteFontOld"/>).</summary>
    public static FontVariation NoteFont() => UiText.Old ? NoteFontOld() : UiText.RowFont;

    /// <summary>The lettering of running capital notes of before M1: the concept face with open tracking (the row face is squeezed for labels and reads too tight over a whole sentence in capitals).</summary>
    public static FontVariation NoteFontOld() => _noteFont ??= new FontVariation { BaseFont = Steel.CondensedFont(), VariationEmbolden = 0.1f, SpacingGlyph = 1, SpacingSpace = 3 };

    public sealed partial class MenuChoice
    {
        bool _concept;
        float _cs = 1f, _cCtlW;
        /// <summary>The row's height in concept pixels (the concept's own 31.2; the steel pages use a tighter pitch so a long page fits two columns).</summary>
        public float ConceptPitch { get; set; } = ConceptRowPitch;

        /// <summary>The width the control needs at scale <paramref name="s"/> (a pill grows past the concept's 117 for a long value).</summary>
        public float ConceptControlWidth(float s)
        {
            if (_isSwitch) return ConceptSwitchW * s;
            var font = ConceptFont(); float w = 0f; int size = UiType.Px(UiType.Value);
            foreach (var v in _values) w = Mathf.Max(w, font.GetStringSize(UiText.Value(v), HorizontalAlignment.Left, -1, size).X);
            return Mathf.Max(ConceptPillW * s, w + 36f * s);
        }

        public float ConceptLabelWidth(float s) => ConceptFont().GetStringSize(Text, HorizontalAlignment.Left, -1, UiType.Px(UiType.Label)).X;

        /// <summary>Draws the row in the concept's style: label column <paramref name="labelW"/> then the control (px); <paramref name="s"/> is the window's scale.</summary>
        public MenuChoice UseConcept(float s, float labelW, float ctlW)
        {
            UseSteel(labelW);
            _concept = true; _cs = s; _cCtlW = ctlW;
            TextureFilter = TextureFilterEnum.LinearWithMipmaps;   // the painted art has mipmaps: one clean shrink onto the window
            CustomMinimumSize = new Vector2(labelW + ctlW, ConceptPitch * s);
            AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Label)); AddThemeFontOverride("font", ConceptFont());
            ClipText = false;
            _value.AddThemeFontOverride("font", ConceptFont());
            _value.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Value));
            _value.SetAnchorsPreset(LayoutPreset.TopLeft);
            _value.VerticalAlignment = VerticalAlignment.Center;
            PlaceValue();
            Paint(false);
            return this;
        }

        void PlaceValue()
        {
            var r = ConceptRect();
            float d = UiText.CentreOffset(_value.GetThemeFont("font"), _value.GetThemeFontSize("font_size"));   // classic-ui-1210 M1: the value's capitals in the pill's middle
            _value.Position = r.Position + new Vector2(0f, d); _value.Size = r.Size;
            _value.SetMeta(UiTextAudit.PadBoxMeta, new Rect2(0f, -d, r.Size.X, r.Size.Y));   // the padding check measures it in the pill
        }

        /// <summary>The control's rectangle in the row's own pixels (the comparison tool reads it).</summary>
        public Rect2 ConceptControlRect => ConceptRect();

        /// <summary>The label column's width in the row's own pixels (the fit test reads it).</summary>
        public float LabelColumn => _concept ? _labelWidth : 0f;

        /// <summary>Every pill of the page is as wide as the widest one (set by the page; a switch keeps its art's width).</summary>
        public bool FixedPill { get; set; }

        float ConceptControlW() => _isSwitch ? ConceptSwitchW * _cs : FixedPill ? _cCtlW : Mathf.Min(_cCtlW, ConceptControlWidth(_cs));

        /// <summary>When 0 or more (the Options rows since ui-slice1-build-1208): the control starts this far after the label column, where the sliders' tracks start (one control x per column), and a fixed pill ends at the column's end.</summary>
        public float StartInset { get; set; } = -1f;

        Rect2 ConceptRect()
        {
            float h = (_isSwitch ? ConceptSwitchH : ConceptPillH) * _cs, w = ConceptControlW();
            float x = _labelWidth + Mathf.Min(8f * _cs, Mathf.Max(0f, _cCtlW - w));   // pills and switches start at the same x
            if (StartInset >= 0f) { x = _labelWidth + StartInset; if (!_isSwitch) w = Mathf.Max(8f * _cs, Mathf.Min(w, _cCtlW - StartInset)); }
            return new Rect2(x, (ConceptPitch * _cs - h) / 2f, w, h);
        }

        /// <summary>The keyboard and pad focus is a gold ring round the control, distinct from the open tab's gold plate (ui-slice1-build-1208, plate 3; the Options rows). Off: the art gone gold (the panel pages).</summary>
        public bool FocusRing { get; set; }

        void DrawConcept()
        {
            var r = ConceptRect(); bool lit = (HasFocus() || _hover) && !Disabled;
            var c = GetCanvasItem();
            bool ring = FocusRing && HasFocus() && !Disabled;
            var mod = Disabled ? new Color(0.5f, 0.5f, 0.5f) : ring ? ConceptArt.Warm : HasFocus() ? new Color(1.75f, 1.32f, 0.58f) : lit ? ConceptArt.Warm : Colors.White;   // the focus is the painted art gone gold, not a rectangle round it (or, with FocusRing, a ring)
            if (ring) DrawFocusRing(this, r, _cs);
            if (_isSwitch)
            {
                if (ConceptArt.Get(_index == 1 ? "opt-switch-on" : "opt-switch-off") is { } tex) { var art = tex.GetSize() / 4f * UiTextureBuilder.GridPerV2 * _cs; DrawTextureRect(tex, new Rect2(r.GetCenter() - art / 2f, art), false, mod); }   // each art at its own size (v2: ON 76 x 21, OFF 75 x 22 in the page's pixels), centred on the control
                var font = ConceptFont(); int size = UiType.Px(UiType.Value);
                string word = UiText.Value(_values[_index]);
                float artW = (ConceptArt.Get(_index == 1 ? "opt-switch-on" : "opt-switch-off")?.GetWidth() ?? 320) / 4f * UiTextureBuilder.GridPerV2 * _cs;
                float cx = r.GetCenter().X - artW / 2f + artW * (_index == 1 ? 0.307f : 0.631f);   // the word's centre on the concept's art (ON: 308 of 283..364.5, OFF: 650.5 of 600..680 in v2)
                float w = font.GetStringSize(word, HorizontalAlignment.Left, -1, size).X;
                var ink = Disabled ? Steel.TextOff : _index == 1 ? new Color(0.20f, 0.13f, 0.02f) : new Color(0.84f, 0.83f, 0.80f);
                DrawString(font, new Vector2(cx - w / 2f, r.Position.Y + (r.Size.Y + font.GetAscent(size) - font.GetDescent(size)) / 2f), word, HorizontalAlignment.Left, -1, size, ink);
            }
            else if (ConceptArt.Get("opt-pill") is { } pill)
                CrispArt.Patch(this, pill, r, 72f, 72f, 8f, 8f, _cs * UiTextureBuilder.GridPerV2 / 4f, mod);   // ui/text-scale: the 4x art shrunk once, caps at the art's own proportion
        }
    }

    /// <summary>
    /// The Options focus ring (ui-slice1-build-1208, plate 3): a crisp gold outline 2.5 concept px outside the control with a faint outer glow, even on all four sides, so keyboard and pad focus never reads as the open
    /// tab's gold plate or a chosen value. Ours.
    /// </summary>
    public static void DrawFocusRing(CanvasItem on, Rect2 r, float s)
    {
        float w = Mathf.Max(1.5f, Mathf.Round(1.4f * s)), grow = 2.5f * s;
        var ring = r.Grow(grow);
        on.DrawRect(ring.Grow(w), new Color(1f, 0.80f, 0.32f, 0.22f), false, w);   // the glow
        on.DrawRect(ring, new Color(1f, 0.86f, 0.42f), false, w);
    }

    public sealed partial class MenuSlider
    {
        public string LabelText => _label.Text;
        /// <summary>The focus is a gold ring round the track (see <see cref="MenuChoice.FocusRing"/>).</summary>
        public bool FocusRing { get; set; }
        /// <summary>The row's height in concept pixels (see <see cref="MenuChoice.ConceptPitch"/>).</summary>
        public float ConceptPitch { get; set; } = ConceptRowPitch;
        /// <summary>The track's rectangle in the row's own pixels, set by <see cref="UseConcept"/> (the comparison tool reads it).</summary>
        public Rect2 ConceptTrackRect { get; private set; }
        static readonly Dictionary<int, ImageTexture> KnobCache = new();
        SliderArt? _art;

        static ImageTexture BlankKnob(int w, int h) => ImageTexture.CreateFromImage(Image.CreateEmpty(w, h, false, Image.Format.Rgba8));

        /// <summary>Draws the concept slider's channel, fill and knob from the 4x art (see <see cref="CrispArt"/>).</summary>
        sealed partial class SliderArt : Control
        {
            readonly MenuSlider _owner;
            float _k; Rect2 _track; int _kw, _kh;
            public bool Hover;
            public SliderArt(MenuSlider owner) { _owner = owner; }
            public void Configure(float k, Rect2 track, int kw, int kh) { _k = k; _track = track; _kw = kw; _kh = kh; QueueRedraw(); }

            public override void _Draw()
            {
                if (_k <= 0f || ConceptArt.Get("opt-slider-track") is not { } track || ConceptArt.Get("opt-slider-fill") is not { } fill || ConceptArt.Get("opt-slider-knob") is not { } knob) return;
                var slider = _owner.Slider; bool hot = slider.HasFocus() || Hover;
                CrispArt.Patch(this, track, _track, 56f, 64f, 6f, 6f, _k, Colors.White);
                double span = slider.MaxValue - slider.MinValue;
                float ratio = span <= 0.0 ? 0f : (float)((slider.Value - slider.MinValue) / span);
                float sx = slider.Position.X, area = Mathf.Max(0f, slider.Size.X - _kw);
                float fillW = area * ratio + _kw / 2f;
                CrispArt.Patch(this, fill, new Rect2(sx, _track.Position.Y, fillW, _track.Size.Y), 22f, 6f, 6f, 6f, _k, hot ? ConceptArt.Warm : Colors.White);
                var mod = hot ? new Color(1.18f, 1.08f, 0.9f) : Colors.White;
                DrawTextureRect(knob, new Rect2(sx + area * ratio, _track.Position.Y + (_track.Size.Y - _kh) / 2f, _kw, _kh), false, mod);
                if (_owner.FocusRing && slider.HasFocus() && slider.Editable) DrawFocusRing(this, _track, _k * 4f / UiTextureBuilder.GridPerV2);   // plate 3: the ring round the track
            }
        }

        /// <summary>The knob scaled to the window (cached by scale), optionally warmed for the focus.</summary>
        internal static ImageTexture ConceptKnob(float s, bool warm)
        {
            int key = Mathf.RoundToInt(s * 20f) * 2 + (warm ? 1 : 0);
            if (KnobCache.TryGetValue(key, out var cached)) return cached;
            var img = (Image)ConceptArt.Get("opt-slider-knob")!.GetImage().Duplicate();
            img.Decompress();
            img.Resize(Mathf.Max(4, Mathf.RoundToInt(16f * s)), Mathf.Max(4, Mathf.RoundToInt(17f * s)), Image.Interpolation.Lanczos);
            if (warm) for (int y = 0; y < img.GetHeight(); y++) for (int x = 0; x < img.GetWidth(); x++) { var p = img.GetPixel(x, y); img.SetPixel(x, y, new Color(Mathf.Min(1f, p.R * 1.18f), Mathf.Min(1f, p.G * 1.08f), p.B * 0.9f, p.A)); }
            return KnobCache[key] = ImageTexture.CreateFromImage(img);
        }

        public float ConceptLabelWidth(float s) => ConceptFont().GetStringSize(_label.Text, HorizontalAlignment.Left, -1, UiType.Px(UiType.Label)).X;

        /// <summary>shared-menu-1217: the width the value's words take in the concept row (the row lettering at the value level, plus the label's own margins): the shown words, at least as wide as
        /// <paramref name="sample"/> (a page passes the widest words its sliders can show, such as "100%").</summary>
        public float ConceptValueWidth(string? sample = null)
        {
            var font = ConceptFont(); int size = UiType.Px(UiType.Value);
            float w = font.GetStringSize(_value.Text, HorizontalAlignment.Left, -1, size).X;
            if (sample is not null) w = Mathf.Max(w, font.GetStringSize(UiText.Value(sample), HorizontalAlignment.Left, -1, size).X);
            return Mathf.Ceil(w + (_value.GetThemeStylebox("normal")?.GetMinimumSize().X ?? 0f));
        }

        /// <summary>crosshair-1201: shows a value set from outside (another row changed it) without calling the row's handler: the knob, the fill and the words.</summary>
        public void SetValueQuiet(double value, string text)
        {
            Slider.SetValueNoSignal(value);
            ShowValue(text);
            _art?.QueueRedraw();
            Slider.QueueRedraw();
        }

        /// <summary>The concept's slider row: label column <paramref name="labelW"/>, the track <paramref name="trackW"/> wide (concept art), then the value (px; <paramref name="s"/> is the window's scale).</summary>
        /// <param name="valueEdge">When above 0 (the Options rows since ui-slice1-build-1208, plate 3): the value is right-aligned with its right edge here (row pixels), so every number of a column ends at one edge.</param>
        public MenuSlider UseConcept(float s, float labelW, float trackW, float valueW, float valueEdge = 0f)
        {
            UseSteel(labelW, valueW);
            float tx = labelW + 8f * s;   // the track starts where the pills and switches do (one control x per column)
            float k = s * UiTextureBuilder.GridPerV2 / 4f;   // the art is the v2 reference at x4 (v2 pixels are 14/15 of the page's grid pixels)
            if (ConceptArt.Get("opt-slider-track") is null || ConceptArt.Get("opt-slider-fill") is null) return this;
            float h = ConceptSliderH * s;
            ConceptTrackRect = new Rect2(tx, (ConceptPitch * s - h) / 2f + 3f * s, trackW, h);
            CustomMinimumSize = new Vector2(tx + trackW + valueW + 6f * s, ConceptPitch * s);
            _label.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Label)); _label.AddThemeFontOverride("font", ConceptFont()); _value.AddThemeFontOverride("font", ConceptFont());
            _label.VerticalAlignment = VerticalAlignment.Center;
            _label.SetAnchorsPreset(LayoutPreset.TopLeft); _label.Position = Vector2.Zero; _label.Size = new Vector2(labelW, ConceptPitch * s);
            // ui/text-scale: the slider keeps its range, keys, mouse and focus, but its channel, amber fill and knob are drawn by the row's art control from the 4x art (CrispArt), so they are shrunk once onto the
            // window's pixels; the slider's own boxes are empty and its knob is a blank of the same size (the knob's travel, the mouse mapping, is the real one).
            int kw = Mathf.Max(4, Mathf.RoundToInt(16f * s)), kh = Mathf.Max(4, Mathf.RoundToInt(17f * s));
            var none = new StyleBoxEmpty { ContentMarginTop = h / 2f, ContentMarginBottom = h / 2f };
            foreach (var box in new[] { "slider", "grabber_area", "grabber_area_highlight" }) Slider.AddThemeStyleboxOverride(box, none);
            var blank = BlankKnob(kw, kh);
            foreach (var icon in new[] { "grabber", "grabber_highlight", "grabber_disabled" }) Slider.AddThemeIconOverride(icon, blank);
            if (_art is null)
            {
                _art = new SliderArt(this) { Name = "SliderArt", MouseFilter = MouseFilterEnum.Ignore, TextureFilter = TextureFilterEnum.LinearWithMipmaps };
                _art.SetAnchorsPreset(LayoutPreset.FullRect);
                AddChild(_art); MoveChild(_art, 0);
                Slider.ValueChanged += _ => _art.QueueRedraw();
                Slider.FocusEntered += () => _art.QueueRedraw(); Slider.FocusExited += () => _art.QueueRedraw();
                Slider.MouseEntered += () => { _art.Hover = true; _art.QueueRedraw(); }; Slider.MouseExited += () => { _art.Hover = false; _art.QueueRedraw(); };
            }
            _art.Configure(k, ConceptTrackRect, kw, kh);
            // The slider's own rectangle is the knob's travel (the track's caps stick out of it): from 7 px in to 7.5 px before the track's end (v2: the knob sits flush with the channel's end).
            Slider.SetAnchorsPreset(LayoutPreset.TopLeft);
            Slider.Position = new Vector2(tx + 7f * s, (ConceptPitch * s - h) / 2f + 3f * s); Slider.Size = new Vector2(trackW - 14.5f * s, h);   // the concept's sliders hang 3 px below the label's centre
            _value.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Value));
            _value.HorizontalAlignment = HorizontalAlignment.Left; _value.VerticalAlignment = VerticalAlignment.Center;
            _value.SetAnchorsPreset(LayoutPreset.TopLeft);
            _value.Position = new Vector2(tx + trackW + 6f * s, 0f); _value.Size = new Vector2(valueW, ConceptPitch * s);
            if (valueEdge > 0f)
            {
                float left = tx + trackW + 4f * s;   // the room after the track up to the column's value edge
                _value.HorizontalAlignment = HorizontalAlignment.Right; _value.ClipText = false;
                // Review 1 (Fable, ui-slice1 repair): the label's right edge stays on the value edge. In a narrow column (the track at its floor) the room is smaller than valueW; a wider label used to run past the edge and the
                // scroll area cut the text ("100%" read "10"). Its box now ends at the edge, and if a text ever needs more than the room the label grows to the left (over the track's end), never past the column.
                float room = Mathf.Max(1f, valueEdge - left);
                _value.GrowHorizontal = GrowDirection.Begin;
                // shared-menu-1217: the box is set by its offsets, not by Position and Size. Size is clamped to the label's minimum (its text) and grows to the right, so a text wider than the room ended past
                // the edge (Graphics, HUD and Crosshair values 5 to 8 px apart; Sound's 100% 4 px past its row); offsets keep the end on the edge and a wider text grows left (GrowDirection.Begin), also when
                // the text changes later. The pages give the room for their widest value (ConceptValueWidth), so the text stays clear of the track.
                _value.OffsetLeft = valueEdge - room; _value.OffsetRight = valueEdge; _value.OffsetTop = 0f; _value.OffsetBottom = ConceptPitch * s;
                CustomMinimumSize = new Vector2(Mathf.Max(CustomMinimumSize.X, valueEdge), ConceptPitch * s);
            }
            return this;
        }
    }
}

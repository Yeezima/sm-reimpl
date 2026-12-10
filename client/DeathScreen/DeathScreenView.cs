using System;
using System.Collections.Generic;
using Godot;
using SmClient.Customizer;
using SmClient.Looks;
using SmSim;

namespace SmClient;

/// <summary>
/// Death screen redesign M1 and M3 (lead 43; owner-approved plan revision 2, 2026-12-01): the Classic death screen drawn in the menu kit's look. The centre holds only SLAIN and
/// "RESPAWN IN n"; the panel at the centre left holds the killer card (frozen at the kill's receipt: <see cref="DeathCard"/>) or a compact panel (a fall, the own hand, an unknown cause),
/// then the footer: painted key caps (the kit's <c>tab-dark</c> plate) with the actions, the spawn place in the kit's pale-gold value colour, and one light-red loadout error line.
/// A late error after the respawn shows alone at the old hint's place. Every position comes from <see cref="DeathScreenLayout"/> (HUD virtual units, 1080 high); text is Oswald
/// (<see cref="UiKit.ConceptFont"/>) at <see cref="UiType.Px"/> of its level, so it is whole window pixels; the frame is the painted <c>frame-options</c> ring at 0.47 round a dark floor.
/// The HUD's bar, kill feed and score box are not touched. <b>Layout and look: ours (plan sections 3 and 6); the card's fields after the original's <c>killer_mc</c>.</b>
/// </summary>
public sealed partial class DeathScreenView : Control
{
    /// <summary>What to draw this frame (null: nothing but a late error).</summary>
    public DeathScreenInputs? Inputs { get; set; }
    /// <summary>A loadout error after the respawn (no panel up): drawn alone at the old place; empty: none.</summary>
    public string LateError { get; set; } = "";
    /// <summary>The killer's emblem (his shoulder decal's picture), or null: the side emblem stands in.</summary>
    public Texture2D? Emblem { get; set; }
    /// <summary>The HUD whose art (kill feed pictures, side emblems) the panel shows.</summary>
    public Hud? Art { get; set; }
    /// <summary><c>--death-screen-demo</c>: a "PLACEHOLDER DEMONSTRATION" caption at the bottom right (the values are made up).</summary>
    public bool DemoCaption { get; set; }

    /// <summary>The last layout drawn (window size, virtual size, result): the selftest and the demo's log read it.</summary>
    public DeathScreenLayoutResult? LastLayout { get; private set; }
    public float LastHudScale { get; private set; } = 1f;

    static readonly Color TitleRed = new(0.9f, 0.08f, 0.07f), EnemyRed = new(0.93f, 0.2f, 0.14f), AllyGold = new(0.93f, 0.76f, 0.24f);
    static readonly Color ErrorRed = new(1f, 0.47f, 0.42f), Shadow = new(0f, 0f, 0f, 0.85f), Floor = new(0.045f, 0.042f, 0.04f, 0.94f), Rule = new(0.62f, 0.6f, 0.55f, 0.35f);
    static readonly Color MeterTrack = new(0.12f, 0.12f, 0.12f, 1f), ArmourFill = new(0.4f, 1f, 0.9f), HealthFill = new(0.86f, 0.04f, 0.04f);

    FontVariation? _font;
    float _scale = 1f;
    StyleBoxTexture? _ring, _cap, _meter;
    int _ringKey = -1, _capKey = -1, _meterKey = -1;

    public DeathScreenView()
    {
        Name = "DeathScreen";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        TextureFilter = TextureFilterEnum.Linear;
    }

    public override void _Ready() => _font = UiKit.ConceptFontOld();   // classic-ui-1210 M1: the death screen keeps its lettering (owner, 2026-12-10)

    public override void _Process(double delta) => QueueRedraw();

    /// <summary>A text's width in virtual units at a level, as the view draws it (the layout's measure).</summary>
    public float MeasureVirtual(string text, int level)
    {
        if (_font is null || text.Length == 0) return 0f;
        return _font.GetStringSize(text, HorizontalAlignment.Left, -1, UiType.PxInMatch(level)).X / MathF.Max(0.01f, _scale);
    }

    /// <summary>Lays out <paramref name="input"/> for the current window (the view's own measure); null before the view is in the tree.</summary>
    public DeathScreenLayoutResult? LayoutFor(DeathScreenInputs input)
    {
        var size = GetViewportRect().Size;
        if (size.Y <= 0f || _font is null) return null;
        _scale = size.Y / 1080f;
        return DeathScreenLayout.Compute(size.X / _scale, 1080f, input, MeasureVirtual);
    }

    public override void _Draw()
    {
        LastLayout = null;
        if (_font is null) return;
        var size = GetViewportRect().Size;
        if (size.Y <= 0f) return;
        _scale = size.Y / 1080f;
        LastHudScale = _scale;
        if (Inputs is { } input)
        {
            var layout = DeathScreenLayout.Compute(size.X / _scale, 1080f, input, MeasureVirtual);
            LastLayout = layout;
            if (!layout.Panel.IsEmpty) DrawFrame(layout.Panel);
            foreach (var item in layout.Items) DrawItem(item, input.Card);
        }
        else if (LateError.Length > 0)
            foreach (var item in DeathScreenLayout.LateError(size.X / _scale, LateError, MeasureVirtual)) DrawItem(item, null);
        if (DemoCaption) Text("PLACEHOLDER DEMONSTRATION: MADE-UP VALUES", new DeathBox(size.X / _scale - 24f - MeasureVirtual("PLACEHOLDER DEMONSTRATION: MADE-UP VALUES", DeathScreenLayout.Small), 1040f, size.X / _scale - 24f, 1063f), DeathScreenLayout.Small, Steel.TextDim, true);
    }

    Rect2 Px(DeathBox b) => new(MathF.Round(b.X0 * _scale), MathF.Round(b.Y0 * _scale), MathF.Round(b.W * _scale), MathF.Round(b.H * _scale));

    void DrawItem(DeathItem item, DeathCard? card)
    {
        switch (item.Kind)
        {
            case DeathItemKind.Title:
                Centred(item.Text, item.Box, item.Level, TitleRed, emboss: true);
                break;
            case DeathItemKind.Countdown:
                Centred(item.Text, item.Box, item.Level, Steel.Text, emboss: true);
                break;
            case DeathItemKind.Header:
            case DeathItemKind.SideClass:
            case DeathItemKind.VitalsLabel:
                Text(item.Text, item.Box, item.Level, Steel.TextDim);
                break;
            case DeathItemKind.CompactTitle:
            case DeathItemKind.WeaponName:
            case DeathItemKind.HintAction:
            case DeathItemKind.PerkName:
            case DeathItemKind.Distance:
                Text(item.Text, item.Box, item.Level, Steel.Text);
                break;
            case DeathItemKind.NameLine:
                Text(item.Text, item.Box, item.Level, card?.Kind == DeathCardKind.Ally ? AllyGold : EnemyRed);
                break;
            case DeathItemKind.HeadshotTag:
            case DeathItemKind.HintValue:
                Text(item.Text, item.Box, item.Level, Steel.GoldHi);
                break;
            case DeathItemKind.VitalsNumber:
                Text(item.Text, item.Box, item.Level, item.Index == 0 ? Steel.Gold : TitleRed);
                break;
            case DeathItemKind.ErrorLine:
                Text(item.Text, item.Box, item.Level, ErrorRed, outline: Inputs is null);
                break;
            case DeathItemKind.Divider:
                DrawRect(new Rect2(MathF.Round(item.Box.X0 * _scale), MathF.Round(item.Box.Y0 * _scale), MathF.Round(item.Box.W * _scale), MathF.Max(1f, MathF.Round(_scale))), Rule);
                break;
            case DeathItemKind.KeyCap:
                DrawKeyCap(item);
                break;
            case DeathItemKind.Emblem:
                DrawEmblem(Px(item.Box), card);
                break;
            case DeathItemKind.SideIcon:
                if (card is not null && Art?.SidePiece(card.KillerTeam) is { } side) Piece(side, Fit(Px(item.Box), side.Region.Size), new Color(1f, 1f, 1f, 0.85f));
                break;
            case DeathItemKind.WeaponIcon:
                DrawWeaponIcon(Px(item.Box), card);
                break;
            case DeathItemKind.VitalsMeter:   // M4 (protocol 96): drawn only when the card carries the values
                if (card?.Vitals is { } v) DrawMeter(Px(item.Box), item.Index == 0 ? v.ArmourFraction : v.HealthFraction, item.Index == 0 ? ArmourFill : HealthFill);
                break;
            case DeathItemKind.KillerSlain:   // M4: the killer died at or before the kill tick
                Text(item.Text, item.Box, item.Level, TitleRed);
                break;
            case DeathItemKind.PerkIcon:   // M4: the perk's picture as the armoury shows it (the install's own), else the engraved glyph; an empty slot the armoury's No Perk art
                DrawPerkIcon(Px(item.Box), card is not null && item.Index >= 0 && item.Index < card.Perks.Count ? card.Perks[item.Index] : null, card?.KillerTeam == Team.Chaos);
                break;
            case DeathItemKind.CustomBody:
                break;   // added content draws its own rows over the frame
        }
    }

    /// <summary>The painted <c>frame-options</c> ring (a nine-patch with a transparent hole) at 0.47 of the art round a dark floor; a plain dark plate with a steel line when the art is missing.</summary>
    void DrawFrame(DeathBox panel)
    {
        var r = Px(panel);
        float k = DeathScreenLayout.RingScale * _scale;
        var ring = ConceptArt.OptionsRing; var corner = ConceptArt.OptionsCorner;
        var floor = new Rect2(r.Position.X + ring.X * k - 2f, r.Position.Y + ring.Y * k - 2f, r.Size.X - (ring.X + ring.Z) * k + 4f, r.Size.Y - (ring.Y + ring.W) * k + 4f);
        int key = Mathf.RoundToInt(k * 200f);
        if (key != _ringKey)
        {
            _ringKey = key;
            _ring = UiKit.ConceptScaled("frame-options", k) is { } art ? new StyleBoxTexture
            {
                Texture = art, DrawCenter = false,
                TextureMarginLeft = corner.X * k, TextureMarginRight = corner.X * k, TextureMarginTop = corner.Y * k, TextureMarginBottom = corner.Y * k,
                AxisStretchHorizontal = StyleBoxTexture.AxisStretchMode.Stretch, AxisStretchVertical = StyleBoxTexture.AxisStretchMode.Stretch,
            } : null;
        }
        if (_ring is null) { DrawRect(r, Floor); DrawRect(r, Rule, false, MathF.Max(1f, 2f * _scale)); return; }
        DrawRect(floor, Floor);
        _ring.Draw(GetCanvasItem(), r);
    }

    /// <summary>
    /// M4: a painted vitals meter: the armoury's <c>arm-meter-track</c> (124 x 22 art pixels, its channel at 4, 9 and 112 x 12: M3b review fix) scaled to the meter's height with its end caps kept,
    /// the channel filled to <paramref name="fraction"/> in the HUD's armour or health colour. A plain dark track when the art is missing.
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
        else
        {
            DrawRect(r, MeterTrack);
            channel = r.Grow(-2f);
        }
        float f = Math.Clamp(fraction, 0f, 1f);
        if (f <= 0f || channel.Size.X <= 0f || channel.Size.Y <= 0f) return;
        var bar = new Rect2(channel.Position, new Vector2(MathF.Max(1f, MathF.Round(channel.Size.X * f)), channel.Size.Y));
        DrawRect(bar, fill);
        DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X, MathF.Max(1f, MathF.Round(bar.Size.Y * 0.35f)))), new Color(1f, 1f, 1f, 0.18f));   // the channel's lit top edge
    }

    /// <summary>
    /// M4: a perk's picture in a dark well: the install's own front-end picture (as the armoury's perk tiles show it, untinted), else the armoury's engraved perk glyph; an empty slot
    /// shows the armoury's No Perk art (brass, untinted).
    /// </summary>
    void DrawPerkIcon(Rect2 r, DeathCardPerk? perk, bool chaos)
    {
        DrawRect(r, new Color(0.02f, 0.02f, 0.02f, 0.9f));
        var inner = r.Grow(-MathF.Round(2f * _scale));
        if (perk is { Empty: true })
        {
            if (ConceptArt.Get("no-perk") is { } none) DrawTextureRect(none, Fit(inner, none.GetSize()), false);
        }
        else if (perk is not null && perk.Picture.Length > 0 && Art?.PerkPicture(perk.Picture, chaos) is { } picture)
            DrawTextureRect(picture, Fit(inner, picture.GetSize()), false);
        else
        {
            EngravedGlyphs.Register();
            if (ConceptArt.Get("glyph-perk") is { } glyph) DrawTextureRect(glyph, Fit(inner, glyph.GetSize()), false, new Color(2.1f, 1.9f, 1.5f));   // lifted as the armoury lifts its dim glyphs
        }
        DrawRect(r, new Color(Steel.Gold, 0.6f), false, MathF.Max(1f, _scale));
    }

    /// <summary>Hint style B (owner-approved): the kit's <c>tab-dark</c> plate as a nine-patch key cap, the key's label in Small, centred.</summary>
    void DrawKeyCap(DeathItem item)
    {
        var r = Px(item.Box);
        float k = r.Size.Y / 38f;   // tab-dark.png is 38 pixels high: its corners (30 x 12) scale with the cap
        int key = Mathf.RoundToInt(k * 200f);
        if (key != _capKey)
        {
            _capKey = key;
            _cap = UiKit.ConceptScaled("tab-dark", k) is { } art ? new StyleBoxTexture
            {
                Texture = art, DrawCenter = true,
                TextureMarginLeft = 30f * k, TextureMarginRight = 30f * k, TextureMarginTop = 12f * k, TextureMarginBottom = 12f * k,
                AxisStretchHorizontal = StyleBoxTexture.AxisStretchMode.Stretch, AxisStretchVertical = StyleBoxTexture.AxisStretchMode.Stretch,
            } : null;
        }
        if (_cap is not null && r.Size.X >= 60f * k) _cap.Draw(GetCanvasItem(), r);
        else { DrawRect(r, new Color(0.08f, 0.08f, 0.08f, 0.95f)); DrawRect(r, Rule, false, MathF.Max(1f, _scale)); }
        Centred(item.Text, item.Box, item.Level, Steel.Text);
    }

    void DrawEmblem(Rect2 r, DeathCard? card)
    {
        DrawRect(r, new Color(0.02f, 0.02f, 0.02f, 0.9f));
        var inner = r.Grow(-MathF.Round(4f * _scale));
        if (Emblem is { } tex) DrawTextureRect(tex, Fit(inner, tex.GetSize()), false);
        else if (card is not null && Art?.SidePiece(card.KillerTeam) is { } side) Piece(side, Fit(inner, side.Region.Size), card.Kind == DeathCardKind.Ally ? AllyGold : new Color(1f, 0.3f, 0.25f));
        DrawRect(r, new Color(Steel.Gold, 0.6f), false, MathF.Max(1f, _scale));
    }

    void DrawWeaponIcon(Rect2 r, DeathCard? card)
    {
        DrawRect(r, new Color(0.02f, 0.02f, 0.02f, 0.9f));
        if (card is not null && Art?.FeedPiece(card.WeaponWargear) is { } piece) Piece(piece, Fit(r.Grow(-MathF.Round(3f * _scale)), piece.Region.Size), Colors.White);
        DrawRect(r, new Color(Steel.Gold, 0.6f), false, MathF.Max(1f, _scale));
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

    /// <summary>A line of text left-aligned in its box, vertically centred on the box's line (whole pixels).</summary>
    void Text(string text, DeathBox box, int level, Color colour, bool outline = false)
    {
        if (_font is null || text.Length == 0) return;
        int px = UiType.PxInMatch(level);
        var pos = new Vector2(MathF.Round(box.X0 * _scale), Baseline(box, px));
        if (outline) DrawStringOutline(_font, pos, text, HorizontalAlignment.Left, -1, px, Math.Max(2, px / 6), Shadow);
        DrawString(_font, pos, text, HorizontalAlignment.Left, -1, px, colour);
    }

    /// <summary>Centred text; <paramref name="emboss"/> adds the dark outline and drop the centre lines wear over the scene.</summary>
    void Centred(string text, DeathBox box, int level, Color colour, bool emboss = false)
    {
        if (_font is null || text.Length == 0) return;
        int px = UiType.PxInMatch(level);
        float w = _font.GetStringSize(text, HorizontalAlignment.Left, -1, px).X;
        var pos = new Vector2(MathF.Round((box.X0 + box.X1) / 2f * _scale - w / 2f), Baseline(box, px));
        if (emboss)
        {
            DrawString(_font, pos + new Vector2(0f, MathF.Max(1f, MathF.Round(2f * _scale))), text, HorizontalAlignment.Left, -1, px, Shadow);
            DrawStringOutline(_font, pos, text, HorizontalAlignment.Left, -1, px, Math.Max(2, px / 8), Shadow);
        }
        DrawString(_font, pos, text, HorizontalAlignment.Left, -1, px, colour);
    }

    float Baseline(DeathBox box, int px)
    {
        float ascent = _font!.GetAscent(px), descent = _font.GetDescent(px);
        return MathF.Round((box.Y0 + box.Y1) / 2f * _scale + (ascent - descent) / 2f);
    }
}

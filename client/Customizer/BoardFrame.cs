using System;
using Godot;

namespace SmClient.Customizer;

/// <summary>
/// classic-ui-1210 M3 (owner-approved board 07, "Held Tab scoreboard"): the painted window of the boards that draw themselves (the Tab scoreboard, the count-up and the battle record). It is the
/// menus' own frame (<c>overlay-panel</c>: chipped steel, the stone with its aquilas, the winged skull over the title plate, the small skull below), drawn at a width the board chooses and a height
/// that follows its rows. Horizontally the picture scales uniformly (its trimmed alpha bounds fill the width). Vertically it is cut in five bands of the picture's own rows: three fixed bands
/// (the top with the title plate and the rail, the stone's aquilas, the bottom with the skull) keep the horizontal scale, and two plain bands between them (steel sides and stone blocks only)
/// stretch or shrink with the height, so nothing painted is squeezed. Below the fixed bands' height the whole picture is squeezed evenly (never used by the boards' smallest heights at
/// 1600 x 900, see <see cref="MinHeight"/>). The geometry is in the picture's own pixels (4x the v2 design pixels of <see cref="PanelFrame"/>). Ours (spec "Tab scoreboard window").
/// </summary>
public static class BoardFrame
{
    /// <summary>The picture's trimmed alpha bounds (overlay pixels).</summary>
    public const float ArtX0 = 31f, ArtX1 = 2913f, ArtY0 = 54f, ArtY1 = 1300f;
    /// <summary>The two stretching bands (overlay pixels): between the rail and the stone's aquilas, and from under the aquilas to where the stone's outline steps in.</summary>
    public const float Band1Y0 = 480f, Band1Y1 = 570f, Band2Y0 = 690f, Band2Y1 = 920f;
    /// <summary>The title plate (overlay pixels: <see cref="FrontEnd.ConceptPanelPage.TitleRectV2"/> at 4x).</summary>
    public static readonly Rect2 TitleArt = new(1072f, 164f, 792f, 132f);

    static float FixedArt => (Band1Y0 - ArtY0) + (Band2Y0 - Band1Y1) + (ArtY1 - Band2Y1);
    static float BandArt => (Band1Y1 - Band1Y0) + (Band2Y1 - Band2Y0);

    /// <summary>The horizontal scale for a frame <paramref name="width"/> wide (pixels per overlay pixel).</summary>
    public static float ScaleFor(float width) => width / (ArtX1 - ArtX0);

    /// <summary>The smallest height (same units as <paramref name="width"/>) the frame takes without squeezing its painted bands.</summary>
    public static float MinHeight(float width) => FixedArt * ScaleFor(width);

    /// <summary>The overlay picture with its mipmaps (drawn at about 0.4 of its size; the control draws with <c>LinearWithMipmaps</c>), or null when it is missing (the boards then draw the kit's steel table instead).</summary>
    public static Texture2D? Texture => PanelFrame.Texture("overlay-panel", 0);

    /// <summary>Where an overlay row <paramref name="artY"/> lands in a frame drawn over <paramref name="r"/> (the same piecewise mapping the drawing uses).</summary>
    public static float MapY(Rect2 r, float artY)
    {
        var (vs, bs) = Scales(r);
        float y = r.Position.Y;
        float Seg(float a0, float a1, float s) { float a = Math.Clamp(artY, a0, a1); return (a - a0) * s; }
        y += Seg(ArtY0, Band1Y0, vs) + Seg(Band1Y0, Band1Y1, bs) + Seg(Band1Y1, Band2Y0, vs) + Seg(Band2Y0, Band2Y1, bs) + Seg(Band2Y1, ArtY1, vs);
        return y;
    }

    /// <summary>Where an overlay column <paramref name="artX"/> lands.</summary>
    public static float MapX(Rect2 r, float artX) => r.Position.X + (artX - ArtX0) * ScaleFor(r.Size.X);

    /// <summary>The title plate's rectangle in a frame drawn over <paramref name="r"/>.</summary>
    public static Rect2 TitlePlate(Rect2 r)
    {
        float x0 = MapX(r, TitleArt.Position.X), x1 = MapX(r, TitleArt.End.X), y0 = MapY(r, TitleArt.Position.Y), y1 = MapY(r, TitleArt.End.Y);
        return new Rect2(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>The fixed bands' vertical scale and the stretching bands' scale for a frame over <paramref name="r"/>.</summary>
    static (float Fixed, float Band) Scales(Rect2 r)
    {
        float hs = ScaleFor(r.Size.X);
        float fixedH = FixedArt * hs;
        if (r.Size.Y >= fixedH) return (hs, (r.Size.Y - fixedH) / BandArt);
        return (r.Size.Y / FixedArt, 0f);
    }

    /// <summary>Draws the frame over <paramref name="r"/> into <paramref name="c"/>; false when the picture is missing.</summary>
    public static bool Draw(Control c, Rect2 r, float alpha = 1f)
    {
        if (Texture is not { } tex) return false;
        var (vs, bs) = Scales(r);
        var tint = new Color(1f, 1f, 1f, alpha);
        float y = r.Position.Y;
        void Band(float a0, float a1, float s)
        {
            float h = (a1 - a0) * s;
            if (h <= 0.01f) return;
            c.DrawTextureRectRegion(tex, new Rect2(r.Position.X, y, r.Size.X, h), new Rect2(ArtX0, a0, ArtX1 - ArtX0, a1 - a0), tint);
            y += h;
        }
        Band(ArtY0, Band1Y0, vs);
        Band(Band1Y0, Band1Y1, bs);
        Band(Band1Y1, Band2Y0, vs);
        Band(Band2Y0, Band2Y1, bs);
        Band(Band2Y1, ArtY1, vs);
        return true;
    }
}

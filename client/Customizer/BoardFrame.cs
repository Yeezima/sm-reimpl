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

    // ---- owner 2026-12-11 (decisions/2026-12-11-m3-scoreboard-names-and-frame.md): "fix the skull at the bottom, it's cut off at the top"; the edges "too sharp ... but blurry overall" ----

    /// <summary>The bottom skull's dome is cut flat by the frame's dark inner panel in the picture itself (row 1224); the top crest's own skull (rows 50 to 73, x 1420 to 1524) gives it back, scaled to the bottom skull.</summary>
    static readonly Rect2I DomeSource = new(1420, 50, 104, 24);
    const float DomeScale = 0.93f, DomeJoinRow = 16f, DomeJoinY = 1225f, DomeCentreSrc = 1472f, DomeCentreDst = 1470f;

    static Image? _patched;

    /// <summary>The picture once, uncompressed, its trimmed bounds only, with the bottom skull's dome given back (faded into the skull over its last rows so no seam shows).</summary>
    static Image? Patched()
    {
        if (_patched is not null) return _patched;
        if (ConceptArt.Get("overlay-panel") is not { } tex || tex.GetImage() is not { } img0) return null;
        var img = (Image)img0.Duplicate();
        if (img.IsCompressed()) img.Decompress();
        if (img.HasMipmaps()) img.ClearMipmaps();
        img.Convert(Image.Format.Rgba8);
        var dome = img.GetRegion(DomeSource);
        int dw = Mathf.RoundToInt(DomeSource.Size.X * DomeScale), dh = Mathf.RoundToInt(DomeSource.Size.Y * DomeScale);
        dome.Resize(dw, dh, Image.Interpolation.Lanczos);
        for (int y = 0; y < dh; y++)
        {
            float fade = Mathf.Clamp((dh - y) / 5f, 0f, 1f);   // the last five rows fade into the skull below
            for (int x = 0; x < dw; x++) { var c = dome.GetPixel(x, y); dome.SetPixel(x, y, new Color(c.R, c.G, c.B, c.A * fade)); }
        }
        var at = new Vector2I(Mathf.RoundToInt(DomeCentreDst - (DomeCentreSrc - DomeSource.Position.X) * DomeScale), Mathf.RoundToInt(DomeJoinY - DomeJoinRow * DomeScale));
        img.BlendRect(dome, new Rect2I(0, 0, dw, dh), at);
        return _patched = img.GetRegion(new Rect2I((int)ArtX0, (int)ArtY0, (int)(ArtX1 - ArtX0), (int)(ArtY1 - ArtY0)));
    }

    static readonly System.Collections.Generic.Dictionary<int, ImageTexture> Sized = new();

    /// <summary>
    /// The (patched, trimmed) picture resampled once with Lanczos to <paramref name="pixelWidth"/> window pixels wide (its height in proportion), no mipmaps: drawn 1:1 it is sharp without the stair-stepped
    /// edges and the blur of a 0.4 mipmapped draw. A few widths are kept (a window resize makes a new one).
    /// </summary>
    public static ImageTexture? TextureAt(int pixelWidth)
    {
        if (pixelWidth < 16) return null;
        if (Sized.TryGetValue(pixelWidth, out var t)) return t;
        if (Patched() is not { } src) return null;
        var img = (Image)src.Duplicate();
        img.Resize(pixelWidth, Math.Max(1, Mathf.RoundToInt(src.GetHeight() * pixelWidth / (float)src.GetWidth())), Image.Interpolation.Lanczos);
        if (Sized.Count >= 4) Sized.Clear();
        return Sized[pixelWidth] = ImageTexture.CreateFromImage(img);
    }

    /// <summary>Window pixels per drawing unit of <paramref name="c"/> (the menus' content scale times the control's own transform; 1 in a match).</summary>
    public static float PixelScale(CanvasItem c) => c.GetViewport().GetFinalTransform().Scale.X * c.GetGlobalTransformWithCanvas().Scale.X;

    /// <summary>Makes the picture for a frame <paramref name="width"/> drawing units wide ahead of its first draw (the resample takes a moment).</summary>
    public static void Warm(CanvasItem c, float width) => TextureAt(Mathf.RoundToInt(width * PixelScale(c)));

    /// <summary>Draws the frame over <paramref name="r"/> into <paramref name="c"/>; false when the picture is missing.</summary>
    public static bool Draw(Control c, Rect2 r, float alpha = 1f)
    {
        float px = PixelScale(c);
        if (px <= 0f) px = 1f;
        // On whole window pixels: the frame's corner and width, so the resampled picture lands 1:1.
        var pos = new Vector2(MathF.Round(r.Position.X * px), MathF.Round(r.Position.Y * px)) / px;
        int pw = Mathf.RoundToInt(r.Size.X * px);
        r = new Rect2(pos, new Vector2(pw / px, r.Size.Y));
        if (TextureAt(pw) is not { } tex) return DrawMipmapped(c, r, alpha);
        var (vs, bs) = Scales(r);
        var tint = new Color(1f, 1f, 1f, alpha);
        float kk = tex.GetHeight() / (ArtY1 - ArtY0);   // texture rows per overlay row
        float[] art = [ArtY0, Band1Y0, Band1Y1, Band2Y0, Band2Y1, ArtY1];
        var rows = new int[art.Length];
        for (int i = 0; i < art.Length; i++) rows[i] = Mathf.RoundToInt((art[i] - ArtY0) * kk);
        bool squeezed = vs < ScaleFor(r.Size.X) - 0.0001f;
        float fixedPx = 0f;
        for (int i = 0; i < 5; i += 2) fixedPx += rows[i + 1] - rows[i];   // bands 0, 2, 4 are fixed
        float stretchPx = MathF.Max(0f, MathF.Round(r.Size.Y * px) - fixedPx);
        float bandArtPx = (rows[2] - rows[1]) + (rows[4] - rows[3]);
        float y = MathF.Round(r.Position.Y * px);
        for (int i = 0; i < 5; i++)
        {
            int r0 = rows[i], r1 = rows[i + 1];
            if (r1 <= r0) continue;
            float h = i % 2 == 0
                ? (squeezed ? (r1 - r0) * (r.Size.Y * px) / (fixedPx + 0.0001f) : r1 - r0)   // fixed: 1:1 (squeezed evenly below the fixed height)
                : (squeezed || bandArtPx <= 0f ? 0f : MathF.Round(stretchPx * (r1 - r0) / bandArtPx));
            if (h <= 0.01f) continue;
            c.DrawTextureRectRegion(tex, new Rect2(pos.X, y / px, pw / px, h / px), new Rect2(0f, r0, tex.GetWidth(), r1 - r0), tint);
            y += h;
        }
        return true;
    }

    /// <summary>The frame drawn from the mipmapped picture (before the owner's 2026-12-11 note; used only if the resample is not possible).</summary>
    static bool DrawMipmapped(Control c, Rect2 r, float alpha)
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

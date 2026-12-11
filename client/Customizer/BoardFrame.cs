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
    /// <summary>
    /// Owner 2026-12-11 ("make the scoreboards larger so that longer names fit better"): the two columns that stretch when the frame is wider than its picture at the art scale (overlay pixels):
    /// between the bottom-left corner's bevel and the top border's step up to the title plate, where the top border, the dark interior and the bottom border are all plain; and its mirror on the right.
    /// The stone sides, the corners, the title plate with its crest and the bottom skull keep the art scale.
    /// </summary>
    public const float Col1X0 = 610f, Col1X1 = 780f, Col2X0 = 2164f, Col2X1 = 2334f;
    /// <summary>The title plate (overlay pixels: <see cref="FrontEnd.ConceptPanelPage.TitleRectV2"/> at 4x).</summary>
    public static readonly Rect2 TitleArt = new(1072f, 164f, 792f, 132f);

    static float FixedArt => (Band1Y0 - ArtY0) + (Band2Y0 - Band1Y1) + (ArtY1 - Band2Y1);
    static float BandArt => (Band1Y1 - Band1Y0) + (Band2Y1 - Band2Y0);
    static float FixedArtX => (Col1X0 - ArtX0) + (Col2X0 - Col1X1) + (ArtX1 - Col2X1);
    static float ColArt => (Col1X1 - Col1X0) + (Col2X1 - Col2X0);

    /// <summary>The art scale of a frame whose picture would be <paramref name="baseWidth"/> wide unstretched (drawing units per overlay pixel).</summary>
    public static float ScaleFor(float baseWidth) => baseWidth / (ArtX1 - ArtX0);

    /// <summary>The smallest height (same units as <paramref name="baseWidth"/>) the frame takes without squeezing its painted bands.</summary>
    public static float MinHeight(float baseWidth) => FixedArt * ScaleFor(baseWidth);

    /// <summary>The overlay picture with its mipmaps (used only when the resampled picture cannot be made), or null when it is missing (the boards then draw the kit's steel table instead).</summary>
    public static Texture2D? Texture => PanelFrame.Texture("overlay-panel", 0);

    /// <summary>Where an overlay row <paramref name="artY"/> lands in a frame drawn over <paramref name="r"/> at the art scale of <paramref name="baseWidth"/> (the drawing's own mapping).</summary>
    public static float MapY(Rect2 r, float artY, float baseWidth)
    {
        var (vs, bs) = Scales(r, baseWidth);
        float Seg(float a0, float a1, float s) { float a = Math.Clamp(artY, a0, a1); return (a - a0) * s; }
        return r.Position.Y + Seg(ArtY0, Band1Y0, vs) + Seg(Band1Y0, Band1Y1, bs) + Seg(Band1Y1, Band2Y0, vs) + Seg(Band2Y0, Band2Y1, bs) + Seg(Band2Y1, ArtY1, vs);
    }

    /// <summary>Where an overlay column <paramref name="artX"/> lands (the stone sides and the middle at the art scale, the two plain columns stretched to the frame's width).</summary>
    public static float MapX(Rect2 r, float artX, float baseWidth)
    {
        float k = ScaleFor(baseWidth);
        float cs = MathF.Max(0f, r.Size.X - FixedArtX * k) / ColArt;   // the plain columns' scale
        float Seg(float a0, float a1, float s) { float a = Math.Clamp(artX, a0, a1); return (a - a0) * s; }
        return r.Position.X + Seg(ArtX0, Col1X0, k) + Seg(Col1X0, Col1X1, cs) + Seg(Col1X1, Col2X0, k) + Seg(Col2X0, Col2X1, cs) + Seg(Col2X1, ArtX1, k);
    }

    /// <summary>The title plate's rectangle in a frame drawn over <paramref name="r"/>.</summary>
    public static Rect2 TitlePlate(Rect2 r, float baseWidth)
    {
        float x0 = MapX(r, TitleArt.Position.X, baseWidth), x1 = MapX(r, TitleArt.End.X, baseWidth), y0 = MapY(r, TitleArt.Position.Y, baseWidth), y1 = MapY(r, TitleArt.End.Y, baseWidth);
        return new Rect2(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>The fixed bands' vertical scale and the stretching bands' scale for a frame over <paramref name="r"/>.</summary>
    static (float Fixed, float Band) Scales(Rect2 r, float baseWidth)
    {
        float hs = ScaleFor(baseWidth);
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
    static System.Threading.Tasks.Task<Image>? _job;
    static int _jobWidth;
    static readonly System.Collections.Generic.HashSet<int> Failed = new();
    static bool _failLogged;

    /// <summary>
    /// The (patched, trimmed) picture resampled with Lanczos to <paramref name="pixelWidth"/> window pixels wide (its height in proportion), no mipmaps: drawn 1:1 it is sharp without the stair-stepped
    /// edges and the blur of a 0.4 mipmapped draw. M3 recheck U4: the resample runs on a worker thread, one at a time (a window being dragged gets the size it ends at); until it is ready this returns
    /// null and the frame is drawn from the mipmapped picture. Two widths are kept. A width whose resample failed is not tried again (the mipmapped picture stays), and the
    /// failure is logged once.
    /// </summary>
    public static ImageTexture? TextureAt(int pixelWidth)
    {
        if (pixelWidth < 16) return null;
        if (Sized.TryGetValue(pixelWidth, out var t)) return t;
        if (_job is { IsCompleted: true } done)
        {
            if (done.IsCompletedSuccessfully && done.Result is { } img)
            {
                if (Sized.Count >= 2) Sized.Clear();
                Sized[_jobWidth] = ImageTexture.CreateFromImage(img);
            }
            else
            {
                Failed.Add(_jobWidth);
                if (!_failLogged) GD.PrintErr("board frame: the resample failed (" + done.Exception?.GetBaseException().Message + "); the mipmapped picture is drawn");
                _failLogged = true;
            }
            _job = null;
            if (Sized.TryGetValue(pixelWidth, out t)) return t;
        }
        if (_job is null && !Failed.Contains(pixelWidth) && Patched() is { } src)   // a width whose resample failed is never started again
        {
            _jobWidth = pixelWidth;
            int h = Math.Max(1, Mathf.RoundToInt(src.GetHeight() * pixelWidth / (float)src.GetWidth()));
            _job = System.Threading.Tasks.Task.Run(() =>
            {
                var copy = (Image)src.Duplicate();
                copy.Resize(pixelWidth, h, Image.Interpolation.Lanczos);
                return copy;
            });
        }
        return null;
    }

    /// <summary>Waits (at most <paramref name="timeoutMs"/>) for a resample still running, so no worker touches an image while the views leave the tree at quit.</summary>
    public static void Join(int timeoutMs = 2000)
    {
        try { _job?.Wait(timeoutMs); } catch (AggregateException) { }
    }

    /// <summary>Window pixels per drawing unit of <paramref name="c"/> (the menus' content scale times the control's own transform; 1 in a match).</summary>
    public static float PixelScale(CanvasItem c) => c.GetViewport().GetFinalTransform().Scale.X * c.GetGlobalTransformWithCanvas().Scale.X;

    /// <summary>Makes the picture for a frame at the art scale of <paramref name="baseWidth"/> drawing units ahead of its first draw (the resample takes a moment).</summary>
    public static void Warm(CanvasItem c, float baseWidth) => TextureAt(Mathf.RoundToInt(baseWidth * PixelScale(c)));

    /// <summary>
    /// Draws the frame over <paramref name="r"/> into <paramref name="c"/> at the art scale of <paramref name="baseWidth"/> (the frame's width when its picture is not stretched sideways); false when the
    /// picture is missing. The resampled picture is cut in 5 x 5 pieces: the fixed rows and columns land 1:1 on whole window pixels, the plain rows and columns stretch.
    /// </summary>
    public static bool Draw(Control c, Rect2 r, float baseWidth, float alpha = 1f)
    {
        float px = PixelScale(c);
        if (px <= 0f) px = 1f;
        var pos = new Vector2(MathF.Round(r.Position.X * px), MathF.Round(r.Position.Y * px));   // window pixels
        int pw = Mathf.RoundToInt(r.Size.X * px), ph = Mathf.RoundToInt(r.Size.Y * px);
        int basePx = Mathf.RoundToInt(baseWidth * px);
        if (TextureAt(basePx) is { } sharp) { DrawPieces(c, sharp, Vector2.Zero, sharp.GetWidth() / (ArtX1 - ArtX0), basePx, pos, pw, ph, px, alpha); return true; }
        // The resample is not ready yet (a worker makes it): the mipmapped picture with the same cut this frame, and one more draw asked for so the sharp one replaces it.
        if (Texture is not { } soft) return false;
        DrawPieces(c, soft, new Vector2(ArtX0, ArtY0), 1f, basePx, pos, pw, ph, px, alpha);
        Callable.From(c.QueueRedraw).CallDeferred();
        return true;
    }

    /// <summary>
    /// The frame cut in 5 x 5 pieces from <paramref name="tex"/> (its overlay pixels start at <paramref name="origin"/>, <paramref name="kk"/> texture pixels per overlay pixel): the fixed rows and
    /// columns at the art scale (<paramref name="basePx"/> window pixels for the unstretched width; 1:1 for the resampled picture), the plain ones stretched to the window's size, on whole pixels.
    /// </summary>
    static void DrawPieces(Control c, Texture2D tex, Vector2 origin, float kk, int basePx, Vector2 pos, int pw, int ph, float px, float alpha)
    {
        var tint = new Color(1f, 1f, 1f, alpha);
        float scale = basePx / ((ArtX1 - ArtX0) * kk);   // window pixels per texture pixel in the fixed pieces (1 for the resampled picture)
        float[] Edges(float[] art, float a0, float o) { var e = new float[art.Length]; for (int i = 0; i < art.Length; i++) e[i] = o + MathF.Round((art[i] - a0) * kk); return e; }
        var rows = Edges([ArtY0, Band1Y0, Band1Y1, Band2Y0, Band2Y1, ArtY1], ArtY0, origin.Y);
        var cols = Edges([ArtX0, Col1X0, Col1X1, Col2X0, Col2X1, ArtX1], ArtX0, origin.X);
        rows[^1] = MathF.Min(rows[^1], tex.GetHeight()); cols[^1] = MathF.Min(cols[^1], tex.GetWidth());
        // The sizes of the five pieces each way, in window pixels: fixed ones at the art scale, plain ones share what is left (squeezed evenly when there is less than the fixed size).
        float[] Sizes(float[] e, int total)
        {
            var sz = new float[5];
            float fixedPx = MathF.Round(((e[1] - e[0]) + (e[3] - e[2]) + (e[5] - e[4])) * scale), plainSrc = (e[2] - e[1]) + (e[4] - e[3]);
            float left = total - fixedPx;
            for (int i = 0; i < 5; i++)
            {
                float n = e[i + 1] - e[i];
                sz[i] = left < 0f ? (i % 2 == 0 ? MathF.Round(n * scale * total / MathF.Max(1f, fixedPx)) : 0f) : i % 2 == 0 ? MathF.Round(n * scale) : plainSrc <= 0f ? 0f : MathF.Round(left * n / plainSrc);
            }
            float sum = 0f; foreach (var v in sz) sum += v;
            sz[left < 0f ? 2 : 3] += total - sum;   // rounding goes into a middle piece
            return sz;
        }
        var hs = Sizes(rows, ph); var ws = Sizes(cols, pw);
        float y = pos.Y;
        for (int i = 0; i < 5; i++)
        {
            float x = pos.X;
            for (int j = 0; j < 5; j++)
            {
                if (hs[i] > 0.01f && ws[j] > 0.01f && rows[i + 1] > rows[i] && cols[j + 1] > cols[j])
                    c.DrawTextureRectRegion(tex, new Rect2(x / px, y / px, ws[j] / px, hs[i] / px), new Rect2(cols[j], rows[i], cols[j + 1] - cols[j], rows[i + 1] - rows[i]), tint);
                x += ws[j];
            }
            y += hs[i];
        }
    }
}

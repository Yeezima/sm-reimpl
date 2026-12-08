using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;

namespace SmClient.FrontEnd;

/// <summary>
/// Main menu v2 (owner, 2026-12-08, decisions 14-17): the overlay's rocks have stone texture where the flat grey was, the frame's right side mirrors its left steel, and the overlay is drawn 1:1 at the window's pixels.
/// The pixel measures are on <c>overlay-main.png</c> (its own pixels; coordinates are the 4x of the Panel01 screen). Their thresholds sit between the old picture and the new one (old: rock block contrast 0.0145, flat blocks
/// 71 %, mean colour difference 0.112 where both sides are steel, right band 70 % opaque; new: 0.0203, 49 %, 0.000, 92 %).
/// </summary>
public sealed partial class UiSelfTest
{
    async Task MainMenuV2Checks()
    {
        if (ConceptArt.Get(ConceptMainPage.OverlayArt)?.GetImage() is not { } art) { Check("main menu v2: the overlay picture is embedded", false, "no " + ConceptMainPage.OverlayArt); return; }
        var img = (Image)art.Duplicate();
        img.Decompress();
        Check("main menu v2: the overlay is 1948 x 2192", img.GetWidth() == 1948 && img.GetHeight() == 2192, img.GetSize().ToString());
        if (img.GetWidth() != 1948 || img.GetHeight() != 2192) return;

        // Rocks: under the tower, left of the wordmark (x 0-256, y 512-832), the luminance's contrast in 16 x 16 blocks; the old flat grey had almost none.
        double sum = 0; int blocks = 0, flat = 0;
        for (int by = 512; by < 832; by += 16)
            for (int bx = 0; bx < 256; bx += 16)
            {
                double s1 = 0, s2 = 0;
                for (int y = by; y < by + 16; y++)
                    for (int x = bx; x < bx + 16; x++) { var c = img.GetPixel(x, y); double l = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B; s1 += l; s2 += l * l; }
                double sd = System.Math.Sqrt(System.Math.Max(0, s2 / 256 - (s1 / 256) * (s1 / 256)));
                sum += sd; blocks++; if (sd < 0.015) flat++;
            }
        double meanSd = sum / blocks, flatShare = flat / (double)blocks;
        Check("main menu v2: the rocks under the tower have stone texture, not flat grey", meanSd >= 0.017 && flatShare <= 0.62, $"block contrast {meanSd:F4}, flat blocks {flatShare:P0}");

        // Frame: rows 1012-2030, the right steel is the left steel mirrored about x 1028 (the recess centre): where both sides are steel (alpha over 0.5) their colours match pixel for pixel
        // (repair F2b, 2026-12-09: the first check compared alpha only, and the left alpha is 1 over the whole span, so any opaque slab passed); the right band (x 1586-1880) is solid steel.
        double diff = 0; int n = 0, opaque = 0, band = 0;
        for (int y = 1012; y < 2030; y++)
        {
            for (int x = 175; x <= 470; x++)
            {
                Color l = img.GetPixel(x, y), r = img.GetPixel(2 * 1028 - x, y);
                if (l.A > 0.5f && r.A > 0.5f) { diff += (Mathf.Abs(l.R - r.R) + Mathf.Abs(l.G - r.G) + Mathf.Abs(l.B - r.B)) / 3f; n++; }
            }
            for (int x = 1586; x <= 1880; x++) { band++; if (img.GetPixel(x, y).A > 0.5f) opaque++; }
        }
        double meanDiff = n > 0 ? diff / n : 1;
        Check("main menu v2: the frame's right steel is its left steel mirrored (colour)", n > 0 && meanDiff <= 0.03, $"mean colour difference {meanDiff:F4} over {n} steel pixel pairs");
        Check("main menu v2: the frame's right steel band has no holes", opaque / (double)band >= 0.85, $"{opaque / (double)band:P1} opaque");

        // 1:1 drawing: the main menu is shown ONCE, then the window changes size with no page change, including two pure scale steps (16:9 to 16:9: the page's virtual size stays
        // 1920 x 1080, so only the viewport's size change can re-fit it; repair F1/F2a, 2026-12-09). Each step waits for the expected fitted size (a stale copy never reaches it), then
        // measures the drawn rectangle through the viewport's real final transform (window pixels), not through the layout formula.
        var window = GetWindow();
        var original = window.Size;
        try
        {
            window.Size = new Vector2I(1920, 1080);
            await Frames(3);
            _front.ShowMainMenu();
            await Frames(4);
            var page = (ConceptMainPage)_front.MainPage!;
            foreach (var (size, expect) in new[] { (new Vector2I(1920, 1080), new Vector2I(672, 756)), (new Vector2I(2560, 1440), new Vector2I(896, 1008)), (new Vector2I(1280, 720), new Vector2I(448, 504)) })
            {
                window.Size = size;
                bool settled = await Until(() => !page.OverlayFitPending && page.OverlayPixels == expect, 10, 4);
                var frame = (TextureRect)page.Frame;
                var tex = frame.Texture;
                var toWindow = GetViewport().GetFinalTransform() * frame.GetGlobalTransformWithCanvas();
                Vector2 p0 = toWindow * Vector2.Zero, p1 = toWindow * frame.Size;
                var px = p1 - p0;
                bool whole = Mathf.Abs(px.X - expect.X) < 0.05f && Mathf.Abs(px.Y - expect.Y) < 0.05f;
                bool onPixel = Mathf.Abs(p0.X - Mathf.Round(p0.X)) < 0.05f && Mathf.Abs(p0.Y - Mathf.Round(p0.Y)) < 0.05f;
                Check($"main menu v2 {size.X}x{size.Y} (no page change): the overlay is re-fitted and drawn 1:1 ({expect.X} x {expect.Y} window px, fitted copy, no mipmaps)",
                    settled && tex is not null && (Vector2I)tex.GetSize() == expect && whole && onPixel && frame.TextureFilter == CanvasItem.TextureFilterEnum.Linear,
                    $"settled {settled}, fitted {page.OverlayPixels}, texture {tex?.GetSize()}, drawn {px} window px at {p0}, filter {frame.TextureFilter}, window {window.Size}");
            }
        }
        finally
        {
            window.Size = original;
            await Frames(3);
            _front.ShowMainMenu();
        }
    }
}

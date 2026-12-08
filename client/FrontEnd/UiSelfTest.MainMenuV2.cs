using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;

namespace SmClient.FrontEnd;

/// <summary>
/// Main menu v2 (owner, 2026-12-08, decisions 14-17): the overlay's rocks have stone texture where the flat grey was, the frame's right side mirrors its left steel, and the overlay is drawn 1:1 at the window's pixels.
/// The pixel measures are on <c>overlay-main.png</c> (its own pixels; coordinates are the 4x of the Panel01 screen). Their thresholds sit between the old picture and the new one (old: rock block contrast 0.0145, flat blocks
/// 71 %, mirrored alpha difference 0.32, right band 70 % opaque; new: 0.0193, 53 %, 0.085, 92 %).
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

        // Frame: rows 1012-2046, the right steel's alpha mirrors the left's about x 1028 (the recess centre), and the right band (x 1586-1880) is solid steel.
        double diff = 0; int n = 0, opaque = 0, band = 0;
        for (int y = 1012; y < 2046; y++)
        {
            for (int x = 175; x <= 470; x++) { diff += Mathf.Abs(img.GetPixel(x, y).A - img.GetPixel(2 * 1028 - x, y).A); n++; }
            for (int x = 1586; x <= 1880; x++) { band++; if (img.GetPixel(x, y).A > 0.5f) opaque++; }
        }
        Check("main menu v2: the frame's right side mirrors its left steel (alpha)", diff / n <= 0.15, $"mean alpha difference {diff / n:F3}");
        Check("main menu v2: the frame's right steel band has no holes", opaque / (double)band >= 0.85, $"{opaque / (double)band:P1} opaque");

        // 1:1 drawing at two window sizes: the fitted copy is the overlay rectangle's window pixels, and the rectangle starts on a window pixel.
        var window = GetWindow();
        var original = window.Size;
        try
        {
            foreach (var (size, expect) in new[] { (new Vector2I(1920, 1080), new Vector2I(672, 756)), (new Vector2I(2560, 1440), new Vector2I(896, 1008)) })
            {
                window.Size = size;
                _front.ShowMainMenu();
                await Frames(4);
                var page = (ConceptMainPage)_front.MainPage!;
                bool settled = await Until(() => !page.OverlayFitPending && page.OverlayPixels != default, 10);
                var frame = (TextureRect)page.Frame;
                float w = UiType.WindowScale;
                var tex = frame.Texture;
                var drawn = frame.GetGlobalRect();
                bool whole = Mathf.Abs(drawn.Size.X * w - page.OverlayPixels.X) < 0.01f && Mathf.Abs(drawn.Size.Y * w - page.OverlayPixels.Y) < 0.01f;
                bool onPixel = Mathf.Abs(drawn.Position.Y * w - Mathf.Round(drawn.Position.Y * w)) < 0.01f && Mathf.Abs(drawn.Position.X * w - Mathf.Round(drawn.Position.X * w)) < 0.01f;
                Check($"main menu v2 {size.X}x{size.Y}: the overlay is drawn 1:1 ({expect.X} x {expect.Y} window px, fitted copy, no mipmaps)",
                    settled && page.OverlayPixels == expect && tex is not null && (Vector2I)tex.GetSize() == expect && whole && onPixel && frame.TextureFilter == CanvasItem.TextureFilterEnum.Linear,
                    $"settled {settled}, fitted {page.OverlayPixels}, texture {tex?.GetSize()}, rect {drawn} x {w:F3}, filter {frame.TextureFilter}");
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

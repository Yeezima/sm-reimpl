"""Main menu v2 (owner, 2026-12-08, decisions 14-17; plates 01-main-menu-v2 and 01b): three fixes to overlay-main.png, native pixels only.
  (a) the frame's broken right side (holes and ragged bits left where the concept's haze was keyed out) is rebuilt as the mirror of its clean left steel about the recess centre;
  (b) the flat grey under the tower, left of the wordmark, is replaced by the tower's own masonry cloned two courses down and feathered;
  (c) every wordmark letter's blue face takes the far-left S's row-by-row brightness profile, mean colour and fine surface, keeping 40-45 % of its own streaks.
Bevels, outline, the letters' drop shadow, the crest, the nameplate and the plates are unchanged. All coordinates are overlay-main.png pixels (the 4x of the Panel01 screen).

The chain that makes overlay-main.png: godot.cmd -- --build-panel01 (UiTextureBuilder.P01Overlay), then wordmark_recut.py (the 2026-11-18 wordmark from the owner's reference), then this script.
The re-cut replaced the wordmark band and the rock under it after P01Overlay, so these fixes run last, on the re-cut overlay (the file as committed at game aa72f76ac).
The output carries a PNG text key, and an input that already has it is refused, so the fixes are never applied twice.
Re-cut guard (review F7, 2026-12-09): every coordinate is tuned to that one input, so the input's sha256 must be INPUT_SHA256 (overlay-main.png at game aa72f76ac). Any other input, a
re-cut of the overlay, a re-saved v2 output (a plain re-save drops the text key) or another tool's save, stops with exit 2 and a message: re-tune the coordinates against the new
picture, then pass --force. With INPUT_SHA256 the output is byte-identical to OUTPUT_SHA256 with numpy 2.5.5 and Pillow 13.0.0 (the blur and polygon code set the bytes; other
versions may differ by a few levels: compare by eye, then update OUTPUT_SHA256).
usage: python -I main_menu_v2.py <overlay-main.png before v2> <out.png> [--force]
"""
import hashlib
import sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, PngImagePlugin

MARK = "sm-reimpl-main-menu-v2"
INPUT_SHA256 = "42ddbec307bf62e15ccd8e5ce4d82f83470d6d9a80685876ae5929475532da48"   # client/assets/ui/overlay-main.png at game aa72f76ac (after wordmark_recut.py)
OUTPUT_SHA256 = "302a8e7ef918b46cf58e0935ad1dd38c15639dd4cf8730292d909b32e5c4b3ea"   # the committed overlay-main.png (numpy 2.5.5, Pillow 13.0.0)


def blur(a, r):
    """Gaussian blur of a float image in [0, 1] (through 8 bits, as the mockup did)."""
    return np.asarray(Image.fromarray((np.clip(a, 0, 1) * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(r))).astype(np.float32) / 255


def rocks(rgb, alpha):
    """(b) Overlay px x 0-440, y 400-872 (1x: x 0-110, y 100-218): the tower's foot, a hazy grey with a ghost arch, replaced where it is flat dark grey."""
    mx, mn = rgb.max(-1), rgb.min(-1)
    sat = np.where(mx > 1e-3, (mx - mn) / np.maximum(mx, 1e-3), 0)
    ZX0, ZX1, ZY0, ZY1 = 0, 440, 400, 872
    rock = np.zeros((ZY1 - ZY0, ZX1 - ZX0, 3), np.float32)
    wsum = np.zeros((ZY1 - ZY0, 1, 1), np.float32)
    # (source y0, y1, destination y0): the masonry above, two courses down. The second clone runs 18 px past the zone's bottom (repair F5, 2026-12-09), so its feather never
    # ends inside the zone: before, it stopped at y 860, rows 860-872 had no stone and the mask blended them toward black (a hard ledge).
    for sy0, sy1, dy0 in [(96, 416, ZY0 - 40), (120, 360, ZY0 + 250)]:
        b = rgb[sy0:sy1, ZX0:ZX1]
        h = b.shape[0]
        w = np.minimum(np.arange(h) / 40, (h - 1 - np.arange(h)) / 40).clip(0, 1)[:, None, None]   # 40 px feather at the joins
        d0, d1 = max(dy0, ZY0), min(dy0 + h, ZY1)
        if d1 <= d0:
            continue
        rock[d0 - ZY0:d1 - ZY0] += b[d0 - dy0:d1 - dy0] * w[d0 - dy0:d1 - dy0]
        wsum[d0 - ZY0:d1 - ZY0] += w[d0 - dy0:d1 - dy0]
    rock = rock / np.maximum(wsum, 1e-3)
    # The tower's right part is sky in the source rows: there the left stones are mirrored across.
    src_a = alpha[96:416, ZX0:ZX1].mean(0)
    edge = int(np.argmax(src_a < 0.9)) if (src_a < 0.9).any() else ZX1
    edge = max(edge - 24, 200)
    if edge < ZX1 - ZX0:
        span = ZX1 - ZX0 - edge
        rock[:, edge:] = rock[:, edge - 1 - np.arange(span) % edge]
    # The haze level of the stones just below, so the wall reads as one surface.
    ref = rgb[880:1300, 0:180]
    for c in range(3):
        r = rock[..., c]
        rock[..., c] = (r - r.mean()) / (r.std() + 1e-6) * ref[..., c].std() * 0.95 + ref[..., c].mean() * 0.92
    rock = np.clip(rock, 0, 1)
    # Mask: flat dark grey only (the letters, their bevel and the crest stay), feathered into the stones above and below.
    zr, zs, zm = rgb[ZY0:ZY1, ZX0:ZX1], sat[ZY0:ZY1, ZX0:ZX1], mx[ZY0:ZY1, ZX0:ZX1]
    L = zr.mean(-1)
    loc = np.asarray(Image.fromarray((L * 255).astype(np.uint8)).filter(ImageFilter.BoxBlur(12))).astype(np.float32) / 255
    loc2 = np.asarray(Image.fromarray(((L ** 2) * 255).astype(np.uint8)).filter(ImageFilter.BoxBlur(12))).astype(np.float32) / 255
    flat = np.clip(1 - (np.sqrt(np.maximum(loc2 - loc ** 2, 0)) - 0.03) / 0.04, 0, 1)
    m = flat * ((zm < 0.36) & (zs < 0.30))
    m = np.asarray(Image.fromarray((m * 255).astype(np.uint8)).filter(ImageFilter.MaxFilter(9)).filter(ImageFilter.GaussianBlur(10))).astype(np.float32) / 255
    yy, xx = np.arange(ZY1 - ZY0)[:, None], np.arange(ZX1 - ZX0)[None, :]
    m = m * (np.clip(yy / 48, 0, 1) * np.clip((ZY1 - ZY0 - 1 - yy) / 40, 0, 1) * np.clip((ZX1 - ZX0 - 1 - xx) / 60, 0, 1))
    # The letters' cast shadow is kept (the rock darkens near the blue letters), and the wall darkens toward the wordmark.
    letters = (zs > 0.30) & (zr[..., 2] > zr[..., 0] + 0.08)
    lm = Image.fromarray((letters * 255).astype(np.uint8)).filter(ImageFilter.MaxFilter(31)).filter(ImageFilter.GaussianBlur(28))
    shade = (1 - 0.62 * (np.asarray(lm).astype(np.float32) / 255)) * (0.92 - 0.22 * (xx / (ZX1 - ZX0)))
    out = rgb.copy()
    out[ZY0:ZY1, ZX0:ZX1] = zr * (1 - m[..., None]) + (rock * shade[..., None]) * m[..., None]
    return out


def frame(cur):
    """(a) Rows y 826-2046 right of x 1490: the left steel mirrored about x 1028 (the recess centre, from the amber span; the plates' centre is 1031). The left steel's outer edge
    is traced (the rock wall behind it is cut out); the hand-over is a 30 px blend inside the amber (x 1490-1520). The crest, nameplate, plates and left side are untouched."""
    H, W = cur.shape[:2]
    AX, Y0, Y1, XB0, XB1 = 1028, 826, 2046, 1490, 1520
    # The top follows the left steel's own top edge (traced on the input: y 877 right of x 462, the shoulder 917-956), not the dark rock above it (repair F4, 2026-12-09: the first
    # cut started at y 866 and carried a dark strip above the right top rail and a dark lip along the right shoulder).
    left_poly = [(640, 877), (462, 877), (420, 914), (395, 917), (330, 918), (310, 928), (300, 931), (275, 940), (250, 949), (232, 957), (218, 979), (212, 1003), (205, 1010), (175, 1012), (175, 1342), (238, 1346),
                 (238, 1690), (195, 1690), (195, 1858), (175, 1858), (175, 2046)]
    mask = Image.new("L", (W, H), 0)
    ImageDraw.Draw(mask).polygon(left_poly + [(AX, 2046), (AX, 877)], fill=255)
    mask = np.asarray(mask.filter(ImageFilter.GaussianBlur(1.2))).astype(np.float32) / 255
    shift = int(round(2 * AX - (W - 1)))   # x' = 2 AX - x
    mir = np.roll(cur[:, ::-1], shift, axis=1)
    ml = np.roll(mask[:, ::-1], shift, axis=1)
    xx, yy = np.arange(W)[None, :], np.arange(H)[:, None]
    wx = np.clip((xx - XB0) / (XB1 - XB0), 0, 1)
    wy = np.clip((yy - Y0) / 6, 0, 1) * np.clip((Y1 - yy) / 12, 0, 1)
    w = wx * wy
    rgb = cur[..., :3] * (1 - w[..., None]) + mir[..., :3] * w[..., None]
    inner = (xx >= XB0) & (yy >= Y0) & (yy < Y1)
    a = np.where(inner, cur[..., 3] * (1 - w) + ml * w, cur[..., 3])   # the old ragged bits beyond the new silhouette go
    return np.dstack([rgb, a])


def wordmark(img):
    """(c) Rows y 480-730, eight letter bands from x 470 to 1880; the reference is the S (x 227-470). Only the blue face changes (a saturation and blue-over-red mask)."""
    rgb = img[..., :3]
    mx, mn = rgb.max(-1), rgb.min(-1)
    sat = (mx - mn) / np.maximum(mx, 1e-3)
    face = blur(((rgb[..., 2] > rgb[..., 0] + 0.10) & (sat > 0.30) & (img[..., 3] > 0.5)).astype(np.float32), 1.5)
    Yc = 0.299 * rgb[..., 0] + 0.587 * rgb[..., 1] + 0.114 * rgb[..., 2]
    Cb, Cr = rgb[..., 2] - Yc, rgb[..., 0] - Yc
    WY0, WY1 = 480, 730

    def stats(x0, x1):
        m = face[WY0:WY1, x0:x1] > 0.6
        Yb = Yc[WY0:WY1, x0:x1]
        rows = np.array([Yb[i][m[i]].mean() if m[i].sum() > 6 else np.nan for i in range(WY1 - WY0)])
        idx, ok = np.arange(len(rows)), ~np.isnan(rows)
        rows = np.interp(idx, idx[ok], rows[ok])
        rows = np.convolve(np.pad(rows, 12, mode="edge"), np.ones(25) / 25, "valid")
        return rows, Cb[WY0:WY1, x0:x1][m].mean(), Cr[WY0:WY1, x0:x1][m].mean()

    def gblur(a, r):   # a signed image in [-1, 1]
        return np.asarray(Image.fromarray(((a + 1) * 127.5).clip(0, 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(r))).astype(np.float32) / 127.5 - 1

    ref_rows, ref_cb, ref_cr = stats(227, 470)
    # The S and left M's fine surface (pits, scratches): brightness minus its 6 px blur, holes filled from the neighbours.
    SX0, SX1 = 227, 712
    hp = Yc[WY0:WY1, SX0:SX1] - gblur(Yc[WY0:WY1, SX0:SX1], 6)
    hp = np.where(face[WY0:WY1, SX0:SX1] > 0.9, hp, np.nan)
    for _ in range(40):
        nan = np.isnan(hp)
        if not nan.any():
            break
        acc, cnt = np.zeros_like(hp), np.zeros_like(hp)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (-1, -1), (1, -1), (-1, 1)):
            sh = np.roll(np.roll(hp, dy, 0), dx, 1)
            ok = ~np.isnan(sh)
            acc[ok] += sh[ok]
            cnt[ok] += 1
        fill = nan & (cnt > 0)
        hp[fill] = acc[fill] / cnt[fill]
    hp = np.nan_to_num(hp)
    src_w = SX1 - SX0
    outY, outCb, outCr = Yc.copy(), Cb.copy(), Cr.copy()
    for x0, x1 in [(470, 712), (712, 806), (806, 1010), (1010, 1172), (1172, 1268), (1268, 1490), (1490, 1694), (1694, 1880)]:
        rows, mcb, mcr = stats(x0, x1)
        sl = (slice(WY0, WY1), slice(x0, x1))
        own = Yc[sl]
        low = gblur(own, 6)
        cols = (np.arange(x0, x1) - x0 + (x0 * 7) % src_w) % src_w   # a different stretch of the S/M surface per letter
        left = x0 < 712   # the left M is the surface source: only its tone moves
        a_tex, a_own, a_low = (0.0, 1.0, 1.0) if left else (0.85, 0.45, 0.40)
        Yn = ref_rows[:, None] + (low - rows[:, None]) * a_low + (own - low) * a_own + hp[:, cols] * a_tex
        f = face[sl]
        outY[sl] = own * (1 - f) + Yn * f
        outCb[sl] = Cb[sl] + (ref_cb - mcb) * f
        outCr[sl] = Cr[sl] + (ref_cr - mcr) * f
    R, B = outCr + outY, outCb + outY
    G = (outY - 0.299 * R - 0.114 * B) / 0.587
    corr = np.stack([R, G, B], -1) - rgb
    # A soft hand-over across the band seams (the letters touch): the correction is blurred, not the picture.
    corr = np.stack([np.asarray(Image.fromarray(((corr[..., c] + 0.5).clip(0, 1) * 255).astype(np.uint8)).filter(ImageFilter.BoxBlur(3))).astype(np.float32) / 255 - 0.5 for c in range(3)], -1)
    corr *= (face[..., None] > 0.02)
    return np.dstack([np.clip(rgb + corr, 0, 1), img[..., 3]])


def main():
    args = [a for a in sys.argv[1:] if a != "--force"]
    force = len(args) != len(sys.argv) - 1
    if len(args) != 2:
        sys.exit(__doc__)
    src, dst = args
    im = Image.open(src)
    if MARK in getattr(im, "text", {}):
        sys.exit(f"{src} already has the main menu v2 fixes")
    with open(src, "rb") as f:
        digest = hashlib.sha256(f.read()).hexdigest()
    if digest != INPUT_SHA256 and not force:
        print(f"main_menu_v2.py: REFUSED. {src} has sha256 {digest}, not the overlay these fixes are tuned to ({INPUT_SHA256}, game aa72f76ac).\n"
              "The overlay was re-cut or re-saved: the frame, rock and wordmark coordinates may no longer fit. Re-tune them against the new picture, then run again with --force.",
              file=sys.stderr)
        sys.exit(2)
    ov = np.asarray(im.convert("RGBA")).astype(np.float32) / 255
    if ov.shape[:2] != (2192, 1948):
        sys.exit(f"unexpected size {ov.shape[1]} x {ov.shape[0]} (overlay-main.png is 1948 x 2192)")
    ov = np.dstack([rocks(ov[..., :3], ov[..., 3]), ov[..., 3]])
    ov = wordmark(frame(ov))
    info = PngImagePlugin.PngInfo()
    info.add_text(MARK, "frame mirror, rocks, wordmark (tools/ui-measure/main_menu_v2.py)")
    Image.fromarray((ov * 255).astype(np.uint8), "RGBA").save(dst, pnginfo=info, optimize=True)
    with open(dst, "rb") as f:
        out = hashlib.sha256(f.read()).hexdigest()
    print("main menu v2:", dst, "sha256", out, "(matches OUTPUT_SHA256)" if out == OUTPUT_SHA256 else "(differs from OUTPUT_SHA256: library versions or a forced input)")


if __name__ == "__main__":
    main()

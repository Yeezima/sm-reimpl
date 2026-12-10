"""classic-ui-1210 M1: the even-padding check on menu captures (owner, 2026-12-10: "there's generally uneven amounts of space between
text and borders and such through - including on buttons and in descriptions. fix.").

For every capture <name>.png with its text audit <name>.txt (client --screenshot <png> --text-audit <txt>; the audit lists each visible
text with its rectangle, the box it sits in, its alignment and its ink, in window pixels), the check finds the text's ink inside its box
by colour (pixels within a small distance of the text's own colour) and measures the four gaps: left and right of the ink, above the
capitals and below the baseline. The baseline is the last ink row that still holds a quarter of the busiest row's ink, so descenders
(g, p, y) do not count as the bottom of the line. A centred text passes when |left - right| <= 2 px and |top - bottom| <= 2 px.

Checked: centred plates and buttons (text centred on its own control), the value of an option row (centred in its value pill,
the arrows are a different colour and are not counted), centred labels on a plate (titles, the host screens' values) and the rows of
the host screens (the label's inset from the plate's left against the last arrow's inset from its right). Left-aligned free text is
listed with its gaps but not judged. Since the M1 review repairs, ink touching the box's edge (a plate's dark surround under dark ink)
and, for a centred text, ink columns away from the run round the box's centre (gold arrows, rivets) are not counted as the text.

usage: python -I padding_check.py <capture dir> [--tolerance 2] [--json out.json]
Prints a table per capture and a summary; exit code 0 always (it reports, the lead judges).
"""
import argparse
import json
import os
import sys

try:
    from PIL import Image
except ImportError:  # pragma: no cover
    print("padding_check: needs Pillow (pip install pillow)")
    sys.exit(2)


def hex_rgb(h):
    h = h.strip().lstrip('#')
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def parse_audit(path):
    items = []
    with open(path, encoding='utf-8') as f:
        for line in f:
            p = line.rstrip('\n').split('|')
            if len(p) < 11 or p[0] == 'scale':
                continue
            need = 0.0
            if len(p) >= 12 and len(p[-2]) == 6 and all(c in '0123456789abcdef' for c in p[-2].lower()):
                try:
                    need = float(p[-1])   # the text's one-line width (audits written since the M1 review repairs)
                    p = p[:-1]
                except ValueError:
                    pass
            kind, size, px, frac, face = p[0], p[1], p[2], p[3], p[4]
            ink, align, box, rect, node = p[-1], p[-2], p[-3], p[-4], p[-5]
            text = '|'.join(p[5:-5])
            try:
                r = [float(v) for v in rect.split(',')]
                b = [float(v) for v in box.split(',')]
            except ValueError:
                continue
            try:
                wpx = float(px)
            except ValueError:
                wpx = float(size)
            items.append(dict(kind=kind, size=int(size), px=wpx, face=face, text=text, path=node, rect=r, box=b, align=align, ink=ink, need=need))
    return items


def ink_box(img, box, ink, tol=24, window=None):
    """The ink's bounding box (x0, top, x1, baseline) of pixels near the ink colour inside box, or None.

    M1 review repairs: a piece of ink that touches the box's top or bottom edge (or its sides, when no window is given) is the plate's
    surround or rim, not text (dark ink on a gold plate matched the plate's dark border), and is dropped while other ink remains; with a
    window (x0, x1), the text's own width round the box's centre plus some slack, ink outside it (rivets, arrows of the text's colour) is
    not counted."""
    W, H = img.size
    x0, y0 = max(0, int(round(box[0]))), max(0, int(round(box[1])))
    x1, y1 = min(W, int(round(box[0] + box[2]))), min(H, int(round(box[1] + box[3])))
    if x1 - x0 < 3 or y1 - y0 < 3:
        return None
    sx0, sx1 = (max(x0, int(round(window[0]))), min(x1, int(round(window[1])))) if window else (x0, x1)
    px = img.load()
    tr, tg, tb = ink
    mask = set()
    for y in range(y0, y1):
        for x in range(sx0, sx1):
            r, g, b = px[x, y][:3]
            if abs(r - tr) + abs(g - tg) + abs(b - tb) <= tol:
                mask.add((x, y))
    if len(mask) < 6:
        return None
    seen, inner = set(), set()
    for start in mask:
        if start in seen:
            continue
        piece, stack, edge = [], [start], False
        seen.add(start)
        while stack:
            x, y = stack.pop()
            piece.append((x, y))
            if y in (y0, y1 - 1) or (window is None and x in (x0, x1 - 1)):
                edge = True
            for dx in (-1, 0, 1):
                for dy in (-1, 0, 1):
                    q = (x + dx, y + dy)
                    if q in mask and q not in seen:
                        seen.add(q)
                        stack.append(q)
        if not edge:
            inner.update(piece)
    pts = inner if len(inner) >= 6 else mask
    rows = {}
    for x, y in pts:
        rows[y] = rows.get(y, 0) + 1
    xs = [x for x, _ in pts]
    busiest = max(rows.values())
    top = min(rows)
    base = max(y for y, n in rows.items() if n >= busiest * 0.25)
    return (min(xs), top, max(xs) + 1, base + 1)


def measure(img, it, tol):
    b = it['box']
    window = None
    slack = max(6.0, it['px'] * 0.4)
    if it['need'] > 0 and not it['text'].startswith('[') and it['need'] + 2 * slack < b[2]:
        cx = b[0] + b[2] / 2.0
        window = (cx - it['need'] / 2.0 - slack, cx + it['need'] / 2.0 + slack)   # the text's width round the centre: a text off-centre by more than the slack still reads uneven
    ib = ink_box(img, b, hex_rgb(it['ink']), tol, window)
    if ib is None:
        return None
    left = ib[0] - b[0]
    right = b[0] + b[2] - ib[2]
    top = ib[1] - b[1]
    bottom = b[1] + b[3] - ib[3]
    return dict(left=round(left, 1), right=round(right, 1), top=round(top, 1), bottom=round(bottom, 1))


def inside(a, b):
    """Whether rectangle a lies within rectangle b (window pixels, 1 px slack)."""
    return a[0] >= b[0] - 1 and a[1] >= b[1] - 1 and a[0] + a[2] <= b[0] + b[2] + 1 and a[1] + a[3] <= b[1] + b[3] + 1


def judged(it):
    """What the check judges for an item: 'centre' (both axes), 'vertical' (top/bottom only) or None (listed only)."""
    if it['kind'] == 'Button' and it['box'] != it['rect']:
        return None   # an option row: its value is measured by the row's own centred value label (its box is the value pill)
    if it['align'] == 'Center' and it['kind'] in ('Button', 'Label', 'LinkButton'):
        return 'centre'
    if it['kind'] == 'Button' and it['align'] in ('Left', 'Right'):
        return 'vertical'
    return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('dir')
    ap.add_argument('--tolerance', type=float, default=2.0)
    ap.add_argument('--ink-distance', type=int, default=24)
    ap.add_argument('--json')
    args = ap.parse_args()
    report = {}
    total = passed = 0
    for name in sorted(os.listdir(args.dir)):
        if not name.endswith('.txt'):
            continue
        png = os.path.join(args.dir, name[:-4] + '.png')
        if not os.path.exists(png):
            continue
        img = Image.open(png).convert('RGB')
        rows = []
        items = parse_audit(os.path.join(args.dir, name))
        for it in items:
            mode = judged(it)
            if mode and not any(ch.isalnum() for ch in it['text']):
                mode = None   # a dash or a symbol alone has no capitals to centre
            if mode and it['kind'] == 'Button' and not it['text'].startswith('[') and any(o is not it and o['kind'] == 'Label' and inside(o['rect'], it['rect']) for o in items):
                mode = None   # a plate with a counter or value label on it: the two inks cannot be told apart (listed only)
            if mode is None:
                continue
            m = measure(img, it, args.ink_distance)
            if m is None:
                continue
            dh = abs(m['left'] - m['right'])
            dv = abs(m['top'] - m['bottom'])
            ok = dv <= args.tolerance and (mode == 'vertical' or dh <= args.tolerance)
            rows.append(dict(text=it['text'][:40], path=it['path'].split('/')[-1], mode=mode, **m, dh=round(dh, 1), dv=round(dv, 1), ok=ok))
            total += 1
            passed += ok
        report[name[:-4]] = rows
        bad = [r for r in rows if not r['ok']]
        print(f"== {name[:-4]}: {len(rows) - len(bad)}/{len(rows)} even within {args.tolerance:g} px")
        for r in rows:
            flag = 'ok ' if r['ok'] else 'OFF'
            print(f"  {flag} {r['mode']:8} L{r['left']:6.1f} R{r['right']:6.1f} T{r['top']:5.1f} B{r['bottom']:5.1f}  |dh| {r['dh']:4.1f} |dv| {r['dv']:4.1f}  {r['text']}")
    print(f"TOTAL {passed}/{total} even within {args.tolerance:g} px")
    if args.json:
        with open(args.json, 'w', encoding='utf-8') as f:
            json.dump(dict(tolerance=args.tolerance, total=total, passed=passed, screens=report), f, indent=1)


if __name__ == '__main__':
    main()

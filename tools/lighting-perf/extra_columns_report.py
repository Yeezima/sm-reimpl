#!/usr/bin/env python3
"""lighting-1130 timing harness: the report of a trace's extra columns (test aid, never shipped).

  python extra_columns_report.py [--from-mark "warfront band shown"] [--segment -1] [--slow 0.01] trace.csv

For --present-trace-split (sp_*), --present-trace-crowd (cr_*) and --present-trace-sound (snd_*) columns: per column the mean, p50, p95, p99 and
worst over the gameplay window (times in ms; counts as they are), each time column's share of the mean frame, and the same means over the slowest
--slow share of the frames (default the slowest 1 %), which shows what a slow frame is made of. The window: every gameplay frame, or one gameplay
segment (--segment, -1 the last: Warfront's battle), from the last mark holding --from-mark.
"""
import argparse, math, re, sys

def pct(s, p):
    return s[min(len(s) - 1, max(0, math.ceil(p * len(s)) - 1))] if s else float("nan")

ap = argparse.ArgumentParser()
ap.add_argument("trace")
ap.add_argument("--from-mark", default="")
ap.add_argument("--segment", type=int, default=None)
ap.add_argument("--slow", type=float, default=0.01)
a = ap.parse_args()

marks, header, rows = [], None, []
with open(a.trace, encoding="utf-8") as f:
    for line in f:
        if line.startswith("# mark "):
            m = re.match(r"# mark frame=(\d+) t_ms=([\d.]+) (.*)", line.strip())
            if m:
                marks.append((float(m.group(2)), m.group(3)))
            continue
        if line.startswith("#"):
            continue
        p = line.rstrip("\n").split(",")
        if line.startswith("frame,"):
            header = p
            continue
        rows.append(p)
if not header or len(header) <= 4:
    print("no extra columns in this trace"); sys.exit(0)
cols = header[4:]
segments, prev = [], None
for p in rows:
    if p[3] == "gameplay":
        if prev != "gameplay":
            segments.append([])
        segments[-1].append(p)
    prev = p[3]
game = segments[a.segment] if (a.segment is not None and segments) else [p for s in segments for p in s[1:]]
if a.segment is not None:
    game = game[1:]
start = 0.0
if a.from_mark:
    hits = [t for (t, text) in marks if a.from_mark in text]
    if not hits:
        print(f"no mark '{a.from_mark}'"); sys.exit(0)
    start = hits[-1]
game = [p for p in game if float(p[1]) - int(p[2]) / 1000.0 >= start]
n = len(game)
if n == 0:
    print("no gameplay frames in the window"); sys.exit(0)
iv = [int(p[2]) / 1000.0 for p in game]
order = sorted(range(n), key=lambda i: iv[i])
slow = order[int(n * (1.0 - a.slow)):] or order[-1:]
mean_iv = sum(iv) / n
slow_iv = sum(iv[i] for i in slow) / len(slow)
print(f"{n} gameplay frames, {sum(iv) / 1000.0:.1f} s; interval mean {mean_iv:.2f} ms, p50 {pct(sorted(iv), .5):.2f}, p95 {pct(sorted(iv), .95):.2f}, p99 {pct(sorted(iv), .99):.2f}, worst {max(iv):.1f}; "
      f"the slowest {100 * a.slow:g} % ({len(slow)} frames) average {slow_iv:.2f} ms")
print("| column | mean | share of the mean frame | p50 | p95 | p99 | worst | mean in the slowest frames | share of those frames |")
print("|---|---|---|---|---|---|---|---|---|")
for k, name in enumerate(cols):
    is_time = name.endswith("_us")
    v = [float(p[4 + k]) / (1000.0 if is_time else 1.0) for p in game]
    s = sorted(v)
    m = sum(v) / n
    ms = sum(v[i] for i in slow) / len(slow)
    label = name[:-3] + " (ms)" if is_time else name
    share = f"{100 * m / mean_iv:.1f} %" if is_time else ""
    share_slow = f"{100 * ms / slow_iv:.1f} %" if is_time else ""
    f3 = (lambda x: f"{x:.3f}") if is_time else (lambda x: f"{x:.1f}")
    print(f"| {label} | {f3(m)} | {share} | {f3(pct(s, .5))} | {f3(pct(s, .95))} | {f3(pct(s, .99))} | {f3(s[-1])} | {f3(ms)} | {share_slow} |")
ticks = cols.index("sp_ticks") if "sp_ticks" in cols else (cols.index("physics_ticks") if "physics_ticks" in cols else -1)
if ticks >= 0:
    with_tick = [i for i in range(n) if float(game[i][4 + ticks]) > 0]
    without = [i for i in range(n) if float(game[i][4 + ticks]) == 0]
    def mean_of(idx):
        return sum(iv[i] for i in idx) / len(idx) if idx else float("nan")
    print(f"\nframes with a physics tick: {len(with_tick)} ({100 * len(with_tick) / n:.1f} %), interval mean {mean_of(with_tick):.2f} ms; without: {len(without)}, mean {mean_of(without):.2f} ms")

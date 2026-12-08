#!/usr/bin/env python3
"""lighting-1130 timing harness: an in-run A/B from the present trace (test aid, never shipped).

  python perf_ab_report.py [--limit-ms 8.333] [--from-mark "warfront band shown"] [--settle 0.5] name=trace.csv ...

A run with --perf-probe --perf-ab <key> switches one change on and off every 5 s inside one battle (client/PerfProbe.cs) and, on the harness
branch, writes a mark "perf ab <key> on|off" into the present trace at each switch. This report gives the frame intervals of the two states:
frames, mean, p50, p95, p99, worst, share over the limit, and on minus off. The first --settle seconds after each switch are left out. Because
the states alternate every 5 s, both meet the same battle and load; the pairs of neighbouring windows also give a paired difference of the
window medians (mean and the share of pairs in which "on" is faster), which is the more robust number in a live battle.
"""
import argparse, math, re

def pct(s, p):
    return s[min(len(s) - 1, max(0, math.ceil(p * len(s)) - 1))] if s else float("nan")

ap = argparse.ArgumentParser()
ap.add_argument("runs", nargs="+")
ap.add_argument("--limit-ms", type=float, default=8.333)
ap.add_argument("--from-mark", default="warfront band shown")
ap.add_argument("--settle", type=float, default=0.5)
a = ap.parse_args()
print(f"limit {a.limit_ms:.3f} ms; from the mark '{a.from_mark}'; {a.settle:g} s after each switch left out")
print("| run | state | windows | frames | mean ms | p50 | p95 | p99 | worst | over limit | on - off: mean | p50 | p95 | p99 | paired window medians: on - off (mean) | pairs with on faster |")
print("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|")
for item in a.runs:
    name, path = item.split("=", 1)
    marks, rows = [], []
    with open(path, encoding="utf-8") as f:
        for line in f:
            if line.startswith("# mark "):
                m = re.match(r"# mark frame=(\d+) t_ms=([\d.]+) (.*)", line.strip())
                if m:
                    marks.append((float(m.group(2)), m.group(3)))
                continue
            if line.startswith("#") or line.startswith("frame,"):
                continue
            p = line.rstrip("\n").split(",")
            if len(p) >= 4 and p[3] == "gameplay":
                rows.append((float(p[1]), int(p[2])))
    start = max([t for (t, text) in marks if a.from_mark in text] or [0.0])
    switches = sorted({(t, text.endswith(" on")) for (t, text) in marks if text.startswith("perf ab ") and t >= start})
    if len(switches) < 2:
        print(f"| {name} | no 'perf ab' marks after the start mark | | | | | | | | | | | | | | |")
        continue
    windows = []   # (state, [intervals us])
    for i, (t, on) in enumerate(switches):
        end = switches[i + 1][0] if i + 1 < len(switches) else float("inf")
        v = [us for (ts, us) in rows if t + a.settle * 1000.0 <= ts - us / 1000.0 and ts <= end]
        if v and end != float("inf"):
            windows.append((on, v))
    st = {}
    for on in (False, True):
        s = sorted(us for (o, v) in windows if o == on for us in v)
        if s:
            st[on] = {"windows": sum(1 for (o, v) in windows if o == on), "frames": len(s), "mean": sum(s) / len(s) / 1000.0, "p50": pct(s, .5) / 1000.0, "p95": pct(s, .95) / 1000.0,
                      "p99": pct(s, .99) / 1000.0, "worst": s[-1] / 1000.0, "over": sum(1 for x in s if x > a.limit_ms * 1000.0) / len(s)}
    pairs = []
    for i in range(len(windows) - 1):
        (o1, v1), (o2, v2) = windows[i], windows[i + 1]
        if o1 != o2:
            m1, m2 = pct(sorted(v1), .5) / 1000.0, pct(sorted(v2), .5) / 1000.0
            pairs.append((m1 - m2) if o1 else (m2 - m1))   # on minus off
    for on in (False, True):
        if on not in st:
            continue
        s = st[on]
        d = ""
        if on and False in st:
            o = st[False]
            pm = sum(pairs) / len(pairs) if pairs else float("nan")
            faster = sum(1 for x in pairs if x < 0)
            d = f"{s['mean'] - o['mean']:+.2f} | {s['p50'] - o['p50']:+.2f} | {s['p95'] - o['p95']:+.2f} | {s['p99'] - o['p99']:+.2f} | {pm:+.2f} ({len(pairs)} pairs) | {faster} of {len(pairs)}"
        else:
            d = " | | | | | "
        print(f"| {name} | {'on (new)' if on else 'off (old)'} | {s['windows']} | {s['frames']} | {s['mean']:.2f} | {s['p50']:.2f} | {s['p95']:.2f} | {s['p99']:.2f} | {s['worst']:.1f} | {100 * s['over']:.1f} % | {d} |")

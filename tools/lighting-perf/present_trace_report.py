#!/usr/bin/env python3
"""lighting-1130 timing harness: the report of --present-trace files (test aid, never shipped).

  python present_trace_report.py --limit-ms 4.167 [--from-s a] [--to-s b] [--buckets 10] [--setup] trace.csv [trace.csv ...]

Per trace: the gameplay phase's frame count, duration, p50 / p95 / p99 / worst interval (ms), the count and share of intervals over the limit (the
exact mode limit: 1000/240 for Classic PvP, 1000/120 for Warfront), the mean and frames a second; the loading and menu phases apart (duration, worst).
--segment n takes one gameplay segment (Warfront: 0 the ship, -1 the battle). --from-s / --to-s cut the gameplay window in seconds after its first frame. --buckets n prints the gameplay window in n-second buckets (p50, p95,
worst, over the limit) so the slow part of a route can be found. --setup prints the frozen setup header of the first trace.
A frame's interval is the time since the previous present; the first frame of the gameplay phase carries the last loading frame's interval and is left out.
"""
import argparse, json, math, os, sys

def read(path):
    setup, marks, rows = [], [], []
    with open(path, encoding="utf-8") as f:
        for line in f:
            if line.startswith("#"):
                if line.startswith("# mark "):
                    marks.append(line[7:].strip())
                else:
                    setup.append(line[2:].rstrip("\n"))
                continue
            if line.startswith("frame,"):
                continue
            p = line.rstrip("\n").split(",")
            if len(p) >= 4:   # --present-trace-sound adds columns after the phase
                rows.append((float(p[1]), int(p[2]), p[3]))
    return setup, marks, rows

def pct(sorted_values, p):
    if not sorted_values:
        return float("nan")
    i = min(len(sorted_values) - 1, max(0, math.ceil(p * len(sorted_values)) - 1))
    return sorted_values[i]

def stats(intervals_us, limit_ms):
    if not intervals_us:
        return None
    s = sorted(intervals_us)
    total = sum(s)
    over = sum(1 for v in s if v > limit_ms * 1000.0)
    return {
        "frames": len(s), "duration_s": total / 1e6, "mean_ms": total / len(s) / 1000.0, "fps": len(s) / (total / 1e6) if total else 0.0,
        "p50_ms": pct(s, 0.50) / 1000.0, "p95_ms": pct(s, 0.95) / 1000.0, "p99_ms": pct(s, 0.99) / 1000.0, "p999_ms": pct(s, 0.999) / 1000.0,
        "worst_ms": s[-1] / 1000.0, "over_limit": over, "over_share": over / len(s),
    }

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("traces", nargs="+")
    ap.add_argument("--limit-ms", type=float, required=True)
    ap.add_argument("--from-s", type=float, default=0.0)
    ap.add_argument("--to-s", type=float, default=float("inf"))
    ap.add_argument("--buckets", type=float, default=0.0)
    ap.add_argument("--from-mark", default="", help="start the window at the last mark holding these words (--from-s then counts from the mark)")
    ap.add_argument("--to-mark", default="", help="end the window at the last mark holding these words")
    ap.add_argument("--segment", type=int, default=None, help="one gameplay segment (runs of gameplay frames between loading screens): 0 first, -1 last; default all")
    ap.add_argument("--setup", action="store_true")
    ap.add_argument("--json", default="")
    a = ap.parse_args()
    out = []
    print(f"limit {a.limit_ms:.3f} ms; gameplay window {a.from_s:g} s to {a.to_s:g} s after its first frame")
    print("| run | frames | duration s | mean ms (fps) | p50 | p95 | p99 | p99.9 | worst | over limit | share over | loading s | loading worst ms |")
    print("|---|---|---|---|---|---|---|---|---|---|---|---|---|")
    for path in a.traces:
        setup, marks, rows = read(path)
        name = os.path.basename(os.path.dirname(path)) or path
        segments, prev = [], None
        for (t, us, ph) in rows:
            if ph == "gameplay":
                if prev != "gameplay":
                    segments.append([])
                segments[-1].append((t, us))
            prev = ph
        if a.segment is not None and segments:
            game = segments[a.segment]
        else:
            game = [x for seg in segments for x in seg]   # every gameplay frame; a segment's first frame carries the loading screen's last interval
            if len(segments) > 1:
                first = {seg[0][0] for seg in segments}
                game = [game[0]] + [x for x in game[1:] if x[0] not in first]
        load = [us for (t, us, ph) in rows if ph == "loading"]
        menu = [us for (t, us, ph) in rows if ph == "menu"]
        if a.setup and path == a.traces[0]:
            print("\n".join("    " + s for s in setup), file=sys.stderr)
            print("\n".join("    mark " + m for m in marks), file=sys.stderr)
        if not game:
            print(f"| {name} | no gameplay frames | | | | | | | | | | {sum(load) / 1e6:.1f} | {max(load) / 1000.0 if load else 0:.1f} |")
            continue
        t0 = game[0][0]
        # --from-mark / --to-mark: the window's edge is the stamp of the last mark (within the chosen segment's time span) whose text holds the given
        # words, e.g. "warfront band shown" (the landing). A trace without the mark gives no row rather than a wrong one.
        def mark_at(words):
            hits = []
            for m in marks:
                p = m.split(" ", 2)
                if len(p) == 3 and words in p[2]:
                    tm = float(p[1].split("=")[1])
                    if game[0][0] - 1.0 <= tm <= game[-1][0]:
                        hits.append(tm)
            return hits[-1] if hits else None
        if a.from_mark:
            tm = mark_at(a.from_mark)
            if tm is None:
                print(f"| {name} | no mark '{a.from_mark}' in the chosen segment: no row | | | | | | | | | | | |")
                continue
            a_from = max(a.from_s, 0.0) + (tm - t0) / 1000.0
        else:
            a_from = a.from_s
        a_to = a.to_s
        if a.to_mark:
            tm = mark_at(a.to_mark)
            if tm is not None:
                a_to = min(a_to, (tm - t0) / 1000.0)
        # A frame belongs to the window (and bucket) in which it STARTED: its start is its stamp minus its interval. Cutting by the end stamp put a long
        # stall that began before --from-s into the window whole (seen 2026-11-30: a 23 s load frame inside "from 20 s").
        def started(t, us):
            # The stamp is written to 0.001 ms and the interval to whole microseconds: clamp at zero so rounding never puts a frame before the window.
            return max(0.0, (t - us / 1000.0 - t0) / 1000.0)
        window = [us for (t, us) in game[1:] if a_from <= started(t, us) < a_to]
        st = stats(window, a.limit_ms)
        if st is None:
            continue
        st.update({"run": name, "path": path, "loading_s": sum(load) / 1e6, "loading_worst_ms": max(load) / 1000.0 if load else 0.0,
                   "menu_frames": len(menu), "menu_s": sum(menu) / 1e6, "menu_p50_ms": pct(sorted(menu), 0.5) / 1000.0 if menu else 0.0, "marks": marks})
        out.append(st)
        print(f"| {name} | {st['frames']} | {st['duration_s']:.1f} | {st['mean_ms']:.2f} ({st['fps']:.0f}) | {st['p50_ms']:.2f} | {st['p95_ms']:.2f} | {st['p99_ms']:.2f} | {st['p999_ms']:.2f} | "
              f"{st['worst_ms']:.1f} | {st['over_limit']} | {100 * st['over_share']:.1f} % | {st['loading_s']:.1f} | {st['loading_worst_ms']:.0f} |")
        if menu:
            print(f"|  menu phase | {len(menu)} | {sum(menu) / 1e6:.1f} | | {st['menu_p50_ms']:.2f} | | | | {max(menu) / 1000.0:.1f} | | | | |")
        if a.buckets > 0:
            b = {}
            for (t, us) in game[1:]:
                s = started(t, us)
                if a_from <= s < a_to:
                    b.setdefault(int(max(s, 0.0) // a.buckets), []).append(us)
            print(f"\n  {name}: buckets of {a.buckets:g} s (start s: frames, p50, p95, worst ms, over the limit)", file=sys.stderr)
            for k in sorted(b):
                v = sorted(b[k])
                print(f"    {k * a.buckets:6.0f}: {len(v):5d}  p50 {pct(v, .5) / 1000:6.2f}  p95 {pct(v, .95) / 1000:6.2f}  worst {v[-1] / 1000:7.1f}  over {sum(1 for x in v if x > a.limit_ms * 1000):5d}", file=sys.stderr)
    if a.json:
        with open(a.json, "w", encoding="utf-8") as f:
            json.dump(out, f, indent=1)

if __name__ == "__main__":
    main()

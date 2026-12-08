#!/usr/bin/env python3
"""lighting-1130 timing harness: Warfront rows read at equal load (test aid, never shipped).

  python warfront_load_report.py [--limit-ms 8.333] [--edges 0,500,1000,1500,2000] [--base name[,name]] [--json out.json] name=<run folder> ...

The Warfront battle is live and not seeded, so two runs differ by more than a small fix is worth. The client prints one "musou: t N s: F frames ...
enemies known K ..." line every 10 s of the battle stage; this report puts every gameplay frame of the battle (from the mark "warfront band shown")
into the 10 s window it was presented in, gives the window the mean of "enemies known" at its two ends, and reports the frame intervals per bucket of
that number. Rows of different runs are then compared bucket by bucket.
The log's clock is matched to the trace by the frame counts: the offset is the one at which the trace's frames per window agree best with the F of
the lines (the fit's mean absolute difference per window is printed; a few frames is a good match).
A run folder holds client.log and trace.csv (or trace-with-probes.csv).
"""
import argparse, bisect, json, math, os, re, sys

def pct(s, p):
    return s[min(len(s) - 1, max(0, math.ceil(p * len(s)) - 1))] if s else float("nan")

def read_trace(path):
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
            if len(p) >= 4:
                rows.append((float(p[1]), int(p[2]), p[3]))
    return marks, rows

LINE = re.compile(r"^musou: t (\d+) s: (\d+) frames, .*?enemies known (\d+), drawn (\d+) skinned \+ (\d+) vat, (\d+) left out, (\d+) bodies .*?(\d+) ragdolls")

def read_windows(log):
    stages, cur = [], None
    with open(log, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = LINE.match(line)
            if not m:
                continue
            t, frames, known, sk, vat, left, bodies, dolls = (int(x) for x in m.groups())
            if t == 0:
                cur = []
                stages.append(cur)
                continue
            if cur is not None:
                cur.append({"t": t, "frames": frames, "known": known, "skinned": sk, "vat": vat, "left_out": left, "bodies": bodies, "ragdolls": dolls})
    return stages[-1] if stages else []

def fit_offset(stamps, wins):
    """The trace time (ms) of the stage clock's zero: the offset at which the frames per 10 s window agree best with the log's counts."""
    last = stamps[-1]
    n = wins[-1]["t"]
    best = (1e18, None)
    lo, hi = last - (n + 25.0) * 1000.0, last - n * 1000.0 + 1000.0
    for step, span in ((20.0, None), (1.0, 40.0)):
        a, b = (lo, hi) if span is None else (best[1] - span, best[1] + span)
        t0 = a
        while t0 <= b:
            err = 0
            for w in wins:
                c = bisect.bisect_right(stamps, t0 + w["t"] * 1000.0) - bisect.bisect_right(stamps, t0 + (w["t"] - 10) * 1000.0)
                err += abs(c - w["frames"])
            if err < best[0]:
                best = (err, t0)
            t0 += step
    return best[1], best[0] / len(wins)

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("runs", nargs="+")
    ap.add_argument("--limit-ms", type=float, default=8.333)
    ap.add_argument("--edges", default="0,500,1000,1500,2000")
    ap.add_argument("--base", default="")
    ap.add_argument("--json", default="")
    a = ap.parse_args()
    edges = [float(x) for x in a.edges.split(",")]
    names = [f"{int(edges[i])}-{int(edges[i + 1])}" for i in range(len(edges) - 1)] + [f"{int(edges[-1])}+"]
    out, order = {}, []
    for item in a.runs:
        name, folder = item.split("=", 1)
        trace = next((os.path.join(folder, n) for n in ("trace.csv", "trace-with-probes.csv") if os.path.exists(os.path.join(folder, n))), None)
        log = os.path.join(folder, "client.log")
        if not trace or not os.path.exists(log):
            print(f"{name}: no trace or client.log in {folder}", file=sys.stderr)
            continue
        marks, rows = read_trace(trace)
        wins = read_windows(log)
        shown = [t for (t, text) in marks if "warfront band shown" in text]
        if not wins or not shown or not rows:
            print(f"{name}: no crowd lines, no 'warfront band shown' mark or no frames", file=sys.stderr)
            continue
        stamps = [t for (t, us, ph) in rows]
        t0, fit = fit_offset(stamps, wins)
        start = shown[-1]
        buckets = {n: [] for n in names}
        allv, known_by_frame = [], []
        prev_known = 0
        ends = [(w["t"], w) for w in wins]
        for (t, us, ph) in rows:
            if ph != "gameplay" or t - us / 1000.0 < start:
                continue
            s = (t - t0) / 1000.0
            i = int(math.ceil(s / 10.0)) - 1          # the window (s in (10 i, 10 (i+1)]) -> wins[i]
            if i < 0:
                continue
            if i >= len(wins):
                k = wins[-1]["known"]                 # after the last line: the last number seen
            else:
                k = (wins[i]["known"] + (wins[i - 1]["known"] if i > 0 else 0)) / 2.0
            b = len(edges) - 1
            for j in range(len(edges) - 1):
                if edges[j] <= k < edges[j + 1]:
                    b = j
                    break
            buckets[names[b]].append(us)
            allv.append(us)
        def st(v):
            s = sorted(v)
            if not s:
                return None
            return {"frames": len(s), "seconds": sum(s) / 1e6, "mean": sum(s) / len(s) / 1000.0, "p50": pct(s, .5) / 1000.0, "p95": pct(s, .95) / 1000.0, "p99": pct(s, .99) / 1000.0,
                    "worst": s[-1] / 1000.0, "over": sum(1 for x in s if x > a.limit_ms * 1000.0) / len(s)}
        out[name] = {"fit_frames_per_window": fit, "all": st(allv), "buckets": {n: st(v) for n, v in buckets.items()},
                     "known_max": max(w["known"] for w in wins), "left_out_max": max(w["left_out"] for w in wins), "bodies_max": max(w["bodies"] for w in wins)}
        order.append(name)
    base = [b for b in a.base.split(",") if b in out]
    def base_of(bucket, key):
        v = [out[b]["buckets"][bucket][key] for b in base if out[b]["buckets"][bucket]]
        return sum(v) / len(v) if v else None
    print(f"limit {a.limit_ms:.3f} ms; the battle from 'warfront band shown'; buckets of 'enemies known' (mean of a 10 s window's two ends); base: {', '.join(base) if base else 'none'}")
    for key, title in (("p50", "p50 ms"), ("p95", "p95 ms"), ("p99", "p99 ms")):
        print(f"\n**{title} by bucket** (seconds of battle in the bucket in brackets; difference to the base rows' mean after the slash)\n")
        print("| run | whole battle | " + " | ".join(names) + " | clock fit (frames a window) |")
        print("|---|---|" + "---|" * len(names) + "---|")
        for n in order:
            r = out[n]
            cells = []
            for b in names:
                s = r["buckets"][b]
                if not s:
                    cells.append("")
                    continue
                d = base_of(b, key)
                cells.append(f"{s[key]:.2f} [{s['seconds']:.0f} s]" + (f" / {s[key] - d:+.2f}" if d is not None and n not in base else ""))
            print(f"| {n} | {r['all'][key]:.2f} | " + " | ".join(cells) + f" | {r['fit_frames_per_window']:.1f} |")
    print("\n**Share of frames over the limit by bucket, and the run's crowd**\n")
    print("| run | whole battle | " + " | ".join(names) + " | enemies known at most | left out at most | bodies at most |")
    print("|---|---|" + "---|" * len(names) + "---|---|---|")
    for n in order:
        r = out[n]
        print(f"| {n} | {100 * r['all']['over']:.1f} % | " + " | ".join((f"{100 * r['buckets'][b]['over']:.1f} %" if r['buckets'][b] else "") for b in names) + f" | {r['known_max']} | {r['left_out_max']} | {r['bodies_max']} |")
    if a.json:
        with open(a.json, "w", encoding="utf-8") as f:
            json.dump(out, f, indent=1)

if __name__ == "__main__":
    main()

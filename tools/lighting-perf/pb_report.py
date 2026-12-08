#!/usr/bin/env python3
"""perf-baseline-1209 (diag branch only): frame-time table of present traces.

  python -I pb_report.py [--segment last|all] [--limit-ms 4.167] name=dir_or_trace [...]

Per trace: gameplay frames (the first gameplay frame of each stretch is dropped: it carries the loading interval), mean, p50, p95, p99,
worst-1 % (the mean of the slowest 1 % of frames), worst frame, fps (1000 / mean) and the share over --limit-ms. --segment last takes only the last
gameplay stretch (Warfront: the battle). Names that share a prefix before the last '-' (c1f-run1, c1f-run2 ...) get a group row: the median of
the runs and the spread (max - min) of each column.
"""
import argparse, math, os, statistics

def pct(s, p):
    return s[min(len(s) - 1, max(0, math.ceil(p * len(s)) - 1))]

def load(path, seg):
    if os.path.isdir(path):
        path = os.path.join(path, "trace.csv")
    stretches, prev, setup = [], None, {}
    with open(path, encoding="utf-8") as f:
        for line in f:
            if line.startswith("# ") and "=" in line and not line.startswith("# mark"):
                k, _, v = line[2:].strip().partition("=")
                setup.setdefault(k, v)
                continue
            if line.startswith("#") or line.startswith("frame,"):
                continue
            p = line.split(",", 4)
            if len(p) < 4:
                continue
            ph = p[3].strip()
            if ph == "gameplay":
                if prev != "gameplay":
                    stretches.append([])
                stretches[-1].append(int(p[2]))
            prev = ph
    if not stretches:
        return None
    use = [stretches[-1]] if seg == "last" else stretches
    iv = [us / 1000.0 for s in use for us in s[1:]]
    return iv, setup

def stats(iv, limit):
    s = sorted(iv)
    n = len(s)
    k = max(1, n // 100)
    mean = sum(s) / n
    return {"frames": n, "secs": sum(s) / 1000.0, "mean": mean, "p50": pct(s, .5), "p95": pct(s, .95), "p99": pct(s, .99),
            "w1": sum(s[-k:]) / k, "worst": s[-1], "fps": 1000.0 / mean, "over": 100.0 * sum(1 for v in s if v > limit) / n}

ap = argparse.ArgumentParser()
ap.add_argument("items", nargs="+")
ap.add_argument("--segment", default="all")
ap.add_argument("--limit-ms", type=float, default=4.167)
a = ap.parse_args()
cols = ["mean", "p50", "p95", "p99", "w1", "worst", "fps", "over"]
print(f"| run | frames | s | mean ms | p50 | p95 | p99 | worst-1 % | worst | fps | over {a.limit_ms:g} ms | renderer | resolution | cap |")
print("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|")
groups = {}
for it in a.items:
    name, path = it.split("=", 1)
    r = load(path, a.segment)
    if r is None:
        print(f"| {name} | no gameplay | | | | | | | | | | | | |"); continue
    iv, setup = r
    d = stats(iv, a.limit_ms)
    groups.setdefault(name.rsplit("-", 1)[0], []).append(d)
    print(f"| {name} | {d['frames']:,} | {d['secs']:.0f} | {d['mean']:.2f} | {d['p50']:.2f} | {d['p95']:.2f} | {d['p99']:.2f} | {d['w1']:.2f} | {d['worst']:.1f} | {d['fps']:.0f} | {d['over']:.1f} % | "
          f"{setup.get('renderer', '?')} | {setup.get('resolution', '?')} | {setup.get('max_fps', setup.get('frame_cap', '?'))} |")
print()
print("| group | runs | mean ms | p50 | p95 | p99 | worst-1 % | worst | fps | spread mean / p50 / p99 / worst-1 % (max - min) |")
print("|---|---|---|---|---|---|---|---|---|---|")
for g, ds in groups.items():
    med = {c: statistics.median(d[c] for d in ds) for c in cols}
    spr = {c: max(d[c] for d in ds) - min(d[c] for d in ds) for c in cols}
    print(f"| {g} | {len(ds)} | {med['mean']:.2f} | {med['p50']:.2f} | {med['p95']:.2f} | {med['p99']:.2f} | {med['w1']:.2f} | {med['worst']:.1f} | {med['fps']:.0f} | "
          f"{spr['mean']:.2f} / {spr['p50']:.2f} / {spr['p99']:.2f} / {spr['w1']:.2f} |")

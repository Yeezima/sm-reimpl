#!/usr/bin/env python3
"""perf-baseline-1209 (diag only): one line per companion run: split columns, sound, HUD, crowd means from trace.csv, and the perf probe's summary.
  python -I pb_prof.py [--segment last] name=dir ...
"""
import argparse, os, re

ap = argparse.ArgumentParser(); ap.add_argument("items", nargs="+"); ap.add_argument("--segment", default="all"); a = ap.parse_args()
want = ["sp_pre_us", "sp_phys_cb_us", "sp_phys_step_us", "sp_proc_us", "sp_flush_us", "sp_draw_us", "hud_us", "snd_active_us", "snd_play_us", "snd_start_us",
        "cr_loop_us", "cr_bodies_us", "cr_sort_us", "cr_draw_us", "cr_upload_us", "cr_other_us", "snd_starts", "snd_players", "sp_ticks", "cr_posed", "cr_posed_same", "cr_batches", "cr_batches_used"]
for it in a.items:
    name, d = it.split("=", 1)
    header, segs, prev = None, [], None
    for line in open(os.path.join(d, "trace.csv"), encoding="utf-8"):
        if line.startswith("frame,"): header = line.strip().split(","); continue
        if line.startswith("#"): continue
        p = line.rstrip("\n").split(",")
        if len(p) < 4: continue
        if p[3] == "gameplay":
            if prev != "gameplay": segs.append([])
            segs[-1].append(p)
        prev = p[3]
    rows = (segs[-1][1:] if a.segment == "last" else [r for s in segs for r in s[1:]])
    n = len(rows); idx = {c: i for i, c in enumerate(header)}
    iv = sum(int(r[2]) for r in rows) / n / 1000.0
    out = [f"{name}: frames {n}, interval mean {iv:.2f} ms"]
    for c in want:
        if c in idx:
            m = sum(float(r[idx[c]]) for r in rows) / n
            out.append(f"{c[:-3]} {m / 1000.0:.3f}" if c.endswith("_us") else f"{c} {m:.1f}")
    print("; ".join(out))
    log = open(os.path.join(d, "client.log"), encoding="utf-8", errors="replace").read()
    s = re.findall(r"perf: SUMMARY.*", log)
    if s: print("  " + s[-1])
    st = re.findall(r"SOUND-STEALS.*", log)
    if st: print("  " + st[-1])
    ab = re.findall(r"perf ab SUMMARY.*", log)
    for x in ab: print("  " + x)

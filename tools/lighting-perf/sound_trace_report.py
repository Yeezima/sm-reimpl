#!/usr/bin/env python3
"""lighting-1130 timing harness: where SoundSystem's main-thread time goes (test aid, never shipped).

  python sound_trace_report.py [--limit-ms 4.167] [--off other.csv] trace.csv

Reads a trace written with --present-trace-sound (extra columns after the phase: the physics ticks the engine ran in the frame, SoundSystem's
main-thread microseconds by part, and what it did in the frame). Gameplay frames only; the first one is left out.
Prints: each part's mean, p50, p99 and worst per frame; what the sound code did in the frames of the interval tail (the slowest 1 %) against the
rest; the frames in which the sound code itself took 1 ms or more, by the part that took most; and the frame interval split by "a physics tick ran in
this frame" (the engine's own work for the playing voices happens there, outside the game's code). --off: a second trace of the same route with
--no-sound (and --present-trace-sound, for its physics column): the same physics split, so the two can be subtracted.
The parts: post = Post/PostSpeech/PostLine calls (catalogue lookup and scheduling); load = AudioStreamOggVorbis.LoadFromBuffer for decoded files;
control = stops, property actions, pruning, continuations; start = pending voices started (Start, limits, Acquire); active = UpdateActive (every
live voice: audible? mix, volume, position). play and free are the engine's Play and Stop calls alone and are INSIDE start or active.
"""
import argparse, math

TIME = ["snd_post_us", "snd_load_us", "snd_control_us", "snd_start_us", "snd_active_us"]
INSIDE = ["snd_play_us", "snd_free_us"]
COUNT = ["snd_posts", "snd_loads", "snd_starts", "snd_players", "snd_new_players"]

def read(path):
    head, rows = None, []
    with open(path, encoding="utf-8") as f:
        for line in f:
            if line.startswith("#"):
                continue
            p = line.rstrip("\n").split(",")
            if p[0] == "frame":
                head = p
                continue
            if head is None or len(p) != len(head) or p[3] != "gameplay":
                continue
            r = {"interval_us": float(p[2])}
            for i in range(4, len(head)):
                r[head[i]] = float(p[i])
            rows.append(r)
    return head, rows[1:]

def pct(v, p):
    s = sorted(v)
    return s[min(len(s) - 1, max(0, math.ceil(p * len(s)) - 1))] if s else float("nan")

def mean(v):
    return sum(v) / len(v) if v else float("nan")

def line(name, v, unit=1000.0):
    return f"| {name} | {mean(v) / unit:.3f} | {pct(v, .5) / unit:.3f} | {pct(v, .95) / unit:.3f} | {pct(v, .99) / unit:.3f} | {max(v) / unit:.2f} |"

def phys_split(rows, label):
    out = []
    for name, sel in (("no physics tick", lambda r: r.get("physics_ticks", 0) == 0), ("a physics tick ran", lambda r: r.get("physics_ticks", 0) >= 1)):
        v = [r["interval_us"] for r in rows if sel(r)]
        if v:
            out.append(f"| {label}: {name} | {len(v)} | {mean(v) / 1000:.3f} | {pct(v, .5) / 1000:.3f} | {pct(v, .95) / 1000:.3f} | {pct(v, .99) / 1000:.3f} |")
    return out

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("trace")
    ap.add_argument("--off", default="")
    ap.add_argument("--limit-ms", type=float, default=4.167)
    a = ap.parse_args()
    head, rows = read(a.trace)
    if not rows or "snd_active_us" not in (head or []):
        print("no gameplay frames with sound columns (was the run made with --present-trace-sound?)")
        return
    for r in rows:
        r["snd_total"] = sum(r[k] for k in TIME)
    n = len(rows)
    print(f"{n} gameplay frames; interval mean {mean([r['interval_us'] for r in rows]) / 1000:.3f} ms, p50 {pct([r['interval_us'] for r in rows], .5) / 1000:.3f}, p99 {pct([r['interval_us'] for r in rows], .99) / 1000:.3f}")
    print("\nSoundSystem main-thread time per frame (ms)\n| part | mean | p50 | p95 | p99 | worst |\n|---|---|---|---|---|---|")
    print(line("ALL PARTS", [r["snd_total"] for r in rows]))
    for k in TIME + INSIDE:
        print(line(k[4:-3] + (" (inside start/active)" if k in INSIDE else ""), [r[k] for r in rows]))
    print("\nWhat it did (per frame; per second in brackets)")
    dur = sum(r["interval_us"] for r in rows) / 1e6
    for k in COUNT:
        v = [r[k] for r in rows]
        if k == "snd_players":
            print(f"  voices with a player: mean {mean(v):.1f}, p50 {pct(v, .5):.0f}, p99 {pct(v, .99):.0f}, most {max(v):.0f}")
        else:
            print(f"  {k[4:]}: {sum(v):.0f} in all ({sum(v) / dur:.1f} a second); frames with any: {sum(1 for x in v if x > 0)} ({100 * sum(1 for x in v if x > 0) / n:.1f} %)")
    # the interval tail
    cut = pct([r["interval_us"] for r in rows], .99)
    tail = [r for r in rows if r["interval_us"] >= cut]
    rest = [r for r in rows if r["interval_us"] < cut]
    print(f"\nThe slowest 1 % of frames (interval >= {cut / 1000:.2f} ms; {len(tail)} frames) against the rest\n| | interval mean ms | sound ms mean | post | load | control | start | active | frames with a start | with a load | with a post | with a physics tick |\n|---|---|---|---|---|---|---|---|---|---|---|---|")
    for name, g in (("slowest 1 %", tail), ("the rest", rest)):
        if not g:
            continue
        sh = lambda k: f"{100 * sum(1 for r in g if r[k] > 0) / len(g):.0f} %"
        print(f"| {name} | {mean([r['interval_us'] for r in g]) / 1000:.2f} | {mean([r['snd_total'] for r in g]) / 1000:.3f} | " + " | ".join(f"{mean([r[k] for r in g]) / 1000:.3f}" for k in TIME)
              + f" | {sh('snd_starts')} | {sh('snd_loads')} | {sh('snd_posts')} | {sh('physics_ticks')} |")
    # frames where the sound code is itself large
    for thr in (500.0, 1000.0, 2000.0):
        big = [r for r in rows if r["snd_total"] >= thr]
        by = {}
        for r in big:
            k = max(TIME, key=lambda k: r[k])
            by.setdefault(k[4:-3], []).append(r)
        parts = ", ".join(f"{k} {len(v)} (mean {mean([x['snd_total'] for x in v]) / 1000:.2f} ms)" for k, v in sorted(by.items(), key=lambda kv: -len(kv[1])))
        print(f"\nFrames with {thr / 1000:g} ms or more of sound code: {len(big)} ({100 * len(big) / n:.2f} %; {len(big) / dur:.1f} a second), by the largest part: {parts}")
        if big:
            print(f"  their interval: mean {mean([r['interval_us'] for r in big]) / 1000:.2f} ms; over {a.limit_ms} ms: {sum(1 for r in big if r['interval_us'] > a.limit_ms * 1000)}")
    # cost per event (regression-free: frames with exactly one start and no load against frames with none)
    none = [r for r in rows if r["snd_starts"] == 0 and r["snd_loads"] == 0 and r["snd_posts"] == 0]
    if none:
        base_snd, base_int = mean([r["snd_total"] for r in none]), mean([r["interval_us"] for r in none])
        print(f"\nQuiet frames (no post, load or start): {len(none)}; sound code {base_snd / 1000:.3f} ms (all of it the per-voice update), interval {base_int / 1000:.3f} ms")
        for k, lab in (("snd_starts", "voice starts"), ("snd_loads", "stream loads"), ("snd_posts", "posts")):
            g = [r for r in rows if r[k] > 0]
            if g:
                ev = sum(r[k] for r in g)
                print(f"  frames with {lab}: {len(g)}; sound code {mean([r['snd_total'] for r in g]) / 1000:.3f} ms, interval {mean([r['interval_us'] for r in g]) / 1000:.3f} ms ({(mean([r['interval_us'] for r in g]) - base_int) / 1000:+.3f} against quiet frames; {ev / len(g):.1f} {lab} a frame)")
    # per-voice slope of the active part
    xs = [r["snd_players"] for r in rows]; ys = [r["snd_active_us"] for r in rows]
    mx, my = mean(xs), mean(ys)
    den = sum((x - mx) ** 2 for x in xs)
    if den > 0:
        slope = sum((x - mx) * (y - my) for x, y in zip(xs, ys)) / den
        print(f"\nactive part against voices with a player: {slope:.2f} us a voice a frame (least squares), intercept {(my - slope * mx):.1f} us")
    print("\nFrame interval by physics tick (ms)\n| frames | count | mean | p50 | p95 | p99 |\n|---|---|---|---|---|---|")
    for l in phys_split(rows, "sound on"):
        print(l)
    if a.off:
        _, off = read(a.off)
        for l in phys_split(off, "sound off"):
            print(l)
        print(f"| sound off, all | {len(off)} | {mean([r['interval_us'] for r in off]) / 1000:.3f} | {pct([r['interval_us'] for r in off], .5) / 1000:.3f} | {pct([r['interval_us'] for r in off], .95) / 1000:.3f} | {pct([r['interval_us'] for r in off], .99) / 1000:.3f} |")

if __name__ == "__main__":
    main()

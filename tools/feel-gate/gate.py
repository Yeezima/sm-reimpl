# Test aid (player feel item 2, tools/feel-gate): the headless gate of the stop settle. Reads a --feel-trace CSV of a --strafe-stop-sweep run (and its .input.csv) and checks
# every stop against T1..T8 of the item's plan; reads old traces (without the stop settle's columns) by kinematics for the "before" column.
#   python -I gate.py <trace.csv> [--baseline <csv>] [--csv <per-stop.csv>] [--relaxed-blend s] [--report-only]
#   python -I gate.py --sprint-log <client.log> --expect none|flag [--reps n]      (T9: sprint edges of --feel-seq tactical / sprint-stop with --log-sprint-edges)
#   python -I gate.py --flips <trace.csv>                                           (T7 over a whole trace, e.g. --feel-seq moving)
# Godot world in the trace: Y up, horizontal (x, z); the simulation's columns (pred_*, vel_*) are Z up. Exit code 1 when a gated check fails.
import csv, sys, math, collections, argparse, re

MOVE = 0.002      # a boot / pelvis / hand moves on a frame when it travels more than this horizontally (m)
UP = 0.03         # a boot is up when its toe is more than this above the root (m); on the ground below it
LIFT_T2 = 0.02    # T2: no toe more than this up after the body settled (m)
FRAME = 1 / 60    # sampling tolerance (s)
BUDGET = 0.15     # the approved allowance after the stop blend (s)
GAP = 2           # moving frames with at most this many still frames between them are one move

def fnum(r, k):
    try: return float(r[k])
    except Exception: return float('nan')

def H(r, k): return (fnum(r, k + '_x'), fnum(r, k + '_z'))
def dist(a, b): return math.hypot(a[0] - b[0], a[1] - b[1])
def toe_up(r, side): return fnum(r, side + 't_y') - fnum(r, 'root_y')

def load(path):
    with open(path, newline='') as f: return list(csv.DictReader(f))

def load_inputs(path):
    try: rows = load(path)
    except OSError: return {}
    first = {}
    for r in rows:
        first.setdefault(r['leg'], r)
    return first

def legs_of(rows):
    legs = collections.OrderedDict()
    for i, r in enumerate(rows):
        if ':' not in r['leg']: continue
        n, ph = r['leg'].split(':', 1)
        if not n.isdigit(): continue
        legs.setdefault(int(n), []).append(i)
    return legs

def episodes(rows, idx, key):
    """Moving frames of a bone (horizontal travel > MOVE), grouped into moves (gaps of at most GAP frames)."""
    eps = []
    cur = None
    for i in idx[1:]:
        if dist(H(rows[i], key), H(rows[i - 1], key)) > MOVE:
            if cur is not None and i - cur[1] <= GAP + 1: cur[1] = i
            else:
                cur = [i, i]; eps.append(cur)
    return eps

def last_move(rows, lo, hi, key):
    last = None
    for i in range(lo + 1, hi + 1):
        if dist(H(rows[i], key), H(rows[i - 1], key)) > MOVE: last = i
    return last

SPEED = 0.12      # new counting basis (fourth rulings): a move is boot speed over this (m/s, 2 mm per 16.7 ms frame); frames over 2x the run's mean are skipped
REACH_T10 = 0.60  # T10: no ankle farther than this from the root (horizontally) after the release (m)
RESID_T10 = 20.0  # T10: no end residual over this (cm) outside the reach-clamp nudge

def frame_ok(rows, i, mean_dt):
    dt = fnum(rows[i], 't') - fnum(rows[i - 1], 't')
    return 0 < dt <= 2 * mean_dt, dt

def moved_new(rows, i, key, mean_dt):
    ok, dt = frame_ok(rows, i, mean_dt)
    return ok and dist(H(rows[i], key), H(rows[i - 1], key)) / dt > SPEED

def last_move_new(rows, lo, hi, key, mean_dt):
    last = None
    for i in range(lo + 1, hi + 1):
        if moved_new(rows, i, key, mean_dt): last = i
    return last

def flips(stances):
    """A stance key that changes and changes back within 3 frames."""
    n = 0
    i = 1
    while i < len(stances):
        if stances[i] != stances[i - 1]:
            a = stances[i - 1]
            for j in range(i + 1, min(i + 4, len(stances))):
                if stances[j] == a: n += 1; break
        i += 1
    return n

def analyse(path, relaxed_blend, baseline=None):
    rows = load(path)
    inputs = load_inputs(path + '.input.csv')
    has_new = 'stop_mode' in (rows[0] if rows else {})
    # A trace of the old settle (--old-transitions / --old-stop-settle) has the new columns but never a stop settle: count its settles from the old column (T6 printed 0 on old traces).
    new_settle = has_new and any(r['stop_mode'] == '1' for r in rows)
    dts = [fnum(rows[i], 't') - fnum(rows[i - 1], 't') for i in range(1, len(rows))]
    dts = [d for d in dts if 0 < d < 1]
    mean_dt = sum(dts) / len(dts) if dts else FRAME
    legs = legs_of(rows)
    stops = []
    t6 = 0
    t7 = 0
    for n, idx in legs.items():
        seg = lambda i: rows[i]['leg'].split(':', 1)[1]
        rel_i = next((i for i in idx if seg(i) == 'seg3'), None)
        if rel_i is None: continue
        seg3 = [i for i in idx if seg(i) == 'seg3']
        end = seg3[-1]
        rest = next((i for i in range(rel_i, end + 1) if math.hypot(fnum(rows[i], 'vel_x'), fnum(rows[i], 'vel_y')) < 0.01), None)
        if rest is None: continue
        st = rows[rel_i]['state'].split('/')[0]
        mode = 'aim' if st.startswith('aim') else 'ready' if 'ready' in st else 'relaxed'
        inp = inputs.get(f"{n}:seg2")
        direction = ('L' if float(inp['x']) < 0 else 'R') if inp else '?'
        blend = None
        if has_new:
            blend = next((fnum(rows[i], 'blend') for i in range(rel_i, end + 1) if rows[i]['stop_mode'] == '1'), None)
        if blend is None or not blend == blend:
            blend = {'relaxed': relaxed_blend, 'ready': 0.15, 'aim': 0.1}[mode]
        t_rel, t_rest = fnum(rows[rel_i], 't'), fnum(rows[rest], 't')
        span = list(range(rel_i, end + 1))
        planted = {s: toe_up(rows[rel_i], s) < UP for s in 'lr'}
        eps = {s: episodes(rows, span, s + 'a') for s in 'lr'}
        lm = [last_move(rows, rel_i, end, s + 'a') for s in 'lr']
        lm = [x for x in lm if x is not None]
        feet_last = max(lm) if lm else rel_i
        t1 = fnum(rows[feet_last], 't') - t_rest
        t1_ok = t1 <= blend + BUDGET + FRAME
        pel = last_move(rows, rest, end, 'pel'); hand = last_move(rows, rest, end, 'hand')
        body = max(x for x in (pel, hand, rest) if x is not None)
        t2_bad = 0
        for i in range(body + 1, end + 1):
            for s in 'lr':
                if dist(H(rows[i], s + 'a'), H(rows[i - 1], s + 'a')) > MOVE or toe_up(rows[i], s) > LIFT_T2: t2_bad += 1
        t2_ok = t2_bad == 0
        # The same on the new basis (speed per frame, long frames skipped).
        lmn = [last_move_new(rows, rel_i, end, s + 'a', mean_dt) for s in 'lr']
        lmn = [x for x in lmn if x is not None]
        feet_last_n = max(lmn) if lmn else rel_i
        t1n = fnum(rows[feet_last_n], 't') - t_rest
        t1n_ok = t1n <= blend + BUDGET + FRAME
        peln = last_move_new(rows, rest, end, 'pel', mean_dt); handn = last_move_new(rows, rest, end, 'hand', mean_dt)
        bodyn = max(x for x in (peln, handn, rest) if x is not None)
        t2n_bad = 0
        for i in range(bodyn + 1, end + 1):
            for s2 in 'lr':
                if moved_new(rows, i, s2 + 'a', mean_dt) or toe_up(rows[i], s2) > LIFT_T2: t2n_bad += 1
        t2n_ok = t2n_bad == 0
        # T10: no ankle farther than 0.60 m from the root once the body is at rest (the run's own stride at the release reaches 60 to 75 cm in the old build too).
        far = max(max(math.hypot(fnum(rows[i], s2 + 'a_x') - fnum(rows[i], 'root_x'), fnum(rows[i], s2 + 'a_z') - fnum(rows[i], 'root_z')) for s2 in 'lr') for i in range(rest, end + 1))
        # T3: the planted slide before the pin (or the step), and after the landing.
        slide = {}; after = {}; held = {}; creep_frame = {}; creep_lift = {}
        for s in 'lr':
            if has_new:
                pin = next((i for i in span if rows[i][s + '_state'] != '0'), None)
            else:
                pin = next((i for i in span if rows[i][s + '_phase'] == '1'), None)
            stop_at = pin if pin is not None else (eps[s][0][0] - 1 if eps[s] else end)
            sl = 0.0
            for i in range(rel_i + 1, stop_at + 1):
                if toe_up(rows[i], s) < UP and toe_up(rows[i - 1], s) < UP: sl += dist(H(rows[i], s + 'a'), H(rows[i - 1], s + 'a'))
            slide[s] = sl
            a = 0.0; h = 0.0; worst = 0.0; lifted = 0.0
            if has_new:
                land_up = None
                for i in span[1:]:
                    d = dist(H(rows[i], s + 'a'), H(rows[i - 1], s + 'a'))
                    if rows[i][s + '_state'] == '3' and rows[i - 1][s + '_state'] == '3':
                        a += d; worst = max(worst, d)
                        if land_up is None: land_up = toe_up(rows[i - 1], s)
                        lifted = max(lifted, toe_up(rows[i], s) - land_up)
                    else: land_up = None
                    if rows[i][s + '_state'] == '1' and rows[i - 1][s + '_state'] == '1': h += d
            after[s] = a; held[s] = h; creep_frame[s] = worst; creep_lift[s] = lifted
        # T3 (lead ruling 2026-11-30): before the pin at most 1.5 cm on the ground; after the landing a creep of at most 0.5 mm a frame, 1.5 cm in all, no lift (toe up at most 5 mm over its landing).
        t3_ok = (all(slide[s] <= 0.015 for s in 'lr' if planted[s]) and all(creep_frame[s] <= 0.0005 + 1e-6 for s in 'lr')
                 and all(after[s] <= 0.015 for s in 'lr') and all(creep_lift[s] <= 0.005 for s in 'lr'))
        # T4: one move per boot, no step in place, lift.
        lifts = {}; moves = {}; inplace = 0
        for s in 'lr':
            moves[s] = len(eps[s])
            lift = 0.0
            for e in eps[s]:
                base = toe_up(rows[max(e[0] - 1, rel_i)], s)
                peak = max(toe_up(rows[i], s) for i in range(e[0], e[1] + 1))
                travel = sum(dist(H(rows[i], s + 'a'), H(rows[i - 1], s + 'a')) for i in range(e[0], e[1] + 1))
                lift = max(lift, peak - base)
                if planted[s] and peak - base > 0.02 and travel < 0.04: inplace += 1
            lifts[s] = lift
        reach = max((fnum(rows[i], 'reach_early') for i in span), default=0.0) if has_new else float('nan')
        resid = max((fnum(rows[i], 'resid_max_cm') for i in span if rows[i]['stop_mode'] == '1' or rows[i - 1]['stop_mode'] == '1'), default=0.0) if has_new else float('nan')
        has_early = has_new and 'early_lands' in rows[rel_i]
        early = max((fnum(rows[i], 'early_lands') for i in span if rows[i]['stop_mode'] == '1'), default=0.0) if has_early else float('nan')
        corr = max((fnum(rows[i], 'correction_cm') for i in span if rows[i]['stop_mode'] == '1'), default=0.0) if has_early else float('nan')
        err_b = max((fnum(rows[i], 'pin_err_before_cm') for i in span), default=0.0) if has_early else float('nan')
        err_a = max((fnum(rows[i], 'pin_err_after_cm') for i in span), default=0.0) if has_early else float('nan')
        t4_ok = all(moves[s] <= 1 for s in 'lr') and inplace == 0 and all(lifts[s] <= 0.08 for s in 'lr') and (not has_new or (reach == 0 and resid <= 0.2 + 1e-9))
        # T5: a boot planted at the release does not move before the other has landed.
        t5_ok = True
        if planted['l'] != planted['r']:
            p, o = ('l', 'r') if planted['l'] else ('r', 'l')
            if eps[p] and eps[o] and eps[p][0][0] < eps[o][0][1]: t5_ok = False
            if eps[p] and not eps[o] and eps[p][0][0] <= rel_i + 1: t5_ok = False
        # First boot: the planted one, else the one that lands first.
        if planted['l'] != planted['r']: first = 'L' if planted['l'] else 'R'
        else:
            ends = {s: eps[s][0][1] for s in 'lr' if eps[s]}
            first = min(ends, key=ends.get).upper() if ends else '-'
        # Informational: brake slide (a boot on the ground between the release and rest), step lengths / times / lifts, the hips-relative time, the root offset at rest.
        brake = {}
        for s in 'lr':
            b = 0.0
            for i in range(rel_i + 1, rest + 1):
                if toe_up(rows[i], s) < UP and toe_up(rows[i - 1], s) < UP: b += dist(H(rows[i], s + 'a'), H(rows[i - 1], s + 'a'))
            brake[s] = b
        steps = []
        for s in 'lr':
            for e in eps[s]:
                travel = sum(dist(H(rows[i], s + 'a'), H(rows[i - 1], s + 'a')) for i in range(e[0], e[1] + 1))
                steps.append((s, travel, fnum(rows[e[1]], 't') - fnum(rows[e[0] - 1], 't'), fnum(rows[e[0]], 't') - t_rest))
        root_off = math.hypot(fnum(rows[end], 'root_x') - fnum(rows[end], 'pred_x'), fnum(rows[end], 'root_z') + fnum(rows[end], 'pred_y'))
        yaw = max(abs(fnum(rows[i], 'body_yaw') - fnum(rows[rel_i], 'body_yaw')) for i in span) * 180 / math.pi
        # The idle's own stance reaches past 60 cm in some poses (heavy bolter and rifle aim: 65 to 74 cm in the old build), so T10 counts an ankle over 60 cm only when it is also more than
        # 10 cm farther out than where the pose leaves it at the end of the stop (far_lit keeps the literal 60 cm reading for the report).
        end_far = max(math.hypot(fnum(rows[end], s2 + 'a_x') - fnum(rows[end], 'root_x'), fnum(rows[end], s2 + 'a_z') - fnum(rows[end], 'root_z')) for s2 in 'lr')
        far_lit = far > REACH_T10
        t10_ok = not (far > REACH_T10 and far > end_far + 0.10) and not (has_new and resid > RESID_T10 and not reach > 0)
        # Why a stop is over blend + 0.15 s on the new basis: drag (T10), reach-clamp nudge (a clamped held boot, a residual over 2 mm), hand-off pop (the last move is the pins' hand-off to the
        # pose and under 5 mm), else other.
        cause = ''
        if not t1n_ok:
            last_rows = rows[feet_last_n]
            # The settle's last frame; the hand-off is the pins' blend onto the pose right after it (within 0.15 s), a posture change is a stance switch near a move well after it.
            settle_end = max((i for i in span if has_new and rows[i]['stop_mode'] == '1'), default=None)
            t_last = fnum(last_rows, 't')
            in_handoff = settle_end is not None and fnum(rows[settle_end], 't') - FRAME <= t_last <= fnum(rows[settle_end], 't') + 0.15
            stance_change = any(rows[j]['stance'] != rows[j - 1]['stance'] for j in range(max(feet_last_n - 6, rel_i + 1), min(feet_last_n + 6, end) + 1))
            step = max(dist(H(rows[feet_last_n], s2 + 'a'), H(rows[feet_last_n - 1], s2 + 'a')) for s2 in 'lr')
            if not t10_ok: cause = 'drag'
            elif has_new and reach > 0 and resid > 0.2: cause = 'reach-clamp nudge'
            elif in_handoff and step < 0.005: cause = 'hand-off pop'
            elif settle_end is not None and t_last > fnum(rows[settle_end], 't') + 0.15 and stance_change: cause = 'posture change after the settle'
            elif settle_end is not None and t_last > fnum(rows[settle_end], 't') + 0.15 and step < 0.005: cause = 'pose tick after the settle'
            else: cause = 'other'
        stops.append(dict(leg=n, mode=mode, dir=direction, first=first, blend=blend, rest_ms=(t_rest - t_rel) * 1000,
                          t1n=t1n, t1n_ok=t1n_ok, t2n_bad=t2n_bad, t2n_ok=t2n_ok, far_cm=far * 100, far_lit=far_lit, t10_ok=t10_ok, cause=cause,
                          t1=t1, t1_ok=t1_ok, body_ms=(fnum(rows[body], 't') - t_rest) * 1000, feet_ms=(fnum(rows[feet_last], 't') - t_rest) * 1000,
                          feet_rel_ms=(fnum(rows[feet_last], 't') - t_rel) * 1000, t2_bad=t2_bad, t2_ok=t2_ok,
                          slide_l=slide['l'] * 100, slide_r=slide['r'] * 100, after_l=after['l'] * 100, after_r=after['r'] * 100, held_l=held['l'] * 100, held_r=held['r'] * 100, t3_ok=t3_ok,
                          moves_l=moves['l'], moves_r=moves['r'], lift_l=lifts['l'] * 100, lift_r=lifts['r'] * 100, inplace=inplace, reach=reach, resid=resid, t4_ok=t4_ok, t5_ok=t5_ok,
                          planted=('L' if planted['l'] else '') + ('R' if planted['r'] else ''), brake_l=brake['l'] * 100, brake_r=brake['r'] * 100,
                          steps=';'.join(f"{s}{tr*100:.0f}cm/{du*1000:.0f}ms@{at*1000:+.0f}" for s, tr, du, at in steps), root_cm=root_off * 100, yaw_deg=yaw,
                          creep_l=creep_frame['l'] * 1000 if has_new else float('nan'), creep_r=creep_frame['r'] * 1000 if has_new else float('nan'),
                          early=early, correction_cm=corr, pin_err_before_cm=err_b, pin_err_after_cm=err_a))
        # T6: stop settles begun while the stick is held (segments 0 to 2).
        for i in idx[1:]:
            ph = seg(i)
            if ph not in ('seg0', 'seg1', 'seg2'): continue
            if new_settle:
                if rows[i]['stop_mode'] == '1' and rows[i - 1]['stop_mode'] != '1': t6 += 1
            else:
                if rows[i]['settle'] == '1' and (rows[i - 1]['settle'] != '1' or fnum(rows[i], 'clock') < fnum(rows[i - 1], 'clock')):
                    s0 = inputs.get(f"{n}:seg0")
                    if ph == 'seg0' and s0 and fnum(rows[i], 't') - float(s0['t']) < 0.3: continue   # the run start's own pins
                    t6 += 1
        # T7: one-frame stance flips inside the leg's segments.
        t7 += flips([rows[i]['stance'] for i in idx if seg(i).startswith('seg')])
    t8 = None
    if baseline:
        t8 = sim_compare(rows, inputs, load(baseline), load_inputs(baseline + '.input.csv'))
    return stops, t6, t7, t8, has_new

def sim_rows(rows, inputs):
    out = collections.defaultdict(dict)
    for r in rows:
        if ':' not in r['leg']: continue
        n, ph = r['leg'].split(':', 1)
        if not ph.startswith('seg'): continue
        s0 = inputs.get(f"{n}:seg0")
        if not s0: continue
        off = int(r['tick']) - int(s0['tick'])
        if off in out[n]: continue
        out[n][off] = r
    return out

def sim_compare(rows, inputs, brows, binputs):
    """T8: per leg, the predicted velocities of segments 0 to 3. A frame draws only some ticks and each run skips different ones (more when the machine is loaded), so ticks are not
    compared one by one: every velocity this run shows must be one the baseline shows in this leg or in any leg (the simulation's 30 Hz lattice: a changed acceleration, top speed or stop
    shows values the baseline never has). A leg whose input segments differ in length is skipped (the input itself differs). The diff of src/SmSim and src/SmServer backs it."""
    a, b = sim_rows(rows, inputs), sim_rows(brows, binputs)
    lattice = {(r['vel_x'], r['vel_y']) for d in b.values() for r in d.values()}
    compared = mismatched = 0
    examples = []
    def segticks(inputs, n):
        s0 = inputs.get(f"{n}:seg0")
        return tuple(int(inputs[f"{n}:seg{k}"]['tick']) - int(s0['tick']) if f"{n}:seg{k}" in inputs else None for k in range(4)) if s0 else None
    def seq(d):
        out = []
        for o in sorted(d):
            v = (d[o]['vel_x'], d[o]['vel_y'])
            if not out or out[-1] != v: out.append(v)
        return out
    def sub(x, y):
        it = iter(y)
        return all(any(v == w for w in it) for v in x)
    for n in a:
        if n not in b: continue
        if segticks(inputs, n) != segticks(binputs, n):
            examples.append((n, 'input differs', segticks(inputs, n), segticks(binputs, n)))
            continue
        A, B = seq(a[n]), seq(b[n])
        compared += 1
        unknown = [v for v in A if v not in set(B) and v not in lattice]
        if unknown:
            mismatched += 1
            if len(examples) < 6: examples.append((n, 'velocities not in the baseline', unknown[:12], len(A)))
    return compared, mismatched, examples

def med(v):
    v = sorted(x for x in v if x == x)
    return v[len(v) // 2] if v else float('nan')

def summary(stops, t6, t7, t8, has_new, gated):
    fails = []
    print(f"stops {len(stops)}, trace with stop settle columns: {has_new}")
    buckets = collections.Counter((s['mode'], s['dir'], s['first']) for s in stops)
    print("buckets (mode, last strafe, first boot): " + ", ".join(f"{k[0]}/{k[1]}/{k[2]} {v}" for k, v in sorted(buckets.items())))
    for mode in ('relaxed', 'ready', 'aim'):
        ss = [s for s in stops if s['mode'] == mode]
        if not ss: continue
        def cnt(k): return sum(1 for s in ss if not s[k])
        print(f"{mode:7s} n={len(ss)} blend {med([s['blend'] for s in ss]):.3f}: rest {med([s['rest_ms'] for s in ss]):.0f} ms after release; feet settled after rest median {med([s['feet_ms'] for s in ss]):.0f} max {max(s['feet_ms'] for s in ss):.0f} ms "
              f"(after release max {max(s['feet_rel_ms'] for s in ss):.0f}); body (pelvis/hand) median {med([s['body_ms'] for s in ss]):.0f} ms")
        print(f"        T1 fail {cnt('t1_ok')}, T2 fail {cnt('t2_ok')} (frames {sum(s['t2_bad'] for s in ss)}), T3 fail {cnt('t3_ok')}, T4 fail {cnt('t4_ok')}, T5 fail {cnt('t5_ok')}  [old basis: 2 mm a frame]")
        causes = collections.Counter(s['cause'] for s in ss if s['cause'])
        print(f"        new basis (speed > {SPEED} m/s, frames over 2x the mean skipped): T1 fail {cnt('t1n_ok')}, T2 fail {cnt('t2n_ok')} (frames {sum(s['t2n_bad'] for s in ss)}); feet settled after rest median {med([s['t1n'] * 1000 for s in ss]):.0f} ms; "
              f"T10 fail {cnt('t10_ok')} (farthest ankle {max(s['far_cm'] for s in ss):.0f} cm; literal over 60 cm: {sum(1 for s in ss if s['far_lit'])}); over blend + 0.15 s by cause: " + (", ".join(f"{k} {v}" for k, v in sorted(causes.items())) or "none"))
        print(f"        planted slide before pin max {max(max(s['slide_l'], s['slide_r']) for s in ss):.1f} cm; after landing max {max(max(s['after_l'], s['after_r']) for s in ss):.2f} cm; held max {max(max(s['held_l'], s['held_r']) for s in ss):.2f} cm; "
              f"brake slide max {max(max(s['brake_l'], s['brake_r']) for s in ss):.1f} cm")
        print(f"        after-landing creep max {max(max(s['creep_l'], s['creep_r']) for s in ss):.2f} mm/frame; early landings {sum(1 for s in ss if s['early'] > 0)}, corrections {sum(1 for s in ss if s['correction_cm'] > 0)} "
              f"(max {max(s['correction_cm'] for s in ss):.1f} cm); held-pin error per frame without / with the late pass max {max(s['pin_err_before_cm'] for s in ss):.2f} / {max(s['pin_err_after_cm'] for s in ss):.2f} cm")
        print(f"        moves per boot max {max(max(s['moves_l'], s['moves_r']) for s in ss)}, steps in place {sum(s['inplace'] for s in ss)}, lift max {max(max(s['lift_l'], s['lift_r']) for s in ss):.1f} cm, "
              f"reach_early max {max(s['reach'] for s in ss)}, resid max {max(s['resid'] for s in ss)} cm, root offset at end max {max(s['root_cm'] for s in ss):.1f} cm, body yaw change max {max(s['yaw_deg'] for s in ss):.1f} deg")
        if gated:
            strict_t2 = mode != 'aim'
            for k in ('t1_ok', 't3_ok', 't4_ok', 't5_ok', 't10_ok') + (('t2_ok',) if strict_t2 else ()):
                if cnt(k): fails.append(f"{mode} {k[:2].upper()} {cnt(k)}")
    print(f"T6 stop settles begun with the stick held (segments 0-2): {t6}")
    print(f"T7 one-frame stance flips inside the legs: {t7}")
    if gated and t6: fails.append(f"T6 {t6}")
    if gated and t7: fails.append(f"T7 {t7}")
    if t8 is not None:
        c, m, ex = t8
        print(f"T8 sim velocities against the baseline: {c} legs compared, {m} differ" + "".join(f"\n   leg {e[0]} +{e[1]}: {e[2]} vs {e[3]}" for e in ex))
        if m or c == 0: fails.append(f"T8 {m}/{c}")
    if gated and any(s['yaw_deg'] > 0.05 for s in stops): fails.append("T8 body yaw")
    print("GATE: " + ("PASS" if not fails else "FAIL " + "; ".join(fails)) + ("" if gated else " (report only)"))
    return not fails

def sprint_log(path, expect, reps):
    begins = flag = done = 0
    for line in open(path, encoding='utf-8', errors='replace'):
        if 'stop begins' in line:
            begins += 1
            if "the simulation's stop" in line: flag += 1
        if 'stop ended: Done' in line: done += 1
    print(f"sprint edges: {begins} stop begins ({flag} with the simulation's stop), {done} ended Done")
    ok = begins == 0 if expect == 'none' else (begins == reps and flag == reps and done == reps)
    print("T9: " + ("PASS" if ok else "FAIL"))
    return ok

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('trace', nargs='?')
    ap.add_argument('--baseline')
    ap.add_argument('--csv')
    ap.add_argument('--relaxed-blend', type=float, default=0.333)
    ap.add_argument('--report-only', action='store_true')
    ap.add_argument('--sprint-log')
    ap.add_argument('--expect', choices=['none', 'flag'])
    ap.add_argument('--reps', type=int, default=5)
    ap.add_argument('--flips')
    a = ap.parse_args()
    if a.sprint_log: sys.exit(0 if sprint_log(a.sprint_log, a.expect, a.reps) else 1)
    if a.flips:
        rows = load(a.flips)
        n = flips([r['stance'] for r in rows])
        print(f"T7 one-frame stance flips over the trace: {n}")
        sys.exit(0 if n == 0 or a.report_only else 1)
    stops, t6, t7, t8, has_new = analyse(a.trace, a.relaxed_blend, a.baseline)
    if a.csv:
        with open(a.csv, 'w', newline='') as f:
            w = csv.DictWriter(f, fieldnames=list(stops[0].keys()) if stops else ['leg'])
            w.writeheader()
            for s in stops: w.writerow(s)
    ok = summary(stops, t6, t7, t8, has_new, gated=not a.report_only)
    sys.exit(0 if ok or a.report_only else 1)

if __name__ == '__main__':
    main()

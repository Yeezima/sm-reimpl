# Test aid (player feel item 2, tools/feel-gate): the headless gate of the stop settle. Reads a --feel-trace CSV of a --strafe-stop-sweep run (and its .input.csv) and checks
# every stop against T1..T8 of the item's plan; reads old traces (without the stop settle's columns) by kinematics for the "before" column.
#   python -I gate.py <trace.csv> [--baseline <csv>] [--csv <per-stop.csv>] [--relaxed-blend s] [--report-only]
#   python -I gate.py --sprint-log <client.log> --expect none|flag [--reps n]      (T9: sprint edges of --feel-seq tactical / sprint-stop with --log-sprint-edges)
#   python -I gate.py --flips <trace.csv>                                           (T7 over a whole trace, e.g. --feel-seq moving)
#   python -I gate.py --remote <trace.csv>                                          (T11 over a --feel-trace-remote trace of a sweeping marine: the remote stop-go)
#   python -I gate.py --legs <trace.csv> [--leg-baseline <json>] [--legs-csv <per-window.csv>]   (T12-T14, batch strafe-legs-1206: leg-to-leg distance, knee hinge, knee direction per window)
# Review B1 / I1 / I2 (2026-12-01): T6 counts only settles begun on a frame whose input holds the stick (the --strafe-stop-legs extra legs let go on purpose in seg1); T11: a released settle's
# slide ends within the release time and no settle stays on while the body moves on; the legs are told apart by their input (strafe, stop-go: the stick let go in seg1, forward: seg2 forward);
# per kind the drawn root's largest offset from the prediction during a settle and the prediction-correction releases (0 spurious ones in forward runs); T8 compares the predicted velocity and
# the position relative to the leg's start tick by tick (ticks both runs drew).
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
RELEASE_T11 = 0.15 + 3 * FRAME   # T11: a released settle's slide (FootPinRules.StopReleaseSeconds) lasts at most this (s)
MOVING_T11 = 0.25 # T11: a settle stays on at most this long while the body moves on (speed over 1 m/s and not braking; the brake itself takes about 0.17 s) (s)
T8_TOL = 0.002    # T8: velocity (m/s) and relative position (m) tolerance per tick (the trace prints 3 / 4 decimals)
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

def speed(r): return math.hypot(fnum(r, 'vel_x'), fnum(r, 'vel_y'))

def t11_runs(rows, idx):
    """T11: the longest released slide and the longest settle that stays on while the body moves on (s)."""
    has_rel = 'released' in (rows[0] if rows else {})
    longest_rel = longest_mov = 0.0
    rel_start = mov_start = None
    for k, i in enumerate(idx):
        r = rows[i]
        on = r['stop_mode'] == '1'
        rel = on and has_rel and r['released'] == '1'
        prev = rows[idx[k - 1]] if k else r
        moving = on and speed(r) > 1.0 and speed(r) >= speed(prev) - 0.05
        t = fnum(r, 't')
        if rel:
            if rel_start is None: rel_start = t
            longest_rel = max(longest_rel, t - rel_start)
        else: rel_start = None
        if moving:
            if mov_start is None: mov_start = t
            longest_mov = max(longest_mov, t - mov_start)
        else: mov_start = None
    return longest_rel, longest_mov

def kind_of(inputs, n):
    s1, s2 = inputs.get(f"{n}:seg1"), inputs.get(f"{n}:seg2")
    if s1 and float(s1['x']) == 0 and float(s1['y']) == 0: return 'stopgo'
    if s2 and float(s2['x']) == 0 and float(s2['y']) > 0: return 'forward'
    return 'strafe'

def stick_held(inputs, n, ph):
    r = inputs.get(f"{n}:{ph}")
    return r is None or float(r['x']) != 0 or float(r['y']) != 0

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
        direction = ('F' if float(inp['x']) == 0 else 'L' if float(inp['x']) < 0 else 'R') if inp else '?'
        kind = kind_of(inputs, n)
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
                    fdt = fnum(rows[i], 't') - fnum(rows[i - 1], 't')
                    if rows[i][s + '_state'] == '3' and rows[i - 1][s + '_state'] == '3':
                        # re-review M-a: the creep is by the frame's time (0.03 m/s), so compare it as a speed in 60 fps frames: a long frame creeps more, not faster
                        a += d; worst = max(worst, d / fdt * FRAME if fdt > 0 else d)
                        if land_up is None: land_up = toe_up(rows[i - 1], s)
                        lifted = max(lifted, toe_up(rows[i], s) - land_up)
                    else: land_up = None
                    if rows[i][s + '_state'] == '1' and rows[i - 1][s + '_state'] == '1': h += d
            after[s] = a; held[s] = h; creep_frame[s] = worst; creep_lift[s] = lifted
        # The trace prints positions to 0.1 mm (F4), so a creep at the 0.5 mm limit can read up to about 0.1 mm over or under it on a frame; the 1e-6 tolerance below is kept as ruled,
        # and a stop that fails T3 by that rounding alone shows as a creep of 0.5 to 0.6 mm per 60 fps frame.
        # T3 (lead ruling 2026-11-30): before the pin at most 1.5 cm on the ground; after the landing a creep of at most 0.5 mm a 60 fps frame (0.03 m/s, re-review M-a), 1.5 cm in all, no lift (toe up at most 5 mm over its landing).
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
        # T11 over the whole leg (the stop-go legs' re-press in seg2 included); I1: the drawn root's offset from the prediction while a settle runs, and the correction releases.
        rel_s, mov_s = t11_runs(rows, idx) if has_new else (0.0, 0.0)
        t11_ok = not has_new or (rel_s <= RELEASE_T11 and mov_s <= MOVING_T11)
        settle_rows = [i for i in idx if has_new and rows[i]['stop_mode'] == '1']
        # minor 5: a stop-go leg owes a release only when its settle is still holding (on, not released or in the end's hand-off) on the frame before the re-press; a settle that ended in the gap
        # (the aim stops after a 0.35 s gap) or is already blending onto the pose has nothing to release
        s2 = next((i for i in idx if rows[i]['leg'].endswith(':seg2')), None)   # the re-press frame releases at once, so the frame before it is read
        owes = has_new and kind == 'stopgo' and s2 is not None and rows[s2 - 1]['stop_mode'] == '1' and rows[s2 - 1].get('released', '0') == '0'
        # the settle let go on the re-press: by the rule's release, or by the end's hand-off on the same frame (both landed at rest; the viewer then refuses the rule's release, which is right)
        let_go = owes and any(rows[i].get('released') == '1' for i in idx if rows[i]['leg'].endswith(':seg2'))
        root_lead = max((math.hypot(fnum(rows[i], 'pred_x') - fnum(rows[i], 'shown_x'), fnum(rows[i], 'pred_y') - fnum(rows[i], 'shown_y')) for i in settle_rows), default=0.0)
        has_rc = has_new and 'corr_releases' in rows[idx[0]]
        corr_rel = (fnum(rows[idx[-1]], 'corr_releases') - fnum(rows[idx[0]], 'corr_releases')) if has_rc else float('nan')
        releases = (fnum(rows[idx[-1]], 'releases') - fnum(rows[idx[0]], 'releases')) if has_rc else float('nan')
        stops.append(dict(leg=n, mode=mode, kind=kind, dir=direction, first=first, blend=blend, rest_ms=(t_rest - t_rel) * 1000,
                          t11_ok=t11_ok, settled=bool(settle_rows), owes_release=owes, let_go=let_go, release_slide_ms=rel_s * 1000, moving_settle_ms=mov_s * 1000, root_lead_cm=root_lead * 100, corr_releases=corr_rel, releases=releases,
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
            if not stick_held(inputs, n, ph): continue   # the stop-go legs let go in seg1 on purpose: a settle there is right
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
    """T8 (review I2): per leg and per tick both runs drew (offset from the leg's seg0 tick), the predicted velocity and the predicted position relative to the leg's first common tick must be
    equal within T8_TOL. A leg whose input segments differ in length is skipped (the input itself differs). Returns legs compared, legs that differ, examples, ticks compared."""
    a, b = sim_rows(rows, inputs), sim_rows(brows, binputs)
    compared = mismatched = ticks = 0
    examples = []
    def segticks(inputs, n):
        s0 = inputs.get(f"{n}:seg0")
        return tuple(int(inputs[f"{n}:seg{k}"]['tick']) - int(s0['tick']) if f"{n}:seg{k}" in inputs else None for k in range(4)) if s0 else None
    for n in a:
        if n not in b: continue
        if segticks(inputs, n) != segticks(binputs, n):
            examples.append((n, 'input differs', segticks(inputs, n), segticks(binputs, n)))
            continue
        common = sorted(set(a[n]) & set(b[n]))
        if not common: continue
        o0 = common[0]
        A0, B0 = a[n][o0], b[n][o0]
        bad = []
        for o in common:
            ra, rb = a[n][o], b[n][o]
            dv = max(abs(fnum(ra, 'vel_x') - fnum(rb, 'vel_x')), abs(fnum(ra, 'vel_y') - fnum(rb, 'vel_y')))
            dp = max(abs((fnum(ra, 'pred_x') - fnum(A0, 'pred_x')) - (fnum(rb, 'pred_x') - fnum(B0, 'pred_x'))),
                     abs((fnum(ra, 'pred_y') - fnum(A0, 'pred_y')) - (fnum(rb, 'pred_y') - fnum(B0, 'pred_y'))))
            ticks += 1
            if not (dv <= T8_TOL and dp <= T8_TOL): bad.append((o, round(dv, 4), round(dp, 4)))
        compared += 1
        if bad:
            mismatched += 1
            if len(examples) < 6: examples.append((n, 'ticks differ (tick offset, dv, dp)', bad[:6], len(common)))
    return compared, mismatched, examples, ticks

def remote(path):
    """T11 over a --feel-trace-remote trace (the observer's own legs mean nothing for the remote marine, so the whole trace is one span), with the settles begun and released."""
    rows = load(path)
    if not rows or 'stop_mode' not in rows[0]:
        print("remote: no stop settle columns"); return False
    idx = list(range(len(rows)))
    rel_s, mov_s = t11_runs(rows, idx)
    begun = sum(1 for i in idx[1:] if rows[i]['stop_mode'] == '1' and rows[i - 1]['stop_mode'] != '1')
    has_rc = 'releases' in rows[0]
    rels = int(fnum(rows[-1], 'releases') - fnum(rows[0], 'releases')) if has_rc else -1
    # the farthest ankle from the root during a released slide (the drag of B1 held it at the reach clamp)
    far = max((max(math.hypot(fnum(rows[i], s + 'a_x') - fnum(rows[i], 'root_x'), fnum(rows[i], s + 'a_z') - fnum(rows[i], 'root_z')) for s in 'lr')
               for i in idx if has_rc and rows[i].get('released') == '1'), default=0.0)
    slides = []
    start = None
    for i in idx:
        on = rows[i]['stop_mode'] == '1' and rows[i].get('released') == '1'
        if on and start is None: start = fnum(rows[i], 't')
        if not on and start is not None: slides.append(fnum(rows[i - 1], 't') - start); start = None
    print(f"remote: frames {len(rows)}, settles begun {begun}, releases {rels}, released slides {len(slides)} (median {med([x * 1000 for x in slides]):.0f} ms, longest {rel_s * 1000:.0f} ms), "
          f"longest settle on while moving {mov_s * 1000:.0f} ms, farthest ankle in a slide {far * 100:.0f} cm")
    ok = rel_s <= RELEASE_T11 and mov_s <= MOVING_T11 and begun > 0 and rels > 0   # re-review M-b: at least one settle and one release
    print("T11 (remote): " + ("PASS" if ok else "FAIL") + ("" if begun > 0 and rels > 0 else " (no settle or no release in the trace)"))
    return ok

# Batch strafe-legs-1206: the leg checks. The baseline is what the original clips themselves reach (smtool graph-dump --legs, the "strafe set": the 8-way walk / run / walk-on-the-spot
# loops, the aim walks and the standing idles of the marine MP rig; measured on the install 2026-12-06). Override with --leg-baseline <json> (that command's --json output).
LEG_BASELINE = dict(min_leg_distance=0.130, max_hinge_degrees=12.6, min_knee_forward_degrees=-52.0, max_knee_forward_degrees=74.0, min_lateral_separation=-0.757)
DIST_TOL = 0.01    # T12: a frame whose leg-to-leg distance is more than this under the clips' minimum counts (m)
HINGE_TOL = 5.0    # T13: a bent knee more than this over the clips' largest hinge deviation counts (degrees); over 90 is a reversed knee
KFWD_TOL = 10.0    # T14: a bent knee's direction more than this outside the clips' range counts (degrees)
BENT = 10.0        # T13 / T14 look at knees flexed at least this much (degrees)
START_S = 0.8      # a strafe start: the first 0.8 s of seg0; a reversal: the first 0.5 s of seg1 / seg2; a stop: seg3
REV_S = 0.5

def leg_window(rows, i, seg_start):
    """The window class of a frame: start, reversal, steady, stop, or other (home walk, rest)."""
    leg = rows[i]['leg']
    if ':' not in leg: return 'other'
    ph = leg.split(':', 1)[1]
    if ph == 'seg3': return 'stop'
    if ph not in ('seg0', 'seg1', 'seg2'): return 'other'
    dt = fnum(rows[i], 't') - seg_start.get(leg, fnum(rows[i], 't'))
    if ph == 'seg0': return 'start' if dt <= START_S else 'steady'
    return 'reversal' if dt <= REV_S else 'steady'

def legs_check(path, baseline_path=None, out_csv=None, report_only=False):
    rows = load(path)
    if not rows or 'legdist_cm' not in rows[0]:
        print("legs: the trace has no leg columns (a build before strafe-legs-1206)"); return False
    b = dict(LEG_BASELINE)
    if baseline_path:
        import json
        with open(baseline_path) as f: j = json.load(f).get('strafe_set', {})
        for k in b:
            if j.get(k) is not None: b[k] = j[k]
    floor = (b['min_leg_distance'] - DIST_TOL) * 100
    hinge_max = b['max_hinge_degrees'] + HINGE_TOL
    kmin, kmax = b['min_knee_forward_degrees'] - KFWD_TOL, b['max_knee_forward_degrees'] + KFWD_TOL
    seg_start = {}
    for r in rows: seg_start.setdefault(r['leg'], fnum(r, 't'))
    # the posture of each leg number, from its seg3 (as the stop gate) or seg0
    mode_of = {}
    for r in rows:
        if ':' not in r['leg']: continue
        n, ph = r['leg'].split(':', 1)
        if ph in ('seg0', 'seg3') and (n not in mode_of or ph == 'seg3'):
            st = r['state'].split('/')[0]
            mode_of[n] = 'aim' if st.startswith('aim') else 'ready' if 'ready' in st else 'relaxed'
    W = collections.OrderedDict()
    def bucket(k): return W.setdefault(k, dict(frames=0, t12=0, t13=0, rev=0, t14=0, cross=0, min_dist=float('inf'), min_sep=float('inf'), max_hinge=0.0, kfwd_lo=float('inf'), kfwd_hi=float('-inf'),
                                             eps12=0, eps13=0, legs12=set(), legs13=set(), hinge_acts=0, apart_acts=0))
    prev_bad = {}
    prev_acts = None
    for i, r in enumerate(rows):
        win = leg_window(rows, i, seg_start)
        n = r['leg'].split(':', 1)[0] if ':' in r['leg'] else '-'
        mode = mode_of.get(n, '-')
        for key in ((win, mode), (win, 'all')):
            w = bucket(key)
            w['frames'] += 1
        d = fnum(r, 'legdist_cm'); sep = fnum(r, 'sep_cm')
        acts = (fnum(r, 'hinge_acts'), fnum(r, 'apart_acts'))
        da = (0.0, 0.0) if prev_acts is None else (max(0.0, acts[0] - prev_acts[0]), max(0.0, acts[1] - prev_acts[1]))
        prev_acts = acts
        bad12 = d == d and d < floor
        bad13 = rev = bad14 = False
        hmax = 0.0
        for side in 'lr':
            fl, hg, kf = fnum(r, side + '_flex'), fnum(r, side + '_hinge'), fnum(r, side + '_kfwd')
            if not (fl == fl and fl >= BENT): continue
            if hg == hg:
                hmax = max(hmax, hg)
                if hg > hinge_max: bad13 = True
                if hg > 90: rev = True
            if kf == kf and not (kmin <= kf <= kmax): bad14 = True
        for key in ((win, mode), (win, 'all')):
            w = W[key]
            if bad12: w['t12'] += 1; w['legs12'].add(n)
            if bad13: w['t13'] += 1; w['legs13'].add(n)
            if rev: w['rev'] += 1
            if bad14: w['t14'] += 1
            if sep == sep and sep < 0: w['cross'] += 1
            if d == d: w['min_dist'] = min(w['min_dist'], d)
            if sep == sep: w['min_sep'] = min(w['min_sep'], sep)
            w['max_hinge'] = max(w['max_hinge'], hmax)
            for side in 'lr':
                kf, fl = fnum(r, side + '_kfwd'), fnum(r, side + '_flex')
                if kf == kf and fl == fl and fl >= BENT: w['kfwd_lo'] = min(w['kfwd_lo'], kf); w['kfwd_hi'] = max(w['kfwd_hi'], kf)
            w['hinge_acts'] += da[0]; w['apart_acts'] += da[1]
            if bad12 and not prev_bad.get((key, 12)): w['eps12'] += 1
            if bad13 and not prev_bad.get((key, 13)): w['eps13'] += 1
            prev_bad[(key, 12)] = bad12; prev_bad[(key, 13)] = bad13
    print(f"legs: {len(rows)} frames; baseline (the clips' own): leg distance min {b['min_leg_distance'] * 100:.1f} cm, hinge deviation max {b['max_hinge_degrees']:.1f} deg, knee direction "
          f"{b['min_knee_forward_degrees']:.0f}..{b['max_knee_forward_degrees']:.0f} deg, lateral separation min {b['min_lateral_separation'] * 100:.1f} cm (the clips cross: informational)")
    print(f"      faults: T12 leg distance under {floor:.1f} cm; T13 bent knee (flex >= {BENT:.0f}) off the hinge over {hinge_max:.1f} deg (reversed: over 90); T14 knee direction outside {kmin:.0f}..{kmax:.0f} deg")
    fails = []
    out = []
    for (win, mode), w in W.items():
        if not w['frames']: continue
        md = w['min_dist'] if w['min_dist'] != float('inf') else float('nan')
        ms = w['min_sep'] if w['min_sep'] != float('inf') else float('nan')
        lo = w['kfwd_lo'] if w['kfwd_lo'] != float('inf') else float('nan'); hi = w['kfwd_hi'] if w['kfwd_hi'] != float('-inf') else float('nan')
        line = (f"{win:8s} {mode:7s} frames {w['frames']:6d}: T12 {w['t12']:4d} frames / {w['eps12']:3d} episodes / {len(w['legs12']):3d} legs (min dist {md:5.1f} cm); "
                f"T13 {w['t13']:4d} / {w['eps13']:3d} / {len(w['legs13']):3d} (reversed {w['rev']}, max hinge {w['max_hinge']:5.1f}); T14 {w['t14']:4d} (knee dir {lo:4.0f}..{hi:4.0f}); "
                f"crossed {w['cross']:4d} (min sep {ms:6.1f} cm); rule acts hinge {w['hinge_acts']:.0f} apart {w['apart_acts']:.0f}")
        print(line)
        out.append(dict(window=win, mode=mode, frames=w['frames'], t12=w['t12'], t12_eps=w['eps12'], t12_legs=len(w['legs12']), min_dist_cm=md, t13=w['t13'], t13_eps=w['eps13'],
                        t13_legs=len(w['legs13']), reversed=w['rev'], max_hinge=w['max_hinge'], t14=w['t14'], kfwd_lo=lo, kfwd_hi=hi, crossed=w['cross'], min_sep_cm=ms,
                        hinge_acts=w['hinge_acts'], apart_acts=w['apart_acts']))
        if mode == 'all' and win in ('start', 'stop'):
            if w['t12']: fails.append(f"T12 {win} {w['t12']}")
            if w['t13']: fails.append(f"T13 {win} {w['t13']}")
    if out_csv and out:
        with open(out_csv, 'w', newline='') as f:
            wr = csv.DictWriter(f, fieldnames=list(out[0].keys())); wr.writeheader()
            for o in out: wr.writerow(o)
    print("LEGS GATE (strafe starts and stops, T12 + T13): " + ("PASS" if not fails else "FAIL " + "; ".join(fails)) + (" (report only)" if report_only else ""))
    return not fails

def med(v):
    v = sorted(x for x in v if x == x)
    return v[len(v) // 2] if v else float('nan')

def summary(stops, t6, t7, t8, has_new, gated):
    fails = []
    print(f"stops {len(stops)}, trace with stop settle columns: {has_new}")
    buckets = collections.Counter((s['mode'], s['dir'], s['first']) for s in stops)
    print("buckets (mode, last strafe, first boot): " + ", ".join(f"{k[0]}/{k[1]}/{k[2]} {v}" for k, v in sorted(buckets.items())))
    kinds = collections.Counter((s['mode'], s['kind']) for s in stops)
    print("kinds (mode, leg kind): " + ", ".join(f"{k[0]}/{k[1]} {v}" for k, v in sorted(kinds.items())))
    for kind in ('strafe', 'stopgo', 'forward'):
        kk = [s for s in stops if s['kind'] == kind]
        if not kk or not has_new: continue
        t11f = sum(1 for s in kk if not s['t11_ok'])
        # re-review M-b / minor 5: per leg, T11 means nothing without a settle, and every stop-go leg exists to release one
        no_settle = sum(1 for s in kk if not s['settled'])
        owing = sum(1 for s in kk if s['owes_release'])
        no_release = sum(1 for s in kk if s['owes_release'] and not s['let_go'] and s['releases'] == s['releases'] and not s['releases'] > 0)
        print(f"T11 {kind:7s} legs without a settle {no_settle}" + (f", stop-go legs whose settle still held at the re-press {owing}, of them not let go on the re-press {no_release} (by the rule's release or the end's hand-off on that frame; the other legs' settles ended in the gap or were already handing off)" if kind == 'stopgo' else ""))
        if gated and no_settle: fails.append(f"T11 {kind} legs without a settle {no_settle}")
        if gated and no_release: fails.append(f"T11 stopgo legs without a release {no_release}")
        print(f"T11 {kind:7s} n={len(kk)}: fail {t11f}; released slide longest {max(s['release_slide_ms'] for s in kk):.0f} ms (limit {RELEASE_T11 * 1000:.0f}), settle on while moving longest "
              f"{max(s['moving_settle_ms'] for s in kk):.0f} ms (limit {MOVING_T11 * 1000:.0f}); releases {sum(s['releases'] for s in kk if s['releases'] == s['releases']):.0f}, prediction-correction releases "
              f"{sum(s['corr_releases'] for s in kk if s['corr_releases'] == s['corr_releases']):.0f}; drawn root off the prediction during a settle median {med([s['root_lead_cm'] for s in kk]):.1f} max {max(s['root_lead_cm'] for s in kk):.1f} cm")
        if gated and t11f: fails.append(f"T11 {kind} {t11f}")
        if gated and kind == 'forward' and any(s['corr_releases'] > 0 for s in kk): fails.append("I1 forward correction releases")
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
        print(f"        after-landing creep max {max(max(s['creep_l'], s['creep_r']) for s in ss):.2f} mm per 60 fps frame; early landings {sum(1 for s in ss if s['early'] > 0)}, corrections {sum(1 for s in ss if s['correction_cm'] > 0)} "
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
        c, m, ex, ticks = t8
        print(f"T8 sim per tick against the baseline (velocity and position from the leg's start, tolerance {T8_TOL}): {c} legs compared ({ticks} ticks), {m} differ" + "".join(f"\n   leg {e[0]} {e[1]}: {e[2]} vs {e[3]}" for e in ex))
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
    ap.add_argument('--remote')
    ap.add_argument('--legs')
    ap.add_argument('--leg-baseline')
    ap.add_argument('--legs-csv')
    a = ap.parse_args()
    if a.legs: sys.exit(0 if legs_check(a.legs, a.leg_baseline, a.legs_csv, a.report_only) or a.report_only else 1)
    if a.remote: sys.exit(0 if remote(a.remote) or a.report_only else 1)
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

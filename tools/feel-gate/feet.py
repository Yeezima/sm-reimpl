# Test aid (player feel item 2, tools/feel-gate): per strafe-stop leg, per foot: the planted slide before its pin, the pin, the scripted step (distance, lift, time),
# the in-air carry after the sim stop, and the pelvis / hand settle time. Godot world: Y up; horizontal = (x, z).
# python -I feet.py <trace.csv>
import csv, sys, math, collections
rows = list(csv.DictReader(open(sys.argv[1], newline='')))
def f(r, k):
    try: return float(r[k])
    except Exception: return float('nan')
legs = collections.OrderedDict()
names = {}
for r in rows:
    if ':' not in r['leg']: continue
    n = int(r['leg'].split(':')[0]); legs.setdefault(n, []).append(r)
H = lambda r, k: (f(r, k+'_x'), f(r, k+'_z'))
d = lambda a, b: math.hypot(a[0]-b[0], a[1]-b[1])
PLANT = 0.03   # toe above root (m) counted as on the ground
print("leg,mode,sim_stop_ms,settle_ms,pinned_at_start,foot,slide_before_pin_cm,air_carry_after_stop_cm,step_start_ms,step_cm,step_lift_cm,final_from_stop_cm,pelvis_settle_ms,hand_settle_ms,pelvis_after_stop_cm")
agg = collections.defaultdict(list)
for n, rs in legs.items():
    rel = next((i for i, r in enumerate(rs) if r['leg'].endswith('seg3')), None)
    if rel is None: continue
    t0 = f(rs[rel], 't')
    stop = next((i for i in range(rel, len(rs)) if math.hypot(f(rs[i], 'vel_x'), f(rs[i], 'vel_y')) < 0.01), None)
    end = next((i for i in range(rel, len(rs)) if not rs[i]['leg'].endswith('seg3')), len(rs))
    if stop is None: continue
    st = next((i for i in range(rel, end) if rs[i]['settle'] == '1' and (i == 0 or rs[i-1]['settle'] != '1' or f(rs[i], 'clock') < f(rs[i-1], 'clock'))), None)
    mode = rs[rel]['state'].split('/')[0] or 'relaxed'
    def settle_time(k, tol=0.002):
        last = stop
        for i in range(stop+1, end):
            if d(H(rs[i], k), H(rs[i-1], k)) > tol: last = i
        return (f(rs[last], 't') - t0) * 1000
    pel_after = sum(d(H(rs[i], 'pel'), H(rs[i-1], 'pel')) for i in range(stop+1, end)) * 100
    for side, a, tz, ph in (('L', 'la', 'lt', 'l_phase'), ('R', 'ra', 'rt', 'r_phase')):
        # planted slide: frames from stop until this foot's pin engages, while its toe is down
        pin_i = next((i for i in range(stop, end) if rs[i][ph] == '1'), None)
        slide = 0.0; carry = 0.0
        for i in range(stop+1, pin_i if pin_i is not None else end):
            step = d(H(rs[i], a), H(rs[i-1], a))
            if f(rs[i], tz+'_y') - f(rs[i], 'root_y') < PLANT: slide += step
            else: carry += step
        # the scripted step: from the frame the clock passes stepat until the pin ends
        step_start = None; step_cm = 0.0; lift = 0.0
        if pin_i is not None:
            for i in range(pin_i, end):
                r = rs[i]
                if r[ph] == '1' and f(r, 'clock') >= f(r, side.lower()+'_stepat') and step_start is None: step_start = i
                if step_start is not None:
                    if i > step_start: step_cm += d(H(r, a), H(rs[i-1], a))
                    lift = max(lift, f(r, tz+'_y') - f(r, 'root_y'))
                    if r[ph] != '1': break
        final = d(H(rs[end-1], a), H(rs[stop], a)) * 100
        print(f"{n},{mode},{(f(rs[stop],'t')-t0)*1000:.0f},{(f(rs[st],'t')-t0)*1000 if st is not None else -1:.0f},{(rs[st]['l_phase']+rs[st]['r_phase']) if st is not None else '-'},{side},"
              f"{slide*100:.1f},{carry*100:.1f},{(f(rs[step_start],'t')-t0)*1000 if step_start is not None else -1:.0f},{step_cm*100:.1f},{lift*100:.1f},{final:.1f},"
              f"{settle_time('pel'):.0f},{settle_time('hand'):.0f},{pel_after:.1f}")
        agg[(mode, 'slide')].append(slide*100); agg[(mode, 'step')].append(step_cm*100); agg[(mode, 'lift')].append(lift*100); agg[(mode, 'carry')].append(carry*100)
        agg[(mode, 'stepstart')].append((f(rs[step_start],'t')-t0)*1000 if step_start is not None else float('nan'))
print("\nsummary (median / max over feet):")
for key in sorted(agg):
    v = sorted(x for x in agg[key] if x == x)
    if v: print(f"  {key[0]:8s} {key[1]:10s} n={len(v)} median {v[len(v)//2]:.1f} max {v[-1]:.1f}")

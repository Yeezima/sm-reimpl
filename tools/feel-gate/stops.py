# Test aid (player feel item 2, tools/feel-gate): analyse a --feel-trace CSV; per strafe-stop leg, foot / pelvis / hand motion after the sim body stops.
# python -I stops.py <trace.csv> [leg-number-to-dump]
import csv, sys, math, collections
path = sys.argv[1]
dump = int(sys.argv[2]) if len(sys.argv) > 2 else None
rows = list(csv.DictReader(open(path, newline='')))
def f(r, k):
    try: return float(r[k])
    except Exception: return float('nan')
legs = collections.OrderedDict()
for r in rows:
    leg = r['leg']
    if ':' not in leg: continue
    n, ph = leg.split(':', 1)
    legs.setdefault(int(n), []).append(r)
def hd(a, b): return math.hypot(a[0]-b[0], a[1]-b[1])
print("leg,state,rel_t,simstop_dt,pins_dt,feet_pinned,L_after_cm,R_after_cm,L_moves_t,R_moves_t,L_lift_cm,R_lift_cm,pel_after_cm,hand_after_cm,yaw_deg,held_slide_cm_per_f,settled_t,last_stance")
for n, rs in legs.items():
    rel = next((i for i, r in enumerate(rs) if r['leg'].endswith('seg3')), None)
    if rel is None: continue
    t0 = f(rs[rel], 't')
    stop = next((i for i in range(rel, len(rs)) if math.hypot(f(rs[i], 'vel_x'), f(rs[i], 'vel_y')) < 0.01), None)
    if stop is None: continue
    pins = next((i for i in range(max(0, rel-30), len(rs)) if rs[i]['settle'] == '1' and f(rs[i], 't') >= t0 - 0.05), None)
    end = next((i for i in range(stop, len(rs)) if not rs[i]['leg'].endswith('seg3')), len(rs))
    S = rs[stop]
    out = {}
    last_move = t0
    for side, ax, tz in (('L', 'la', 'lt'), ('R', 'ra', 'rt')):
        p0 = (f(S, ax+'_x'), f(S, ax+'_z'))
        total = 0.0; prev = p0; moved_t = None; lift = 0.0
        for i in range(stop, end):
            p = (f(rs[i], ax+'_x'), f(rs[i], ax+'_z'))
            d = hd(p, prev); total += d; prev = p
            if d > 0.002:
                if moved_t is None: moved_t = f(rs[i], 't') - t0
                last_move = max(last_move, f(rs[i], 't'))
            lift = max(lift, f(rs[i], tz+'_y') - f(rs[i], 'root_y'))
        out[side] = (total*100, moved_t, lift*100)
    def path_len(k):
        tot = 0; prev = None
        for i in range(stop, end):
            p = (f(rs[i], k+'_x'), f(rs[i], k+'_z'))
            if prev: tot += hd(p, prev)
            prev = p
        return tot*100
    yaw = [f(rs[i], 'body_yaw') for i in range(stop, end)]
    yc = (max(yaw)-min(yaw))*180/math.pi if yaw else 0
    slide = 0.0
    for side, ax in (('l', 'la'), ('r', 'ra')):
        prev = None
        for i in range(max(0, rel-5), end):
            r = rs[i]
            held = r[side+'_phase'] == '1' and f(r, 'clock') < f(r, side+'_stepat')
            p = (f(r, ax+'_x'), f(r, ax+'_z'))
            if held and prev: slide = max(slide, hd(p, prev)*100)
            prev = p if held else None
    pinned = (rs[pins]['l_phase'] + rs[pins]['r_phase']) if pins is not None else '-'
    pins_dt = (f(rs[pins], 't')-t0) if pins is not None else float('nan')
    print(f"{n},{rs[rel]['state']},{t0:.3f},{f(S,'t')-t0:.3f},{pins_dt:.3f},{pinned},"
          f"{out['L'][0]:.1f},{out['R'][0]:.1f},{out['L'][1] if out['L'][1] is not None else -1:.3f},{out['R'][1] if out['R'][1] is not None else -1:.3f},{out['L'][2]:.1f},{out['R'][2]:.1f},"
          f"{path_len('pel'):.1f},{path_len('hand'):.1f},{yc:.1f},{slide:.2f},{last_move-t0:.3f},{rs[end-1]['stance']}")
    if dump is not None and n == dump:
        for i in range(max(0, rel-12), min(end, stop+75)):
            r = rs[i]
            print(f"  f{r['frame']} t{f(r,'t')-t0:+.3f} tk{r['tick']} v{math.hypot(f(r,'vel_x'),f(r,'vel_y')):.2f} root {f(r,'root_x'):.3f},{f(r,'root_z'):.3f} "
                  f"L {f(r,'la_x'):.3f},{f(r,'la_z'):.3f} toe^{(f(r,'lt_y')-f(r,'root_y'))*100:.1f} R {f(r,'ra_x'):.3f},{f(r,'ra_z'):.3f} toe^{(f(r,'rt_y')-f(r,'root_y'))*100:.1f} "
                  f"pel {f(r,'pel_x'):.3f},{f(r,'pel_z'):.3f}^{f(r,'pel_y'):.3f} hand {f(r,'hand_x'):.3f},{f(r,'hand_z'):.3f}^{f(r,'hand_y'):.3f} "
                  f"pin {r['settle']} c{r['clock']} L{r['l_phase']}@{r['l_stepat']} R{r['r_phase']}@{r['r_stepat']} | {r['stance']} | {r['gait']} | {r['layers'][:230]}")

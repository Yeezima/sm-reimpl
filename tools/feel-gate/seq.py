# Test aid (player feel item 2, tools/feel-gate): --feel-seq timelines. Per repetition: each input change (tick), each change of the predicted state fields
# (aim/ready/air, brace, reload, slot, clip, cooldown jump, switch, melee step, jump, evade, rush; speed starting / stopping), and each change of the shown stance
# key or dominant clip (frame), with times relative to the repetition's start. Also the feet: a planted ankle that moves > 1.5 cm in one frame (slide) is flagged.
# python -I seq.py <trace.csv> [rep]
import csv, sys, math, collections
tr = list(csv.DictReader(open(sys.argv[1], newline='')))
inp = list(csv.DictReader(open(sys.argv[1] + '.input.csv', newline='')))
only = int(sys.argv[2]) if len(sys.argv) > 2 else None
def f(r, k):
    try: return float(r[k])
    except Exception: return float('nan')
reps = collections.OrderedDict()
for r in inp:
    n, leg = r['leg'].split(':', 1)
    if leg in ('rest', 'home'): continue
    reps.setdefault(int(n), {'in': [], 'tr': []})['in'].append(r)
for r in tr:
    if ':' not in r['leg']: continue
    n, leg = r['leg'].split(':', 1)
    if leg in ('rest', 'home') or int(n) not in reps: continue
    reps[int(n)]['tr'].append(r)
FIELDS = ['pose', 'brace', 'reload', 'slot', 'clip', 'cd', 'sw', 'melee', 'jump', 'evade', 'rush']
def parse(state):
    p = state.split('/')
    out = dict(zip(FIELDS, p + [''] * (len(FIELDS) - len(p))))
    out['reload'] = 'reloading' if out['reload'] not in ('r0.00', '') else 'no'
    try: out['cd'] = 'cooling' if float(out['cd'][2:]) > 0 else 'ready'
    except Exception: pass
    out['sw'] = 'switching' if out['sw'] not in ('sw0.00', '') else 'no'
    return out
for n, rep in reps.items():
    if only is not None and n != only: continue
    ins, rs = rep['in'], rep['tr']
    if not ins or not rs: continue
    t0 = f(ins[0], 't'); tick0 = int(ins[0]['tick'])
    print(f"=== rep {n} (tick {tick0})")
    ev = []
    prev = None
    for r in ins:
        key = (r['leg'], r['x'], r['y'], r['buttons'])
        if key != prev: ev.append((int(r['tick']) - tick0, f(r, 't') - t0, 'INPUT', f"{r['leg']} stick {r['x']},{r['y']} {r['buttons']}"))
        prev = key
    ps = None; pst = None; pclip = None; moving = None; seen_tick = None
    for i, r in enumerate(rs):
        tk = int(r['tick']) - tick0; t = f(r, 't') - t0
        st = parse(r['state'])
        if r['tick'] != seen_tick:
            seen_tick = r['tick']
            if ps is not None:
                for k in FIELDS:
                    if st[k] != ps[k]: ev.append((tk, t, 'SIM', f"{k}: {ps[k]} -> {st[k]}"))
            ps = st
            sp = math.hypot(f(r, 'vel_x'), f(r, 'vel_y'))
            mv = sp > 0.05
            if moving is not None and mv != moving: ev.append((tk, t, 'SIM', f"speed {'starts' if mv else 'stops'} ({sp:.2f} m/s)"))
            moving = mv
        if r['stance'] != pst: ev.append((tk, t, 'SHOWN', f"f{r['frame']} stance {pst} -> {r['stance']}")); pst = r['stance']
        if r['clip'] != pclip: ev.append((tk, t, 'SHOWN', f"f{r['frame']} clip {pclip} -> {r['clip']} @{r['clip_t']}")); pclip = r['clip']
        if i > 0:
            q = rs[i-1]
            for side, a, toe in (('L', 'la', 'lt'), ('R', 'ra', 'rt')):
                down = f(r, toe+'_y') - f(r, 'root_y') < 0.03 and f(q, toe+'_y') - f(q, 'root_y') < 0.03
                step = math.hypot(f(r, a+'_x') - f(q, a+'_x'), f(r, a+'_z') - f(q, a+'_z'))
                if down and step > 0.015: ev.append((tk, t, 'FOOT', f"f{r['frame']} {side} planted foot moved {step*100:.1f} cm (pin {r[side.lower()+'_phase']})"))
    ev.sort(key=lambda e: (e[1], 0 if e[2] == 'INPUT' else 1 if e[2] == 'SIM' else 2))
    for tk, t, kind, text in ev: print(f"  tick+{tk:3d} t{t:+.3f} {kind:5s} {text}")

# Test aid (player feel item 2, tools/feel-gate): settles (foot pins) that begin during a reversal (stick still held), how far the drawn root moves while a foot is held,
# the farthest a held ankle gets from the root, and how the pins end. Godot world: Y up.
# python -I reversals.py <trace.csv>
import csv, sys, math
rows = list(csv.DictReader(open(sys.argv[1], newline='')))
def f(r, k):
    try: return float(r[k])
    except Exception: return float('nan')
H = lambda r, k: (f(r, k+'_x'), f(r, k+'_z'))
d = lambda a, b: math.hypot(a[0]-b[0], a[1]-b[1])
print("leg,phase,t,mode,root_travel_while_held_cm,max_held_ankle_to_root_cm,hold_frames,ended_by")
i = 1
counts = {}
while i < len(rows):
    r, p = rows[i], rows[i-1]
    begun = r['settle'] == '1' and (p['settle'] != '1' or f(r, 'clock') < f(p, 'clock'))
    if begun and ':seg' in r['leg'] and not r['leg'].endswith('seg3'):
        mode = r['state'].split('/')[0] or 'relaxed'
        j = i; travel = 0.0; far = 0.0; held = 0; ended = 'step'
        while j < len(rows) and rows[j]['settle'] == '1':
            q = rows[j]
            anyheld = False
            for side, a in (('l', 'la'), ('r', 'ra')):
                if q[side+'_phase'] == '1' and f(q, 'clock') < f(q, side+'_stepat'):
                    anyheld = True; far = max(far, d(H(q, a), H(q, 'root')))
            if anyheld:
                held += 1
                if j > i: travel += d(H(q, 'root'), H(rows[j-1], 'root'))
            if j > i and (f(q, 'l_steplen') == 0.15 or f(q, 'r_steplen') == 0.15): ended = 'release(0.15s slide)'
            j += 1
        print(f"{r['leg']},{r['tick']},{f(r,'t'):.2f},{mode},{travel*100:.1f},{far*100:.1f},{held},{ended}")
        counts.setdefault(mode, []).append((travel*100, far*100))
        i = j
    i += 1
for m, v in counts.items():
    tr = sorted(x[0] for x in v); fa = sorted(x[1] for x in v)
    print(f"summary {m}: settles during reversals {len(v)}, root travel while held median {tr[len(tr)//2]:.1f} max {tr[-1]:.1f} cm, held ankle to root median {fa[len(fa)//2]:.1f} max {fa[-1]:.1f} cm")

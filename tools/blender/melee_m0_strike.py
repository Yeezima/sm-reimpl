# Melee overhaul M0 spike 3 (ours): a 1 s test strike authored pose-to-pose in Blender, exported as our keyframes only (format sm-authored-body-clip/1).
#
#   blender -b --factory-startup --python tools/blender/melee_m0_strike.py -- --glb <private>/marine.glb --rig <private>/rig.json --out <dir>/m0_strike.json
#           [--renders <dir>] [--blend <file.blend>]
#
# The skeleton and mesh come from `smtool melee-rig-export` (PRIVATE: %LOCALAPPDATA%\sm-reimpl\cache\melee-m0; never committed). The poses below are ours: per key, an ordered list of
# operations in the game's model space (X right, Y forward, Z up; the marine faces +Y): ("rot", bone, axis, degrees) turns the bone and everything under it about a model axis
# through its joint; ("aim", bone, (x, y, z)) turns it so its length axis (the Havok bone's +X) points along the direction. Blender keys every pose bone at each key time and
# interpolates (Bezier, with an ease-in into the contact and an ease-out after it); the export samples Blender's evaluated pose at 60 Hz and writes, per bone, the delta rotation
# in the bone's own bind frame (local = bind x delta) and the root's travel. No bind pose, bone length or mesh value is written to the export. No motion is taken from any
# reference footage: the keys are written by hand from the owner's direction (fast wind-up, normal follow-through; anticipation, strike, contact, follow-through).
import bpy, json, math, sys
from mathutils import Matrix, Quaternion, Vector

FPS = 60
LENGTH = 1.0
CONTACT = 0.30

def args():
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    o = {}
    for i in range(0, len(a) - 1, 2): o[a[i].lstrip("-")] = a[i + 1]
    return o

def twist(deg, lean=0.0, bend=0.0):
    """The torso's turn (+ = to the marine's left, about +Z), forward lean (+ = forward) and side bend (+ = to his right), shared out over the pelvis and spine."""
    ops = []
    for bone, share in (("RIG_Pelvis", 0.15), ("RIG_SpineA", 0.5), ("RIG_SpineD", 0.35)):
        if deg: ops.append(("rot", bone, "Z", deg * share))
        if lean and bone != "RIG_Pelvis": ops.append(("rot", bone, "X", -lean * 0.5))
        if bend and bone != "RIG_Pelvis": ops.append(("rot", bone, "Y", bend * 0.5))
    return ops

def knees(a_left, a_right):
    """Bend each knee by about twice the angle (degrees); the thigh swings forward, the calf back, the foot levels."""
    ops = []
    for side, a in (("L", a_left), ("R", a_right)):
        if not a: continue
        ops += [("rot", f"RIG_{side}_Thigh", "X", a), ("rot", f"RIG_{side}_Calf", "X", -2 * a), ("rot", f"RIG_{side}_Foot", "X", a)]
    return ops

def arms(ru, rf, rh, lu, lf, lh):
    return [("aim", "RIG_R_UpperArm", ru), ("aim", "RIG_R_Forearm", rf), ("aim", "RIG_R_Hand", rh),
            ("aim", "RIG_L_UpperArm", lu), ("aim", "RIG_L_Forearm", lf), ("aim", "RIG_L_Hand", lh)]

def fist(curl):
    ops = []
    for side, sign in (("R", 1), ("L", -1)):
        for f in ("Finger1", "Finger2"):
            ops.append(("local", f"RIG_{side}_{f}", "Z", -curl))
            ops.append(("local", f"RIG_{side}_{f}1", "Z", -curl))
    return ops

# Key poses (ours). Times in seconds. "root" is the root's travel (m) from its bind position; "interp" is how Blender leaves this key toward the next.
KEYS = [
    # Guard: weight low, sword held up and forward on the right, left hand forward as a guard.
    dict(name="guard", t=0.00, root=(0, 0, -0.06), interp=("BEZIER", "AUTO"),
         ops=twist(-10, lean=6) + knees(16, 16) + [("rot", "RIG_Head", "Z", 8)] +
             arms((0.45, 0.35, -0.82), (0.25, 0.85, 0.45), (0.15, 0.7, 0.7), (-0.35, 0.45, -0.82), (0.25, 0.95, 0.15), (0.35, 0.9, 0.2)) + fist(55)),
    # Anticipation (wind-up apex, fast: 0.12 s): torso coiled to the right, sword cocked high behind the right shoulder, left arm reaching at the target.
    dict(name="anticipation", t=0.12, root=(0, -0.04, -0.09), interp=("QUAD", "EASE_IN"),
         ops=twist(-38, lean=-4, bend=-6) + knees(22, 20) + [("rot", "RIG_Head", "Z", 30)] +
             arms((0.7, -0.15, 0.65), (-0.15, -0.55, 0.82), (-0.3, -0.75, 0.55), (-0.25, 0.75, -0.6), (0.05, 1.0, 0.05), (0.05, 1.0, 0.0)) + fist(60)),
    # Strike (mid-swing, accelerating): hips square, the blade comes over and down across the body.
    dict(name="strike", t=0.22, root=(0, 0.18, -0.10), interp=("QUAD", "EASE_IN"),
         ops=twist(5, lean=10) + knees(26, 14) + [("rot", "RIG_Head", "Z", -2)] +
             arms((0.45, 0.6, 0.65), (0.05, 0.95, 0.3), (-0.1, 0.9, -0.4), (-0.55, 0.1, -0.83), (-0.05, 0.6, -0.8), (0.1, 0.5, -0.85)) + fist(60)),
    # Contact (0.30 s): torso turned past square to the left, right arm extended down-across, a step forward, the left arm thrown back for balance.
    dict(name="contact", t=CONTACT, root=(0, 0.32, -0.12), interp=("SINE", "EASE_OUT"),
         ops=twist(32, lean=18, bend=4) + knees(30, 10) + [("rot", "RIG_Head", "Z", -22)] +
             arms((-0.05, 0.95, -0.25), (-0.4, 0.8, -0.45), (-0.55, 0.55, -0.62), (-0.6, -0.35, -0.72), (-0.35, 0.2, -0.9), (-0.2, 0.4, -0.9)) + fist(60)),
    # Follow-through (normal speed): the blade carries on low to the left, the torso unwinds further, then holds.
    dict(name="follow-through", t=0.56, root=(0, 0.36, -0.12), interp=("BEZIER", "AUTO"),
         ops=twist(46, lean=16, bend=6) + knees(28, 12) + [("rot", "RIG_Head", "Z", -30)] +
             arms((-0.5, 0.6, -0.62), (-0.8, 0.15, -0.58), (-0.75, -0.2, -0.62), (-0.55, -0.45, -0.7), (-0.3, 0.1, -0.95), (-0.2, 0.3, -0.93)) + fist(55)),
    # Recover: back to the guard where the step ended.
    dict(name="recover", t=LENGTH, root=(0, 0.36, -0.06), interp=("BEZIER", "AUTO"),
         ops=twist(-10, lean=6) + knees(16, 16) + [("rot", "RIG_Head", "Z", 8)] +
             arms((0.45, 0.35, -0.82), (0.25, 0.85, 0.45), (0.15, 0.7, 0.7), (-0.35, 0.45, -0.82), (0.25, 0.95, 0.15), (0.35, 0.9, 0.2)) + fist(55)),
]

SKIP_PREFIXES = ("RIG_Prop_", "RIG_Interaction", "RIG_LookAt")

def main():
    o = args()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=o["glb"])
    arm = next(ob for ob in bpy.data.objects if ob.type == "ARMATURE")
    for ob in bpy.data.objects:
        if ob.type == "MESH" and ob.parent is None: ob.hide_render = True   # the importer's bone-shape helper
    rig = json.load(open(o["rig"], encoding="utf-8"))
    names = [b["name"] for b in rig["bones"]]
    parent = {b["name"]: (names[b["parent"]] if b["parent"] >= 0 else None) for b in rig["bones"]}
    bind_local, g_rest = {}, {}
    for b in rig["bones"]:
        t, q = b["bind"][0:3], b["bind"][3:7]
        m = Matrix.Translation(Vector(t)) @ Quaternion((q[3], q[0], q[1], q[2])).normalized().to_matrix().to_4x4()
        bind_local[b["name"]] = m
        g_rest[b["name"]] = m if parent[b["name"]] is None else g_rest[parent[b["name"]]] @ m

    # Armature space against the game's model space: find the fixed rotation (the importer's Y-up conversion) from the joints.
    A = None
    for cand in (Matrix.Identity(4), Matrix.Rotation(math.radians(90), 4, "X"), Matrix.Rotation(math.radians(-90), 4, "X")):
        err = max((cand @ g_rest[n].translation - arm.data.bones[n].head_local).length for n in names)
        if err < 1e-3: A = cand; break
    if A is None: raise SystemExit("melee_m0_strike: the armature does not match rig.json")
    Ai = A.inverted()
    print(f"melee_m0_strike: armature space = game space under {['identity', 'Rx(+90)', 'Rx(-90)'][[Matrix.Identity(4), Matrix.Rotation(math.radians(90), 4, 'X'), Matrix.Rotation(math.radians(-90), 4, 'X')].index(A)]}")

    scene = bpy.context.scene
    scene.render.fps = FPS
    scene.frame_start, scene.frame_end = 0, round(LENGTH * FPS)
    pbs = arm.pose.bones
    for pb in pbs: pb.rotation_mode = "QUATERNION"
    order = [n for n in names]   # parents precede children in the Havok order
    rest_arm = {n: arm.data.bones[n].matrix_local.copy() for n in names}

    def g_pose(n):   # game-space global pose of bone n (column vectors)
        d = Ai @ (pbs[n].matrix @ rest_arm[n].inverted()) @ A
        return d @ g_rest[n]

    def apply(n, r_game):
        m = pbs[n].matrix.copy()
        head = m.translation.copy()
        r_arm = (A @ r_game @ Ai).to_3x3().to_4x4()
        pbs[n].matrix = Matrix.Translation(head) @ r_arm @ Matrix.Translation(-head) @ m
        bpy.context.view_layer.update()

    def pose(key):
        for pb in pbs: pb.matrix_basis = Matrix.Identity(4)
        bpy.context.view_layer.update()
        travel = Vector(key["root"])
        m = pbs["RIG_Root"].matrix.copy()
        pbs["RIG_Root"].matrix = Matrix.Translation(A.to_3x3() @ travel) @ m
        bpy.context.view_layer.update()
        ops = sorted(key["ops"], key=lambda op: order.index(op[1]))   # stable: per bone, in the written order
        for op in ops:
            kind, n = op[0], op[1]
            if kind == "rot":
                apply(n, Matrix.Rotation(math.radians(op[3]), 4, op[2]))
            elif kind == "local":   # about the bone's own bind axis (finger curls)
                g = g_pose(n)
                axis = (g.to_3x3() @ Vector({"X": (1, 0, 0), "Y": (0, 1, 0), "Z": (0, 0, 1)}[op[2]])).normalized()
                apply(n, Matrix.Rotation(math.radians(op[3]), 4, axis))
            elif kind == "aim":
                g = g_pose(n)
                cur = (g.to_3x3() @ Vector((1, 0, 0))).normalized()
                want = Vector(op[2]).normalized()
                apply(n, cur.rotation_difference(want).to_matrix().to_4x4())
            else: raise SystemExit(f"unknown op {kind}")

    prev = {}
    for key in KEYS:
        frame = round(key["t"] * FPS)
        pose(key)
        for pb in pbs:
            q = pb.rotation_quaternion.copy()
            if pb.name in prev: q.make_compatible(prev[pb.name])
            pb.rotation_quaternion = q; prev[pb.name] = q
            pb.keyframe_insert("rotation_quaternion", frame=frame)
            pb.keyframe_insert("location", frame=frame)
    for fc in arm.animation_data.action.fcurves:
        for kp in fc.keyframe_points:
            k = next(k for k in KEYS if round(k["t"] * FPS) == round(kp.co.x))
            kp.interpolation, kp.easing = k["interp"]

    # Sample Blender's evaluated pose: our keyframes only (delta rotations, the root's travel).
    bones = [n for n in names if not n.startswith(SKIP_PREFIXES)]
    rotations = {n: [] for n in bones}
    root = []
    last = {}
    for f in range(scene.frame_start, scene.frame_end + 1):
        scene.frame_set(f)
        gp = {n: g_pose(n) for n in names}
        for n in bones:
            local = gp[n] if parent[n] is None else gp[parent[n]].inverted() @ gp[n]
            dq = (bind_local[n].inverted() @ local).to_quaternion().normalized()
            if n in last and last[n].dot(dq) < 0: dq.negate()
            last[n] = dq
            rotations[n] += [round(dq.x, 6), round(dq.y, 6), round(dq.z, 6), round(dq.w, 6)]
        tr = gp["RIG_Root"].translation - g_rest["RIG_Root"].translation
        root += [round(tr.x, 5), round(tr.y, 5), round(tr.z, 5)]
    clip = {
        "format": "sm-authored-body-clip/1",
        "name": "m0_test_strike",
        "authored": "pose-to-pose in Blender by script (tools/blender/melee_m0_strike.py); ours; no motion from any reference",
        "units": {"time": "s", "distance": "m", "rotation": "unit quaternion x, y, z, w"},
        "space": "per bone: delta in the bone's own bind frame (local = bind x delta); root: travel from the bind position in model space (Z up, +Y forward, +X right)",
        "fps": FPS, "length": LENGTH, "contact": CONTACT,
        "keys": [{"name": k["name"], "t": k["t"]} for k in KEYS],
        "rotations": rotations, "root": root,
    }
    with open(o["out"], "w", encoding="utf-8") as fh: json.dump(clip, fh, separators=(",", ":"))
    print(f"melee_m0_strike: {len(bones)} bones, {scene.frame_end + 1} frames -> {o['out']}")

    if "blend" in o: bpy.ops.wm.save_as_mainfile(filepath=o["blend"])
    if "renders" in o: render(o["renders"], scene)

def render(folder, scene):
    import os
    os.makedirs(folder, exist_ok=True)
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "SINGLE"
    scene.render.resolution_x, scene.render.resolution_y = 480, 640
    scene.render.film_transparent = False
    world = bpy.data.worlds.new("w"); scene.world = world
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    scene.collection.objects.link(cam); scene.camera = cam
    for view, loc, rot in (("side", (4.2, 0.6, 1.2), (90, 0, 90)), ("front34", (2.8, 3.6, 1.4), (85, 0, 142))):
        cam.location = loc; cam.rotation_euler = [math.radians(v) for v in rot]
        for f in range(0, scene.frame_end + 1, 4):
            scene.frame_set(f)
            scene.render.filepath = os.path.join(folder, f"blender_{view}_{f:03d}.png")
            bpy.ops.render.render(write_still=True)

main()

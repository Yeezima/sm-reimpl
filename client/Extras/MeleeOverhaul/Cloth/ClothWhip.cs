using System;
using System.Diagnostics;
using System.Linq;
using Godot;
using Num = System.Numerics;

namespace SmClient.Extras.MeleeOverhaul.Cloth;

/// <summary>
/// Melee overhaul M3 (client; Extended and Warfront): the cloth whip of one armour piece on one character. A small skeleton of its own (flat bones: per block the hang
/// bone and one per free particle) under the piece's mesh instance, in the character skeleton's space; the cloth surfaces drawn on it (<see cref="ClothParts.Mesh"/>)
/// while the piece draws its rigid cloth collapsed (<see cref="ClothParts.HiddenSkin"/>). Each frame, after the character is posed, the particles are stepped in world
/// space (<see cref="ClothSolver"/>) against the hang bone's and the capsule bones' poses, and the bones set from them. Past
/// <see cref="ClothTuning.SimulateDistance"/> from the camera the piece goes back to its own rigid cloth (nothing stepped). <c>--log-cloth</c>: one line per second with
/// the cloths stepped and their main-thread cost.
/// </summary>
public sealed partial class ClothWhip : Skeleton3D
{
    /// <summary><c>--no-cloth-whip</c> (rollback switch, melee overhaul M3): the armour's cloth stays rigid on the pelvis in every mode, as before 2026-12-21.</summary>
    public static readonly bool Rollback = OS.GetCmdlineUserArgs().Contains("--no-cloth-whip");
    static readonly bool Log = OS.GetCmdlineUserArgs().Contains("--log-cloth");

    readonly Skeleton3D _body;
    readonly MeshInstance3D _piece;
    readonly ClothParts _parts;
    readonly Skin _rigidSkin;
    readonly MeshInstance3D _mesh;
    readonly ClothSolver[] _solvers;
    readonly int[] _hangBone;
    readonly Transform3D[] _hangBindInverse;
    readonly int[][] _capsuleBone;
    readonly Num.Vector3[][] _targets;
    readonly (Num.Vector3 A, Num.Vector3 B, float Radius)[][] _capsules;
    readonly Material?[] _mirrored;
    Material? _overlay;
    bool _near = true;
    int _frame;

    // --log-cloth: summed over every cloth of the process.
    static long _ticks, _windowStart = Stopwatch.GetTimestamp();
    static int _steps, _frames;
    static ulong _lastFrame;

    public ClothWhip(Skeleton3D body, MeshInstance3D piece, ClothParts parts, Skin rigidSkin)
    {
        Name = "ClothWhip";
        _body = body; _piece = piece; _parts = parts; _rigidSkin = rigidSkin;
        ProcessPriority = 50;   // after the characters (-10) and the networked view (0) have posed the body this frame
        foreach (var bone in parts.BoneNames) AddBone(bone);
        ResetBonePoses();
        _mesh = new MeshInstance3D { Name = "Cloth", Mesh = parts.Mesh, Skin = parts.Skin, Skeleton = new NodePath(".."), CastShadow = piece.CastShadow, Layers = piece.Layers };
        AddChild(_mesh);
        _mirrored = new Material?[parts.MainSurface.Length];
        int blocks = parts.Blocks.Length;
        _solvers = new ClothSolver[blocks]; _hangBone = new int[blocks]; _hangBindInverse = new Transform3D[blocks];
        _capsuleBone = new int[blocks][]; _targets = new Num.Vector3[blocks][]; _capsules = new (Num.Vector3, Num.Vector3, float)[blocks][];
        for (int k = 0; k < blocks; k++)
        {
            var b = parts.Blocks[k];
            _solvers[k] = new ClothSolver(b.Rig, b.Tuning);
            _hangBone[k] = body.FindBone(b.Rig.HangBone);
            _hangBindInverse[k] = _hangBone[k] >= 0 ? body.GetBoneGlobalRest(_hangBone[k]).AffineInverse() : Transform3D.Identity;
            _capsuleBone[k] = [.. b.Rig.Capsules.Select(c => body.FindBone(c.Bone))];
            _targets[k] = new Num.Vector3[b.Rig.Rest.Length];
            _capsules[k] = new (Num.Vector3, Num.Vector3, float)[b.Rig.Capsules.Length];
        }
        Mirror(true);
        if (Log) GD.Print($"CLOTH attach {piece.Name}: blocks {string.Join(",", parts.Blocks.Select(b => $"{b.Block}:{b.Rig.Rest.Length}p/{b.Rig.Free.Length}free/{b.Rig.Capsules.Length}caps"))}, bones {parts.BoneNames.Length}, surfaces {parts.MainSurface.Length}");
    }

    static Num.Vector3 N(Vector3 v) => new(v.X, v.Y, v.Z);
    static Vector3 G(Num.Vector3 v) => new(v.X, v.Y, v.Z);

    bool _failed;

    public override void _Process(double delta)
    {
        if (_failed || !_piece.IsVisibleInTree()) return;
        try { Step(delta); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A fault never repeats every frame: this piece goes back to its own rigid cloth for good.
            _failed = true;
            _piece.Skin = _rigidSkin; _mesh.Visible = false;
            GD.PushWarning($"cloth whip off for {_piece.Name} ({ex.GetType().Name}: {ex.Message})");
        }
    }

    void Step(double delta)
    {
        long start = Stopwatch.GetTimestamp();
        var world = _body.GlobalTransform;
        var camera = GetViewport()?.GetCamera3D();
        bool near = camera is null || ClothTuning.Simulates(camera.GlobalPosition.DistanceTo(world.Origin));
        if (near != _near)
        {
            // Far: the piece draws its own rigid cloth and nothing is stepped; near again, the cloth restarts at rest.
            _near = near;
            _piece.Skin = near ? _parts.HiddenSkin : _rigidSkin;
            _mesh.Visible = near;
            if (near) foreach (var s in _solvers) s.Restart();
        }
        if (!near) return;
        Mirror((++_frame & 15) == 0);

        var (steps, step) = ClothTuning.Steps(delta);
        var toBody = world.AffineInverse();
        var gravity = new Num.Vector3(0, -9.81f, 0);
        for (int k = 0; k < _solvers.Length; k++)
        {
            var block = _parts.Blocks[k];
            var rig = block.Rig;
            var hang = _hangBone[k] >= 0 ? _body.GetBoneGlobalPose(_hangBone[k]) * _hangBindInverse[k] : Transform3D.Identity;   // body space: rest -> now
            var hangWorld = world * hang;
            var targets = _targets[k];
            for (int i = 0; i < targets.Length; i++) targets[i] = N(hangWorld * G(rig.Rest[i]));
            var capsules = _capsules[k];
            for (int c = 0; c < capsules.Length; c++)
            {
                var cap = rig.Capsules[c];
                int bone = _capsuleBone[k][c];
                var m = bone >= 0 ? world * _body.GetBoneGlobalPose(bone) * _body.GetBoneGlobalRest(bone).AffineInverse() : hangWorld;
                capsules[c] = (N(m * G(cap.A)), N(m * G(cap.B)), cap.Radius);
            }
            var solver = _solvers[k];
            if (!solver.Started) solver.Reset(targets);
            for (int s = 0; s < steps; s++) { solver.Step(step, targets, capsules, gravity); _steps++; }

            // Bones (body space): the hang bone carries the fixed particles; each free particle's bone sits on it, turned by how its link to its parent turned.
            SetBonePose(block.FirstBone, hang);
            var positions = solver.Positions;
            for (int f = 0; f < rig.Free.Length; f++)
            {
                int p = rig.Free[f], parent = rig.Parent[p];
                var at = toBody * G(positions[p]);
                var from = parent < 0 ? hang * G(rig.Rest[p]) : rig.Fixed[parent] ? hang * G(rig.Rest[parent]) : toBody * G(positions[parent]);
                var restDir = hang.Basis * G(rig.Rest[p] - (parent < 0 ? rig.Rest[p] : rig.Rest[parent]));
                var nowDir = at - from;
                var basis = hang.Basis;
                if (restDir.LengthSquared() > 1e-10f && nowDir.LengthSquared() > 1e-10f)
                {
                    var a = restDir.Normalized(); var b = nowDir.Normalized();
                    if (a.Dot(b) > -0.999f) basis = new Basis(new Quaternion(a, b)) * hang.Basis;
                }
                SetBonePose(block.FirstBone + 1 + f, new Transform3D(basis, at));
            }
        }

        _ticks += Stopwatch.GetTimestamp() - start;
        if (Log)
        {
            ulong frame = Engine.GetProcessFrames();
            if (frame != _lastFrame) { _lastFrame = frame; _frames++; }
            long now = Stopwatch.GetTimestamp();
            if (now - _windowStart >= Stopwatch.Frequency)
            {
                GD.Print($"CLOTH frames={_frames} steps={_steps} ms_per_frame={(_frames == 0 ? 0 : _ticks * 1000.0 / Stopwatch.Frequency / _frames):F3}");
                _ticks = 0; _steps = 0; _frames = 0; _windowStart = now;
            }
        }
    }

    /// <summary>The piece's paint overrides and overlay (the hit flash, the stealth ghost, Low Poly) on the cloth surfaces too.</summary>
    /// <param name="surfaces">Also the surface overrides (every 16th frame: they change only with the look; the overlay, a hit flash, is read every frame).</param>
    void Mirror(bool surfaces)
    {
        if (surfaces)
            for (int i = 0; i < _mirrored.Length; i++)
            {
                var m = _piece.GetSurfaceOverrideMaterial(_parts.MainSurface[i]);
                if (m != _mirrored[i]) { _mirrored[i] = m; _mesh.SetSurfaceOverrideMaterial(i, m); }
            }
        var overlay = _piece.MaterialOverlay;
        if (overlay != _overlay) { _overlay = overlay; _mesh.MaterialOverlay = overlay; }
    }

    /// <summary>Out of the tree the piece draws its own rigid cloth; back in, the whip takes over again from rest.</summary>
    public override void _ExitTree()
    {
        if (IsInstanceValid(_piece) && !_piece.IsQueuedForDeletion()) _piece.Skin = _rigidSkin;
    }

    public override void _EnterTree()
    {
        if (_near && !_failed) _piece.Skin = _parts.HiddenSkin;
        foreach (var s in _solvers) s.Restart();
    }
}

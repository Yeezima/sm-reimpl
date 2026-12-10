using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using SmContent;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// heavy-cables-1210 (owner, 2026-12-10, card "Bent along a path"; spec "Heavy weapon cables"): the Space Marine plasma cannon's and lascannon's power cables and the heavy bolter's
/// ammunition belt (the models' simulated parts, <see cref="WeaponPart.Simulated"/>) are bent each frame along a curve from the weapon to the backpack (<see cref="CableSolver"/>), so
/// the cable stays in the backpack plug and in the gun in every pose and goes around the arms, shoulder pads, torso and thighs. The Chaos models of the three weapons have no cable or belt
/// (none of their parts is simulated). The cable is a skinned mesh of its own: one bone per sample of a small skeleton under the character's skeleton, posed when the character's skeleton
/// has its final pose for the frame (<c>skeleton_updated</c>, as the weapon's own <see cref="BoneAttachment3D"/>), so cable, weapon and backpack move together. Drawn only while the weapon
/// is in hand. <c>--old-weapon-cables</c> draws them rigid in the bind pose as before (and the lascannon's alone hidden when stowed).
/// Label: original asset loaded (the cable meshes); the bend is ours (provisional approximation of the original's simulation).
/// </summary>
public sealed partial class WeaponRig
{
    /// <summary><c>--old-weapon-cables</c> (test aid, before / after): the simulated parts drawn rigid in their bind pose on the weapon, as before heavy-cables-1210.</summary>
    public static readonly bool OldCables = OS.GetCmdlineUserArgs().Contains("--old-weapon-cables");
    /// <summary>The simulated parts are bent (not <see cref="OldCables"/>): <see cref="WeaponAssets"/> bakes them apart from the rigid mesh, as the in-hand-only parts.</summary>
    public static bool BendCables => !OldCables;
    /// <summary><c>--cable-stats</c> (test aid): every 5 s the cables' solve time per frame over every rig is printed.</summary>
    static readonly bool CableStats = OS.GetCmdlineUserArgs().Contains("--cable-stats");
    /// <summary><c>--cable-load N</c> (test aid, the cost measurement): every cable is solved and posed N times a frame (N heavy-weapon marines' worth of work from one).</summary>
    static readonly int CableLoad = Math.Max(1, Array.IndexOf(OS.GetCmdlineUserArgs(), "--cable-load") is var at and >= 0 && at + 1 < OS.GetCmdlineUserArgs().Length && int.TryParse(OS.GetCmdlineUserArgs()[at + 1], out var load) ? Math.Min(load, 64) : 1);

    /// <summary>A model's bendable cable: its rest shape and its skinned mesh (shared by every character carrying the model).</summary>
    sealed class CableAsset(CableRest rest, ArrayMesh mesh, Skin skin)
    {
        public readonly CableRest Rest = rest;
        public readonly ArrayMesh Mesh = mesh;
        public readonly Skin Skin = skin;
    }

    /// <summary>One character's bent cable.</summary>
    sealed class Cable
    {
        public Item Item = null!;
        public CableSolver Solver = null!;
        public Skeleton3D Bones = null!;
        public MeshInstance3D Mesh = null!;
        public Transform3D WeaponBind;   // the weapon root in the skeleton's space in the bind pose (wield bone's rest × the wield transform)
        public string? BoneName;          // the item's bone the index below is for
        public int Bone = -1;
        public bool Solved;
    }

    static readonly ConditionalWeakTable<WeaponAsset, CableAsset?> CableAssets = new();
    readonly List<Cable> _cables = new();
    CableCapsule[] _capsules = [];
    (int A, Vector3 LocalA, int B, Vector3 LocalB, float Radius)[] _capsuleBones = [];
    int _packBone = -1, _hipBone = -1;
    bool _cableForce;
    bool _cableSignal;
    Callable _onSkeletonUpdated;

    static long _statTicks, _statSolves, _statSolveTicks, _statCulled, _statThinned;
#if DEBUG
    const string CSharpConfig = "debug";
#else
    const string CSharpConfig = "release";
#endif
    static ulong _statFrame0;
    static double _statAt;

    /// <summary>Test aid and logs: the bent cables of this rig (in hand or not).</summary>
    public int CableCount => _cables.Count;

    /// <summary>
    /// Called by <see cref="AddItem"/> once the item's nodes exist: a model whose in-hand-only parts are its cable (<see cref="BendCables"/>) gets a bent cable instead of the rigid
    /// in-hand-only mesh. Nothing when the cable cannot be read or the rig lacks the backpack's bone (the rigid mesh stays, drawn only in hand).
    /// </summary>
    void AddCable(Item item)
    {
        if (!BendCables || item.StowHidden is null || item.Attachment.Wield is not { Bone: not null } wield) return;
        var cable = CableAssets.GetValue(item.Asset, BuildCableAsset);
        if (cable is null) return;
        if (_packBone < 0) _packBone = _skeleton.FindBone(WeaponCables.PackBone);
        if (_hipBone < 0) _hipBone = _skeleton.FindBone(WeaponCables.HipBone);
        int wieldBone = _skeleton.FindBone(_assets.CanonicalBone(wield.Bone) ?? wield.Bone);
        if (_packBone < 0 || wieldBone < 0) return;
        if (_capsuleBones.Length == 0) ResolveCapsules();

        var bones = new Skeleton3D { Name = WeaponCables.NodeName(item.Role.ToString(), item.Attachment.VisualName) };
        for (int k = 0; k < cable.Rest.Count; k++) bones.AddBone("s" + k);
        var mesh = new MeshInstance3D
        {
            Name = "Mesh", Mesh = cable.Mesh, Skin = cable.Skin, Skeleton = new NodePath(".."), Visible = false,
            CustomAabb = new Aabb(new Vector3(-2f, -2f, -1f), new Vector3(4f, 4f, 4.5f)),   // the skeleton's space (model axes, Z up): wherever the cable is bent it stays in this box
        };
        bones.AddChild(mesh);
        _skeleton.AddChild(bones);
        var entry = new Cable { Item = item, Solver = new CableSolver(cable.Rest), Bones = bones, Mesh = mesh, WeaponBind = _skeleton.GetBoneGlobalRest(wieldBone) * item.Wield };
        _cables.Add(entry);
        // The rigid copy is not drawn: the bent one replaces it.
        item.StowHidden.GetParent()?.RemoveChild(item.StowHidden);
        item.StowHidden.QueueFree();
        item.StowHidden = null;
        if (!_cableSignal)
        {
            _onSkeletonUpdated = Callable.From(SolveCables);
            _onSolveDeferred = Callable.From(SolveCables);
            _skeleton.Connect(Skeleton3D.SignalName.SkeletonUpdated, _onSkeletonUpdated);
            _cableSignal = true;
        }
    }

    /// <summary>The model's cable: the rest shape of its in-hand-only mesh (every surface together) and a copy of that mesh skinned to the samples; null (with a note) when it is no strand.</summary>
    CableAsset? BuildCableAsset(WeaponAsset asset)
    {
        if (asset.StowHidden is not { } source || asset.Mesh is not { } body) return null;
        var vertices = new List<Num.Vector3>();
        var surfaces = new List<Godot.Collections.Array>();
        for (int s = 0; s < source.GetSurfaceCount(); s++)
        {
            var arrays = source.SurfaceGetArrays(s);
            surfaces.Add(arrays);
            foreach (var v in arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array()) vertices.Add(new Num.Vector3(v.X, v.Y, v.Z));
        }
        var bodyPoints = new List<Num.Vector3>();
        for (int s = 0; s < body.GetSurfaceCount(); s++)
        {
            var points = body.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            for (int i = 0; i < points.Length; i += 4) bodyPoints.Add(new Num.Vector3(points[i].X, points[i].Y, points[i].Z));
        }
        var rest = CableRest.Analyse(vertices.ToArray(), bodyPoints.ToArray());
        if (rest is null)
        {
            GD.Print($"  weapon cable {asset.Model.Package}: the simulated parts make no strand; drawn rigid in hand");
            return null;
        }
        var skin = new Skin();
        for (int k = 0; k < rest.Count; k++) skin.AddBind(k, Frame(rest.Positions[k], rest.Rotations[k]).AffineInverse());
        var mesh = new ArrayMesh();
        int at = 0;
        for (int s = 0; s < surfaces.Count; s++)
        {
            var arrays = surfaces[s];
            int n = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
            var boneIds = new int[4 * n];
            var weights = new float[4 * n];
            for (int v = 0; v < n; v++, at++)
            {
                int k = rest.VertexSample[at];
                float f = rest.VertexWeight[at];
                boneIds[4 * v] = k; boneIds[4 * v + 1] = k + 1; boneIds[4 * v + 2] = k; boneIds[4 * v + 3] = k;
                weights[4 * v] = 1f - f; weights[4 * v + 1] = f;
            }
            arrays[(int)Mesh.ArrayType.Bones] = boneIds;
            arrays[(int)Mesh.ArrayType.Weights] = weights;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(s, source.SurfaceGetMaterial(s));
        }
        GD.Print($"  weapon cable {asset.Model.Package}: {rest.Count} samples over {rest.Length:F2} m, radius {rest.Radius:F3} m, weapon end ({rest.Positions[0].X:F2} {rest.Positions[0].Y:F2} {rest.Positions[0].Z:F2}), pack end ({rest.Positions[^1].X:F2} {rest.Positions[^1].Y:F2} {rest.Positions[^1].Z:F2}); bent along a path");
        return new CableAsset(rest, mesh, skin);
    }

    /// <summary>The body capsules' bones and their points in each bone's space (from the skeleton's rest); capsules naming a bone this skeleton lacks are left out.</summary>
    void ResolveCapsules()
    {
        var list = new List<(int, Vector3, int, Vector3, float)>();
        foreach (var spec in WeaponCables.Body)
        {
            int a = _skeleton.FindBone(spec.BoneA), b = _skeleton.FindBone(spec.BoneB);
            if (a < 0 || b < 0) continue;
            Vector3 Local(int bone, Num.Vector3? bind) => bind is { } p ? _skeleton.GetBoneGlobalRest(bone).AffineInverse() * new Vector3(p.X, p.Y, p.Z) : Vector3.Zero;
            list.Add((a, Local(a, spec.BindA), b, Local(b, spec.BindB), spec.Radius));
        }
        _capsuleBones = list.ToArray();
        _capsules = new CableCapsule[_capsuleBones.Length];
    }

    /// <summary>Called by <see cref="Apply"/>: the bent cable is drawn only while its weapon is in hand.</summary>
    void ShowCable(Item item, bool inHand)
    {
        foreach (var c in _cables)
        {
            if (!ReferenceEquals(c.Item, item) || !GodotObject.IsInstanceValid(c.Mesh)) continue;
            if (c.Mesh.Visible == inHand) continue;
            c.Mesh.Visible = inHand;
            // Posed at the end of this frame's processing (Apply moves the holder after this call), also when the skeleton is not updated this frame (a still preview).
            if (inHand) { _cableForce = true; _onSolveDeferred.CallDeferred(); }
        }
    }

    Callable _onSolveDeferred;

    /// <summary>Called by <see cref="Clear"/>.</summary>
    void ClearCables()
    {
        foreach (var c in _cables)
            if (GodotObject.IsInstanceValid(c.Bones)) { c.Bones.GetParent()?.RemoveChild(c.Bones); c.Bones.QueueFree(); }
        _cables.Clear();
    }

    /// <summary>
    /// Whether this marine's cables are bent now (<see cref="CableCulling"/>, owner 2026-12-10 "Skip off-screen, thin far"): not when the character is hidden or off the camera's
    /// screen (with a margin), every <see cref="CableCulling.FarInterval"/>-th frame beyond <see cref="CableCulling.NearDistance"/>, else always. No camera (or not a perspective one): always.
    /// </summary>
    bool CablesDue()
    {
        if (!_skeleton.IsVisibleInTree()) { _statCulled++; return false; }
        if (_skeleton.GetViewport()?.GetCamera3D() is not { } camera || camera.Projection != Camera3D.ProjectionType.Perspective) return true;
        var centre = _skeleton.GlobalTransform * (_hipBone >= 0 ? _skeleton.GetBoneGlobalPose(_hipBone).Origin : Vector3.Zero);
        var local = camera.GlobalTransform.AffineInverse() * centre;
        float tanHalf = MathF.Tan(Mathf.DegToRad(camera.Fov) * 0.5f);
        var size = camera.GetViewport().GetVisibleRect().Size;
        float aspect = size.Y > 0f ? size.X / size.Y : 1f;
        bool keepWidth = camera.KeepAspect == Camera3D.KeepAspectEnum.Width;
        float tanX = keepWidth ? tanHalf : tanHalf * aspect, tanY = keepWidth ? tanHalf / aspect : tanHalf;
        if (!CableCulling.InView(ToNum(local), tanX, tanY, CableCulling.FrustumMargin)) { _statCulled++; return false; }
        if (!CableCulling.Due(local.Length(), Engine.GetProcessFrames(), (int)(_skeleton.GetInstanceId() % CableCulling.FarInterval))) { _statThinned++; return false; }
        return true;
    }

    /// <summary>
    /// Bends every cable in hand from the skeleton's current pose (on the character skeleton's <c>skeleton_updated</c>, and once when a cable comes into the hand), when
    /// <see cref="CablesDue"/>. No allocation: the solver's buffers, the capsule array and the bone indices are kept.
    /// </summary>
    void SolveCables()
    {
        if (_cables.Count == 0 || Faulted || !GodotObject.IsInstanceValid(_skeleton)) return;
        long start = CableStats ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;   // the visibility test counts as cost too
        bool force = _cableForce;
        _cableForce = false;
        if (!force && !CablesDue())
        {
            if (CableStats) _statTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
            PrintCableStats();
            return;
        }
        bool prepared = false;
        Num.Vector3 down = default;
        Transform3D pack = default;
        float hip = float.NegativeInfinity;
        foreach (var c in _cables)
        {
            if (!GodotObject.IsInstanceValid(c.Mesh) || !c.Mesh.Visible || c.Item.Bone is null) continue;
            if (!prepared)
            {
                for (int i = 0; i < _capsuleBones.Length; i++)
                {
                    var (a, la, b, lb, r) = _capsuleBones[i];
                    _capsules[i] = new CableCapsule(ToNum(_skeleton.GetBoneGlobalPose(a) * la), ToNum(_skeleton.GetBoneGlobalPose(b) * lb), r);
                }
                var gravity = _skeleton.GlobalBasis.Inverse() * Vector3.Down;
                down = gravity.LengthSquared() > 1e-8f ? ToNum(gravity.Normalized()) : -Num.Vector3.UnitZ;
                pack = _skeleton.GetBoneGlobalPose(_packBone) * _skeleton.GetBoneGlobalRest(_packBone).AffineInverse();   // the backpack's motion since the bind pose
                if (_hipBone >= 0) hip = Num.Vector3.Dot(ToNum(_skeleton.GetBoneGlobalPose(_hipBone).Origin), -down);   // the hip-height loop
                prepared = true;
            }
            if (!ReferenceEquals(c.BoneName, c.Item.Bone)) { c.BoneName = c.Item.Bone; c.Bone = _skeleton.FindBone(c.Item.Bone); }
            if (c.Bone < 0) continue;
            for (int repeat = 0; repeat < CableLoad; repeat++)
            {
                var weapon = _skeleton.GetBoneGlobalPose(c.Bone) * c.Item.Holder.Transform;
                long solveStart = CableStats ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                bool solved = c.Solver.Solve(ToNum(weapon), ToNum(pack * c.WeaponBind), _capsules, down, CableTuning.Default, hip);
                if (CableStats) _statSolveTicks += System.Diagnostics.Stopwatch.GetTimestamp() - solveStart;
                if (!solved) break;   // a degenerate pose: the last shape stays
                var points = c.Solver.Points;
                var rotations = c.Solver.Rotations;
                for (int k = 0; k < points.Length; k++)
                {
                    c.Bones.SetBonePosePosition(k, new Vector3(points[k].X, points[k].Y, points[k].Z));
                    c.Bones.SetBonePoseRotation(k, new Quaternion(rotations[k].X, rotations[k].Y, rotations[k].Z, rotations[k].W));
                }
                if (CableStats) _statSolves++;
            }
            c.Solved = true;
        }
        if (CableStats && prepared) _statTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
        PrintCableStats();
    }

    /// <summary><c>--cable-stats</c>: every 5 s, the cost per frame over every rig and how many rig updates were skipped off screen or thinned far away.</summary>
    static void PrintCableStats()
    {
        if (!CableStats) return;
        double now = Time.GetTicksMsec() / 1000.0;
        if (_statAt == 0) { _statAt = now; _statFrame0 = Engine.GetProcessFrames(); return; }
        if (now - _statAt < 5.0) return;
        ulong frames = Math.Max(1UL, Engine.GetProcessFrames() - _statFrame0);
        double micros = _statTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency;
        GD.Print($"cables: {_statSolves} solves in {frames} frames ({(double)_statSolves / frames:F1} per frame), {micros / frames:F1} us per frame, {micros / Math.Max(1, _statSolves):F1} us per cable (incl. bone poses), of which the solver {_statSolveTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, _statSolves):F1} us; skipped {_statCulled} off screen, {_statThinned} thinned far; C# {CSharpConfig}");
        _statTicks = 0; _statSolves = 0; _statSolveTicks = 0; _statCulled = 0; _statThinned = 0; _statAt = now; _statFrame0 = Engine.GetProcessFrames();
    }

    /// <summary>Test aid (capture checks): the bent cable of the weapon in hand, its two ends in Godot world space and the solver's last figures; false without one in hand.</summary>
    public bool TryCableEnds(out Vector3 weaponEnd, out Vector3 packEnd, out float lengthRatio, out int pushed)
    {
        weaponEnd = packEnd = default; lengthRatio = 0f; pushed = 0;
        foreach (var c in _cables)
        {
            if (!GodotObject.IsInstanceValid(c.Mesh) || !c.Mesh.Visible || !c.Solved) continue;
            var p = c.Solver.Points;
            weaponEnd = _skeleton.GlobalTransform * new Vector3(p[0].X, p[0].Y, p[0].Z);
            packEnd = _skeleton.GlobalTransform * new Vector3(p[^1].X, p[^1].Y, p[^1].Z);
            lengthRatio = c.Solver.LengthRatio; pushed = c.Solver.Pushed;
            return true;
        }
        return false;
    }

    static Transform3D Frame(Num.Vector3 position, Num.Quaternion rotation) =>
        new(new Basis(new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W)), new Vector3(position.X, position.Y, position.Z));

    static Num.Vector3 ToNum(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>A Godot transform as a row-vector matrix (<see cref="Num.Vector3.Transform(Num.Vector3, Num.Matrix4x4)"/> applies it as Godot's <c>t * v</c>).</summary>
    static Num.Matrix4x4 ToNum(in Transform3D t) => new(
        t.Basis.Column0.X, t.Basis.Column0.Y, t.Basis.Column0.Z, 0f,
        t.Basis.Column1.X, t.Basis.Column1.Y, t.Basis.Column1.Z, 0f,
        t.Basis.Column2.X, t.Basis.Column2.Y, t.Basis.Column2.Z, 0f,
        t.Origin.X, t.Origin.Y, t.Origin.Z, 1f);
}

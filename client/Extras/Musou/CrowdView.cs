using System;
using System.Collections.Generic;
using Godot;
using SmFormats.Havok;


namespace SmClient;

/// <summary>
/// A crowd's budgets: skinned near, vertex-animation per look, skinned without a bake, the near and half-rate distances (m), and how the dead go (s, s, m, how many are kept; the corpse floor,
/// 2026-11-09: past <c>MaxBodies</c> only bodies past <see cref="SmNet.Extras.Musou.MusouCorpseRules.FloorSeconds"/> go, and the pool grows up to <c>HardBodies</c>).
/// </summary>
public sealed record CrowdLimits(int MaxSkinned, int MaxVat, int FallbackSkinned, float NearMetres, float HalfRateMetres, float SinkAfter, float SinkSeconds, float SinkDepth, int MaxBodies, int HardBodies = 0, int ClipSkinned = 0, int ClipNearest = 0)
{
    /// <summary>The most skinned nodes the pool holds (the larger of the fallback's, the near tier's and the clip tier's cap, and eight spare); the one ceiling the pool build and the pre-warm both obey.</summary>
    public int PoolCeiling => Math.Max(Math.Max(FallbackSkinned, MaxSkinned), ClipSkinned) + 8;
}

/// <summary>
/// What a crowd of many characters shares (TF7a, out of <see cref="MusouCrowd"/>; design sections D and E), a node in the networked view's game space (Z up). A crowd says what to draw this
/// frame (<see cref="Items"/>, plus <see cref="AddBodyItems"/>'s dead) and <see cref="Draw"/> sorts them by distance from the camera and draws the nearest <see cref="Visible"/>: the nearest within
/// the near distance, at most the skinned budget, as skinned skeletons from a pool (the look's own mesh and skin, the rig's clips shared by every member; beyond the half-rate distance a skeleton
/// is posed every second frame), the rest by the look's vertex-animation tier (<see cref="MusouVat"/>). Without a baked look (the bake failed or is not done) it falls back to skinned only.
/// A look is a <see cref="MusouLooks.Look"/>, whatever its clips mean: <see cref="LookOf"/> gives it for a type and <see cref="Loops"/> says which of its clips loop. Every number is ours.
/// </summary>
public abstract partial class CrowdView : Node3D
{
    /// <summary>The budgets of this crowd.</summary>
    protected readonly CrowdLimits Limits;

    /// <summary>Most drawn (bodies count).</summary>
    public new int Visible { get; set; }
    /// <summary>Skinned only (the fallback).</summary>
    public bool NoVat { get; set; }

    sealed class Body { public Vector3 Position, Velocity, Spin; public Quaternion Turn = Quaternion.Identity; public float Yaw, Age, Flight, Ground; public int Type, Clip, Serial; public bool Flung, Landed, Resting; }
    /// <summary>Bodies flung by a blast and still moving or lying.</summary>
    public int Flung { get { int n = 0; foreach (var b in _bodies) if (b.Flung) n++; return n; } }
    int _bodySerial;
    readonly List<Body> _bodies = new();

    /// <summary>One thing to draw this frame: a member or a body.</summary>
    protected struct Item
    {
        public int Key;            // a member's id (above 0), or minus a body's serial
        public int Type;
        public Vector3 Position;
        public float Yaw, Time, Sink, Distance;
        public int Clip;
        public Quaternion Turn;    // a thrown body's tumble on top of its yaw (all zero: none)
        public Vector3 Kick;       // an Ork's hit reaction (MusouOrkFlinchRules): horizontal, away from the hit, its length the size in reference sizes (zero: none); skeletal members pose it, baked ones lean
    }
    /// <summary>This frame's list: the crowd fills it before <see cref="Draw"/>.</summary>
    protected readonly List<Item> Items = new();

    /// <summary>Two items bit for bit (the verify modes'; an item is ints and floats only, no padding).</summary>
    protected static bool SameItem(in Item a, in Item b) =>
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<Item>(in a)).SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<Item>(in b)));

    /// <summary>A skinned member of the pool.</summary>
    protected sealed class Skinned
    {
        public required Node3D Root;
        public required Skeleton3D Skeleton;
        public required MusouLooks.Look Look;
        public required Transform3D[] Rest;
        public int Key = int.MinValue;
        public int Clip = -1;
        public bool Used;
        public MusouOrkFlinchPose.Bones? FlinchBones;
        public bool FlinchResolved, Flinched;
        /// <summary>Taken for its key this frame (its skeleton still holds another member's pose, or none): nothing to blend from.</summary>
        public bool Fresh;
        /// <summary>
        /// C1 (warfront perf, 2026-11-30): the clip-only pose the skeleton holds, the clip's index, the clip and the sampled time (<c>PosedClip</c> -1: unknown, or something else wrote the bones since,
        /// a flinch or an override's pose). A due member whose sample equals it is not posed again; the engine keeps the bone poses it has.
        /// </summary>
        public int PosedClip = -1;
        public HavokBoundAnimation? PosedAnim;
        public float PosedTime;
        /// <summary>
        /// C2 (warfront perf, 2026-11-30): what the changed-only pose last wrote, per bone (the whole local pose, and its position, rotation and scale as set); <c>BonesKnown</c> false: unknown, or
        /// something else wrote the bones since (a flinch, an override's pose, the old full pose), and the next changed-only pose writes every setter.
        /// </summary>
        public Transform3D[]? LastPose;
        public Vector3[]? LastPos, LastScale;
        public Quaternion[]? LastRot;
        public bool BonesKnown;
    }
    readonly List<Skinned> _skinned = new();
    readonly Dictionary<int, Skinned> _skinnedByKey = new();
    static HavokTransform[] _sample = Array.Empty<HavokTransform>();
    Transform3D[] _pose = Array.Empty<Transform3D>();

    /// <summary>
    /// One batch of the vertex-animation tier: a look's members in one cell of <see cref="CellMetres"/> (musou/perf-pass, ours). One batch per look over the whole crowd had one box
    /// spanning the field, so the renderer drew every far member in every view and every shadow cascade; a cell's box (<see cref="MultiMesh.CustomAabb"/>) lets the frustum and the
    /// cascades leave out the cells they do not see. <c>--musou-crowd-one-batch</c> (test aid) restores one batch per look.
    /// </summary>
    sealed class Far
    {
        public required MusouLooks.Look Look; public required MultiMeshInstance3D Node; public float[] Buffer = Array.Empty<float>(); public int Count, Capacity;
        public long Cell; public float Low = float.MaxValue, High = float.MinValue; public bool Boxed;
        /// <summary>C3: the node's multimesh and its RID, held; the instance count last written to it (-1: the multimesh's default, -2: unknown after a resize); whether the node is hidden (an empty batch).</summary>
        public required MultiMesh Mesh; public Rid Rid; public int Shown = -1; public bool Hidden;
    }
    readonly Dictionary<(MusouLooks.Look Look, long Cell), Far> _far = new();
    readonly Dictionary<MusouLooks.Look, int> _farPerLook = new(ReferenceEqualityComparer.Instance), _farBodiesPerLook = new(ReferenceEqualityComparer.Instance);
    /// <summary>The side of a far batch's cell (m, ours) and the margin round it a member may reach (a body's size, a big look's scale).</summary>
    public const float CellMetres = 32f, CellMargin = 4f;
    /// <summary>The far (baked) tier's share of the flinch's lean and shift (ours; <see cref="MusouOrkFlinchRules.FarLean"/>).</summary>
    public const float FarStrength = 1f;
    /// <summary>
    /// Item 7, P5 (owner 2026-12-01): the baked tier, and a rig without the flinch bones, lean about the feet only; the root's shift along the hit (0.12 m a light hit, 0.30 m at the 2.5 cap) slid
    /// the feet, which the simulation never moved. <c>--musou-old-ork-far</c> (or <c>--musou-old-ork-react</c>) restores the shift.
    /// </summary>
    public static bool OldFarShift => OldFarShiftArg;
    static readonly bool OldFarShiftArg = Array.IndexOf(OS.GetCmdlineUserArgs(), "--musou-old-ork-far") >= 0 || Array.IndexOf(OS.GetCmdlineUserArgs(), "--musou-old-ork-react") >= 0;
    /// <summary>
    /// crowd-smooth (2026-11-08, ours): a member drawn skinned stays skinned until this much past <see cref="CrowdLimits.NearMetres"/>, so one walking along the line does not swap between the
    /// skinned pose and the baked one frame by frame. <see cref="OldTierSwitch"/> (client <c>--musou-old-crowd-motion</c>): no hold.
    /// </summary>
    public const float SkinnedHoldMetres = 3f;
    /// <summary>Test aid: the tier switch before crowd-smooth (no <see cref="SkinnedHoldMetres"/>).</summary>
    public bool OldTierSwitch { get; set; }
    /// <summary>Test aid (warfront perf pass): <c>--crowd-no-shadow</c>, the far tier casts no shadows (to measure what the sun's cascades cost; the look changes, so it is not a default).</summary>
    /// <summary>The <c>--crowd-no-shadow</c> test aid, read once.</summary>
    public static readonly bool FarNoShadowFlag = Array.IndexOf(OS.GetCmdlineUserArgs(), "--crowd-no-shadow") >= 0;
    public static bool FarNoShadow { get; set; } = FarNoShadowFlag;
    /// <summary>Test aid: <c>--musou-crowd-one-batch</c>, one far batch per look over the whole crowd (before musou/perf-pass).</summary>
    public static bool OneBatch { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--musou-crowd-one-batch") >= 0;
    /// <summary>Far batches with members this frame (the profile's).</summary>
    public int FarBatches { get; private set; }

    /// <summary>
    /// Switch (warfront perf C3, 2026-11-30): <c>--old-crowd-batches</c>, the far batches' housekeeping of before: each batch's multimesh fetched from its node every frame, its instance count
    /// written every frame, an empty batch left in the scene drawing none, and two dictionaries counting each look's far members and bodies. By default the multimesh and its RID are held, the count
    /// is written when it changes, an empty batch's node is hidden (shown again when it fills), and the counts are dense per look. Read at each draw's start.
    /// </summary>
    public static bool OldCrowdBatches { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-crowd-batches") >= 0;
    /// <summary>Test aid (C3 proof): <c>--crowd-far-verify</c>, the old per-look counts kept beside the dense ones and compared at every far member; each batch's held multimesh, RID, engine instance count and drawn count checked every frame; the engine's buffer read back and compared every 30th frame. A report line every 5 s.</summary>
    public static readonly bool FarVerify = Array.IndexOf(OS.GetCmdlineUserArgs(), "--crowd-far-verify") >= 0;
    bool _batchesOld = true, _farVerify;
    static readonly bool Headless = DisplayServer.GetName() == "headless";
    readonly List<MusouLooks.Look> _denseLooks = new();
    int[] _denseMembers = new int[8], _denseBodies = new int[8], _typeDense = Array.Empty<int>();
    long _fvFrames, _fvCounts, _fvCountsBad, _fvBatches, _fvMeshBad, _fvInstancesBad, _fvDrawnBad, _fvBuffers, _fvFloatsBad, _fvUnavailable;
    ulong _fvPrinted;
    readonly List<int> _unused = new();
    bool _odd;

    /// <summary>Drawn last frame: skinned, by the vertex-animation tier, left out (over the caps or without a look); and the bodies kept.</summary>
    public int ShownSkinned { get; private set; }
    public int ShownVat { get; private set; }
    public int LeftOut { get; private set; }
    public int Bodies => _bodies.Count;
    /// <summary>The most bodies kept at once, and the bodies dropped younger than the corpse floor (the hard ceiling was full), since the start.</summary>
    public int BodiesMost { get; private set; }
    public int FloorBroken { get; private set; }
    /// <summary>
    /// Test aid: <c>--musou-old-corpses</c>, the bodies before the corpse floor (the owner, 2026-11-09): the oldest first out once <see cref="CrowdLimits.MaxBodies"/> are kept, and drawn within
    /// <see cref="Visible"/> and the look's vertex-animation cap like any member. Now a body is drawn past both (its own room) and none goes before the floor.
    /// </summary>
    public static bool OldCorpses { get; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--musou-old-corpses") >= 0;

    /// <summary>Test aid (<c>--musou-death-spike-test</c>): the worst ms since the last <see cref="Timing"/> of the bodies' step, the drawing, and skinned members built.</summary>
    double _stepWorst, _drawWorst; int _builtSince;
    public string Timing() { var s = $"bodies {_stepWorst:F1}, draw {_drawWorst:F1}, built {_builtSince}"; _stepWorst = _drawWorst = 0; _builtSince = 0; return s; }

    protected CrowdView(CrowdLimits limits, int visible) { Limits = limits; Visible = visible; }

    /// <summary>The types this crowd has (<see cref="Item.Type"/>).</summary>
    protected abstract IReadOnlyList<int> Types { get; }
    /// <summary>The look of a type (null: not built yet).</summary>
    protected abstract MusouLooks.Look? LookOf(int type);
    /// <summary>The first of the looks' extra death clips (-1: the crowd has none; <see cref="MusouVat.Start"/>).</summary>
    protected virtual int AltClipsFrom => -1;
    /// <summary>Whether a clip of this crowd's looks loops (otherwise it holds its last frame).</summary>
    protected abstract bool Loops(int clip);

    /// <summary>
    /// A member of this crowd has a skinned skeleton near: the place to give it its own pose. By default the item's clip at its time.
    /// An override must also override <see cref="ClipOnlyPose"/> to say false for the items it poses itself: where that says true (the default), C1/C2 pose the base clip-only pose directly and this method is not called.
    /// </summary>
    protected virtual void PoseSkinned(Skinned s, in Item it)
    {
        if (s.Look.Clips[it.Clip] is { } clip) Pose(s, clip, s.Look.SampleTime(it.Clip, ClipTime(clip, it.Clip, it.Time)));
    }

    /// <summary>
    /// C1: whether <see cref="PoseSkinned"/> for this item is the base's clip-only pose (the item's clip at its sampled time and nothing else), so an unchanged sample can skip it.
    /// A crowd that overrides <see cref="PoseSkinned"/> says false for the items its own pose draws (<see cref="GuardCrowd"/>: its living men).
    /// </summary>
    protected virtual bool ClipOnlyPose(in Item it) => true;

    /// <summary>
    /// Switch (warfront perf C1, 2026-11-30): <c>--old-crowd-pose</c> poses every due skinned member as before, also when its sampled pose is the one it holds. By default a due member
    /// whose clip-only pose (<see cref="ClipOnlyPose"/>) has the same clip and the same sampled time (bit for bit) as its last, with no flinch now or since, is not posed again.
    /// </summary>
    public static bool OldCrowdPose { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-crowd-pose") >= 0;
    /// <summary>Test aid (C1/C2 proof): <c>--crowd-pose-verify N</c>, every N-th drawn frame each due clip-only skinned member is posed the old way too and its bone poses compared bit for bit.</summary>
    static readonly int PoseVerifyEvery = Math.Max(0, CmdInt("--crowd-pose-verify") ?? 0);
    /// <summary>Due skinned members not posed again since the start (their sample was unchanged; the profile's).</summary>
    public long PosesSkipped { get; private set; }
    long _drawFrames, _verifyChecked, _verifySkipped, _verifyBones, _verifyMismatch, _verifyMembersBad;
    ulong _verifyPrinted;
    Transform3D[] _verifyBefore = Array.Empty<Transform3D>();

    static int? CmdInt(string flag)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, flag);
        return i >= 0 && i + 1 < a.Length && int.TryParse(a[i + 1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
    static bool SameBits(in Vector3 a, in Vector3 b) => SameBits(a.X, b.X) && SameBits(a.Y, b.Y) && SameBits(a.Z, b.Z);
    static bool SameBits(in Quaternion a, in Quaternion b) => SameBits(a.X, b.X) && SameBits(a.Y, b.Y) && SameBits(a.Z, b.Z) && SameBits(a.W, b.W);

    /// <summary>
    /// Switch (warfront perf C2, 2026-11-30): <c>--old-crowd-bones</c> writes all three bone setters of every bone at each clip-only pose, as before. By default a bone whose local pose is the one
    /// last written (bit for bit) is left alone, and of the others only the setters whose value changed are called (most bones keep their scale, many their position). <c>--crowd-pose-verify</c> proves it.
    /// </summary>
    public static bool OldCrowdBones { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-crowd-bones") >= 0;
    /// <summary>Bone setters called and left out by the changed-only pose since the start (the profile's).</summary>
    public long BoneSetsCalled { get; private set; }
    public long BoneSetsSkipped { get; private set; }

    /// <summary>
    /// A body plays <paramref name="clip"/> where the member was last seen, then sinks. <paramref name="from"/> (a member's key, or 0): the skinned skeleton drawing that key passes
    /// to the body (night batch 2026-11-06: a death that waited was drawn dying under the member's own key; its body keeps that skeleton instead of taking, or building, another).
    /// </summary>
    protected void AddBody(Vector3 position, float yaw, int type, int clip, float age = 0f, int from = 0)
    {
        MakeBodyRoom();
        _bodies.Add(new Body { Position = position, Yaw = yaw, Type = type, Clip = clip, Serial = ++_bodySerial, Age = age });
        KeepSkinned(from);
    }

    /// <summary>A body thrown by a blast: it leaves with <paramref name="velocity"/> (m/s, game space) tipping over about the one axis of <paramref name="spin"/> (rad/s, game space; <see cref="SmNet.Extras.Musou.MusouFling.Tumble"/>), plays its clip in the air, falls under gravity in one arc, stops at the walls (<see cref="SolidBetween"/>), lands without a bounce, rolls out of its tumble and slides to rest. It starts to sink only once it rests.</summary>
    protected void AddFlungBody(Vector3 position, float yaw, int type, int clip, Vector3 velocity, Vector3 spin, int from = 0, float age = 0f)
    {
        MakeBodyRoom();
        _bodies.Add(new Body { Position = position, Yaw = yaw, Type = type, Clip = clip, Serial = ++_bodySerial, Flung = true, Velocity = velocity, Spin = spin, Ground = position.Z, Age = age });
        KeepSkinned(from);
    }

    /// <summary>Room for one more body (the corpse floor, <see cref="SmNet.Extras.Musou.MusouCorpseRules.MakeRoom"/>): a body past the floor goes, or none and the pool grows.</summary>
    void MakeBodyRoom()
    {
        int drop = SmNet.Extras.Musou.MusouCorpseRules.MakeRoom(_bodies.Count, _ageOf ??= i => _bodies[i].Age + _bodies[i].Flight, Limits.MaxBodies, Limits.HardBodies, OldCorpses, out bool broken);
        if (drop >= 0) _bodies.RemoveAt(drop);
        if (broken) FloorBroken++;
        BodiesMost = Math.Max(BodiesMost, _bodies.Count + 1);
    }
    Func<int, float>? _ageOf;

    /// <summary>The skeleton drawing <paramref name="from"/> (0: none) passes to the body just added.</summary>
    void KeepSkinned(int from)
    {
        if (from != 0 && !_skinnedByKey.ContainsKey(-_bodySerial) && _skinnedByKey.Remove(from, out var s)) { s.Key = -_bodySerial; _skinnedByKey[-_bodySerial] = s; }
    }

    /// <summary>The distance to the first solid thing on the way from one point to another (null: clear, or no collision to ask). Set by the view.</summary>
    public Func<Vector3, Vector3, float?>? SolidBetween { get; set; }

    /// <summary>
    /// The ground's slide, the height a body turns about, how fast it rolls out of its tumble once down, and the most seconds in the air (ours, spec "Flung corpses"). Corpse arcs (the owner,
    /// 2026-11-08): no bounce (it lands and stays down), a wall stops the flat travel instead of throwing it back, and the air's gravity and tumble are <see cref="SmNet.Extras.Musou.MusouFling"/>'s.
    /// </summary>
    const float FlungSlide = 4f, FlungPivot = 0.9f, FlungRollOut = 6f, FlungMaxFlight = 8f;

    void StepFlung(Body b, float dt)
    {
        b.Flight += dt;
        var v = b.Velocity;
        var p = b.Position;
        bool air = p.Z > b.Ground + 0.001f || v.Z > 0f;
        if (air) v.Z -= SmNet.Extras.Musou.MusouFling.Gravity * dt;   // MusouFling.Fly: the flat velocity is not touched in the air
        p += v * dt;
        if (SolidBetween is { } solid)
        {
            var chest = b.Position + new Vector3(0f, 0f, FlungPivot);
            var along = new Vector3(v.X, v.Y, 0f) * dt;
            if (along.LengthSquared() > 1e-6f && solid(chest, chest + along) is not null) { v.X = 0f; v.Y = 0f; p.X = b.Position.X; p.Y = b.Position.Y; }   // a wall: stops, then drops straight down
            if (v.Z > 0f && solid(chest, chest + new Vector3(0f, 0f, v.Z * dt + 1f)) is not null) v.Z = 0f;   // a ceiling
            // The floor under the next place, wherever the body has gone: up a step, or none near (off a ledge, or high in the air) and it keeps falling.
            float top = MathF.Max(b.Position.Z, p.Z) + 0.25f, bottom = MathF.Min(b.Position.Z, p.Z) - 1.5f;
            b.Ground = solid(new Vector3(p.X, p.Y, top), new Vector3(p.X, p.Y, bottom)) is { } drop ? top - drop : bottom;
        }
        if (p.Z <= b.Ground)
        {
            p.Z = b.Ground;
            v.Z = 0f;   // corpse arcs: no bounce
            b.Landed = true;
            float keep = Mathf.Max(0f, 1f - FlungSlide * dt);   // sliding on the floor
            v.X *= keep; v.Y *= keep;
        }
        // One fixed axis, the angle from the flight time (no integrated spin to drift into a corkscrew); musou/perf-pass: normalised, as Godot's quaternion product throws on a turn "not normalized".
        if (b.Landed) b.Turn = b.Turn.Slerp(Quaternion.Identity, Mathf.Min(1f, FlungRollOut * dt)).Normalized();
        else if (b.Spin.LengthSquared() > 1e-6f) b.Turn = new Quaternion(b.Spin.Normalized(), SmNet.Extras.Musou.MusouFling.TumbleAngle(new System.Numerics.Vector3(b.Spin.X, b.Spin.Y, b.Spin.Z), b.Flight)).Normalized();
        b.Position = p; b.Velocity = v;
        b.Resting = (b.Landed && p.Z <= b.Ground + 0.01f && v.LengthSquared() < 0.05f) || b.Flight >= FlungMaxFlight;
    }

    /// <summary>Looks whose bake finished are uploaded once, then the far tier can use them. One bake per look, ever: a failure (nothing to bake, too large, an exception) leaves the look skinned for good.</summary>
    protected void UpkeepLooks(string log)
    {
        foreach (int type in Types)
            if (LookOf(type) is { } look)
            {
                if (look.Vat is null && look.Baking is null && !look.BakeFailed && !NoVat)
                {
                    look.Baking = MusouVat.Start(look.Assets, look.Clips, Loops, AltClipsFrom);
                    if (look.Baking is null) { look.BakeFailed = true; GD.Print($"{log}: {look.Name} has nothing to bake; skinned only"); }
                }
                if (look.Baking is { IsCompleted: true } done)
                {
                    look.Baking = null;
                    look.Vat = done.IsCompletedSuccessfully ? done.Result : null;
                    if (look.Vat is { } v) { MusouVat.Upload(v); GD.Print($"{log}: {look.Name} baked in {v.BakeMilliseconds:F0} ms ({v.Vertices} vertices, {v.Height} rows)"); }
                    else { look.BakeFailed = true; GD.Print($"{log}: {look.Name} not baked ({done.Exception?.GetBaseException().Message ?? $"over {MusouVat.MaxRows} rows"}); skinned only"); }
                }
            }
    }

    /// <summary>Ages the bodies and adds those left to <see cref="Items"/>.</summary>
    protected void AddBodyItems(Vector3 camera, float delta)
    {
        ulong started = ThreadClock.Mark();
        for (int i = _bodies.Count - 1; i >= 0; i--)
        {
            var b = _bodies[i];
            if (b.Flung && !b.Resting) StepFlung(b, delta);
            else b.Age += delta;
            if (b.Age > Limits.SinkAfter + Limits.SinkSeconds) { _bodies.RemoveAt(i); continue; }
        }
        for (int i = 0; i < _bodies.Count; i++)
        {
            var b = _bodies[i];
            float sink = b.Age <= Limits.SinkAfter ? 0f : (b.Age - Limits.SinkAfter) / Limits.SinkSeconds * Limits.SinkDepth;
            var at = b.Position;
            if (b.Flung) at += new Vector3(0f, 0f, FlungPivot) - b.Turn * new Vector3(0f, 0f, FlungPivot);   // tumbling about the chest, not the feet
            Items.Add(new Item { Key = -b.Serial, Type = b.Type, Position = at, Yaw = b.Yaw, Time = b.Age + b.Flight, Sink = sink, Clip = b.Clip, Distance = b.Position.DistanceTo(camera), Turn = b.Flung ? b.Turn : default });
        }
        _stepWorst = Math.Max(_stepWorst, ThreadClock.Ms(started));
    }

    /// <summary>Draws <see cref="Items"/>.</summary>
    /// <summary>Hysteresis at the clip tier's edge: an Ork already skinned keeps it while it is among the nearest <c>ClipNearest</c> + this many members (ours), so one stepping over the edge does not flip between baked and skinned.</summary>
    public const int ClipEdgeSlack = 10;

    protected void Draw(float delta)
    {
        ulong started = ThreadClock.Mark();
        _odd = !_odd;
        _drawFrames++;
        bool oldSort = OldCrowdSort;
        if (oldSort) Items.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        else SortOrder();   // C4: the same sort over an index array (_order); Items keeps its order

        bool anyVat = false;
        if (!NoVat) foreach (int type in Types) if (LookOf(type)?.Vat?.Mesh is not null) { anyVat = true; break; }
        int skinnedCap = anyVat ? Limits.MaxSkinned : Limits.FallbackSkinned;
        int visible = Math.Min(Visible, anyVat ? Visible : Limits.FallbackSkinned);

        foreach (var s in _skinned) s.Used = false;
        foreach (var f in _far.Values) f.Count = 0;
        _batchesOld = OldCrowdBatches;
        _farVerify = FarVerify && !_batchesOld;
        if (_batchesOld || _farVerify) { _farPerLook.Clear(); _farBodiesPerLook.Clear(); }
        if (!_batchesOld) BeginDense();
        int skinned = 0, vat = 0, left = 0, members = 0;
        for (int i = 0; i < Items.Count; i++)
        {
            var it = Items[oldSort ? i : _order[i]];
            var look = LookOf(it.Type);
            if (it.Key > 0) { bool hidden = false; ExecutionsHideEnemy(it.Key, it.Type, it.Position, it.Yaw, ref hidden); if (hidden) { left++; continue; } }   // EXECUTIONS-HOOK: a Warfront Ork playing an execution is drawn by its proxy (client/Extras/Executions)
            // The corpse floor (2026-11-09): a body (a negative key) is drawn whatever the members' count; Visible counts the living (and the dying) alone. --musou-old-corpses: every item counts.
            bool body = it.Key < 0 && !OldCorpses;
            if (look is null || (body ? false : (OldCorpses ? i : members++) >= visible)) { left++; continue; }
            // A look without a bake (failed, or not done yet) draws skinned at any distance, up to the fallback's cap.
            bool unbaked = look.Vat?.Mesh is null;
            bool near = it.Distance <= Limits.NearMetres || !OldTierSwitch && it.Distance <= Limits.NearMetres + SkinnedHoldMetres && _skinnedByKey.ContainsKey(it.Key);
            if (skinned < (unbaked ? Limits.FallbackSkinned : skinnedCap) && (near || unbaked) && TakeSkinned(it, look)) { skinned++; continue; }
            // Reaction clips (owner 2026-11-17: "the nearest 100 orks"): a baked Ork mid-flinch among the ClipNearest nearest members is posed skinned too, up to ClipSkinned in all, so it plays the rig's clips; it stays skinned while it is near (the hold above).
            if (!unbaked && !body && it.Kick.LengthSquared() > 1e-8f && members <= Limits.ClipNearest + (_skinnedByKey.ContainsKey(it.Key) ? ClipEdgeSlack : 0) && skinned < Limits.ClipSkinned && TakeSkinned(it, look)) { skinned++; continue; }
            if (look.Vat?.Mesh is not null && AddFar(look, it, body)) { vat++; continue; }
            left++;
        }
        // Free the skinned members not used this frame (kept in the pool, hidden).
        _unused.Clear();
        foreach (var (key, s) in _skinnedByKey) if (!s.Used) { s.Root.Visible = false; s.Key = int.MinValue; _unused.Add(key); }
        foreach (var key in _unused) _skinnedByKey.Remove(key);
        int batches = 0;
        foreach (var f in _far.Values)
        {
            if (_batchesOld)
            {
                if (f.Hidden) { f.Node.Visible = true; f.Hidden = false; }   // hidden by the new path before the switch was turned on (a runtime A/B)
                f.Node.Multimesh.VisibleInstanceCount = f.Count; f.Shown = f.Count;
                if (f.Count == 0) continue;
                batches++;
                RenderingServer.MultimeshSetBuffer(f.Node.Multimesh.GetRid(), f.Buffer);
                if (!f.Boxed && !OneBatch) Box(f);
                continue;
            }
            // C3: an empty batch draws nothing either way; hidden, the renderer does not cull, sort or submit it. The count is written when it changes.
            if (f.Count != f.Shown) { f.Mesh.VisibleInstanceCount = f.Count; f.Shown = f.Count; }
            if (f.Count == 0) { if (!f.Hidden) { f.Node.Visible = false; f.Hidden = true; } continue; }
            if (f.Hidden) { f.Node.Visible = true; f.Hidden = false; }
            batches++;
            RenderingServer.MultimeshSetBuffer(f.Rid, f.Buffer);
            if (!f.Boxed && !OneBatch) Box(f);
        }
        if (_farVerify) VerifyFar();
        FarBatches = batches;
        ShownSkinned = skinned; ShownVat = vat; LeftOut = left;
        PrintVerify();
        _drawWorst = Math.Max(_drawWorst, ThreadClock.Ms(started));
    }

    /// <summary>The skinned member drawing a key this frame, if any.</summary>
    protected Skinned? SkinnedOf(int key) => _skinnedByKey.TryGetValue(key, out var s) && s.Used ? s : null;

    /// <summary>Clip time for a non-looping clip in a state chain: the attack spans the wind-up, strike and recovery (ours: from the state's start).</summary>
    protected float ClipTime(HavokBoundAnimation clip, int index, float time) =>
        Loops(index) ? time % MathF.Max(clip.Animation.Duration, 1e-3f) : MathF.Min(time, clip.Animation.Duration);

    bool TakeSkinned(in Item it, MusouLooks.Look look)
    {
        if (!_skinnedByKey.TryGetValue(it.Key, out var s) || !ReferenceEquals(s.Look, look))
        {
            if (s is not null) { s.Root.Visible = false; s.Key = int.MinValue; _skinnedByKey.Remove(it.Key); }
            s = null;
            foreach (var c in _skinned) if (c.Key == int.MinValue && !c.Used && ReferenceEquals(c.Look, look)) { s = c; break; }
            if (s is null)
            {
                if (_skinned.Count >= Limits.PoolCeiling)
                {
                    // Pool full of other looks: rebuild a free one for this look.
                    Skinned? spare = null;
                    foreach (var c in _skinned) if (c.Key == int.MinValue && !c.Used) { spare = c; break; }
                    if (spare is null) return false;
                    _skinned.Remove(spare);
                    spare.Root.QueueFree();
                }
                s = Build(look);
                _skinned.Add(s);
                _builtSince++;
            }
            s.Key = it.Key; s.Clip = -1; s.Fresh = true;
            s.PosedClip = -1; s.BonesKnown = false;   // review L3: a reassigned member is posed in full once (no reliance on the skin a hidden node kept)
            _skinnedByKey[it.Key] = s;
        }
        s.Used = true;
        s.Root.Visible = true;
        bool kicked = it.Kick.LengthSquared() > 1e-8f;
        if (kicked && !s.FlinchResolved) { s.FlinchResolved = true; s.FlinchBones = MusouOrkFlinchPose.Resolve(s.Skeleton); }
        bool bones = kicked && s.FlinchBones is not null;
        var rootBasis = BasisOf(it);
        var rootAt = it.Position - new Vector3(0, 0, it.Sink);
        if (kicked && !bones) { var (lean, shift) = MusouOrkFlinchPose.WholeBody(it.Kick); rootBasis = lean * rootBasis; if (OldFarShift) rootAt += shift; }   // no bones to pose: the baked tier's lean (about the feet, P5)
        s.Root.Transform = new Transform3D(rootBasis.Scaled(Vector3.One * look.Scale), rootAt);
        // Beyond the half-rate distance every second frame, half the members on each (by the key's parity; the frames between keep the last pose); a changed clip poses at once.
        bool due = it.Clip != s.Clip || it.Distance <= Limits.HalfRateMetres || ((it.Key & 1) == 0) == _odd || bones || s.Flinched;   // a flinching Ork is posed every frame, and once more when it ends
        if (!due) return true;
        s.Clip = it.Clip;
        if (OldCrowdPose) { PoseSkinned(s, it); s.PosedClip = -1; s.BonesKnown = false; }
        else if (!bones && ClipOnlyPose(it) && s.Look.Clips[it.Clip] is { } clip)
        {
            // C1: the base pose (PoseSkinned's) unless the skeleton already holds it: same clip, same sampled time, nothing else written since (a flinch sets PosedClip -1, so it is posed once more when it ends).
            float t = s.Look.SampleTime(it.Clip, ClipTime(clip, it.Clip, it.Time));
            bool same = s.PosedClip == it.Clip && ReferenceEquals(s.PosedAnim, clip) && SameBits(s.PosedTime, t);
            if (same) PosesSkipped++;
            else if (OldCrowdBones) { Pose(s, clip, t); s.BonesKnown = false; }
            else PoseChanged(s, clip, t);   // C2
            s.PosedClip = it.Clip; s.PosedAnim = clip; s.PosedTime = t;
            if (PoseVerifyEvery > 0 && _drawFrames % PoseVerifyEvery == 0) VerifyPose(s, clip, t, same);
        }
        else { PoseSkinned(s, it); s.PosedClip = -1; s.BonesKnown = false; }
        if (bones) { PoseFlinch(s, it, new Basis(new Vector3(0, 0, 1), it.Yaw).Inverse() * it.Kick); s.PosedClip = -1; s.BonesKnown = false; }
        s.Flinched = bones;
        s.Fresh = false;
        return true;
    }

    /// <summary>
    /// <c>--crowd-pose-verify</c>: the member's bone poses as the new path left them, then the old path's full pose (every bone's three setters from the sample), and the two compared bit for bit
    /// (<see cref="Skeleton3D.GetBonePose"/>, all twelve floats a bone). Mismatches must be 0. The old pose stays written, which is the same pose when they match.
    /// </summary>
    void VerifyPose(Skinned s, HavokBoundAnimation clip, float t, bool skipped)
    {
        int n = s.Rest.Length;
        if (_verifyBefore.Length < n) _verifyBefore = new Transform3D[n];
        for (int b = 0; b < n; b++) _verifyBefore[b] = s.Skeleton.GetBonePose(b);
        PoseAll(s, clip, t);
        RecordPose(s);   // review L2: the full pose wrote every setter from _pose, so the changed-only record is that pose and stays known (N=1 exercises C2 too)
        int bad = 0;
        for (int b = 0; b < n; b++) if (!SameTransform(_verifyBefore[b], s.Skeleton.GetBonePose(b))) bad++;
        _verifyChecked++; if (skipped) _verifySkipped++;
        _verifyBones += n; _verifyMismatch += bad; if (bad > 0) _verifyMembersBad++;
    }

    static bool SameTransform(in Transform3D a, in Transform3D b) =>
        SameBits(a.Basis.X.X, b.Basis.X.X) && SameBits(a.Basis.X.Y, b.Basis.X.Y) && SameBits(a.Basis.X.Z, b.Basis.X.Z) &&
        SameBits(a.Basis.Y.X, b.Basis.Y.X) && SameBits(a.Basis.Y.Y, b.Basis.Y.Y) && SameBits(a.Basis.Y.Z, b.Basis.Y.Z) &&
        SameBits(a.Basis.Z.X, b.Basis.Z.X) && SameBits(a.Basis.Z.Y, b.Basis.Z.Y) && SameBits(a.Basis.Z.Z, b.Basis.Z.Z) &&
        SameBits(a.Origin.X, b.Origin.X) && SameBits(a.Origin.Y, b.Origin.Y) && SameBits(a.Origin.Z, b.Origin.Z);

    /// <summary>The verify modes' report line, at most every 5 s of wall time (and nothing without a verify mode).</summary>
    void PrintVerify()
    {
        if (PoseVerifyEvery <= 0) return;
        ulong now = Time.GetTicksMsec();
        if (now - _verifyPrinted < 5000) return;
        _verifyPrinted = now;
        GD.Print($"crowd pose verify: {Name} frames {_drawFrames}, members checked {_verifyChecked} (not posed again {_verifySkipped}), bones {_verifyBones}, mismatched bones {_verifyMismatch} in {_verifyMembersBad} members; skipped since the start {PosesSkipped}, bone setters called {BoneSetsCalled} left out {BoneSetsSkipped}");
    }

    /// <summary>The hit reaction laid over a skinned member's pose (<paramref name="kick"/> in the member's own frame): by default the procedural flinch (<see cref="MusouOrkFlinchPose.Apply"/>); the Musou crowd lays the rig's own reaction clips (owner 2026-11-17).</summary>
    protected virtual void PoseFlinch(Skinned s, in Item it, Vector3 kick) => MusouOrkFlinchPose.Apply(s.Skeleton, s.FlinchBones!, kick, s.Look.Scale);

    /// <summary>Pre-warm: builds one hidden skinned member of <paramref name="look"/> into the pool unless it already has <paramref name="target"/> (or the pool is at its ceiling), so a later promotion never builds a skeleton and meshes mid-fight. Returns the node built, or null.</summary>
    protected Skinned? Prewarm(MusouLooks.Look look, int target)
    {
        int have = 0;
        foreach (var c in _skinned) if (ReferenceEquals(c.Look, look)) have++;
        if (have >= target || _skinned.Count >= Limits.PoolCeiling) return null;
        var s = Build(look);
        s.Root.Visible = false;
        _skinned.Add(s);
        return s;
    }

    protected Skinned Build(MusouLooks.Look look)
    {
        var skeleton = look.Assets.Model.Rig.Skeleton;
        var root = new Node3D { Name = "Skinned" + _skinned.Count };
        var sk = new Skeleton3D { Name = "Skeleton" };
        root.AddChild(sk);
        var rest = new Transform3D[skeleton.BoneNames.Count];
        for (int i = 0; i < skeleton.BoneNames.Count; i++)
        {
            sk.AddBone(skeleton.BoneNames[i]);
            if (skeleton.Parents[i] >= 0) sk.SetBoneParent(i, skeleton.Parents[i]);
            rest[i] = MarineAssets.ToGodot(skeleton.ReferencePose[i]);
            sk.SetBoneRest(i, rest[i]);
        }
        sk.ResetBonePoses();
        foreach (var piece in look.Assets.Pieces)
        {
            var mesh = new MeshInstance3D { Name = piece.Name, Mesh = piece.Mesh, Skin = piece.Skin, Skeleton = new NodePath("..") };
            for (int i = 0; i < piece.Overrides.Count; i++) if (piece.Overrides[i] is { } m) mesh.SetSurfaceOverrideMaterial(i, m);
            sk.AddChild(mesh);
        }
        AddChild(root);
        return new Skinned { Root = root, Skeleton = sk, Look = look, Rest = rest };
    }

    /// <summary>The clip's pose at <paramref name="time"/> on the member's skeleton, every bone's position, rotation and scale written.</summary>
    protected void Pose(Skinned s, HavokBoundAnimation clip, float time) => PoseAll(s, clip, time);

    void PoseAll(Skinned s, HavokBoundAnimation clip, float time)
    {
        SamplePose(s, clip, time);
        for (int b = 0; b < _pose.Length; b++)
        {
            var t = _pose[b];
            s.Skeleton.SetBonePosePosition(b, t.Origin);
            s.Skeleton.SetBonePoseRotation(b, t.Basis.GetRotationQuaternion());
            s.Skeleton.SetBonePoseScale(b, t.Basis.Scale);
        }
    }

    /// <summary>C2's record set to what <see cref="PoseAll"/> just wrote from <c>_pose</c> (each value computed as <see cref="PoseAll"/> computes it): every bone known.</summary>
    void RecordPose(Skinned s)
    {
        int n = _pose.Length;
        if (s.LastPose is null || s.LastPose.Length != n) { s.LastPose = new Transform3D[n]; s.LastPos = new Vector3[n]; s.LastRot = new Quaternion[n]; s.LastScale = new Vector3[n]; }
        for (int b = 0; b < n; b++)
        {
            var t = _pose[b];
            s.LastPose[b] = t;
            s.LastPos![b] = t.Origin;
            s.LastRot![b] = t.Basis.GetRotationQuaternion();
            s.LastScale![b] = t.Basis.Scale;
        }
        s.BonesKnown = true;
    }

    /// <summary>The clip's local pose at <paramref name="time"/> for the member's bones, into <c>_pose</c> (the rest where the clip has no track, the root locked over the member's place).</summary>
    void SamplePose(Skinned s, HavokBoundAnimation clip, float time)
    {
        if (_sample.Length < clip.Animation.TrackCount) _sample = new HavokTransform[clip.Animation.TrackCount];   // grow-only
        clip.Animation.SampleInto(time, _sample);
        if (_pose.Length != s.Rest.Length) _pose = new Transform3D[s.Rest.Length];
        Array.Copy(s.Rest, _pose, s.Rest.Length);
        for (int k = 0; k < clip.Animation.TrackCount; k++)
        {
            int bone = clip.TrackToBone[k];
            if ((uint)bone < (uint)_pose.Length) _pose[bone] = MarineAssets.ToGodot(_sample[k]);
        }
        MusouVat.LockRoot(_pose, s.Rest);
    }

    /// <summary>
    /// C2: the same pose as <see cref="PoseAll"/>, with each setter called only for a value that differs from the one this pose last wrote (all of them when <see cref="Skinned.BonesKnown"/> is false).
    /// The values are computed exactly as <see cref="PoseAll"/> computes them; a setter left out leaves the engine with the same value it would have written.
    /// </summary>
    void PoseChanged(Skinned s, HavokBoundAnimation clip, float time)
    {
        SamplePose(s, clip, time);
        int n = _pose.Length;
        if (s.LastPose is null || s.LastPose.Length != n)
        {
            s.LastPose = new Transform3D[n]; s.LastPos = new Vector3[n]; s.LastRot = new Quaternion[n]; s.LastScale = new Vector3[n];
            s.BonesKnown = false;
        }
        bool known = s.BonesKnown;
        var lastPose = s.LastPose; var lastPos = s.LastPos!; var lastRot = s.LastRot!; var lastScale = s.LastScale!;
        var sk = s.Skeleton;
        int called = 0;
        for (int b = 0; b < n; b++)
        {
            var t = _pose[b];
            if (known && SameTransform(t, lastPose[b])) continue;   // the bone's pose as last written: all three values the same
            lastPose[b] = t;
            var o = t.Origin;
            var q = t.Basis.GetRotationQuaternion();
            var scale = t.Basis.Scale;
            if (!known || !SameBits(o, lastPos[b])) { sk.SetBonePosePosition(b, o); lastPos[b] = o; called++; }
            if (!known || !SameBits(q, lastRot[b])) { sk.SetBonePoseRotation(b, q); lastRot[b] = q; called++; }
            if (!known || !SameBits(scale, lastScale[b])) { sk.SetBonePoseScale(b, scale); lastScale[b] = scale; called++; }
        }
        s.BonesKnown = true;
        BoneSetsCalled += called;
        BoneSetsSkipped += 3L * n - called;
    }

    /// <summary>The clip's local pose at <paramref name="time"/> into <paramref name="into"/> (the rest where it has no track; the root's flat travel locked, as <see cref="Pose"/>).</summary>
    protected void SampleLocal(Skinned s, HavokBoundAnimation clip, float time, Transform3D[] into)
    {
        if (_sample.Length < clip.Animation.TrackCount) _sample = new HavokTransform[clip.Animation.TrackCount];   // grow-only
        clip.Animation.SampleInto(time, _sample);
        Array.Copy(s.Rest, into, Math.Min(s.Rest.Length, into.Length));
        for (int k = 0; k < clip.Animation.TrackCount; k++)
        {
            int bone = clip.TrackToBone[k];
            if ((uint)bone < (uint)into.Length) into[bone] = MarineAssets.ToGodot(_sample[k]);
        }
        MusouVat.LockRoot(into, s.Rest);
    }

    /// <summary>Sets the skeleton to <paramref name="pose"/>; with <paramref name="fromPosition"/> / <paramref name="fromRotation"/> the share <paramref name="weight"/> of the way from that pose to it (positions lerped, rotations slerped).</summary>
    protected static void SetPose(Skinned s, Transform3D[] pose, Vector3[]? fromPosition = null, Quaternion[]? fromRotation = null, float weight = 1f)
    {
        bool blend = fromPosition is not null && fromRotation is not null && weight < 1f;
        for (int b = 0; b < pose.Length && b < s.Skeleton.GetBoneCount(); b++)
        {
            var t = pose[b];
            var q = t.Basis.GetRotationQuaternion();
            var p = t.Origin;
            if (blend && b < fromPosition!.Length) { p = fromPosition[b].Lerp(p, weight); q = fromRotation![b].Slerp(q, weight); }
            s.Skeleton.SetBonePosePosition(b, p);
            s.Skeleton.SetBonePoseRotation(b, q);
            s.Skeleton.SetBonePoseScale(b, t.Basis.Scale);
        }
    }

    /// <summary>The skeleton's current local pose (what was drawn last), into the arrays (made or grown as needed).</summary>
    protected static void CapturePose(Skinned s, ref Vector3[]? positions, ref Quaternion[]? rotations)
    {
        int n = s.Skeleton.GetBoneCount();
        if (positions is null || positions.Length != n) positions = new Vector3[n];
        if (rotations is null || rotations.Length != n) rotations = new Quaternion[n];
        for (int b = 0; b < n; b++) { positions[b] = s.Skeleton.GetBonePosePosition(b); rotations[b] = s.Skeleton.GetBonePoseRotation(b); }
    }

    /// <summary>Blends the skeleton's current pose from the captured one by <paramref name="weight"/> (0: the captured pose, 1: the current one).</summary>
    protected static void BlendFrom(Skinned s, Vector3[] positions, Quaternion[] rotations, float weight)
    {
        if (weight >= 1f) return;
        int n = Math.Min(s.Skeleton.GetBoneCount(), positions.Length);
        for (int b = 0; b < n; b++)
        {
            s.Skeleton.SetBonePosePosition(b, positions[b].Lerp(s.Skeleton.GetBonePosePosition(b), weight));
            s.Skeleton.SetBonePoseRotation(b, rotations[b].Slerp(s.Skeleton.GetBonePoseRotation(b), weight));
        }
    }

    static Basis BasisOf(in Item it)
    {
        var yaw = new Basis(new Vector3(0, 0, 1), it.Yaw);
        return it.Turn.W == 0f && it.Turn.X == 0f && it.Turn.Y == 0f && it.Turn.Z == 0f ? yaw : new Basis(it.Turn) * yaw;
    }

    static long CellOf(Vector3 p) => ((long)Mathf.FloorToInt(p.X / CellMetres) << 32) | (uint)Mathf.FloorToInt(p.Y / CellMetres);

    /// <summary>A cell batch's box: its cell, the margin round it, and the heights its members have stood at (game space, the node's own); set again when a member stands higher or lower.</summary>
    static void Box(Far f)
    {
        f.Boxed = true;
        float x0 = (int)(f.Cell >> 32) * CellMetres, y0 = (int)(uint)f.Cell * CellMetres;
        f.Mesh.CustomAabb = new Aabb(new Vector3(x0 - CellMargin, y0 - CellMargin, f.Low - CellMargin), new Vector3(CellMetres + 2f * CellMargin, CellMetres + 2f * CellMargin, f.High - f.Low + 2f * CellMargin));
    }

    bool AddFar(MusouLooks.Look look, in Item it, bool body = false)
    {
        // The corpse floor (2026-11-09): the bodies have a count (and room) of their own beside the members' cap, so neither crowds the other out.
        var counts = body ? _farBodiesPerLook : _farPerLook;
        int perLook = 0, dense = -1, oldPerLook = 0;
        if (!_batchesOld)
        {
            dense = (uint)it.Type < (uint)_typeDense.Length ? _typeDense[it.Type] : -1;   // C3: the look's dense index (by its type; checked, else found)
            if (dense < 0 || !ReferenceEquals(_denseLooks[dense], look)) dense = DenseOf(look);
            perLook = body ? _denseBodies[dense] : _denseMembers[dense];
        }
        if (_batchesOld || _farVerify)
        {
            oldPerLook = counts.GetValueOrDefault(look);
            if (_batchesOld) perLook = oldPerLook;
            else { _fvCounts++; if (oldPerLook != perLook) _fvCountsBad++; }
        }
        if (perLook >= (body ? Limits.HardBodies : Limits.MaxVat)) return false;
        long cell = OneBatch ? long.MinValue : CellOf(it.Position);   // one batch: a key no cell has
        if (!_far.TryGetValue((look, cell), out var f))
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = look.Vat!.Mesh };
            var node = new MultiMeshInstance3D { Name = $"Far {look.Name} {cell:X}", Multimesh = mm, ExtraCullMargin = 4f };
            if (FarNoShadow) node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            AddChild(node);
            _far[(look, cell)] = f = new Far { Look = look, Node = node, Cell = cell, Mesh = mm, Rid = mm.GetRid() };
        }
        if (f.Count >= f.Capacity)
        {
            // Grown by doubling (one batch per look: its whole cap at once, as before); a new instance count clears the buffer, which is written again below and uploaded whole.
            int most = Limits.MaxVat + (OldCorpses ? 0 : Limits.HardBodies);
            int capacity = OneBatch ? most : Math.Min(most, Math.Max(32, f.Capacity * 2));
            var buffer = new float[capacity * 16];
            Array.Copy(f.Buffer, buffer, f.Count * 16);
            f.Buffer = buffer; f.Capacity = capacity;
            f.Mesh.InstanceCount = capacity;
            f.Shown = -2;   // C3: a new instance count may reset the engine's visible count; written again below
        }
        if (!OneBatch && (it.Position.Z < f.Low || it.Position.Z > f.High)) { f.Low = MathF.Min(f.Low, it.Position.Z); f.High = MathF.Max(f.High, it.Position.Z); f.Boxed = false; }
        if (_batchesOld || _farVerify) counts[look] = oldPerLook + 1;
        if (!_batchesOld) { if (body) _denseBodies[dense]++; else _denseMembers[dense]++; }
        var vat = look.Vat!;
        var (r0, r1, blend) = MusouVat.FramesAt(vat.Clips[it.Clip], look.SampleTime(it.Clip, it.Time));
        var basisYaw = BasisOf(it);
        var o = it.Position;
        if (it.Kick.LengthSquared() > 1e-8f) { var (lean, shift) = MusouOrkFlinchPose.WholeBody(it.Kick, FarStrength); basisYaw = lean * basisYaw; if (OldFarShift) o += shift; }   // the baked tier's lean about the feet (P5: no root shift; --musou-old-ork-far: the jolt as well)
        var basis = basisYaw.Scaled(Vector3.One * look.Scale);
        int at = f.Count * 16;
        var buf = f.Buffer;
        buf[at] = basis.X.X; buf[at + 1] = basis.Y.X; buf[at + 2] = basis.Z.X; buf[at + 3] = o.X;
        buf[at + 4] = basis.X.Y; buf[at + 5] = basis.Y.Y; buf[at + 6] = basis.Z.Y; buf[at + 7] = o.Y;
        buf[at + 8] = basis.X.Z; buf[at + 9] = basis.Y.Z; buf[at + 10] = basis.Z.Z; buf[at + 11] = o.Z;
        buf[at + 12] = r0; buf[at + 13] = r1; buf[at + 14] = blend; buf[at + 15] = it.Sink / look.Scale;
        f.Count++;
        return true;
    }

    /// <summary>
    /// Switch (warfront perf C4, 2026-11-30): <c>--old-crowd-sort</c> sorts <see cref="Items"/> themselves by distance, as before (68-byte items moved). By default an array of their indices is sorted
    /// by the same comparison of the same distances with the same sort (the runtime's introspective sort for a comparison delegate), which gives the same order, ties included, and the draw walks it.
    /// <c>--crowd-sort-verify</c> sorts a copy the old way every frame and compares the two orders item for item. Read at each draw's start.
    /// </summary>
    public static bool OldCrowdSort { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-crowd-sort") >= 0;
    /// <summary>Test aid (C4 proof): <c>--crowd-sort-verify</c>, see <see cref="OldCrowdSort"/>; a report line every 5 s.</summary>
    public static readonly bool SortVerify = Array.IndexOf(OS.GetCmdlineUserArgs(), "--crowd-sort-verify") >= 0;
    int[] _order = Array.Empty<int>();
    float[] _orderDistance = Array.Empty<float>();
    Comparison<int>? _byDistance;
    readonly List<Item> _sortCheck = new();
    long _svFrames, _svItems, _svBad, _svFramesBad;
    ulong _svPrinted;

    /// <summary>C4: <c>_order</c> holds the indices of <see cref="Items"/> nearest first, as <c>Items.Sort</c> by distance would order them.</summary>
    void SortOrder()
    {
        int n = Items.Count;
        if (_order.Length < n) { int size = Math.Max(n, _order.Length * 2); _order = new int[size]; _orderDistance = new float[size]; }
        var items = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Items);
        for (int i = 0; i < n; i++) { _order[i] = i; _orderDistance[i] = items[i].Distance; }
        _byDistance ??= (a, b) => _orderDistance[a].CompareTo(_orderDistance[b]);
        new Span<int>(_order, 0, n).Sort(_byDistance);
        if (!SortVerify) return;
        _sortCheck.Clear();
        _sortCheck.AddRange(Items);
        _sortCheck.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        int bad = 0;
        for (int k = 0; k < n; k++) if (!SameItem(_sortCheck[k], items[_order[k]])) bad++;
        _svFrames++; _svItems += n; _svBad += bad; if (bad > 0) _svFramesBad++;
        ulong now = Time.GetTicksMsec();
        if (now - _svPrinted < 5000) return;
        _svPrinted = now;
        GD.Print($"crowd sort verify: {Name} frames {_svFrames}, items {_svItems}, positions mismatched {_svBad} in {_svFramesBad} frames");
    }

    /// <summary>C3: the frame's dense per-look counts, zeroed, and each type's look index (from <see cref="LookOf"/>, which the frame's upkeep has already asked for every type).</summary>
    void BeginDense()
    {
        _denseLooks.Clear();
        var types = Types;
        int top = 0;
        for (int i = 0; i < types.Count; i++) top = Math.Max(top, types[i] + 1);   // review N3: indexed, no boxed enumerator per draw
        if (_typeDense.Length < top) _typeDense = new int[top];
        Array.Fill(_typeDense, -1);
        for (int i = 0; i < types.Count; i++) { int t = types[i]; if (t >= 0 && LookOf(t) is { } look) _typeDense[t] = DenseOf(look); }
    }

    int DenseOf(MusouLooks.Look look)
    {
        for (int i = 0; i < _denseLooks.Count; i++) if (ReferenceEquals(_denseLooks[i], look)) return i;
        int n = _denseLooks.Count;
        _denseLooks.Add(look);
        if (n >= _denseMembers.Length) { Array.Resize(ref _denseMembers, n * 2); Array.Resize(ref _denseBodies, n * 2); }
        _denseMembers[n] = 0; _denseBodies[n] = 0;
        return n;
    }

    /// <summary>
    /// <c>--crowd-far-verify</c>: each batch as the old housekeeping would leave it. The held multimesh is the node's and its RID the multimesh's; the engine's visible instance count is the batch's
    /// count wherever it has members; what the batch draws (none while hidden) is its count; every 30th frame the engine's buffer is read back and its used floats compared with the batch's bit for bit.
    /// </summary>
    void VerifyFar()
    {
        _fvFrames++;
        bool readBack = _fvFrames % 30 == 0;
        bool engineSide = !Headless;   // headless, the dummy renderer keeps no multimesh state to read back: the engine checks are left out (and the line says so)
        foreach (var f in _far.Values)
        {
            _fvBatches++;
            if (!ReferenceEquals(f.Node.Multimesh, f.Mesh) || f.Mesh.GetRid() != f.Rid) _fvMeshBad++;
            if (!engineSide)
            {
                // What the old housekeeping drew (the count it wrote) against what the new one draws (none while hidden), from the resource's own count.
                int written = f.Mesh.VisibleInstanceCount;
                if ((f.Node.Visible ? written : 0) != f.Count) _fvDrawnBad++;
                continue;
            }
            int engine = RenderingServer.MultimeshGetVisibleInstances(f.Rid);
            if (f.Count > 0 && engine != f.Count) _fvInstancesBad++;
            int drawn = f.Node.Visible ? (engine < 0 ? f.Capacity : engine) : 0;
            if (drawn != f.Count) _fvDrawnBad++;
            if (!readBack || f.Count == 0) continue;
            var got = RenderingServer.MultimeshGetBuffer(f.Rid);
            _fvBuffers++;
            if (got.Length < f.Count * 16) { _fvUnavailable++; continue; }
            for (int k = 0; k < f.Count * 16; k++) if (!SameBits(got[k], f.Buffer[k])) _fvFloatsBad++;
        }
        ulong now = Time.GetTicksMsec();
        if (now - _fvPrinted < 5000) return;
        _fvPrinted = now;
        GD.Print($"crowd far verify: {Name}{(engineSide ? "" : " (headless: engine count and buffer read-back left out)")} frames {_fvFrames}, far members counted {_fvCounts} (count mismatched {_fvCountsBad}), batches checked {_fvBatches} (mesh or RID mismatched {_fvMeshBad}, engine count mismatched {_fvInstancesBad}, drawn count mismatched {_fvDrawnBad}), buffers read back {_fvBuffers} (floats mismatched {_fvFloatsBad}, not readable {_fvUnavailable})");
    }

    /// <summary>Executions X5 (client/Extras/Executions/CrowdView.Executions.cs): <paramref name="hide"/> set for a member whose execution proxy draws it.</summary>
    partial void ExecutionsHideEnemy(int id, int type, Vector3 position, float yaw, ref bool hide);
}

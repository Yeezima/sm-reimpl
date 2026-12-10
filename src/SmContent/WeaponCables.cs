using System.Numerics;

namespace SmContent;

/// <summary>
/// heavy-cables-1210 (owner, 2026-12-10, card "Bent along a path"): the heavy weapons' cables and the heavy bolter's ammunition belt (the type-2 blocks <see cref="WeaponPart.Simulated"/>:
/// <c>plasmacannon_mp_basic</c> and <c>lascannon_mp_basic</c> <c>GEO_cable</c>, <c>heavybolter_mp_basic</c> <c>GEO_belt</c>) are bent each frame along a smooth curve from the weapon to the
/// backpack instead of being drawn rigid in their bind pose. The original simulates them (the <c>*_sim</c> siblings, data not decoded); **ours** bends them along a path.
/// <para>
/// <see cref="CableRest"/> reads a cable's rest shape once: its centreline (samples along the strand, index 0 at the weapon end) and the rest frame at each sample, and binds every vertex
/// to the two samples around it. <see cref="CableSolver"/> places the samples each frame: the weapon end rides the weapon, the pack end rides the backpack, the samples between are blended from
/// the two (so the bind pose reproduces the model's own drape), slack becomes sag, too much length is pulled toward the chord, and the curve is pushed outside the body's capsules (arms,
/// shoulder pads, torso, thighs). Engine-free; the client turns the samples into bones of a skin (<c>client/WeaponRig.Cables.cs</c>).
/// </para>
/// </summary>
public static class WeaponCables
{
    /// <summary>Samples (bones) along a cable: 32 (ours; about 6-8 cm apart on the 2-2.6 m cables).</summary>
    public const int Samples = 32;
    /// <summary>Cell size (m) for the first guess of the centreline (ours): larger than the gap between the lascannon's two parallel tubes, smaller than the cable's own loops.</summary>
    public const float CellSize = 0.06f;
    /// <summary>Arc length (m) from each end over which the capsule push fades in (ours): within it the cable rides its weapon or pack, at it and beyond it is pushed fully.</summary>
    public const float EndRide = 0.15f;

    /// <summary>
    /// The body capsules (ours, measured on the default multiplayer armour <c>sm_armour_mp_basic</c> in the bind pose: about the 75th percentile of the vertices' distance from each
    /// bone segment, spec "Heavy weapon cables"): bone names and, for the shoulder pads, points in the bind pose's model space (Z up, metres; mirrored for the left side).
    /// </summary>
    public static readonly IReadOnlyList<CapsuleSpec> Body =
    [
        new("torso", "RIG_Pelvis", null, "RIG_NeckA", null, 0.27f),
        new("right upper arm", "RIG_R_UpperArm", null, "RIG_R_Forearm", null, 0.11f),
        new("left upper arm", "RIG_L_UpperArm", null, "RIG_L_Forearm", null, 0.11f),
        new("right forearm", "RIG_R_Forearm", null, "RIG_R_Hand", null, 0.12f),
        new("left forearm", "RIG_L_Forearm", null, "RIG_L_Hand", null, 0.12f),
        new("right hand", "RIG_R_Hand", null, "RIG_R_Finger11", null, 0.07f),
        new("left hand", "RIG_L_Hand", null, "RIG_L_Finger11", null, 0.07f),
        new("right shoulder pad", "RIG_R_ShoulderPad", new Vector3(0.435f, -0.085f, 1.90f), "RIG_R_ShoulderPad", new Vector3(0.435f, -0.085f, 1.80f), 0.22f),
        new("left shoulder pad", "RIG_L_ShoulderPad", new Vector3(-0.435f, -0.085f, 1.90f), "RIG_L_ShoulderPad", new Vector3(-0.435f, -0.085f, 1.80f), 0.22f),
        new("right thigh", "RIG_R_Thigh", null, "RIG_R_Calf", null, 0.16f),
        new("left thigh", "RIG_L_Thigh", null, "RIG_L_Calf", null, 0.16f),
    ];

    /// <summary>The bone the heavy classes' backpacks follow (every Devastator weapon pack and the Havoc's pack are rigid on it: their object trees, checked 2026-12-10).</summary>
    public const string PackBone = "RIG_SpineD";
    /// <summary>The bone whose height is the hip for the hip-height loop (<see cref="CableTuning.MaxLift"/>), and the marine's centre for <see cref="CableCulling"/>.</summary>
    public const string HipBone = "RIG_Pelvis";

    /// <summary>
    /// The node name of a character's bent cable (its small skeleton under the character's skeleton). It starts <c>Weapon_</c> on purpose: every walk over a character's nodes that leaves
    /// the weapons alone (the Executions overshield shell's <c>OvershieldCoverage.Weapon</c>) skips it as it skips the weapon itself (heavy-cables-1210 review B1).
    /// </summary>
    public static string NodeName(string role, string visual) => $"Weapon_{role}_{visual}_Cable";
}

/// <summary>
/// Which marines' cables are bent this frame (owner, 2026-12-10, card "Skip off-screen, thin far"; spec "Heavy weapon cables"; kind ours): a marine off screen does not bend his cable,
/// one farther than <see cref="NearDistance"/> from the camera bends it every <see cref="FarInterval"/>-th frame (staggered by marine), the close ones every frame as before. A cable not
/// bent this frame keeps its last shape in the marine's own space, so it still travels and turns with him.
/// </summary>
public static class CableCulling
{
    /// <summary>The room (m) round the frustum within which a marine still counts as on screen (his cable can reach past his origin; ours).</summary>
    public const float FrustumMargin = 3f;
    /// <summary>Within this distance (m) from the camera a cable is bent every frame (owner: "about 30 m").</summary>
    public const float NearDistance = 30f;
    /// <summary>Beyond <see cref="NearDistance"/>: bent every this many frames (ours).</summary>
    public const int FarInterval = 3;

    /// <summary>
    /// Whether a point in the camera's space (Godot's: -Z forward, +X right, +Y up) is inside a perspective frustum with the given half-angle tangents, grown by
    /// <paramref name="margin"/> (m) on every side plane and behind the eye.
    /// </summary>
    public static bool InView(Vector3 p, float tanHalfX, float tanHalfY, float margin)
    {
        if (!float.IsFinite(p.X + p.Y + p.Z)) return true;
        float depth = -p.Z;
        if (depth < -margin) return false;
        if ((MathF.Abs(p.X) - depth * tanHalfX) / MathF.Sqrt(1f + tanHalfX * tanHalfX) > margin) return false;
        if ((MathF.Abs(p.Y) - depth * tanHalfY) / MathF.Sqrt(1f + tanHalfY * tanHalfY) > margin) return false;
        return true;
    }

    /// <summary>Whether a cable at <paramref name="distance"/> (m) from the camera is bent on process frame <paramref name="frame"/>; <paramref name="stagger"/> spreads the far ones over the frames.</summary>
    public static bool Due(float distance, ulong frame, int stagger) =>
        !(distance > NearDistance) || (frame + (ulong)Math.Max(0, stagger)) % FarInterval == 0;
}

/// <summary>
/// One body capsule: its ends follow <paramref name="BoneA"/> and <paramref name="BoneB"/>, at the bone's origin (null point) or at a point given in the bind pose's model space
/// (carried by that bone from the bind pose).
/// </summary>
public sealed record CapsuleSpec(string Label, string BoneA, Vector3? BindA, string BoneB, Vector3? BindB, float Radius);

/// <summary>A body capsule the cable stays outside: the segment <see cref="A"/>-<see cref="B"/> (a sphere when they are equal) and its radius, in the solver's space.</summary>
public readonly record struct CableCapsule(Vector3 A, Vector3 B, float Radius);

/// <summary>The solver's tuning (spec "Heavy weapon cables"; kind ours).</summary>
/// <param name="MaxStretch">How much longer than its rest length the curve may become before it is pulled toward the straight line between its ends (0.05: 5%); the sag for slack is held to it too.</param>
/// <param name="MaxSag">The most the slack's sag may hang down (m).</param>
/// <param name="Clearance">Extra room (m) kept between the cable's surface and a capsule.</param>
/// <param name="Iterations">Push-out and smoothing rounds.</param>
/// <param name="SagRamp">The slack (as a fraction of the rest length) over which the sag fades in smoothly from none (0.03: about 7 cm on these cables), so a pose near the rest length does not pump the loop.</param>
/// <param name="MaxLift">The hip-height loop (owner, 2026-12-10, "Good, shorter loop"): how far (0 to 1) the curve may be pulled toward the straight line between its ends to lift its lowest point to the hip.</param>
/// <param name="HipOffset">Where the loop's lowest point is lifted to (m above the hip height the caller gives: the pelvis bone's height).</param>
public readonly record struct CableTuning(float MaxStretch, float MaxSag, float Clearance, int Iterations, float SagRamp = 0.03f, float MaxLift = 0.85f, float HipOffset = 0f)
{
    public static readonly CableTuning Default = new(0.05f, 0.25f, 0.01f, 3, 0.03f, 0.85f, 0f);
}

/// <summary>
/// The rest shape of one cable (its vertices in the weapon's root space): <see cref="Positions"/> and <see cref="Rotations"/> of the samples along its centreline from the weapon end
/// (index 0) to the pack end, and per vertex the lower sample and the weight of the next one. Built once per model.
/// </summary>
public sealed class CableRest
{
    /// <summary>The samples' positions (weapon root space).</summary>
    public Vector3[] Positions { get; }
    /// <summary>The samples' frames: local +X along the cable toward the pack end.</summary>
    public Quaternion[] Rotations { get; }
    /// <summary>Arc length (m) at each sample; the last is <see cref="Length"/>.</summary>
    public float[] Arc { get; }
    public float Length => Arc[^1];
    /// <summary>The cross-section's radius (m): the 90th percentile of the vertices' distance from the centreline.</summary>
    public float Radius { get; }
    /// <summary>Per vertex: the sample before it.</summary>
    public int[] VertexSample { get; }
    /// <summary>Per vertex: the weight of the sample after <see cref="VertexSample"/> (0 to 1).</summary>
    public float[] VertexWeight { get; }
    /// <summary>The largest distance (m) of a vertex from where the two samples' rest frames carry it (0 when the binding reproduces the rest shape; a check).</summary>
    public float MaxRestError { get; }

    public int Count => Positions.Length;

    CableRest(Vector3[] positions, Quaternion[] rotations, float[] arc, float radius, int[] vertexSample, float[] vertexWeight, float maxRestError)
    {
        Positions = positions; Rotations = rotations; Arc = arc; Radius = radius; VertexSample = vertexSample; VertexWeight = vertexWeight; MaxRestError = maxRestError;
    }

    /// <summary>
    /// Reads the rest shape of a cable from its vertices (weapon root space, every surface of the cable together). The end nearer <paramref name="weaponBody"/> (the weapon's other visible
    /// vertices; empty: the first vertex's end) becomes sample 0. Null when the vertices do not make a strand (fewer than 8, or shorter than 0.2 m).
    /// </summary>
    public static CableRest? Analyse(ReadOnlySpan<Vector3> vertices, ReadOnlySpan<Vector3> weaponBody, int samples = WeaponCables.Samples, float cell = WeaponCables.CellSize)
    {
        if (vertices.Length < 8 || samples < 4) return null;
        // 1. Cell centroids, then the path between the two far ends through the cells, preferring short hops (cost (d/cell)^4): the lascannon's twin tubes share cells, the belt's
        // separate links are bridged, and the cable's own loops (more than ~0.12 m apart) are not short-cut.
        var cells = new Dictionary<(int, int, int), (Vector3 Sum, int Count)>();
        foreach (var v in vertices)
        {
            var key = ((int)MathF.Floor(v.X / cell), (int)MathF.Floor(v.Y / cell), (int)MathF.Floor(v.Z / cell));
            cells[key] = cells.TryGetValue(key, out var c) ? (c.Sum + v, c.Count + 1) : (v, 1);
        }
        var centres = cells.Values.Select(c => c.Sum / c.Count).ToArray();
        if (centres.Length < 2) return null;
        int a = Farthest(centres, 0, cell, out _);
        int b = Farthest(centres, a, cell, out var previous);
        var path = new List<Vector3>();
        for (int i = b; i >= 0; i = previous[i]) path.Add(centres[i]);
        path.Reverse();   // from a to b
        var line = Resample(path, samples);
        if (PolylineLength(line) < 0.2f) return null;

        // 2. Refine: project every vertex onto the line, average them per sample, smooth, resample; the ends are the end rings' centres.
        var t = new float[vertices.Length];
        for (int round = 0; round < 4; round++)
        {
            var arc = Arcs(line);
            float length = arc[^1];
            for (int v = 0; v < vertices.Length; v++) t[v] = Project(line, arc, vertices[v]);
            var sum = new Vector3[samples];
            var weight = new float[samples];
            float step = length / (samples - 1);
            for (int v = 0; v < vertices.Length; v++)
            {
                float u = t[v] / step;
                int k = Math.Clamp((int)MathF.Floor(u), 0, samples - 2);
                float f = Math.Clamp(u - k, 0f, 1f);
                sum[k] += vertices[v] * (1f - f); weight[k] += 1f - f;
                sum[k + 1] += vertices[v] * f; weight[k + 1] += f;
            }
            var next = new Vector3[samples];
            for (int k = 0; k < samples; k++) next[k] = weight[k] > 1e-4f ? sum[k] / weight[k] : line[k];
            next[0] = EndCentre(vertices, t, false, line[0]);
            next[^1] = EndCentre(vertices, t, true, line[^1]);
            for (int k = 1; k < samples - 1; k++) line[k] = 0.5f * next[k] + 0.25f * (next[k - 1] + next[k + 1]);
            line[0] = next[0]; line[^1] = next[^1];
            line = Resample(line, samples);
        }

        // 3. The weapon end first.
        if (weaponBody.Length > 0 && NearestDistance(weaponBody, line[^1]) < NearestDistance(weaponBody, line[0])) Array.Reverse(line);
        var arcs = Arcs(line);
        float total = arcs[^1];
        if (total < 0.2f) return null;

        // 4. Rest frames: +X along the strand, the normal carried along with the least turn.
        var rotations = Frames(line);

        // 5. Bind every vertex to the samples around its projection; measure the cross-section and how well the binding reproduces the rest shape.
        var sampleOf = new int[vertices.Length];
        var weightOf = new float[vertices.Length];
        var distances = new float[vertices.Length];
        float stepLen = total / (samples - 1);
        float maxError = 0f;
        for (int v = 0; v < vertices.Length; v++)
        {
            float s = Project(line, arcs, vertices[v]);
            float u = s / stepLen;
            int k = Math.Clamp((int)MathF.Floor(u), 0, samples - 2);
            float f = Math.Clamp(u - k, 0f, 1f);
            sampleOf[v] = k; weightOf[v] = f;
            var onLine = Vector3.Lerp(line[k], line[k + 1], f);
            distances[v] = Vector3.Distance(vertices[v], onLine);
            // The skin's reconstruction in the rest pose: both samples' frames carry the vertex exactly, so the blend does too (checked, not assumed).
            var local0 = Vector3.Transform(vertices[v] - line[k], Quaternion.Conjugate(rotations[k]));
            var local1 = Vector3.Transform(vertices[v] - line[k + 1], Quaternion.Conjugate(rotations[k + 1]));
            var back = (1f - f) * (line[k] + Vector3.Transform(local0, rotations[k])) + f * (line[k + 1] + Vector3.Transform(local1, rotations[k + 1]));
            maxError = MathF.Max(maxError, Vector3.Distance(back, vertices[v]));
        }
        Array.Sort(distances);
        float radius = distances[(int)(0.9f * (distances.Length - 1))];
        return new CableRest(line, rotations, arcs, radius, sampleOf, weightOf, maxError);
    }

    /// <summary>The cell farthest from <paramref name="from"/> along hop-cost paths (Dijkstra on the complete graph, cost (d/cell)^4), with each cell's predecessor.</summary>
    static int Farthest(Vector3[] centres, int from, float cell, out int[] previous)
    {
        int n = centres.Length;
        var cost = new double[n];
        var done = new bool[n];
        previous = new int[n];
        Array.Fill(cost, double.PositiveInfinity);
        Array.Fill(previous, -1);
        cost[from] = 0;
        int last = from;
        for (int round = 0; round < n; round++)
        {
            int u = -1;
            for (int i = 0; i < n; i++) if (!done[i] && (u < 0 || cost[i] < cost[u])) u = i;
            if (u < 0 || double.IsInfinity(cost[u])) break;
            done[u] = true; last = u;
            for (int i = 0; i < n; i++)
            {
                if (done[i]) continue;
                double d = Vector3.Distance(centres[u], centres[i]) / cell;
                double c = cost[u] + d * d * d * d;
                if (c < cost[i]) { cost[i] = c; previous[i] = u; }
            }
        }
        return last;   // the last cell settled is the farthest
    }

    static float NearestDistance(ReadOnlySpan<Vector3> points, Vector3 p)
    {
        float best = float.MaxValue;
        foreach (var q in points) best = MathF.Min(best, Vector3.DistanceSquared(p, q));
        return MathF.Sqrt(best);
    }

    /// <summary>The centre of the vertices within 1 cm of the strand's start (or end, <paramref name="end"/>) along it: the end ring's centre.</summary>
    static Vector3 EndCentre(ReadOnlySpan<Vector3> vertices, float[] t, bool end, Vector3 fallback)
    {
        float edge = end ? t.Max() : t.Min();
        var sum = Vector3.Zero; int count = 0;
        for (int v = 0; v < vertices.Length; v++)
            if (MathF.Abs(t[v] - edge) <= 0.01f) { sum += vertices[v]; count++; }
        return count > 0 ? sum / count : fallback;
    }

    static float PolylineLength(Vector3[] line) => Arcs(line)[^1];

    static float[] Arcs(IReadOnlyList<Vector3> line)
    {
        var arc = new float[line.Count];
        for (int i = 1; i < line.Count; i++) arc[i] = arc[i - 1] + Vector3.Distance(line[i - 1], line[i]);
        return arc;
    }

    /// <summary>The polyline resampled at <paramref name="count"/> points evenly spaced by arc length.</summary>
    static Vector3[] Resample(IReadOnlyList<Vector3> line, int count)
    {
        var arc = Arcs(line);
        float length = arc[^1];
        var result = new Vector3[count];
        int seg = 0;
        for (int i = 0; i < count; i++)
        {
            float s = length * i / (count - 1);
            while (seg < line.Count - 2 && arc[seg + 1] < s) seg++;
            float span = arc[seg + 1] - arc[seg];
            result[i] = line.Count == 1 ? line[0] : Vector3.Lerp(line[seg], line[seg + 1], span > 1e-6f ? Math.Clamp((s - arc[seg]) / span, 0f, 1f) : 0f);
        }
        return result;
    }

    /// <summary>The arc length of the point of the polyline nearest <paramref name="p"/>.</summary>
    static float Project(Vector3[] line, float[] arc, Vector3 p)
    {
        float best = float.MaxValue, at = 0f;
        for (int i = 0; i + 1 < line.Length; i++)
        {
            var d = line[i + 1] - line[i];
            float len2 = d.LengthSquared();
            float f = len2 > 1e-12f ? Math.Clamp(Vector3.Dot(p - line[i], d) / len2, 0f, 1f) : 0f;
            float dist = Vector3.DistanceSquared(p, line[i] + d * f);
            if (dist < best) { best = dist; at = arc[i] + f * (arc[i + 1] - arc[i]); }
        }
        return at;
    }

    /// <summary>Frames along a polyline: +X the tangent, the normal transported with the least rotation from one perpendicular to the first tangent.</summary>
    internal static Quaternion[] Frames(Vector3[] line)
    {
        int n = line.Length;
        var rotations = new Quaternion[n];
        var tangent = Tangent(line, 0);
        var normal = Vector3.Cross(tangent, MathF.Abs(tangent.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitY);
        normal = Vector3.Normalize(normal);
        for (int k = 0; k < n; k++)
        {
            var t = Tangent(line, k);
            normal = Vector3.Normalize(normal - Vector3.Dot(normal, t) * t);
            if (!float.IsFinite(normal.X)) normal = Vector3.Normalize(Vector3.Cross(t, MathF.Abs(t.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitY));
            rotations[k] = FromAxes(t, normal);
        }
        return rotations;
    }

    internal static Vector3 Tangent(Vector3[] line, int k)
    {
        var d = k == 0 ? line[1] - line[0] : k == line.Length - 1 ? line[k] - line[k - 1] : line[k + 1] - line[k - 1];
        return d.LengthSquared() > 1e-12f ? Vector3.Normalize(d) : Vector3.UnitX;
    }

    /// <summary>The rotation taking +X to <paramref name="x"/> and +Y to <paramref name="y"/> (made square to x).</summary>
    internal static Quaternion FromAxes(Vector3 x, Vector3 y)
    {
        var z = Vector3.Normalize(Vector3.Cross(x, y));
        y = Vector3.Cross(z, x);
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }
}

/// <summary>
/// Places one cable's samples each frame (no allocation after construction). Inputs are two transforms from the weapon's root space into the solver's space (the client uses the
/// character skeleton's space): where the weapon is now (the weapon end rides it) and where the pack end's rest point goes now (the backpack's bone motion since the bind pose applied
/// to the weapon's bind placement). The first and last sample are exactly the rest ends under those transforms.
/// </summary>
public sealed class CableSolver
{
    readonly CableRest _rest;
    /// <summary>The samples' positions after <see cref="Solve"/> (solver space).</summary>
    public Vector3[] Points { get; }
    /// <summary>The samples' frames after <see cref="Solve"/> (local +X along the cable).</summary>
    public Quaternion[] Rotations { get; }
    /// <summary>After <see cref="Solve"/>: the curve's length over the rest length (1: as modelled).</summary>
    public float LengthRatio { get; private set; }
    /// <summary>After <see cref="Solve"/>: the sag added for slack (m).</summary>
    public float Sag { get; private set; }
    /// <summary>After <see cref="Solve"/>: how far (0 to 1) the curve was pulled toward the chord because it was too long.</summary>
    public float Straightened { get; private set; }
    /// <summary>After <see cref="Solve"/>: samples pushed out of a capsule in the last round (0: the blended curve was clear).</summary>
    public int Pushed { get; private set; }
    /// <summary>After <see cref="Solve"/>: how far (0 to 1) the curve was pulled toward the chord to lift its loop to the hip.</summary>
    public float Lifted { get; private set; }
    /// <summary>After <see cref="Solve"/>: sample moves that took a segment crossing a limb round to one side of it.</summary>
    public int Crossings { get; private set; }

    Quaternion _lastWeapon, _lastPack;
    bool _hasLast;
    Vector3[] _side = new Vector3[16];
    bool[] _sideSet = new bool[16];

    readonly Vector3[] _blend, _push;
    readonly bool[] _hit;
    /// <summary>The samples the last crossing pass moved: only the segments next to them can cross a limb in the next pass (the others are as they were checked).</summary>
    readonly bool[] _moved;
    readonly float[] _w;
    /// <summary>Per sample: its arc length over the rest length, and the sine bow of the sag there (both fixed per cable).</summary>
    readonly float[] _u, _bow;
    int[] _active = new int[16];
    /// <summary>
    /// The relevant capsules (<see cref="Relevant"/>) as flat floats, <see cref="CapStride"/> per capsule: axis start (3), axis end (3), radius, the axis's box low (3) and high (3).
    /// The hot loops read these directly (round 2, owner 2026-12-10 "speed it up first": the same tests, cheaper; a sample or segment far from a capsule's box skips the exact test).
    /// </summary>
    float[] _cap = new float[16 * CapStride];
    bool[] _near = new bool[16];
    const int CapStride = 13;
    const float PushMargin = 0.3f;
    int _activeCount;

    public CableSolver(CableRest rest)
    {
        _rest = rest;
        Points = new Vector3[rest.Count];
        Rotations = new Quaternion[rest.Count];
        _blend = new Vector3[rest.Count];
        _push = new Vector3[rest.Count];
        _hit = new bool[rest.Count];
        _moved = new bool[rest.Count];
        _w = new float[rest.Count];
        _ramp = new float[rest.Count];
        _u = new float[rest.Count];
        _bow = new float[rest.Count];
        for (int k = 0; k < rest.Count; k++)
        {
            float x = rest.Arc[k] / rest.Length;
            _u[k] = x;
            _bow[k] = MathF.Sin(MathF.PI * rest.Arc[k] / rest.Length);
            _w[k] = x * x * (3f - 2f * x);   // smoothstep: the weapon's motion near the weapon, the pack's near the pack
            float fromEnd = MathF.Min(rest.Arc[k], rest.Length - rest.Arc[k]);
            _ramp[k] = Math.Clamp(fromEnd / WeaponCables.EndRide, 0f, 1f);
        }
    }

    readonly float[] _ramp;

    public CableRest Rest => _rest;

    /// <summary>
    /// Places the samples. <paramref name="down"/>: the direction of gravity in the solver's space (unit length). <paramref name="hip"/>: the hip's height along <c>-down</c> in the solver's space
    /// (the pelvis bone's), to which the loop's lowest point is lifted (<see cref="CableTuning.MaxLift"/>); negative infinity: no lift. False (and the samples left as they were) when a
    /// transform is degenerate (zero scale, collinear axes, not finite) or the result is not finite: the caller keeps the last pose.
    /// </summary>
    public bool Solve(in Matrix4x4 weapon, in Matrix4x4 pack, ReadOnlySpan<CableCapsule> capsules, Vector3 down, in CableTuning tuning, float hip = float.NegativeInfinity)
    {
        int n = _rest.Count;
        if (!TryRotationOf(weapon, out var qWeapon) || !TryRotationOf(pack, out var qPack)) return false;
        if (!(float.IsFinite(down.X + down.Y + down.Z) && down.LengthSquared() > 0.5f)) down = -Vector3.UnitZ;

        // The frames are blended along the arc from the weapon's to the pack's, keeping the way round the last solve took (each rotation's sign made continuous with its last), so a
        // relative turn past 180 degrees about the cable keeps twisting the same way instead of flipping (review follow-up 5); it wraps only near a full turn.
        if (_hasLast)
        {
            if (Quaternion.Dot(qWeapon, _lastWeapon) < 0f) qWeapon = -qWeapon;
            if (Quaternion.Dot(qPack, _lastPack) < 0f) qPack = -qPack;
        }
        else if (Quaternion.Dot(qWeapon, qPack) < 0f) qPack = -qPack;
        float d = Quaternion.Dot(qWeapon, qPack);
        if (d < -0.995f) { qPack = -qPack; d = -d; }
        _lastWeapon = qWeapon; _lastPack = qPack; _hasLast = true;
        float theta = MathF.Acos(Math.Clamp(d, -1f, 1f));
        float sinTheta = MathF.Sin(theta);
        for (int k = 0; k < n; k++)
        {
            var a = Vector3.Transform(_rest.Positions[k], weapon);
            var b = Vector3.Transform(_rest.Positions[k], pack);
            float w = _w[k];
            Points[k] = Vector3.Lerp(a, b, w);
            var qa = Quaternion.Concatenate(_rest.Rotations[k], qWeapon);
            var qb = Quaternion.Concatenate(_rest.Rotations[k], qPack);
            Rotations[k] = sinTheta < 1e-4f
                ? Quaternion.Normalize(qa * (1f - w) + qb * w)
                : Quaternion.Normalize(qa * (MathF.Sin((1f - w) * theta) / sinTheta) + qb * (MathF.Sin(w * theta) / sinTheta));   // turned onto the bent tangent below
        }
        var first = Points[0];
        var last = Points[n - 1];
        float restLength = _rest.Length;
        float limit = restLength * (1f + tuning.MaxStretch);

        // Slack becomes sag (a sine bow downward), faded in smoothly over the first SagRamp of slack and held within the stretch limit; too much length is pulled toward the straight line.
        float length = CurveLength(Points);
        Sag = 0f; Straightened = 0f; Lifted = 0f; Crossings = 0;
        if (length < restLength)
        {
            float slack = restLength - length;
            float x = Math.Clamp(slack / MathF.Max(1e-6f, tuning.SagRamp * restLength), 0f, 1f);
            float sag = MathF.Min(tuning.MaxSag, MathF.Sqrt(4f * restLength * slack) / MathF.PI) * x * x * (3f - 2f * x);
            if (sag > 0f)
            {
                Array.Copy(Points, _blend, n);
                ApplySag(sag, down);
                if (CurveLength(Points) > limit)
                {
                    float lo = 0f, hi = sag;
                    for (int step = 0; step < 6; step++)
                    {
                        float mid = 0.5f * (lo + hi);
                        if (CurveLength(ApplySag(mid, down)) > limit) hi = mid; else lo = mid;
                    }
                    sag = lo;
                    ApplySag(sag, down);
                }
                Sag = sag;
            }
        }
        else if (length > limit)
        {
            Array.Copy(Points, _blend, n);
            float lo = 0f, hi = 1f;
            for (int step = 0; step < 6; step++)
            {
                float mid = 0.5f * (lo + hi);
                if (CurveLength(TowardChord(mid, first, last)) > limit) lo = mid; else hi = mid;
            }
            Straightened = hi;
            TowardChord(hi, first, last);
        }

        // The hip-height loop (owner, 2026-12-10): the curve is pulled toward the straight line between its ends just far enough that its lowest sample is at the hip (each sample's
        // height is linear in the pull, so the pull is exact), at most MaxLift.
        if (float.IsFinite(hip))
        {
            var up = -down;
            float floor = hip + tuning.HipOffset;
            float pull = 0f;
            for (int k = 1; k < n - 1; k++)
            {
                float h = Vector3.Dot(Points[k], up);
                if (h >= floor) continue;
                float hc = Vector3.Dot(Vector3.Lerp(first, last, _u[k]), up);
                pull = MathF.Max(pull, hc > h + 1e-5f ? (floor - h) / (hc - h) : 1f);
            }
            pull = MathF.Min(pull, tuning.MaxLift);
            if (pull > 0f)
            {
                Array.Copy(Points, _blend, n);
                TowardChord(pull, first, last);
                Lifted = pull;
            }
        }

        // Outside the body: push the samples out of the capsules and smooth the push (not the curve: where nothing is pushed the shape stays as modelled), again; the last round
        // only pushes, so every sample ends outside.
        float room = _rest.Radius + tuning.Clearance;
        Array.Copy(Points, _blend, n);
        Array.Clear(_push);
        Pushed = 0;
        int relevant = Relevant(capsules, room);
        if (relevant > 0)
        {
            bool clear = false;   // a round pushed nothing: the curve is outside every capsule as it stands, so the final push below would find nothing either
            for (int round = 0; round < tuning.Iterations; round++)
            {
                BlendPlusPush();
                if (PushOut(room, down) == 0) { clear = true; break; }
                for (int k = 1; k < n - 1; k++)
                {
                    ref var q = ref _push[k];
                    var pk = Points[k]; var bk = _blend[k];
                    q.X = pk.X - bk.X; q.Y = pk.Y - bk.Y; q.Z = pk.Z - bk.Z;
                }
                for (int pass = 0; pass < 2; pass++) SmoothPush();
            }
            if (clear) Pushed = 0;
            else
            {
                BlendPlusPush();
                Pushed = PushOut(room, down);
            }
            // Out of one capsule into a neighbour (an arm against a shoulder pad): settle, a little past the surface so the crease between two capsules is left too.
            for (int again = 0, moved = Pushed; again < 6 && moved > 0; again++) moved = PushOut(room + 0.002f * (again + 1), down, onlyHit: true);
            // Two neighbours pushed out on opposite sides of a limb leave the segment between them through it (an arm sweeping through the cable's path; review follow-up 4): both are
            // moved round to one side of that limb (the side the unpushed curve was on), then settled out of the other capsules again.
            Array.Clear(_sideSet);
            for (int pass = 0; pass < 6; pass++)
            {
                int crossed = PushSegments(capsules, room, down, all: pass == 0);
                if (crossed == 0) break;
                Crossings += crossed;
                Array.Copy(_hit, _moved, n);
                PushOut(room, down, onlyHit: true);
            }
        }
        Points[0] = first; Points[n - 1] = last;
        length = CurveLength(Points);
        if (!float.IsFinite(length)) { _hasLast = false; return false; }
        LengthRatio = length / restLength;

        // Frames follow the bent curve: each blended frame turned the least way onto the new tangent; the two ends keep the weapon's and the pack's frames exactly.
        for (int k = 1; k < n - 1; k++)
        {
            var t = Points[k + 1] - Points[k - 1];
            if (t.LengthSquared() < 1e-12f) continue;
            t = Vector3.Normalize(t);
            var x = Vector3.Transform(Vector3.UnitX, Rotations[k]);
            Rotations[k] = Quaternion.Normalize(Quaternion.Concatenate(Rotations[k], Turn(x, t)));
        }
        return true;
    }

    Vector3[] ApplySag(float sag, Vector3 down)
    {
        int n = _rest.Count;
        for (int k = 1; k < n - 1; k++)
        {
            float f = sag * _bow[k];
            var b = _blend[k];
            Points[k] = new Vector3(b.X + down.X * f, b.Y + down.Y * f, b.Z + down.Z * f);
        }
        return Points;
    }

    /// <summary>
    /// The segments between neighbouring samples that pass through a relevant capsule's core (the cable's surface inside the limb): both samples (where they are free of their weapon and
    /// pack) are moved to the capsule's chosen side, at least its radius plus <paramref name="room"/> from its axis. Returns how many samples moved; marks them for the settling pass.
    /// </summary>
    int PushSegments(ReadOnlySpan<CableCapsule> capsules, float room, Vector3 down, bool all)
    {
        int n = Points.Length, moved = 0;
        Array.Clear(_hit);
        float[] cap = _cap;
        for (int k = 0; k + 1 < n; k++)
        {
            if (_ramp[k] <= 0f && _ramp[k + 1] <= 0f) continue;
            if (!all && !_moved[k] && !_moved[k + 1] && !_hit[k]) continue;   // after the first pass: only next to the samples the last pass (or this one) moved
            float loX = 0f, loY = 0f, loZ = 0f, hiX = 0f, hiY = 0f, hiZ = 0f;
            bool boxed = false;
            for (int j = 0; j < _activeCount; j++)
            {
                if (!boxed)
                {
                    // The segment's box (again after a capsule before this one moved its samples).
                    var p0 = Points[k]; var p1 = Points[k + 1];
                    loX = MathF.Min(p0.X, p1.X); loY = MathF.Min(p0.Y, p1.Y); loZ = MathF.Min(p0.Z, p1.Z);
                    hiX = MathF.Max(p0.X, p1.X); hiY = MathF.Max(p0.Y, p1.Y); hiZ = MathF.Max(p0.Z, p1.Z);
                    boxed = true;
                }
                int o = j * CapStride;
                float core0 = cap[o + 6] + _rest.Radius;
                // The segment's box and the capsule axis's box farther apart than the core on some axis: no point of one is within the core of the other.
                if (loX > cap[o + 10] + core0 || hiX < cap[o + 7] - core0 || loY > cap[o + 11] + core0 || hiY < cap[o + 8] - core0 || loZ > cap[o + 12] + core0 || hiZ < cap[o + 9] - core0) continue;
                if (SegmentDistanceSquared(Points[k], Points[k + 1], cap, o) >= core0 * core0) continue;
                var c = capsules[_active[j]];
                float reach = c.Radius + room;
                if (!_sideSet[j]) { _side[j] = ChooseSide(k, c, down); _sideSet[j] = true; }
                var side = _side[j];
                for (int i = k; i <= k + 1; i++)
                {
                    if (i == 0 || i == n - 1 || _ramp[i] <= 0f) continue;
                    float along = Vector3.Dot(Points[i] - CableGeometry.Closest(c.A, c.B, Points[i]), side);
                    if (along >= reach) continue;
                    Points[i] += side * ((reach - along) * _ramp[i]);
                    _hit[i] = true; moved++; boxed = false;
                }
            }
        }
        return moved;
    }

    /// <summary>The squared distance between segment p0-p1 and the axis of the flat capsule at <paramref name="o"/> (<see cref="CableGeometry.SegmentClosest"/> written out).</summary>
    internal static float SegmentDistanceSquared(Vector3 p0, Vector3 p1, float[] cap, int o)
    {
        float q0x = cap[o], q0y = cap[o + 1], q0z = cap[o + 2];
        float d1x = p1.X - p0.X, d1y = p1.Y - p0.Y, d1z = p1.Z - p0.Z;
        float d2x = cap[o + 3] - q0x, d2y = cap[o + 4] - q0y, d2z = cap[o + 5] - q0z;
        float rx = p0.X - q0x, ry = p0.Y - q0y, rz = p0.Z - q0z;
        float a = d1x * d1x + d1y * d1y + d1z * d1z, e = d2x * d2x + d2y * d2y + d2z * d2z, f = d2x * rx + d2y * ry + d2z * rz;
        float s, t;
        if (a <= 1e-12f && e <= 1e-12f) { s = 0f; t = 0f; }
        else if (a <= 1e-12f) { s = 0f; t = Math.Clamp(f / e, 0f, 1f); }
        else
        {
            float c = d1x * rx + d1y * ry + d1z * rz;
            if (e <= 1e-12f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
            else
            {
                float b = d1x * d2x + d1y * d2y + d1z * d2z;
                float denom = a * e - b * b;
                s = denom > 1e-12f ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
                else if (t > 1f) { t = 1f; s = Math.Clamp((b - c) / a, 0f, 1f); }
            }
        }
        float x = p0.X + d1x * s - (q0x + d2x * t), y = p0.Y + d1y * s - (q0y + d2y * t), z = p0.Z + d1z * s - (q0z + d2z * t);
        return x * x + y * y + z * z;
    }

    /// <summary>The side of capsule <paramref name="c"/> the cable goes round (unit, square to its axis): where the unpushed curve's segment <paramref name="k"/> was; else round the limb.</summary>
    Vector3 ChooseSide(int k, in CableCapsule c, Vector3 down)
    {
        var axis = c.B - c.A;
        var axisDir = axis.LengthSquared() > 1e-12f ? Vector3.Normalize(axis) : Vector3.Zero;
        var m = 0.5f * (_blend[k] + _blend[k + 1]);
        var v = m - CableGeometry.Closest(c.A, c.B, m);
        v -= axisDir * Vector3.Dot(v, axisDir);
        if (v.LengthSquared() > 1e-6f) return Vector3.Normalize(v);
        v = Vector3.Cross(axisDir, Points[k + 1] - Points[k]);
        if (v.LengthSquared() > 1e-10f) { v = Vector3.Normalize(v); return Vector3.Dot(v, down) > 1e-3f ? -v : v; }
        v = -down - axisDir * Vector3.Dot(-down, axisDir);
        if (v.LengthSquared() > 1e-10f) return Vector3.Normalize(v);
        v = Vector3.Cross(axisDir, MathF.Abs(axisDir.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
        return v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : Vector3.UnitX;
    }

    Vector3[] TowardChord(float amount, Vector3 first, Vector3 last)
    {
        int n = _rest.Count;
        for (int k = 1; k < n - 1; k++)
        {
            float u = _u[k];
            var b = _blend[k];
            float cx = first.X + (last.X - first.X) * u, cy = first.Y + (last.Y - first.Y) * u, cz = first.Z + (last.Z - first.Z) * u;
            Points[k] = new Vector3(b.X + (cx - b.X) * amount, b.Y + (cy - b.Y) * amount, b.Z + (cz - b.Z) * amount);
        }
        return Points;
    }

    /// <summary>Marks the capsules whose box (grown by their reach) meets the curve's box grown by the sag and push room; returns how many.</summary>
    int Relevant(ReadOnlySpan<CableCapsule> capsules, float room)
    {
        if (_active.Length < capsules.Length) { _active = new int[capsules.Length]; _side = new Vector3[capsules.Length]; _sideSet = new bool[capsules.Length]; _cap = new float[capsules.Length * CapStride]; _near = new bool[capsules.Length]; }   // grow once to the caller's capsule count
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        foreach (var p in Points) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
        lo -= new Vector3(PushMargin); hi += new Vector3(PushMargin);   // a sample pushed out of one capsule may move toward another
        _activeCount = 0;
        for (int i = 0; i < capsules.Length; i++)
        {
            var c = capsules[i];
            var reach = new Vector3(c.Radius + room);
            var cLo = Vector3.Min(c.A, c.B) - reach;
            var cHi = Vector3.Max(c.A, c.B) + reach;
            if (cLo.X <= hi.X && cHi.X >= lo.X && cLo.Y <= hi.Y && cHi.Y >= lo.Y && cLo.Z <= hi.Z && cHi.Z >= lo.Z)
            {
                int o = _activeCount * CapStride;
                var aLo = Vector3.Min(c.A, c.B); var aHi = Vector3.Max(c.A, c.B);
                _cap[o] = c.A.X; _cap[o + 1] = c.A.Y; _cap[o + 2] = c.A.Z; _cap[o + 3] = c.B.X; _cap[o + 4] = c.B.Y; _cap[o + 5] = c.B.Z; _cap[o + 6] = c.Radius;
                _cap[o + 7] = aLo.X; _cap[o + 8] = aLo.Y; _cap[o + 9] = aLo.Z; _cap[o + 10] = aHi.X; _cap[o + 11] = aHi.Y; _cap[o + 12] = aHi.Z;
                _active[_activeCount++] = i;
            }
        }
        return _activeCount;
    }

    /// <summary>
    /// Pushes the samples out of the relevant capsules (<see cref="CableGeometry.PushOutside"/>, written out on the flat capsule floats); <paramref name="onlyHit"/>: only the samples
    /// the previous pass moved (the settling passes). Marks the moved samples. A sample outside a capsule axis's box grown by the push radius cannot be inside it and is not tested further.
    /// </summary>
    int PushOut(float room, Vector3 down, bool onlyHit = false)
    {
        int pushed = 0;
        float[] cap = _cap;
        // The capsules whose box (grown by the push radius) meets the box of the samples this pass looks at: the others cannot hold any of them where they stand. A sample once
        // pushed this pass has moved, so it is tested against every capsule after that one, as before.
        float loX = float.MaxValue, loY = float.MaxValue, loZ = float.MaxValue, hiX = float.MinValue, hiY = float.MinValue, hiZ = float.MinValue;
        for (int k = 1; k < Points.Length - 1; k++)
        {
            if (onlyHit && !_hit[k]) continue;
            var q = Points[k];
            if (q.X < loX) loX = q.X; if (q.X > hiX) hiX = q.X;
            if (q.Y < loY) loY = q.Y; if (q.Y > hiY) hiY = q.Y;
            if (q.Z < loZ) loZ = q.Z; if (q.Z > hiZ) hiZ = q.Z;
        }
        int near = 0;
        for (int j = 0; j < _activeCount; j++)
        {
            int o = j * CapStride;
            float radius = cap[o + 6] + room;
            _near[j] = !(hiX < cap[o + 7] - radius || loX > cap[o + 10] + radius || hiY < cap[o + 8] - radius || loY > cap[o + 11] + radius || hiZ < cap[o + 9] - radius || loZ > cap[o + 12] + radius);
            if (_near[j]) near++;
        }
        if (near == 0)
        {
            for (int k = 1; k < Points.Length - 1; k++) _hit[k] = false;
            return 0;
        }
        for (int k = 1; k < Points.Length - 1; k++)
        {
            if (onlyHit && !_hit[k]) continue;
            bool hit = false;
            var point = Points[k];
            float px = point.X, py = point.Y, pz = point.Z;
            for (int j = 0; j < _activeCount; j++)
            {
                if (!hit && !_near[j]) continue;
                int o = j * CapStride;
                float radius = cap[o + 6] + room;
                if (px < cap[o + 7] - radius || px > cap[o + 10] + radius || py < cap[o + 8] - radius || py > cap[o + 11] + radius || pz < cap[o + 9] - radius || pz > cap[o + 12] + radius) continue;
                float ax = cap[o], ay = cap[o + 1], az = cap[o + 2];
                float dx = cap[o + 3] - ax, dy = cap[o + 4] - ay, dz = cap[o + 5] - az;
                float len2 = dx * dx + dy * dy + dz * dz;
                float t = len2 < 1e-12f ? 0f : Math.Clamp(((px - ax) * dx + (py - ay) * dy + (pz - az) * dz) / len2, 0f, 1f);
                float qx = ax + dx * t, qy = ay + dy * t, qz = az + dz * t;
                float wx = px - qx, wy = py - qy, wz = pz - qz;
                float d2 = wx * wx + wy * wy + wz * wz;
                if (d2 >= radius * radius) continue;
                float nx, ny, nz;
                if (d2 < 1e-10f)
                {
                    // On the axis: leave along the fallback made square to the axis (rare; the shared helper).
                    var p = new Vector3(px, py, pz);
                    CableGeometry.PushOutside(ref p, new CableCapsule(new Vector3(ax, ay, az), new Vector3(cap[o + 3], cap[o + 4], cap[o + 5]), cap[o + 6]), radius, down);
                    nx = p.X; ny = p.Y; nz = p.Z;
                }
                else
                {
                    float scale = radius / MathF.Sqrt(d2);
                    nx = qx + wx * scale; ny = qy + wy * scale; nz = qz + wz * scale;
                }
                float ramp = _ramp[k];   // the ends ride their weapon and pack (a hand on the gun near the plug does not kink the cable there)
                px += (nx - px) * ramp; py += (ny - py) * ramp; pz += (nz - pz) * ramp;
                pushed++; hit = true;
            }
            if (hit) Points[k] = new Vector3(px, py, pz);
            _hit[k] = hit;
        }
        return pushed;
    }

    /// <summary>The samples between the ends at the blended curve plus the smoothed push.</summary>
    void BlendPlusPush()
    {
        for (int k = 1; k < Points.Length - 1; k++)
        {
            var b = _blend[k]; var q = _push[k];
            Points[k] = new Vector3(b.X + q.X, b.Y + q.Y, b.Z + q.Z);
        }
    }

    /// <summary>One smoothing pass over the push, in place from the weapon end (each sample half its own push, a quarter of each neighbour's).</summary>
    void SmoothPush()
    {
        var push = _push;
        var previous = push[0];
        for (int k = 1; k < push.Length - 1; k++)
        {
            var own = push[k]; var next = push[k + 1];
            previous = new Vector3(0.5f * own.X + 0.25f * (previous.X + next.X), 0.5f * own.Y + 0.25f * (previous.Y + next.Y), 0.5f * own.Z + 0.25f * (previous.Z + next.Z));
            push[k] = previous;
        }
    }

    static float CurveLength(Vector3[] p)
    {
        float l = 0f;
        var a = p[0];
        for (int i = 1; i < p.Length; i++)
        {
            var b = p[i];
            float dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
            l += MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            a = b;
        }
        return l;
    }

    /// <summary>The rotation of a transform's basis; false for a zero-scale, collinear or non-finite basis or origin (review follow-up 7: no NaN reaches the bones).</summary>
    static bool TryRotationOf(in Matrix4x4 m, out Quaternion rotation)
    {
        rotation = Quaternion.Identity;
        var x = new Vector3(m.M11, m.M12, m.M13);
        var y = new Vector3(m.M21, m.M22, m.M23);
        var origin = new Vector3(m.M41, m.M42, m.M43);
        if (!float.IsFinite(x.X + x.Y + x.Z + y.X + y.Y + y.Z + origin.X + origin.Y + origin.Z + m.M31 + m.M32 + m.M33)) return false;
        float x2 = x.LengthSquared(), y2 = y.LengthSquared();
        if (x2 < 1e-10f || y2 < 1e-10f || Vector3.Cross(x, y).LengthSquared() < 1e-8f * x2 * y2) return false;
        rotation = CableRest.FromAxes(x / MathF.Sqrt(x2), y);
        return float.IsFinite(rotation.X + rotation.Y + rotation.Z + rotation.W);
    }

    /// <summary>The least rotation taking unit <paramref name="from"/> to unit <paramref name="to"/>.</summary>
    internal static Quaternion Turn(Vector3 from, Vector3 to)
    {
        float d = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        var axis = Vector3.Cross(from, to);
        if (d > 0.999999f) return Quaternion.Identity;
        if (d < -0.999999f)
        {
            axis = Vector3.Cross(from, MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        return Quaternion.Normalize(new Quaternion(axis, 1f + d));
    }
}

/// <summary>Geometry helpers shared by the solver and its tests.</summary>
public static class CableGeometry
{
    /// <summary>The point of segment a-b nearest p.</summary>
    public static Vector3 Closest(Vector3 a, Vector3 b, Vector3 p)
    {
        var d = b - a;
        float len2 = d.LengthSquared();
        return len2 < 1e-12f ? a : a + d * Math.Clamp(Vector3.Dot(p - a, d) / len2, 0f, 1f);
    }

    /// <summary>The closest points of segments p0-p1 and q0-q1 (on the first: <paramref name="onP"/>, on the second: <paramref name="onQ"/>).</summary>
    public static void SegmentClosest(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1, out Vector3 onP, out Vector3 onQ)
    {
        var d1 = p1 - p0;
        var d2 = q1 - q0;
        var r = p0 - q0;
        float a = d1.LengthSquared(), e = d2.LengthSquared(), f = Vector3.Dot(d2, r);
        float s, t;
        if (a <= 1e-12f && e <= 1e-12f) { onP = p0; onQ = q0; return; }
        if (a <= 1e-12f) { s = 0f; t = Math.Clamp(f / e, 0f, 1f); }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= 1e-12f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
            else
            {
                float b = Vector3.Dot(d1, d2);
                float denom = a * e - b * b;
                s = denom > 1e-12f ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
                else if (t > 1f) { t = 1f; s = Math.Clamp((b - c) / a, 0f, 1f); }
            }
        }
        onP = p0 + d1 * s;
        onQ = q0 + d2 * t;
    }

    /// <summary>The distance from p to the capsule's axis segment.</summary>
    public static float AxisDistance(in CableCapsule c, Vector3 p) => Vector3.Distance(p, Closest(c.A, c.B, p));

    /// <summary>
    /// Moves <paramref name="p"/> onto the surface at <paramref name="radius"/> from the capsule's axis when it is closer; true when it moved. A point on the axis leaves along
    /// <paramref name="fallback"/> made square to the axis.
    /// </summary>
    public static bool PushOutside(ref Vector3 p, in CableCapsule c, float radius, Vector3 fallback)
    {
        var q = Closest(c.A, c.B, p);
        var away = p - q;
        float d2 = away.LengthSquared();
        if (d2 >= radius * radius) return false;
        if (d2 < 1e-10f)
        {
            var axis = c.B - c.A;
            away = axis.LengthSquared() > 1e-12f ? fallback - Vector3.Dot(fallback, Vector3.Normalize(axis)) * Vector3.Normalize(axis) : fallback;
            if (away.LengthSquared() < 1e-10f) away = Vector3.UnitX;
        }
        p = q + Vector3.Normalize(away) * radius;
        return true;
    }
}

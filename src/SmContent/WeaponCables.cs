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

    /// <summary>
    /// The node name of a character's bent cable (its small skeleton under the character's skeleton). It starts <c>Weapon_</c> on purpose: every walk over a character's nodes that leaves
    /// the weapons alone (the Executions overshield shell's <c>OvershieldCoverage.Weapon</c>) skips it as it skips the weapon itself (heavy-cables-1210 review B1).
    /// </summary>
    public static string NodeName(string role, string visual) => $"Weapon_{role}_{visual}_Cable";
}

/// <summary>
/// One body capsule: its ends follow <paramref name="BoneA"/> and <paramref name="BoneB"/>, at the bone's origin (null point) or at a point given in the bind pose's model space
/// (carried by that bone from the bind pose).
/// </summary>
public sealed record CapsuleSpec(string Label, string BoneA, Vector3? BindA, string BoneB, Vector3? BindB, float Radius);

/// <summary>A body capsule the cable stays outside: the segment <see cref="A"/>-<see cref="B"/> (a sphere when they are equal) and its radius, in the solver's space.</summary>
public readonly record struct CableCapsule(Vector3 A, Vector3 B, float Radius);

/// <summary>The solver's tuning (spec "Heavy weapon cables"; kind ours).</summary>
/// <param name="MaxStretch">How much longer than its rest length the curve may become before it is pulled toward the straight line between its ends (0.05: 5%).</param>
/// <param name="MaxSag">The most the slack's sag may hang down (m).</param>
/// <param name="Clearance">Extra room (m) kept between the cable's surface and a capsule.</param>
/// <param name="Iterations">Push-out and smoothing rounds.</param>
public readonly record struct CableTuning(float MaxStretch, float MaxSag, float Clearance, int Iterations)
{
    public static readonly CableTuning Default = new(0.05f, 0.25f, 0.01f, 3);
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

    readonly Vector3[] _blend, _push;
    readonly bool[] _hit;
    readonly float[] _w;
    int[] _active = new int[16];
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
        _w = new float[rest.Count];
        _ramp = new float[rest.Count];
        for (int k = 0; k < rest.Count; k++)
        {
            float x = rest.Arc[k] / rest.Length;
            _w[k] = x * x * (3f - 2f * x);   // smoothstep: the weapon's motion near the weapon, the pack's near the pack
            float fromEnd = MathF.Min(rest.Arc[k], rest.Length - rest.Arc[k]);
            _ramp[k] = Math.Clamp(fromEnd / WeaponCables.EndRide, 0f, 1f);
        }
    }

    readonly float[] _ramp;

    public CableRest Rest => _rest;

    /// <summary>Places the samples. <paramref name="down"/>: the direction of gravity in the solver's space (unit length).</summary>
    public void Solve(in Matrix4x4 weapon, in Matrix4x4 pack, ReadOnlySpan<CableCapsule> capsules, Vector3 down, in CableTuning tuning)
    {
        int n = _rest.Count;
        var qWeapon = RotationOf(weapon);
        var qPack = RotationOf(pack);
        for (int k = 0; k < n; k++)
        {
            var a = Vector3.Transform(_rest.Positions[k], weapon);
            var b = Vector3.Transform(_rest.Positions[k], pack);
            Points[k] = Vector3.Lerp(a, b, _w[k]);
            Rotations[k] = Quaternion.Lerp(Quaternion.Concatenate(_rest.Rotations[k], qWeapon), Quaternion.Concatenate(_rest.Rotations[k], qPack), _w[k]);   // normalized lerp (shortest way): the frames are turned onto the bent tangent below anyway
        }
        var first = Points[0];
        var last = Points[n - 1];
        float restLength = _rest.Length;

        // Slack becomes sag (a sine bow downward); too much length is pulled toward the straight line.
        float length = CurveLength(Points);
        Sag = 0f; Straightened = 0f;
        if (length < restLength)
        {
            float slack = restLength - length;
            Sag = MathF.Min(tuning.MaxSag, MathF.Sqrt(4f * restLength * slack) / MathF.PI);
            for (int k = 1; k < n - 1; k++) Points[k] += down * (Sag * MathF.Sin(MathF.PI * _rest.Arc[k] / restLength));
        }
        else if (length > restLength * (1f + tuning.MaxStretch))
        {
            Array.Copy(Points, _blend, n);
            float lo = 0f, hi = 1f;
            for (int step = 0; step < 6; step++)
            {
                float mid = 0.5f * (lo + hi);
                if (CurveLength(TowardChord(mid, first, last)) > restLength * (1f + tuning.MaxStretch)) lo = mid; else hi = mid;
            }
            Straightened = hi;
            TowardChord(hi, first, last);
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
            for (int round = 0; round < tuning.Iterations; round++)
            {
                for (int k = 1; k < n - 1; k++) Points[k] = _blend[k] + _push[k];
                if (PushOut(capsules, room, down) == 0) break;
                for (int k = 1; k < n - 1; k++) _push[k] = Points[k] - _blend[k];
                for (int pass = 0; pass < 2; pass++)
                    for (int k = 1; k < n - 1; k++) _push[k] = 0.5f * _push[k] + 0.25f * (_push[k - 1] + _push[k + 1]);
            }
            for (int k = 1; k < n - 1; k++) Points[k] = _blend[k] + _push[k];
            Pushed = PushOut(capsules, room, down);
            // Out of one capsule into a neighbour (an arm against a shoulder pad): settle, a little past the surface so the crease between two capsules is left too.
            for (int again = 0, moved = Pushed; again < 6 && moved > 0; again++) moved = PushOut(capsules, room + 0.002f * (again + 1), down, onlyHit: true);
        }
        Points[0] = first; Points[n - 1] = last;
        LengthRatio = CurveLength(Points) / restLength;

        // Frames follow the bent curve: each blended frame turned the least way onto the new tangent; the two ends keep the weapon's and the pack's frames exactly.
        for (int k = 1; k < n - 1; k++)
        {
            var t = Points[k + 1] - Points[k - 1];
            if (t.LengthSquared() < 1e-12f) continue;
            t = Vector3.Normalize(t);
            var x = Vector3.Transform(Vector3.UnitX, Rotations[k]);
            Rotations[k] = Quaternion.Normalize(Quaternion.Concatenate(Rotations[k], Turn(x, t)));
        }
    }

    Vector3[] TowardChord(float amount, Vector3 first, Vector3 last)
    {
        int n = _rest.Count;
        for (int k = 1; k < n - 1; k++)
            Points[k] = Vector3.Lerp(_blend[k], Vector3.Lerp(first, last, _rest.Arc[k] / _rest.Length), amount);
        return Points;
    }

    /// <summary>Marks the capsules whose box (grown by their reach) meets the curve's box grown by the sag and push room; returns how many.</summary>
    int Relevant(ReadOnlySpan<CableCapsule> capsules, float room)
    {
        if (_active.Length < capsules.Length) _active = new int[capsules.Length];   // grows once to the caller's capsule count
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
            if (cLo.X <= hi.X && cHi.X >= lo.X && cLo.Y <= hi.Y && cHi.Y >= lo.Y && cLo.Z <= hi.Z && cHi.Z >= lo.Z) _active[_activeCount++] = i;
        }
        return _activeCount;
    }

    /// <summary>Pushes the samples out of the relevant capsules; <paramref name="onlyHit"/>: only the samples the previous pass moved (the settling passes). Marks the moved samples.</summary>
    int PushOut(ReadOnlySpan<CableCapsule> capsules, float room, Vector3 down, bool onlyHit = false)
    {
        int pushed = 0;
        for (int k = 1; k < Points.Length - 1; k++)
        {
            if (onlyHit && !_hit[k]) continue;
            bool hit = false;
            for (int j = 0; j < _activeCount; j++)
            {
                var c = capsules[_active[j]];
                var p = Points[k];
                if (!CableGeometry.PushOutside(ref p, c, c.Radius + room, down)) continue;
                Points[k] = Vector3.Lerp(Points[k], p, _ramp[k]);   // the ends ride their weapon and pack (a hand on the gun near the plug does not kink the cable there)
                pushed++; hit = true;
            }
            _hit[k] = hit;
        }
        return pushed;
    }

    static float CurveLength(Vector3[] p)
    {
        float l = 0f;
        for (int i = 1; i < p.Length; i++) l += Vector3.Distance(p[i - 1], p[i]);
        return l;
    }

    static Quaternion RotationOf(in Matrix4x4 m)
    {
        var x = Vector3.Normalize(new Vector3(m.M11, m.M12, m.M13));
        var y = new Vector3(m.M21, m.M22, m.M23);
        return CableRest.FromAxes(x, y);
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

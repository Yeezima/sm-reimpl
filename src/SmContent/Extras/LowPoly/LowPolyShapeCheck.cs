using System;
using System.Collections.Generic;
using System.Numerics;

namespace SmContent.Extras.LowPoly;

/// <summary>
/// The shape check's verdict: <see cref="FarSimplified"/> samples of the simplified surface lie further than the tolerance from the source (a sheet across an
/// opening), <see cref="FarSource"/> samples of the source lie further than it from the simplified surface (a lost corner or piece); the worst distance found
/// each way (0 when none is far; measured up to the mesh's size); <see cref="Samples"/> points tested in all; <see cref="OverBudget"/>: a direction would need
/// more than <see cref="LowPolyShapeCheck.MaxSamplesPerDirection"/> samples, so the mesh fails unchecked (fail-safe).
/// </summary>
public readonly record struct LowPolyShapeResult(bool Pass, int FarSimplified, int FarSource, float WorstSimplified, float WorstSource, int Samples, float Tolerance, bool OverBudget = false)
{
    public override string ToString() => OverBudget
        ? $"FAIL: too big to check ({Samples} samples before the budget of {LowPolyShapeCheck.MaxSamplesPerDirection} a direction), tolerance {Tolerance:0.###} m"
        : $"{(Pass ? "pass" : "FAIL")}: simplified->source {FarSimplified} far (worst {WorstSimplified:0.###} m), source->simplified {FarSource} far (worst {WorstSource:0.###} m), {Samples} samples, tolerance {Tolerance:0.###} m";
}

/// <summary>
/// The low-poly look's two-way shape check (lowpoly-shapes-1218 T1; engine-free, tested in LowPolyShapeTests): a simplified mesh against its source, both ways
/// (distances to the nearest point on any triangle of the other side, through a bounding volume tree). Simplified to source catches a sheet laid across an
/// opening; source to simplified catches a corner moved or a piece lost.
/// <para>
/// What is sampled, each way (review 1, R4: before, a grid capped at 24 samples an edge and a coarser grid past the budget let a long sheet over a narrow opening
/// pass): every vertex once; a triangle the other side also has (the same three vertices) is skipped, it lies on the other side exactly; a triangle whose
/// corners lie within d of the other side and whose longest edge is L is skipped when d + L / sqrt(3) is within the tolerance (every point of a triangle lies
/// within L / sqrt(3) of a corner, and the distance moves by at most the distance moved); every other triangle gets a lattice with rows at most half
/// <see cref="SampleSpacing"/> tolerances apart and samples along a row at most <see cref="SampleSpacing"/> apart, with no cap per triangle, so every point
/// lies within 1.42 tolerances of a sample. The guarantee: any point further than 2.5 tolerances from the other side is found (a sheet across an opening
/// wider than 5 tolerances, 0.75 m at the 0.15 m map tolerance; a corner or piece moved that far). A direction that would need more than
/// <see cref="MaxSamplesPerDirection"/> samples is not sampled: the mesh fails (it then takes its next step and in the end its exact triangles).
/// </para>
/// </summary>
public static class LowPolyShapeCheck
{
    /// <summary>The most samples one way; a mesh that would need more fails unchecked (fail-safe: never passed on a coarser look).</summary>
    public const int MaxSamplesPerDirection = 600_000;

    /// <summary>The lattice's spacing along a row, in tolerances (rows half that apart): every point of a sampled triangle within 1.42 tolerances of a sample.</summary>
    public const float SampleSpacing = 2f;

    /// <summary>Far samples measured exactly for the report: the first ones, then every 16th (the rest only counted).</summary>
    const int Measured = 32;

    static readonly float InvSqrt3 = 1f / MathF.Sqrt(3f);

    /// <summary>
    /// Compares <paramref name="simplified"/> with <paramref name="source"/> (both triangle lists over <paramref name="positions"/>). With
    /// <paramref name="stopAfter"/> a direction stops counting once that many of its samples are far (the verdict is the same; the counts are then lower bounds).
    /// </summary>
    public static LowPolyShapeResult Compare(Vector3[] positions, int[] source, int[] simplified, float tolerance, int stopAfter = int.MaxValue)
    {
        if (ReferenceEquals(source, simplified)) return new(true, 0, 0, 0f, 0f, 0, tolerance);
        var srcTree = Tree.Build(positions, source);
        var simTree = Tree.Build(positions, simplified);
        var srcSet = Triangles(positions, source);
        var simSet = Triangles(positions, simplified);
        float size = MathF.Max(srcTree.Size, simTree.Size);
        var a = OneWay(positions, simplified, srcSet, srcTree, tolerance, size, stopAfter);
        if (a.Over) return new(false, a.Far, 0, a.Worst, 0f, a.Samples, tolerance, OverBudget: true);
        var b = a.Far >= stopAfter ? (Far: 0, Worst: 0f, Samples: 0, Over: false) : OneWay(positions, source, simSet, simTree, tolerance, size, stopAfter);
        if (b.Over) return new(false, a.Far, b.Far, a.Worst, b.Worst, a.Samples + b.Samples, tolerance, OverBudget: true);
        return new(a.Far == 0 && b.Far == 0, a.Far, b.Far, a.Worst, b.Worst, a.Samples + b.Samples, tolerance);
    }

    /// <summary>The valid triangles of <paramref name="ix"/> as sorted vertex triples.</summary>
    static HashSet<(int, int, int)> Triangles(Vector3[] p, int[] ix)
    {
        var set = new HashSet<(int, int, int)>(ix.Length / 3);
        for (int i = 0; i + 2 < ix.Length; i += 3)
            if (Valid(p, ix[i], ix[i + 1], ix[i + 2])) set.Add(Sorted(ix[i], ix[i + 1], ix[i + 2]));
        return set;
    }

    static bool Valid(Vector3[] p, int a, int b, int c) => (uint)a < (uint)p.Length && (uint)b < (uint)p.Length && (uint)c < (uint)p.Length;

    static (int, int, int) Sorted(int a, int b, int c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
        return (a, b, c);
    }

    static (int Far, float Worst, int Samples, bool Over) OneWay(Vector3[] p, int[] from, HashSet<(int, int, int)> other, Tree to, float tol, float size, int stopAfter)
    {
        int tc = from.Length / 3;
        if (tc == 0) return (0, 0f, 0, false);
        if (to.Empty) return (tc, size, tc, false);   // nothing to be near
        float spacing = MathF.Max(SampleSpacing * tol, 1e-6f);
        int far = 0, samples = 0;
        float worst = 0f;
        // the vertices, once each: their distances (up to the tolerance) also decide which triangles need no lattice
        var near = new Dictionary<int, float>();
        bool Far(Vector3 q, out float d)
        {
            samples++;
            d = to.Nearest(q, tol);
            if (d < tol) return false;
            far++;
            if (far <= Measured || far % 16 == 0) worst = MathF.Max(worst, to.Nearest(q, size));   // the first ones and every 16th after
            return true;
        }
        for (int t = 0; t < tc && far < stopAfter; t++)
        {
            int ia = from[3 * t], ib = from[3 * t + 1], ic = from[3 * t + 2];
            if (!Valid(p, ia, ib, ic)) continue;
            foreach (int i in (ReadOnlySpan<int>)[ia, ib, ic])
                if (!near.ContainsKey(i)) { Far(p[i], out float d); near[i] = d; }
        }
        // the triangles that need a lattice, and its size: past the budget nothing more is sampled (fail-safe)
        var lattice = new List<int>();
        long budget = MaxSamplesPerDirection - (long)samples;
        long need = 0;
        for (int t = 0; t < tc && far < stopAfter; t++)
        {
            int ia = from[3 * t], ib = from[3 * t + 1], ic = from[3 * t + 2];
            if (!Valid(p, ia, ib, ic) || other.Contains(Sorted(ia, ib, ic))) continue;
            Vector3 a = p[ia], b = p[ib], c = p[ic];
            float longest = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
            float corners = MathF.Max(near.GetValueOrDefault(ia), MathF.Max(near.GetValueOrDefault(ib), near.GetValueOrDefault(ic)));
            if (corners + longest * InvSqrt3 <= tol) continue;   // every point within the tolerance already
            need += Lattice(a, b, c, spacing, null);
            if (need > budget) return (far, far > 0 ? MathF.Max(worst, tol) : 0f, samples, true);
            lattice.Add(t);
        }
        foreach (int t in lattice)
        {
            if (far >= stopAfter) break;
            Lattice(p[from[3 * t]], p[from[3 * t + 1]], p[from[3 * t + 2]], spacing, q =>
            {
                samples++;
                if (to.Within(q, tol)) return;   // a lattice point needs only the verdict: the first triangle within the tolerance ends the search
                far++;
                if (far <= Measured || far % 16 == 0) worst = MathF.Max(worst, to.Nearest(q, size));
            });
        }
        return (far, far > 0 ? MathF.Max(worst, tol) : 0f, samples, false);
    }

    /// <summary>
    /// The lattice of triangle abc without its corners: rows parallel to the longest edge at most <paramref name="spacing"/> / 2 apart, points along each row
    /// at most <paramref name="spacing"/> apart (every point of the triangle within 0.71 spacings of one). Calls <paramref name="visit"/> for each (none: counts).
    /// </summary>
    static long Lattice(Vector3 a, Vector3 b, Vector3 c, float spacing, Action<Vector3>? visit)
    {
        // the longest edge p0-p1 as the base, p2 the apex
        float ab = Vector3.DistanceSquared(a, b), bc = Vector3.DistanceSquared(b, c), ca = Vector3.DistanceSquared(c, a);
        (Vector3 p0, Vector3 p1, Vector3 p2) = ab >= bc && ab >= ca ? (a, b, c) : bc >= ca ? (b, c, a) : (c, a, b);
        float baseLen = Vector3.Distance(p0, p1);
        if (baseLen <= 0f) return 0;
        float height = Vector3.Cross(p1 - p0, p2 - p0).Length() / baseLen;
        int rows = Math.Max(1, (int)MathF.Ceiling(height / (0.5f * spacing)));
        long count = 0;
        for (int j = 0; j < rows; j++)   // the last row (the apex alone) is a corner
        {
            float t = j / (float)rows;
            var l0 = Vector3.Lerp(p0, p2, t);
            var l1 = Vector3.Lerp(p1, p2, t);
            int n = Math.Max(1, (int)MathF.Ceiling(baseLen * (1f - t) / spacing));
            for (int i = 0; i <= n; i++)
            {
                if (j == 0 && (i == 0 || i == n)) continue;   // the base's ends are corners
                count++;
                visit?.Invoke(Vector3.Lerp(l0, l1, i / (float)n));
            }
        }
        return count;
    }

    /// <summary>The closest point of triangle abc to q (Ericson, Real-Time Collision Detection 5.1.5).</summary>
    static Vector3 Closest(Vector3 q, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a; var ac = c - a; var ap = q - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f) return a;
        var bp = q - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3) return b;
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + d1 / (d1 - d3) * ab;
        var cp = q - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6) return c;
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + d2 / (d2 - d6) * ac;
        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (d4 - d3) / (d4 - d3 + (d5 - d6)) * (c - b);
        float denom = 1f / (va + vb + vc);
        return a + ab * (vb * denom) + ac * (vc * denom);
    }

    /// <summary>A bounding volume tree over triangles (median splits, leaves of up to four).</summary>
    sealed class Tree
    {
        readonly Vector3[] _a, _b, _c;              // triangle corners
        readonly Vector3[] _lo, _hi;                // node boxes
        readonly int[] _left, _start, _count;       // inner: left child (right = left + 1); leaf: _count > 0
        int _nodes;

        public bool Empty => _a.Length == 0;
        public float Size { get; }

        Tree(Vector3[] a, Vector3[] b, Vector3[] c)
        {
            _a = a; _b = b; _c = c;
            int n = Math.Max(1, 2 * a.Length);
            _lo = new Vector3[n]; _hi = new Vector3[n]; _left = new int[n]; _start = new int[n]; _count = new int[n];
            if (a.Length == 0) return;
            var order = new int[a.Length];
            var centre = new Vector3[a.Length];
            for (int i = 0; i < order.Length; i++) { order[i] = i; centre[i] = (a[i] + b[i] + c[i]) / 3f; }
            _nodes = 1;
            BuildNode(0, order, centre, 0, order.Length);
            // reorder the triangles into leaf order
            var na = new Vector3[a.Length]; var nb = new Vector3[a.Length]; var nc = new Vector3[a.Length];
            for (int i = 0; i < order.Length; i++) { na[i] = a[order[i]]; nb[i] = b[order[i]]; nc[i] = c[order[i]]; }
            Array.Copy(na, _a, na.Length); Array.Copy(nb, _b, nb.Length); Array.Copy(nc, _c, nc.Length);
            var d = _hi[0] - _lo[0];
            Size = MathF.Max(d.Length(), 1e-6f);
        }

        public static Tree Build(Vector3[] p, int[] ix)
        {
            var a = new List<Vector3>(ix.Length / 3); var b = new List<Vector3>(ix.Length / 3); var c = new List<Vector3>(ix.Length / 3);
            for (int i = 0; i + 2 < ix.Length; i += 3)
            {
                if ((uint)ix[i] >= (uint)p.Length || (uint)ix[i + 1] >= (uint)p.Length || (uint)ix[i + 2] >= (uint)p.Length) continue;
                a.Add(p[ix[i]]); b.Add(p[ix[i + 1]]); c.Add(p[ix[i + 2]]);
            }
            return new Tree(a.ToArray(), b.ToArray(), c.ToArray());
        }

        void BuildNode(int node, int[] order, Vector3[] centre, int start, int count)
        {
            var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
            var clo = new Vector3(float.MaxValue); var chi = new Vector3(float.MinValue);
            for (int i = start; i < start + count; i++)
            {
                int t = order[i];
                lo = Vector3.Min(lo, Vector3.Min(_a[t], Vector3.Min(_b[t], _c[t])));
                hi = Vector3.Max(hi, Vector3.Max(_a[t], Vector3.Max(_b[t], _c[t])));
                clo = Vector3.Min(clo, centre[t]); chi = Vector3.Max(chi, centre[t]);
            }
            _lo[node] = lo; _hi[node] = hi;
            var ext = chi - clo;
            if (count <= 4 || ext.LengthSquared() <= 0f)
            {
                _start[node] = start; _count[node] = count;
                return;
            }
            int axis = ext.X >= ext.Y && ext.X >= ext.Z ? 0 : ext.Y >= ext.Z ? 1 : 2;
            Array.Sort(order, start, count, Comparer<int>.Create((x, y) =>
            {
                int r = Axis(centre[x], axis).CompareTo(Axis(centre[y], axis));
                return r != 0 ? r : x.CompareTo(y);
            }));
            int half = count / 2;
            int left = _nodes; _nodes += 2;
            _left[node] = left; _count[node] = 0;
            BuildNode(left, order, centre, start, half);
            BuildNode(left + 1, order, centre, start + half, count - half);
        }

        static float Axis(Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        static float BoxDistanceSquared(Vector3 q, Vector3 lo, Vector3 hi)
        {
            var d = Vector3.Max(Vector3.Max(lo - q, q - hi), Vector3.Zero);
            return d.LengthSquared();
        }

        /// <summary>Whether some triangle lies within <paramref name="r"/> of <paramref name="q"/>.</summary>
        public bool Within(Vector3 q, float r)
        {
            if (Empty) return false;
            float r2 = r * r;
            Span<int> stack = stackalloc int[128];
            int sp = 0;
            stack[sp++] = 0;
            while (sp > 0)
            {
                int node = stack[--sp];
                if (BoxDistanceSquared(q, _lo[node], _hi[node]) > r2) continue;
                if (_count[node] > 0)
                {
                    for (int i = _start[node]; i < _start[node] + _count[node]; i++)
                        if (Vector3.DistanceSquared(q, Closest(q, _a[i], _b[i], _c[i])) <= r2) return true;
                    continue;
                }
                if (sp + 2 > stack.Length) return NearestSlow(q, r) <= r;
                stack[sp++] = _left[node]; stack[sp++] = _left[node] + 1;
            }
            return false;
        }

        /// <summary>The distance to the nearest triangle, searched up to <paramref name="limit"/> (beyond: the limit).</summary>
        public float Nearest(Vector3 q, float limit)
        {
            if (Empty) return limit;
            float best2 = limit * limit;
            Span<int> stack = stackalloc int[128];
            int sp = 0;
            stack[sp++] = 0;
            while (sp > 0)
            {
                int node = stack[--sp];
                if (BoxDistanceSquared(q, _lo[node], _hi[node]) > best2) continue;
                if (_count[node] > 0)
                {
                    for (int i = _start[node]; i < _start[node] + _count[node]; i++)
                        best2 = MathF.Min(best2, Vector3.DistanceSquared(q, Closest(q, _a[i], _b[i], _c[i])));
                    continue;
                }
                if (sp + 2 > stack.Length) return MathF.Min(MathF.Sqrt(best2), NearestSlow(q, limit));
                stack[sp++] = _left[node]; stack[sp++] = _left[node] + 1;
            }
            return MathF.Sqrt(best2);
        }

        float NearestSlow(Vector3 q, float limit)
        {
            float best2 = limit * limit;
            for (int i = 0; i < _a.Length; i++) best2 = MathF.Min(best2, Vector3.DistanceSquared(q, Closest(q, _a[i], _b[i], _c[i])));
            return MathF.Sqrt(best2);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Numerics;

namespace SmContent.Extras.LowPoly;

/// <summary>One surface of a mesh as the simplifier sees it: its own vertex positions and its triangle list (indices into them).</summary>
public sealed record LowPolySurfaceIn(Vector3[] Positions, int[] Indices);

/// <summary>
/// One simplified surface: <see cref="Extra"/> lists vertices it borrows from the mesh's other surfaces (each a <c>(surface, vertex)</c> pair, appended after the
/// surface's own vertices with all their attributes copied); <see cref="Indices"/> index the surface's own vertices followed by those extras.
/// </summary>
public sealed record LowPolySurfaceOut(int[] Indices, (int Surface, int Vertex)[] Extra);

/// <summary>
/// The surfaces of one mesh joined into one welded triangle soup for the simplifier, then split back (lowpoly-mode-1213 B1; engine-free, tested in
/// LowPolyGeometryTests). Spike B0 simplified each material range on its own, and their shared edges drifted apart (cracks: sky-coloured slivers on Prison
/// Yard's wall panels). Here the whole mesh is welded by position first, so every surface's border vertex is one vertex for the simplifier; whatever it keeps or
/// collapses there is the same for the surfaces on both sides, and the result is as closed as the source. The simplifier must be a vertex-subset one (each output
/// index is an input vertex: Godot's meshoptimizer is): no new positions, so a vertex's skin weights, colours and UVs stay its own.
/// </summary>
public sealed class LowPolyJoin
{
    /// <summary>Welded vertex positions (one per distinct position over all surfaces).</summary>
    public Vector3[] Positions { get; }

    /// <summary>The joined triangle list over <see cref="Positions"/> (degenerate triangles after the weld are dropped).</summary>
    public int[] Indices { get; }

    /// <summary>The surface (material range) of each triangle of <see cref="Indices"/>: the simplifier keeps the seams between surfaces (lowpoly-shapes-1218).</summary>
    public int[] TriangleSurfaces { get; }

    readonly int _surfaces;
    readonly int[][] _weldOf;                       // [surface][vertex] -> welded id
    readonly List<(int Surface, int Vertex)>[] _at; // welded id -> the source vertices with that position, surfaces ascending, then vertices ascending

    LowPolyJoin(Vector3[] positions, int[] indices, int[] triangleSurfaces, int surfaces, int[][] weldOf, List<(int, int)>[] at)
    {
        Positions = positions; Indices = indices; TriangleSurfaces = triangleSurfaces; _surfaces = surfaces; _weldOf = weldOf; _at = at;
    }

    /// <summary>The source triangle count (all surfaces).</summary>
    public int SourceTriangles { get; private init; }

    /// <summary>Welds <paramref name="surfaces"/> by exact position (bit-equal floats: the DCM and model data share their seam positions exactly).</summary>
    public static LowPolyJoin Build(IReadOnlyList<LowPolySurfaceIn> surfaces)
    {
        var id = new Dictionary<Vector3, int>();
        var positions = new List<Vector3>();
        var at = new List<List<(int, int)>>();
        var weldOf = new int[surfaces.Count][];
        var indices = new List<int>();
        var triangleSurfaces = new List<int>();
        int source = 0;
        for (int s = 0; s < surfaces.Count; s++)
        {
            var p = surfaces[s].Positions;
            var w = weldOf[s] = new int[p.Length];
            for (int v = 0; v < p.Length; v++)
            {
                if (!id.TryGetValue(p[v], out int k))
                {
                    id[p[v]] = k = positions.Count;
                    positions.Add(p[v]);
                    at.Add(new List<(int, int)>());
                }
                w[v] = k;
                at[k].Add((s, v));
            }
            var ix = surfaces[s].Indices;
            for (int i = 0; i + 2 < ix.Length; i += 3)
            {
                source++;
                if ((uint)ix[i] >= (uint)p.Length || (uint)ix[i + 1] >= (uint)p.Length || (uint)ix[i + 2] >= (uint)p.Length) continue;   // a bad index: dropped
                int a = w[ix[i]], b = w[ix[i + 1]], c = w[ix[i + 2]];
                if (a == b || b == c || a == c) continue;
                indices.Add(a); indices.Add(b); indices.Add(c);
                triangleSurfaces.Add(s);
            }
        }
        return new LowPolyJoin(positions.ToArray(), indices.ToArray(), triangleSurfaces.ToArray(), surfaces.Count, weldOf, at.ToArray()) { SourceTriangles = source };
    }

    /// <summary>
    /// The surface a simplified triangle belongs to: the lowest surface that owns all three of its positions; else the surface owning most of them (ties: the
    /// lowest). A triangle of the source keeps its surface unless an edge collapse carried it onto a seam; there it takes a neighbour's, which changes only its
    /// flat colour, never its shape.
    /// </summary>
    public int SurfaceOf(int a, int b, int c)
    {
        Span<int> count = _surfaces <= 64 ? stackalloc int[_surfaces] : new int[_surfaces];
        count.Clear();
        foreach (int k in (ReadOnlySpan<int>)[a, b, c])
        {
            int last = -1;
            foreach (var (s, _) in _at[k]) if (s != last) { count[s]++; last = s; }
        }
        int best = 0;
        for (int s = 0; s < _surfaces; s++) { if (count[s] == 3) return s; if (count[s] > count[best]) best = s; }
        return best;
    }

    /// <summary>
    /// Splits the simplifier's output (a triangle list over <see cref="Positions"/>) back into the surfaces: each triangle goes to <see cref="SurfaceOf"/>,
    /// each corner to that surface's first vertex at the position, or to a borrowed copy of another surface's vertex there. Degenerate and out-of-range
    /// triangles are dropped. A surface that keeps no triangle gets an empty list.
    /// </summary>
    public LowPolySurfaceOut[] Split(int[] simplified)
    {
        var indices = new List<int>[_surfaces];
        var extras = new List<(int, int)>[_surfaces];
        var extraAt = new Dictionary<int, int>[_surfaces];
        for (int s = 0; s < _surfaces; s++) { indices[s] = new(); extras[s] = new(); extraAt[s] = new(); }
        for (int i = 0; i + 2 < simplified.Length; i += 3)
        {
            int a = simplified[i], b = simplified[i + 1], c = simplified[i + 2];
            if ((uint)a >= (uint)Positions.Length || (uint)b >= (uint)Positions.Length || (uint)c >= (uint)Positions.Length) continue;
            if (a == b || b == c || a == c) continue;
            int s = SurfaceOf(a, b, c);
            indices[s].Add(Corner(s, a)); indices[s].Add(Corner(s, b)); indices[s].Add(Corner(s, c));
        }
        var result = new LowPolySurfaceOut[_surfaces];
        for (int s = 0; s < _surfaces; s++) result[s] = new LowPolySurfaceOut(indices[s].ToArray(), extras[s].ToArray());
        return result;

        int Corner(int s, int k)
        {
            foreach (var (os, ov) in _at[k]) if (os == s) return ov;
            if (extraAt[s].TryGetValue(k, out int e)) return e;
            var (bs, bv) = _at[k][0];
            int index = _weldOf[s].Length + extras[s].Count;
            extras[s].Add((bs, bv));
            extraAt[s][k] = index;
            return index;
        }
    }

    /// <summary>The whole source, unsimplified, as surfaces again (what <see cref="Split"/> gives for the joined indices themselves; tests and the fallback).</summary>
    public LowPolySurfaceOut[] Identity() => Split(Indices);
}

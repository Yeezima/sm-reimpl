using System.Numerics;
using SmContent.Extras.LowPoly;

namespace SmNet.Tests.Extras.LowPoly;

/// <summary>
/// lowpoly-mode-1213 B1: the weld across surfaces and the split back (<see cref="LowPolyJoin"/>). Synthetic grids only. The point of the join is that the
/// surfaces of one mesh share their border vertices in the simplifier, so the result has no cracks where material ranges meet (spike B0's defect); the split
/// must give each surface valid indices and only original vertices (skin weights stay each vertex's own).
/// </summary>
public sealed class LowPolyGeometryTests
{
    /// <summary>An n x n quad grid over x in [x0, x0 + n], y in [0, n] with its own vertices (as a material range of a mesh has).</summary>
    static LowPolySurfaceIn Grid(int n, float x0)
    {
        var p = new List<Vector3>();
        var ix = new List<int>();
        for (int y = 0; y <= n; y++) for (int x = 0; x <= n; x++) p.Add(new Vector3(x0 + x, y, MathF.Sin((x0 + x) * 0.7f) * 0.1f));   // z from the global x: neighbouring grids share their seam exactly
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int a = y * (n + 1) + x;
                ix.AddRange([a, a + 1, a + n + 1, a + 1, a + n + 2, a + n + 1]);
            }
        return new LowPolySurfaceIn(p.ToArray(), ix.ToArray());
    }

    /// <summary>Every undirected edge used by exactly one triangle (the open boundary), as position pairs.</summary>
    static HashSet<(Vector3, Vector3)> OpenEdges(IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> triangles)
    {
        var count = new Dictionary<(Vector3, Vector3), int>();
        void Add(Vector3 a, Vector3 b)
        {
            var k = string.CompareOrdinal(a.ToString(), b.ToString()) < 0 ? (a, b) : (b, a);
            count[k] = count.GetValueOrDefault(k) + 1;
        }
        foreach (var (a, b, c) in triangles) { Add(a, b); Add(b, c); Add(c, a); }
        return count.Where(p => p.Value == 1).Select(p => p.Key).ToHashSet();
    }

    static IEnumerable<(Vector3, Vector3, Vector3)> Triangles(IReadOnlyList<LowPolySurfaceIn> src, LowPolySurfaceOut[] outs)
    {
        for (int s = 0; s < outs.Length; s++)
        {
            Vector3 P(int i) => i < src[s].Positions.Length ? src[s].Positions[i] : src[outs[s].Extra[i - src[s].Positions.Length].Surface].Positions[outs[s].Extra[i - src[s].Positions.Length].Vertex];
            var ix = outs[s].Indices;
            for (int i = 0; i + 2 < ix.Length; i += 3) yield return (P(ix[i]), P(ix[i + 1]), P(ix[i + 2]));
        }
    }

    [Fact]
    public void Two_surfaces_sharing_an_edge_weld_into_one_soup()
    {
        var surfaces = new[] { Grid(4, 0f), Grid(4, 4f) };   // they meet along x = 4
        var join = LowPolyJoin.Build(surfaces);
        Assert.Equal(25 + 25 - 5, join.Positions.Length);   // the shared column of 5 vertices is one
        Assert.Equal(2 * 4 * 4 * 2 * 3, join.Indices.Length);
        Assert.Equal(64, join.SourceTriangles);
    }

    [Fact]
    public void The_identity_split_gives_back_every_triangle_on_its_own_surface_with_no_borrowed_vertex()
    {
        var surfaces = new[] { Grid(3, 0f), Grid(3, 3f) };
        var outs = LowPolyJoin.Build(surfaces).Identity();
        Assert.Equal(2, outs.Length);
        for (int s = 0; s < 2; s++)
        {
            Assert.Empty(outs[s].Extra);
            Assert.Equal(surfaces[s].Indices.Length, outs[s].Indices.Length);
            Assert.All(outs[s].Indices, i => Assert.InRange(i, 0, surfaces[s].Positions.Length - 1));
        }
    }

    [Fact]
    public void A_simplified_soup_splits_without_cracks_between_the_surfaces()
    {
        var surfaces = new[] { Grid(6, 0f), Grid(6, 6f) };
        var join = LowPolyJoin.Build(surfaces);
        // a vertex-subset simplification of the soup (what meshoptimizer's edge collapses do): the seam column x = 6 collapsed onto x = 5, welded, so both
        // surfaces' sides move together; the triangles between x = 6 and 7 now reach from surface 0's column to surface 1's
        var collapse = new int[join.Positions.Length];
        for (int v = 0; v < collapse.Length; v++)
        {
            collapse[v] = v;
            var p = join.Positions[v];
            if (p.X == 6f) collapse[v] = Array.FindIndex(join.Positions, q => q.X == 5f && q.Y == p.Y);
        }
        var simplified = new List<int>();
        for (int i = 0; i < join.Indices.Length; i += 3)
        {
            int a = collapse[join.Indices[i]], b = collapse[join.Indices[i + 1]], c = collapse[join.Indices[i + 2]];
            if (a != b && b != c && a != c) simplified.AddRange([a, b, c]);
        }
        var outs = join.Split(simplified.ToArray());
        int total = outs.Sum(o => o.Indices.Length);
        Assert.Equal(simplified.Count, total);   // nothing lost, nothing added
        Assert.True(total < join.Indices.Length);
        for (int s = 0; s < outs.Length; s++)
        {
            int limit = surfaces[s].Positions.Length + outs[s].Extra.Length;
            Assert.All(outs[s].Indices, i => Assert.InRange(i, 0, limit - 1));
            Assert.All(outs[s].Extra, e => Assert.InRange(e.Vertex, 0, surfaces[e.Surface].Positions.Length - 1));
        }
        // no crack: the only open edges are the outline of the whole (12 x 6) sheet; the seam x = 6 left no gap
        var open = OpenEdges(Triangles(surfaces, outs));
        static bool Outline(Vector3 a, Vector3 b) => (a.Y == 0 && b.Y == 0) || (a.Y == 6 && b.Y == 6) || (a.X == 0 && b.X == 0) || (a.X == 12 && b.X == 12);
        Assert.NotEmpty(open);
        Assert.All(open, e => Assert.True(Outline(e.Item1, e.Item2), $"open edge {e}"));
        Assert.NotEmpty(outs.SelectMany(o => o.Extra));   // the stretched triangles borrowed a vertex across the seam
    }

    [Fact]
    public void A_triangle_moved_onto_a_seam_borrows_a_vertex_from_the_other_surface()
    {
        // surface 0 is a single triangle at x in [0, 1]; surface 1 a triangle at [1, 2] sharing the edge x = 1; the "simplified" output joins vertices
        // of both into one triangle: owned by neither surface entirely, it goes to the one owning more corners and borrows the other's vertex
        var s0 = new LowPolySurfaceIn([new(0, 0, 0), new(1, 0, 0), new(1, 1, 0)], [0, 1, 2]);
        var s1 = new LowPolySurfaceIn([new(1, 0, 0), new(2, 0, 0), new(1, 1, 0)], [0, 1, 2]);
        var join = LowPolyJoin.Build([s0, s1]);
        Assert.Equal(4, join.Positions.Length);
        int w0 = Array.IndexOf(join.Positions, new Vector3(0, 0, 0)), w2 = Array.IndexOf(join.Positions, new Vector3(2, 0, 0)), wTop = Array.IndexOf(join.Positions, new Vector3(1, 1, 0));
        var outs = join.Split([w0, w2, wTop]);
        int owner = outs[0].Indices.Length > 0 ? 0 : 1;
        Assert.Equal(3, outs[owner].Indices.Length);
        Assert.Empty(outs[1 - owner].Indices);
        Assert.Single(outs[owner].Extra);
        Assert.Equal(1 - owner, outs[owner].Extra[0].Surface);
        Assert.Equal(3, outs[owner].Indices.Count(i => i < 3) + outs[owner].Indices.Count(i => i == 3));
    }

    [Fact]
    public void Degenerate_and_out_of_range_triangles_are_dropped()
    {
        var join = LowPolyJoin.Build([Grid(2, 0f)]);
        var outs = join.Split([0, 0, 1, 0, 1, 9999, -1, 2, 3, 0, 1, 3]);
        Assert.Equal(3, outs[0].Indices.Length);
        var bad = LowPolyJoin.Build([new LowPolySurfaceIn([new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [0, 1, 7, 0, 0, 1, 0, 1, 2])]);
        Assert.Equal(3, bad.Indices.Length);
        Assert.Equal(3, bad.SourceTriangles);
    }

    [Fact]
    public void Same_position_vertices_inside_one_surface_keep_the_first_and_share_its_attributes()
    {
        // a UV seam: two vertices at one position in one surface (index 1 and 3); the split points every corner there at the first
        var s = new LowPolySurfaceIn([new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(1, 0, 0), new(1, 1, 0)], [0, 1, 2, 3, 4, 2]);
        var join = LowPolyJoin.Build([s]);
        Assert.Equal(4, join.Positions.Length);
        var outs = join.Identity();
        Assert.DoesNotContain(3, outs[0].Indices);
        Assert.Empty(outs[0].Extra);
    }
}

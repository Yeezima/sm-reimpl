using System.Numerics;
using SmContent.Extras.LowPoly;

namespace SmNet.Tests.Extras.LowPoly;

/// <summary>
/// lowpoly-shapes-1218 T1: the protected simplifier (<see cref="LowPolySimplifier"/>), the two-way shape check (<see cref="LowPolyShapeCheck"/>) and the per-mesh
/// fallback (<see cref="LowPolyReduce"/>). Synthetic fixtures only (no original bytes): a wall with a tunnel through it, a single-sided wall with a doorway, a gate
/// (two pillars and a lintel: the arch's corners) and a thin pillar. The owner's defects (2026-12-18): a tunnel entrance drawn as a solid wall, an arch with wrong
/// corners. Before T1 the map meshes were simplified with no protection of open edges or corners and an error cap of half the box side; the "unprotected" runs
/// here reproduce that setting (no locks, that cap, the 0.20 target) and the shape check fails them.
/// </summary>
public sealed class LowPolyShapeTests
{
    // ---- fixtures ----

    /// <summary>
    /// A closed voxel solid: every face between a solid cell and an empty one (or the outside) as two triangles, wound outward. Cell sizes per axis; corners at
    /// exact multiples, so shared corners are bit-equal and weld.
    /// </summary>
    static LowPolySurfaceIn Voxels(int nx, int ny, int nz, Vector3 cell, Func<int, int, int, bool> solid)
    {
        var p = new List<Vector3>();
        var ix = new List<int>();
        bool S(int x, int y, int z) => x >= 0 && y >= 0 && z >= 0 && x < nx && y < ny && z < nz && solid(x, y, z);
        Vector3 V(int x, int y, int z) => new(x * cell.X, y * cell.Y, z * cell.Z);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)   // a b c d counter-clockwise seen from outside
        {
            int i = p.Count;
            p.AddRange([a, b, c, d]);
            ix.AddRange([i, i + 1, i + 2, i, i + 2, i + 3]);
        }
        for (int x = 0; x < nx; x++)
            for (int y = 0; y < ny; y++)
                for (int z = 0; z < nz; z++)
                {
                    if (!S(x, y, z)) continue;
                    if (!S(x + 1, y, z)) Quad(V(x + 1, y, z), V(x + 1, y + 1, z), V(x + 1, y + 1, z + 1), V(x + 1, y, z + 1));
                    if (!S(x - 1, y, z)) Quad(V(x, y, z), V(x, y, z + 1), V(x, y + 1, z + 1), V(x, y + 1, z));
                    if (!S(x, y + 1, z)) Quad(V(x, y + 1, z), V(x, y + 1, z + 1), V(x + 1, y + 1, z + 1), V(x + 1, y + 1, z));
                    if (!S(x, y - 1, z)) Quad(V(x, y, z), V(x + 1, y, z), V(x + 1, y, z + 1), V(x, y, z + 1));
                    if (!S(x, y, z + 1)) Quad(V(x, y, z + 1), V(x + 1, y, z + 1), V(x + 1, y + 1, z + 1), V(x, y + 1, z + 1));
                    if (!S(x, y, z - 1)) Quad(V(x, y, z), V(x, y + 1, z), V(x + 1, y + 1, z), V(x + 1, y, z));
                }
        return new LowPolySurfaceIn(p.ToArray(), ix.ToArray());
    }

    /// <summary>A wall 5 m wide, 0.5 m thick, 3 m high with a tunnel 1 m wide and 1.25 m high through it (x 2..3 m, z 0.75..2 m): the tunnel entrance.</summary>
    static LowPolySurfaceIn TunnelWall() => Voxels(20, 2, 12, new Vector3(0.25f), (x, _, z) => !(x >= 8 && x < 12 && z >= 3 && z < 8));

    /// <summary>A gate 4 m wide and 3 m high: two pillars 1 m wide, a lintel 1 m deep, the opening 2 m by 2 m from the ground (inner corners at x 1 and 3 m, z 2 m).</summary>
    static LowPolySurfaceIn Gate() => Voxels(16, 2, 12, new Vector3(0.25f), (x, _, z) => x < 4 || x >= 12 || z >= 8);

    /// <summary>
    /// A tunnel entrance as a real map piece is built: few, large faces (1 m cells), so the 0.20 target cannot be met by dropping flat in-between vertices alone and
    /// something of the shape has to give (a wall 5 m wide, 0.5 m thick, 3 m high, the tunnel 1 m square at x 2..3 m, z 1..2 m).
    /// </summary>
    static LowPolySurfaceIn CoarseTunnelWall() => Voxels(5, 1, 3, new Vector3(1f, 0.5f, 1f), (x, _, z) => !(x == 2 && z == 1));

    /// <summary>A coarse gate (1 m cells): pillars 1 m wide, a 1 m lintel, the opening 1 m wide and 2 m high.</summary>
    static LowPolySurfaceIn CoarseGate() => Voxels(3, 1, 3, new Vector3(1f, 0.5f, 1f), (x, _, z) => x != 1 || z == 2);

    /// <summary>A thin pillar 0.1 m square and 2.4 m tall, in 24 storeys.</summary>
    static LowPolySurfaceIn Pillar() => Voxels(1, 1, 24, new Vector3(0.1f), (_, _, _) => true);

    /// <summary>A single-sided wall (one quad grid, open edges) 6 m by 4 m in 0.25 m quads with a doorway 1.5 m wide and 2.5 m high from its bottom edge.</summary>
    static LowPolySurfaceIn DoorwaySheet()
    {
        const int nx = 24, nz = 16;
        var p = new List<Vector3>();
        var ix = new List<int>();
        for (int z = 0; z <= nz; z++) for (int x = 0; x <= nx; x++) p.Add(new Vector3(x * 0.25f, 0f, z * 0.25f));
        for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                if (x >= 9 && x < 15 && z < 10) continue;   // the doorway
                int a = z * (nx + 1) + x;
                ix.AddRange([a, a + nx + 1, a + 1, a + 1, a + nx + 1, a + nx + 2]);
            }
        return new LowPolySurfaceIn(p.ToArray(), ix.ToArray());
    }

    static LowPolyJoin Join(LowPolySurfaceIn s) => LowPolyJoin.Build([s]);

    static float Extent(Vector3[] p)
    {
        var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
        foreach (var v in p) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
        var d = hi - lo;
        return MathF.Max(d.X, MathF.Max(d.Y, d.Z));
    }

    /// <summary>The setting before T1: no protection, the error cap of half the box side (B1's MapMaxRelativeError 0.5), the 0.20 target.</summary>
    static int[] Unprotected(LowPolyJoin j) =>
        LowPolySimplifier.Simplify(j.Positions, j.Indices, j.TriangleSurfaces, new LowPolySimplifyOptions(LowPolyRules.TargetIndices(j.Indices.Length, skinned: false), 0.5f * Extent(j.Positions), Protect: false));

    static LowPolyShapeResult Check(LowPolyJoin j, int[] simplified) =>
        LowPolyShapeCheck.Compare(j.Positions, j.Indices, simplified, LowPolyRules.ShapeTolerance(Extent(j.Positions), skinned: false));

    /// <summary>Whether the segment from <paramref name="from"/> to <paramref name="to"/> crosses any triangle (Moller-Trumbore).</summary>
    static bool Blocked(Vector3[] p, int[] ix, Vector3 from, Vector3 to)
    {
        var dir = to - from;
        for (int i = 0; i + 2 < ix.Length; i += 3)
        {
            Vector3 a = p[ix[i]], b = p[ix[i + 1]], c = p[ix[i + 2]];
            var e1 = b - a; var e2 = c - a;
            var h = Vector3.Cross(dir, e2);
            float det = Vector3.Dot(e1, h);
            if (MathF.Abs(det) < 1e-12f) continue;
            float f = 1f / det;
            var s = from - a;
            float u = f * Vector3.Dot(s, h);
            if (u < 0f || u > 1f) continue;
            var q = Vector3.Cross(s, e1);
            float v = f * Vector3.Dot(dir, q);
            if (v < 0f || u + v > 1f) continue;
            float t = f * Vector3.Dot(e2, q);
            if (t > 0f && t < 1f) return true;
        }
        return false;
    }

    /// <summary>Every source position kept is a source position (vertex subset): the output indexes the welded positions only.</summary>
    static void AssertSubset(LowPolyJoin j, int[] simplified)
    {
        Assert.Equal(0, simplified.Length % 3);
        Assert.All(simplified, i => Assert.InRange(i, 0, j.Positions.Length - 1));
    }

    // ---- the defects, and the check catching them (FAIL-T1) ----

    [Fact]
    public void Unprotected_simplification_fails_the_shape_check_on_the_tunnel_and_the_gate()
    {
        var passed = new List<string>();
        foreach (var (name, fixture) in new[] { ("tunnel", CoarseTunnelWall()), ("gate", CoarseGate()) })
        {
            var j = Join(fixture);
            var r = Check(j, Unprotected(j));
            if (r.Pass) passed.Add($"{name} ({r})");
        }
        Assert.True(passed.Count == 0, "the unprotected simplification passed: " + string.Join("; ", passed));
    }

    [Fact]
    public void A_thin_pillar_broken_into_detached_pieces_fails_the_check_in_the_source_to_simplified_direction()
    {
        // B1's defect on Prison Yard's walkway rail: thin parts broke into detached triangles. Here the pillar's side faces between 0.6 m and 1.8 m are gone
        // (two caps and stubs left), as a vertex-subset result can draw it
        var j = Join(Pillar());
        var broken = new List<int>();
        for (int t = 0; t < j.Indices.Length / 3; t++)
        {
            var c = (j.Positions[j.Indices[3 * t]] + j.Positions[j.Indices[3 * t + 1]] + j.Positions[j.Indices[3 * t + 2]]) / 3f;
            if (c.Z < 0.6f || c.Z > 1.8f) broken.AddRange(j.Indices.AsSpan(3 * t, 3).ToArray());
        }
        var r = Check(j, broken.ToArray());
        Assert.False(r.Pass);
        Assert.True(r.FarSource > 0 && r.FarSimplified == 0, r.ToString());
        Assert.True(r.WorstSource > 0.3f, r.ToString());
    }

    [Fact]
    public void The_protected_path_keeps_the_coarse_tunnel_and_gate_exactly_and_passes()
    {
        foreach (var (fixture, through) in new[] { (CoarseTunnelWall(), (new Vector3(2.5f, -1f, 1.5f), new Vector3(2.5f, 1.5f, 1.5f))), (CoarseGate(), (new Vector3(1.5f, -1f, 1f), new Vector3(1.5f, 1.5f, 1f))) })
        {
            var j = Join(fixture);
            var red = LowPolyReduce.Run(j, skinned: false);
            Assert.True(red.Check is null || red.Check.Value.Pass, red.Check?.ToString());
            Assert.False(Blocked(j.Positions, red.Indices, through.Item1, through.Item2));
            Assert.True(Check(j, red.Indices).Pass);
        }
    }

    [Fact]
    public void A_sheet_across_the_doorway_fails_the_check_in_the_simplified_to_source_direction()
    {
        var j = Join(DoorwaySheet());
        // a vertex-subset "simplification" drawn as two triangles over the whole wall: the doorway closed by a sheet (the owner's tunnel screenshot)
        int Corner(float x, float z) => Array.FindIndex(j.Positions, v => v.X == x && v.Z == z);
        int a = Corner(0f, 0f), b = Corner(6f, 0f), c = Corner(6f, 4f), d = Corner(0f, 4f);
        var sheet = new[] { a, d, b, b, d, c };
        var r = Check(j, sheet);
        Assert.False(r.Pass);
        Assert.True(r.FarSimplified > 0, r.ToString());
        Assert.True(r.WorstSimplified > 0.5f, r.ToString());   // the doorway's middle lies 0.75 m from the nearest wall
    }

    [Fact]
    public void A_moved_corner_fails_the_check_in_the_source_to_simplified_direction()
    {
        var j = Join(Gate());
        var moved = (int[])j.Indices.Clone();
        // the gate's inner corner at x 1 m, z 2 m (front face) pulled 0.75 m down to a vertex on the pillar's edge: the arch's wrong corner
        int corner = Array.FindIndex(j.Positions, v => v.X == 1f && v.Y == 0f && v.Z == 2f);
        int above = Array.FindIndex(j.Positions, v => v.X == 1f && v.Y == 0f && v.Z == 0.25f * 5f);
        Assert.True(corner >= 0 && above >= 0);
        for (int i = 0; i < moved.Length; i++) if (moved[i] == corner) moved[i] = above;
        var r = Check(j, Degenerate(moved));
        Assert.False(r.Pass);
        Assert.True(r.FarSource > 0, r.ToString());
    }

    static int[] Degenerate(int[] ix)
    {
        var o = new List<int>();
        for (int i = 0; i + 2 < ix.Length; i += 3) if (ix[i] != ix[i + 1] && ix[i + 1] != ix[i + 2] && ix[i] != ix[i + 2]) o.AddRange([ix[i], ix[i + 1], ix[i + 2]]);
        return o.ToArray();
    }

    [Fact]
    public void The_source_itself_passes_the_check()
    {
        foreach (var f in new[] { TunnelWall(), Gate(), Pillar(), DoorwaySheet() })
        {
            var j = Join(f);
            var r = Check(j, j.Indices);
            Assert.True(r.Pass, r.ToString());
            Assert.Equal(0, r.FarSimplified + r.FarSource);
        }
    }

    // ---- review 1, R4: the check's guarantee holds for long triangles and past the sample budget ----

    /// <summary>A flat wall in the x-z plane, <paramref name="nx"/> x <paramref name="nz"/> cells of <paramref name="cx"/> x <paramref name="cz"/> m from (x0, y, 0), without the cells <paramref name="hole"/> says.</summary>
    static (List<Vector3> P, List<int> Ix) Wall(int nx, int nz, float cx, float cz, float x0, float y, Func<int, int, bool> hole, List<Vector3>? p = null, List<int>? ix = null)
    {
        p ??= new(); ix ??= new();
        int o = p.Count;
        for (int z = 0; z <= nz; z++) for (int x = 0; x <= nx; x++) p.Add(new Vector3(x0 + x * cx, y, z * cz));
        for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                if (hole(x, z)) continue;
                int a = o + z * (nx + 1) + x;
                ix.AddRange([a, a + nx + 1, a + 1, a + 1, a + nx + 1, a + nx + 2]);
            }
        return (p, ix);
    }

    static int At(List<Vector3> p, float x, float y, float z) => p.FindIndex(v => MathF.Abs(v.X - x) < 1e-4f && MathF.Abs(v.Y - y) < 1e-4f && MathF.Abs(v.Z - z) < 1e-4f);

    [Fact]
    public void A_40_m_sheet_across_a_0_9_m_slot_fails_the_check()
    {
        // a wall 40 m long and 4 m high (0.1 m x 0.5 m cells) with a slot 0.9 m wide through its whole height at x 20.4..21.3 m; the "simplified" mesh is two
        // triangles over the whole wall, the slot closed by a sheet. Before review 1's repair the grid inside a triangle stopped at 24 samples an edge (1.67 m
        // apart along 40 m) and missed the slot's middle 0.6 m
        var (p, ix) = Wall(400, 8, 0.1f, 0.5f, 0f, 0f, (x, _) => x >= 204 && x < 213);
        int a = At(p, 0f, 0f, 0f), b = At(p, 40f, 0f, 0f), c = At(p, 40f, 0f, 4f), d = At(p, 0f, 0f, 4f);
        var sheet = new[] { a, b, d, b, c, d };
        var pos = p.ToArray();
        float tol = LowPolyRules.ShapeTolerance(LowPolyReduce.Extent(pos), skinned: false);
        Assert.Equal(0.15f, tol, 4);
        var r = LowPolyShapeCheck.Compare(pos, ix.ToArray(), sheet, tol);
        Assert.False(r.Pass, r.ToString());
        Assert.True(r.FarSimplified > 0, r.ToString());
        Assert.False(r.OverBudget);
    }

    [Fact]
    public void A_sheet_on_a_mesh_past_the_sample_budget_still_fails_the_check()
    {
        // 90,000 small triangles (a dense patch both meshes share) push the simplified side past the old budget, which then left only corners and centres:
        // a sheet over a 2 m doorway whose two centres lie on the wall passed. Now the shared and the small triangles need no samples and the sheet is sampled in full
        var (p, ix) = Wall(40, 12, 0.25f, 0.25f, 0f, 0f, (x, z) => x >= 16 && x < 24 && z < 10);   // 10 m x 3 m, the doorway x 4..6 m, z 0..2.5 m
        var patch = new List<int>();
        Wall(300, 150, 0.01f, 0.01f, 0f, 5f, (_, _) => false, p, patch);                          // 3 m x 1.5 m in 90,000 triangles, 5 m behind the wall
        ix.AddRange(patch);
        int a = At(p, 0f, 0f, 0f), b = At(p, 10f, 0f, 0f), c = At(p, 10f, 0f, 3f), d = At(p, 0f, 0f, 3f);
        var simplified = new List<int>(patch) { a, b, d, b, c, d };   // the sheet's centres (3.3, 1) and (6.7, 2) lie on the wall, not in the doorway
        Assert.True(simplified.Count / 3 > 83_333);
        var pos = p.ToArray();
        var r = LowPolyShapeCheck.Compare(pos, ix.ToArray(), simplified.ToArray(), LowPolyRules.ShapeTolerance(LowPolyReduce.Extent(pos), skinned: false));
        Assert.False(r.Pass, r.ToString());
        Assert.True(r.FarSimplified > 0, r.ToString());
        Assert.False(r.OverBudget, r.ToString());
    }

    [Fact]
    public void A_mesh_too_big_to_sample_fails_safe_and_a_kept_mesh_needs_no_samples()
    {
        // a 3 km square drawn with the other diagonal: flat and exact, but it would need far more samples than the budget, so it is not passed unchecked
        var p = new[] { new Vector3(0, 0, 0), new Vector3(3000, 0, 0), new Vector3(3000, 3000, 0), new Vector3(0, 3000, 0) };
        var src = new[] { 0, 1, 2, 0, 2, 3 };
        var other = new[] { 0, 1, 3, 1, 2, 3 };
        var r = LowPolyShapeCheck.Compare(p, src, other, 0.15f);
        Assert.False(r.Pass);
        Assert.True(r.OverBudget, r.ToString());
        // the same triangles (a copy, in another order and rotation) need no samples at all
        var same = LowPolyShapeCheck.Compare(p, src, [2, 3, 0, 1, 2, 0], 0.15f);
        Assert.True(same.Pass, same.ToString());
        Assert.False(same.OverBudget);
    }

    [Fact]
    public void Every_point_further_than_two_and_a_half_tolerances_is_found_however_long_the_triangle()
    {
        // a sheet across a 0.8 m slot of a 200 m wall: the slot's middle is 0.4 m (2.67 tolerances) from both jambs
        foreach (float slotStart in new[] { 100.0f, 100.3f, 100.7f, 101.1f })
        {
            int first = (int)MathF.Round(slotStart * 10f);
            var (p, ix) = Wall(2000, 4, 0.1f, 1f, 0f, 0f, (x, _) => x >= first && x < first + 8);
            int a = At(p, 0f, 0f, 0f), b = At(p, 200f, 0f, 0f), c = At(p, 200f, 0f, 4f), d = At(p, 0f, 0f, 4f);
            var r = LowPolyShapeCheck.Compare(p.ToArray(), ix.ToArray(), [a, b, d, b, c, d], 0.15f);
            Assert.False(r.Pass, $"slot at {slotStart} m: {r}");
        }
    }

    // ---- the protected path ----

    [Fact]
    public void The_protected_simplifier_keeps_the_tunnel_open_and_passes_the_check_with_fewer_triangles()
    {
        var j = Join(TunnelWall());
        var red = LowPolyReduce.Run(j, skinned: false);
        AssertSubset(j, red.Indices);
        Assert.False(red.Exact);
        Assert.Equal(0, red.Step);
        Assert.True(red.Indices.Length < j.Indices.Length / 2, $"{red.Indices.Length / 3} of {j.Indices.Length / 3} triangles");
        Assert.True(Check(j, red.Indices).Pass);
        // a line through the tunnel's middle crosses nothing, as in the source
        var from = new Vector3(2.5f, -1f, 1.375f); var to = new Vector3(2.5f, 1.5f, 1.375f);
        Assert.False(Blocked(j.Positions, j.Indices, from, to));
        Assert.False(Blocked(j.Positions, red.Indices, from, to));
        // and the wall beside it is still a wall
        Assert.True(Blocked(j.Positions, red.Indices, new Vector3(0.6f, -1f, 1.375f), new Vector3(0.6f, 1.5f, 1.375f)));
    }

    [Fact]
    public void The_protected_simplifier_keeps_the_doorway_open_on_a_single_sided_wall()
    {
        var j = Join(DoorwaySheet());
        var simplified = LowPolySimplifier.Simplify(j.Positions, j.Indices, j.TriangleSurfaces, new LowPolySimplifyOptions(LowPolyRules.TargetIndices(j.Indices.Length, false), LowPolyRules.SimplifyMaxError(6f, false)));
        AssertSubset(j, simplified);
        Assert.True(simplified.Length < j.Indices.Length / 2);
        Assert.True(Check(j, simplified).Pass);
        Assert.False(Blocked(j.Positions, simplified, new Vector3(3f, -1f, 1.2f), new Vector3(3f, 1f, 1.2f)));
        // every open edge of the source is still drawn (the doorway's frame and the wall's outline): the open boundary is protected
        var keptPositions = new HashSet<int>(simplified);
        foreach (int v in BoundaryCorners(j)) Assert.Contains(v, keptPositions);
    }

    /// <summary>The source's open-boundary corners (where the boundary turns): they must stay.</summary>
    static IEnumerable<int> BoundaryCorners(LowPolyJoin j)
    {
        var p = j.Positions;
        foreach (var (x, z) in new[] { (0f, 0f), (6f, 0f), (6f, 4f), (0f, 4f), (2.25f, 0f), (2.25f, 2.5f), (3.75f, 2.5f), (3.75f, 0f) })
            yield return Array.FindIndex(p, v => v.X == x && v.Z == z);
    }

    [Fact]
    public void The_protected_simplifier_keeps_the_gate_corners_where_they_stand()
    {
        var j = Join(Gate());
        var red = LowPolyReduce.Run(j, skinned: false);
        Assert.Equal(0, red.Step);
        Assert.True(red.Indices.Length < j.Indices.Length / 2);
        var kept = new HashSet<Vector3>(red.Indices.Select(i => j.Positions[i]));
        foreach (float y in new[] { 0f, 0.5f })
            foreach (var corner in new[] { new Vector3(1f, y, 2f), new Vector3(3f, y, 2f), new Vector3(1f, y, 0f), new Vector3(3f, y, 0f), new Vector3(0f, y, 3f), new Vector3(4f, y, 3f) })
                Assert.Contains(corner, kept);
        Assert.False(Blocked(j.Positions, red.Indices, new Vector3(2f, -1f, 1f), new Vector3(2f, 1.5f, 1f)));   // the opening stays open
        Assert.True(Check(j, red.Indices).Pass);
    }

    [Fact]
    public void The_protected_simplifier_keeps_the_thin_pillar_whole()
    {
        var j = Join(Pillar());
        var red = LowPolyReduce.Run(j, skinned: false);
        Assert.Equal(0, red.Step);
        Assert.True(Check(j, red.Indices).Pass);
        Assert.True(red.Indices.Length <= LowPolyRules.TargetIndices(j.Indices.Length, false));
        // asked for everything it can give, it ends as a box: the storeys' vertices lie on its straight corner edges, so only they go
        var box = LowPolySimplifier.Simplify(j.Positions, j.Indices, j.TriangleSurfaces, new LowPolySimplifyOptions(3, LowPolyRules.SimplifyMaxError(2.4f, false)));
        Assert.Equal(12, box.Length / 3);
        Assert.True(Check(j, box).Pass);
        var kept = new HashSet<Vector3>(box.Select(i => j.Positions[i]));
        Assert.Contains(new Vector3(0f, 0f, 2.4f), kept);
        Assert.Contains(new Vector3(0.1f, 0.1f, 0f), kept);
    }

    [Fact]
    public void A_seam_between_two_material_ranges_stays_where_it_is()
    {
        // one flat 4 m x 2 m grid split into two surfaces along a zig-zag line: the seam is not straight, so it must keep every vertex
        var p = new List<Vector3>(); var a = new List<int>(); var b = new List<int>();
        const int nx = 16, nz = 8;
        for (int z = 0; z <= nz; z++) for (int x = 0; x <= nx; x++) p.Add(new Vector3(x * 0.25f, 0f, z * 0.25f));
        for (int z = 0; z < nz; z++)
            for (int x = 0; x < nx; x++)
            {
                int i = z * (nx + 1) + x;
                (x < 8 + (z % 2) ? a : b).AddRange([i, i + nx + 1, i + 1, i + 1, i + nx + 1, i + nx + 2]);
            }
        var surfaces = new[] { Own(p, a), Own(p, b) };   // each surface with its own vertices only, as a material range has
        var j = LowPolyJoin.Build(surfaces);
        var simplified = LowPolySimplifier.Simplify(j.Positions, j.Indices, j.TriangleSurfaces, new LowPolySimplifyOptions(3, LowPolyRules.SimplifyMaxError(4f, false)));
        var kept = new HashSet<Vector3>(simplified.Select(i => j.Positions[i]));
        for (int z = 1; z < nz; z++) Assert.Contains(new Vector3((8 + (z % 2)) * 0.25f, 0f, z * 0.25f), kept);   // the seam's zig-zag corners
        // every triangle stays on its own side of the seam: split back, each surface's triangles lie inside its own half
        var outs = j.Split(simplified);
        Assert.True(outs[0].Indices.Length > 0 && outs[1].Indices.Length > 0);
        foreach (int i in outs[0].Indices) Assert.True(Position(surfaces, outs, 0, i).X <= 2.25f + 1e-4f);
        foreach (int i in outs[1].Indices) Assert.True(Position(surfaces, outs, 1, i).X >= 2f - 1e-4f);
        Assert.True(simplified.Length < j.Indices.Length);
    }

    /// <summary>A surface of the triangles <paramref name="ix"/> over <paramref name="p"/> with only the vertices it uses.</summary>
    static LowPolySurfaceIn Own(List<Vector3> p, List<int> ix)
    {
        var map = new Dictionary<int, int>(); var own = new List<Vector3>();
        var o = ix.Select(i => map.TryGetValue(i, out int k) ? k : map[i] = AddTo(own, p[i])).ToArray();
        return new LowPolySurfaceIn(own.ToArray(), o);
        static int AddTo(List<Vector3> l, Vector3 v) { l.Add(v); return l.Count - 1; }
    }

    static Vector3 Position(LowPolySurfaceIn[] src, LowPolySurfaceOut[] outs, int s, int i) =>
        i < src[s].Positions.Length ? src[s].Positions[i] : src[outs[s].Extra[i - src[s].Positions.Length].Surface].Positions[outs[s].Extra[i - src[s].Positions.Length].Vertex];

    [Fact]
    public void A_curved_surface_is_still_simplified()
    {
        // a smooth low dome over a 4 m square grid (no creases, no seams, open outline): the interior reduces, the outline stays
        var p = new List<Vector3>(); var ix = new List<int>();
        const int n = 24;
        for (int y = 0; y <= n; y++) for (int x = 0; x <= n; x++) { float fx = x / (float)n - 0.5f, fy = y / (float)n - 0.5f; p.Add(new Vector3(x * 4f / n, y * 4f / n, 0.3f * (1f - 2f * (fx * fx + fy * fy)))); }
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { int a = y * (n + 1) + x; ix.AddRange([a, a + 1, a + n + 1, a + 1, a + n + 2, a + n + 1]); }
        var j = Join(new LowPolySurfaceIn(p.ToArray(), ix.ToArray()));
        var red = LowPolyReduce.Run(j, skinned: false);
        Assert.False(red.Exact);
        Assert.True(red.Indices.Length < j.Indices.Length * 0.6, $"{red.Indices.Length / 3} of {j.Indices.Length / 3}");
        Assert.True(Check(j, red.Indices).Pass);
    }

    // ---- the per-mesh fallback ----

    [Fact]
    public void A_mesh_failing_the_check_falls_back_step_by_step_and_finally_to_its_exact_triangles()
    {
        var j = Join(DoorwaySheet());
        int Corner(float x, float z) => Array.FindIndex(j.Positions, v => v.X == x && v.Z == z);
        var sheet = new[] { Corner(0f, 0f), Corner(0f, 4f), Corner(6f, 0f), Corner(6f, 0f), Corner(0f, 4f), Corner(6f, 4f) };
        var asked = new List<int>();
        // a simplifier that always lays the sheet: every step fails, the exact source is drawn
        var r = LowPolyReduce.Run(j, skinned: false, target => { asked.Add(target); return sheet; });
        Assert.True(r.Exact);
        Assert.Equal(LowPolyRules.StepRatios(false).Length, r.Step);
        Assert.Equal(j.Indices, r.Indices);
        Assert.Equal(LowPolyRules.StepRatios(false).Length, asked.Count);
        Assert.True(asked.SequenceEqual(asked.Order()), "targets rise step by step");
        // one that lays the sheet only at the first target: the second step is taken
        var second = LowPolyReduce.Run(j, skinned: false, target => target == asked[0] ? sheet : j.Indices);
        Assert.False(second.Exact);
        Assert.Equal(1, second.Step);
    }

    [Fact]
    public void Step_ratios_rise_and_start_at_the_targets()
    {
        foreach (bool skinned in new[] { false, true })
        {
            var r = LowPolyRules.StepRatios(skinned);
            Assert.Equal(skinned ? LowPolyRules.SkinnedTargetRatio : LowPolyRules.MapTargetRatio, r[0]);
            for (int i = 1; i < r.Length; i++) Assert.True(r[i] > r[i - 1]);
            Assert.True(r[^1] < 1f);
        }
        Assert.True(LowPolyRules.ShapeTolerance(100f, false) <= LowPolyRules.MapShapeToleranceMax);
        Assert.True(LowPolyRules.SimplifyMaxError(100f, false) < LowPolyRules.ShapeTolerance(100f, false));
        Assert.True(LowPolyRules.SimplifyMaxError(2f, true) < LowPolyRules.ShapeTolerance(2f, true));
        Assert.Equal(0f, LowPolyRules.ShapeTolerance(-1f, false));
    }

    /// <summary>
    /// The cache's algorithm version and a fingerprint of what the simplifier, the shape check and the fallback give on the fixtures here, pinned together.
    /// Version 8 (review 2, N1): review 1's R4 changed the check's pass rule (shared and corner-certified triangles skip sampling, a lattice with no
    /// per-triangle cap, fail-safe past 600,000 samples a direction) with the version left at 7, so caches from f9444b99 or 51c5bae1 read as hits.
    /// When this fingerprint changes, the cached meshes may differ: raise <see cref="LowPolyRules.AlgorithmVersion"/> and pin both anew.
    /// </summary>
    const int PinnedAlgorithmVersion = 8;
    const ulong PinnedFingerprint = 0x0466750151EF0643UL;

    static ulong Fingerprint()
    {
        ulong h = 14695981039346656037UL;
        void Mix(long v) { for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (8 * i)); h *= 1099511628211UL; } }
        void MixCheck(LowPolyShapeResult r) { Mix(r.Pass ? 1 : 0); Mix(r.OverBudget ? 1 : 0); Mix(r.FarSimplified); Mix(r.FarSource); Mix(r.Samples); }
        foreach (var s in new[] { TunnelWall(), Gate(), Pillar(), DoorwaySheet(), CoarseTunnelWall(), CoarseGate() })
        {
            var j = Join(s);
            foreach (bool skinned in new[] { false, true })
            {
                var r = LowPolyReduce.Run(j, skinned);
                Mix(r.Step); Mix(r.Exact ? 1 : 0); Mix(r.Tried); Mix(r.Indices.Length);
                foreach (int i in r.Indices) Mix(i);
                if (r.Check is { } c) MixCheck(c);
            }
            MixCheck(Check(j, Unprotected(j)));
        }
        var (p, ix) = Wall(400, 8, 0.1f, 0.5f, 0f, 0f, (x, _) => x >= 204 && x < 213);
        int a = At(p, 0f, 0f, 0f), b = At(p, 40f, 0f, 0f), c4 = At(p, 40f, 0f, 4f), d = At(p, 0f, 0f, 4f);
        var pos = p.ToArray();
        MixCheck(LowPolyShapeCheck.Compare(pos, ix.ToArray(), [a, b, d, b, c4, d], LowPolyRules.ShapeTolerance(LowPolyReduce.Extent(pos), skinned: false)));
        return h;
    }

    [Fact]
    public void A_change_of_the_simplifier_or_the_check_raises_the_cache_version()
    {
        ulong f = Fingerprint();
        Assert.True(f == PinnedFingerprint, $"the results changed (fingerprint 0x{f:X16}, pinned 0x{PinnedFingerprint:X16}): raise LowPolyRules.AlgorithmVersion and pin both anew");
        Assert.Equal(PinnedAlgorithmVersion, LowPolyRules.AlgorithmVersion);
    }

    [Fact]
    public void The_reduction_is_deterministic()
    {
        var j = Join(TunnelWall());
        Assert.Equal(LowPolyReduce.Run(j, false).Indices, LowPolyReduce.Run(j, false).Indices);
    }
}

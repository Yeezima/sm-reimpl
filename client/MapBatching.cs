using System;
using System.Collections.Generic;
using System.Numerics;

namespace SmClient;

/// <summary>
/// perf-1221 P4 (ours, client only, presentation; spec "Map draw batching"): the engine-free rules of <see cref="MapView"/>'s static batching. A group of placements of one
/// (mesh, block) is drawn by one <c>MultiMeshInstance3D</c>: one draw call per surface wherever any of its placements is in view. A map holds hundreds of such groups and
/// many of their surfaces share a material (about 2,000 draw calls in the busy Classic views, perf-1221 P0). The groups <see cref="Plan"/> chooses are baked instead:
/// their vertices are moved into the world once and joined, per <see cref="CellSize"/> cell, with every other baked surface of the same material and shadow setting, so
/// one draw call draws them all. The triangles, materials, shadows and winding are the same; the vertex shader then sees the identity transform where it saw the
/// placement's. Only transforms the renderer treats exactly alike either way are baked: a rotation with one uniform scale and no mirroring
/// (<see cref="IsRotationUniformScale"/>); with a non-uniform scale or a mirror the renderer's normal and binormal maths differ between the two paths, so those stay instanced.
/// </summary>
public static class MapBatching
{
    /// <summary>The edge of a batching cell (metres, game space): baked surfaces join only within one cell, so the frustum and the shadow passes still skip far cells.</summary>
    public const float CellSize = 32f;

    /// <summary>Relative tolerance of the rotation-and-uniform-scale test (axis lengths and their dot products).</summary>
    public const float UniformTolerance = 1e-3f;

    /// <summary>
    /// True when <paramref name="m"/> (System.Numerics, row-vector: rows 1-3 are the images of the axes, row 4 the translation) is a rotation times one uniform
    /// positive scale plus a translation, with finite values and no mirroring.
    /// </summary>
    public static bool IsRotationUniformScale(Matrix4x4 m)
    {
        var x = new Vector3(m.M11, m.M12, m.M13);
        var y = new Vector3(m.M21, m.M22, m.M23);
        var z = new Vector3(m.M31, m.M32, m.M33);
        if (!Finite(x) || !Finite(y) || !Finite(z) || !float.IsFinite(m.M41) || !float.IsFinite(m.M42) || !float.IsFinite(m.M43)) return false;
        if (m.M14 != 0f || m.M24 != 0f || m.M34 != 0f || m.M44 != 1f) return false;   // affine only
        float lx = x.Length(), ly = y.Length(), lz = z.Length();
        if (!(lx > 1e-6f && ly > 1e-6f && lz > 1e-6f)) return false;
        float s = (lx + ly + lz) / 3f;
        if (MathF.Abs(lx - s) > UniformTolerance * s || MathF.Abs(ly - s) > UniformTolerance * s || MathF.Abs(lz - s) > UniformTolerance * s) return false;
        float s2 = s * s;
        if (MathF.Abs(Vector3.Dot(x, y)) > UniformTolerance * s2 || MathF.Abs(Vector3.Dot(y, z)) > UniformTolerance * s2 || MathF.Abs(Vector3.Dot(z, x)) > UniformTolerance * s2) return false;
        return Vector3.Dot(Vector3.Cross(x, y), z) > 0f;   // a mirror reverses the winding and the binormal's sign
    }

    /// <summary>The batching cell of a placement: its translation divided by <see cref="CellSize"/>, rounded down on each axis.</summary>
    public static (int X, int Y, int Z) CellOf(Matrix4x4 m) =>
        ((int)MathF.Floor(m.M41 / CellSize), (int)MathF.Floor(m.M42 / CellSize), (int)MathF.Floor(m.M43 / CellSize));

    /// <summary>The distinct cells of <paramref name="placements"/> (in first-seen order) and whether every one is a rotation with a uniform scale (<see cref="IsRotationUniformScale"/>).</summary>
    public static List<(int X, int Y, int Z)> Cells(IReadOnlyList<Matrix4x4> placements, out bool allRigid)
    {
        var cells = new List<(int X, int Y, int Z)>();
        allRigid = placements.Count > 0;
        foreach (var m in placements)
        {
            if (!IsRotationUniformScale(m)) allRigid = false;
            var c = CellOf(m);
            if (!cells.Contains(c)) cells.Add(c);
        }
        return cells;
    }

    /// <summary>
    /// One group of placements of a mesh block as the plan sees it: whether it may be baked at all (every placement a rotation with a uniform scale, not mirrored, opaque
    /// surfaces only, not the sky or a turning fan), the distinct cells its placements stand in, its surfaces' materials (ids) and its shadow setting.
    /// </summary>
    public sealed record Group(bool Eligible, IReadOnlyList<(int X, int Y, int Z)> Cells, IReadOnlyList<int> Materials, bool Shadows);

    /// <summary>
    /// Which groups are baked. An eligible group in one cell always is: its surfaces join that cell's (at most one draw per material there, where it drew one per surface).
    /// An eligible group spread over several cells is baked only when, in every cell it stands in, each of its materials is already baked there by a one-cell group with the
    /// same shadow setting: its pieces then only join draws those groups make anyway, so no cell gets a draw it would not have had, and the spread group's own instanced
    /// draws are saved. Every other group stays instanced.
    /// </summary>
    public static bool[] Plan(IReadOnlyList<Group> groups)
    {
        var baked = new bool[groups.Count];
        var made = new HashSet<((int, int, int) Cell, bool Shadows, int Material)>();
        for (int i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            if (!g.Eligible || g.Cells.Count != 1 || g.Materials.Count == 0) continue;
            baked[i] = true;
            foreach (int m in g.Materials) made.Add((g.Cells[0], g.Shadows, m));
        }
        for (int i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            if (!g.Eligible || g.Cells.Count <= 1 || g.Materials.Count == 0) continue;
            bool all = true;
            foreach (var c in g.Cells) foreach (int m in g.Materials) if (!made.Contains((c, g.Shadows, m))) { all = false; break; }
            baked[i] = all;
        }
        return baked;
    }

    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}

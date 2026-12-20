using System.Numerics;
using SmClient;

namespace SmNet.Tests;

/// <summary>perf-1221 P4: which map placements <c>MapView</c> bakes into per-cell merged meshes (<see cref="MapBatching"/>).</summary>
public class MapBatchingTests
{
    static Matrix4x4 Place(float x, float y, float z, float yawDeg = 0f, float scale = 1f) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationZ(yawDeg * MathF.PI / 180f) * Matrix4x4.CreateTranslation(x, y, z);

    [Fact]
    public void RotationAndUniformScaleIsBaked()
    {
        Assert.True(MapBatching.IsRotationUniformScale(Matrix4x4.Identity));
        Assert.True(MapBatching.IsRotationUniformScale(Place(10f, -20f, 3f, 37f, 1.7f)));
        Assert.True(MapBatching.IsRotationUniformScale(Matrix4x4.CreateFromYawPitchRoll(0.3f, 1.1f, -0.7f) * Matrix4x4.CreateScale(0.4f) * Matrix4x4.CreateTranslation(5f, 5f, 5f)));
    }

    [Fact]
    public void MirrorNonUniformScaleShearAndNonFiniteStayInstanced()
    {
        Assert.False(MapBatching.IsRotationUniformScale(Matrix4x4.CreateScale(-1f, 1f, 1f)));                 // mirrored: the binormal's sign would flip
        Assert.False(MapBatching.IsRotationUniformScale(Matrix4x4.CreateScale(1f, 1f, 2f)));                  // non-uniform: the normal maths differ
        Assert.False(MapBatching.IsRotationUniformScale(Matrix4x4.CreateScale(1f, 1.01f, 1f)));               // past the tolerance
        var shear = Matrix4x4.Identity; shear.M21 = 0.2f;
        Assert.False(MapBatching.IsRotationUniformScale(shear));
        Assert.False(MapBatching.IsRotationUniformScale(Matrix4x4.CreateScale(0f)));
        var nan = Matrix4x4.Identity; nan.M41 = float.NaN;
        Assert.False(MapBatching.IsRotationUniformScale(nan));
        var projective = Matrix4x4.Identity; projective.M14 = 0.1f;
        Assert.False(MapBatching.IsRotationUniformScale(projective));
    }

    [Fact]
    public void CellsAreFlooredOnEachAxis()
    {
        float c = MapBatching.CellSize;
        Assert.Equal((0, 0, 0), MapBatching.CellOf(Place(0f, 0f, 0f)));
        Assert.Equal((0, 0, 0), MapBatching.CellOf(Place(c - 0.01f, 0.5f, 1f)));
        Assert.Equal((1, -1, 0), MapBatching.CellOf(Place(c, -0.01f, 0f)));
        Assert.Equal((-2, 3, -1), MapBatching.CellOf(Place(-c - 1f, 3f * c + 2f, -5f)));
    }

    [Fact]
    public void CellsListsDistinctCellsAndWhetherAllAreRigid()
    {
        var cells = MapBatching.Cells([Place(3f, 4f, 1f), Place(5f, 6f, 1f, 30f), Place(3f + MapBatching.CellSize, 4f, 1f)], out bool rigid);
        Assert.True(rigid);
        Assert.Equal(new[] { (0, 0, 0), (1, 0, 0) }, cells.Select(c => (c.X, c.Y, c.Z)).ToArray());
        MapBatching.Cells([Place(3f, 4f, 1f), Matrix4x4.CreateScale(1f, 1f, 3f)], out rigid);
        Assert.False(rigid);
        MapBatching.Cells([], out rigid);
        Assert.False(rigid);
    }

    static MapBatching.Group G(bool eligible, int[] materials, bool shadows = true, params (int, int, int)[] cells) => new(eligible, cells, materials, shadows);

    [Fact]
    public void OneCellGroupsAreBakedSpreadGroupsOnlyIntoDrawsMadeAnyway()
    {
        var a = (0, 0, 0); var b = (1, 0, 0);
        var plan = MapBatching.Plan([
            G(true, [1], true, a),             // 0: one cell: baked
            G(true, [1, 2], true, a, b),       // 1: spread; material 2 is in no one-cell group: stays instanced
            G(true, [1], true, a, b),          // 2: spread; material 1 in cell b comes from no one-cell group: stays instanced
            G(true, [3], true, b),             // 3: one cell: baked
            G(true, [1, 3], true, a, b),       // 4: spread over a and b; cell b has no material 1 baked by a one-cell group: instanced
            G(false, [1], true, a),            // 5: not eligible (mirrored, blended, sky, fan or a scaled placement)
            G(true, [1], false, a),            // 6: one cell, no shadows: baked into its own shadowless node
            G(true, [], true, a),              // 7: no surface: nothing to bake
        ]);
        Assert.Equal(new[] { true, false, false, true, false, false, true, false }, plan);

        plan = MapBatching.Plan([
            G(true, [1], true, a), G(true, [1, 3], true, b), G(true, [3, 1], true, a, b),   // the spread group's materials are both made in both cells
            G(true, [1], false, a, b),                                                       // shadowless: the shadowed draws do not count
        ]);
        Assert.Equal(new[] { true, true, false, false }, plan);   // cell a has no material 3: the spread group stays instanced

        plan = MapBatching.Plan([G(true, [1, 3], true, a), G(true, [1, 3], true, b), G(true, [3, 1], true, a, b)]);
        Assert.Equal(new[] { true, true, true }, plan);
    }
}

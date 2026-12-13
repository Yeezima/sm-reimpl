using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using SmSim;
using SmSim.Extras.Weather;

namespace SmNet.Tests.Extras.Weather;

/// <summary>
/// Weather-ground-1213: the canopy (the top surface of each 0.5 m column) on synthetic collision (boxes made here: no original bytes): a ledge's street keeps its own ground, a roof covers the street under it and not beside it,
/// stairs step, a miss gives the floor, eaves count as roofed, tiles join without a seam, and a build on two threads gives the same heights. Plus the fields' reference arithmetic for it.
/// </summary>
public class WeatherCanopyTests
{
    /// <summary>A solid axis-aligned box's 12 triangles (game space, Z up).</summary>
    static void Box(List<Vector3> v, List<int> idx, Vector3 lo, Vector3 hi)
    {
        int b = v.Count;
        for (int k = 0; k < 8; k++) v.Add(new Vector3((k & 1) == 0 ? lo.X : hi.X, (k & 2) == 0 ? lo.Y : hi.Y, (k & 4) == 0 ? lo.Z : hi.Z));
        int[] f = [0, 1, 3, 0, 3, 2, 4, 6, 7, 4, 7, 5, 0, 4, 5, 0, 5, 1, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 5, 7, 1, 7, 3];
        foreach (int i in f) idx.Add(b + i);
    }

    /// <summary>
    /// The stage the client's stills use too: a 200 m street at z 0 (a slab 0.5 m thick), a 6 m platform (x 10..20, y -10..10), a 0.3 m roof slab at 3.4 m on four thin posts (x -20..-6, y -12..12), a stair of
    /// 0.4 m steps (x 30..40, y 20..24, rising toward +x to 4 m), and a 1 m deep grate (a 0.1 m slab) at 2 m (x -40..-30, y 30..34).
    /// </summary>
    public static StaticMesh Stage()
    {
        var v = new List<Vector3>(); var idx = new List<int>();
        Box(v, idx, new Vector3(-100f, -100f, -0.5f), new Vector3(100f, 100f, 0f));
        Box(v, idx, new Vector3(10f, -10f, 0f), new Vector3(20f, 10f, 6f));
        Box(v, idx, new Vector3(-20f, -12f, 3.4f), new Vector3(-6f, 12f, 3.7f));
        foreach (var (x, y) in new[] { (-20f, -12f), (-6.2f, -12f), (-20f, 11.8f), (-6.2f, 11.8f) }) Box(v, idx, new Vector3(x, y, 0f), new Vector3(x + 0.2f, y + 0.2f, 3.4f));
        for (int s = 0; s < 10; s++) Box(v, idx, new Vector3(30f + s, 20f, 0f), new Vector3(31f + s, 24f, 0.4f * (s + 1)));
        Box(v, idx, new Vector3(-40f, 30f, 2f), new Vector3(-30f, 34f, 2.1f));
        return new StaticMesh(v.ToArray(), idx.ToArray());
    }

    static WeatherCanopy Built(StaticMesh mesh, params (float X, float Y)[] at)
    {
        var c = new WeatherCanopy(mesh);
        foreach (var p in at) c.Request(p.X, p.Y);
        Assert.True(c.WaitIdle(TimeSpan.FromSeconds(60)), "the canopy did not finish building");
        return c;
    }

    static float H(WeatherCanopy c, float x, float y) { Assert.True(c.TryHeight(x, y, out float h), $"({x}, {y}) not built"); return h; }

    [Fact]
    public void A_plain_ground_is_its_own_canopy()
    {
        using var c = Built(Stage(), (60f, -60f));
        Assert.Equal(0f, H(c, 60.25f, -60.25f), 3);
        Assert.Equal(0f, H(c, 75.7f, -44.1f), 3);
    }

    [Fact]
    public void Beside_a_six_metre_ledge_the_canopy_is_the_street_below_and_on_it_the_ledge()
    {
        using var c = Built(Stage(), (15f, 0f));
        Assert.Equal(6f, H(c, 15f, 0f), 3);          // on the platform
        Assert.Equal(6f, H(c, 19.75f, 0f), 3);       // its last cell
        Assert.Equal(0f, H(c, 20.75f, 0f), 3);       // the column at the ledge's edge + 0.5 m: the street (the rain falls to it)
        Assert.Equal(0f, H(c, 9.25f, 0f), 3);
    }

    [Fact]
    public void Under_a_roof_the_canopy_is_the_roof_and_beside_it_the_street_so_rain_shows_outside()
    {
        using var c = Built(Stage(), (-13f, 0f));
        Assert.Equal(3.7f, H(c, -13f, 0f), 3);       // under the roof: none falls on the player
        Assert.Equal(3.7f, H(c, -6.25f, 0f), 3);     // the eave's own cell
        Assert.Equal(0f, H(c, -5.25f, 0f), 3);       // the open street a metre beside it: rain seen from cover
        Assert.Equal(0f, H(c, -13f, 13.25f), 3);
    }

    [Fact]
    public void Eave_cells_take_the_highest_of_their_corners()
    {
        // a cell half under a roof (the roof's edge at its middle) counts as roofed: rain stops at the eave, never under it. A roof slab from x 0.25:
        var v = new List<Vector3>(); var idx = new List<int>();
        Box(v, idx, new Vector3(-10f, -10f, -0.5f), new Vector3(10f, 10f, 0f));
        Box(v, idx, new Vector3(0.25f, -5f, 3f), new Vector3(5f, 5f, 3.2f));
        using var c2 = Built(new StaticMesh(v.ToArray(), idx.ToArray()), (2f, 0f));
        Assert.Equal(3.2f, H(c2, 0.1f, 0.1f), 3);   // the cell [0, 0.5): its corner at 0.5 is under the roof
        Assert.Equal(0f, H(c2, -0.4f, 0.1f), 3);
    }

    [Fact]
    public void Stairs_step_up_with_their_treads()
    {
        using var c = Built(Stage(), (35f, 22f));
        for (int s = 0; s < 10; s++) Assert.Equal(0.4f * (s + 1), H(c, 30.25f + s, 22f), 3);   // each tread's first cell (its corners on that tread, or on its edge with the lower one)
        Assert.Equal(0f, H(c, 35f, 25.25f), 3);
    }

    [Fact]
    public void A_grate_or_catwalk_counts_as_a_roof()
    {
        using var c = Built(Stage(), (-35f, 32f));
        Assert.Equal(2.1f, H(c, -35f, 32f), 3);   // the owner (2026-12-13): grates and catwalks stop the rain like a roof
        Assert.Equal(0f, H(c, -35f, 35.25f), 3);
    }

    [Fact]
    public void A_column_no_ray_hits_falls_to_the_floor_under_the_map()
    {
        var v = new List<Vector3>(); var idx = new List<int>();
        Box(v, idx, new Vector3(0f, 0f, 2f), new Vector3(4f, 4f, 3f));   // a floating block, nothing under it or round it
        var mesh = new StaticMesh(v.ToArray(), idx.ToArray());
        using var c = Built(mesh, (2f, 2f));
        Assert.Equal(3f, H(c, 2f, 2f), 3);
        Assert.Equal(mesh.Min.Z - 1f, H(c, 10f, 10f), 3);
        Assert.Equal(c.Floor, H(c, -20f, -20f), 3);
    }

    [Fact]
    public void Tiles_join_without_a_seam_and_the_neighbourhood_is_built_round_the_point()
    {
        using var c = Built(Stage(), (0f, 0f));
        // the platform x 10..20 and y -10..10 crosses the tile line at y = 0 (tiles are 32 m: the line x = 0 / y = 0); both sides agree
        Assert.Equal(6f, H(c, 15f, -0.25f), 3);
        Assert.Equal(6f, H(c, 15f, 0.25f), 3);
        // the 5 x 5 neighbourhood (160 m) is built, nothing further
        Assert.True(c.TryHeight(-64f + 0.1f, -64f + 0.1f, out _));
        Assert.True(c.TryHeight(95.9f, 95.9f, out _));
        Assert.False(c.TryHeight(97f, 0f, out _));
        Assert.Equal(25, c.Built);
        // a direct build of the same tile gives the same heights
        var mesh = Stage();
        var direct = WeatherCanopy.BuildTile((o, d, r) => mesh.Raycast(o, d, r)?.Distance, mesh.Min.Z, mesh.Max.Z, 0, -1);
        Assert.Equal(direct, c.Tile(0, -1));
    }

    [Fact]
    public void A_build_on_two_threads_at_once_gives_identical_heights()
    {
        var mesh = Stage();
        Func<Vector3, Vector3, float, float?> ray = (o, d, r) => mesh.Raycast(o, d, r)?.Distance;
        var tiles = new[] { (0, 0), (0, -1), (-1, 0), (-1, -1), (1, 0), (-2, 0) };
        var a = new float[tiles.Length][]; var b = new float[tiles.Length][];
        Parallel.Invoke(
            () => { for (int i = 0; i < tiles.Length; i++) a[i] = WeatherCanopy.BuildTile(ray, mesh.Min.Z, mesh.Max.Z, tiles[i].Item1, tiles[i].Item2); },
            () => { for (int i = tiles.Length - 1; i >= 0; i--) b[i] = WeatherCanopy.BuildTile(ray, mesh.Min.Z, mesh.Max.Z, tiles[i].Item1, tiles[i].Item2); });
        for (int i = 0; i < tiles.Length; i++) Assert.Equal(a[i], b[i]);
    }

    [Fact]
    public void A_tile_whose_build_fails_is_not_asked_for_again()
    {
        int calls = 0;
        using var c = new WeatherCanopy((o, d, r) => { Interlocked.Increment(ref calls); throw new InvalidOperationException("broken collision"); }, 0f, 10f);
        c.Request(0f, 0f);
        Assert.True(c.WaitIdle(TimeSpan.FromSeconds(30)));
        int first = calls;
        c.Request(0f, 0f);   // review N2: the 25 failed tiles are remembered, not built again every frame
        Assert.True(c.WaitIdle(TimeSpan.FromSeconds(30)));
        Assert.Equal(25, first);
        Assert.Equal(first, calls);
        Assert.Equal(0, c.Built);
        Assert.False(c.TryHeight(0f, 0f, out _));
    }

    [Fact]
    public void A_disposed_canopy_builds_nothing_more()
    {
        var c = new WeatherCanopy(Stage());
        c.Dispose();
        c.Request(0f, 0f);
        Assert.False(c.Busy);
        Assert.False(c.TryHeight(0f, 0f, out _));
        Assert.Equal(0, c.Version);
    }

    [Fact]
    public void The_canopy_fade_hides_a_drop_at_or_under_its_column_and_lands_it_softly()
    {
        Assert.Equal(0f, WeatherFieldWrap.CanopyFade(2.9f, 3f, 0.3f));                                         // under the roof: not drawn
        Assert.Equal(0f, WeatherFieldWrap.CanopyFade(3f + WeatherFieldWrap.CanopyClearM, 3f, 0.3f), 5);         // at the surface
        Assert.InRange(WeatherFieldWrap.CanopyFade(3.2f, 3f, 0.3f), 0.3f, 0.8f);                                // landing
        Assert.Equal(1f, WeatherFieldWrap.CanopyFade(3.4f, 3f, 0.3f), 5);                                       // above it: full
        Assert.Equal(1f, WeatherFieldWrap.CanopyFade(-50f, WeatherFieldWrap.CanopyUnknown - 1f, 0.3f));         // an unknown column keeps the drop
        Assert.Equal(1f, WeatherFieldWrap.CanopyFade(float.NaN, 0f, 0.3f));
    }

    [Fact]
    public void The_ground_band_wraps_in_the_band_and_box_bottoms_reach_the_ground_with_todays_top()
    {
        for (float d = -40f; d < 40f; d += 0.37f) Assert.InRange(WeatherFieldWrap.GroundBandY(0.3f, d, 4.4f), 0f, 4.4f);
        Assert.Equal(WeatherFieldWrap.GroundBandY(0.3f, 1f, 4.4f), WeatherFieldWrap.GroundBandY(0.3f, 1f + 4.4f, 4.4f), 4);
        // the near rain (32 m box, top 13 m over the camera, at least 11 m under it, a 2.4 m face fade)
        Assert.Equal(-11f, WeatherFieldWrap.BoxBottomOffset(-1.7f, 32f, 13f, 11f, 2.4f));        // on flat ground: today's box exactly
        Assert.Equal(-11f, WeatherFieldWrap.BoxBottomOffset(null, 32f, 13f, 11f, 2.4f));         // no ground known: today's
        Assert.Equal(-12.1f, WeatherFieldWrap.BoxBottomOffset(-9.7f, 32f, 13f, 11f, 2.4f), 4);  // an 8 m ledge: down to the street, the face fade under it
        Assert.Equal(-19f, WeatherFieldWrap.BoxBottomOffset(-40f, 32f, 13f, 11f, 2.4f));         // never so low the top drops under 13 m over the camera
        Assert.Equal(-11f, WeatherFieldWrap.BoxBottomOffset(float.NaN, 32f, 13f, 11f, 2.4f));
    }
}

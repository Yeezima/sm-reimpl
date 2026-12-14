using System.Numerics;
using SmClient.Extras.Visuals;

namespace SmNet.Tests.Extras.Visuals;

/// <summary>
/// visuals-overhaul-1213 A1: the far haze's rule (the shader in client/Extras/Visuals/FarHaze.cs computes the same). Owner 2026-12-13: far-only, silhouettes stay;
/// boundary walls and sky of enclosed maps at "boundary light"; players, weapons, effects and playable floors never hazed.
/// </summary>
public class FarHazeMathTests
{
    static readonly FarHazeMath.Settings S = FarHazeMath.Settings.Enhanced;

    [Fact]
    public void The_settings_match_the_look_keys()
    {
        var k = VisualLook.DistanceHaze;
        Assert.Equal(k["haze.max"], S.Max); Assert.Equal(k["haze.d0"], S.D0); Assert.Equal(k["haze.d1"], S.D1);
        Assert.Equal(k["haze.near0"], S.Near0); Assert.Equal(k["haze.near1"], S.Near1); Assert.Equal(k["haze.sky"], S.Sky);
        Assert.Equal(k["haze.shellmax"], S.ShellMax); Assert.Equal(k["haze.s0"], S.S0); Assert.Equal(k["haze.s1"], S.S1);
        Assert.Equal(k["haze.shellh"], S.ShellHeight); Assert.Equal(k["haze.horizon"], S.Horizon); Assert.Equal(k["haze.player"], S.PlayerRadius);
        Assert.True(k["haze.shell"] > 0.5f && S.Shell);
    }

    [Theory]
    [InlineData(5f)]
    [InlineData(80f)]
    [InlineData(400f)]
    public void Nothing_inside_the_footprint_is_hazed_at_any_distance(float distance)
    {
        var inside = new FarHazeMath.Column(0f, 3f, 0f);
        Assert.Equal(0f, FarHazeMath.Amount(S, inside, 0f, 50f, distance, float.PositiveInfinity));   // even 47 m above the floor (the height term is off with the shell)
    }

    [Fact]
    public void Far_background_outside_the_footprint_gets_the_full_amount_and_near_points_none()
    {
        var far = new FarHazeMath.Column(100f, 0f, 0f);
        Assert.Equal(S.Max, FarHazeMath.Amount(S, far, 0f, 5f, 300f, float.PositiveInfinity), 3);
        Assert.Equal(0f, FarHazeMath.Amount(S, far, 0f, 5f, S.Near0 - 1f, float.PositiveInfinity));
        var justOutside = new FarHazeMath.Column(S.D0 - 1f, 0f, 0f);
        Assert.Equal(0f, FarHazeMath.Amount(S, justOutside, 0f, 5f, 300f, float.PositiveInfinity));
    }

    [Fact]
    public void A_boundary_wall_is_hazed_by_camera_distance_up_to_boundary_light()
    {
        var wall = new FarHazeMath.Column(0f, 0f, 1f);
        Assert.Equal(0f, FarHazeMath.Amount(S, wall, 0f, 10f, S.S0, float.PositiveInfinity));
        Assert.Equal(S.ShellMax, FarHazeMath.Amount(S, wall, 0f, 10f, S.S1, float.PositiveInfinity), 3);
        float mid = FarHazeMath.Amount(S, wall, 0f, 10f, (S.S0 + S.S1) / 2f, float.PositiveInfinity);
        Assert.InRange(mid, 0.1f, S.ShellMax - 0.05f);
    }

    [Fact]
    public void A_shell_column_at_the_footprint_edge_counts_only_above_the_floor_plus_the_margin()
    {
        var edge = new FarHazeMath.Column(0f, 4f, 0.5f);   // the filtered shell share between a floor column and the wall column
        Assert.Equal(0f, FarHazeMath.Amount(S, edge, 0f, 4f + S.ShellHeight - 0.1f, 200f, float.PositiveInfinity));   // the floor and a standing player stay clear
        Assert.True(FarHazeMath.Amount(S, edge, 0f, 4f + S.ShellHeight + 0.1f, 200f, float.PositiveInfinity) > 0.3f);
    }

    [Fact]
    public void A_player_is_never_hazed_even_in_front_of_a_hazed_wall_or_mid_jump()
    {
        var wall = new FarHazeMath.Column(0f, 0f, 1f);
        var feet = new Vector3(10f, 20f, 0f);
        foreach (var point in new[] { feet + new Vector3(0.4f, 0f, 1.8f), feet + new Vector3(1.1f, 0f, 1.2f), feet + new Vector3(0f, 0.3f, 2.9f) })
        {
            float d = FarHazeMath.CapsuleDistance(point, feet);
            Assert.True(d < S.PlayerRadius);
            Assert.Equal(0f, FarHazeMath.Amount(S, wall, 0f, point.Z, 200f, d));
        }
        Assert.True(FarHazeMath.CapsuleDistance(feet + new Vector3(0f, 0f, 5f), feet) > S.PlayerRadius);
    }

    [Fact]
    public void Beyond_the_grid_is_always_shell()
    {
        var edgeOfGrid = new FarHazeMath.Column(0f, 0f, 0f);
        Assert.Equal(S.Max, FarHazeMath.Amount(S, edgeOfGrid, 200f, 0f, 400f, float.PositiveInfinity), 3);
    }

    [Fact]
    public void The_sky_has_the_horizon_band_and_the_sky_amount_above_it()
    {
        Assert.Equal(MathF.Max(S.Sky, S.Horizon / S.Max) * S.Max, FarHazeMath.SkyAmount(S, 0f), 3);
        Assert.Equal(S.Sky * S.Max, FarHazeMath.SkyAmount(S, 0.9f), 3);
    }
}

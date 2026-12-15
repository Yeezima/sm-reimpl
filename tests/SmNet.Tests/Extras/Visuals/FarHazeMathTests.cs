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
    public void A_wall_at_the_footprint_edge_fades_in_above_the_floor_clearance()
    {
        var edge = new FarHazeMath.Column(0f, 4f, 0.5f);
        float limit = edge.RefFloor + S.ShellHeight;
        float Alpha(float z) => FarHazeMath.Amount(S, edge, 0f, z, 200f, float.PositiveInfinity);
        Assert.Equal(0f, Alpha(edge.RefFloor));
        Assert.Equal(0f, Alpha(limit - 0.1f));
        Assert.Equal(0f, Alpha(limit));
        Assert.InRange(Alpha(limit + 0.1f), 0.0006f, 0.0008f);
        Assert.Equal(S.ShellMax * 0.5f, Alpha(limit + 2f), 5);
        Assert.Equal(S.ShellMax, Alpha(limit + 4f), 5);

        // Follow a continuous wall vertically and along two differently elevated floor references.
        for (int i = 0; i < 350; i++)
        {
            float z = edge.RefFloor + i * 0.02f;
            Assert.InRange(Alpha(z + 0.02f) - Alpha(z), 0f, 0.003f);
            var floor = edge with { RefFloor = z };
            var nextFloor = floor with { RefFloor = z + 0.02f };
            float before = FarHazeMath.Amount(S, floor, 0f, 9f, 200f, float.PositiveInfinity);
            float after = FarHazeMath.Amount(S, nextFloor, 0f, 9f, 200f, float.PositiveInfinity);
            Assert.InRange(before - after, 0f, 0.003f);
        }
    }

    [Theory]
    [InlineData(0f, 0.75f, 1f)]
    [InlineData(10f, 0.25f, 0.5f)]
    public void Filtered_shell_share_feathers_without_a_step_at_either_end(float height, float begin, float end)
    {
        float Alpha(float share) => FarHazeMath.Amount(S, new(0f, 0f, share), 0f, height, 200f, float.PositiveInfinity);
        Assert.Equal(0f, Alpha(begin));
        Assert.Equal(S.ShellMax / 2f, Alpha((begin + end) / 2f), 5);
        Assert.Equal(S.ShellMax, Alpha(end), 5);
        for (int i = 0; i < 1000; i++)
            Assert.InRange(Alpha((i + 1) / 1000f) - Alpha(i / 1000f), 0f, 0.0024f);

        // The derivative approaches zero at both ends of each feather.
        Assert.InRange(Alpha(begin + 0.001f) - Alpha(begin), 0f, 0.00002f);
        Assert.InRange(Alpha(end) - Alpha(end - 0.001f), 0f, 0.00002f);
    }

    [Fact]
    public void Shell_feathering_adds_no_haze_in_previously_clear_columns()
    {
        const float floor = 4f;
        for (int i = 0; i <= 100; i++)
        for (int h = -2; h <= 20; h++)
        {
            float share = i / 100f;
            float z = floor + h * 0.5f;
            bool wasClear = share < 0.25f || (share <= 0.75f && z < floor + S.ShellHeight);
            float alpha = FarHazeMath.Amount(S, new(0f, floor, share), 0f, z, 200f, float.PositiveInfinity);
            if (wasClear) Assert.Equal(0f, alpha);
            else Assert.InRange(alpha, 0f, S.ShellMax);
        }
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

    [Theory]
    [InlineData(50f, 50.052f)]
    [InlineData(73f, 72.362f)]
    [InlineData(120f, 117.952f)]
    public void Covered_player_cutouts_stay_clear_and_their_holes_keep_the_same_wall_haze(float playerDistance, float oldBlock)
    {
        const float clothHeight = 1.4f, wallGap = 1.6f;
        float wallDistance = playerDistance + wallGap;
        var shell = new FarHazeMath.Column(0f, 0f, 0.80f);
        var feet = new Vector3(0f, playerDistance, 0f);
        var wallPoint = new Vector3(0f, wallDistance, clothHeight);
        float capsuleDistance = FarHazeMath.CapsuleDistance(wallPoint, feet);
        Assert.True(capsuleDistance > S.PlayerRadius); // The backdrop is outside the opaque-point exclusion.
        float wallAlpha = FarHazeMath.Amount(S, shell, 0f, clothHeight, wallDistance, capsuleDistance);
        float fullWallAlpha = S.ShellMax * FarHazeMath.SmoothStep(S.S0, S.S1, wallDistance);
        Assert.Equal(fullWallAlpha, FarHazeMath.Amount(S, shell with { Shell = 1f }, 0f, clothHeight, wallDistance, capsuleDistance), 5);
        Assert.Equal(fullWallAlpha * 0.104f, wallAlpha, 5); // 0.80 shell share is one fifth through the low-wall feather.
        Assert.True(wallAlpha > 0f);
        Assert.Equal(0f, FarHazeMath.Amount(S, shell with { Shell = 0.5f }, 0f, clothHeight, wallDistance, capsuleDistance));
        Assert.Equal(0f, FarHazeMath.Amount(S, shell, 0f, clothHeight, playerDistance, 0f)); // Opaque body resolves to the character.

        // The failed A1c depth proxy moves in front of the player at the two farther poses.
        float oldDepth = Math.Max(12f, Math.Min(playerDistance + S.PlayerRadius, wallDistance * 0.97f));
        Assert.Equal(oldBlock, oldDepth, 3);
        Assert.Equal(playerDistance >= 73f, oldDepth < playerDistance);

        // The Forward+ camera uses reversed depth (near 0.05 m, far 3000 m). The current live-depth
        // comparison keeps the backdrop and rejects covered earlier samples, including close opaque edges.
        static float ViewDepth(float distance) => (0.05f / distance - 0.05f / 3000f) / (1f - 0.05f / 3000f);
        float adjustedDepth = Math.Max(ViewDepth(playerDistance + S.PlayerRadius), ViewDepth(wallDistance) + 0.00000012f);
        Assert.True(ViewDepth(wallDistance) < adjustedDepth && adjustedDepth < ViewDepth(playerDistance));
        float nearWall = playerDistance + 0.05f;
        Assert.True(ViewDepth(nearWall) + 0.00000012f < ViewDepth(playerDistance));
        Assert.Equal(0f, FarHazeMath.Amount(S, shell, 0f, clothHeight, nearWall, nearWall - playerDistance)); // A point inside the capsule is still clear.

        // After haze, cut-out coverage overwrites only covered samples. Adjacent holes retain the wall colour.
        const float wallColour = 0.3f, hazeColour = 0.8f, clothColour = 0.2f;
        float hazedWall = wallColour + (hazeColour - wallColour) * wallAlpha;
        static float CompositeSample(float backdrop, float shade, bool cutoutCovered) => cutoutCovered ? shade : backdrop;
        Assert.Equal(clothColour, CompositeSample(hazedWall, clothColour, true));
        Assert.Equal(hazedWall, CompositeSample(hazedWall, clothColour, false));
        Assert.Equal(FarHazeMath.SkyAmount(S, 0f), CompositeSample(FarHazeMath.SkyAmount(S, 0f), clothColour, false));
        Assert.True(ViewDepth(8f) > ViewDepth(12f) && ViewDepth(15f) < ViewDepth(12f)); // Near grates hide the haze; farther ones can receive it.
    }

    [Fact]
    public void Character_cutout_order_is_a_live_MSAA_haze_override_and_is_restored()
    {
        string haze = DeathFadeLayersTests.Src("Extras", "Visuals", "FarHaze.cs");
        string rig = DeathFadeLayersTests.Src("Extras", "Visuals", "VisualsRig.cs");
        Assert.Contains("RenderPriority = RenderQuality.WaterAndHazePriority", haze);
        Assert.Contains("_protectCutouts && Visible && RenderQuality.AlphaToCoverage", haze);
        Assert.Contains("display.GetActiveMaterial(i)", haze);
        Assert.Contains("material.RenderPriority = RenderQuality.CharacterCutOutPriority;", haze);
        Assert.Contains("material.RenderPriority = RenderQuality.CutOutPriority;", haze);
        Assert.Contains("depth + 0.00000012", haze);
        Assert.Contains("Haze.KeepCharacterCutoutsClear(_list[i]);", rig);
        Assert.Contains("if (!on) Haze.RestoreCharacterCutouts();", rig);
        Assert.Contains("override void _ExitTree() => RestoreCharacterCutouts();", haze);
    }

    [Fact]
    public void The_grid_edge_fades_into_full_shell_over_one_cell()
    {
        var clippedFloor = new FarHazeMath.Column(0f, 0f, 0f);
        var settings = S with { Cell = 3f };
        float Alpha(FarHazeMath.Column column, float over) => FarHazeMath.Amount(settings, column, over, 0f, 400f, float.PositiveInfinity);
        Assert.Equal(0f, Alpha(clippedFloor, 0f));
        Assert.InRange(Alpha(clippedFloor, 0.001f), 0f, 0.000001f);
        Assert.Equal(S.ShellMax / 2f, Alpha(clippedFloor, settings.Cell / 2f), 5);
        Assert.Equal(S.ShellMax, Alpha(clippedFloor, settings.Cell), 5);
        Assert.Equal(S.Max, Alpha(clippedFloor, 200f), 3);

        var boundary = clippedFloor with { Shell = 1f };
        Assert.Equal(S.ShellMax, Alpha(boundary, 0f), 5);
        Assert.Equal(S.ShellMax, Alpha(boundary, 0.001f), 5);
    }

    [Fact]
    public void The_live_shader_applies_the_same_feathers_to_linearly_filtered_footprint_samples()
    {
        string haze = DeathFadeLayersTests.Src("Extras", "Visuals", "FarHaze.cs");
        Assert.Contains("fp_tex : filter_linear", haze);
        Assert.Contains("smoothstep(0.25, 0.5, s.b)", haze);
        Assert.Contains("smoothstep(0.75, 1.0, s.b)", haze);
        Assert.Contains("smoothstep(0.0, shell_feather_height, world.y - (s.g + shell_h))", haze);
        Assert.Contains("mix(edge * height, 1.0, core)", haze);
        Assert.Contains("mix(on_shell, 1.0, smoothstep(0.0, fp_cell, over))", haze);
        Assert.Contains("fp_ready * shell_on * on_shell", haze);
        Assert.Contains("SetShaderParameter(\"shell_feather_height\", FarHazeMath.ShellFeatherHeight)", haze);
        Assert.Contains("SetShaderParameter(\"fp_cell\", fp.Cell)", haze);
    }

    [Fact]
    public void The_sky_has_the_horizon_band_and_the_sky_amount_above_it()
    {
        Assert.Equal(MathF.Max(S.Sky, S.Horizon / S.Max) * S.Max, FarHazeMath.SkyAmount(S, 0f), 3);
        Assert.Equal(S.Sky * S.Max, FarHazeMath.SkyAmount(S, 0.9f), 3);
    }
}

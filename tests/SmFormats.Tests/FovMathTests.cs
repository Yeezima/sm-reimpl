using System.Numerics;
using SmClient.Customizer.Model;
using SmSim;
using Xunit;

namespace SmFormats.Tests;

public class FovMathTests
{
    const float Wide = 16f / 9f;

    [Fact]
    public void DataVerticalAtSixteenNineIsAboutSixtySixHorizontal() => Assert.InRange(FovMath.ToHorizontal(40f, Wide), 65f, 66f);

    [Fact]
    public void MinimumAndUnsetScaleNothing()
    {
        Assert.Equal(1f, FovMath.Scale(0f, Wide));
        Assert.Equal(1f, FovMath.Scale(FovMath.MinimumHorizontal(Wide), Wide));
        Assert.Equal(40f, FovMath.Apply(40f, FovMath.Scale(0f, Wide)));
    }

    [Fact]
    public void MaximumGivesAHundredTwentyHorizontal()
    {
        float scale = FovMath.Scale(120f, Wide);
        float vertical = FovMath.Apply(FovMath.DataVertical, scale);
        Assert.InRange(FovMath.ToHorizontal(vertical, Wide), 119.9f, 120.1f);
    }

    [Fact]
    public void ScaleGrowsWithTheSliderAndOutOfRangeIsClamped()
    {
        Assert.True(FovMath.Scale(90f, Wide) > FovMath.Scale(80f, Wide));
        Assert.Equal(FovMath.Scale(120f, Wide), FovMath.Scale(500f, Wide));
        Assert.Equal(1f, FovMath.Scale(float.NaN, Wide));
        Assert.Equal(FovMath.MinimumHorizontal(Wide), FovMath.Clamp(10f, Wide));
    }

    // camera/right-shoulder-fov: the pinned shift per slider step at 16:9 (metres; spec "Field-of-view camera shift").
    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(66f, 0f)]
    [InlineData(75f, 0.037f)]
    [InlineData(90f, 0.109f)]
    [InlineData(105f, 0.201f)]
    [InlineData(120f, 0.335f)]
    public void TheCameraShiftAtEachSliderStep(float slider, float metres) =>
        Assert.Equal(metres, FovMath.CameraShift(FovMath.Scale(slider, Wide)), 0.0025f);

    [Fact]
    public void TheShiftGrowsWithEverySliderStepAndBadValuesAreNoShift()
    {
        float previous = 0f;
        for (float h = FovMath.MinimumHorizontal(Wide) + 1f; h <= FovMath.Maximum; h++)
        {
            float shift = FovMath.CameraShift(FovMath.Scale(h, Wide));
            Assert.True(shift > previous, $"{h} degrees: {shift} after {previous}");
            previous = shift;
        }
        Assert.Equal(0f, FovMath.CameraShift(float.NaN));
        Assert.Equal(0f, FovMath.CameraShift(0.5f));
    }

    [Fact]
    public void ANarrowWindowKeepsTheShiftModest() => Assert.Equal(FovMath.MaxShift, FovMath.CameraShift(FovMath.Scale(120f, 1f)));

    [Theory]
    [InlineData(0.3f, 0.64f, 0.78f, 0.3f)]     // well inside the limit: the whole shift
    [InlineData(0.3f, 0.64f, 1.2f, 0.081f)]    // cut to reach 1.4 m
    [InlineData(0.3f, 0.64f, 1.39f, 0f)]       // no room: none
    [InlineData(0.3f, 1.5f, 0.2f, 0f)]         // already beyond it: never to the left
    [InlineData(0f, 0.64f, 0.78f, 0f)]
    public void TheShiftGivesWayAtTheShotOriginLimit(float shift, float side, float across, float expected) =>
        Assert.Equal(expected, FovMath.LimitShift(shift, side, across, 1.4f), 0.002f);

    /// <summary>
    /// The crosshair at every slider step and at any window shape: a camera 0.64 m right and 0.78 m to 1.3 m across the view from the eye (the data rig's place at level is 0.78 m; the rig reaches
    /// more at other pitches), moved right by the limited shift, looks along the view, and the client's converged shot is that ray from its point nearest the eye. The server must fire that same
    /// ray, so the shot lands under the crosshair at any distance. Guards the limit and the wire; the real rig is measured with <c>--aim-test</c> (spec "Field-of-view camera shift").
    /// </summary>
    [Fact]
    public void AtEverySliderStepTheServersShotIsTheCrosshairsRay()
    {
        var c = new SimConfig();
        var me = new PlayerState { Position = new Vector3(3f, -2f, 1f) };
        foreach (float yaw in new[] { 0f, 0.9f, -2.4f })
            foreach (float pitch in new[] { 0f, 0.5f, -0.6f })
            foreach (float across in new[] { 0.78f, 1.2f, 1.3f })
            foreach (float aspect in new[] { Wide, 1f })
                for (float h = FovMath.MinimumHorizontal(aspect); h <= FovMath.Maximum; h++)
                {
                    var view = Combat.AimDirection(yaw, pitch);
                    var eye = Combat.EyePosition(me, c);
                    var right = Vector3.Normalize(Vector3.Cross(view, Vector3.UnitZ));
                    float shift = FovMath.LimitShift(FovMath.CameraShift(FovMath.Scale(h, aspect)), 0.64f, across, c.MaxShotOriginOffset - FovMath.OriginMargin);
                    var camera = eye + right * (0.64f + shift) + Vector3.Cross(right, view) * across - view * (3.38f * 1.3f);
                    var start = camera + view * Vector3.Dot(eye - camera, view);
                    var input = new PlayerInput(1, 0f, 0f, yaw, InputButtons.None, pitch).WithShot(start, view, eye);
                    var origin = Combat.ShotOrigin(me, input, c);
                    Assert.True(Vector3.Distance(origin, start) < 0.02f, $"{h} degrees: origin {origin}, ray {start}");
                    var (shotYaw, shotPitch) = Combat.ShotAim(input, c);
                    Assert.True(Vector3.Distance(Combat.AimDirection(shotYaw, shotPitch), view) < 1e-3f, $"{h} degrees: shot off the view");
                }
    }

    // ---- camera-flip-1213: FOV CAMERA SHIFT (a factor on the shift, the cap scaled with it) and the left shoulder ----

    /// <summary>1.00x is today's camera to the bit at every slider step and window shape, and the 2-argument shift is the 1-argument one.</summary>
    [Fact]
    public void OneTimesIsExactlyTodaysShift()
    {
        Assert.Equal(1f, FovMath.ShiftFactorDefault);
        Assert.Equal(1f, FovMath.ClampShiftFactor(1f));
        foreach (float aspect in new[] { Wide, 1f, 21f / 9f })
            for (float h = 0f; h <= FovMath.Maximum; h += 0.5f)
            {
                float scale = FovMath.Scale(h, aspect);
                float today = MathF.Min(FovMath.MaxShift, FovMath.ShiftPerScale * MathF.Max(0f, scale - 1f));   // the formula before camera-flip-1213
                Assert.Equal(today, FovMath.CameraShift(scale, FovMath.ShiftFactorDefault));
                Assert.Equal(today, FovMath.CameraShift(scale));
                foreach (float across in new[] { 0.78f, 1.2f, 1.39f })
                    Assert.Equal(MathF.Max(0f, MathF.Min(today, MathF.Sqrt(MathF.Max(0f, 1.4f * 1.4f - across * across)) - 0.64f)), FovMath.LimitShift(today, 0.64f, across, 1.4f));
            }
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(0.5f, 0.168f)]
    [InlineData(1f, 0.335f)]
    [InlineData(2f, 0.670f)]
    [InlineData(3f, 1.005f)]
    public void TheFactorScalesTheShiftAndItsCapAtAHundredTwenty(float factor, float metres) =>
        Assert.Equal(metres, FovMath.CameraShift(FovMath.Scale(120f, Wide), factor), 0.003f);

    [Fact]
    public void TheCapScalesWithTheFactorInANarrowWindow()
    {
        float scale = FovMath.Scale(120f, 1f);
        Assert.Equal(FovMath.MaxShift, FovMath.CameraShift(scale, 1f));
        Assert.Equal(FovMath.MaxShift * 3f, FovMath.CameraShift(scale, 3f), 5);
        Assert.Equal(FovMath.MaxShift * 0.5f, FovMath.CameraShift(scale, 0.5f), 5);
        Assert.Equal(0f, FovMath.CameraShift(FovMath.Scale(0f, Wide), 3f));   // no shift at the original view, whatever the factor
        Assert.Equal(0f, FovMath.CameraShift(scale, float.NaN));
        Assert.Equal(0f, FovMath.CameraShift(scale, -1f));
    }

    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(0f, 0f)]
    [InlineData(3f, 3f)]
    [InlineData(9f, 3f)]
    [InlineData(-2f, 0f)]
    [InlineData(1.33f, 1.35f)]
    [InlineData(2.32f, 2.3f)]
    [InlineData(float.NaN, 1f)]
    [InlineData(float.PositiveInfinity, 1f)]
    public void TheFactorIsLimitedAndSnapped(float value, float expected) => Assert.Equal(expected, FovMath.ClampShiftFactor(value), 4);

    /// <summary>The left shoulder: the mirrored offset (negative side) with the shift moving left is limited exactly as the right shoulder is.</summary>
    [Theory]
    [InlineData(0.3f, 0.64f, 0.78f)]
    [InlineData(0.3f, 0.64f, 1.2f)]
    [InlineData(1.0f, 0.64f, 0.78f)]
    [InlineData(1.0f, 0.2f, 0.5f)]
    [InlineData(0.3f, 1.5f, 0.2f)]
    public void TheLeftShoulderIsLimitedAsTheRight(float shift, float side, float across)
    {
        float right = FovMath.LimitShift(shift, side, across, 1.4f, 1f);
        float left = FovMath.LimitShift(shift, -side, across, 1.4f, -1f);
        Assert.Equal(right, left);
        Assert.Equal(right, FovMath.LimitShift(shift, side, across, 1.4f));
        // The ray never ends up farther than the limit from the eye on either side (when the unshifted ray was inside it).
        if (side * side + across * across <= 1.4f * 1.4f)
            Assert.True(MathF.Sqrt((side + right) * (side + right) + across * across) <= 1.4f + 1e-4f);
    }

    /// <summary>
    /// Every factor, every slider step, both shoulders: the shifted crosshair ray's point nearest the eye stays within the server's limit less the margin (1.4 m), which the barrel-shots batch relies on.
    /// </summary>
    [Fact]
    public void AtEveryFactorTheRayStaysWithinTheShotOriginLimitOnBothShoulders()
    {
        var c = new SimConfig();
        float limit = c.MaxShotOriginOffset - FovMath.OriginMargin;
        foreach (float factor in new[] { 0f, 1f, 2f, 3f })
            foreach (float across in new[] { 0.5f, 0.78f, 1.2f, 1.3f })
                foreach (float aspect in new[] { Wide, 1f })
                    for (float h = FovMath.MinimumHorizontal(aspect); h <= FovMath.Maximum; h += 3f)
                        foreach (float shoulder in new[] { 1f, -1f })
                        {
                            float side = 0.64f * shoulder;
                            float shift = FovMath.LimitShift(FovMath.CameraShift(FovMath.Scale(h, aspect), factor), side, across, limit, shoulder);
                            float x = side + shoulder * shift;
                            if (side * side + across * across > limit * limit) Assert.Equal(0f, shift);   // the rig's own place is already past it: no shift adds to that
                            else Assert.True(MathF.Sqrt(x * x + across * across) <= limit + 1e-4f, $"{factor}x {h} deg shoulder {shoulder}: {x} m across {across}");
                            Assert.True(shoulder > 0 ? x >= side : x <= side);   // the shift only moves outward
                        }
    }

    [Fact]
    public void TheShoulderFlipTogglesAndHoldsAndBlendsInAFifteenthOfASecondAndAHalf()
    {
        Assert.Equal(0.15f, ShoulderFlip.BlendSeconds);
        var f = new ShoulderFlip();
        Assert.Equal(1f, f.Side);
        f.Update(true, false, 0.05f);   // Toggle: a press flips
        Assert.True(f.Left && f.Side < 1f && f.Side > -1f);
        f.Update(true, false, 0.05f); f.Update(false, false, 0.05f);   // held, then released: no second flip
        Assert.True(f.Left);
        Assert.Equal(-1f, f.Side, 5);
        f.Update(true, false, 1f);   // another press: back to the right
        Assert.False(f.Left);
        Assert.Equal(1f, f.Side);
        // Hold: the left shoulder only while down.
        var h = new ShoulderFlip();
        h.Update(true, true, 1f);
        Assert.Equal(-1f, h.Side);
        h.Update(false, true, 0.075f);
        Assert.Equal(0f, h.Side, 4);   // half way: the smoothstep's middle
        h.Update(false, true, 1f);
        Assert.Equal(1f, h.Side);
        // A new match: the right shoulder at once.
        var r = new ShoulderFlip();
        r.Update(true, false, 1f);
        r.Reset();
        Assert.Equal(1f, r.Side);
        Assert.False(r.Left);
        r.Update(false, false, float.NaN);   // a bad frame time does not move it
        Assert.Equal(1f, r.Side);
    }

    /// <summary>Review S2: the side survives death and respawn but goes back to the right when a match that ended starts again on the same view, whatever the player was doing (stepped every frame, dead too).</summary>
    [Fact]
    public void TheShoulderResetsAtANewMatchOnlyAfterTheOldOneEnded()
    {
        var f = new ShoulderFlip();
        Assert.False(f.NoteMatch(ended: false, unknown: true));   // no match yet
        f.Update(true, false, 1f); f.Update(false, false, 1f);
        Assert.True(f.Left);
        Assert.False(f.NoteMatch(ended: false, unknown: false));   // playing: kept (death and respawn change nothing here)
        f.Update(false, false, 1f);   // a dead frame: no input, the toggle stays
        Assert.True(f.Left);
        Assert.False(f.NoteMatch(ended: true, unknown: false));   // the match ends: still left on the scoreboard
        Assert.True(f.Left);
        Assert.False(f.NoteMatch(ended: false, unknown: true));   // unknown between matches: no reset yet
        Assert.True(f.NoteMatch(ended: false, unknown: false));   // warmup of the next match: right at once
        Assert.False(f.Left);
        Assert.Equal(1f, f.Side);
        Assert.False(f.NoteMatch(ended: false, unknown: false));   // only once
        // Hold: a player who dies holding the input respawns on the right (the dead frames step it back).
        var h = new ShoulderFlip();
        h.Update(true, true, 1f);
        h.Update(false, true, ShoulderFlip.BlendSeconds);
        Assert.Equal(1f, h.Side);
    }

    [Fact]
    public void TheShiftFactorRoundTripsThroughTheSettingsFileAndBadValuesFallBack()
    {
        string dir = Path.Combine(Path.GetTempPath(), "fovshift-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Equal(1f, FrontEndSettings.Default.FovCameraShift);
            Assert.Equal(1f, FrontEndSettings.Load(dir).FovCameraShift);   // no file
            Assert.Null((FrontEndSettings.Default with { FovCameraShift = 2.35f }).Save(dir));
            Assert.Equal(2.35f, FrontEndSettings.Load(dir).FovCameraShift, 3);
            Assert.Contains("\"fovCameraShift\"", File.ReadAllText(Path.Combine(dir, FrontEndSettings.FileName)));
            Assert.Null((FrontEndSettings.Default with { FovCameraShift = 0f }).Save(dir));
            Assert.Equal(0f, FrontEndSettings.Load(dir).FovCameraShift);
            foreach (string bad in new[] { "{\"fovCameraShift\": 7}", "{\"fovCameraShift\": -0.5}", "{\"fovCameraShift\": \"wide\"}", "{\"fovDegrees\": 90}" })
            {
                File.WriteAllText(Path.Combine(dir, FrontEndSettings.FileName), bad);
                Assert.Equal(1f, FrontEndSettings.Load(dir).FovCameraShift);
            }
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void ARoundTripThroughTheSettingsFileKeepsTheChoiceAndBadValuesFallBack()
    {
        string dir = Path.Combine(Path.GetTempPath(), "fov-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Null(FrontEndSettings.Default.With(f: 97.5f).Save(dir));
            Assert.Equal(97.5f, FrontEndSettings.Load(dir).FovDegrees);
            File.WriteAllText(Path.Combine(dir, FrontEndSettings.FileName), "{\"fovDegrees\": 900}");
            Assert.Equal(0f, FrontEndSettings.Load(dir).FovDegrees);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    /// <summary>
    /// barrel-shots-1213: the camera's shift is limited by the aim ray's origin limit (2.0 m where a muzzle row applies, less the 0.1 m margin), so 3.00x reaches about 1.0 m at 120 degrees at a level
    /// view (it was about 0.52 m under 1.5 m); review S10: a moment without a row (a weapon switch, an empty hand) keeps the last limit, a new body starts afresh.
    /// </summary>
    [Fact]
    public void TheBarrelRulesAimLimitRaisesTheCeilingAndAMomentWithoutARowDoesNotPop()
    {
        var c = new SimConfig();
        var armed = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), c);
        Assert.NotNull(MuzzleTable.Row(c, armed));
        float wide = BarrelShots.AimOriginLimit(armed, c);
        Assert.Equal(2.0f, wide);
        float ask = FovMath.CameraShift(FovMath.Scale(120f, Wide), 3f);
        Assert.InRange(ask, 0.95f, 1.05f);
        Assert.Equal(ask, FovMath.LimitShift(ask, 0.64f, 0.78f, wide - FovMath.OriginMargin));   // fits whole at a level view
        Assert.InRange(FovMath.LimitShift(ask, 0.64f, 0.78f, c.MaxShotOriginOffset - FovMath.OriginMargin), 0.50f, 0.54f);   // the old ceiling
        // The rule off: the body's limit, as before.
        Assert.Equal(c.MaxShotOriginOffset, BarrelShots.AimOriginLimit(armed, c with { BarrelShots = false }));

        // Review S10: the same body loses its row for a moment (the limit falls to 1.5 m): the held 2.0 m stays; the row back: its limit again.
        var hold = new FovMath.OriginLimitHold();
        Assert.Equal(wide, FovMath.HoldOriginLimit(wide, true, 7, ref hold));
        Assert.Equal(wide, FovMath.HoldOriginLimit(c.MaxShotOriginOffset, false, 7, ref hold));
        Assert.Equal(wide, FovMath.HoldOriginLimit(c.MaxShotOriginOffset, false, 7, ref hold));
        Assert.Equal(wide, FovMath.HoldOriginLimit(wide, true, 7, ref hold));
        // A body without a row of its own and a larger cut (the Dreadnought's 8 m) keeps the larger.
        Assert.Equal(8f, FovMath.HoldOriginLimit(8f, false, 7, ref hold));
        // A new body (death, another class or side): no inherited limit.
        Assert.Equal(c.MaxShotOriginOffset, FovMath.HoldOriginLimit(c.MaxShotOriginOffset, false, 8, ref hold));
        // With the rule on, an empty hand has no row and the body's limit (what the hold covers).
        var unarmed = new SimConfig { Weapons = [], Classes = [new ClassLoadout("test - unarmed", -1, -1, [])] };
        var bare = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), unarmed);
        Assert.Null(MuzzleTable.Row(unarmed, bare));
        Assert.Equal(unarmed.MaxShotOriginOffset, BarrelShots.AimOriginLimit(bare, unarmed));
    }

    /// <summary>Recheck N2: only a muzzle row under the rule widens the camera's limit; a body with its own cut (the Musou Dreadnought's 8 m) and every body without a row keep the config's 1.5 m.</summary>
    [Fact]
    public void OnlyAMuzzleRowUnderTheRuleWidensTheCamerasLimit()
    {
        var c = new SimConfig();
        Assert.Equal(2.0f, FovMath.CameraOriginLimit(true, 2.0f, c.MaxShotOriginOffset));
        Assert.Equal(c.MaxShotOriginOffset, FovMath.CameraOriginLimit(false, 8f, c.MaxShotOriginOffset));   // the Dreadnought's own cut is not the camera's
        Assert.Equal(c.MaxShotOriginOffset, FovMath.CameraOriginLimit(false, c.MaxShotOriginOffset, c.MaxShotOriginOffset));
        // Held over a moment without a row, a body that never had one stays at the config's limit.
        var hold = new FovMath.OriginLimitHold();
        Assert.Equal(c.MaxShotOriginOffset, FovMath.HoldOriginLimit(FovMath.CameraOriginLimit(false, 8f, c.MaxShotOriginOffset), false, 3, ref hold));
        Assert.Equal(c.MaxShotOriginOffset, FovMath.HoldOriginLimit(FovMath.CameraOriginLimit(false, 8f, c.MaxShotOriginOffset), false, 3, ref hold));
    }
}

static class FovTestExtensions
{
    public static FrontEndSettings With(this FrontEndSettings s, float f) => s with { FovDegrees = f };

}

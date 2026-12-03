using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// feel/flight-camera (player feel batch item 4): the boom's optional hard clamp and the pull-in's acceleration limit (<see cref="CameraBoom.Step"/>, <see cref="CameraBoom.PullAccel"/>),
/// as the rig camera's legs use them, and the single guard's default step.
/// </summary>
public class CameraBoomPullTests(ITestOutputHelper output)
{
    const float Dt = 1f / 60f;

    /// <summary>A copy of the step before the flight-camera fix (efb29f96), the reference for the defaults.</summary>
    sealed class OldBoom
    {
        public float Fraction = 1f; float _free, _out;
        public float Step(float soft, float hard, float length, float delta, bool placed, float pullMaxSpeed = CameraBoom.PullMaxSpeed)
        {
            static float Sane(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;
            soft = Sane(soft); hard = Sane(hard); delta = MathF.Max(delta, 0f); length = MathF.Max(length, 1e-3f);
            float f = Fraction;
            if (!placed) { f = soft; _free = 0f; _out = 0f; }
            else if (soft < f)
            {
                float next = f + (soft - f) * (1f - MathF.Exp(-CameraBoom.PullRate * delta));
                f = MathF.Max(MathF.Max(next, f - pullMaxSpeed * delta / length), soft);
                _free = 0f; _out = 0f;
            }
            else if ((soft - f) * length < CameraBoom.ReleaseMargin && soft < 1f) { _free = 0f; _out = 0f; }
            else
            {
                _free += delta;
                if (_free >= CameraBoom.ReleaseHold)
                {
                    _out += delta;
                    float ramp = MathF.Min(_out / CameraBoom.ReleaseRamp, 1f);
                    float step = (soft - f) * (1f - MathF.Exp(-CameraBoom.ReleaseRate * ramp * delta));
                    f += MathF.Min(step, CameraBoom.ReleaseMaxSpeed * delta / length);
                }
            }
            if (hard < f) { f = hard; _free = 0f; _out = 0f; }
            Fraction = f;
            return f;
        }
    }

    static (float Soft, float Hard)[] Sequence(int seed, int n)
    {
        var rng = new Random(seed);
        var list = new (float, float)[n];
        float soft = 1f;
        for (int i = 0; i < n; i++)
        {
            if (rng.NextDouble() < 0.08) soft = (float)rng.NextDouble();
            float hard = Math.Min(1f, soft + (float)rng.NextDouble() * 0.3f);
            if (rng.NextDouble() < 0.03) hard = (float)rng.NextDouble() * soft;
            list[i] = (soft, hard);
        }
        return list;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Defaults_equal_the_old_step_bit_for_bit(int seed)
    {
        var boom = new CameraBoom(); var old = new OldBoom();
        int i = 0;
        foreach (var (soft, hard) in Sequence(seed, 2000))
        {
            bool placed = i++ % 500 != 0;
            float length = 2f + (i % 7) * 0.5f;
            Assert.Equal(old.Step(soft, hard, length, Dt, placed), boom.Step(soft, hard, length, Dt, placed));
            Assert.Equal(old.Step(soft, hard, length, Dt, placed, 30f), boom.Step(soft, hard, length, Dt, placed, 30f, hardClamp: true, pullAccel: float.PositiveInfinity));
        }
    }

    static List<float> Speeds(CameraBoom boom, IEnumerable<float> softs, float length, float dt, List<float>? fractions = null)
    {
        var speeds = new List<float>();
        boom.Step(1f, 1f, length, dt, placed: false, hardClamp: false, pullAccel: CameraBoom.PullAccel);
        foreach (float soft in softs)
        {
            float before = boom.Fraction;
            float f = boom.Step(soft, soft, length, dt, placed: true, hardClamp: false, pullAccel: CameraBoom.PullAccel);
            Assert.InRange(f, 0f, 1f);
            speeds.Add((before - f) * length / dt);
            fractions?.Add(f);
        }
        return speeds;
    }

    [Fact]
    public void Acceleration_limit_bounds_the_speed_change_and_the_cap()
    {
        const float length = 5f;
        var cases = new List<float[]>
        {
            Enumerable.Repeat(0f, 60).ToArray(),                                              // 1 to 0
            Enumerable.Repeat(0f, 4).Concat(Enumerable.Repeat(1f, 60)).ToArray(),            // 1 to 0 to 1 after 4 frames
        };
        var rng = new Random(9);
        for (int k = 0; k < 5; k++) cases.Add(Enumerable.Range(0, 300).Select(_ => rng.NextDouble() < 0.1 ? (float)rng.NextDouble() : 1f).ToArray());
        foreach (var softs in cases)
        {
            var speeds = Speeds(new CameraBoom(), softs, length, Dt);
            float last = 0f;
            foreach (float v in speeds)
            {
                Assert.True(MathF.Abs(v - last) <= CameraBoom.PullAccel * Dt + 1e-3f, $"speed change {v - last} m/s in a frame");
                Assert.True(v <= CameraBoom.PullMaxSpeed + 1e-3f);
                last = MathF.Max(v, 0f);   // the release (growing out) is not the pull's speed
            }
        }
    }

    [Fact]
    public void Without_its_own_hard_clamp_a_leg_never_jumps_and_still_arrives()
    {
        const float length = 5f;
        var boom = new CameraBoom();
        boom.Step(1f, 1f, length, Dt, placed: false, hardClamp: false, pullAccel: CameraBoom.PullAccel);
        float t = 0f, reached = float.NaN;
        for (int i = 0; i < 60; i++)
        {
            float before = boom.Fraction;
            float f = boom.Step(0f, 0f, length, Dt, placed: true, hardClamp: false, pullAccel: CameraBoom.PullAccel);
            t += Dt;
            Assert.True((before - f) * length <= CameraBoom.PullMaxSpeed * Dt + 1e-4f);
            if (f < 0.05f && float.IsNaN(reached)) reached = t;
        }
        output.WriteLine($"5 m leg to under 0.05: {reached:F3} s");
        Assert.True(reached <= 0.45f);
    }

    [Theory]
    [InlineData(4, 0.9f)]
    [InlineData(60, 0.2f)]
    [InlineData(60, 0.6f)]
    public void Overshoot_below_the_soft_place_is_small_and_the_release_still_holds(int dipFrames, float dip)
    {
        const float length = 5f;
        var boom = new CameraBoom();
        boom.Step(1f, 1f, length, Dt, placed: false, hardClamp: false, pullAccel: CameraBoom.PullAccel);
        float lowest = 1f;
        for (int i = 0; i < dipFrames; i++) lowest = MathF.Min(lowest, boom.Step(dip, dip, length, Dt, true, hardClamp: false, pullAccel: CameraBoom.PullAccel));
        float t = 0f, grewAt = float.NaN, last = boom.Fraction;
        bool stopped = boom.PullSpeed == 0f;
        for (int i = 0; i < 120; i++)
        {
            float f = boom.Step(1f, 1f, length, Dt, true, hardClamp: false, pullAccel: CameraBoom.PullAccel);
            t += Dt;
            if (boom.PullSpeed == 0f && !stopped) { stopped = true; t = Dt; }
            lowest = MathF.Min(lowest, f);
            if (stopped && f > last + 1e-6f && float.IsNaN(grewAt)) grewAt = t;
            last = f;
        }
        float overshoot = (dip - lowest) * length;
        output.WriteLine($"dip to {dip} for {dipFrames} frames: lowest {lowest * length:F2} m from the start, overshoot below the soft place {overshoot:F2} m; release {grewAt:F3} s after the pull stopped");
        Assert.True(overshoot < 0.7f, "overshoot below the soft place under 0.7 m");
        Assert.InRange(grewAt, CameraBoom.ReleaseHold - 1e-4f, CameraBoom.ReleaseHold + 2 * Dt);
    }

    [Fact]
    public void Pull_time_is_the_same_at_60_and_144_fps()
    {
        float Reach(float dt)
        {
            var boom = new CameraBoom();
            boom.Step(1f, 1f, 5f, dt, placed: false, hardClamp: false, pullAccel: CameraBoom.PullAccel);
            for (float t = dt; t < 2f; t += dt)
                if (boom.Step(0f, 0f, 5f, dt, true, hardClamp: false, pullAccel: CameraBoom.PullAccel) < 0.05f) return t;
            return float.NaN;
        }
        float a = Reach(1f / 60f), b = Reach(1f / 144f);
        output.WriteLine($"to 0.05: {a:F3} s at 60 fps, {b:F3} s at 144 fps");
        Assert.InRange(b / a, 0.9f, 1.1f);
    }

    [Fact]
    public void The_guard_clamps_at_once_and_releases_after_the_hold()
    {
        // The single guard: soft == hard (one cast of the hard radius), the default step.
        var guard = new CameraBoom();
        guard.Step(1f, 1f, 4f, Dt, placed: false);
        Assert.Equal(0.3f, guard.Step(0.3f, 0.3f, 4f, Dt, true));
        float t = 0f, grewAt = float.NaN;
        for (int i = 0; i < 60; i++)
        {
            float before = guard.Fraction, f = guard.Step(1f, 1f, 4f, Dt, true);
            t += Dt;
            if (f > before && float.IsNaN(grewAt)) grewAt = t;
        }
        Assert.InRange(grewAt, CameraBoom.ReleaseHold, CameraBoom.ReleaseHold + 2 * Dt);
        Assert.Equal(0f, guard.PullSpeed);
    }

    [Fact]
    public void A_held_guard_keeps_its_place_in_metres_while_the_line_shrinks()
    {
        // The guard cut to 0.26 of a 5.4 m line (1.4 m from the head); the legs then pull the camera in to 0.3 m within a second. The held place stays 1.4 m (or the camera's
        // own place once that is nearer), never a fraction of the shrinking line.
        var guard = new CameraBoom();
        float length = 5.4f;
        guard.Step(1f, 1f, length, Dt, placed: false);
        guard.Step(0.26f, 0.26f, length, Dt, true);
        float held = guard.Fraction * length;
        Assert.Equal(1.4f, held, 1);
        for (int i = 0; i < 60; i++)
        {
            float next = MathF.Max(0.3f, length - 28f * Dt);   // the legs' pull at their cap
            guard.HoldLength(length, next);
            length = next;
            float soft = MathF.Min(1f, held / length);   // the way to the camera is clear up to the held place
            guard.Step(soft, soft, length, Dt, true);
            float place = guard.Fraction * length;
            Assert.True(place >= MathF.Min(held, length) - 1e-3f, $"frame {i}: the camera sank to {place:F2} m (held {held:F2} m, line {length:F2} m)");
            Assert.True(place <= length + 1e-4f);
        }
        // The fraction alone (no rescale) would leave the camera at 0.26 of 0.3 m.
        var plain = new CameraBoom();
        plain.Step(1f, 1f, 5.4f, Dt, placed: false);
        plain.Step(0.26f, 0.26f, 5.4f, Dt, true);
        Assert.True(plain.Fraction * 0.3f < 0.1f);
        // A fraction of 1 is left alone, and bad lengths change nothing.
        var open = new CameraBoom();
        open.HoldLength(5f, 1f);
        Assert.Equal(1f, open.Fraction);
        guard.Fraction = 0.5f;
        guard.HoldLength(float.NaN, 2f);
        Assert.Equal(0.5f, guard.Fraction);
        guard.HoldLength(2f, 0f);
        Assert.Equal(0.5f, guard.Fraction);
    }

    [Fact]
    public void A_held_guard_holds_metres_only_while_the_line_is_clear_to_its_place()
    {
        // Fix 4 (route 2): the guard holds 3 m of a 4.7 m line; the legs pull the line in to 4.4 m. Clear to 3.2 m: the place stays 3 m (the pillar fix).
        var guard = new CameraBoom();
        guard.Step(1f, 1f, 4.7f, Dt, placed: false);
        guard.Step(3f / 4.7f, 3f / 4.7f, 4.7f, Dt, true);
        Assert.True(guard.HoldLengthIfClear(4.7f, 4.4f, 3.2f, Dt));
        Assert.Equal(3f, guard.Fraction * 4.4f, 3);
        // Clear only to 2.7 m, short of the held 3 m, and short of the ridden place too (0.6818 x 4.0 = 2.73 m): no rescale (the fraction rides the line) and the step cuts to the
        // clear place, so the camera ends where the held guard would have put it; the counted cut is only the guard's own move beyond the legs' pull. (The case where the ridden
        // place is already nearer than the clear place is the next test.)
        float riding = guard.Fraction;
        Assert.False(guard.HoldLengthIfClear(4.4f, 4.0f, 2.7f, Dt));
        Assert.Equal(riding, guard.Fraction);
        float before = guard.Fraction;
        guard.Step(2.7f / 4.0f, 2.7f / 4.0f, 4.0f, Dt, true);
        Assert.Equal(2.7f, guard.Fraction * 4.0f, 3);
        Assert.True((before - guard.Fraction) * 4.0f < 3f - 2.7f, "the guard's own cut is less than the held-place cut");
        // The line shrinks under the held place and is clear to its end: the guard lets go (fraction 1).
        Assert.True(guard.HoldLengthIfClear(4.0f, 2.5f, 2.5f, Dt));
        Assert.Equal(1f, guard.Fraction);
        // A fraction of 1, bad lengths or a NaN clear distance change nothing.
        Assert.False(guard.HoldLengthIfClear(2.5f, 2f, 2f, Dt));
        guard.Fraction = 0.5f;
        Assert.False(guard.HoldLengthIfClear(float.NaN, 2f, 9f, Dt));
        Assert.False(guard.HoldLengthIfClear(2f, 1f, float.NaN, Dt));
        Assert.Equal(0.5f, guard.Fraction);
        // An infinite clear distance (no collision world) holds.
        Assert.True(guard.HoldLengthIfClear(2f, 1.5f, float.PositiveInfinity, Dt));
        Assert.Equal(2f / 3f, guard.Fraction, 4);
    }

    [Fact]
    public void A_riding_guard_dips_below_the_clear_place_by_at_most_one_frame_of_the_legs_share_once()
    {
        // Re-review I1: held 3.0 m of a 4.4 m line; the legs pull it to 4.0 m and the clear distance closes to 2.9 m. The fraction rides (0.6818 x 4.0 = 2.73 m), which is already
        // nearer than 2.9 m, so nothing cuts: the camera dips 0.17 m below the clear place. The bound: at most this frame's legs' share, fraction x (4.4 - 4.0) = 0.27 m below the
        // held place. Then the line keeps shrinking with the clear distance standing at 2.9 m: the ridden place is the held place now and clear, so it holds (no compounding).
        var guard = new CameraBoom();
        guard.Step(1f, 1f, 4.4f, Dt, placed: false);
        guard.Step(3f / 4.4f, 3f / 4.4f, 4.4f, Dt, true);
        float f0 = guard.Fraction;
        Assert.False(guard.HoldLengthIfClear(4.4f, 4.0f, 2.9f, Dt));
        guard.Step(2.9f / 4.0f, 2.9f / 4.0f, 4.0f, Dt, true);
        float place = guard.Fraction * 4.0f;
        Assert.True(place < 2.9f - 0.1f, $"the ridden place {place:F3} m is below the clear place (the uncut case)");
        Assert.True(3f - place <= f0 * (4.4f - 4.0f) + 1e-4f, $"the dip below the held place {3f - place:F3} m is at most the legs' share {f0 * 0.4f:F3} m");
        float length = 4.0f, settled = place;
        for (int i = 0; i < 20; i++)
        {
            float next = MathF.Max(settled + 0.05f, length - 0.3f);
            Assert.True(guard.Fraction >= 1f || guard.HoldLengthIfClear(length, next, 2.9f, Dt), $"frame {i}: held");
            length = next;
            guard.Step(MathF.Min(1f, 2.9f / length), MathF.Min(1f, 2.9f / length), length, Dt, true);
            Assert.True(guard.Fraction * length >= settled - 1e-3f, $"frame {i}: the camera sank again to {guard.Fraction * length:F3} m (settled {settled:F3} m)");
        }
    }

    [Theory]
    [InlineData(0.04f, true)]    // a slow close (0.04 m/s, under 0.06 m/s): held at every frame rate
    [InlineData(0.10f, false)]   // a 0.1 m/s close: ridden at every frame rate (fix 4's 1 mm a frame held it at 144 fps, rode it at 60)
    public void The_guard_holds_or_rides_the_same_at_60_and_144_fps(float closeSpeed, bool held)
    {
        // Re-review M1: the tolerance is a closing speed times the frame's delta (CameraBoom.HoldCloseSpeed), so the decision does not depend on the frame rate.
        foreach (float dt in new[] { 1f / 60f, 1f / 144f })
        {
            var guard = new CameraBoom();
            guard.Step(1f, 1f, 4f, dt, placed: false);
            guard.Step(0.5f, 0.5f, 4f, dt, true);                      // held at 2 m
            float clear = 2f - closeSpeed * dt;                         // the clear distance closes on it at closeSpeed
            Assert.Equal(held, guard.HoldLengthIfClear(4f, 4f - 1f * dt, clear, dt));
        }
        Assert.Equal(0.001f, CameraBoom.HoldCloseSpeed / 60f, 6);     // 1 mm a frame at 60 fps, as fix 4
    }

    [Fact]
    public void The_pillar_loop_holds_through_the_clear_test_when_the_line_is_clear_just_to_the_held_place()
    {
        // Re-review M3: the pillar case through HoldLengthIfClear: cut to 1.4 m of a 5.4 m line, then the legs pull the line in at their cap while the hard cast is clear exactly up
        // to the held place (clear == held). Every frame holds, and the camera never sinks below 1.4 m (or the line's end once that is nearer).
        var guard = new CameraBoom();
        float length = 5.4f;
        guard.Step(1f, 1f, length, Dt, placed: false);
        guard.Step(1.4f / length, 1.4f / length, length, Dt, true);
        float held = guard.Fraction * length;
        for (int i = 0; i < 60; i++)
        {
            float next = MathF.Max(0.3f, length - 28f * Dt);
            float clear = MathF.Min(held, next);
            Assert.True(guard.Fraction >= 1f || guard.HoldLengthIfClear(length, next, clear, Dt), $"frame {i}: held");   // at 1 (the line nearer than the held place) nothing is left to hold
            length = next;
            float soft = MathF.Min(1f, clear / length);
            guard.Step(soft, soft, length, Dt, true);
            Assert.True(guard.Fraction * length >= MathF.Min(held, length) - 1e-3f, $"frame {i}: the camera sank to {guard.Fraction * length:F2} m");
        }
    }

    [Fact]
    public void A_released_guard_follows_a_growing_line_after_a_cut()
    {
        // Re-review L1: a cut, the release run to rest (it stalls a few float steps under 1), then the line grows from 2 m to 3.5 m over 30 frames (an aim release). With the residual
        // cleared as the rig camera does after each step, the camera stays at the line's end (within 1 cm); without it, HoldLength would hold it back.
        var guard = new CameraBoom();
        float length = 2f;
        guard.Step(1f, 1f, length, Dt, placed: false);
        guard.Step(0.3f, 0.3f, length, Dt, true);   // the cut
        for (int i = 0; i < 600; i++) { guard.HoldLength(length, length); guard.Step(1f, 1f, length, Dt, true); guard.ClearResidual(length); }
        Assert.Equal(1f, guard.Fraction);
        for (int i = 1; i <= 30; i++)
        {
            float next = 2f + 1.5f * i / 30f;
            guard.HoldLength(length, next);
            length = next;
            guard.Step(1f, 1f, length, Dt, true);
            guard.ClearResidual(length);
            Assert.True((1f - guard.Fraction) * length < 0.01f, $"frame {i}: {(1f - guard.Fraction) * length:F3} m short of the line's end");
        }
        // The residual is only cleared when the place is free again and under 1 mm short.
        var held = new CameraBoom();
        held.Step(1f, 1f, 2f, Dt, placed: false);
        held.Step(0.3f, 0.3f, 2f, Dt, true);
        held.ClearResidual(2f);
        Assert.Equal(0.3f, held.Fraction);
    }

    /// <summary>
    /// The rig camera's straight-line guard frame as NetworkView.Camera.cs runs it (fix 5 hold test, the step, fix 6's capped cut): returns the camera's place in metres from the head.
    /// <paramref name="pivotSees"/> stands in for the hard cast from the pivot to a place on the line (null: the pivot sees every place), <paramref name="pivotValid"/> for the casts along the
    /// legs from the head to the pivot (review fix M1). The capped cut itself is <see cref="CameraBoom.CapGuardCut"/>, the call NetworkView.Camera.cs makes.
    /// </summary>
    static float GuardFrame(CameraBoom guard, ref float lastLength, float length, float clear, Func<float, bool>? pivotSees = null, bool capped = true, bool pivotValid = true)
    {
        float before = guard.Fraction;
        float previousPlace = guard.Fraction * lastLength;
        if (guard.Fraction < 1f) { guard.HoldLengthIfClear(lastLength, length, clear, Dt); before = guard.Fraction; }
        lastLength = length;
        float soft = Math.Clamp(clear / length, 0f, 1f);
        guard.Step(soft, soft, length, Dt, true);
        if (capped) guard.CapGuardCut(before, previousPlace, clear, length, Dt, () => pivotValid, pivotSees ?? (_ => true), out _);
        if (guard.Fraction < 1f) guard.ClearResidual(length);
        return guard.Fraction * length;
    }

    // Route 2's spawn-wall dash (QA fix 5, run a2-new-1-r2, frames 1291 to 1305): the legs' camera distance from the head and the hard cast's free distance on that line. The line is blocked
    // at 1.83 m from frame 1292 and clear again from frame 1297 while the legs settle at 2.32 m (the old camera settled at 2.20 m).
    static readonly float[] DashLegs = [5.07f, 4.76f, 4.38f, 3.92f, 3.46f, 3.07f, 2.77f, 2.55f, 2.40f, 2.32f, 2.32f, 2.32f, 2.32f, 2.32f, 2.32f];
    static readonly float[] DashClear = [5.07f, 1.83f, 1.83f, 2.13f, 2.31f, 2.50f, 2.77f, 2.55f, 2.40f, 2.32f, 2.32f, 2.32f, 2.32f, 2.32f, 2.32f];

    [Fact]
    public void The_capped_cut_spreads_the_spawn_wall_dash_over_frames_and_ends_where_the_legs_settle()
    {
        // Fix 6: fix 5 cut 2.9 m in one frame there (to 1.83 m, 0.5 m inside where the legs settle) and eased back out over a second. Capped while the pivot sees the camera: no frame
        // moves more than the cap (0.47 m at 60 fps), no move in goes nearer than the line's free distance, and it ends at the legs' 2.32 m.
        float step = CameraBoom.GuardCutMaxSpeed * Dt;
        var capped = new CameraBoom(); var instant = new CameraBoom();
        float lc = DashLegs[0], li = DashLegs[0];
        float pc = GuardFrame(capped, ref lc, DashLegs[0], DashClear[0]), pi = GuardFrame(instant, ref li, DashLegs[0], DashClear[0], capped: false);
        float worstCapped = 0f, worstInstant = 0f, lowest = float.MaxValue;
        for (int i = 1; i < DashLegs.Length; i++)
        {
            float c = GuardFrame(capped, ref lc, DashLegs[i], DashClear[i]), n = GuardFrame(instant, ref li, DashLegs[i], DashClear[i], capped: false);
            output.WriteLine($"frame {i}: legs {DashLegs[i]:F2} clear {DashClear[i]:F2}  capped {c:F2} (in {pc - c:F2})  instant {n:F2} (in {pi - n:F2})");
            worstCapped = MathF.Max(worstCapped, pc - c); worstInstant = MathF.Max(worstInstant, pi - n);
            if (c < pc - 1e-4f) Assert.True(c >= DashClear[i] - 1e-3f, $"frame {i}: moved in to {c:F2} m, nearer than the free {DashClear[i]:F2} m");
            if (i >= 6) lowest = MathF.Min(lowest, c);
            pc = c; pi = n;
        }
        Assert.True(worstCapped <= step + 1e-3f, $"capped: a frame moved {worstCapped:F2} m");
        Assert.True(worstInstant > 2.5f, $"the fix-5 reference cut only {worstInstant:F2} m");
        Assert.True(lowest >= 2.32f - 0.01f, $"capped: dipped to {lowest:F2} m, inside where the legs settle");
        Assert.Equal(2.32f, pc, 2);
    }

    [Fact]
    public void A_cut_the_pivot_does_not_see_is_instant_and_stops_where_the_pivot_still_sees_the_camera()
    {
        // Behind geometry as the pivot sees it (the old camera's own hard clamp) the cut is instant, as in fix 5, but only as far in as the pivot needs: here the pivot sees the line up to
        // 3.0 m, so the camera stops within a sixteenth of the span short of that (4 halvings), not at the 1.8 m free distance. When the pivot sees nothing beyond the free distance, the cut is
        // fix 5's to the free distance.
        var guard = new CameraBoom(); var none = new CameraBoom(); var reference = new CameraBoom();
        float l1 = 5f, l2 = 5f, l3 = 5f;
        GuardFrame(guard, ref l1, 5f, 5f); GuardFrame(none, ref l2, 5f, 5f); GuardFrame(reference, ref l3, 5f, 5f, capped: false);
        float place = GuardFrame(guard, ref l1, 4.8f, 1.8f, at => at <= 3.0f);
        Assert.InRange(place, 3.0f - (4.8f - 1.8f) / 16f, 3.0f + 1e-4f);
        Assert.Equal(1.8f, GuardFrame(none, ref l2, 4.8f, 1.8f, at => at <= 1.8f), 3);
        Assert.Equal(1.8f, GuardFrame(reference, ref l3, 4.8f, 1.8f, capped: false), 3);
        Assert.Equal(reference.Fraction, none.Fraction);
    }

    [Fact]
    public void A_pivot_that_is_not_validated_keeps_the_instant_cut()
    {
        // Review fix M1: a pivot in or behind geometry (the casts along the legs from the head to it are blocked) sees through the wall it overlaps, so its sight is not trusted: the step's
        // instant cut to the free distance stands, frame after frame, exactly as fix 5 and --old-guard-cut, and the validity is not even asked when no capped place is farther out.
        var guard = new CameraBoom(); var reference = new CameraBoom();
        float lg = DashLegs[0], lr = DashLegs[0];
        GuardFrame(guard, ref lg, DashLegs[0], DashClear[0], pivotValid: false); GuardFrame(reference, ref lr, DashLegs[0], DashClear[0], capped: false);
        for (int i = 1; i < DashLegs.Length; i++)
        {
            float g = GuardFrame(guard, ref lg, DashLegs[i], DashClear[i], pivotValid: false), r = GuardFrame(reference, ref lr, DashLegs[i], DashClear[i], capped: false);
            Assert.Equal(r, g, 4);
        }
        Assert.Equal(1.83f, GuardFrame(new CameraBoom(), ref lr, 4.76f, 1.83f, pivotValid: false), 3);
        // The step cut, but the capped place is not farther out than the step left the camera (it was already at the free distance last frame): no cap, and the pivot's validity is not asked.
        int asked = 0;
        var still = new CameraBoom(); float ls;
        still.Step(1f, 1f, 5f, Dt, true);
        still.Step(0.38f, 0.38f, 5f, Dt, true);
        Assert.True(still.LastSoft < 1f - 1e-4f);
        Assert.False(still.CapGuardCut(1f, 1.9f, 1.9f, 5f, Dt, () => { asked++; return true; }, _ => true, out float at));
        Assert.Equal(0, asked);
        Assert.Equal(1.9f, at, 3);
        // A validated pivot on the same frame caps the cut (the same data as the spawn-wall dash test).
        var capped = new CameraBoom(); ls = DashLegs[0];
        GuardFrame(capped, ref ls, DashLegs[0], DashClear[0]);
        Assert.True(GuardFrame(capped, ref ls, DashLegs[1], DashClear[1]) > 1.83f + 1f);
    }

    [Fact]
    public void CapGuardCut_does_nothing_without_a_cut_or_a_free_distance()
    {
        var guard = new CameraBoom();
        guard.Step(1f, 1f, 5f, Dt, true);
        Assert.False(guard.CapGuardCut(1f, 5f, 5f, 5f, Dt, () => true, _ => true, out float place));   // no cut this frame
        Assert.Equal(5f, place, 4);
        guard.Step(0.3f, 0.3f, 5f, Dt, false);
        Assert.False(guard.CapGuardCut(1f, 5f, float.NaN, 5f, Dt, () => true, _ => true, out _));   // no cast (no collision world)
        Assert.False(guard.CapGuardCut(1f, 5f, 1.5f, 0f, Dt, () => true, _ => true, out _));   // no line
        Assert.True(guard.CapGuardCut(1f, 5f, 1.5f, 5f, Dt, () => true, _ => true, out place));
        Assert.InRange(5f - place, 0f, CameraBoom.GuardCutMaxSpeed * Dt + 1e-4f);
    }

    [Fact]
    public void FarthestSeen_halves_toward_the_last_seen_place()
    {
        Assert.Equal(2.5f, CameraBoom.FarthestSeen(1f, 3f, at => at <= 2.6f, steps: 2), 4);   // 2 seen, 2.5 seen
        Assert.InRange(CameraBoom.FarthestSeen(1f, 3f, at => at <= 2.6f), 2.6f - 2f / 16f, 2.6f);
        Assert.Equal(1f, CameraBoom.FarthestSeen(1f, 3f, _ => false));
        Assert.Equal(3f - 2f / 16f, CameraBoom.FarthestSeen(1f, 3f, _ => true), 4);
        Assert.Equal(2f, CameraBoom.FarthestSeen(2f, 1f, _ => true));
        Assert.Equal(1f, CameraBoom.FarthestSeen(1f, float.NaN, _ => true));
    }

    [Theory]
    [InlineData(5.0f, 1.8f, 4.8f, 1f / 60f)]
    [InlineData(5.0f, 1.8f, 4.8f, 1f / 144f)]
    [InlineData(5.0f, 1.8f, 4.0f, 1f / 60f)]
    public void The_capped_place_moves_at_most_the_cap_speed_times_delta_and_never_nearer_than_the_free_distance(float previous, float clear, float length, float delta)
    {
        float place = CameraBoom.CappedCutPlace(previous, clear, length, delta);
        float step = MathF.Min(CameraBoom.GuardCutMaxSpeed * delta, (previous - clear) * (1f - MathF.Exp(-CameraBoom.PullRate * delta)));
        float expected = MathF.Max(clear, MathF.Min(previous - step, length));
        Assert.Equal(expected, place, 4);
        Assert.True(place >= clear && place <= length);
        Assert.True(previous - place <= CameraBoom.GuardCutMaxSpeed * delta + 1e-4f || place == length, "moved more than the cap");
        // Near the free distance the place slows as a leg's pull does (no dead stop at full speed): 0.1 m short moves 2.8 cm at 60 fps.
        Assert.Equal(5f - 0.1f * (1f - MathF.Exp(-CameraBoom.PullRate / 60f)), CameraBoom.CappedCutPlace(5f, 4.9f, 5f, 1f / 60f), 4);
        // Not finite: the uncapped cut; a free distance below 0 is held to 0; no line, 0.
        Assert.Equal(clear, CameraBoom.CappedCutPlace(float.NaN, clear, length, delta), 4);
        Assert.Equal(0f, CameraBoom.CappedCutPlace(float.NaN, -1f, length, delta), 4);
        Assert.Equal(0f, CameraBoom.CappedCutPlace(previous, clear, float.NaN, delta));
    }

    [Fact]
    public void CapCut_only_moves_the_fraction_out_and_never_past_one()
    {
        var guard = new CameraBoom { Fraction = 0.4f };
        Assert.False(guard.CapCut(1.6f, 5f));   // 0.32: nearer than the step left it
        Assert.Equal(0.4f, guard.Fraction);
        Assert.True(guard.CapCut(3f, 5f));
        Assert.Equal(0.6f, guard.Fraction, 5);
        Assert.True(guard.CapCut(9f, 5f));
        Assert.Equal(1f, guard.Fraction);
        Assert.False(new CameraBoom { Fraction = 0.5f }.CapCut(float.NaN, 5f));
        Assert.False(new CameraBoom { Fraction = 0.5f }.CapCut(3f, 0f));
    }

    [Fact]
    public void A_drawn_head_pressed_into_a_ceiling_moves_the_camera_start_continuously()
    {
        // Fix 6, the ceiling hang under lag (QA fix 5, r3-new-2 frames 2447 to 2452): the simulation's head moves in tick steps (two frames each), the drawn head runs ahead into a ceiling
        // (z 16.84 here, the hard sphere's centre limit). The old rule switched to the simulation's head whenever the way was blocked (a 0.39 m drop in one frame, then the tick steps); the
        // blocked head stops where the way is blocked, so it never moves more than the drawn head does.
        float[] simZ = [16.47f, 16.47f, 16.43f, 16.43f, 16.65f, 16.65f];
        float[] drawnZ = [16.45f, 16.73f, 16.83f, 16.92f, 16.88f, 16.83f];
        const float ceiling = 16.84f;
        float? lastNew = null, lastOld = null; float worstNew = 0f, worstOld = 0f;
        for (int i = 0; i < simZ.Length; i++)
        {
            var sim = new System.Numerics.Vector3(1f, 2f, simZ[i]); var drawn = new System.Numerics.Vector3(1f, 2f, drawnZ[i]);
            float way = MathF.Abs(drawnZ[i] - simZ[i]);
            float clear = drawnZ[i] <= ceiling ? way : MathF.Max(0f, ceiling - simZ[i]);
            float zNew = CameraBoom.BlockedHead(sim, drawn, clear).Z;
            float zOld = clear < way - 1e-3f ? sim.Z : drawn.Z;
            Assert.True(zNew <= ceiling + 1e-4f, $"frame {i}: the head above the ceiling");
            if (lastNew is { } a) worstNew = MathF.Max(worstNew, MathF.Abs(zNew - a));
            if (lastOld is { } b) worstOld = MathF.Max(worstOld, MathF.Abs(zOld - b));
            output.WriteLine($"frame {i}: sim {simZ[i]:F2} drawn {drawnZ[i]:F2}  blocked head {zNew:F2}  old {zOld:F2}");
            lastNew = zNew; lastOld = zOld;
        }
        Assert.True(worstNew <= 0.29f, $"the blocked head moved {worstNew:F2} m in a frame");
        Assert.True(worstOld >= 0.35f, $"the old switch moved only {worstOld:F2} m");
        // A free way: the drawn head; NaN: the drawn head too; no way: the drawn head (which is the simulation's).
        var s = new System.Numerics.Vector3(0f, 0f, 1f); var d = new System.Numerics.Vector3(0f, 0f, 1.5f);
        Assert.Equal(d, CameraBoom.BlockedHead(s, d, 0.5f));
        Assert.Equal(d, CameraBoom.BlockedHead(s, d, float.NaN));
        Assert.Equal(s, CameraBoom.BlockedHead(s, s, 0f));
        Assert.Equal(1.2f, CameraBoom.BlockedHead(s, d, 0.2f).Z, 4);
        Assert.Equal(1f, CameraBoom.BlockedHead(s, d, -3f).Z, 4);
    }
}

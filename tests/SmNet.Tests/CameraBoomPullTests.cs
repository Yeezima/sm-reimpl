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
        Assert.True(guard.HoldLengthIfClear(4.7f, 4.4f, 3.2f));
        Assert.Equal(3f, guard.Fraction * 4.4f, 3);
        // Blocked at 2.7 m, short of the held 3 m: no rescale (the fraction rides the line), and the step then cuts to the clear place as before, so the camera ends at the
        // same place while the cut counts only the guard's own move beyond the legs' pull.
        float riding = guard.Fraction;
        Assert.False(guard.HoldLengthIfClear(4.4f, 4.0f, 2.7f));
        Assert.Equal(riding, guard.Fraction);
        float before = guard.Fraction;
        guard.Step(2.7f / 4.0f, 2.7f / 4.0f, 4.0f, Dt, true);
        Assert.Equal(2.7f, guard.Fraction * 4.0f, 3);
        Assert.True((before - guard.Fraction) * 4.0f < 3f - 2.7f, "the guard's own cut is less than the held-place cut");
        // The line shrinks under the held place and is clear to its end: the guard lets go (fraction 1).
        Assert.True(guard.HoldLengthIfClear(4.0f, 2.5f, 2.5f));
        Assert.Equal(1f, guard.Fraction);
        // A fraction of 1, bad lengths or a NaN clear distance change nothing.
        Assert.False(guard.HoldLengthIfClear(2.5f, 2f, 2f));
        guard.Fraction = 0.5f;
        Assert.False(guard.HoldLengthIfClear(float.NaN, 2f, 9f));
        Assert.False(guard.HoldLengthIfClear(2f, 1f, float.NaN));
        Assert.Equal(0.5f, guard.Fraction);
        // An infinite clear distance (no collision world) holds.
        Assert.True(guard.HoldLengthIfClear(2f, 1.5f, float.PositiveInfinity));
        Assert.Equal(2f / 3f, guard.Fraction, 4);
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
}

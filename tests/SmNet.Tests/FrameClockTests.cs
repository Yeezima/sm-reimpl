using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>feel/flight-camera (player feel batch items 3 + 4): the steady frame clock the own draw and the client's tick schedule read (<see cref="FrameClock"/>).</summary>
public class FrameClockTests(ITestOutputHelper output)
{
    const double Frame = 1.0 / 60.0;

    [Theory]
    [InlineData(0.008, 1)]
    [InlineData(0.020, 2)]
    public void Constant_delta_against_a_jittered_real_clock_advances_evenly_and_stays_close(double jitter, int seed)
    {
        var rng = new Random(seed);
        var clock = new FrameClock();
        double t = 10.0;
        double last = clock.Step(t, Frame);
        double minRatio = double.MaxValue, maxRatio = double.MinValue, maxOffset = 0;
        for (int i = 1; i < 60 * 60; i++)
        {
            double real = t + i * Frame + (rng.NextDouble() * 2 - 1) * jitter;
            double v = clock.Step(real, Frame);
            double ratio = (v - last) / Frame;
            minRatio = Math.Min(minRatio, ratio); maxRatio = Math.Max(maxRatio, ratio);
            maxOffset = Math.Max(maxOffset, Math.Abs(real - v));
            Assert.True(v >= last, "never backwards");
            last = v;
        }
        output.WriteLine($"jitter ±{jitter * 1000:F0} ms: step {minRatio:F4}..{maxRatio:F4} x delta, |real - value| max {maxOffset * 1000:F1} ms");
        Assert.InRange(minRatio, 0.98 - 1e-9, 1.02 + 1e-9);
        Assert.InRange(maxRatio, 0.98 - 1e-9, 1.02 + 1e-9);
        Assert.True(maxOffset <= FrameClock.MaxOffsetSeconds + 1e-9);
    }

    [Fact]
    public void A_real_clock_running_one_percent_fast_is_followed_within_the_slew()
    {
        var clock = new FrameClock();
        double last = clock.Step(0, Frame), offset = 0;
        for (int i = 1; i < 60 * 30; i++)
        {
            double real = i * Frame * 1.01;
            double v = clock.Step(real, Frame);
            double ratio = (v - last) / Frame;
            Assert.InRange(ratio, 0.98 - 1e-9, 1.02 + 1e-9);
            last = v; offset = real - v;
        }
        output.WriteLine($"settled offset {offset * 1000:F2} ms");
        Assert.InRange(offset, -0.010, 0.010);
    }

    [Fact]
    public void A_stall_or_a_jump_is_taken_at_once()
    {
        var clock = new FrameClock();
        double v = 0;
        for (int i = 0; i < 60; i++) v = clock.Step(i * Frame, Frame);
        double stalled = 59 * Frame + 0.3;
        Assert.Equal(stalled, clock.Step(stalled, 0.3), 9);   // a stall: real and delta jump together
        double jumped = stalled + 0.3;
        Assert.Equal(jumped, clock.Step(jumped, Frame), 9);    // the real clock jumped with a small delta
        Assert.True(v < stalled);
    }

    [Fact]
    public void A_pause_stands_still_and_a_missing_delta_reads_the_real_clock()
    {
        var clock = new FrameClock();
        Assert.False(clock.Started);
        Assert.Equal(5.0, clock.Step(5.0, Frame));   // not started: the real clock
        double a = clock.Step(5.0, 0), b = clock.Step(5.0, 0);
        Assert.Equal(5.0, a); Assert.Equal(5.0, b);
        Assert.False(double.IsNaN(clock.Value));
        Assert.Equal(5.1, clock.Step(5.1, double.NaN), 9);   // NaN delta: the real clock
        Assert.Equal(5.2, clock.Step(5.2, -1), 9);           // negative: the real clock
        clock.Reset();
        Assert.False(clock.Started);
        Assert.Equal(7.0, clock.Step(7.0, Frame));
    }

    [Fact]
    public void A_near_pause_creeps_and_never_runs_ahead_of_the_limit()
    {
        // The developer tools' pause: Godot's delta is a thousandth of the frame while the scaled client clock stands still.
        var clock = new FrameClock();
        clock.Step(3.0, Frame);
        double v = 0;
        for (int i = 0; i < 6000; i++) { v = clock.Step(3.0, Frame * 0.001); Assert.False(double.IsNaN(v)); }
        Assert.InRange(v, 3.0, 3.0 + FrameClock.MaxOffsetSeconds + 1e-9);
        // Resume: back with the real clock, no burst (a step is at most the slew past the delta).
        double before = v, after = clock.Step(3.0 + Frame, Frame);
        Assert.True(after - before <= Frame * 1.02 + 1e-9);
    }
}

using SmNet;

namespace SmNet.Tests.Extras.MeleeOverhaul;

/// <summary>
/// melee-1221 repair g2 (review-1 R2): under the melee overhaul a strike's clip runs 1.5x as fast as match time, so the client's clip clocks (the own player's <see cref="OwnClipClock"/> and a
/// remote player's <see cref="ClipClock"/>) advance at that rate between ticks and snapshots; at 1x they draw exactly as before. Synthetic times only.
/// </summary>
public class MeleeClipClockTests
{
    const float Tick = 1f / 30f, Frame = 1f / 60f, Snapshot = 0.05f;

    /// <summary>The own clock at 60 fps over a clip whose predicted time steps <paramref name="clipRate"/> ticks of clip a tick: each frame's step of the drawn time.</summary>
    static List<float> OwnSteps(float clipRate, float clockRate)
    {
        var clock = new OwnClipClock();
        var steps = new List<float>();
        float last = float.NaN;
        for (int f = 0; f < 60; f++)
        {
            int tick = f / 2;
            float fraction = (f % 2) * 0.5f;
            float predicted = (tick + 1) * Tick * clipRate;
            float shown = clock.Step(1, predicted, fraction, Tick, 10f, rate: clockRate);
            if (f > 2) steps.Add(shown - last);
            last = shown;
        }
        return steps;
    }

    [Fact]
    public void The_own_clip_clock_runs_at_the_melee_clocks_rate()
    {
        var even = OwnSteps(1.5f, 1.5f);
        Assert.All(even, s => Assert.Equal(1.5f * Frame, s, 4));   // 25 ms of clip every 16.7 ms frame (before the repair: 16.7 and 33 ms in turn)
        var old = OwnSteps(1.5f, 1f);
        Assert.True(old.Max() - old.Min() > 0.01f, "the 1x clock on a 1.5x clip steps unevenly (the defect the rate repairs)");
        Assert.All(OwnSteps(1f, 1f), s => Assert.Equal(Frame, s, 4));   // faithful and Musou: unchanged
        // The rate's default is 1: the earlier call draws the same time.
        Assert.Equal(OwnClipClock.Time(0.5f, 0.3f, Tick, 1f), OwnClipClock.Time(0.5f, 0.3f, Tick, 1f, rate: 1f));
    }

    /// <summary>The remote clock at 60 fps fed a 1.5x clip by 20 Hz snapshots: each frame's step of the shown time after the first snapshots.</summary>
    static List<float> RemoteSteps(float clipRate, float clockRate)
    {
        var clock = new ClipClock();
        long key = ClipClock.Key(3, 1);
        var steps = new List<float>();
        float last = 0f;
        for (int i = 0; i < 120; i++)
        {
            float truth = i * Frame * clipRate;
            float raw = MathF.Floor(i * Frame / Snapshot) * Snapshot * clipRate;   // the clip time at the last snapshot instant
            float shown = clock.Step(key, raw, i == 0 ? 0f : Frame, 100f, clockRate);
            if (i > 30) steps.Add(shown - last);
            last = shown;
        }
        return steps;
    }

    [Fact]
    public void The_remote_clip_clock_runs_at_the_melee_clocks_rate()
    {
        var even = RemoteSteps(1.5f, 1.5f);
        Assert.All(even, s => Assert.InRange(s, 1.5f * Frame - 0.004f, 1.5f * Frame + 0.004f));
        var old = RemoteSteps(1.5f, 1f);
        Assert.True(old.Max() > 1.5f * Frame + 0.01f, $"the 1x clock on a 1.5x clip saws (largest step {old.Max():0.000} s)");
        Assert.All(RemoteSteps(1f, 1f), s => Assert.InRange(s, Frame - 0.004f, Frame + 0.004f));
    }
}

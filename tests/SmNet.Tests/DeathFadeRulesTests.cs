using SmClient.Looks;

namespace SmNet.Tests;

/// <summary>
/// Death screen redesign M2 (plan revision 2, section 4): <see cref="DeathFadeRules"/>. A death is simulated at 30 ticks a second (the respawn time left steps once a tick, as the own
/// record's does) and drawn at 60 frames a second.
/// </summary>
public class DeathFadeRulesTests
{
    const float Frame = 1f / 60f;

    /// <summary>Runs a death of <paramref name="total"/> seconds (time left per tick), then <paramref name="aliveSeconds"/> alive; returns (time since death, dead, alpha) per frame.</summary>
    static List<(float T, bool Dead, float Alpha)> Run(DeathFadeRules rules, float total, float aliveSeconds = 1.5f, float deadExtra = 0f, bool enabled = true)
    {
        var frames = new List<(float, bool, float)>();
        float t = 0f;
        while (t < total + deadExtra + aliveSeconds)
        {
            bool dead = t < total + deadExtra;
            float tick = MathF.Floor(t * 30f) / 30f;
            float left = MathF.Max(0f, total - tick);
            frames.Add((t, dead, rules.Step(enabled, dead, left, Frame)));
            t += Frame;
        }
        return frames;
    }

    [Theory]
    [InlineData(5f, 2f)]   // the normal 5 s respawn: 2 s fade out
    [InlineData(3f, 1f)]   // Rapid Deployment's 3 s: 1 s (the owner's rule)
    [InlineData(2.2f, 0.5f)]
    [InlineData(8f, 2f)]
    public void The_fade_out_is_total_minus_two_clamped(float total, float fadeOut) => Assert.Equal(fadeOut, DeathFadeRules.FadeOutFor(total), 4);

    [Theory]
    [InlineData(5f)]
    [InlineData(3f)]
    public void It_starts_on_time_is_black_at_the_respawn_and_fades_in_over_one_second(float total)
    {
        var rules = new DeathFadeRules();
        var frames = Run(rules, total);
        float fadeOut = DeathFadeRules.FadeOutFor(total);
        // Clear until the fade out begins (within a tick), then rising without a step bigger than a frame's share (no 30 Hz staircase).
        Assert.All(frames.Where(f => f.Dead && f.T < total - fadeOut - 1f / 30f), f => Assert.Equal(0f, f.Alpha, 3));
        var during = frames.Where(f => f.Dead && f.T >= total - fadeOut).ToList();
        for (int i = 1; i < during.Count; i++) Assert.True(during[i].Alpha - during[i - 1].Alpha <= Frame / fadeOut * 1.6f + 1e-4f, $"step at {during[i].T:F3}: {during[i - 1].Alpha:F3} -> {during[i].Alpha:F3}");
        // Half way through the fade out, half black (within a tick's worth).
        var half = frames.First(f => f.T >= total - fadeOut / 2f);
        Assert.InRange(half.Alpha, 0.5f - (1f / 30f) / fadeOut - 0.02f, 0.5f + (1f / 30f) / fadeOut + 0.02f);
        // Black on the last dead frame (time left 0).
        Assert.Equal(1f, frames.Last(f => f.Dead).Alpha, 3);
        // Fade in: linear over 1 s from the first alive frame.
        var alive = frames.Where(f => !f.Dead).ToList();
        Assert.InRange(alive.First(f => f.T >= total + 0.5f - 1e-4f).Alpha, 0.47f, 0.53f);
        Assert.Equal(0f, alive.First(f => f.T >= total + 1.0f + Frame).Alpha, 3);
    }

    [Fact]
    public void A_late_respawn_holds_black_and_a_long_hold_falls_back_to_the_death_screen()
    {
        var rules = new DeathFadeRules();
        // Respawn a tick late: still black.
        var late = Run(rules, 5f, deadExtra: 1f / 30f);
        Assert.Equal(1f, late.Last(f => f.Dead).Alpha, 3);
        // Held dead 3 s past the time (match end, a held respawn): black for 1.5 s, then back to clear within 0.3 s, and clear for the rest.
        rules.Reset();
        var held = Run(rules, 5f, aliveSeconds: 0f, deadExtra: 3f);
        Assert.Equal(1f, held.First(f => f.T >= 5f + 1.4f).Alpha, 3);
        Assert.Equal(0f, held.First(f => f.T >= 5f + DeathFadeRules.HoldSeconds + DeathFadeRules.GuardFadeSeconds + 0.05f).Alpha, 3);
        Assert.Equal(0f, held.Last().Alpha, 3);
    }

    [Fact]
    public void An_early_respawn_fades_in_from_where_it_stood()
    {
        var rules = new DeathFadeRules();
        float a = 0f;
        // 5 s death, respawned 1 s early (half way through the 2 s fade out).
        for (float t = 0f; t < 4f; t += Frame) a = rules.Step(true, true, MathF.Max(0f, 5f - MathF.Floor(t * 30f) / 30f), Frame);
        Assert.InRange(a, 0.45f, 0.55f);
        int frames = 0;
        while (rules.Step(true, false, 0f, Frame) > 0f) frames++;
        Assert.InRange(frames * Frame, a - 0.05f, a + 0.05f);   // half the alpha: half the second
    }

    [Fact]
    public void Short_deaths_are_cuts()
    {
        // DEPLOY / round start: a death of one tick with the full timer: never visible.
        var rules = new DeathFadeRules();
        Assert.Equal(0f, rules.Step(true, true, 5f, Frame));
        Assert.Equal(0f, rules.Step(true, false, 0f, Frame));
        // A whole respawn time under 0.5 s (instant respawn): never visible.
        foreach (var f in Run(new DeathFadeRules(), 0.3f)) Assert.Equal(0f, f.Alpha);
    }

    [Fact]
    public void Switched_off_it_is_clear_at_once()
    {
        var rules = new DeathFadeRules();
        for (float t = 0f; t < 4.9f; t += Frame) rules.Step(true, true, MathF.Max(0f, 5f - MathF.Floor(t * 30f) / 30f), Frame);
        Assert.True(rules.Alpha > 0.9f);
        Assert.Equal(0f, rules.Step(false, true, 0.1f, Frame));   // connection lost, match ended, a mode's own screen
        Assert.All(Run(new DeathFadeRules(), 5f, enabled: false), f => Assert.Equal(0f, f.Alpha));
    }

    [Fact]
    public void A_longer_timer_mid_death_fades_back_at_most_four_a_second()
    {
        var rules = new DeathFadeRules();
        float a = 0f;
        for (float t = 0f; t < 4.5f; t += Frame) a = rules.Step(true, true, MathF.Max(0f, 5f - MathF.Floor(t * 30f) / 30f), Frame);
        Assert.True(a > 0.7f);
        // The server sets 5 s again (the formula says 0): back down no faster than 4 a second.
        float b = rules.Step(true, true, 5f, Frame);
        Assert.Equal(a - DeathFadeRules.BackPerSecond * Frame, b, 3);
    }
}

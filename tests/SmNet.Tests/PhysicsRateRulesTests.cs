using System.Collections.Generic;
using SmClient.Physics;
using Xunit;

namespace SmNet.Tests;

/// <summary>perf-1221 P6 g2 (owner card, 2026-12-21: "Make 30 + smoothing default"): the client's physics rate and smoothing, read from its arguments.</summary>
public class PhysicsRateRulesTests
{
    static Dictionary<string, string?> Args(params (string Key, string? Value)[] pairs)
    {
        var d = new Dictionary<string, string?>();
        foreach (var (k, v) in pairs) d[k] = v;
        return d;
    }

    [Fact]
    public void The_default_is_30_steps_a_second_with_interpolation()
    {
        var plan = PhysicsRateRules.Read(Args());
        Assert.Equal(30, plan.Ticks);
        Assert.True(plan.Interpolate);
        Assert.Null(plan.Error);
    }

    [Fact]
    public void Physics_ticks_60_is_the_old_behaviour_without_interpolation()
    {
        var plan = PhysicsRateRules.Read(Args(("physics-ticks", "60")));
        Assert.Equal(60, plan.Ticks);
        Assert.False(plan.Interpolate);
        Assert.Null(plan.Error);
    }

    [Theory]
    [InlineData("20", 20, true)]
    [InlineData("45", 45, true)]
    [InlineData("120", 120, false)]
    [InlineData(" 30 ", 30, true)]
    public void A_rate_below_60_interpolates_and_60_or_more_does_not(string text, int ticks, bool interpolate)
    {
        var plan = PhysicsRateRules.Read(Args(("physics-ticks", text)));
        Assert.Equal(ticks, plan.Ticks);
        Assert.Equal(interpolate, plan.Interpolate);
    }

    [Theory]
    [InlineData("on", 60, true)]
    [InlineData(null, 60, true)]
    [InlineData("off", 30, false)]
    [InlineData("OFF", 30, false)]
    public void Physics_interpolation_on_or_off_overrides_the_rate_s_choice(string? value, int ticks, bool interpolate)
    {
        var plan = PhysicsRateRules.Read(Args(("physics-ticks", ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("physics-interpolation", value)));
        Assert.Equal(ticks, plan.Ticks);
        Assert.Equal(interpolate, plan.Interpolate);
        Assert.Null(plan.Error);
    }

    [Theory]
    [InlineData("9")]
    [InlineData("241")]
    [InlineData("fast")]
    [InlineData("")]
    public void A_bad_rate_keeps_the_default_and_says_why(string text)
    {
        var plan = PhysicsRateRules.Read(Args(("physics-ticks", text)));
        Assert.Equal(PhysicsRateRules.DefaultTicks, plan.Ticks);
        Assert.True(plan.Interpolate);
        Assert.Contains("--physics-ticks", plan.Error);
    }

    [Fact]
    public void A_bad_interpolation_word_keeps_the_rate_s_choice_and_says_why()
    {
        var plan = PhysicsRateRules.Read(Args(("physics-interpolation", "maybe")));
        Assert.True(plan.Interpolate);
        Assert.Contains("--physics-interpolation", plan.Error);
    }

    [Fact]
    public void The_log_line_names_rate_and_interpolation()
    {
        Assert.Equal("physics: 30 steps a second, interpolation on (physics bodies only); --physics-ticks 60 for the old 60 without interpolation",
                     PhysicsRateRules.Describe(PhysicsRateRules.Read(Args())));
        Assert.Equal("physics: 60 steps a second, interpolation off; --physics-ticks 60 for the old 60 without interpolation",
                     PhysicsRateRules.Describe(PhysicsRateRules.Read(Args(("physics-ticks", "60")))));
    }
}

using SmClient;
using SmMapmaker;
using Xunit;
using Q = SmClient.CustomMapLightingGates.Quality;

namespace SmMapmaker.Tests;

/// <summary>
/// The custom-map lighting gate table (client/Extras/Mapmaker/CustomMapLightingGates.cs, engine-free; review-1 S1, lead 65 ruling 2026-12-21): per lighting preset and renderer,
/// which of the map's costly effects a player keeps. SDFGI is held at every preset, as on the Classic maps.
/// </summary>
public sealed class CustomMapLightingGatesTests
{
    public static TheoryData<Q, bool> Every()
    {
        var d = new TheoryData<Q, bool>();
        foreach (var q in Enum.GetValues<Q>()) { d.Add(q, false); d.Add(q, true); }
        return d;
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void Sdfgi_is_held_at_every_preset_on_both_renderers_as_on_the_Classic_maps(Q q, bool compat)
    {
        Assert.False(CustomMapLightingGates.Allowed(q, compat)["sdfgi_enabled"], $"SDFGI must stay off at {q}{(compat ? " (Compatibility)" : "")}: MultiMesh walls vanish on Godot 4.7.2");
    }

    [Theory]
    [InlineData(Q.Off, false, "")]
    [InlineData(Q.Low, false, "ssao glow")]
    [InlineData(Q.Medium, false, "ssao glow ssil ssr volumetric_fog")]
    [InlineData(Q.High, false, "ssao glow ssil ssr volumetric_fog")]
    [InlineData(Q.Off, true, "")]
    [InlineData(Q.Low, true, "glow")]
    [InlineData(Q.Medium, true, "glow")]
    [InlineData(Q.High, true, "glow")]
    public void Each_preset_keeps_exactly_these_effects(Q q, bool compat, string expected)
    {
        var on = CustomMapLightingGates.Allowed(q, compat).Where(kv => kv.Value).Select(kv => kv.Key.Replace("_enabled", "")).OrderBy(k => k, StringComparer.Ordinal);
        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderBy(k => k, StringComparer.Ordinal), on);
    }

    [Fact]
    public void The_table_decides_exactly_its_six_effects_and_each_is_a_map_lighting_switch()
    {
        foreach (var q in Enum.GetValues<Q>())
            Assert.Equal(CustomMapLightingGates.Effects.OrderBy(k => k, StringComparer.Ordinal), CustomMapLightingGates.Allowed(q, false).Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var key in CustomMapLightingGates.Effects)
            Assert.Equal(LightingKind.Bool, MapLighting.EnvironmentSetting(key)?.Kind);
        Assert.Equal([0, 1, 2, 3], Enum.GetValues<Q>().Select(q => (int)q));   // the values of MapLightingView.LightingPreset, which the client casts
    }
}

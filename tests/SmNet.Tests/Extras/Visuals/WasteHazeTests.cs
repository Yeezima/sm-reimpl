using SmClient.Extras.Visuals;

namespace SmNet.Tests.Extras.Visuals;

/// <summary>
/// waste-haze-1217 (owner card 2026-12-17): on Waste Management (<c>mp_tdm_01</c>) the effective Distance haze part is off; the saved toggles, every other
/// part and every other map are unchanged, and the next map resolves from the saved toggles again.
/// </summary>
public class WasteHazeTests
{
    [Theory]
    [InlineData("mp_tdm_01")]
    [InlineData("MP_TDM_01")]
    [InlineData("Mp_Tdm_01")]
    public void Waste_Management_is_excluded_by_its_exact_internal_name_in_any_case(string map)
    {
        Assert.True(VisualStyleRules.HazeExcluded(map));
        Assert.False(VisualStyleRules.ForMap(VisualToggles.All, map)[VisualPart.DistanceHaze]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mp_tdm_02")]
    [InlineData("mp_tdm_010")]
    [InlineData("mp_tdm_01b")]
    [InlineData("mp_tdm_0")]
    [InlineData("xmp_tdm_01")]
    [InlineData("mp_tdm_01/extra")]
    [InlineData("mp_ctf_01")]
    [InlineData("cp_map_01")]
    [InlineData("Waste Management")]
    public void Other_maps_and_near_names_keep_the_haze(string? map)
    {
        Assert.False(VisualStyleRules.HazeExcluded(map));
        Assert.Equal(VisualToggles.All, VisualStyleRules.ForMap(VisualToggles.All, map));
        Assert.Equal(VisualToggles.Defaults, VisualStyleRules.ForMap(VisualToggles.Defaults, map));
    }

    [Fact]
    public void Only_the_haze_part_changes_on_Waste_Management()
    {
        foreach (var saved in new[] { VisualToggles.All, VisualToggles.Defaults, VisualToggles.All.With(VisualPart.Atmosphere, false).With(VisualPart.SmogSky, false) })
        {
            var live = VisualStyleRules.ForMap(saved, VisualStyleRules.HazeFreeMap);
            foreach (var part in Enum.GetValues<VisualPart>())
                Assert.Equal(part == VisualPart.DistanceHaze ? false : saved[part], live[part]);
        }
    }

    [Fact]
    public void Switch_requested_on_and_off_both_resolve_off_on_Waste_Management()
    {
        var on = VisualToggles.All;
        var off = VisualToggles.All.With(VisualPart.DistanceHaze, false);
        Assert.False(VisualStyleRules.ForMap(VisualStyleRules.Live(VisualStyle.Enhanced, on), "mp_tdm_01")[VisualPart.DistanceHaze]);
        Assert.False(VisualStyleRules.ForMap(VisualStyleRules.Live(VisualStyle.Enhanced, off), "mp_tdm_01")[VisualPart.DistanceHaze]);
        Assert.Equal(VisualStyleRules.ForMap(VisualStyleRules.Live(VisualStyle.Enhanced, on), "mp_tdm_01"),
            VisualStyleRules.ForMap(VisualStyleRules.Live(VisualStyle.Enhanced, off), "mp_tdm_01"));
    }

    [Fact]
    public void Today_s_look_stays_empty_on_every_map()
    {
        Assert.Equal(VisualToggles.None, VisualStyleRules.ForMap(VisualStyleRules.Live(VisualStyle.Today, VisualToggles.All), "mp_tdm_01"));
        Assert.Equal(VisualToggles.None, VisualStyleRules.ForMap(VisualStyleRules.Live(VisualStyle.Today, VisualToggles.All), "mp_tdm_02"));
    }

    [Fact]
    public void Rotation_away_and_back_keeps_the_saved_choice()
    {
        var savedOn = VisualToggles.Defaults;   // Distance haze on (the default)
        var savedOff = VisualToggles.Defaults.With(VisualPart.DistanceHaze, false);
        Assert.True(savedOn[VisualPart.DistanceHaze]);
        foreach (var (saved, expectElsewhere) in new[] { (savedOn, true), (savedOff, false) })
        {
            var before = saved;
            string[] rotation = ["mp_tdm_02", "mp_tdm_01", "mp_tdm_02", "mp_tdm_01", "mp_ctf_01"];
            foreach (var map in rotation)
            {
                var live = VisualStyleRules.ForMap(VisualStyleRules.Live(VisualStyle.Enhanced, saved), map);
                Assert.Equal(map == "mp_tdm_01" ? false : expectElsewhere, live[VisualPart.DistanceHaze]);
                Assert.Equal(before, saved);   // the saved toggles are never written
            }
        }
    }

    [Fact]
    public void The_live_parts_resolve_through_the_map_rule_and_the_saved_settings_are_not_written()
    {
        string state = DeathFadeLayersTests.Src("Extras", "Visuals", "VisualsState.cs");
        Assert.Contains("VisualStyleRules.ForMap(unmapped, map)", state);
        Assert.Contains("_live = live;", state);
        Assert.Contains("haze off on this map (Waste Management)", state);   // the visuals log line says why the part is off
        Assert.DoesNotContain("VisualSettings.Toggles =", state);
        string rig = DeathFadeLayersTests.Src("Extras", "Visuals", "VisualsRig.cs");
        Assert.Contains("if (live[VisualPart.DistanceHaze])", rig);   // no FarHaze node (and no footprint build) when the part resolves off
    }
}

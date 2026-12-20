using SmClient.Extras.Visuals;

namespace SmNet.Tests.Extras.Visuals;

/// <summary>
/// fog-glow-1218 T1 (owner cards 2026-12-18 and 2026-12-19, "Five plus Chem Refinery"; grew from waste-haze-1217's Waste Management only): on the six
/// enclosed maps the effective Distance haze part is off; the saved toggles, every other part and every other map are unchanged, and the next map resolves
/// from the saved toggles again. playtest-fixes-1221 H1 (owner 2026-12-21, "remove the haze on the wall on the prison yard map"): the Mapmaker map Prison Yard
/// (<c>cm_prison_yard</c>) joins the list; every other Mapmaker map keeps the haze.
/// </summary>
[Collection(VisualSettingsFile.Name)]
public sealed class EnclosedHazeTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "sm-enclosed-haze-" + Guid.NewGuid().ToString("N"));

    public EnclosedHazeTests()
    {
        Directory.CreateDirectory(_dir);
        VisualSettings.PathOverride = Path.Combine(_dir, VisualSettings.FileName);
        VisualSettings.Reset();
    }

    public void Dispose()
    {
        VisualSettings.PathOverride = null;
        VisualSettings.Reset();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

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
    [InlineData("mp_tdm_01")]
    [InlineData("mp_tdm_09")]
    [InlineData("mp_tdm_11")]
    [InlineData("mp_tdm_18")]
    [InlineData("mp_dlc2_map4")]
    [InlineData("mp_dlc2_map1")]
    [InlineData("MP_DLC2_MAP4")]
    [InlineData(" mp_tdm_18 ")]
    [InlineData("cm_prison_yard")]
    [InlineData("CM_PRISON_YARD")]
    public void Every_enclosed_map_resolves_the_haze_off(string map)
    {
        Assert.True(VisualStyleRules.HazeExcluded(map));
        Assert.Equal(VisualToggles.All.With(VisualPart.DistanceHaze, false), VisualStyleRules.ForMap(VisualToggles.All, map));
    }

    [Fact]
    public void The_haze_free_set_is_the_owner_s_six_maps_and_Prison_Yard()
    {
        // Pinned so an edit of the list is deliberate (owner card 2026-12-19: Waste Management, Manufactorum, Basilica, Hab Center, Dome Mechanicus, Chem Refinery;
        // owner 2026-12-21: the Mapmaker map Prison Yard).
        Assert.Equal(new[] { "cm_prison_yard", "mp_dlc2_map1", "mp_dlc2_map4", "mp_tdm_01", "mp_tdm_09", "mp_tdm_11", "mp_tdm_18" },
            VisualStyleRules.HazeFreeMaps.Order(StringComparer.Ordinal).ToArray());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mp_tdm_02")]
    [InlineData("mp_tdm_17")]
    [InlineData("mp_dlc1_map1")]
    [InlineData("mp_dlc1_map2")]
    [InlineData("mp_dlc2_map2")]
    [InlineData("mp_dlc2_map3")]
    [InlineData("cm_arena_b")]
    [InlineData("cm_other_arena")]
    [InlineData("cm_prison_yard_2")]
    [InlineData("cm_prison")]
    [InlineData("Prison Yard")]
    [InlineData("wf_a1")]
    [InlineData("mp_tdm_110")]
    [InlineData("mp_tdm_11b")]
    [InlineData("mp_dlc2_map")]
    [InlineData("Manufactorum")]
    [InlineData("Chem Refinery")]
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
    public void Only_the_haze_part_changes_on_an_enclosed_map()
    {
        foreach (var saved in new[] { VisualToggles.All, VisualToggles.Defaults, VisualToggles.All.With(VisualPart.Atmosphere, false).With(VisualPart.SmogSky, false) })
        {
            foreach (var map in VisualStyleRules.HazeFreeMaps)
            {
                var live = VisualStyleRules.ForMap(saved, map);
                foreach (var part in Enum.GetValues<VisualPart>())
                    Assert.Equal(part == VisualPart.DistanceHaze ? false : saved[part], live[part]);
            }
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rotation_away_and_back_keeps_the_saved_file_and_choice(bool savedHaze)
    {
        // The saved file as the OPTIONS row writes it, then the resolution VisualsState.Resolve does at each map load, map after map.
        VisualSettings.Set(VisualPart.DistanceHaze, !savedHaze);
        VisualSettings.Set(VisualPart.DistanceHaze, savedHaze);
        string file = VisualSettings.PathOverride!;
        byte[] before = File.ReadAllBytes(file);
        var stamp = File.GetLastWriteTimeUtc(file);
        string[] rotation = ["mp_tdm_02", "mp_tdm_01", "mp_tdm_17", "MP_TDM_09", "mp_dlc2_map2", "mp_dlc2_map1", "cm_prison_yard", "cm_arena_b"];
        foreach (var map in rotation)
        {
            VisualSettings.Reset();   // read back from the file, as a fresh run would
            var live = VisualStyleRules.ForMap(VisualStyleRules.Live(VisualStyle.Enhanced, VisualSettings.Toggles), map);
            Assert.Equal(!VisualStyleRules.HazeExcluded(map) && savedHaze, live[VisualPart.DistanceHaze]);
            Assert.Equal(savedHaze, VisualSettings.Get(VisualPart.DistanceHaze));
            Assert.Equal(before, File.ReadAllBytes(file));
        }
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(file));
    }

    [Fact]
    public void The_map_load_resolves_with_its_name_and_a_later_resolve_without_one_keeps_that_map()
    {
        string view = DeathFadeLayersTests.Src("Extras", "Visuals", "NetworkView.Visuals.cs");
        Assert.Contains("VisualsState.Resolve(name);", view);
        string state = DeathFadeLayersTests.Src("Extras", "Visuals", "VisualsState.cs");
        Assert.Contains("if (map is not null) _map = map;", state);
        Assert.Contains("VisualStyleRules.ForMap(unmapped, _map)", state);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(state, @"\bResolve\(null\)"));   // the lazy first use in Live only
    }

    [Fact]
    public void The_live_parts_resolve_through_the_map_rule_and_the_saved_settings_are_not_written()
    {
        string state = DeathFadeLayersTests.Src("Extras", "Visuals", "VisualsState.cs");
        Assert.Contains("VisualStyleRules.ForMap(unmapped, _map)", state);
        Assert.Contains("_live = live;", state);
        Assert.Contains("haze off on this map (enclosed)", state);   // the visuals log line says why the part is off
        foreach (string writer in new[] { "VisualSettings.Set(", ".Restore(", "SaveNow(", "VisualSettings.Style =", "VisualSettings.LowPoly =" })
            Assert.DoesNotContain(writer, state);   // resolving a map never writes the saved settings
        string rig = DeathFadeLayersTests.Src("Extras", "Visuals", "VisualsRig.cs");
        Assert.Contains("if (live[VisualPart.DistanceHaze])", rig);   // no FarHaze node (and no footprint build) when the part resolves off
    }
}

using SmContent.Extras.LowPoly;

namespace SmNet.Tests.Extras.LowPoly;

/// <summary>
/// lowpoly-mode-1213 B1: what the low-poly look keeps and drops (the brief's gameplay essentials kept: tracers, flashes, explosions, grenades and their glow,
/// Seize beams, pickups, flamer and melta, hit sparks, the plasma charge; decorative smoke, casings, eye and power-weapon glows, gore and ambient effects off),
/// the setting's resolution and the parts' words. Effect names are the effects package's own names as the spike's log listed them.
/// </summary>
public sealed class LowPolyRulesTests
{
    [Theory]
    // gameplay essentials and hit feedback (owner: "Keep hit sparks")
    [InlineData("bolter_muzzle")]
    [InlineData("chaos_bolter_muzzle")]
    [InlineData("plasma_gun_muzzle")]
    [InlineData("lascannon_secondary_muzzle")]
    [InlineData("bolt_pistol_tracer")]
    [InlineData("csm_bolt_pistol_tracer")]
    [InlineData("plasma_gun_tracer")]
    [InlineData("plasma_gun_charged_trail")]
    [InlineData("plasma_charging")]
    [InlineData("plasma_charging_ready")]
    [InlineData("hit_ranged_armour_generic")]
    [InlineData("sm_armor_dmg")]
    [InlineData("bolter_dmg_stone")]
    [InlineData("plasma_gun_dmg_stone")]
    [InlineData("lascannon_blast_dmg_metal")]
    [InlineData("chaos_frag_grenade_explosion")]
    [InlineData("frag_grenade_innate")]          // the grenade's glow in flight
    [InlineData("chaos_frag_grenade_innate")]
    [InlineData("blind_grenade_explosion")]
    [InlineData("smoke_grenade_cloud")]          // the smoke grenade's cloud stays (gameplay: it blocks sight)
    [InlineData("pickup_grenades")]
    [InlineData("jumppack_thrust")]
    [InlineData("chaos_jumppack_thrust")]
    [InlineData("jumppack_apex_combo")]
    [InlineData("melta_gun_innate_beam")]
    [InlineData("flamer_stream")]
    [InlineData("seize_point_beam")]
    [InlineData("power_flash_cloud")]            // the spike's substring rule read "ash" inside "flash": words are matched whole now
    public void Gameplay_essentials_and_hit_sparks_play(string name)
    {
        var d = LowPolyRules.Effect(name, ambient: false);
        Assert.True(d.Keep, $"{name}: {d.Why}");
    }

    [Theory]
    [InlineData("shell_casing")]
    [InlineData("bolter_smoke")]
    [InlineData("bolt_pistol_smoke")]
    [InlineData("csm_mp_eye_meleehammer")]       // the Chaos eye glows
    [InlineData("csm_mp_eye_lascannon")]
    [InlineData("lascannon_led_red")]            // the weapons' idle lights
    [InlineData("lascannon_led_green")]
    [InlineData("thunderhammer_innate_side")]    // the power weapons' glows
    [InlineData("thunderhammer_idle_light")]
    [InlineData("chainaxe_idle")]
    [InlineData("plasma_pistol_innate")]
    [InlineData("amb_sparks_frequent_dust")]
    [InlineData("blood_spurt_large")]
    [InlineData("gore_chunk")]
    [InlineData("steam_vent")]
    public void Decorative_effects_are_dropped(string name)
    {
        var d = LowPolyRules.Effect(name, ambient: false);
        Assert.False(d.Keep, name);
        Assert.StartsWith("decorative", d.Why);
    }

    [Theory]
    [InlineData("amb_sparks_frequent")]
    [InlineData("frag_grenade_explosion")]   // even an essential name: a map's looping decoration is ambient
    [InlineData("fake_spotlight")]
    public void Every_ambient_map_effect_is_dropped(string name)
    {
        Assert.False(LowPolyRules.Effect(name, ambient: true).Keep);
    }

    [Fact]
    public void An_unknown_effect_plays()
    {
        Assert.True(LowPolyRules.Effect("something_new", false).Keep);
        Assert.True(LowPolyRules.Effect("", false).Keep);
    }

    [Fact]
    public void Data_decals_are_dropped_but_glow_decals_stay_and_effect_lights_go_out_only_with_the_light_part()
    {
        Assert.False(LowPolyRules.DecalKept(additive: false));
        Assert.True(LowPolyRules.DecalKept(additive: true));
        Assert.Equal(0, LowPolyRules.EffectLights(6, LowPolyParts.All));
        Assert.Equal(0, LowPolyRules.EffectLights(6, LowPolyParts.Light));
        Assert.Equal(6, LowPolyRules.EffectLights(6, LowPolyParts.Mesh | LowPolyParts.Flat | LowPolyParts.Fx));
        Assert.Equal(6, LowPolyRules.EffectLights(6, LowPolyParts.None));
    }

    [Theory]
    [InlineData(false, null, false, false)]
    [InlineData(true, null, false, true)]
    [InlineData(false, "on", false, true)]    // the test aid wins over the saved choice
    [InlineData(true, "off", false, false)]
    [InlineData(true, "maybe", false, true)]  // an unknown value: the saved choice
    [InlineData(true, null, true, false)]     // a bot or a headless client never builds it
    [InlineData(true, "on", true, false)]
    public void The_setting_resolves(bool saved, string? arg, bool bot, bool expected)
    {
        var (on, why) = LowPolyRules.Resolve(saved, arg, bot);
        Assert.Equal(expected, on);
        Assert.False(string.IsNullOrWhiteSpace(why));
    }

    [Fact]
    public void The_parts_read_from_words()
    {
        var unknown = new List<string>();
        Assert.Equal(LowPolyParts.All, LowPolyRules.ParseParts(null, unknown));
        Assert.Equal(LowPolyParts.All, LowPolyRules.ParseParts("all", unknown));
        Assert.Equal(LowPolyParts.Light, LowPolyRules.ParseParts("light", unknown));
        Assert.Equal(LowPolyParts.Mesh | LowPolyParts.Fx, LowPolyRules.ParseParts(" mesh , FX ", unknown));
        Assert.Empty(unknown);
        Assert.Equal(LowPolyParts.Flat, LowPolyRules.ParseParts("flat,shiny", unknown));
        Assert.Equal(["shiny"], unknown);
        Assert.Equal("mesh, flat, light, fx", LowPolyRules.Describe(LowPolyParts.All));
        Assert.Equal("none", LowPolyRules.Describe(LowPolyParts.None));
    }

    [Theory]
    [InlineData(1000, false, false, true)]
    [InlineData(11, false, false, false)]   // a few quads: kept as they are
    [InlineData(1000, true, false, false)]  // a grate or fence: its see-through pattern follows the UVs
    [InlineData(1000, false, true, false)]  // blend shapes
    public void Which_meshes_are_simplified(int triangles, bool cutOut, bool blend, bool expected) =>
        Assert.Equal(expected, LowPolyRules.Simplifies(triangles, cutOut, blend));

    [Theory]
    [InlineData("mp_dlc1_map2", "mp_TallRail_90corner", 0, true)]
    [InlineData("MP_DLC1_MAP2", "mp_tallrail_90corner", 0, true)]
    [InlineData("mp_dlc1_map2", "mp_TallRail_90corner", 1, false)]
    [InlineData("mp_dlc1_map2", "mp_TallRail_5m", 0, false)]
    [InlineData("mp_dlc1_map2", "mp_TallRail_90corner_trim", 0, false)]
    [InlineData("mp_dlc1_map1", "mp_TallRail_90corner", 0, false)]
    public void Geometry_retention_matches_the_authored_rail_block_only(string sourceMap, string meshName, int block, bool expected) =>
        Assert.Equal(expected, LowPolyRules.KeepsAuthoredMapMesh(sourceMap, meshName, block));

    [Fact]
    public void A_skipped_ghost_and_a_cutout_override_do_not_share_the_same_twin_as_the_lit_mesh()
    {
        var lit = new LowPolyMeshVariant(42, Skinned: true, Simplify: true, Flat: true, Lit: true, CutOut: false);
        var ghost = lit with { Lit = false };
        var cutout = lit with { CutOut = true };
        var twins = new Dictionary<LowPolyMeshVariant, string?> { [ghost] = null, [cutout] = "exact" };
        Assert.False(twins.ContainsKey(lit));
        twins[lit] = "simplified";
        Assert.Equal("exact", twins[cutout]);
        Assert.Equal("simplified", twins[lit]);
    }

    [Fact]
    public void Targets_are_a_whole_number_of_triangles_and_skinned_meshes_keep_more()
    {
        Assert.Equal(600, LowPolyRules.TargetIndices(3000, skinned: false));   // 1000 triangles at 0.20
        Assert.Equal(1050, LowPolyRules.TargetIndices(3000, skinned: true));   // at 0.35
        Assert.Equal(3, LowPolyRules.TargetIndices(3, skinned: false));
        Assert.Equal(0, LowPolyRules.TargetIndices(3001, false) % 3);
    }

    [Fact]
    public void The_simplifier_cap_lies_inside_the_shape_tolerance_and_both_stop_at_their_metre_caps()
    {
        // lowpoly-shapes-1218: the error cap and the check's tolerance replace B1's level pick (meshoptimizer's levels and half the box side)
        Assert.Equal(0.06f, LowPolyRules.SimplifyMaxError(150f, skinned: false), 4);   // a map piece 150 m across: the metre cap
        Assert.Equal(0.15f, LowPolyRules.ShapeTolerance(150f, skinned: false), 4);
        Assert.Equal(0.02f, LowPolyRules.SimplifyMaxError(2f, skinned: true), 4);      // a character piece 2 m tall: 1 % of it
        Assert.Equal(0.04f, LowPolyRules.ShapeTolerance(2f, skinned: true), 4);
        Assert.Equal(0.002f, LowPolyRules.SimplifyMaxError(0.2f, skinned: false), 5);  // a small piece: its share
        Assert.Equal(0f, LowPolyRules.SimplifyMaxError(-1f, skinned: false));
        foreach (float e in new[] { 0.1f, 1f, 5f, 20f, 300f })
            foreach (bool skinned in new[] { false, true })
                Assert.True(LowPolyRules.SimplifyMaxError(e, skinned) < LowPolyRules.ShapeTolerance(e, skinned));
    }
}

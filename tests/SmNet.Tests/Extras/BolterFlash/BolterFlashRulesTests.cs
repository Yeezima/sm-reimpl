using SmClient.Extras.BolterFlash;
using SmSim;

namespace SmNet.Tests;

/// <summary>b4-bolter-flash (owner 2026-12-05): the loyalist bolt weapons' yellow flash, engine-free (client/Extras/BolterFlash/BolterFlashRules.cs).</summary>
public class BolterFlashRulesTests
{
    [Theory]
    [InlineData("sm_mp_ranged_bolter", "bolter_muzzle", 1f)]
    [InlineData("sm_mp_ranged_bolter_gold", "bolter_muzzle", 1f)]
    [InlineData("sm_mp_pistol_bolter", "bolter_muzzle", 1f)]
    [InlineData("sm_mp_pistol_bolt_pistol", "bolt_pistol_muzzle", 1f)]
    [InlineData("sm_mp_pistol_bolt_pistol_devastator", "bolt_pistol_muzzle", 1f)]
    [InlineData("sm_mp_ranged_sniper_rifle", "stalker_pattern_bolter_muzzle", 1.15f)]
    [InlineData("sm_mp_exotic_heavy_bolter", "heavy_bolter_muzzle", 1.5f)]
    public void The_four_loyalist_flashes_take_the_owners_sizes_against_the_bolter(string wargear, string effect, float factor)
    {
        Assert.Equal(factor, BolterFlashRules.Factor(wargear, effect));
    }

    [Theory]
    [InlineData("csm_mp_ranged_bolter", "chaos_bolter_muzzle")]
    [InlineData("csm_mp_ranged_sniper_rifle", "chaos_stalker_muzzle")]
    [InlineData("csm_mp_exotic_heavy_bolter", "chaos_heavy_bolter_muzzle")]
    [InlineData("csm_mp_pistol_bolt_pistol", "chaos_bolter_muzzle")]
    [InlineData("csm_mp_ranged_bolter", "bolter_muzzle")]                 // a Chaos file never changes, whatever it names
    [InlineData("sm_mp_ranged_storm_bolter", "storm_bolter_muzzle")]      // not one of the four
    [InlineData("sm_mp_ranged_bolter", "shell_casing")]                   // the shot's other fire effects
    [InlineData("sm_mp_ranged_sniper_rifle", "shell_casing")]
    [InlineData(null, "bolter_muzzle")]
    [InlineData("sm_mp_ranged_bolter", null)]
    public void Chaos_other_weapons_and_other_effects_keep_the_data(string? wargear, string? effect)
    {
        Assert.Null(BolterFlashRules.Factor(wargear, effect));
    }

    [Fact]
    public void Sizes_are_the_bolters_play_scale_times_the_factor_and_the_light_grows_with_them()
    {
        Assert.Equal(0.8f, BolterFlashRules.Scale(1f, 0.8f), 5);
        Assert.Equal(0.92f, BolterFlashRules.Scale(1.15f, 0.8f), 5);
        Assert.Equal(1.2f, BolterFlashRules.Scale(1.5f, 0.8f), 5);
        Assert.Equal(1.2f, BolterFlashRules.Scale(1.5f, 0f), 5);              // an unreadable base falls back to the data's 0.8
        Assert.Equal(1.2f, BolterFlashRules.Scale(1.5f, float.NaN), 5);
        Assert.Equal(7.2f, BolterFlashRules.Scale(1.5f, 0.8f) * BolterFlashRules.EffectLightReach, 4);   // the light's reach (FxPlayer: AttenEnd x play scale)
    }

    [Fact]
    public void On_in_classic_extended_and_warfront_only()
    {
        Assert.True(BolterFlashRules.On(ContentExtras.All));
        Assert.True(BolterFlashRules.On(ContentExtras.All & ~ContentExtras.Weather));   // the weather bit is not part of the profile
        Assert.True(BolterFlashRules.On(ContentProfiles.WarfrontProfile));
        Assert.False(BolterFlashRules.On(ContentExtras.None));                          // faithful
        Assert.False(BolterFlashRules.On(ContentExtras.Musou));                         // Musou Mode stays untouched
        Assert.False(BolterFlashRules.On(ContentExtras.Orks | ContentExtras.Gore));     // a hand-made list
    }

    [Fact]
    public void The_colour_is_a_yellow_with_no_blue_lead()
    {
        var (r, g, b) = BolterFlashRules.Colour;
        Assert.True(r >= g && g > b, "red >= green > blue");
        Assert.True(b < 0.5f * g, "far less blue than green");
    }
}

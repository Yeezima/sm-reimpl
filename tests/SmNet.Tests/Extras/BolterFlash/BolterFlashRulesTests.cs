using SmClient.Extras.BolterFlash;
using SmSim;

namespace SmNet.Tests;

/// <summary>b4-bolter-flash (owner 2026-12-05): the loyalist bolt weapons' yellow flash, engine-free (client/Extras/BolterFlash/BolterFlashRules.cs).</summary>
public class BolterFlashRulesTests
{
    const float Base = 0.8f;   // the bolter's data play scale of bolter_muzzle (pinned against the install in SmFormats.Tests BolterFlashInstallPinTests)

    [Theory]
    [InlineData("sm_mp_ranged_bolter", "bolter_muzzle", 1f)]
    [InlineData("sm_mp_ranged_bolter_gold", "bolter_muzzle", 1f)]
    [InlineData("sm_mp_pistol_bolter", "bolter_muzzle", 1f)]
    [InlineData("sm_mp_pistol_bolter_gold", "bolter_muzzle", 1f)]
    [InlineData("sm_mp_pistol_bolt_pistol", "bolt_pistol_muzzle", 0.85f)]
    [InlineData("sm_mp_pistol_bolt_pistol_devastator", "bolt_pistol_muzzle", 0.85f)]
    [InlineData("sm_mp_ranged_sniper_rifle", "stalker_pattern_bolter_muzzle", 1.15f)]
    [InlineData("sm_mp_exotic_heavy_bolter", "heavy_bolter_muzzle", 1.5f)]
    [InlineData("SM_MP_Exotic_Heavy_Bolter", "Heavy_Bolter_MUZZLE", 1.5f)]   // names compare ignoring case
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

    [Theory]
    [InlineData("sm_mp_ranged_bolter", "bolter_muzzle", 0.8f)]
    [InlineData("sm_mp_pistol_bolt_pistol", "bolt_pistol_muzzle", 0.68f)]
    [InlineData("sm_mp_pistol_bolt_pistol_devastator", "bolt_pistol_muzzle", 0.68f)]
    [InlineData("sm_mp_pistol_bolter", "bolter_muzzle", 0.8f)]
    [InlineData("sm_mp_ranged_sniper_rifle", "stalker_pattern_bolter_muzzle", 0.92f)]
    [InlineData("sm_mp_exotic_heavy_bolter", "heavy_bolter_muzzle", 1.2f)]
    public void Resolve_plays_the_bolter_flash_at_the_owners_scales_in_extended_and_warfront(string wargear, string effect, float scale)
    {
        foreach (var extras in new[] { ContentExtras.All, ContentProfiles.WarfrontProfile })
        {
            var r = BolterFlashRules.Resolve(wargear, wargear, effect, extras, restore: false, Base);
            Assert.NotNull(r);
            Assert.Equal("bolter_muzzle", r.Value.Effect);
            Assert.Equal(scale, r.Value.Scale, 4);
        }
    }

    [Theory]
    [InlineData("sm_mp_pistol_bolt_pistol", "bolt_pistol_muzzle", 4.08f)]
    [InlineData("sm_mp_ranged_bolter", "bolter_muzzle", 4.8f)]
    [InlineData("sm_mp_ranged_sniper_rifle", "stalker_pattern_bolter_muzzle", 5.52f)]
    [InlineData("sm_mp_exotic_heavy_bolter", "heavy_bolter_muzzle", 7.2f)]
    public void The_light_reaches_the_spec_states(string wargear, string effect, float metres)
    {
        // FxPlayer.DrawLight: the light's reach is the effect's AttenEnd (6 m for bolter_muzzle) times the play scale.
        Assert.Equal(metres, BolterFlashRules.Resolve(wargear, wargear, effect, ContentExtras.All, false, Base)!.Value.Scale * BolterFlashRules.EffectLightReach, 3);
    }

    [Fact]
    public void Resolve_keeps_the_data_under_the_restore_flag_another_profile_a_borrowed_entry_or_an_unreadable_base()
    {
        const string stalker = "sm_mp_ranged_sniper_rifle", fx = "stalker_pattern_bolter_muzzle";
        Assert.NotNull(BolterFlashRules.Resolve(stalker, stalker, fx, ContentExtras.All, false, Base));
        Assert.Null(BolterFlashRules.Resolve(stalker, stalker, fx, ContentExtras.All, restore: true, Base));        // --old-bolter-flash
        Assert.Null(BolterFlashRules.Resolve(stalker, stalker, fx, ContentExtras.None, false, Base));               // faithful
        Assert.Null(BolterFlashRules.Resolve(stalker, stalker, fx, ContentExtras.Musou, false, Base));              // Musou Mode
        Assert.Null(BolterFlashRules.Resolve("sm_mp_exotic_auto_cannon", "sm_mp_exotic_heavy_bolter", "heavy_bolter_muzzle", ContentExtras.All, false, Base));   // shown with another file's effects
        Assert.Null(BolterFlashRules.Resolve(null, stalker, fx, ContentExtras.All, false, Base));
        Assert.NotNull(BolterFlashRules.Resolve("SM_MP_RANGED_SNIPER_RIFLE", stalker, fx, ContentExtras.All, false, Base));   // the same file in another case
        Assert.Null(BolterFlashRules.Resolve(stalker, stalker, fx, ContentExtras.All, false, 0f));                  // no bolter in the catalogue
        Assert.Null(BolterFlashRules.Resolve(stalker, stalker, fx, ContentExtras.All, false, float.NaN));
        Assert.Null(BolterFlashRules.Resolve(stalker, stalker, fx, ContentExtras.All, false, -1f));
        Assert.Null(BolterFlashRules.Resolve("csm_mp_ranged_bolter", "csm_mp_ranged_bolter", "bolter_muzzle", ContentExtras.All, false, Base));
    }

    [Fact]
    public void The_base_is_the_bolters_own_play_of_its_flash_or_none()
    {
        Assert.Equal(0.8f, BolterFlashRules.BaseScaleOf([("shell_casing", 1.3f), ("bolter_muzzle", 0.8f)]));
        Assert.Equal(0.8f, BolterFlashRules.BaseScaleOf([("Bolter_Muzzle", 0.8f)]));   // ignoring case
        Assert.Equal(0f, BolterFlashRules.BaseScaleOf([("shell_casing", 1.3f)]));
        Assert.Equal(0f, BolterFlashRules.BaseScaleOf([]));
        Assert.Equal(0f, BolterFlashRules.BaseScaleOf(null));
    }

    [Fact]
    public void On_in_classic_extended_and_warfront_only()
    {
        Assert.True(BolterFlashRules.On(ContentExtras.All));
        Assert.True(BolterFlashRules.On(ContentExtras.All & ~ContentExtras.Weather));   // the weather bit is not part of the profile
        Assert.True(BolterFlashRules.On(ContentProfiles.WarfrontProfile));
        Assert.False(BolterFlashRules.On(ContentExtras.None));                          // faithful
        Assert.False(BolterFlashRules.On(ContentExtras.Musou));                         // Musou Mode stays untouched
        Assert.False(BolterFlashRules.On(ContentExtras.Weather));                       // --content weather keeps the data's flashes
        Assert.False(BolterFlashRules.On(ContentExtras.Orks | ContentExtras.Gore));     // a --content list short of Extended
    }

    [Fact]
    public void The_colour_is_a_yellow_with_no_blue_lead()
    {
        var (r, g, b) = BolterFlashRules.Colour;
        Assert.True(r >= g && g > b, "red >= green > blue");
        Assert.True(b < 0.5f * g, "far less blue than green");
    }
}

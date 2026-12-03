using SmClient.ImpactRules;
using SmSim;

namespace SmNet.Tests;

/// <summary>stalker-impact (owner 2026-12-01: the Stalker's impact 1.5 times the bolter's): the engine-free size rule (client/ImpactRules/StalkerImpactRules.cs).</summary>
public class StalkerImpactRulesTests
{
    const string Stalker = "sm_mp_ranged_sniper_rifle", ChaosStalker = "csm_mp_ranged_sniper_rifle";

    [Fact]
    public void The_map_crater_plays_at_one_and_a_half_times_the_bolters_crater()
    {
        Assert.Equal(0.28125f, StalkerImpactRules.StalkerImpactScale, 5);
        // the crater played at 1.6 before; now 0.45, 1.5 times the bolter's container scale 0.3 for the same effect
        Assert.Equal(1.5f * 0.3f, StalkerImpactRules.OldCraterScale * StalkerImpactRules.Scale(Stalker, ShotHit.World, null, old: false), 5);
        Assert.Equal(SmContent.StalkerCrater.Scale, StalkerImpactRules.OldCraterScale);
    }

    [Fact]
    public void Both_sides_Stalkers_are_scaled_and_no_other_weapon()
    {
        Assert.True(StalkerImpactRules.Is(Stalker));
        Assert.True(StalkerImpactRules.Is(ChaosStalker));
        Assert.Equal(StalkerImpactRules.Scale(Stalker, ShotHit.World, null, false), StalkerImpactRules.Scale(ChaosStalker, ShotHit.World, null, false));
        Assert.Equal(StalkerImpactRules.Scale(Stalker, ShotHit.Body, false, false), StalkerImpactRules.Scale(ChaosStalker, ShotHit.Head, false, false));
        foreach (var other in new[] { "sm_mp_ranged_bolter", "csm_mp_ranged_bolter", "sm_mp_pistol_bolter", "sm_mp_exotic_las_cannon", "", null })
            foreach (var hit in new[] { ShotHit.World, ShotHit.Body, ShotHit.Head })
                Assert.Equal(1f, StalkerImpactRules.Scale(other, hit, false, false));
    }

    [Fact]
    public void Broken_ceramite_shrinks_to_the_target_and_raised_armour_is_already_there()
    {
        // the named constants are the rule (review nit 7): the factor is the target over the measured ratio
        Assert.Equal(StalkerImpactRules.TargetRatio / StalkerImpactRules.BrokenArmourRatio, StalkerImpactRules.BrokenArmourScale, 5);
        Assert.Equal(StalkerImpactRules.BrokenArmourScale, StalkerImpactRules.Scale(Stalker, ShotHit.Body, armourUp: false, old: false), 5);
        Assert.Equal(0.75f, StalkerImpactRules.Scale(Stalker, ShotHit.Body, armourUp: false, old: false), 5);   // measured 2.0 x the bolter's
        Assert.Equal(0.75f, StalkerImpactRules.Scale(Stalker, ShotHit.Head, armourUp: false, old: false), 5);
        Assert.Equal(1f, StalkerImpactRules.Scale(Stalker, ShotHit.Body, armourUp: true, old: false));   // measured 1.5 x already
        Assert.Equal(1f, StalkerImpactRules.Scale(Stalker, ShotHit.Body, armourUp: null, old: false));   // unknown reads as armour up, as the impact path does
        Assert.Equal(1f, StalkerImpactRules.Scale(Stalker, ShotHit.None, false, false));
    }

    [Fact]
    public void The_restore_switch_gives_the_sizes_before()
    {
        foreach (var hit in new[] { ShotHit.World, ShotHit.Body, ShotHit.Head })
            foreach (var up in new bool?[] { true, false, null })
            {
                Assert.Equal(1f, StalkerImpactRules.Scale(Stalker, hit, up, old: true));
                Assert.Equal(1f, StalkerImpactRules.Scale(ChaosStalker, hit, up, old: true, area: true));
            }
        Assert.Equal("old-stalker-impact", StalkerImpactRules.RestoreFlag);
    }

    [Fact]
    public void The_area_reading_is_the_square_root_of_one_and_a_half_linear()
    {
        float lin = System.MathF.Sqrt(1.5f);
        Assert.Equal(lin * 0.3f, StalkerImpactRules.OldCraterScale * StalkerImpactRules.Scale(Stalker, ShotHit.World, null, false, area: true), 5);
        Assert.Equal(lin / 2f, StalkerImpactRules.Scale(Stalker, ShotHit.Body, false, false, area: true), 5);
        Assert.Equal(lin / 1.5f, StalkerImpactRules.Scale(Stalker, ShotHit.Body, true, false, area: true), 5);
        Assert.True(StalkerImpactRules.Scale(Stalker, ShotHit.World, null, false, area: true) < StalkerImpactRules.Scale(Stalker, ShotHit.World, null, false));
    }

    [Fact]
    public void The_factor_never_grows_an_effect()
    {
        foreach (var hit in new[] { ShotHit.World, ShotHit.Body, ShotHit.Head, ShotHit.None })
            foreach (var up in new bool?[] { true, false, null })
                foreach (bool area in new[] { false, true })
                {
                    float s = StalkerImpactRules.Scale(Stalker, hit, up, false, area);
                    Assert.InRange(s, 0.01f, 1f);
                }
    }
}

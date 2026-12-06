using SmClient.ImpactRules;
using SmSim;
using Xunit;
using static SmClient.ImpactRules.GoreStreakRules;

namespace SmNet.Tests;

/// <summary>
/// Classic gore streak off for now (owner 2026-12-06, temporary: "temporarily remove gore and executions from classic pvp mode"; cards "Classic Extended only", gore "Streaks only", "Keep crunch
/// a2"): Classic PvP Extended draws no streak and its hit look drops the blood spray (so the original red plays); Warfront keeps the streak; <c>--classic-gore-streak</c> (or
/// <see cref="GoreStreakRules.ClassicOn"/>) restores it; the rest of the Gore flag stays (the armour crunch gate <see cref="SmClient.Extras.HitSignature.HitSignatureRules.On"/>, the headshot decal).
/// </summary>
public class ClassicGoreStreakOffTests
{
    [Fact]
    public void The_default_is_off_and_the_switches_are_named()
    {
        Assert.False(ClassicOn);
        Assert.Equal("classic-gore-streak", ClassicFlag);
        Assert.Equal("no-gore-streak", OffFlag);
        Assert.Equal("old-gore-streak", OldLookFlag);
    }

    [Fact]
    public void Classic_extended_draws_none_warfront_draws_and_the_restore_switch_draws()
    {
        Assert.False(Draws(ContentExtras.All, oldLook: false));                                // Classic Extended: off
        Assert.True(Draws(ContentProfiles.WarfrontProfile, oldLook: false));                    // Warfront: on
        Assert.True(Draws(ContentProfiles.WarfrontProfile, oldLook: false, classic: false));
        Assert.False(Draws(ContentProfiles.WarfrontProfile, oldLook: false, off: true));       // --no-gore-streak still turns Warfront's off
        Assert.True(Draws(ContentExtras.All, oldLook: false, classic: true));                  // --classic-gore-streak: on
        Assert.False(Draws(ContentExtras.All, oldLook: false, off: true, classic: true));      // ... and --no-gore-streak still wins
        Assert.False(Draws(ContentExtras.None, oldLook: false, classic: true));                // Faithful never
    }

    [Fact]
    public void Without_the_classic_streak_the_blood_spray_leaves_the_look_and_the_rest_stays()
    {
        Assert.False(ClassicBloodSpray(oldLook: false));                 // the default: the spray goes, the original red fan plays
        Assert.True(ClassicBloodSpray(oldLook: false, classic: true));   // --classic-gore-streak: as before
        Assert.True(ClassicBloodSpray(oldLook: true));                   // --old-gore-streak: repair 4's ribbons need the spray
        var look = ClassicHitDirRules.LookFor(ContentExtras.All, oldLook: false) & ~ClassicHitDirRules.DirLook.BloodSpray;
        Assert.True(look.HasFlag(ClassicHitDirRules.DirLook.HeadshotDecal));
        Assert.True(look.HasFlag(ClassicHitDirRules.DirLook.MeleeSparks));
        Assert.True(SmClient.Extras.HitSignature.HitSignatureRules.On(ContentExtras.All));   // the armour crunch a2's gate (the Gore flag) is untouched
    }
}

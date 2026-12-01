using SmClient.Looks;
using SmSim;

namespace SmNet.Tests;

/// <summary>Death screen redesign M3 (plan revision 2, section 6, the client-only cases): which panel a kill entry gives, its words, and the frozen card's life.</summary>
public class DeathCardRulesTests
{
    const int Me = 2;

    static DeathCard Card(int killer, KillCause cause, Team killerTeam = Team.Chaos, bool headshot = false, string weapon = "heavy bolter") =>
        DeathCardRules.Build(9, killer, Me, (byte)cause, headshot, killerTeam, Team.SpaceMarines, killer > 0 ? "Kasthrax" : "", killer > 0 ? DeathCardRules.SideClass(killerTeam, "Raptor") : "", weapon, "heavy_bolter");

    [Fact]
    public void An_enemy_kill_gives_the_killer_card()
    {
        var c = Card(5, KillCause.Weapon, headshot: true);
        Assert.Equal(DeathCardKind.Killer, c.Kind);
        Assert.False(c.Compact);
        Assert.Equal("SLAIN BY", c.Header);
        Assert.Equal("Kasthrax", c.KillerName);   // the player's own spelling
        Assert.Equal("CHAOS RAPTOR", c.SideClass);
        Assert.Equal("HEAVY BOLTER", c.Weapon);
        Assert.Equal("heavy_bolter", c.WeaponWargear);
        Assert.True(c.Headshot);
        Assert.Equal(5, c.KillerId);
        Assert.Equal(9, c.Sequence);
    }

    [Fact]
    public void A_team_kill_says_slain_by_an_ally()
    {
        var c = Card(5, KillCause.Melee, Team.SpaceMarines, weapon: "power sword");
        Assert.Equal(DeathCardKind.Ally, c.Kind);
        Assert.Equal("SLAIN BY AN ALLY", c.Header);
        Assert.Equal("POWER SWORD", c.Weapon);
    }

    [Theory]
    [InlineData(KillCause.Thrown, "FRAG GRENADE")]
    [InlineData(KillCause.Weapon, "MELTA GUN")]
    public void The_own_hand_gives_the_compact_panel_with_the_weapon(KillCause cause, string weapon)
    {
        var c = DeathCardRules.Build(1, Me, Me, (byte)cause, true, Team.SpaceMarines, Team.SpaceMarines, "Me", "TACTICAL MARINE", weapon.ToLowerInvariant(), "x");
        Assert.Equal(DeathCardKind.OwnHand, c.Kind);
        Assert.True(c.Compact);
        Assert.Equal("BY YOUR OWN HAND", c.Header);
        Assert.Equal(weapon, c.Weapon);
        Assert.Equal("", c.KillerName);
        Assert.False(c.Headshot);
    }

    [Fact]
    public void A_fall_and_an_unknown_cause_give_the_compact_panels_without_rows()
    {
        var fall = Card(0, KillCause.World);
        Assert.Equal((DeathCardKind.Fall, "FELL FROM THE BATTLEFIELD", "", ""), (fall.Kind, fall.Header, fall.Weapon, fall.KillerName));
        var noKiller = Card(0, KillCause.Weapon);
        Assert.Equal((DeathCardKind.Unknown, "SLAIN"), (noKiller.Kind, noKiller.Header));
        var unknownCode = DeathCardRules.Build(3, 5, Me, 200, false, Team.Chaos, Team.SpaceMarines, "Kasthrax", "CHAOS RAPTOR", "x", "x");
        Assert.Equal((DeathCardKind.Unknown, "SLAIN", ""), (unknownCode.Kind, unknownCode.Header, unknownCode.KillerName));
        Assert.Equal(DeathCardKind.Unknown, DeathCardRules.Unknown().Kind);
    }

    [Fact]
    public void A_killer_with_the_levels_cause_shows_no_weapon_and_no_headshot()
    {
        var c = Card(5, KillCause.World, headshot: true);
        Assert.Equal(DeathCardKind.Killer, c.Kind);
        Assert.Equal("", c.Weapon);
        Assert.False(c.Headshot);
    }

    [Fact]
    public void The_card_has_no_m4_values_before_protocol_96()
    {
        var c = Card(5, KillCause.Weapon);
        Assert.Null(c.Vitals);
        Assert.Empty(c.Perks);
        Assert.Null(c.DistanceMetres);
        Assert.Equal("", c.DistanceText);   // never an approximate distance
    }

    [Fact]
    public void The_card_belongs_to_one_death()
    {
        Assert.True(DeathCardRules.Belongs(cardAt: 10.0, deathAt: 10.0));
        Assert.True(DeathCardRules.Belongs(cardAt: 10.0, deathAt: 10.5));   // the entry a frame before the snapshot that shows the death
        Assert.True(DeathCardRules.Belongs(cardAt: 10.3, deathAt: 10.0));
        Assert.False(DeathCardRules.Belongs(cardAt: 2.0, deathAt: 10.0));   // a past death's entry
    }

    [Theory]
    [InlineData(Team.Chaos, "Havoc", "CHAOS HAVOC")]
    [InlineData(Team.Chaos, "Chaos Space Marine", "CHAOS SPACE MARINE")]
    [InlineData(Team.SpaceMarines, "Assault Marine", "ASSAULT MARINE")]
    [InlineData(Team.SpaceMarines, "", "")]
    [InlineData(Team.Chaos, "csm - tactical", "CHAOS TACTICAL")]
    [InlineData(Team.SpaceMarines, "sm - assault marine", "ASSAULT MARINE")]
    public void The_side_and_class_line(Team team, string cls, string expected) => Assert.Equal(expected, DeathCardRules.SideClass(team, cls));

    [Fact]
    public void The_words_are_the_owners()
    {
        Assert.Equal("SLAIN", DeathCardRules.Title);
        Assert.Equal("HEADSHOT", DeathCardRules.HeadshotTag);
        Assert.Equal(0.2, DeathCardRules.ShowAfterSeconds);
    }
}

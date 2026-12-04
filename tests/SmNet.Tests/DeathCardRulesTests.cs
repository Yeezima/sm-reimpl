using SmClient.Looks;
using SmSim;

namespace SmNet.Tests;

/// <summary>Death screen redesign M3 and M4 (plan revision 2, sections 2 and 6): which panel a kill entry gives, its words, the frozen card's life, and the KillInfo rows (vitals, perks, distance).</summary>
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

    // ---- M4 (protocol 96): the KillInfo rows ----

    static DeathCard Info(DeathCard c, float health = 62.4f, float shield = 0f, bool alive = true, float distance = 23.4f, (string, string)? perk1 = null, (string, string)? perk2 = null, int sequence = 9, int killer = 5) =>
        DeathCardRules.WithKillInfo(c, sequence, killer, health, shield, 100f, 50f, alive, distance, perk1 ?? ("Iron Within", "iron_within"), perk2);

    [Fact]
    public void KillInfo_fills_the_vitals_perks_and_distance()
    {
        var c = Info(Card(5, KillCause.Weapon), perk2: ("Bolter Drill", "bolter_drill"));
        var v = Assert.IsType<DeathCardVitals>(c.Vitals);
        Assert.True(v.KillerAlive);
        Assert.Equal(("63", "0"), (v.HealthText, v.ArmourText));            // whole points rounded up
        Assert.Equal(0.624f, v.HealthFraction, 4);                          // the fraction of the killer's maxima
        Assert.Equal(0f, v.ArmourFraction);
        Assert.Equal(["IRON WITHIN", "BOLTER DRILL"], c.Perks.Select(p => p.Name));
        Assert.Equal(["iron_within", "bolter_drill"], c.Perks.Select(p => p.Picture));
        Assert.All(c.Perks, p => Assert.False(p.Empty));
        Assert.Equal(23.4f, c.DistanceMetres);
        Assert.Equal("23 M", c.DistanceText);
        // The rest of the card is as it was.
        Assert.Equal(("Kasthrax", "HEAVY BOLTER", 9), (c.KillerName, c.Weapon, c.Sequence));
    }

    [Theory]
    [InlineData(0.001f, "1")]     // a living killer never reads 0
    [InlineData(0.4f, "1")]
    [InlineData(1f, "1")]
    [InlineData(62.0000005f, "62")]   // float noise is not a point
    [InlineData(62.01f, "63")]
    [InlineData(100f, "100")]
    public void A_living_killers_health_is_whole_points_rounded_up_and_never_0(float health, string text) =>
        Assert.Equal(text, Info(Card(5, KillCause.Weapon), health: health).Vitals!.HealthText);

    [Theory]
    [InlineData(0f, "0")]
    [InlineData(0.2f, "1")]
    [InlineData(49.5f, "50")]
    public void Armour_is_whole_points_rounded_up_and_may_read_0(float shield, string text) =>
        Assert.Equal(text, Info(Card(5, KillCause.Weapon), shield: shield).Vitals!.ArmourText);

    [Theory]
    [InlineData(0f, "1 M")]       // at least 1
    [InlineData(0.4f, "1 M")]
    [InlineData(1.49f, "1 M")]
    [InlineData(1.5f, "2 M")]
    [InlineData(2.5f, "3 M")]     // a half rounds up
    [InlineData(23.4f, "23 M")]
    [InlineData(150.6f, "151 M")]
    public void The_distance_is_whole_metres_at_least_1(float metres, string text) => Assert.Equal(text, Info(Card(5, KillCause.Weapon), distance: metres).DistanceText);

    [Fact]
    public void A_killer_slain_at_or_before_the_kill_reads_killer_slain_without_distance()
    {
        var c = Info(Card(5, KillCause.Thrown, weapon: "frag grenade"), health: 0f, alive: false, distance: 9f);
        var v = Assert.IsType<DeathCardVitals>(c.Vitals);
        Assert.False(v.KillerAlive);
        Assert.Equal(("", ""), (v.HealthText, v.ArmourText));
        Assert.Equal((0f, 0f), (v.HealthFraction, v.ArmourFraction));
        Assert.Null(c.DistanceMetres);
        Assert.Equal("", c.DistanceText);
        Assert.Equal(2, c.Perks.Count);                                     // his loadout is still known
        Assert.Equal("KILLER SLAIN", DeathCardRules.KillerSlain);
    }

    [Fact]
    public void An_empty_perk_slot_reads_no_perk()
    {
        var c = DeathCardRules.WithKillInfo(Card(5, KillCause.Weapon), 9, 5, 40f, 0f, 40f, 0f, true, 3f, null, null);
        Assert.Equal(["NO PERK", "NO PERK"], c.Perks.Select(p => p.Name));
        Assert.All(c.Perks, p => Assert.True(p.Empty));
        Assert.All(c.Perks, p => Assert.Equal("", p.Picture));
    }

    [Fact]
    public void A_team_kill_takes_the_rows_too()
    {
        var c = Info(Card(5, KillCause.Melee, Team.SpaceMarines, weapon: "power sword"));
        Assert.Equal(DeathCardKind.Ally, c.Kind);
        Assert.NotNull(c.Vitals);
        Assert.Equal("23 M", c.DistanceText);
    }

    [Fact]
    public void Compact_panels_another_deaths_message_and_another_killer_leave_the_card_alone()
    {
        var own = DeathCardRules.Build(9, Me, Me, (byte)KillCause.Thrown, false, Team.SpaceMarines, Team.SpaceMarines, "Me", "", "frag", "frag");
        Assert.Same(own, Info(own, killer: Me));
        var fall = Card(0, KillCause.World);
        Assert.Same(fall, Info(fall, killer: 5));
        var card = Card(5, KillCause.Weapon);
        Assert.Same(card, Info(card, sequence: 10));                         // another death's message
        Assert.Same(card, Info(card, killer: 6));                            // not this card's killer
        Assert.NotNull(Info(card, sequence: 9 + 65536).Vitals);              // the wire's 16-bit sequence matches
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

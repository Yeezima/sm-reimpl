using System.Numerics;
using SmSim;
using M = SmSim.BotFireteam.Member;

namespace SmNet.Tests;

/// <summary>
/// Bot tactics M1 (owner 2026-12-01, Classic fireteams; test aids, ours): the cover order (class tier, then the visible primary weapon, then the id), the buddy matching, the
/// designated mover both ends of a pair agree on (also under position jitter), the heavy displacement and the behaviour profiles.
/// </summary>
public class BotFireteamTests
{
    static M Heavy(int id, Vector3 at, float weapon = BotFireteam.CoverWeapon) => new(id, at, BotFireteam.HeavyTier, weapon);
    static M Tac(int id, Vector3 at, float weapon = BotFireteam.NeutralWeapon) => new(id, at, BotFireteam.TacticalTier, weapon);
    static M Aslt(int id, Vector3 at) => new(id, at, BotFireteam.AssaultTier, BotFireteam.NeutralWeapon);

    [Fact]
    public void The_cover_order_is_heavy_tactical_assault_then_the_weapon_then_the_id()
    {
        var o = Vector3.Zero;
        Assert.Equal(0, BotFireteam.Tier("heavy"));
        Assert.Equal(1, BotFireteam.Tier("tactical"));
        Assert.Equal(2, BotFireteam.Tier("assault"));
        Assert.Equal(1, BotFireteam.Tier("ork"));                             // unknown: as a Tactical
        Assert.True(BotFireteam.CoversFirst(Heavy(9, o, BotFireteam.MoverWeapon), Tac(1, o, BotFireteam.CoverWeapon)));   // the class tier first
        Assert.True(BotFireteam.CoversFirst(Tac(9, o), Aslt(1, o)));
        Assert.True(BotFireteam.CoversFirst(Tac(9, o, BotFireteam.CoverWeapon), Tac(1, o, BotFireteam.NeutralWeapon)));   // inside a class: the weapon
        Assert.True(BotFireteam.CoversFirst(Tac(9, o, BotFireteam.NeutralWeapon), Tac(1, o, BotFireteam.MoverWeapon)));
        Assert.True(BotFireteam.CoversFirst(Tac(1, o), Tac(2, o)));                                                        // then the id
        Assert.False(BotFireteam.CoversFirst(Tac(2, o), Tac(1, o)));
    }

    [Fact]
    public void The_weapon_preference_follows_the_owners_lists_for_both_sides()
    {
        var c = new SimConfig();
        foreach (var side in new[] { "sm", "csm" })
        {
            foreach (var cover in new[] { "exotic_las_cannon", "exotic_heavy_bolter", "ranged_sniper_rifle", "ranged_grenade_launcher" })
                Assert.Equal(BotFireteam.CoverWeapon, BotFireteam.WeaponPreference(c, $"{side}_mp_{cover}"));
            foreach (var mover in new[] { "ranged_storm_bolter", "ranged_melta", "ranged_plasma_gun", "exotic_plasma_cannon" })
                Assert.Equal(BotFireteam.MoverWeapon, BotFireteam.WeaponPreference(c, $"{side}_mp_{mover}"));
            Assert.Equal(BotFireteam.NeutralWeapon, BotFireteam.WeaponPreference(c, $"{side}_mp_ranged_bolter"));          // the plain bolter: neutral
            Assert.Equal(BotFireteam.NeutralWeapon, BotFireteam.WeaponPreference(c, $"{side}_mp_pistol_plasma_pistol"));   // not the plasma gun
        }
        Assert.Equal(BotFireteam.NeutralWeapon, BotFireteam.WeaponPreference(c, null));
        // The autocannon prefers cover only where the match carries it (Extended): a faithful config treats it as unlisted.
        Assert.Equal(BotFireteam.NeutralWeapon, BotFireteam.WeaponPreference(c, "sm_mp_exotic_auto_cannon"));
        Assert.Equal(BotFireteam.CoverWeapon, BotFireteam.WeaponPreference(new SimConfig { Extras = ContentExtras.Autocannon }, "sm_mp_exotic_auto_cannon"));
    }

    [Fact]
    public void Pairs_are_a_greedy_matching_by_distance_within_the_buddy_range_and_post_holders_are_left_out()
    {
        var team = new List<M> { Tac(1, new(0, 0, 0)), Tac(2, new(5, 0, 0)), Aslt(3, new(30, 0, 0)), Heavy(4, new(34, 0, 0)), Tac(5, new(200, 0, 0)) };
        Assert.Equal(2, BotFireteam.Buddy(1, team));
        Assert.Equal(1, BotFireteam.Buddy(2, team));
        Assert.Equal(4, BotFireteam.Buddy(3, team));
        Assert.Equal(-1, BotFireteam.Buddy(5, team));                         // nobody within 40 m: solo
        // Humans count like bots (a member is any player of the side); a post holder is not paired.
        team[1] = team[1] with { Excluded = true };
        Assert.Equal(-1, BotFireteam.Buddy(2, team));
        Assert.Equal(4, BotFireteam.Buddy(3, team));                          // 3 and 4 (4 m) pair first, so 1 (30 m from 3) is left solo
        Assert.Equal(-1, BotFireteam.Buddy(1, team));
        team[3] = team[3] with { Excluded = true };                           // 4 on a post too: 1 and 3 pair
        Assert.Equal(3, BotFireteam.Buddy(1, team));
        Assert.Equal(1, BotFireteam.Buddy(3, team));
    }

    [Fact]
    public void A_remembered_buddy_is_kept_through_small_changes_and_both_ends_agree()
    {
        // 2 stands 10 m from 1; 3 drifts to 8 m from 1: without the gain 1 would switch to 3, with it (2 is remembered by both ends) the pair stays.
        var team = new List<M> { Tac(1, new(0, 0, 0)), Tac(2, new(10, 0, 0)), Tac(3, new(-8, 0, 0)) };
        Assert.Equal(3, BotFireteam.Buddy(1, team));
        Assert.Equal(2, BotFireteam.Buddy(1, team, remembered: 2));
        Assert.Equal(1, BotFireteam.Buddy(2, team, remembered: 1));
        // A near tie (3 at 10.2 m, 2 at 10 m) under 0.3 m of jitter in every direction: the remembered pair never flips, on both ends.
        var tie = new List<M> { Tac(1, new(0, 0, 0)), Tac(2, new(10, 0, 0)), Tac(3, new(-10.2f, 0, 0)) };
        for (int k = 0; k < 64; k++)
        {
            float a = k * MathF.PI / 32f;
            var j = tie.Select((m, i) => m with { Position = m.Position + new Vector3(0.3f * MathF.Cos(a + i), 0.3f * MathF.Sin(a + i), 0f) }).ToList();
            Assert.Equal(2, BotFireteam.Buddy(1, j, remembered: 2));
            Assert.Equal(1, BotFireteam.Buddy(2, j, remembered: 1));
            Assert.Equal(3, BotFireteam.Buddy(1, j, remembered: 3));   // the other memory holds as well: whichever pair the two ends remember wins the tie
        }
        // Kept up to the range plus the gain, not beyond.
        var far = new List<M> { Tac(1, new(0, 0, 0)), Tac(2, new(BotFireteam.BuddyRange + BotFireteam.BuddySwitchGain - 0.5f, 0, 0)) };
        Assert.Equal(-1, BotFireteam.Buddy(1, far));
        Assert.Equal(2, BotFireteam.Buddy(1, far, remembered: 2));
        far[1] = far[1] with { Position = new(BotFireteam.BuddyRange + BotFireteam.BuddySwitchGain + 0.5f, 0, 0) };
        Assert.Equal(-1, BotFireteam.Buddy(1, far, remembered: 2));
    }

    [Fact]
    public void Both_ends_of_every_pair_compute_complementary_roles_also_under_position_jitter()
    {
        var random = new Random(4);
        int pairs = 0;
        for (int round = 0; round < 400; round++)
        {
            var team = new List<M>();
            int n = 2 + random.Next(7);
            for (int i = 0; i < n; i++)
            {
                var at = new Vector3((float)random.NextDouble() * 60f, (float)random.NextDouble() * 60f, 0f);
                int tier = random.Next(3);
                float weapon = new[] { BotFireteam.CoverWeapon, BotFireteam.NeutralWeapon, BotFireteam.MoverWeapon }[random.Next(3)];
                team.Add(new M(i + 1, at, tier, weapon));
            }
            var focus = new Vector3(100f, 30f, 0f);
            foreach (var a in team)
            {
                int b = BotFireteam.Buddy(a.Id, team);
                if (b < 0) continue;
                Assert.Equal(a.Id, BotFireteam.Buddy(b, team));               // the matching is symmetric
                var bm = team.First(m => m.Id == b);
                Assert.NotEqual(BotFireteam.DesignatedMover(a, bm, focus), BotFireteam.DesignatedMover(bm, a, focus));
                pairs++;
                // 0.3 m of interpolation jitter: a pair of different order keys never swaps its mover (the buddy under jitter: A_remembered_buddy_is_kept_...).
                var jittered = team.Select(m => m with { Position = m.Position + new Vector3((float)random.NextDouble() * 0.6f - 0.3f, (float)random.NextDouble() * 0.6f - 0.3f, 0f) }).ToList();
                var aj = jittered.First(m => m.Id == a.Id); var bj = jittered.First(m => m.Id == b);
                if (!BotFireteam.SameKey(a, bm)) Assert.Equal(BotFireteam.DesignatedMover(a, bm, focus), BotFireteam.DesignatedMover(aj, bj, focus));   // different keys: jitter never flips it
            }
        }
        Assert.True(pairs > 300, $"{pairs} pairs checked");
    }

    [Fact]
    public void The_heavier_partner_covers_and_an_equal_pair_leapfrogs_by_the_rear_bot()
    {
        var focus = new Vector3(0, 100, 0);
        var heavy = Heavy(5, new(0, 0, 0)); var assault = Aslt(2, new(0, 50, 0));
        Assert.False(BotFireteam.DesignatedMover(heavy, assault, focus));     // the heavy covers even when it is ahead or behind
        Assert.True(BotFireteam.DesignatedMover(assault, heavy, focus));
        // Two Tacticals of the same key: the rear one (more than 3 m farther from the enemy) moves.
        var front = Tac(1, new(0, 40, 0)); var rear = Tac(2, new(0, 30, 0));
        Assert.True(BotFireteam.DesignatedMover(rear, front, focus));
        Assert.False(BotFireteam.DesignatedMover(front, rear, focus));
        // Within the margin: the one later in the order (the higher id) moves.
        var side1 = Tac(1, new(0, 30, 0)); var side2 = Tac(2, new(2, 31, 0));
        Assert.True(BotFireteam.DesignatedMover(side2, side1, focus));
        Assert.False(BotFireteam.DesignatedMover(side1, side2, focus));
        // A Stalker Tactical covers a plasma Tactical wherever they stand.
        var stalker = Tac(9, new(0, 0, 0), BotFireteam.CoverWeapon); var plasma = Tac(1, new(0, 60, 0), BotFireteam.MoverWeapon);
        Assert.False(BotFireteam.DesignatedMover(stalker, plasma, focus));
    }

    [Fact]
    public void A_heavy_displaces_when_its_mover_is_35_m_ahead_or_after_6_s_without_sight()
    {
        var focus = new Vector3(0, 100, 0);
        var me = new Vector3(0, 0, 0);
        Assert.False(BotFireteam.ShouldDisplace(me, new(0, 30, 0), focus, 0));
        Assert.True(BotFireteam.ShouldDisplace(me, new(0, 36, 0), focus, 0));                // ahead by more than 35 m
        Assert.False(BotFireteam.ShouldDisplace(me, new(0, -36, 0), focus, 0));              // 36 m away but behind: not left behind
        Assert.False(BotFireteam.ShouldDisplace(me, new(0, 10, 0), focus, 5.9));
        Assert.True(BotFireteam.ShouldDisplace(me, new(0, 10, 0), focus, BotFireteam.DisplaceNoSight));
        Assert.True(BotFireteam.ShouldDisplace(me, null, null, 6.5));                         // solo: the sight rule alone
    }

    [Fact]
    public void Profiles_cover_every_named_preset_and_unknown_keys_take_the_role_default()
    {
        string[] keys = ["sniper", "gunner", "raider", "shocktrooper", "breacher", "marksman", "grenadier", "duelist", "berserker", "crusher", "axeman", "gunslinger",
            "hammerfall", "lancer", "bombard", "suppressor", "anchor", "tankhunter", "outrider"];
        Assert.Equal(keys.Length, BotProfiles.Presets.Count);
        foreach (var k in keys) Assert.True(BotProfiles.Known(k), k);
        Assert.Same(BotProfiles.Heavy, BotProfiles.For(null, "heavy"));
        Assert.Same(BotProfiles.Assault, BotProfiles.For("a", "assault"));      // the old letters are not keys of their own
        Assert.Same(BotProfiles.Tactical, BotProfiles.For("nonsense", "tactical"));
        Assert.Equal("lancer", BotProfiles.For("LANCER", "heavy").Key);
        foreach (var p in BotProfiles.Presets.Append(BotProfiles.Heavy).Append(BotProfiles.Tactical).Append(BotProfiles.Assault))
        {
            Assert.True(p.BandMin > 0f && p.BandMax > p.BandMin, p.Key);
            Assert.True(p.PeekFire > 0f && p.PeekHide > 0f && p.Patience > 0f, p.Key);
        }
        // The owner's profile round (2026-12-01): long-range cover holds the rear at 35-75 m; heavy bolters 5-6 s windows and no move with a target; mobile heavies 20-45 m.
        foreach (var k in new[] { "lancer", "tankhunter", "marksman", "sniper" }) { var p = BotProfiles.For(k, null); Assert.Equal((35f, 75f), (p.BandMin, p.BandMax)); Assert.InRange(p.CaptureWeight, 0.1f, 0.2f); Assert.InRange(p.PushJoin, 0.2f, 0.4f); }
        foreach (var k in new[] { "suppressor", "anchor" }) { var p = BotProfiles.For(k, null); Assert.True(p.HoldWhileTarget); Assert.InRange(p.PeekFire, 5f, 6f); }
        foreach (var k in new[] { "bombard", "outrider" }) { var p = BotProfiles.For(k, null); Assert.Equal((20f, 45f), (p.BandMin, p.BandMax)); Assert.InRange(p.PushJoin, 0.6f, 0.7f); }
        foreach (var k in new[] { "raider", "shocktrooper", "breacher" }) { var p = BotProfiles.For(k, null); Assert.InRange(p.CaptureWeight, 0.6f, 0.7f); Assert.Equal(1f, p.PushJoin); Assert.Equal(BotIdleLine.Forward, p.Line); }
        foreach (var k in new[] { "crusher", "axeman", "hammerfall" }) Assert.InRange(BotProfiles.For(k, null).FlankChance, 0.6f, 0.7f);
        Assert.True(BotProfiles.For("duelist", null).ChargeOnOpenings && BotProfiles.For("berserker", null).ChargeOnOpenings);
        Assert.True(BotProfiles.For("gunner", null).ChargedCover > 0f);
        Assert.Equal((10f, 25f), (BotProfiles.For("gunslinger", null).BandMin, BotProfiles.For("gunslinger", null).BandMax));
        // A cover-weapon loadout's own job is cover, a mover-weapon loadout's mover (the profile never contradicts what both ends derive from the weapon).
        foreach (var k in new[] { "sniper", "marksman", "grenadier", "lancer", "suppressor", "anchor", "tankhunter", "outrider" }) Assert.Equal(BotPairJob.Cover, BotProfiles.For(k, null).Job);
        foreach (var k in new[] { "gunner", "raider", "shocktrooper", "breacher" }) Assert.Equal(BotPairJob.Mover, BotProfiles.For(k, null).Job);
    }
}

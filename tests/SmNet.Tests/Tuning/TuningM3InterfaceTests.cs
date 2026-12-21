using SmNet;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M3-0 (the interface commit; plan m3-architect.md section 2 "M3-0", decision 2026-12-20 lead 63): the per-family constant records declared with defaults equal to today's
/// constants (none converted yet), an all-default config hashing exactly as before, each family's change moving the hash on its own, the five row-family registrations with their id ranges,
/// the NEXT RELOAD and NEXT DEATH timings, composite targets (<c>wargear#part</c>) whose twins share a stem, and the perk-slot API stub. Synthetic configs only.
/// </summary>
public class TuningM3InterfaceTests
{
    [Fact]
    public void Every_family_default_equals_the_constant_it_will_replace()
    {
        var m = TuneMeleeConstants.Default;
        Assert.Equal(KickTuning.DefaultPushScale, m.KickPushScale);
        Assert.Equal(StompTuning.DefaultReleaseAt, m.StompReleaseAt);
        Assert.Equal(HopTuning.DefaultLockKeep, m.HopLockKeep);
        Assert.Equal(HopTuning.DefaultLockFloor, m.HopLockFloor);
        Assert.Equal(LedgeHop.DefaultEaseSeconds, m.LedgeHopEase);
        Assert.Equal(MeleeCancel.DefaultHopCarry, m.HopCancelCarry);
        Assert.Equal(LedgeChargeAir.DefaultGravity, TuneMovementConstants.Default.LedgeChargeAirGravity);
        var s = TuneScoringConstants.Default;
        Assert.Equal(SpawnTimes.DefaultPointExtraSeconds, s.PointExtraSeconds);
        Assert.Equal(SpawnTimes.DefaultRapidHomeFactor, s.RapidHomeFactor);
        Assert.Equal(SpawnTimes.DefaultRapidPointFactor, s.RapidPointFactor);
        Assert.Equal(Loadouts.DefaultRapidDeploymentSeconds, s.RapidDeploymentSeconds);
        Assert.Equal(ServerRewards.DefaultSaviorWindow, s.SaviorWindow);
        Assert.Equal(ServerRewards.DefaultLongShotDistance, s.LongShotDistance);
    }

    [Fact]
    public void Every_family_default_equals_the_literal()
    {
        var m = TuneMeleeConstants.Default;
        Assert.Equal([0.4f, 1.2f, 0.5f, 0.25f, 0.15f, 0.4f], new[] { m.KickPushScale, m.StompReleaseAt, m.HopLockKeep, m.HopLockFloor, m.LedgeHopEase, m.HopCancelCarry });
        Assert.Equal(2f, TuneMovementConstants.Default.LedgeChargeAirGravity);
        var s = TuneScoringConstants.Default;
        Assert.Equal([5f, 0.6f, 0.7f, 3f, 5f, 75f], new[] { s.PointExtraSeconds, s.RapidHomeFactor, s.RapidPointFactor, s.RapidDeploymentSeconds, s.SaviorWindow, s.LongShotDistance });
    }

    [Fact]
    public void The_constants_hold_the_three_families_at_their_defaults()
    {
        var t = new TuneConstants();
        Assert.Equal(TuneMeleeConstants.Default, t.Melee);
        Assert.Equal(TuneMovementConstants.Default, t.Movement);
        Assert.Equal(TuneScoringConstants.Default, t.Scoring);
        Assert.Equal(TuneConstants.Default, t);
        // value equality reaches into the families
        Assert.Equal(TuneConstants.Default, t with { Melee = new TuneMeleeConstants(), Movement = new TuneMovementConstants(), Scoring = new TuneScoringConstants() });
    }

    [Fact]
    public void An_all_default_config_equals_and_hashes_as_before()
    {
        var c = new SimConfig() with { Tunables = new TuneConstants() };
        Assert.Equal(new SimConfig(), c);
        Assert.Equal(new SimConfig().Hash(), c.Hash());
        Assert.Equal(0x08270266E990517BUL, c.Hash());   // the synthetic pin TuningEmptyTests and MusouIsolationTests hold
        var e = new SimConfig() with { Extras = ContentExtras.All };
        Assert.Equal(0x3223121D2CF06FAEUL, (e with { Tunables = new TuneConstants() }).Hash());   // melee-1221 M1: the MeleeOverhaul flag (was 0x9162B9EEB4423AA4)
    }

    [Fact]
    public void Each_family_change_moves_the_hash_and_two_families_hash_differently()
    {
        var c = new SimConfig();
        var t = TuneConstants.Default;
        var melee = c with { Tunables = t with { Melee = t.Melee with { KickPushScale = 0.2f } } };
        var movement = c with { Tunables = t with { Movement = t.Movement with { LedgeChargeAirGravity = 3f } } };
        var scoring = c with { Tunables = t with { Scoring = t.Scoring with { SaviorWindow = 6f } } };
        var both = c with { Tunables = t with { Melee = melee.Tunables.Melee, Scoring = scoring.Tunables.Scoring } };
        ulong[] hashes = [c.Hash(), melee.Hash(), movement.Hash(), scoring.Hash(), both.Hash()];
        Assert.Equal(hashes.Length, hashes.Distinct().Count());
        // the same value in another field of the same family is another config
        Assert.NotEqual(melee.Hash(), (c with { Tunables = t with { Melee = t.Melee with { HopCancelCarry = 0.2f } } }).Hash());
        // the M2 field still hashes as it did beside unchanged families
        var tap = c with { Tunables = t with { LascannonTapReload = 0.5f } };
        Assert.NotEqual(c.Hash(), tap.Hash());
        Assert.Equal(tap.Hash(), (c with { Tunables = new TuneConstants { LascannonTapReload = 0.5f } }).Hash());
    }

    [Fact]
    public void The_timing_enum_keeps_its_old_numbers_and_gains_reload_and_death()
    {
        Assert.Equal(0, (int)TuneTiming.Live);
        Assert.Equal(1, (int)TuneTiming.NextAction);
        Assert.Equal(2, (int)TuneTiming.NextSpawn);
        Assert.Equal(3, (int)TuneTiming.NextMatch);
        Assert.Equal(4, (int)TuneTiming.NextReload);
        Assert.Equal(5, (int)TuneTiming.NextDeath);
        Assert.Equal("NEXT RELOAD", TuningPanelModel.TimingTag(TuneTiming.NextReload));
        Assert.Equal("NEXT DEATH", TuningPanelModel.TimingTag(TuneTiming.NextDeath));
        Assert.Equal("NEXT ACTION", TuningPanelModel.TimingTag(TuneTiming.NextAction));
        Assert.Equal("", TuningPanelModel.TimingTag(TuneTiming.Live));
    }

    [Fact]
    public void The_clip_row_applies_at_the_next_reload()
    {
        var clip = TuneCatalog.Default.Find("weapon/{target}/ammo_clip")!;
        Assert.Equal(TuneTiming.NextReload, clip.Timing);
    }

    [Fact]
    public void The_family_registrations_build_and_keep_their_id_ranges()
    {
        Assert.Equal(700, TuneCatalog.MeleeFirstId);
        Assert.Equal(900, TuneCatalog.PerksFirstId);
        Assert.Equal(1000, TuneCatalog.MovementFirstId);
        Assert.Equal(1200, TuneCatalog.DamageRulesFirstId);
        Assert.Equal(1300, TuneCatalog.ScoringFirstId);
        Assert.NotNull(TuneCatalog.Default);
        (IEnumerable<TuneRow> Rows, int First, int End)[] families =
        [
            (TuneCatalog.MeleeRows(), 700, 900), (TuneCatalog.PerkRows(), 900, 1000), (TuneCatalog.MovementRows(), 1000, 1200),
            (TuneCatalog.DamageRuleRows(), 1200, 1300), (TuneCatalog.ScoringRows(), 1300, 1500),
        ];
        foreach (var (rows, first, end) in families)
            foreach (var r in rows) Assert.InRange(r.Id, first, end - 1);
        // every family's row is in the default catalog

        foreach (var (rows, _, _) in families) foreach (var r in rows) Assert.Equal(r.Key, TuneCatalog.Default.Find(r.Key)!.Key);   // M3d: Equal, not Same (a key built from parts is a new string each enumeration)

    }

    [Fact]
    public void A_composite_target_composes_and_splits()
    {
        Assert.Equal('#', TuneTargets.Part);
        string n = TuneTargets.Compose("sm_mp_melee_chainsword", "light1");
        Assert.Equal("sm_mp_melee_chainsword#light1", n);
        Assert.Equal(("sm_mp_melee_chainsword", (string?)"light1"), TuneTargets.Split(n));
        Assert.Equal(("sm_mp_melee_chainsword", (string?)null), TuneTargets.Split("sm_mp_melee_chainsword"));
        foreach (var bad in new[] { "", "a#b", "a@b", "a/b", "a+b" }) Assert.Throws<ArgumentException>(() => TuneTargets.Compose("sm_mp_melee_chainsword", bad));
        foreach (var bad in new[] { "", "a#b", "a/b" }) Assert.Throws<ArgumentException>(() => TuneTargets.Compose(bad, "light1"));
    }

    [Fact]
    public void Composite_twins_share_a_stem_and_keep_their_part()
    {
        // the power axe and the chain axe are twins PerkValues.ItemName knows
        string loyal = TuneTargets.Compose("sm_mp_melee_power_axe", "heavy2"), chaos = TuneTargets.Compose("csm_mp_melee_chain_axe", "heavy2");
        Assert.Equal(TuneTwins.Stem(loyal), TuneTwins.Stem(chaos));
        Assert.Equal(TuneTwins.Stem("sm_mp_melee_power_axe") + "#heavy2", TuneTwins.Stem(loyal));
        Assert.NotEqual(TuneTwins.Stem(loyal), TuneTwins.Stem(TuneTargets.Compose("csm_mp_melee_chain_axe", "heavy1")));
        Assert.NotEqual(TuneTwins.Stem(loyal), TuneTwins.Stem("sm_mp_melee_power_axe"));
        // a relic twin by the fallback stem
        Assert.Equal(TuneTwins.Stem("sm_mp_melee_test_blade#light1"), TuneTwins.Stem("sm_mp_melee_test_blade_gold#light1"));
        string[] names = [loyal, TuneTargets.Compose("sm_mp_melee_power_axe", "light1"), chaos];
        Assert.Equal([0, 2], TuneTwins.Of(names, 0));
        // plain names stem as before
        Assert.Equal("Bolter", TuneTwins.Stem("csm_mp_ranged_bolter"));
    }

    [Fact]
    public void The_perk_slot_api_is_there_and_empty_until_filled()
    {
        var c = new SimConfig();
        Assert.Empty(TunePerks.Tunable(c, TuneCatalog.Default));
        Assert.Empty(TunePerks.SlotsOf(c, TuneCatalog.Default, 0));
        var row = TuneCatalog.Default.Find("weapon/{target}/ammo_clip")!;
        var slot = new TunePerkSlot(row, 1, 2, "Bolter");
        Assert.Equal((ushort)1, slot.Target);
        Assert.Equal((byte)2, slot.Variant);
    }
}

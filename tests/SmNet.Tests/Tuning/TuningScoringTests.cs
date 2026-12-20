using SmSim;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M3d (plan m3-architect.md section 2 "M3d", narrowed by decision 2026-12-20 lead 63: the per-kill, headshot and assist score values are not offered): the Scoring &amp; pickups tab's
/// editable rows (savior window, long-shot distance, control-point spawn extra, the pickup rows) and the Rapid Deployment rows on the Perks tab. The defaults equal the old constants (no hash pin
/// moves), each edit reaches its reader at its timing class, and the M1 read-only mirrors stay. Synthetic configs only.
/// </summary>
public class TuningScoringTests
{
    static TuneRow Row(string key) => TuneCatalog.Default.Find(key) ?? throw new ArgumentException(key);
    static TuneEntry At(string key, float value, ushort target = TuneEntry.GlobalTarget) => new(Row(key).Id, target, TuneEntry.BaseVariant, value);
    static TuningResult Apply(SimConfig join, params TuneEntry[] entries) => TuningApply.Resolve(join, TuningSet.FromEntries(entries));

    static readonly SimConfig Drops = PickupTests.Config;

    // ---- defaults (EMPTY) ----

    [Fact]
    public void The_scoring_constants_default_to_the_renamed_constants_and_the_literals()
    {
        var s = TuneScoringConstants.Default;
        Assert.Equal(SpawnTimes.DefaultPointExtraSeconds, s.PointExtraSeconds);
        Assert.Equal(SpawnTimes.DefaultRapidHomeFactor, s.RapidHomeFactor);
        Assert.Equal(SpawnTimes.DefaultRapidPointFactor, s.RapidPointFactor);
        Assert.Equal(Loadouts.DefaultRapidDeploymentSeconds, s.RapidDeploymentSeconds);
        Assert.Equal(ServerRewards.DefaultSaviorWindow, s.SaviorWindow);
        Assert.Equal(ServerRewards.DefaultLongShotDistance, s.LongShotDistance);
        Assert.Equal([5f, 0.6f, 0.7f, 3f, 5f, 75f], new[] { s.PointExtraSeconds, s.RapidHomeFactor, s.RapidPointFactor, s.RapidDeploymentSeconds, s.SaviorWindow, s.LongShotDistance });
    }

    [Fact]
    public void The_Classic_hash_with_the_spawn_times_block_is_unchanged_at_the_default_and_moves_with_an_edit()
    {
        var c = new SimConfig();
        Assert.True(SpawnTimes.Active(c));   // the spawn-times block is written
        Assert.Equal(0x08270266E990517BUL, c.Hash());   // the synthetic pin TuningEmptyTests and MusouIsolationTests hold
        Assert.Equal(0x7F662F7254C77AA1UL, (c with { Extras = ContentExtras.All }).Hash());   // melee-1221 M1: the MeleeOverhaul flag (was 0x9162B9EEB4423AA4)
        var t = TuneConstants.Default;
        ulong[] edited =
        [
            (c with { Tunables = t with { Scoring = t.Scoring with { PointExtraSeconds = 4f } } }).Hash(),
            (c with { Tunables = t with { Scoring = t.Scoring with { RapidHomeFactor = 0.5f } } }).Hash(),
            (c with { Tunables = t with { Scoring = t.Scoring with { RapidPointFactor = 0.5f } } }).Hash(),
            (c with { Tunables = t with { Scoring = t.Scoring with { RapidDeploymentSeconds = 2f } } }).Hash(),
            (c with { Tunables = t with { Scoring = t.Scoring with { SaviorWindow = 4f } } }).Hash(),
            (c with { Tunables = t with { Scoring = t.Scoring with { LongShotDistance = 60f } } }).Hash(),
        ];
        Assert.DoesNotContain(c.Hash(), edited);
        Assert.Equal(edited.Length, edited.Distinct().Count());
    }

    // ---- the catalog ----

    [Fact]
    public void The_rows_sit_in_their_tabs_and_id_ranges_and_the_mirrors_stay_read_only()
    {
        var cat = TuneCatalog.Default;
        string[] scoring = ["scoring/reward_savior_window", "scoring/reward_long_shot_distance", "scoring/spawn_point_extra"];
        string[] perks = ["perk/rapid_home_factor", "perk/rapid_point_factor", "perk/rapid_old_rule_seconds"];
        string[] pickups = ["pickup/drop_most_live", "pickup/drop_ground_search", "pickup/{target}/drop_weight", "pickup/{target}/drop_lifetime", "pickup/{target}/collect_radius",
            "ammodrop/{target}/ammo_rounds", "grenadedrop/{target}/grenade_items"];
        foreach (string key in scoring.Concat(perks).Concat(pickups))
        {
            var r = Row(key);
            Assert.InRange(r.Id, TuneCatalog.ScoringFirstId, (ushort)1499);
            Assert.False(r.ReadOnly, key);
            Assert.Equal(TuneScope.Classic, r.Scope);
            Assert.Equal(perks.Contains(key) ? TuneTab.Perks : TuneTab.Scoring, r.Tab);
        }
        Assert.Equal(TuneTiming.Live, Row("scoring/reward_savior_window").Timing);
        Assert.Equal(TuneTiming.Live, Row("scoring/reward_long_shot_distance").Timing);
        Assert.All(["scoring/spawn_point_extra", .. perks], k => Assert.Equal(TuneTiming.NextDeath, Row(k).Timing));
        // the M1 read-only mirrors (ids 100..107) are unchanged
        var mirrors = cat.InTab(TuneTab.Scoring).Where(r => r.Mirrors is not null).ToList();
        Assert.Equal(8, mirrors.Count);
        Assert.All(mirrors, r => Assert.True(r.ReadOnly && r.Id is >= 100 and <= 107));
        // the score values per kill, headshot and assist are not offered (decision 2026-12-20)
        Assert.DoesNotContain(cat.Rows, r => r.Key.Contains("kill_score") || r.Key.Contains("headshot") || r.Key.Contains("assist"));
    }

    [Fact]
    public void A_config_without_pickups_hides_and_refuses_the_pickup_rows()
    {
        var c = new SimConfig();
        Assert.Null(c.Pickups);
        foreach (var r in TuneCatalog.Default.Rows.Where(r => r.Key.StartsWith("pickup/", StringComparison.Ordinal) || r.Key.StartsWith("ammodrop/", StringComparison.Ordinal) || r.Key.StartsWith("grenadedrop/", StringComparison.Ordinal)))
        {
            Assert.False(TuningPanelModel.Visible(r, c), r.Key);
            ushort target = r.IsList ? (ushort)0 : TuneEntry.GlobalTarget;
            Assert.Equal(TuneRefusal.NotLoaded, TuningApply.Check(c, new TuneEntry(r.Id, target, TuneEntry.BaseVariant, 1f)));
            if (r.IsList) Assert.All(Enumerable.Range(0, r.TargetNames!(c).Count), t => Assert.False(r.Applies(c, t)));
        }
        Assert.True(TuningPanelModel.Visible(Row("pickup/drop_most_live"), Drops));
    }

    // ---- the panel on the real catalog (M3 review B1) ----

    [Fact]
    public void Each_pickup_list_on_the_panel_has_one_target_kind_and_every_target_is_reachable()
    {
        // two pickup types, three weapons, two thrown items: the amount rows (weapons, thrown items) must not sit under a pickup type, and weapon 2 (past the pickup count) must be listed
        var c = Drops;
        Assert.Equal(2, c.Pickups!.Types.Count);
        Assert.Equal(3, c.Weapons.Count);
        var m = new TuningPanelModel(TuneCatalog.Default) { Tab = TuneTab.Scoring };
        var items = m.ItemList(c);
        var live = TuningSet.Empty;
        foreach (var row in TuneCatalog.Default.InTab(TuneTab.Scoring).Where(r => r.IsList))
        {
            var names = row.TargetNames!(c);
            string list = TuningPanelModel.ListOf(row);
            // one target list per list: every row of the list names the same targets
            Assert.All(TuneCatalog.Default.InTab(TuneTab.Scoring).Where(r => r.IsList && TuningPanelModel.ListOf(r) == list), r => Assert.Equal(names, r.TargetNames!(c)));
            for (int t = 0; t < names.Count; t++)
            {
                if (!row.Applies(c, t)) continue;
                var item = Assert.Single(items, i => i.List == list && i.Target == t);
                m.Select(item);
                var shown = m.View(c, live).SelectMany(g => g.Rows).Where(r => r.Row.Id == row.Id).ToList();
                Assert.Equal(names[t], Assert.Single(shown).TargetName);
            }
        }
        Assert.Contains(items, i => i.Target == 2 && i.Name == c.Weapons[2].Name);
    }

    // ---- APPLY ----

    [Fact]
    public void Savior_and_long_shot_edits_reach_the_reward_rules()
    {
        var r = Apply(Drops, At("scoring/reward_savior_window", 2f), At("scoring/reward_long_shot_distance", 30f));
        Assert.Empty(r.Refused);
        Assert.Equal(2f, r.Config.Tunables.Scoring.SaviorWindow);
        Assert.Equal(30f, r.Config.Tunables.Scoring.LongShotDistance);
        Assert.Equal([RewardKind.LongShot], ServerRewards.ForKill(r.Config, KillCause.Weapon, 30f));
        Assert.Empty(ServerRewards.ForKill(Drops, KillCause.Weapon, 30f));
        Assert.Equal(2f, Row("scoring/reward_savior_window").Get(r.Config, TuneEntry.GlobalTarget, TuneEntry.BaseVariant));
        Assert.Equal(5f, Row("scoring/reward_savior_window").Get(Drops, TuneEntry.GlobalTarget, TuneEntry.BaseVariant));
    }

    [Fact]
    public void Spawn_extra_and_Rapid_Deployment_edits_reach_the_spawn_times()
    {
        var r = Apply(Drops, At("scoring/spawn_point_extra", 2f), At("perk/rapid_home_factor", 0.4f), At("perk/rapid_point_factor", 0.5f), At("perk/rapid_old_rule_seconds", 1f));
        Assert.Empty(r.Refused);
        var c = r.Config;
        Assert.Equal(2f, SpawnTimes.HomeTime(c, 5f, true), 4);
        Assert.Equal(5f, SpawnTimes.HomeTime(c, 5f, false));
        Assert.Equal(3.5f, SpawnTimes.PointTime(c, 5f, true), 4);   // (5 + 2) x 0.5
        Assert.Equal(7f, SpawnTimes.PointTime(c, 5f, false), 4);
        Assert.Equal(1.5f, SpawnTimes.PointExtra(c, 5f, true), 4);
        // the old rule: min(base, the edited seconds)
        var old = c with { ClassicSpawnTimes = false, Perks = [new PerkSpec(Loadouts.RapidDeploymentPerk, null, PerkKind.Class, 1)], Classes = [Drops.Classes[0] with { PerkChoices = [0], DefaultPerk = 0 }] };
        var s = Loadouts.Choose(old, new PlayerState(1, default, default, 0f, true) { Class = 0 }, -1, -1, -1, -1);
        Assert.True(Loadouts.HasPerk(old, s, Loadouts.RapidDeploymentPerk));
        Assert.Equal(1f, Loadouts.RespawnTime(old, s));
        Assert.Equal(3f, Loadouts.RespawnTime(old with { Tunables = TuneConstants.Default }, s));
    }

    [Fact]
    public void Rapid_Deployment_text_follows_the_default_spawn_times()
    {
        // M3 integration (the data wins): the perk card's line is the home and control-point times the build's defaults give on the default respawn time
        var c = new SimConfig();
        Assert.Equal(5f, c.RespawnTime);
        Assert.Equal(3f, SpawnTimes.HomeTime(c, c.RespawnTime, true), 4);
        Assert.Equal(7f, SpawnTimes.PointTime(c, c.RespawnTime, true), 4);
        Assert.Equal("Respawn time 5 s → 3 s; at a control point 10 s → 7 s.", Perks.RuleText(Loadouts.RapidDeploymentPerk));
    }

    [Fact]
    public void Pickup_edits_reach_the_draw_the_reach_the_lifetime_and_the_amounts()
    {
        const int ammo = 0, grenades = 1, gun = 0, frag = 0;
        var r = Apply(Drops,
            At("pickup/{target}/drop_weight", 0f, ammo), At("pickup/{target}/collect_radius", 2f, grenades), At("pickup/{target}/drop_lifetime", 10f, grenades),
            At("ammodrop/{target}/ammo_rounds", 15f, gun), At("grenadedrop/{target}/grenade_items", 3f, frag), At("pickup/drop_most_live", 8f), At("pickup/drop_ground_search", 20f));
        Assert.Empty(r.Refused);
        var p = r.Config.Pickups!;
        Assert.Equal(0, p.Types[ammo].Weight);
        Assert.Equal(1, Pickups.Draw(p, 5, 1));   // only the grenade drop is left in the draw
        Assert.Equal(2f, p.Types[grenades].Radius);
        Assert.Equal(300u, p.Types[grenades].LifetimeTicks(r.Config));
        Assert.Equal(15, p.Types[ammo].WeaponAmount(gun));
        Assert.Equal(3, p.Types[grenades].ThrownAmount(frag));
        Assert.Equal((8, 20f), (p.MaxLive, p.GroundSearch));
        // the other values and the lists' lengths are kept
        Assert.Equal(Drops.Pickups!.Types[ammo].WeaponAmounts.Count, p.Types[ammo].WeaponAmounts.Count);
        Assert.Equal(Drops.Pickups!.Types[ammo].WeaponAmount(1), p.Types[ammo].WeaponAmount(1));
        Assert.Equal(Drops.Pickups!.Types[grenades].Weight, p.Types[grenades].Weight);
        // the ammo row lists the weapons, the grenade row the thrown items; each reads its own drop kind
        Assert.Equal(TuneCatalog.WeaponNames(Drops), Row("ammodrop/{target}/ammo_rounds").TargetNames!(Drops));
        Assert.Equal(TuneCatalog.ThrownNames(Drops), Row("grenadedrop/{target}/grenade_items").TargetNames!(Drops));
        Assert.Equal(60f, Row("ammodrop/{target}/ammo_rounds").Get(Drops, gun, TuneEntry.BaseVariant));
        Assert.Equal(1f, Row("grenadedrop/{target}/grenade_items").Get(Drops, frag, TuneEntry.BaseVariant));
        Assert.Equal(["test_drop_ammo", "test_drop_grenades"], Row("pickup/{target}/drop_weight").TargetNames!(Drops));
    }

    [Fact]
    public void Pickup_rows_refuse_fractions_and_past_the_message_limit()
    {
        Assert.Equal(TuneRefusal.NotWhole, TuningApply.Check(Drops, At("ammodrop/{target}/ammo_rounds", 1.5f, 0)));
        Assert.Equal(TuneRefusal.NotWhole, TuningApply.Check(Drops, At("pickup/{target}/drop_weight", 0.5f, 0)));
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(Drops, At("pickup/drop_most_live", 65f)));
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(Drops, At("pickup/drop_most_live", 0f)));
        Assert.Equal(TuneRefusal.UnknownTarget, TuningApply.Check(Drops, At("pickup/{target}/drop_weight", 1f, 2)));   // two pickup types
    }

    [Fact]
    public void Scoring_rows_refuse_out_of_range_values()
    {
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(Drops, At("scoring/reward_savior_window", -1f)));
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(Drops, At("perk/rapid_home_factor", -0.1f)));
        Assert.Equal(TuneRefusal.NotFinite, TuningApply.Check(Drops, At("scoring/spawn_point_extra", float.NaN)));
    }

    [Fact]
    public void Musou_and_Warfront_never_take_a_scoring_edit()
    {
        Assert.Equal(TuneRefusal.NotInThisMode, TuningApply.Check(Drops with { Extras = ContentExtras.Musou }, At("scoring/reward_savior_window", 2f)));
        Assert.Equal(TuneRefusal.NotInThisMode, TuningApply.Check(Drops with { Extras = ContentProfiles.WarfrontProfile }, At("perk/rapid_home_factor", 0.5f)));
    }

    [Fact]
    public void A_round_trip_through_an_export_key_finds_the_same_slot()
    {
        var cat = TuneCatalog.Default;
        foreach (var e in new[] { At("scoring/spawn_point_extra", 1f), At("perk/rapid_point_factor", 1f), At("pickup/drop_most_live", 1f), At("ammodrop/{target}/ammo_rounds", 1f, 1), At("pickup/{target}/drop_lifetime", 1f, 1) })
        {
            string key = cat.KeyOf(e, Drops)!;
            Assert.True(cat.TryParseKey(key, Drops, out ushort row, out ushort target, out byte variant, out string why), why);
            Assert.Equal((e.Row, e.Target, e.Variant), (row, target, variant));
        }
    }
}

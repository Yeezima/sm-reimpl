using System.Numerics;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M1-T1 (evidence APPLY): applying a set. The Body &amp; regen rows set their fields (and the world plays them at their timing class), the lists that wire indices
/// point into are kept by reference, out-of-range, wire-limit and relational entries are refused while the rest of the batch applies, the Scoring rows are read-only mirrors of the
/// host rules, a perk's copy of an item follows a base edit unless the perk changed that field, and Loyalist / Chaos / relic twins are found by name. Synthetic configs only.
/// </summary>
public class TuningApplyTests
{
    static readonly SimConfig Duel = TuningEmptyTests.Duel;
    static TuneRow Row(string key) => TuneCatalog.Default.Find(key) ?? throw new ArgumentException(key);
    static TuneEntry At(string key, float value) => new(Row(key).Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, value);
    static TuneEntry At(TuneRow row, float value) => new(row.Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, value);

    // ---- the catalog ----

    [Fact]
    public void The_catalog_has_the_six_body_rows_and_the_read_only_scoring_mirrors()
    {
        var cat = TuneCatalog.Default;
        var body = cat.Rows.Where(r => r.Tab == TuneTab.BodyRegen && r.Scope == TuneScope.Classic).ToList();
        Assert.Equal(
            ["body/marine/health_max", "body/marine/health_regen_delay", "body/marine/health_regen_rate", "body/marine/armour_max", "body/marine/armour_regen_delay", "body/marine/armour_regen_rate"],
            body.Select(r => r.Key));
        Assert.All(body, r => Assert.False(r.ReadOnly));
        var scoring = cat.Rows.Where(r => r.Tab == TuneTab.Scoring && r.Id < TuneCatalog.WeaponsFirstId).ToList();   // M3d adds editable Scoring rows from id 1300: the M1 rows (ids 100..199) stay mirrors
        Assert.NotEmpty(scoring);
        Assert.All(scoring, r => Assert.True(r.ReadOnly && r.Set is null && r.Mirrors is not null));
        Assert.Contains(scoring, r => r.Key == "scoring/respawn_time" && r.Mirrors == RuleId.RespawnTime);
        // ids and keys unique; every row's value on a fresh config is inside its own range
        Assert.Equal(cat.Rows.Count, cat.Rows.Select(r => r.Id).Distinct().Count());
        Assert.Equal(cat.Rows.Count, cat.Rows.Select(r => r.Key).Distinct().Count());
        foreach (var r in cat.Rows)
        {
            Assert.Same(r, cat.Row(r.Id));
            Assert.Same(r, cat.Find(r.Key));
            var fresh = new SimConfig();
            foreach (int t in r.IsList ? Enumerable.Range(0, r.TargetNames!(fresh).Count).Where(t => r.Applies(fresh, t)) : [TuneEntry.GlobalTarget])   // M2: list rows per target that has the field
            {
                float v = r.Get(fresh, t, TuneEntry.BaseVariant);
                Assert.True(v >= r.Min && v <= r.Max, $"{r.Key}[{t}]: {v} outside {r.Min}..{r.Max}");
            }
        }
        Assert.True(cat.Version >= 1);
        Assert.All(cat.Rows.Where(r => r.Scope == TuneScope.Classic), r => Assert.True(r.Id < TuneCatalog.ExtrasFirstId));
    }

    [Fact]
    public void A_catalog_refuses_duplicate_ids_or_keys_and_a_core_row_in_the_extras_range()
    {
        var a = Synthetic.A;
        Assert.Throws<InvalidOperationException>(() => TuneCatalog.Of(1, [a, a with { Key = "test/other" }]));
        Assert.Throws<InvalidOperationException>(() => TuneCatalog.Of(1, [a, a with { Id = 99 }]));
        Assert.Throws<InvalidOperationException>(() => TuneCatalog.Of(1, [a with { Id = TuneCatalog.ExtrasFirstId }]));
        Assert.Throws<InvalidOperationException>(() => TuneCatalog.Of(1, [a with { Min = 5, Max = 1 }]));
    }

    // ---- Body & regen ----

    [Fact]
    public void Each_body_row_sets_its_field_and_nothing_else()
    {
        (string Key, float Value, Func<SimConfig, float> Field)[] rows =
        [
            ("body/marine/health_max", 175f, c => c.HealthMax),
            ("body/marine/health_regen_delay", 9f, c => c.HealthRegenDelay),
            ("body/marine/health_regen_rate", 7.5f, c => c.HealthRegenRate),
            ("body/marine/armour_max", 60f, c => c.ShieldMax),
            ("body/marine/armour_regen_delay", 0.5f, c => c.ShieldRegenDelay),
            ("body/marine/armour_regen_rate", 12f, c => c.ShieldRegenRate),
        ];
        foreach (var (key, value, field) in rows)
        {
            var c = TuningApply.Apply(Duel, TuningSet.Empty.With(At(key, value)));
            Assert.Equal(value, field(c));
            Assert.Equal(value, Row(key).Get(c, TuneEntry.GlobalTarget, TuneEntry.BaseVariant));
            var back = c with { HealthMax = Duel.HealthMax, HealthRegenDelay = Duel.HealthRegenDelay, HealthRegenRate = Duel.HealthRegenRate,
                ShieldMax = Duel.ShieldMax, ShieldRegenDelay = Duel.ShieldRegenDelay, ShieldRegenRate = Duel.ShieldRegenRate };
            Assert.Equal(Duel, back);   // only that field moved
        }
    }

    [Fact]
    public void A_whole_batch_applies_and_the_lists_wire_indices_point_into_are_kept()
    {
        var c = Duel with { Thrown = [], Perks = [], PlayerUpgrades = [], JumpPacks = [], Evades = [] };
        var set = TuningSet.FromEntries([At("body/marine/health_max", 150f), At("body/marine/armour_max", 75f), At("body/marine/armour_regen_rate", 50f)]);
        var t = TuningApply.Apply(c, set);
        Assert.Equal((150f, 75f, 50f), (t.HealthMax, t.ShieldMax, t.ShieldRegenRate));
        Assert.Same(c.Weapons, t.Weapons); Assert.Same(c.Classes, t.Classes); Assert.Same(c.Thrown, t.Thrown); Assert.Same(c.Perks, t.Perks);
        Assert.Same(c.PlayerUpgrades, t.PlayerUpgrades); Assert.Same(c.JumpPacks, t.JumpPacks); Assert.Same(c.Evades, t.Evades); Assert.Same(c.Bodies, t.Bodies);
        Assert.Same(c.Reactions, t.Reactions); Assert.Same(c.Cancel, t.Cancel); Assert.Same(c.Rules, t.Rules);
        Assert.Equal(c.Extras, t.Extras);
    }

    [Fact]
    public void Max_health_and_armour_apply_at_the_next_spawn_and_regeneration_live()
    {
        var w = new World(Duel, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0, 30, 0), MathF.PI)]);
        w.Spawn(1);
        var idle = (Func<int, PlayerInput>)(id => new PlayerInput(w.Tick, 0f, 0f, 0f, InputButtons.None));
        w.Step(idle);
        Assert.Equal((100f, 40f), (w.Players[1].Health, w.Players[1].Shield));
        w.DevSetTuning(TuningSet.FromEntries([At("body/marine/health_max", 200f), At("body/marine/armour_max", 120f), At("body/marine/armour_regen_rate", 60f), At("body/marine/armour_regen_delay", 0f)]));
        w.Step(idle);
        Assert.Equal(100f, w.Players[1].Health);                  // not raised in this life ...
        for (int i = 0; i < 30; i++) w.Step(idle);
        Assert.InRange(w.Players[1].Shield, 101f, 103f);          // ... but armour regenerates live past the old 40, at the new rate (60/s for 31 ticks: 102), towards the new maximum
        w.Spawn(1);                                               // a new life
        Assert.Equal((200f, 120f), (w.Players[1].Health, w.Players[1].Shield));
    }

    // ---- refusals ----

    [Fact]
    public void Out_of_range_unfinite_read_only_unknown_and_wrong_target_entries_are_refused_and_the_rest_applies()
    {
        var good = At("body/marine/health_max", 130f);
        var set = TuningSet.FromEntries(
        [
            good,
            At("body/marine/armour_max", -1f),                          // below its minimum
            At("body/marine/health_regen_rate", float.NaN),             // not finite
            At("body/marine/health_regen_delay", float.PositiveInfinity),
            At("scoring/respawn_time", 2f),                             // a host rule's value: read-only here
            new TuneEntry(60000, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, 1f),   // no such row
            new TuneEntry(Row("body/marine/armour_regen_rate").Id, 0, TuneEntry.BaseVariant, 1f),   // a global row has no list target
            new TuneEntry(Row("body/marine/armour_regen_delay").Id, TuneEntry.GlobalTarget, 0, 1f),  // nor a perk variant
        ]);
        var r = TuningApply.Resolve(Duel, set);
        Assert.Equal(130f, r.Config.HealthMax);
        Assert.Equal(good, Assert.Single(r.Applied.Entries));
        var reasons = r.Refused.ToDictionary(x => x.Entry, x => x.Reason);
        Assert.Equal(7, reasons.Count);
        Assert.Equal(TuneRefusal.OutOfRange, reasons[At("body/marine/armour_max", -1f)]);
        Assert.Equal(TuneRefusal.NotFinite, reasons[At("body/marine/health_regen_delay", float.PositiveInfinity)]);
        Assert.Equal(TuneRefusal.ReadOnly, reasons[At("scoring/respawn_time", 2f)]);
        Assert.Equal(TuneRefusal.UnknownRow, reasons[new TuneEntry(60000, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, 1f)]);
        Assert.Equal(TuneRefusal.UnknownTarget, reasons[new TuneEntry(Row("body/marine/armour_regen_rate").Id, 0, TuneEntry.BaseVariant, 1f)]);
        Assert.Equal(TuneRefusal.UnknownTarget, reasons[new TuneEntry(Row("body/marine/armour_regen_delay").Id, TuneEntry.GlobalTarget, 0, 1f)]);
        Assert.Contains(r.Refused, x => x.Reason == TuneRefusal.NotFinite && float.IsNaN(x.Entry.Value));
    }

    /// <summary>Synthetic rows on the single-weapon fields: a pair with a relation (fall-off start before end), a whole number with a wire limit, a stepped value.</summary>
    static class Synthetic
    {
        public static readonly TuneRow A = new(1, "test/falloff_start", TuneTab.Weapons, "Fall-off start", "m", 0f, 500f, 0f, TuneTiming.Live)
        {
            Get = (c, _, _) => c.FallOffStart, Set = (c, _, _, v) => c with { FallOffStart = v },
            Relation = (c, _, _) => c.FallOffStart <= c.FallOffEnd, RelationNote = "fall-off start at most its end",
        };
        public static readonly TuneRow B = new(2, "test/falloff_end", TuneTab.Weapons, "Fall-off end", "m", 0f, 500f, 0f, TuneTiming.Live)
        {
            Get = (c, _, _) => c.FallOffEnd, Set = (c, _, _, v) => c with { FallOffEnd = v },
            Relation = (c, _, _) => c.FallOffStart <= c.FallOffEnd, RelationNote = "fall-off start at most its end",
        };
        public static readonly TuneRow Clip = new(3, "test/clip", TuneTab.Weapons, "Clip", "rounds", 1f, 100000f, 1f, TuneTiming.NextAction)
        {
            Get = (c, _, _) => c.ClipSize, Set = (c, _, _, v) => c with { ClipSize = (int)v }, Whole = true, WireMax = 65535f, WireNote = "a u16 in the own record",
        };
        public static readonly TuneRow Stepped = new(4, "test/range", TuneTab.Weapons, "Range", "m", 10f, 500f, 5f, TuneTiming.Live)
        {
            Get = (c, _, _) => c.MaxRange, Set = (c, _, _, v) => c with { MaxRange = v },
        };
        public static readonly TuneCatalog Catalog = TuneCatalog.Of(1, [A, B, Clip, Stepped]);
    }

    [Fact]
    public void A_value_past_the_wire_limit_a_fraction_for_a_whole_number_and_an_off_step_value_are_refused()
    {
        var cat = Synthetic.Catalog;
        var r = TuningApply.Resolve(Duel, TuningSet.FromEntries([At(Synthetic.Clip, 70000f)]), cat);
        Assert.Equal(TuneRefusal.WireLimit, Assert.Single(r.Refused).Reason);
        Assert.Same(Duel, r.Config);
        Assert.Equal(TuneRefusal.NotWhole, Assert.Single(TuningApply.Resolve(Duel, TuningSet.FromEntries([At(Synthetic.Clip, 12.5f)]), cat).Refused).Reason);
        Assert.Equal(60, TuningApply.Apply(Duel, TuningSet.FromEntries([At(Synthetic.Clip, 60f)]), cat).ClipSize);
        Assert.Equal(TuneRefusal.OffStep, Assert.Single(TuningApply.Resolve(Duel, TuningSet.FromEntries([At(Synthetic.Stepped, 102f)]), cat).Refused).Reason);
        Assert.Equal(105f, TuningApply.Apply(Duel, TuningSet.FromEntries([At(Synthetic.Stepped, 105f)]), cat).MaxRange);
        Assert.Equal(TuneRefusal.None, TuningApply.Check(Duel, At(Synthetic.Clip, 65535f), cat));
        Assert.Equal(TuneRefusal.WireLimit, TuningApply.Check(Duel, At(Synthetic.Clip, 65536f), cat));
    }

    [Fact]
    public void A_pair_that_breaks_a_relation_is_refused_and_a_consistent_pair_applies()
    {
        var cat = Synthetic.Catalog;
        var c = Duel with { FallOffStart = 250f, FallOffEnd = 250f };   // the single-weapon fall-off: 250 .. 250
        var bad = TuningApply.Resolve(c, TuningSet.FromEntries([At(Synthetic.A, 300f)]), cat);
        Assert.Equal(TuneRefusal.Relational, Assert.Single(bad.Refused).Reason);
        Assert.Same(c, bad.Config);
        // both ends moved together: start 300, end 400 (the start alone would break the relation; the batch is checked as a whole)
        var good = TuningApply.Resolve(c, TuningSet.FromEntries([At(Synthetic.A, 300f), At(Synthetic.B, 400f)]), cat);
        Assert.Empty(good.Refused);
        Assert.Equal((300f, 400f), (good.Config.FallOffStart, good.Config.FallOffEnd));
        // one good edit beside a bad pair keeps applying
        var mixed = TuningApply.Resolve(c, TuningSet.FromEntries([At(Synthetic.A, 300f), At(Synthetic.B, 280f), At(Synthetic.Stepped, 120f)]), cat);
        Assert.Equal(120f, mixed.Config.MaxRange);
        Assert.Equal((250f, 250f), (mixed.Config.FallOffStart, mixed.Config.FallOffEnd));
        Assert.Equal(2, mixed.Refused.Count);
        Assert.All(mixed.Refused, x => Assert.Equal(TuneRefusal.Relational, x.Reason));
    }

    // ---- host-rule mirrors ----

    [Fact]
    public void The_scoring_mirrors_read_the_host_rules_in_force()
    {
        var ruled = RuleSet.Apply(Duel, RuleSet.Default.With(RuleId.RespawnTime, 100).With(RuleId.ScoreLimit, 75).With(RuleId.CaptureTime, 30));
        float Mirror(SimConfig c, string key) => Row(key).Get(c, TuneEntry.GlobalTarget, TuneEntry.BaseVariant);
        Assert.Equal(Duel.RespawnTime, Mirror(Duel, "scoring/respawn_time"));
        Assert.Equal(10f, Mirror(ruled, "scoring/respawn_time"));
        Assert.Equal(75f, Mirror(ruled, "scoring/score_limit"));
        Assert.Equal(30f, Mirror(ruled, "scoring/capture_time"));
        Assert.Equal(RuleCatalog.Of(RuleId.TimeLimit).Default, Mirror(ruled, "scoring/time_limit"));
    }

    // ---- perk copies and twins ----

    static WeaponSpec Gun(string name, float damage, float range = 250f) =>
        new(name, WeaponSlot.Ranged, TriggerKind.FullAuto, damage, 0.1f, 30, 300, 1f, range, range, range, 1f, 1f, 1f, 1f, 1f);

    [Fact]
    public void A_perk_copy_follows_a_base_edit_unless_the_perk_changed_that_field()
    {
        // base damage 20; perk A changes the range only (its damage is the base's), perk B changes the damage
        var a = new UpgradeVariant<WeaponSpec>(["perk_a"], Gun("w", 20f, 300f));
        var b = new UpgradeVariant<WeaponSpec>(["perk_b"], Gun("w", 30f));
        IReadOnlyList<UpgradeVariant<WeaponSpec>> variants = [a, b];
        var carried = TuneCarry.Variants(variants, baseBefore: 20f, baseAfter: 25f, s => s.Damage, (s, v) => s with { Damage = v });
        Assert.Equal(25f, carried[0].Spec.Damage);
        Assert.Equal(300f, carried[0].Spec.MaxRange);   // the perk's own change kept
        Assert.Equal(30f, carried[1].Spec.Damage);      // the perk's damage stays (edited in the Perks tab)
        Assert.Same(b, carried[1]);
        Assert.Equal(a.Upgrades, carried[0].Upgrades);
        // nothing to carry: the same list
        Assert.Same(variants, TuneCarry.Variants(variants, 20f, 20f, s => s.Damage, (s, v) => s with { Damage = v }));
        Assert.Same(variants, TuneCarry.Variants(variants, 40f, 45f, s => s.Damage, (s, v) => s with { Damage = v }));
        IReadOnlyList<UpgradeVariant<WeaponSpec>> none = [];
        Assert.Same(none, TuneCarry.Variants(none, 20f, 25f, s => s.Damage, (s, v) => s with { Damage = v }));
    }

    [Fact]
    public void Twins_are_the_Loyalist_Chaos_and_relic_names_of_one_item()
    {
        string[] names = ["sm_mp_ranged_bolter", "csm_mp_ranged_bolter", "sm_mp_ranged_plasma_gun", "sm_mp_ranged_bolter_gold", "sm_mp_melee_power_axe", "csm_mp_melee_chain_axe", "sm_mp_test_thing", "csm_mp_test_thing"];
        Assert.Equal([0, 1, 3], TuneTwins.Of(names, 0));
        Assert.Equal([0, 1, 3], TuneTwins.Of(names, 3));
        Assert.Equal([2], TuneTwins.Of(names, 2));
        Assert.Equal([4, 5], TuneTwins.Of(names, 5));      // the axe pair by its shared item name
        Assert.Equal([6, 7], TuneTwins.Of(names, 6));      // an unknown item by its stem
        Assert.Empty(TuneTwins.Of(names, 99));
        var linked = TuneTwins.Linked(new TuneEntry(7, 1, TuneEntry.BaseVariant, 5f), names);
        Assert.Equal([0, 1, 3], linked.Select(e => (int)e.Target));
        Assert.All(linked, e => Assert.Equal((7, TuneEntry.BaseVariant, 5f), (e.Row, e.Variant, e.Value)));
        // a perk variant entry is never spread to the twins (their variant lists differ)
        Assert.Single(TuneTwins.Linked(new TuneEntry(7, 1, 0, 5f), names));
        // a global entry has no twins
        Assert.Single(TuneTwins.Linked(new TuneEntry(7, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, 5f), names));
    }
}

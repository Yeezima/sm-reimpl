using System.Numerics;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M2-A (evidence FAIL-APPLY): the Weapons tab and the Equipment tab's Classic rows on synthetic weapons of every kind (hit-scan with penetration, bursts, a raise and spread; heat with
/// brace and vent; charge stages with a projectile shot; a projectile weapon with a blast; a cone with a self-refilling clip) and synthetic grenades and stims. Every row applies to every target that
/// has its field and to no other; perk copies follow a base edit unless the perk changed that field; twins are written together; relations and wire limits refuse; the world plays each row at its
/// timing class (clip at the next reload, reserve and grenades at the next spawn, a projectile's values from the next shot); the SM1 data value is marked where an override changed it. No original
/// values: every number here is made up.
/// </summary>
public class TuningWeaponsTests
{
    const ushort G = TuneEntry.GlobalTarget;
    const byte B = TuneEntry.BaseVariant;
    static TuneRow Row(string key) => TuneCatalog.Default.Find(key) ?? throw new ArgumentException(key);

    static readonly HandlingSet Kick = new(0.1f, 0.5f, 3f, 20f, 10f, 0.1f, 0.2f, 5f, 5f, 1f, 0.05f, 0.1f, 0.1f, 1f, 0.2f);
    static readonly SpreadSpec Scatter = new(new SpreadStances(
    [
        new SpreadSet("hip_idle", new ScatterSet(0.5f, 0.4f, 0.3f, 3f, 2.5f, 4f, 0.2f), Kick),
        new SpreadSet("hip_walk", new ScatterSet(0.8f, 0.7f, 0.3f, 3.5f, 3f, 4f, 0.2f), Kick),
        null,
        new SpreadSet("aim_idle", new ScatterSet(0.2f, 0.2f, 0.1f, 1.5f, 1.5f, 6f, 0.1f), Kick with { TemporaryClimbPerShot = 0.25f }),
    ]), []);

    static WeaponSpec Gun(string name, float damage) => new(name, WeaponSlot.Ranged, TriggerKind.FullAuto, damage, 0.1f, 30, 300, 1f, 250f, 50f, 200f, 0.5f, 2f, 1f, 2.5f, 0.7f);

    /// <summary>Hit-scan: penetration, a 2-round burst, a raise, spread; two perk copies (one changes the range only, one the damage).</summary>
    static readonly WeaponSpec Rifle = Gun("sm_mp_ranged_testrifle", 20f) with
    {
        Pierce = new PierceSpec(10f, 4f, null, false) { BodyCost = 6f, HeadCost = 8f },
        BurstLength = 2, BurstInterval = 0.05f, RaiseDelay = 0.2f, Spread = Scatter,
        Variants =
        [
            new(["perk_range"], Gun("sm_mp_ranged_testrifle", 20f) with { MaxRange = 300f, BurstLength = 2, BurstInterval = 0.05f, RaiseDelay = 0.2f }),
            new(["perk_damage"], Gun("sm_mp_ranged_testrifle", 26f) with { BurstLength = 2, BurstInterval = 0.05f, RaiseDelay = 0.2f }),
        ],
    };
    /// <summary>The rifle's Chaos twin.</summary>
    static readonly WeaponSpec ChaosRifle = Rifle with { Name = "csm_mp_ranged_testrifle", Variants = [] };

    static readonly WeaponSpec Heater = Gun("sm_mp_exotic_testheater", 30f) with
    {
        Heat = new HeatSpec(10f, 100f, 70f, 20f, 25f, 0.5f, 1.5f) { OverheatSpeed = 0.5f, OverheatSpeedTime = 1.5f },
        Brace = new BraceSpec(0.08f, 6f) { EnterTime = 0.4f, ExitTime = 0.3f },
        Vent = new VentSpec([new(0f, 50f), new(1f, 80f)], 1.5f, 0.3f, 0.7f),
    };

    static readonly DamageSpec Blow = new(80f, 40f, 1f, 1f, 1f, 1f, false);
    static ProjectileSpec Shell(float speed) => new("ebps/test_shell", speed, 5f, "raycast", 0.1f, [new(0f, 0f)], true, true, false, 0, 0f, 2f, 0, null,
        new SplashSpec(4f, Blow, [new(0f, 1f), new(4f, 0.2f)], true, false, "target_all"));

    static readonly WeaponSpec Launcher = Gun("sm_mp_ranged_testlauncher", 10f) with { Delivery = DeliveryKind.Projectile, Projectile = Shell(40f), ShotCooldown = 0.5f };

    static readonly WeaponSpec Charger = Gun("sm_mp_ranged_testcharger", 15f) with
    {
        Heat = new HeatSpec(5f, 100f, 70f, 30f, 25f, 0.5f, 1.5f),
        Charge = new ChargeSpec(Shots.SecondaryAbility,
        [
            new("1.charge_light", 0f, 10f, 0.8f, null),
            new("4.charge_heavy", 1.1f, 28f, 0.6f, new ChargeShot(DeliveryKind.Projectile, new DamageSpec(60f, 30f, 1f, 1f, 1f, 1f, false), 250f, 0.4f, 5, 40f, 0.1f, Shell(30f))),
        ], 0f, 1f, false, 2),
    };

    static ChargeShot Bolt(float damage) => new(DeliveryKind.Projectile, new DamageSpec(damage, damage / 2f, 1f, 1f, 1f, 1f, false), 250f, 0.4f, 3, 20f, 0.05f, Shell(30f));

    /// <summary>Three stages, each with a shot (so every stage row has a target).</summary>
    static readonly WeaponSpec Charger3 = Gun("sm_mp_ranged_testcharger3", 15f) with
    {
        Charge = new ChargeSpec(Shots.SecondaryAbility, [new("1.charge_light", 0f, 5f, 0.9f, Bolt(30f)), new("2.charge_medium", 0.8f, 10f, 0.7f, Bolt(50f)), new("3.charge_heavy", 1.6f, 15f, 0.5f, Bolt(80f))],
            0f, 1f, false, 2),
    };

    static readonly WeaponSpec Melta = Gun("sm_mp_ranged_testmelta", 0f) with
    {
        Delivery = DeliveryKind.Cone,
        Cone = new ConeSpec(8f, 30f, 0.5f, -0.5f, new DamageSpec(90f, 45f, 1f, 1f, 1f, 1f, false), [new(0f, 1f), new(8f, 0.2f)], []),
        Recharge = new RechargeSpec(1f, 2f),
    };

    static ProjectileSpec Grenade(SplashSpec splash) => new("ebps/test_grenade", 15f, 0f, "rigidbody", 0f, [new(0f, 1f)], false, false, false, 3, 1f, 10f, 0, null, splash);

    static readonly ThrownSpec Frag = new("sm_mp_eq_testfrag", 3, 2, 1f, 20f, Grenade(new SplashSpec(5f, Blow, [new(0f, 1f)], true, false, "target_all")))
    {
        Variants = [new(["perk_armory"], new ThrownSpec("sm_mp_eq_testfrag", 4, 3, 1f, 20f, Grenade(new SplashSpec(5f, Blow, [new(0f, 1f)], true, false, "target_all"))))],
    };
    static readonly ThrownSpec Blind = new("sm_mp_eq_testblind", 2, -1, 1f, 20f, Grenade(new SplashSpec(6f, Blow, [], true, false, "target_all") { Blindness = 4f, BlindOnly = true }));
    static readonly ThrownSpec Bomb = new("sm_mp_eq_testbomb", 1, -1, 1f, 20f, Grenade(new SplashSpec(3f, Blow, [], true, false, "target_all") { Lifetime = 3f, Period = 0.5f }) with
    {
        ExtraSplashes = [new SplashSpec(2f, Blow with { Damage = 200f }, [], true, false, "target_all")],
    });
    static readonly ThrownSpec Stim = new("sm_mp_eq_teststim", 1, -1, 30f, 0f, ThrownSpec.NoProjectile)
    {
        Stim = new StimSpec(5f, 0.2f, 0.6f) { ReceivedRanged = 0.5f, ReceivedMelee = 0.6f, ReceivedExplosive = 0.7f, MeleeDamage = 1.5f },
    };

    /// <summary>A match with every kind of weapon and item.</summary>
    internal static readonly SimConfig Armoury = TuningEmptyTests.Duel with
    {
        Weapons = [Rifle, ChaosRifle, Heater, Launcher, Charger, Melta, Charger3],
        Thrown = [Frag, Blind, Bomb, Stim],
        Classes = [new ClassLoadout("test", 0, -1, SimConfig.PlaceholderMeleeSteps) { PrimaryChoices = [0], EquipmentChoices = [0] }],
    };

    static TuneEntry At(string key, int target, float value, byte variant = B) => new(Row(key).Id, (ushort)target, variant, value);
    static TuneEntry Global(string key, float value) => new(Row(key).Id, G, B, value);

    /// <summary>A value the row may take that differs from <paramref name="now"/> and keeps every relation of the synthetic data.</summary>
    static float Other(TuneRow row, float now)
    {
        if (row.Whole) return now - 1f >= row.Min ? now - 1f : now + 1f;
        return now == 0f ? row.Min + (row.Max - row.Min) * 0.01f : now * 0.9f;
    }

    // ---- the catalog ----

    [Fact]
    public void Weapons_and_equipment_rows_have_their_own_id_ranges_unique_keys_and_targets_by_name()
    {
        var cat = TuneCatalog.Default;
        var weapons = cat.InTab(TuneTab.Weapons).ToList();
        var equipment = cat.InTab(TuneTab.Equipment).Where(r => r.Scope == TuneScope.Classic).ToList();
        Assert.True(weapons.Count >= 80, $"{weapons.Count} weapon rows");
        Assert.True(equipment.Count >= 25, $"{equipment.Count} equipment rows");
        Assert.All(weapons, r => Assert.InRange(r.Id, TuneCatalog.WeaponsFirstId, (ushort)599));
        Assert.All(equipment, r => Assert.InRange(r.Id, TuneCatalog.EquipmentFirstId, (ushort)699));
        Assert.All(weapons.Where(r => r.IsList), r => Assert.StartsWith("weapon/{target}/", r.Key));
        Assert.All(equipment.Where(r => r.IsList), r => Assert.StartsWith("thrown/{target}/", r.Key));
        Assert.All(weapons.Concat(equipment), r => Assert.False(r.ReadOnly));
        Assert.Equal(["weapon/lascannon_tap_reload"], weapons.Where(r => !r.IsList).Select(r => r.Key));
        Assert.Equal(["equipment/throw_release", "equipment/throw_duration"], equipment.Where(r => !r.IsList).Select(r => r.Key));
        // the reduced spread set: hip and aimed start, growth, maximum, recovery, recoil (no full 42-field scatter)
        Assert.Equal(["start", "growth", "max", "recovery", "recoil"], weapons.Where(r => r.Key.Contains("/hip_")).Select(r => r.Key[(r.Key.IndexOf("/hip_") + 5)..]));
        Assert.Equal(5, weapons.Count(r => r.Key.Contains("/aimed_")));
        // export keys name targets by wargear name, and read back
        var key = cat.KeyOf(At("weapon/{target}/fire_damage", 2, 31f), Armoury);
        Assert.Equal("weapon/sm_mp_exotic_testheater/fire_damage", key);
        Assert.True(cat.TryParseKey(key!, Armoury, out ushort row, out ushort target, out byte variant, out _));
        Assert.Equal((Row("weapon/{target}/fire_damage").Id, (ushort)2, B), (row, target, variant));
        Assert.True(cat.TryParseKey("weapon/sm_mp_ranged_testrifle/fire_damage@perk_damage", Armoury, out _, out _, out byte v, out _));
        Assert.Equal(1, v);
        Assert.True(cat.TryParseKey("thrown/sm_mp_eq_testbomb/splash2_damage", Armoury, out _, out ushort bomb, out _, out _));
        Assert.Equal(2, bomb);
    }

    [Fact]
    public void Each_row_applies_to_every_target_that_has_its_field_at_the_value_set_and_leaves_the_other_targets_alone()
    {
        var cat = TuneCatalog.Default;
        int applied = 0;
        foreach (var row in cat.Rows.Where(r => r.Tab is TuneTab.Weapons or TuneTab.Equipment && r.Scope == TuneScope.Classic))
        {
            var targets = row.IsList ? Enumerable.Range(0, row.TargetNames!(Armoury).Count).Where(t => row.Applies(Armoury, t)).ToList() : [G];
            Assert.True(targets.Count > 0, $"{row.Key}: no synthetic target has the field");
            foreach (int t in targets)
            {
                float now = row.Get(Armoury, t, B);
                Assert.True(float.IsFinite(now) && now >= row.Min && now <= row.Max, $"{row.Key}[{t}]: {now} outside {row.Min}..{row.Max}");
                float value = Other(row, now);
                var r = TuningApply.Resolve(Armoury, TuningSet.FromEntries([new TuneEntry(row.Id, (ushort)t, B, value)]));
                Assert.True(r.Refused.Count == 0, $"{row.Key}[{t}] = {value}: {string.Join(", ", r.Refused.Select(x => x.Reason))}");
                Assert.Equal(value, row.Get(r.Config, t, B), 4);
                Assert.Equal(1, r.Applied.Count);
                if (row.IsList)
                {
                    var before = row.Key.StartsWith("weapon/") ? Armoury.Weapons.Cast<object>().ToList() : Armoury.Thrown.Cast<object>().ToList();
                    var after = row.Key.StartsWith("weapon/") ? r.Config.Weapons.Cast<object>().ToList() : r.Config.Thrown.Cast<object>().ToList();
                    Assert.Equal(before.Count, after.Count);   // never adds or removes a list entry
                    for (int i = 0; i < before.Count; i++) if (i != t) Assert.Same(before[i], after[i]);
                }
                applied++;
            }
            // a target without the field is refused, not silently ignored
            if (row.IsList)
                foreach (int t in Enumerable.Range(0, row.TargetNames!(Armoury).Count).Where(t => !row.Applies(Armoury, t)))
                    Assert.Equal(TuneRefusal.UnknownTarget, TuningApply.Check(Armoury, new TuneEntry(row.Id, (ushort)t, B, row.Min)));
        }
        Assert.True(applied >= 120, $"{applied} row/target pairs");
    }

    [Fact]
    public void A_row_is_listed_only_for_weapons_with_its_field()
    {
        bool Has(string key, int t) => Row(key).Applies(Armoury, t);
        Assert.True(Has("weapon/{target}/heat_per_shot", 2));
        Assert.False(Has("weapon/{target}/heat_per_shot", 0));                 // the rifle has no heat
        Assert.True(Has("weapon/{target}/pierce_points", 0));
        Assert.False(Has("weapon/{target}/pierce_points", 3));
        Assert.True(Has("weapon/{target}/projectile_speed", 3));
        Assert.False(Has("weapon/{target}/falloff_start", 3));                 // fall-off is hit-scan's
        Assert.True(Has("weapon/{target}/charge2_projectile_speed", 4));
        Assert.False(Has("weapon/{target}/charge1_damage", 4));                // the first stage fires nothing
        Assert.False(Has("weapon/{target}/charge3_time", 4));                  // a third stage it does not have
        Assert.True(Has("weapon/{target}/cone_angle", 5));
        Assert.False(Has("weapon/{target}/ammo_reload", 5));                   // a self-refilling clip has no reload
        Assert.True(Has("weapon/{target}/fire_burst", 0));
        Assert.False(Has("weapon/{target}/fire_burst", 3));                    // bursts are hit-scan's
        Assert.True(Has("weapon/{target}/hip_start", 0));
        Assert.False(Has("weapon/{target}/hip_start", 2));                     // no spread data
        Assert.True(Has("thrown/{target}/splash_blindness", 1));
        Assert.False(Has("thrown/{target}/splash_damage", 1));                 // a blind grenade deals no damage
        Assert.True(Has("thrown/{target}/splash2_radius", 2));
        Assert.True(Has("thrown/{target}/stim_duration", 3));
        Assert.False(Has("thrown/{target}/projectile_speed", 3));              // a stim launches nothing
        Assert.False(Has("thrown/{target}/count", 9));                         // past the list
    }

    // ---- perk copies, twins ----

    [Fact]
    public void A_base_weapon_edit_carries_to_perk_copies_unless_the_perk_changed_that_field()
    {
        var c = TuningApply.Apply(Armoury, TuningSet.FromEntries([At("weapon/{target}/fire_damage", 0, 24f), At("weapon/{target}/fire_range", 0, 260f)]));
        var rifle = c.Weapons[0];
        Assert.Equal((24f, 260f), (rifle.Damage, rifle.MaxRange));
        Assert.Equal(24f, rifle.Variants[0].Spec.Damage);      // perk_range did not change the damage: follows
        Assert.Equal(300f, rifle.Variants[0].Spec.MaxRange);   // ... and keeps its own range
        Assert.Equal(26f, rifle.Variants[1].Spec.Damage);      // perk_damage keeps its own damage
        Assert.Equal(260f, rifle.Variants[1].Spec.MaxRange);   // ... and follows the range
        Assert.Equal(["perk_range"], rifle.Variants[0].Upgrades);
        // a perk copy's own value is its own entry (the Perks tab's @upgrade key) and leaves the base alone
        var p = TuningApply.Apply(Armoury, TuningSet.FromEntries([At("weapon/{target}/fire_damage", 0, 40f, variant: 1)]));
        Assert.Equal((20f, 20f, 40f), (p.Weapons[0].Damage, p.Weapons[0].Variants[0].Spec.Damage, p.Weapons[0].Variants[1].Spec.Damage));
        Assert.Equal("weapon/sm_mp_ranged_testrifle/fire_damage@perk_damage", TuneCatalog.Default.KeyOf(At("weapon/{target}/fire_damage", 0, 40f, variant: 1), Armoury));
        // thrown items too: Favor of the Armory's count is its own; the cooldown it shares follows
        var t = TuningApply.Apply(Armoury, TuningSet.FromEntries([At("thrown/{target}/count", 0, 5f), At("thrown/{target}/cooldown", 0, 2f)]));
        Assert.Equal((5, 2f), (t.Thrown[0].Count, t.Thrown[0].Cooldown));
        Assert.Equal((4, 2f), (t.Thrown[0].Variants[0].Spec.Count, t.Thrown[0].Variants[0].Spec.Cooldown));
    }

    [Fact]
    public void Linked_twins_are_written_together_and_an_unlinked_edit_moves_one()
    {
        var names = TuneCatalog.WeaponNames(Armoury);
        var linked = TuneTwins.Linked(At("weapon/{target}/fire_damage", 1, 33f), names);
        Assert.Equal([0, 1], linked.Select(e => (int)e.Target));
        var c = TuningApply.Apply(Armoury, TuningSet.FromEntries(linked));
        Assert.Equal((33f, 33f), (c.Weapons[0].Damage, c.Weapons[1].Damage));
        Assert.Equal(33f, c.Weapons[0].Variants[0].Spec.Damage);
        var one = TuningApply.Apply(Armoury, TuningSet.FromEntries([At("weapon/{target}/fire_damage", 1, 33f)]));
        Assert.Equal((20f, 33f), (one.Weapons[0].Damage, one.Weapons[1].Damage));
    }

    // ---- relations and limits ----

    [Fact]
    public void Relations_and_wire_limits_refuse_and_a_consistent_pair_applies()
    {
        TuneRefusal Why(params TuneEntry[] entries)
        {
            var r = TuningApply.Resolve(Armoury, TuningSet.FromEntries(entries));
            return r.Refused.Count == 0 ? TuneRefusal.None : r.Refused[0].Reason;
        }
        Assert.Equal(TuneRefusal.Relational, Why(At("weapon/{target}/falloff_start", 0, 210f)));                        // past its end (200)
        Assert.Equal(TuneRefusal.None, Why(At("weapon/{target}/falloff_start", 0, 210f), At("weapon/{target}/falloff_end", 0, 220f)));
        Assert.Equal(TuneRefusal.Relational, Why(At("weapon/{target}/heat_recovery", 2, 100f)));                        // not below the overheat
        Assert.Equal(TuneRefusal.Relational, Why(At("weapon/{target}/fire_raise", 0, 3f)));                             // past 63 ticks
        Assert.Equal(TuneRefusal.None, Why(At("weapon/{target}/fire_raise", 0, 2f)));
        Assert.Equal(TuneRefusal.Relational, Why(At("weapon/{target}/hip_start", 0, 4f)));                              // above the maximum
        Assert.Equal(TuneRefusal.OutOfRange, Why(At("weapon/{target}/ammo_clip", 0, 65536f)));                          // past the u16 the own record holds
        Assert.Equal(TuneRefusal.OutOfRange, Why(At("weapon/{target}/fire_burst", 0, 5f)));                             // the own record holds 4
        Assert.Equal(TuneRefusal.NotWhole, Why(At("weapon/{target}/ammo_clip", 0, 12.5f)));
        Assert.Equal(TuneRefusal.Relational, Why(At("thrown/{target}/initial_count", 0, 4f)));                          // more than the most carried (3)
        Assert.Equal(TuneRefusal.None, Why(At("thrown/{target}/initial_count", 0, 4f), At("thrown/{target}/count", 0, 4f)));
        Assert.Equal(TuneRefusal.OutOfRange, Why(At("thrown/{target}/count", 0, 256f)));
        Assert.Equal(TuneRefusal.Relational, Why(At("thrown/{target}/stim_use_release", 3, 0.8f)));                     // after the use ends
        Assert.Equal(TuneRefusal.Relational, Why(Global("equipment/throw_release", 1f)));                              // after the throw ends
        Assert.Equal(TuneRefusal.UnknownTarget, Why(At("weapon/{target}/heat_per_shot", 0, 5f)));                       // the rifle has no heat
    }

    [Fact]
    public void Brace_times_and_blindness_are_capped_at_what_their_tick_counters_hold()
    {
        // review P1: a brace transition's ticks travel in 6 bits (Brace.MaxTicks 63: 2.1 s at 30 Hz), like the raise
        TuneRefusal Why(TuneEntry e) => TuningApply.Resolve(Armoury, TuningSet.FromEntries([e])).Refused.Select(x => x.Reason).DefaultIfEmpty(TuneRefusal.None).First();
        float tick = Armoury.TickSeconds;
        foreach (var key in new[] { "weapon/{target}/brace_enter", "weapon/{target}/brace_exit" })
        {
            Assert.Equal(TuneRefusal.None, Why(At(key, 2, Brace.MaxTicks * tick)));
            Assert.NotEqual(TuneRefusal.None, Why(At(key, 2, (Brace.MaxTicks + 1) * tick)));
            Assert.NotEqual(TuneRefusal.None, Why(At(key, 2, 5f)));
        }
        // review P2: blindness is held in a byte of ticks (Reaction.MaxTicks 255: 8.5 s at 30 Hz); a longer value would be shown but not played
        Assert.Equal(TuneRefusal.None, Why(At("thrown/{target}/splash_blindness", 1, Reaction.MaxTicks * tick)));
        Assert.NotEqual(TuneRefusal.None, Why(At("thrown/{target}/splash_blindness", 1, (Reaction.MaxTicks + 1) * tick)));
        Assert.NotEqual(TuneRefusal.None, Why(At("thrown/{target}/splash_blindness", 1, 20f)));
    }

    [Fact]
    public void Charge_stage_shot_rows_apply_from_the_next_shot()
    {
        // review N8: a charged shot is fired at the release (a projectile one keeps its launch values), so its rows are Next action
        foreach (var field in new[] { "damage", "armour_damage", "range", "cooldown", "ammo", "heat", "fire_delay", "projectile_speed", "splash_radius", "splash_damage" })
            for (int k = 1; k <= TuneCatalog.ChargeStagesOffered; k++)
                Assert.Equal(TuneTiming.NextAction, Row($"weapon/{{target}}/charge{k}_{field}").Timing);
    }

    // ---- the SM1 data value ----

    [Fact]
    public void The_SM1_data_value_is_marked_where_an_override_changed_it_and_never_moves_equality_or_the_hash()
    {
        var data = Armoury.Weapons.ToArray();
        data[0] = Rifle with { Damage = 17f, Variants = [Rifle.Variants[0], new(["perk_damage"], Rifle.Variants[1].Spec with { Damage = 22f })] };   // the "data" before an owner override
        var c = Armoury with { DataValues = TuneDataValues.Of(data, Armoury.Weapons).WithThrow(0.3f, 0.9f) };
        var damage = Row("weapon/{target}/fire_damage");
        Assert.Equal(17f, damage.DataValue(c, 0, B));
        Assert.True(damage.DataDiffers(c, 0, B));
        Assert.Equal(22f, damage.DataValue(c, 0, 1));                           // a perk copy's data by its upgrades
        Assert.Equal(20f, damage.DataValue(c, 1, B));                           // the twin no override touched: its own value
        Assert.False(damage.DataDiffers(c, 1, B));
        Assert.False(Row("weapon/{target}/hit_head").DataDiffers(c, 0, B));     // a field the override did not change
        Assert.Equal(0.3f, Row("equipment/throw_release").DataValue(c, G, B));
        Assert.True(Row("equipment/throw_duration").DataDiffers(c, G, B));
        Assert.False(Row("body/marine/health_max").DataDiffers(c, G, B));
        Assert.Equal(1, c.DataValues.WeaponCount);
        // not part of equality or the hash; carried by every tuned copy
        Assert.Equal(Armoury, c);
        Assert.Equal(Armoury.Hash(), c.Hash());
        Assert.Same(c.DataValues, TuningApply.Apply(c, TuningSet.FromEntries([At("weapon/{target}/fire_damage", 0, 30f)])).DataValues);
        Assert.Same(TuneDataValues.None, TuneDataValues.Of(Armoury.Weapons, Armoury.Weapons));
        Assert.Same(TuneDataValues.None, new SimConfig().DataValues);
    }

    // ---- the world plays each row at its timing class ----

    static World Match(SimConfig c)
    {
        var w = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0, 60, 0), MathF.PI)]);
        w.Spawn(1);
        return w;
    }

    static void Run(World w, int ticks, InputButtons buttons = InputButtons.None)
    {
        for (int i = 0; i < ticks; i++) w.Step(_ => new PlayerInput(w.Tick, 0f, 0f, 0f, buttons));
    }

    [Fact]
    public void A_clip_edit_fills_at_the_next_reload_and_a_reserve_edit_at_the_next_spawn()
    {
        var w = Match(Armoury);
        Run(w, 1);
        Assert.Equal((30, 300), (w.Players[1].Clip, w.Players[1].Reserve));
        Run(w, 10, InputButtons.Fire);
        Run(w, 5);
        int clip = w.Players[1].Clip;
        Assert.InRange(clip, 1, 28);
        w.DevSetTuning(TuningSet.FromEntries([At("weapon/{target}/ammo_clip", 0, 45f), At("weapon/{target}/ammo_reserve", 0, 120f)]));
        Run(w, 3);
        Assert.Equal(clip, w.Players[1].Clip);                  // nothing moves before a reload ...
        int reserve = w.Players[1].Reserve;
        Run(w, 1, InputButtons.Reload);
        Run(w, 60);
        Assert.Equal(45, w.Players[1].Clip);                    // ... the reload fills to the new size
        Assert.Equal(reserve - (45 - clip), w.Players[1].Reserve);
        w.Spawn(1);
        Assert.Equal((45, 120), (w.Players[1].Clip, w.Players[1].Reserve));   // a new life: both new
    }

    [Fact]
    public void Grenades_carried_at_spawn_change_at_the_next_spawn()
    {
        var w = Match(Armoury);
        Run(w, 1);
        Assert.Equal(2, w.Players[1].Grenades);
        w.DevSetTuning(TuningSet.FromEntries([At("thrown/{target}/initial_count", 0, 3f)]));
        Run(w, 3);
        Assert.Equal(2, w.Players[1].Grenades);
        w.Spawn(1);
        Assert.Equal(3, w.Players[1].Grenades);
    }

    [Fact]
    public void A_projectile_in_flight_keeps_its_speed_and_the_next_shot_takes_the_new_one()
    {
        var c = Armoury with { Classes = [new ClassLoadout("test", 3, -1, SimConfig.PlaceholderMeleeSteps) { PrimaryChoices = [3] }] };
        var w = Match(c);
        Run(w, 1);
        Run(w, 1, InputButtons.Fire);
        var first = Assert.Single(w.Projectiles);
        Assert.Equal(40f, first.Velocity.Length(), 1);
        w.DevSetTuning(TuningSet.FromEntries([At("weapon/{target}/projectile_speed", 3, 80f)]));
        Run(w, 2);
        var flying = w.Projectiles.Single(p => p.Id == first.Id);
        Assert.Equal(40f, flying.Velocity.Length(), 1);          // fired before the edit: its launch speed
        Run(w, 20);                                              // past the 0.5 s cooldown
        Run(w, 1, InputButtons.Fire);
        var second = w.Projectiles.Where(p => p.Id != first.Id).OrderByDescending(p => p.Id).First();
        Assert.Equal(80f, second.Velocity.Length(), 1);          // the next shot: the new speed
    }
}

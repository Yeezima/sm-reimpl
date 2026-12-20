using System.Runtime.CompilerServices;

namespace SmSim;

/// <summary>
/// tuning-panel M2 (brief tuning-panel v1; architect notes section 1.1): the Weapons tab. One row per field of <see cref="WeaponSpec"/> the simulation reads, over the config's weapon list
/// (targets by wargear name, so a key is stable across installs: <c>weapon/sm_mp_ranged_bolter/fire_damage</c>). A row is listed for a weapon only when the weapon has the field
/// (<see cref="TuneRow.Has"/>: heat rows for heated weapons, projectile rows for projectile weapons, ...). The panel links the Loyalist, Chaos and relic twins (<see cref="TuneTwins"/>).
/// <para>
/// A base edit carries to every perk variant whose same field still has the base's value (<see cref="TuneCarry"/>: Kraken Bolts' bolter follows a damage edit, the stalker's Burst Fire keeps its
/// own burst length); a perk variant's own value is edited under its <c>@upgrade</c> key (the Perks tab, M3). Spread is the reduced set the owner's card names: hip and aimed start, growth,
/// maximum, recovery and recoil, each moving every movement slot of its stance by the same amount, so the data's walking and running differences stay. Ranges are ours (generous editing bounds,
/// not balance limits); wire limits and relations as architect notes section 3.5.
/// </para>
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of the Weapons tab's rows (ids 200..599).</summary>
    public const ushort WeaponsFirstId = 200;

    /// <summary>Charge stages offered per weapon (the install's charged weapons have two; a third is listed when a weapon has it).</summary>
    public const int ChargeStagesOffered = 3;

    static readonly ConditionalWeakTable<IReadOnlyList<WeaponSpec>, string[]> WeaponNameCache = new();
    static readonly ConditionalWeakTable<IReadOnlyList<ThrownSpec>, string[]> ThrownNameCache = new();

    /// <summary>The weapons' names by index (a list row's targets).</summary>
    public static IReadOnlyList<string> WeaponNames(SimConfig c) => WeaponNameCache.GetValue(c.Weapons, l => l.Select(w => w.Name).ToArray());

    /// <summary>The thrown items' names by index.</summary>
    public static IReadOnlyList<string> ThrownNames(SimConfig c) => ThrownNameCache.GetValue(c.Thrown, l => l.Select(t => t.Name).ToArray());

    static string VariantName<T>(UpgradeVariant<T> v) where T : class => string.Join("+", v.Upgrades);

    static IReadOnlyList<T> Replace<T>(IReadOnlyList<T> list, int index, T item)
    {
        var copy = list.ToArray();
        copy[index] = item;
        return copy;
    }

    static IReadOnlyList<UpgradeVariant<T>> ReplaceVariant<T>(IReadOnlyList<UpgradeVariant<T>> list, int index, T spec) where T : class
    {
        var copy = list.ToArray();
        copy[index] = copy[index] with { Spec = spec };
        return copy;
    }

    /// <summary>
    /// A row over a list of items with perk variants (<typeparamref name="T"/>: weapons, thrown items). <paramref name="get"/> reads the field of one spec (null: this spec has no such field);
    /// <paramref name="set"/> writes it. Base edits carry to the variants (<see cref="TuneCarry"/>).
    /// </summary>
    static TuneRow ItemRow<T>(ushort id, string key, TuneTab tab, string label, string unit, float min, float max, TuneTiming timing,
        Func<SimConfig, IReadOnlyList<T>> list, Func<SimConfig, IReadOnlyList<T>, SimConfig> with, Func<T, IReadOnlyList<UpgradeVariant<T>>> variants, Func<T, IReadOnlyList<UpgradeVariant<T>>, T> withVariants,
        Func<SimConfig, IReadOnlyList<string>> names, Func<T, float?> get, Func<T, float, T> set, Func<SimConfig, int, int, float?>? data = null) where T : class
    {
        T Spec(SimConfig c, int t, int v) { var item = list(c)[t]; return v == TuneEntry.BaseVariant ? item : variants(item)[v].Spec; }
        return new TuneRow(id, key, tab, label, unit, min, max, 0f, timing)
        {
            Get = (c, t, v) => get(Spec(c, t, v)) ?? float.NaN,
            Set = (c, t, v, value) =>
            {
                var items = list(c);
                var item = items[t];
                T changed;
                if (v == TuneEntry.BaseVariant)
                {
                    changed = set(item, value);
                    if (get(item) is { } before)
                        changed = withVariants(changed, TuneCarry.Variants(variants(item), before, value, s => get(s) ?? float.NaN, set));
                }
                else changed = withVariants(item, ReplaceVariant(variants(item), v, set(variants(item)[v].Spec, value)));
                return with(c, Replace(items, t, changed));
            },
            Has = (c, t) => get(list(c)[t]) is not null,
            TargetNames = names,
            VariantNames = (c, t) => variants(list(c)[t]).Select(VariantName).ToArray(),
            Data = data,
        };
    }

    /// <summary>A weapon row: <c>weapon/{target}/&lt;field&gt;</c>, with the SM1 data value from <see cref="SimConfig.DataValues"/> where an owner override changed the weapon.</summary>
    static TuneRow Weapon(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<WeaponSpec, float?> get, Func<WeaponSpec, float, WeaponSpec> set)
    {
        float? Data(SimConfig c, int t, int v)
        {
            var built = c.Weapons[t];
            if (c.DataValues.Weapon(built.Name) is not { } d) return null;
            if (v == TuneEntry.BaseVariant) return get(d);
            string name = VariantName(built.Variants[v]);
            return d.Variants.FirstOrDefault(x => VariantName(x) == name) is { } dv ? get(dv.Spec) : null;
        }
        return ItemRow(id, "weapon/" + TuneRow.TargetSlot + "/" + field, TuneTab.Weapons, label, unit, min, max, timing,
            c => c.Weapons, (c, l) => c with { Weapons = l }, w => w.Variants, (w, l) => w with { Variants = l }, WeaponNames, get, set, Data);
    }

    /// <summary>A relation over one weapon spec (the target's base or the edited variant).</summary>
    static Func<SimConfig, int, int, bool> OnWeapon(Func<WeaponSpec, SimConfig, bool> rule) =>
        (c, t, v) => { var w = c.Weapons[t]; return rule(v == TuneEntry.BaseVariant ? w : w.Variants[v].Spec, c); };

    // ---- nested records ----

    static WeaponSpec WithHeat(WeaponSpec w, Func<HeatSpec, HeatSpec> f) => w with { Heat = f(w.Heat!) };
    static WeaponSpec WithPierce(WeaponSpec w, Func<PierceSpec, PierceSpec> f) => w with { Pierce = f(w.Pierce!) };
    static WeaponSpec WithProjectile(WeaponSpec w, Func<ProjectileSpec, ProjectileSpec> f) => w with { Projectile = f(w.Projectile!) };
    static ProjectileSpec WithSplash(ProjectileSpec p, Func<SplashSpec, SplashSpec> f) => p with { Splash = f(p.Splash!) };
    static SplashSpec WithSplashDamage(SplashSpec s, Func<DamageSpec, DamageSpec> f) => s with { Damage = f(s.Damage) };
    static WeaponSpec WithCone(WeaponSpec w, Func<ConeSpec, ConeSpec> f) => w with { Cone = f(w.Cone!) };
    static WeaponSpec WithBrace(WeaponSpec w, Func<BraceSpec, BraceSpec> f) => w with { Brace = f(w.Brace!) };

    static ProjectileSpec? ShotProjectile(WeaponSpec w) => w.Delivery == DeliveryKind.Projectile ? w.Projectile : null;
    static SplashSpec? ShotSplash(WeaponSpec w) => ShotProjectile(w)?.Splash;

    static ChargeStage? Stage(WeaponSpec w, int k) => w.Charge is { } c && k < c.Stages.Count ? c.Stages[k] : null;
    static WeaponSpec WithStage(WeaponSpec w, int k, Func<ChargeStage, ChargeStage> f) => w with { Charge = w.Charge! with { Stages = Replace(w.Charge!.Stages, k, f(w.Charge!.Stages[k])) } };
    static WeaponSpec WithShot(WeaponSpec w, int k, Func<ChargeShot, ChargeShot> f) => WithStage(w, k, s => s with { Shot = f(s.Shot!) });

    // ---- the reduced spread set ----

    /// <summary>The set a stance's idle slot plays (the data's fallback included), or null: the weapon has no scatter for that stance.</summary>
    static SpreadSet? Idle(WeaponSpec w, SpreadStance stance) => w.Spread?.Basic.SetFor(stance, SpreadMovement.Idle);

    /// <summary>
    /// The weapon with every movement slot of <paramref name="stance"/> moved by the same amount (the idle slot's value to <paramref name="value"/>): a slot the data leave empty is filled with the
    /// set it fell back to first, so the other stance never moves. Values below 0 stop at 0. Charge stages' own spread is not changed.
    /// </summary>
    static WeaponSpec WithSpread(WeaponSpec w, SpreadStance stance, Func<SpreadSet, float> get, Func<SpreadSet, float, SpreadSet> shift, float value)
    {
        var spread = w.Spread!;
        var basic = spread.Basic;
        float delta = value - get(Idle(w, stance)!);
        var sets = new SpreadSet?[Math.Max(6, basic.Sets.Count)];
        for (int i = 0; i < basic.Sets.Count; i++) sets[i] = basic.Sets[i];
        for (int m = 0; m < 3; m++)
        {
            int i = (int)stance * 3 + m;
            if ((sets[i] ?? basic.SetFor(stance, (SpreadMovement)m)) is { } s) sets[i] = shift(s, delta);
        }
        // trailing empty slots the data did not have stay absent (the list keeps its length unless a slot was filled)
        int length = sets.Length;
        while (length > basic.Sets.Count && sets[length - 1] is null) length--;
        return w with { Spread = spread with { Basic = new SpreadStances(sets[..length]) } };
    }

    static float Up(float v, float d) => MathF.Max(0f, v + d);

    static IEnumerable<TuneRow> SpreadRows(ushort first, string prefix, string words, SpreadStance stance)
    {
        TuneRow R(ushort id, string field, string label, string unit, float max, Func<SpreadSet, float> get, Func<SpreadSet, float, SpreadSet> shift) =>
            Weapon(id, prefix + "_" + field, words + " " + label, unit, 0f, max, TuneTiming.Live,
                w => Idle(w, stance) is { } s ? get(s) : null, (w, v) => WithSpread(w, stance, get, shift, v));
        yield return R(first, "start", "scatter at rest", "deg (half-width)", 90f, s => s.Scatter.InitialHorizontal,
            (s, d) => s with { Scatter = s.Scatter with { InitialHorizontal = Up(s.Scatter.InitialHorizontal, d), InitialVertical = Up(s.Scatter.InitialVertical, d) } }) with
        {
            Relation = OnWeapon((w, _) => Idle(w, stance) is not { } s || s.Scatter.InitialHorizontal <= s.Scatter.MaxHorizontal), RelationNote = "scatter at rest at most the maximum",
            Note = "the vertical half-width moves by the same amount; walking and running keep their difference",
        };
        yield return R((ushort)(first + 1), "growth", "scatter growth per shot", "deg", 90f, s => s.Scatter.IncreasePerShot,
            (s, d) => s with { Scatter = s.Scatter with { IncreasePerShot = Up(s.Scatter.IncreasePerShot, d) } });
        yield return R((ushort)(first + 2), "max", "scatter maximum", "deg (half-width)", 90f, s => s.Scatter.MaxHorizontal,
            (s, d) => s with { Scatter = s.Scatter with { MaxHorizontal = Up(s.Scatter.MaxHorizontal, d), MaxVertical = Up(s.Scatter.MaxVertical, d) } }) with
        {
            Relation = OnWeapon((w, _) => Idle(w, stance) is not { } s || s.Scatter.InitialHorizontal <= s.Scatter.MaxHorizontal), RelationNote = "scatter at rest at most the maximum",
            Note = "the vertical maximum moves by the same amount",
        };
        yield return R((ushort)(first + 3), "recovery", "scatter recovery", "deg/s", 1000f, s => s.Scatter.DecreasePerSecond,
            (s, d) => s with { Scatter = s.Scatter with { DecreasePerSecond = Up(s.Scatter.DecreasePerSecond, d) } });
        yield return R((ushort)(first + 4), "recoil", "recoil (view climb per shot)", "deg", 90f, s => s.Handling.TemporaryClimbPerShot,
            (s, d) => s with { Handling = s.Handling with { TemporaryClimbPerShot = Up(s.Handling.TemporaryClimbPerShot, d) } }) with
        {
            Note = "the client's view kick (climb per shot); the simulation does not use it",
        };
    }

    // ---- charge stages ----

    static IEnumerable<TuneRow> ChargeStageRows(int k)
    {
        ushort first = (ushort)(300 + 20 * k);
        string p = $"charge{k + 1}_";
        string s = $"Charge stage {k + 1}";
        TuneRow R(int n, string field, string label, string unit, float min, float max, TuneTiming timing, Func<WeaponSpec, float?> get, Func<WeaponSpec, float, WeaponSpec> set) =>
            Weapon((ushort)(first + n), p + field, s + ": " + label, unit, min, max, timing, get, set);
        yield return R(0, "time", "reached after", "s held", 0f, 60f, TuneTiming.NextAction, w => Stage(w, k)?.MinTime, (w, v) => WithStage(w, k, x => x with { MinTime = v }));
        yield return R(1, "heat_rate", "heat while charging", "heat/s", 0f, 10000f, TuneTiming.Live, w => Stage(w, k)?.HeatPerSecond, (w, v) => WithStage(w, k, x => x with { HeatPerSecond = v }));
        yield return R(2, "move_speed", "move speed while charging", "x", 0f, 10f, TuneTiming.Live, w => Stage(w, k)?.MoveSpeedMultiplier, (w, v) => WithStage(w, k, x => x with { MoveSpeedMultiplier = v }));
        yield return R(3, "damage", "shot damage", "health points", 0f, 10000f, TuneTiming.NextAction, w => Stage(w, k)?.Shot?.Damage?.Damage,
            (w, v) => WithShot(w, k, x => x with { Damage = x.Damage! with { Damage = v } }));
        yield return R(4, "armour_damage", "shot armour damage", "armour points", 0f, 10000f, TuneTiming.NextAction, w => Stage(w, k)?.Shot?.Damage?.ShieldDamage,
            (w, v) => WithShot(w, k, x => x with { Damage = x.Damage! with { ShieldDamage = v } }));
        yield return R(5, "range", "shot range", "m", 0f, 10000f, TuneTiming.NextAction, w => Stage(w, k)?.Shot?.MaxRange, (w, v) => WithShot(w, k, x => x with { MaxRange = v }));
        yield return R(6, "cooldown", "time after the shot", "s", 0f, 60f, TuneTiming.NextAction, w => Stage(w, k)?.Shot?.ShotCooldown, (w, v) => WithShot(w, k, x => x with { ShotCooldown = v }));
        yield return R(7, "ammo", "rounds per shot", "rounds", 0f, 65535f, TuneTiming.NextAction, w => Stage(w, k)?.Shot?.AmmoCost, (w, v) => WithShot(w, k, x => x with { AmmoCost = (int)v })) with { Whole = true };
        yield return R(8, "heat", "heat per shot", "heat", 0f, 10000f, TuneTiming.NextAction, w => Stage(w, k)?.Shot?.HeatPerShot, (w, v) => WithShot(w, k, x => x with { HeatPerShot = v }));
        yield return R(9, "fire_delay", "delay to the shot", "s", 0f, 10f, TuneTiming.NextAction, w => Stage(w, k)?.Shot?.FireDelay, (w, v) => WithShot(w, k, x => x with { FireDelay = v }));
        yield return R(10, "projectile_speed", "projectile speed", "m/s", 0f, 10000f, TuneTiming.NextAction, w => Stage(w, k)?.Shot?.Projectile?.Speed,
            (w, v) => WithShot(w, k, x => x with { Projectile = x.Projectile! with { Speed = v } })) with { Note = "from the next shot: a projectile in flight keeps the values it was fired with" };
        yield return R(11, "splash_radius", "blast radius", "m", 0f, 100f, TuneTiming.NextAction, w => Stage(w, k)?.Shot?.Projectile?.Splash?.Radius,
            (w, v) => WithShot(w, k, x => x with { Projectile = WithSplash(x.Projectile!, sp => sp with { Radius = v }) }));
        yield return R(12, "splash_damage", "blast damage", "health points", 0f, 10000f, TuneTiming.NextAction, w => Stage(w, k)?.Shot?.Projectile?.Splash?.Damage.Damage,
            (w, v) => WithShot(w, k, x => x with { Projectile = WithSplash(x.Projectile!, sp => WithSplashDamage(sp, d => d with { Damage = v })) }));
    }

    // ---- the rows ----

    static IEnumerable<TuneRow> WeaponRows()
    {
        // fire (ids 200..219)
        yield return Weapon(200, "fire_damage", "Damage per shot", "health points", 0f, 10000f, TuneTiming.Live, w => w.Damage, (w, v) => w with { Damage = v }) with
        {
            Note = "a projectile weapon's direct hit (from its next shot); perk copies follow unless the perk changed it",
        };
        yield return Weapon(201, "fire_cooldown", "Time between shots", "s", 0f, 60f, TuneTiming.Live, w => w.ShotCooldown, (w, v) => w with { ShotCooldown = v }) with
        {
            Note = "rounds per minute = 60 / this (whole ticks: the simulation rounds up to its tick)",
        };
        yield return Weapon(202, "fire_ammo", "Rounds per shot", "rounds", 1f, 1000f, TuneTiming.Live, w => w.AmmoPerShot, (w, v) => w with { AmmoPerShot = (int)v }) with { Whole = true };
        yield return Weapon(203, "fire_range", "Range", "m", 0f, 10000f, TuneTiming.Live, w => w.MaxRange, (w, v) => w with { MaxRange = v });
        yield return Weapon(204, "fire_burst", "Rounds per burst", "rounds", 0f, WeaponSpec.MaxBurstLength, TuneTiming.Live, w => w.Delivery == DeliveryKind.Raycast ? w.BurstLength : null, (w, v) => w with { BurstLength = (int)v }) with
        {
            Whole = true, WireMax = WeaponSpec.MaxBurstLength, WireNote = "the own record carries the rounds left in 2 bits", Note = "0 or 1: one round a pull (hit-scan weapons)",
        };
        yield return Weapon(205, "fire_burst_interval", "Time between burst rounds", "s", 0f, 10f, TuneTiming.Live, w => w.Delivery == DeliveryKind.Raycast ? w.BurstInterval : null, (w, v) => w with { BurstInterval = v });
        yield return Weapon(206, "fire_raise", "Raise before a hip shot", "s", 0f, 10f, TuneTiming.NextAction, w => w.WaitsToRaise ? w.RaiseDelay : null, (w, v) => w with { RaiseDelay = v }) with
        {
            Relation = OnWeapon((w, c) => MathF.Ceiling(w.RaiseDelay / c.TickSeconds - 1e-3f) <= Combat.MaxRaiseTicks), RelationNote = $"at most {Combat.MaxRaiseTicks} ticks (the own record's raise field)",
        };
        yield return new TuneRow(207, "weapon/lascannon_tap_reload", TuneTab.Weapons, "Lascannon tap reload", "s", 0.05f, 10f, 0f, TuneTiming.NextAction)
        {
            Get = (c, _, _) => c.Tunables.LascannonTapReload,
            Set = (c, _, _, v) => c with { Tunables = c.Tunables with { LascannonTapReload = v } },
            Note = "one round per tap reload and the shot lock it carries (owner 2026-11-15: 0.4 s; ours); both lascannons",
        };

        // ammunition (ids 220..229)
        yield return Weapon(220, "ammo_clip", "Clip", "rounds", 1f, 65535f, TuneTiming.NextReload, w => w.ClipSize, (w, v) => w with { ClipSize = (int)v }) with
        {
            Whole = true, WireMax = 65535f, WireNote = "a u16 in the own record", Note = "the next reload fills to the new size (and every spawn)",
        };
        yield return Weapon(221, "ammo_reserve", "Reserve", "rounds", 0f, 65535f, TuneTiming.NextSpawn, w => w.ReserveSize, (w, v) => w with { ReserveSize = (int)v }) with
        {
            Whole = true, WireMax = 65535f, WireNote = "a u16 in the own record",
        };
        yield return Weapon(222, "ammo_reload", "Reload time", "s", 0f, 60f, TuneTiming.NextAction, w => w.Recharge is null ? w.ReloadTime : null, (w, v) => w with { ReloadTime = v });

        // fall-off (ids 230..239), hit-scan only
        static bool Relation(WeaponSpec w) => w.FallOffStart <= w.FallOffEnd;
        yield return Weapon(230, "falloff_start", "Fall-off starts at", "m", 0f, 10000f, TuneTiming.Live, w => w.Delivery == DeliveryKind.Raycast ? w.FallOffStart : null, (w, v) => w with { FallOffStart = v }) with
        {
            Relation = OnWeapon((w, _) => Relation(w)), RelationNote = "fall-off start at most its end",
        };
        yield return Weapon(231, "falloff_end", "Fall-off ends at", "m", 0f, 10000f, TuneTiming.Live, w => w.Delivery == DeliveryKind.Raycast ? w.FallOffEnd : null, (w, v) => w with { FallOffEnd = v }) with
        {
            Relation = OnWeapon((w, _) => Relation(w)), RelationNote = "fall-off start at most its end",
        };
        yield return Weapon(232, "falloff_end_multiplier", "Damage at the fall-off end", "x", 0f, 10f, TuneTiming.Live, w => w.Delivery == DeliveryKind.Raycast ? w.FallOffEndMultiplier : null,
            (w, v) => w with { FallOffEndMultiplier = v });

        // hit multipliers (ids 240..249)
        yield return Weapon(240, "hit_head", "Head multiplier", "x", 0f, 100f, TuneTiming.Live, w => w.HeadMultiplier, (w, v) => w with { HeadMultiplier = v });
        yield return Weapon(241, "hit_body", "Body multiplier", "x", 0f, 100f, TuneTiming.Live, w => w.BodyMultiplier, (w, v) => w with { BodyMultiplier = v });
        yield return Weapon(242, "hit_armour_head", "Armour head multiplier", "x", 0f, 100f, TuneTiming.Live, w => w.ShieldHeadMultiplier, (w, v) => w with { ShieldHeadMultiplier = v });
        yield return Weapon(243, "hit_armour_body", "Armour body multiplier", "x", 0f, 100f, TuneTiming.Live, w => w.ShieldBodyMultiplier, (w, v) => w with { ShieldBodyMultiplier = v });

        // heat (ids 250..259)
        yield return Weapon(250, "heat_per_shot", "Heat per shot", "heat", 0f, 10000f, TuneTiming.Live, w => w.Heat?.PerShot, (w, v) => WithHeat(w, h => h with { PerShot = v }));
        yield return Weapon(251, "heat_overheat", "Overheats at", "heat", 0f, 10000f, TuneTiming.Live, w => w.Heat?.Overheat, (w, v) => WithHeat(w, h => h with { Overheat = v })) with
        {
            Relation = OnWeapon((w, _) => w.Heat is not { } h || h.Recovery < h.Overheat), RelationNote = "cools back below the overheat",
        };
        yield return Weapon(252, "heat_high", "High heat from", "heat", 0f, 10000f, TuneTiming.Live, w => w.Heat?.HighHeat, (w, v) => WithHeat(w, h => h with { HighHeat = v }));
        yield return Weapon(253, "heat_recovery", "Usable again below", "heat", 0f, 10000f, TuneTiming.Live, w => w.Heat?.Recovery, (w, v) => WithHeat(w, h => h with { Recovery = v })) with
        {
            Relation = OnWeapon((w, _) => w.Heat is not { } h || h.Recovery < h.Overheat), RelationNote = "cools back below the overheat",
        };
        yield return Weapon(254, "heat_cool_rate", "Cooling", "heat/s", 0f, 10000f, TuneTiming.Live, w => w.Heat?.CoolRate, (w, v) => WithHeat(w, h => h with { CoolRate = v }));
        yield return Weapon(255, "heat_cool_delay", "Cooling starts after", "s", 0f, 60f, TuneTiming.Live, w => w.Heat?.CoolDelay, (w, v) => WithHeat(w, h => h with { CoolDelay = v }));
        yield return Weapon(256, "heat_cool_delay_overheat", "Cooling starts after an overheat", "s", 0f, 60f, TuneTiming.Live, w => w.Heat?.CoolDelayAfterOverheat,
            (w, v) => WithHeat(w, h => h with { CoolDelayAfterOverheat = v }));
        yield return Weapon(257, "heat_overheat_speed", "Move speed while overheated", "x", 0f, 10f, TuneTiming.Live, w => w.Heat is { OverheatSpeedTime: > 0f } h ? h.OverheatSpeed : null,
            (w, v) => WithHeat(w, h => h with { OverheatSpeed = v }));
        yield return Weapon(258, "heat_overheat_speed_time", "Overheat slow lasts", "s", 0f, 60f, TuneTiming.Live, w => w.Heat is { OverheatSpeedTime: > 0f } h ? h.OverheatSpeedTime : null,
            (w, v) => WithHeat(w, h => h with { OverheatSpeedTime = v })) with { Min = 0.01f };

        // penetration (ids 260..269)
        yield return Weapon(260, "pierce_points", "Penetration", "points", 0f, 10000f, TuneTiming.Live, w => w.Pierce?.Points, (w, v) => WithPierce(w, p => p with { Points = v })) with
        {
            Note = "perk penetration (Kraken Bolts) is the perk's own, edited in the Perks tab",
        };
        yield return Weapon(261, "pierce_prop_cost", "Cost per prop passed", "points", 0f, 10000f, TuneTiming.Live, w => w.Pierce?.PropCost, (w, v) => WithPierce(w, p => p with { PropCost = v }));
        yield return Weapon(262, "pierce_body_cost", "Cost per body passed", "points", 0f, 10000f, TuneTiming.Live, w => w.Pierce is { BodyCost: var b } && float.IsFinite(b) ? b : null,
            (w, v) => WithPierce(w, p => p with { BodyCost = v }));
        yield return Weapon(263, "pierce_head_cost", "Cost per head passed", "points", 0f, 10000f, TuneTiming.Live, w => w.Pierce is { HeadCost: var h } && float.IsFinite(h) ? h : null,
            (w, v) => WithPierce(w, p => p with { HeadCost = v }));

        // projectile (ids 270..279) and its blast (ids 280..289)
        const string InFlight = "from the next shot: a projectile in flight keeps the values it was fired with";
        yield return Weapon(270, "projectile_speed", "Projectile speed", "m/s", 0f, 10000f, TuneTiming.NextAction, w => ShotProjectile(w)?.Speed, (w, v) => WithProjectile(w, p => p with { Speed = v })) with { Note = InFlight };
        yield return Weapon(271, "projectile_lifetime", "Projectile lifetime", "s (0: none)", 0f, 600f, TuneTiming.NextAction, w => ShotProjectile(w)?.Lifetime, (w, v) => WithProjectile(w, p => p with { Lifetime = v })) with { Note = InFlight };
        yield return Weapon(272, "projectile_radius", "Projectile hit radius", "m", 0f, 10f, TuneTiming.NextAction, w => ShotProjectile(w)?.CollisionRadius, (w, v) => WithProjectile(w, p => p with { CollisionRadius = v }));
        yield return Weapon(273, "projectile_fuse", "Fuse after landing", "s", 0f, 600f, TuneTiming.NextAction, w => ShotProjectile(w)?.GroundLifetime, (w, v) => WithProjectile(w, p => p with { GroundLifetime = v }));
        yield return Weapon(274, "projectile_bounces", "Bounces", "bounces", 0f, 255f, TuneTiming.NextAction, w => ShotProjectile(w)?.MaxBounces, (w, v) => WithProjectile(w, p => p with { MaxBounces = (int)v })) with { Whole = true };
        yield return Weapon(275, "projectile_aim_angle", "Extra aim angle", "deg up", -90f, 90f, TuneTiming.NextAction, w => ShotProjectile(w)?.ExtraAimAngle, (w, v) => WithProjectile(w, p => p with { ExtraAimAngle = v }));
        yield return Weapon(276, "projectile_max_active", "Most projectiles out", "projectiles (0: no limit)", 0f, 255f, TuneTiming.NextAction, w => ShotProjectile(w)?.MaxActive,
            (w, v) => WithProjectile(w, p => p with { MaxActive = (int)v })) with { Whole = true };
        yield return Weapon(280, "splash_radius", "Blast radius", "m", 0f, 100f, TuneTiming.NextAction, w => ShotSplash(w)?.Radius, (w, v) => WithProjectile(w, p => WithSplash(p, s => s with { Radius = v })));
        yield return Weapon(281, "splash_damage", "Blast damage", "health points", 0f, 10000f, TuneTiming.NextAction, w => ShotSplash(w)?.Damage.Damage,
            (w, v) => WithProjectile(w, p => WithSplash(p, s => WithSplashDamage(s, d => d with { Damage = v }))));
        yield return Weapon(282, "splash_armour_damage", "Blast armour damage", "armour points", 0f, 10000f, TuneTiming.NextAction, w => ShotSplash(w)?.Damage.ShieldDamage,
            (w, v) => WithProjectile(w, p => WithSplash(p, s => WithSplashDamage(s, d => d with { ShieldDamage = v }))));

        // cone (ids 290..294) and recharge (ids 295..299)
        yield return Weapon(290, "cone_length", "Cone length", "m", 0f, 1000f, TuneTiming.Live, w => w.Delivery == DeliveryKind.Cone ? w.Cone?.Length : null, (w, v) => WithCone(w, x => x with { Length = v }));
        yield return Weapon(291, "cone_angle", "Cone angle", "deg (full apex)", 0f, 179f, TuneTiming.Live, w => w.Delivery == DeliveryKind.Cone ? w.Cone?.Angle : null, (w, v) => WithCone(w, x => x with { Angle = v }));
        yield return Weapon(292, "cone_damage", "Cone damage", "health points", 0f, 10000f, TuneTiming.Live, w => w.Delivery == DeliveryKind.Cone ? w.Cone?.Damage.Damage : null,
            (w, v) => WithCone(w, x => x with { Damage = x.Damage with { Damage = v } }));
        yield return Weapon(293, "cone_armour_damage", "Cone armour damage", "armour points", 0f, 10000f, TuneTiming.Live, w => w.Delivery == DeliveryKind.Cone ? w.Cone?.Damage.ShieldDamage : null,
            (w, v) => WithCone(w, x => x with { Damage = x.Damage with { ShieldDamage = v } }));
        yield return Weapon(295, "recharge_delay", "Clip refill delay", "s", 0f, 60f, TuneTiming.NextAction, w => w.Recharge?.Delay, (w, v) => w with { Recharge = w.Recharge! with { Delay = v } });
        yield return Weapon(296, "recharge_rate", "Clip refill rate", "rounds/s", 0.01f, 1000f, TuneTiming.NextAction, w => w.Recharge?.PerSecond, (w, v) => w with { Recharge = w.Recharge! with { PerSecond = v } });

        // charge (id 300 and stages from 300 + 20 per stage)
        yield return Weapon(299, "charge_time_multiplier", "Charge time multiplier", "x", 0f, 10f, TuneTiming.NextAction, w => w.Charge?.MinTimeMultiplier, (w, v) => w with { Charge = w.Charge! with { MinTimeMultiplier = v } });
        for (int k = 0; k < ChargeStagesOffered; k++)
            foreach (var r in ChargeStageRows(k)) yield return r;

        // brace and vent (ids 370..379)
        yield return Weapon(370, "brace_cooldown", "Braced: time between shots", "s", 0f, 60f, TuneTiming.Live, w => w.Brace?.ShotCooldown, (w, v) => WithBrace(w, b => b with { ShotCooldown = v }));
        yield return Weapon(371, "brace_heat", "Braced: heat per shot", "heat", 0f, 10000f, TuneTiming.Live, w => w.Brace?.HeatPerShot, (w, v) => WithBrace(w, b => b with { HeatPerShot = v }));
        yield return Weapon(372, "brace_enter", "Braced: time to brace", "s", 0f, 10f, TuneTiming.NextAction, w => w.Brace?.EnterTime, (w, v) => WithBrace(w, b => b with { EnterTime = v })) with
        {
            Relation = OnWeapon((w, c) => w.Brace is not { } b || Brace.TicksFor(b.EnterTime, c.TickSeconds) <= Brace.MaxTicks),
            RelationNote = $"at most {Brace.MaxTicks} ticks (the own record's brace field)",
        };
        yield return Weapon(373, "brace_exit", "Braced: time to leave", "s", 0f, 10f, TuneTiming.NextAction, w => w.Brace?.ExitTime, (w, v) => WithBrace(w, b => b with { ExitTime = v })) with
        {
            Relation = OnWeapon((w, c) => w.Brace is not { } b || Brace.TicksFor(b.ExitTime, c.TickSeconds) <= Brace.MaxTicks),
            RelationNote = $"at most {Brace.MaxTicks} ticks (the own record's brace field)",
        };
        yield return Weapon(375, "vent_overheat_multiplier", "Vent: overheat multiplier", "x", 0f, 100f, TuneTiming.Live, w => w.Vent?.OverheatMultiplier, (w, v) => w with { Vent = w.Vent! with { OverheatMultiplier = v } });

        // spread, the reduced set (hip ids 380..384, aimed 390..394)
        foreach (var r in SpreadRows(380, "hip", "Hip fire:", SpreadStance.Standing)) yield return r;
        foreach (var r in SpreadRows(390, "aimed", "Aimed:", SpreadStance.Aiming)) yield return r;
    }
}

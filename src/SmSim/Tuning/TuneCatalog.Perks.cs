using System.Runtime.CompilerServices;

namespace SmSim;

/// <summary>
/// tuning-panel M3b (plan m3-architect.md, task M3b): the Perks tab's own rows (ids 900..999). Perk copies of item rows (a weapon's, a thrown item's, a strike's ...) are not rows of their own:
/// <see cref="TunePerks"/> projects those rows at the perk's variant index.
/// <list type="bullet">
/// <item>Blueprint upgrades (<c>upgrade/{target}/...</c>, a list over <see cref="SimConfig.PlayerUpgrades"/> by upgrade string): the received-damage multipliers, the regeneration additions, the Iron
/// Halo's replacement armour, the death blast (Final Vengeance) and the armour-break blast (Reactive Blast), each its first blast. A row is listed for an upgrade only when the upgrade has that
/// effect (<see cref="TuneRow.Has"/>): a resistance perk shows its three multipliers, the Iron Halo its armour.</item>
/// <item>Perk penetration (<c>perkpierce/{target}/...</c>, over the weapons, each <see cref="WeaponSpec.PerkPierces"/> entry a variant named by its upgrade): Kraken Bolts' penetration lives in
/// the weapon's perk entries, not in a variant copy, so the Weapons tab's penetration rows cannot reach it. No base value: only the perk's copy is edited.</item>
/// <item>The Perks host rule, as a read-only mirror (<c>perk/rule_perks</c>).</item>
/// </list>
/// Ranges are ours (generous editing bounds, not balance limits). Rapid Deployment's rows (on this tab) come from <c>TuneCatalog.Scoring.cs</c> (M3d).
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of this family's rows (ids 900..999).</summary>
    public const ushort PerksFirstId = 900;

    static readonly ConditionalWeakTable<IReadOnlyList<PlayerUpgrade>, string[]> UpgradeNameCache = new();

    /// <summary>The blueprint upgrades' names by index (their upgrade strings; a list row's targets).</summary>
    public static IReadOnlyList<string> UpgradeNames(SimConfig c) => UpgradeNameCache.GetValue(c.PlayerUpgrades, l => l.Select(u => u.Upgrade).ToArray());

    /// <summary>A list row's key, <c>kind/{target}/field</c>, interned (so every build of the family gives the very same key strings; the interface test compares them by reference).</summary>
    static string Key(string kind, string field) => string.Intern(kind + "/" + TuneRow.TargetSlot + "/" + field);

    /// <summary>A blueprint-upgrade row: <c>upgrade/{target}/&lt;field&gt;</c>. <paramref name="get"/> null: the upgrade has no such effect (the row is not listed for it).</summary>
    static TuneRow Upgrade(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<PlayerUpgrade, float?> get, Func<PlayerUpgrade, float, PlayerUpgrade> set) =>
        new(id, Key("upgrade", field), TuneTab.Perks, label, unit, min, max, 0f, timing)
        {
            Get = (c, t, _) => get(c.PlayerUpgrades[t]) ?? float.NaN,
            Set = (c, t, _, v) => c with { PlayerUpgrades = Replace(c.PlayerUpgrades, t, set(c.PlayerUpgrades[t], v)) },
            Has = (c, t) => get(c.PlayerUpgrades[t]) is not null,
            TargetNames = UpgradeNames,
        };

    static bool Resists(PlayerUpgrade u) => u.ReceivedRanged != 1f || u.ReceivedMelee != 1f || u.ReceivedExplosive != 1f;
    static bool Regenerates(PlayerUpgrade u) => u.HealthRegenRate != 0f || u.HealthRegenDelay != 0f || u.ShieldRegenRate != 0f || u.ShieldRegenDelay != 0f;

    static PlayerUpgrade WithShield(PlayerUpgrade u, Func<ShieldInfo, ShieldInfo> f) => u with { Shield = f(u.Shield!) };
    static PlayerUpgrade WithDeathBlast(PlayerUpgrade u, Func<SplashSpec, SplashSpec> f) => u with { DeathBlasts = Replace(u.DeathBlasts, 0, f(u.DeathBlasts[0])) };
    static PlayerUpgrade WithBreakBlast(PlayerUpgrade u, Func<SplashSpec, SplashSpec> f) => u with { ShieldBreakBlasts = Replace(u.ShieldBreakBlasts, 0, f(u.ShieldBreakBlasts[0])) };

    /// <summary>
    /// A perk-penetration row: <c>perkpierce/{target}/&lt;field&gt;</c> over the weapons, the variants being the weapon's <see cref="WeaponSpec.PerkPierces"/> entries (named by upgrade). No
    /// base value (<see cref="TuneRow.Has"/> false: never listed or applied at the base); an entry is accepted at a variant whose spec has the field.
    /// </summary>
    static TuneRow PerkPierce(ushort id, string field, string label, string unit, Func<PierceSpec, float?> get, Func<PierceSpec, float, PierceSpec> set) =>
        new(id, Key("perkpierce", field), TuneTab.Perks, label, unit, 0f, 10000f, 0f, TuneTiming.Live)
        {
            Get = (c, t, v) => v == TuneEntry.BaseVariant || v >= c.Weapons[t].PerkPierces.Count ? float.NaN : get(c.Weapons[t].PerkPierces[v].Spec) ?? float.NaN,
            Set = (c, t, v, value) =>
            {
                // M3 review B2: a holder fires the perk copy (a WeaponSpec of its own with its own PerkPierces), so the edit goes to the base entry (what the row shows) and to the same
                // upgrade's entry in every copy; Pierces.Of then gives the edited spec whichever spec the holder fires
                var w = c.Weapons[t];
                string upgrade = w.PerkPierces[v].Upgrade;
                IReadOnlyList<UpgradePierce> Edit(IReadOnlyList<UpgradePierce> list) =>
                    list.Select(e => string.Equals(e.Upgrade, upgrade, StringComparison.OrdinalIgnoreCase) ? e with { Spec = set(e.Spec, value) } : e).ToArray();
                var copies = w.Variants.Select(x => x.Spec.PerkPierces.Count == 0 ? x : x with { Spec = x.Spec with { PerkPierces = Edit(x.Spec.PerkPierces) } }).ToArray();
                return c with { Weapons = Replace(c.Weapons, t, w with { PerkPierces = Edit(w.PerkPierces), Variants = copies }) };
            },
            Has = (_, _) => false,
            TargetNames = WeaponNames,
            VariantNames = (c, t) => c.Weapons[t].PerkPierces.Select(p => p.Upgrade).ToArray(),
            Note = "the perk's own penetration (it replaces the weapon's while the perk is held)",
        };

    /// <summary>This family's rows.</summary>
    internal static IEnumerable<TuneRow> PerkRows()
    {
        // received-damage multipliers (ids 900..909): read per hit
        const string Taken = "multiplies the damage of that kind the holder takes; several perks multiply";
        yield return Upgrade(900, "taken_ranged", "Ranged damage taken", "x", 0f, 10f, TuneTiming.Live, u => Resists(u) ? u.ReceivedRanged : null, (u, v) => u with { ReceivedRanged = v }) with { Note = Taken };
        yield return Upgrade(901, "taken_melee", "Melee damage taken", "x", 0f, 10f, TuneTiming.Live, u => Resists(u) ? u.ReceivedMelee : null, (u, v) => u with { ReceivedMelee = v }) with { Note = Taken };
        yield return Upgrade(902, "taken_explosive", "Explosive damage taken", "x", 0f, 10f, TuneTiming.Live, u => Resists(u) ? u.ReceivedExplosive : null, (u, v) => u with { ReceivedExplosive = v }) with { Note = Taken };

        // regeneration additions (ids 910..919): read per tick
        const string Added = "added to the body's value (the sum stops at 0)";
        yield return Upgrade(910, "regen_health_rate", "Health regeneration added", "health/s", -1000f, 1000f, TuneTiming.Live, u => Regenerates(u) ? u.HealthRegenRate : null, (u, v) => u with { HealthRegenRate = v }) with { Note = Added };
        yield return Upgrade(911, "regen_health_delay", "Health regeneration delay added", "s", -600f, 600f, TuneTiming.Live, u => Regenerates(u) ? u.HealthRegenDelay : null, (u, v) => u with { HealthRegenDelay = v }) with { Note = Added };
        yield return Upgrade(912, "regen_armour_rate", "Armour regeneration added", "armour/s", -1000f, 1000f, TuneTiming.Live, u => Regenerates(u) ? u.ShieldRegenRate : null, (u, v) => u with { ShieldRegenRate = v }) with { Note = Added };
        yield return Upgrade(913, "regen_armour_delay", "Armour regeneration delay added", "s", -600f, 600f, TuneTiming.Live, u => Regenerates(u) ? u.ShieldRegenDelay : null, (u, v) => u with { ShieldRegenDelay = v }) with { Note = Added };

        // replacement armour (ids 920..929), the Iron Halo
        yield return Upgrade(920, "shield_max", "Armour", "armour points", 0f, 10000f, TuneTiming.NextSpawn, u => u.Shield?.Max, (u, v) => WithShield(u, s => s with { Max = v })) with
        {
            Note = "replaces the body's armour; filled at the next spawn, regeneration tops up to the new maximum live",
        };
        yield return Upgrade(921, "shield_delay", "Armour regeneration delay", "s after the last hit", 0f, 600f, TuneTiming.Live, u => u.Shield?.RegenDelay, (u, v) => WithShield(u, s => s with { RegenDelay = v })) with
        {
            Note = "replaces the body's delay (other perks' additions still add)",
        };
        yield return Upgrade(922, "shield_rate", "Armour regeneration rate", "armour/s", 0f, 10000f, TuneTiming.Live, u => u.Shield?.RegenRate, (u, v) => WithShield(u, s => s with { RegenRate = v })) with
        {
            Note = "replaces the body's rate (other perks' additions still add)",
        };

        // the death blast (ids 930..939), Final Vengeance: set when the holder dies
        static SplashSpec? Death(PlayerUpgrade u) => u.DeathBlasts.Count > 0 ? u.DeathBlasts[0] : null;
        yield return Upgrade(930, "deathblast_delay", "Death blast after", "s after the death", 0f, 60f, TuneTiming.NextDeath, u => Death(u) is null ? null : u.DeathBlastDelay, (u, v) => u with { DeathBlastDelay = v });
        yield return Upgrade(931, "deathblast_radius", "Death blast radius", "m", 0f, 100f, TuneTiming.NextDeath, u => Death(u)?.Radius, (u, v) => WithDeathBlast(u, s => s with { Radius = v }));
        yield return Upgrade(932, "deathblast_damage", "Death blast damage", "health points", 0f, 10000f, TuneTiming.NextDeath, u => Death(u)?.Damage.Damage,
            (u, v) => WithDeathBlast(u, s => WithSplashDamage(s, d => d with { Damage = v })));
        yield return Upgrade(933, "deathblast_armour", "Death blast armour damage", "armour points", 0f, 10000f, TuneTiming.NextDeath, u => Death(u)?.Damage.ShieldDamage,
            (u, v) => WithDeathBlast(u, s => WithSplashDamage(s, d => d with { ShieldDamage = v })));

        // the armour-break blast (ids 940..949), Reactive Blast: read when the armour breaks
        static SplashSpec? Break(PlayerUpgrade u) => u.ShieldBreakBlasts.Count > 0 ? u.ShieldBreakBlasts[0] : null;
        yield return Upgrade(940, "breakblast_radius", "Armour-break blast radius", "m", 0f, 100f, TuneTiming.Live, u => Break(u)?.Radius, (u, v) => WithBreakBlast(u, s => s with { Radius = v }));
        yield return Upgrade(941, "breakblast_damage", "Armour-break blast damage", "health points", 0f, 10000f, TuneTiming.Live, u => Break(u)?.Damage.Damage,
            (u, v) => WithBreakBlast(u, s => WithSplashDamage(s, d => d with { Damage = v })));
        yield return Upgrade(942, "breakblast_armour", "Armour-break blast armour damage", "armour points", 0f, 10000f, TuneTiming.Live, u => Break(u)?.Damage.ShieldDamage,
            (u, v) => WithBreakBlast(u, s => WithSplashDamage(s, d => d with { ShieldDamage = v })));

        // perk penetration (ids 950..959), Kraken Bolts
        yield return PerkPierce(950, "pierce_points", "Penetration", "points", p => p.Points, (p, v) => p with { Points = v });
        yield return PerkPierce(951, "pierce_prop_cost", "Cost per prop passed", "points", p => p.PropCost, (p, v) => p with { PropCost = v });
        yield return PerkPierce(952, "pierce_body_cost", "Cost per body passed", "points", p => float.IsFinite(p.BodyCost) ? p.BodyCost : null, (p, v) => p with { BodyCost = v });
        yield return PerkPierce(953, "pierce_head_cost", "Cost per head passed", "points", p => float.IsFinite(p.HeadCost) ? p.HeadCost : null, (p, v) => p with { HeadCost = v });

        // the Perks host rule (id 990), read-only
        yield return Mirror(990, "rule_perks", RuleId.Perks, "Perks allowed", "1: on, 0: off", c => c.Rules[RuleId.Perks]) with { Key = "perk/rule_perks", Tab = TuneTab.Perks };
    }
}

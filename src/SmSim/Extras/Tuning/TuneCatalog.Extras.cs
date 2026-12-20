using SmSim.Extras.AddedEquipment;

namespace SmSim;

/// <summary>
/// tuning-panel (brief tuning-panel v1; docs/added-content.md): the tuning catalog's added-content part, the one implementation of <see cref="ExtrasTuneRows"/>. Added content's rows
/// are appended here with scope <see cref="TuneScope.Extras"/>, ids from <see cref="ExtrasFirstId"/> and a <see cref="TuneRow.Loaded"/> test on their flag, so under <c>--content faithful</c>
/// they are hidden and refused and an extras-off build has none.
/// <para>
/// M3e (architect plan M3 section 2): on the Equipment tab the added equipment's tunables (<see cref="AddedEquipmentTuning"/>: the smoke cloud, the stealth field, the overshield; global rows
/// under "All equipment") and the self-use items' carry and use (a list over the thrown items that have <see cref="ThrownSpec.SelfUse"/>: the stealth field and the overshield, whose core
/// Equipment rows skip them); on the Body &amp; regen tab the Ork's class body (a list over <see cref="SimConfig.Bodies"/>, keys <c>orkbody/...</c> so they never read as the marine's
/// <c>body/marine/...</c>). Loaded: the added equipment where <see cref="AddedEquipmentRules.On"/>, the Ork body where the Orks flag is on and the config has a class body. The Extended
/// weapons and grenades (the autocannon, the smoke grenade) keep their core Weapons and Equipment rows (M2's reading, lead-accepted). Ranges are ours (generous editing bounds); every value
/// these rows edit is ours too (added content has no original value).
/// </para>
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of the added equipment's global rows (0x8000..0x801F), the self-use rows (0x8020..0x803F) and the Ork body rows (0x8040..0x805F).</summary>
    const ushort AddedEquipmentFirstId = ExtrasFirstId, SelfUseFirstId = ExtrasFirstId + 0x20, OrkBodyFirstId = ExtrasFirstId + 0x40;

    static partial void ExtrasTuneRows(List<TuneRow> rows)
    {
        rows.AddRange(AddedEquipmentRows());
        rows.AddRange(SelfUseRows());
        rows.AddRange(OrkBodyRows());
        rows.AddRange(MeleeOverhaulRows());   // melee overhaul M1 (TuneCatalog.MeleeOverhaul.cs)
    }

    // ---- the added equipment's tunables (Equipment tab, global) ----

    static bool AddedEquipmentLoaded(SimConfig c) => AddedEquipmentRules.On(c.Extras);

    static TuneRow Added(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing,
        Func<AddedEquipmentTuning, float> get, Func<AddedEquipmentTuning, float, AddedEquipmentTuning> set, string? note = null) =>
        new(id, "equipment/" + field, TuneTab.Equipment, label, unit, min, max, 0f, timing)
        {
            Get = (c, _, _) => get(c.AddedEquipmentTuning),
            Set = (c, _, _, v) => c with { AddedEquipmentTuning = set(c.AddedEquipmentTuning, v) },
            Scope = TuneScope.Extras, Loaded = AddedEquipmentLoaded, Note = note,
        };

    /// <summary>The cooldown of the added item named <paramref name="name"/> in <paramref name="c"/> (null: not in this config).</summary>
    static float? ItemCooldown(SimConfig c, string name) => AddedEquipmentRules.IndexOf(c, name) is var i and >= 0 ? c.Thrown[i].Cooldown : null;

    static IEnumerable<TuneRow> AddedEquipmentRows()
    {
        const string CloudLive = "a cloud in the air re-reads it";
        static bool Fade(SimConfig c) => c.AddedEquipmentTuning.SmokeOpaqueSeconds <= c.AddedEquipmentTuning.SmokeSeconds;
        static bool StealthWithinCooldown(SimConfig c) => ItemCooldown(c, AddedEquipmentRules.StealthName) is not { } cd || c.AddedEquipmentTuning.StealthSeconds <= cd;
        static bool ShieldWithinCooldown(SimConfig c) => ItemCooldown(c, AddedEquipmentRules.OvershieldName) is not { } cd || c.AddedEquipmentTuning.OvershieldSeconds <= cd;
        const string FadeNote = "opaque until at most the cloud's length";

        // the smoke cloud (0x8000..0x8007)
        yield return Added(AddedEquipmentFirstId + 0, "smoke_radius", "Smoke: cloud radius", "m", 0.1f, 50f, TuneTiming.Live, t => t.SmokeRadius, (t, v) => t with { SmokeRadius = v }, CloudLive);
        yield return Added(AddedEquipmentFirstId + 1, "smoke_lift", "Smoke: cloud centre above the blast", "m", 0f, 20f, TuneTiming.NextAction, t => t.SmokeLift, (t, v) => t with { SmokeLift = v },
            "from the next cloud: a cloud's centre is fixed when it bursts");
        yield return Added(AddedEquipmentFirstId + 2, "smoke_grow_time", "Smoke: grows to full size in", "s", 0f, 60f, TuneTiming.Live, t => t.SmokeGrowSeconds, (t, v) => t with { SmokeGrowSeconds = v }, CloudLive);
        yield return Added(AddedEquipmentFirstId + 3, "smoke_opaque_until", "Smoke: opaque until", "s after the burst", 0f, 600f, TuneTiming.Live, t => t.SmokeOpaqueSeconds, (t, v) => t with { SmokeOpaqueSeconds = v },
            "a cloud in the air re-reads it, within its own length") with { Relation = (c, _, _) => Fade(c), RelationNote = FadeNote };
        yield return Added(AddedEquipmentFirstId + 4, "smoke_lasts", "Smoke: cloud lasts", "s", 0.05f, 600f, TuneTiming.NextAction, t => t.SmokeSeconds, (t, v) => t with { SmokeSeconds = v },
            "from the next cloud: a cloud in the air keeps its end and thins to it") with { Relation = (c, _, _) => Fade(c), RelationNote = FadeNote };
        yield return Added(AddedEquipmentFirstId + 5, "smoke_core_share", "Smoke: sight-blocking core", "share of the radius", 0f, 1f, TuneTiming.Live, t => t.SmokeCoreFraction, (t, v) => t with { SmokeCoreFraction = v },
            "sight rules at once; a cloud's look keeps the share it appeared with");
        yield return Added(AddedEquipmentFirstId + 6, "smoke_block_opacity", "Smoke: blocks sight above opacity", "0..1", 0f, 1f, TuneTiming.Live, t => t.SmokeBlockOpacity, (t, v) => t with { SmokeBlockOpacity = v }, CloudLive);
        yield return Added(AddedEquipmentFirstId + 7, "smoke_close_sight", "Smoke: always see within", "m", 0f, 50f, TuneTiming.Live, t => t.SmokeCloseSight, (t, v) => t with { SmokeCloseSight = v });

        // the stealth field (0x8010..0x8011) and the overshield (0x8018)
        yield return Added(AddedEquipmentFirstId + 0x10, "stealth_lasts", "Stealth field lasts", "s", 0.05f, 600f, TuneTiming.NextAction, t => t.StealthSeconds, (t, v) => t with { StealthSeconds = v },
            "from the next use") with { Relation = (c, _, _) => StealthWithinCooldown(c), RelationNote = "at most the item's time between uses (the own HUD counts down by it)" };
        yield return Added(AddedEquipmentFirstId + 0x11, "stealth_kill_window", "Stealth: a kill recharges it within", "s after the use", 0f, 600f, TuneTiming.Live, t => t.StealthKillWindow,
            (t, v) => t with { StealthKillWindow = v });
        yield return Added(AddedEquipmentFirstId + 0x18, "overshield_lasts", "Overshield lasts", "s", 0.05f, 600f, TuneTiming.NextAction, t => t.OvershieldSeconds, (t, v) => t with { OvershieldSeconds = v },
            "from the next use") with { Relation = (c, _, _) => ShieldWithinCooldown(c), RelationNote = "at most the item's time between uses (the own HUD shows the layer while it runs)" };
    }

    // ---- the self-use items (Equipment tab, a list over the thrown items with SelfUse) ----

    static TuneRow SelfUse(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<ThrownSpec, float?> get, Func<ThrownSpec, float, ThrownSpec> set) =>
        ItemRow(id, "selfuse/" + TuneRow.TargetSlot + "/" + field, TuneTab.Equipment, label, unit, min, max, timing,
            c => c.Thrown, (c, l) => c with { Thrown = l }, t => t.Variants, (t, l) => t with { Variants = l }, ThrownNames,
            t => t.SelfUse is null ? null : get(t), set) with { Scope = TuneScope.Extras, Loaded = AddedEquipmentLoaded };

    static IEnumerable<TuneRow> SelfUseRows()
    {
        static ThrownSpec Spec(SimConfig c, int t, int v) => v == TuneEntry.BaseVariant ? c.Thrown[t] : c.Thrown[t].Variants[v].Spec;
        static bool Counts(ThrownSpec t) => t.InitialCount < 0 || t.InitialCount <= t.Count;
        static bool Use(ThrownSpec t) => t.SelfUse is not { } u || u.Release <= u.Duration;
        static bool Lasts(SimConfig c, ThrownSpec t) =>
            (!AddedEquipmentRules.IsStealth(t) || c.AddedEquipmentTuning.StealthSeconds <= t.Cooldown) && (!AddedEquipmentRules.IsOvershield(t) || c.AddedEquipmentTuning.OvershieldSeconds <= t.Cooldown);
        const string CountNote = "carried at spawn at most the most carried";

        yield return SelfUse(SelfUseFirstId + 0, "count", "Most carried", "items", 0f, 255f, TuneTiming.NextSpawn, t => t.Count, (t, v) => t with { Count = (int)v }) with
        {
            Whole = true, WireMax = 255f, WireNote = "a u8 in the own record", Relation = (c, t, v) => Counts(Spec(c, t, v)), RelationNote = CountNote,
        };
        yield return SelfUse(SelfUseFirstId + 1, "initial_count", "Carried at spawn", "items", 0f, 255f, TuneTiming.NextSpawn, t => t.SpawnCount, (t, v) => t with { InitialCount = (int)v }) with
        {
            Whole = true, WireMax = 255f, WireNote = "a u8 in the own record", Relation = (c, t, v) => Counts(Spec(c, t, v)), RelationNote = CountNote,
        };
        yield return SelfUse(SelfUseFirstId + 2, "cooldown", "Time between uses", "s", 0f, 600f, TuneTiming.NextAction, t => t.Cooldown, (t, v) => t with { Cooldown = v }) with
        {
            Relation = (c, t, v) => Lasts(c, Spec(c, t, v)), RelationNote = "at least the field's or the layer's length (the own HUD times it by the cooldown)",
        };
        yield return SelfUse(SelfUseFirstId + 3, "use_release", "Use: takes effect after", "s", 0f, 10f, TuneTiming.NextAction, t => t.SelfUse?.Release, (t, v) => t with { SelfUse = t.SelfUse! with { Release = v } }) with
        {
            Relation = (c, t, v) => Use(Spec(c, t, v)), RelationNote = "takes effect within the use",
        };
        yield return SelfUse(SelfUseFirstId + 4, "use_duration", "Use: blocks the weapon for", "s", 0f, 10f, TuneTiming.NextAction, t => t.SelfUse?.Duration, (t, v) => t with { SelfUse = t.SelfUse! with { Duration = v } }) with
        {
            Relation = (c, t, v) => Use(Spec(c, t, v)), RelationNote = "takes effect within the use",
        };
    }

    // ---- the Ork's class body (Body & regen tab, a list over the class bodies) ----

    static bool OrkBodyLoaded(SimConfig c) => c.Extras.HasFlag(ContentExtras.Orks) && c.Bodies.Count > 0;

    static IReadOnlyList<string> BodyNames(SimConfig c) => c.Bodies.Select(b => b.Name).ToArray();

    static TuneRow OrkBody(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<BodySpec, float> get, Func<BodySpec, float, BodySpec> set, string? note = null) =>
        new(id, "orkbody/" + TuneRow.TargetSlot + "/" + field, TuneTab.BodyRegen, label, unit, min, max, 0f, timing)
        {
            Get = (c, t, _) => get(c.Bodies[t]),
            Set = (c, t, _, v) => c with { Bodies = Replace(c.Bodies, t, set(c.Bodies[t], v)) },
            TargetNames = BodyNames, Scope = TuneScope.Extras, Loaded = OrkBodyLoaded, Note = note,
        };

    static IEnumerable<TuneRow> OrkBodyRows()
    {
        const string Spawn = "filled at the next spawn; regeneration tops up to the new maximum live";
        const float Speed = 0.01f, MaxSpeed = 100f;
        ushort id = OrkBodyFirstId;
        yield return OrkBody(id++, "health_max", "Health", "health points", 1f, 10000f, TuneTiming.NextSpawn, b => b.HealthMax, (b, v) => b with { HealthMax = v }, Spawn);
        yield return OrkBody(id++, "health_regen_delay", "Health regeneration delay", "s after the last hit", 0f, 600f, TuneTiming.Live, b => b.HealthRegenDelay, (b, v) => b with { HealthRegenDelay = v });
        yield return OrkBody(id++, "health_regen_rate", "Health regeneration rate", "health/s", 0f, 10000f, TuneTiming.Live, b => b.HealthRegenRate, (b, v) => b with { HealthRegenRate = v });
        yield return OrkBody(id++, "armour_max", "Armour", "armour points", 0f, 10000f, TuneTiming.NextSpawn, b => b.ShieldMax, (b, v) => b with { ShieldMax = v }, Spawn);
        yield return OrkBody(id++, "armour_regen_delay", "Armour regeneration delay", "s after the last hit", 0f, 600f, TuneTiming.Live, b => b.ShieldRegenDelay, (b, v) => b with { ShieldRegenDelay = v });
        yield return OrkBody(id++, "armour_regen_rate", "Armour regeneration rate", "armour/s", 0f, 10000f, TuneTiming.Live, b => b.ShieldRegenRate, (b, v) => b with { ShieldRegenRate = v });
        yield return OrkBody(id++, "speed_run", "Run speed", "m/s", Speed, MaxSpeed, TuneTiming.Live, b => b.RunSpeed, (b, v) => b with { RunSpeed = v });
        yield return OrkBody(id++, "speed_strafe", "Strafe speed", "m/s", Speed, MaxSpeed, TuneTiming.Live, b => b.StrafeSpeed, (b, v) => b with { StrafeSpeed = v });
        yield return OrkBody(id++, "speed_back", "Backward speed", "m/s", Speed, MaxSpeed, TuneTiming.Live, b => b.BackSpeed, (b, v) => b with { BackSpeed = v });
        yield return OrkBody(id++, "speed_sprint", "Sprint speed", "m/s", Speed, MaxSpeed, TuneTiming.Live, b => b.SprintSpeed, (b, v) => b with { SprintSpeed = v });
        yield return OrkBody(id++, "speed_walk", "Walk speed", "m/s", Speed, MaxSpeed, TuneTiming.Live, b => b.WalkSpeed, (b, v) => b with { WalkSpeed = v });
        yield return OrkBody(id++, "speed_aim_run", "Aimed run speed", "m/s", Speed, MaxSpeed, TuneTiming.Live, b => b.AimRunSpeed, (b, v) => b with { AimRunSpeed = v });
        yield return OrkBody(id++, "speed_aim_strafe", "Aimed strafe speed", "m/s", Speed, MaxSpeed, TuneTiming.Live, b => b.AimStrafeSpeed, (b, v) => b with { AimStrafeSpeed = v });
        yield return OrkBody(id++, "speed_aim_back", "Aimed backward speed", "m/s", Speed, MaxSpeed, TuneTiming.Live, b => b.AimBackSpeed, (b, v) => b with { AimBackSpeed = v });
    }
}

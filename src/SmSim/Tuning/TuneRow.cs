namespace SmSim;

/// <summary>tuning-panel (brief tuning-panel v1): the panel tab a row is shown in (the owner's tabs, in his order).</summary>
public enum TuneTab : byte { Weapons, MeleeActions, Perks, Equipment, BodyRegen, Movement, DamageRules, Scoring }

/// <summary>
/// tuning-panel: when an edited value takes effect (the panel's tag): <see cref="Live"/> the next tick (in-flight projectiles too), <see cref="NextAction"/> the next shot, reload,
/// swing, throw or use, <see cref="NextSpawn"/> the next life (state filled at <c>Combat.Respawned</c>), <see cref="NextMatch"/> baked at match start (read-only mirrors), <see cref="NextReload"/>
/// the next reload (a clip size: the rounds in hand stay until then), <see cref="NextDeath"/> the next death (a respawn wait or a death blast, set when the player dies).
/// Not on the wire or in a file (only the panel reads it); new members go at the end.
/// </summary>
public enum TuneTiming : byte { Live, NextAction, NextSpawn, NextMatch, NextReload, NextDeath }

/// <summary>tuning-panel: a row of the original game's content (every Classic profile) or of added content (rows only from <c>Extras/Tuning/</c>; hidden and refused under <c>--content faithful</c>).</summary>
public enum TuneScope : byte { Classic, Extras }

/// <summary>Why an entry of a tuning set was not applied (<see cref="TuningApply.Check"/>); the server answers a refused entry with it and applies the rest of the batch (the F8 rule).</summary>
public enum TuneRefusal : byte
{
    /// <summary>Applied (or equal to the config's value and dropped).</summary>
    None,
    /// <summary>No row with that id in this build's catalog.</summary>
    UnknownRow,
    /// <summary>A read-only row (a value a host rule sets: edited in host rules, shown here as a mirror).</summary>
    ReadOnly,
    /// <summary>The target or perk variant is not one of this config's (a list index out of range, a list target on a global row, a variant on a row without variants).</summary>
    UnknownTarget,
    /// <summary>The added content the row belongs to is not loaded (<c>--content faithful</c>, or a profile without it).</summary>
    NotLoaded,
    /// <summary>Not a finite number.</summary>
    NotFinite,
    /// <summary>Outside the row's <see cref="TuneRow.Min"/>..<see cref="TuneRow.Max"/>.</summary>
    OutOfRange,
    /// <summary>A fraction for a whole-number row.</summary>
    NotWhole,
    /// <summary>Not on the row's <see cref="TuneRow.Step"/> from its minimum.</summary>
    OffStep,
    /// <summary>Past what the wire or a record field holds (<see cref="TuneRow.WireMin"/>, <see cref="TuneRow.WireMax"/>): applying it would desynchronise a client.</summary>
    WireLimit,
    /// <summary>Breaks a relation with another value of the effective config (<see cref="TuneRow.Relation"/>: fall-off start at most its end, grenades at spawn at most the maximum, ...).</summary>
    Relational,
    /// <summary>The config is Musou Mode's or Warfront's: they never take a tuning set (<see cref="TuningApply.Allowed"/>).</summary>
    NotInThisMode,
}

/// <summary>
/// tuning-panel (architect notes section 3.1): one tunable value of the simulation config, as the panel, the override layer, the export file and the wire see it.
/// <para>
/// <paramref name="Id"/> is the row's number on the wire (a u16; never reused, core rows below <see cref="TuneCatalog.ExtrasFirstId"/>, added-content rows from it). <paramref name="Key"/>
/// names it in export files (<c>&lt;kind&gt;/&lt;target&gt;/&lt;field&gt;</c>, stable across installs and builds); a row over a list of the config (weapons, thrown items, ...) writes
/// <c>{target}</c> where each target's name goes and gives <see cref="TargetNames"/>. Values are absolute in <paramref name="Unit"/>, between <paramref name="Min"/> and <paramref name="Max"/>
/// and on <paramref name="Step"/> from the minimum (0: any value). <paramref name="Timing"/> is when an edit takes effect (the panel's tag).
/// </para>
/// <para>
/// <see cref="Get"/> and <see cref="Set"/> take (config, target, variant): the target is an index into the row's list (<see cref="TuneEntry.GlobalTarget"/> for a global row), the variant an
/// index into that target's perk variants (<see cref="TuneEntry.BaseVariant"/> for the item itself). <see cref="Set"/> returns a copy (<c>with</c>) and never adds or removes a list entry,
/// so every index on the wire stays valid. A read-only row has no <see cref="Set"/>.
/// </para>
/// </summary>
public sealed record TuneRow(ushort Id, string Key, TuneTab Tab, string Label, string Unit, float Min, float Max, float Step, TuneTiming Timing)
{
    /// <summary>The value in a config (for a read-only mirror: the value in force).</summary>
    public required Func<SimConfig, int, int, float> Get { get; init; }
    /// <summary>The config with the value set (a copy); null: read-only.</summary>
    public Func<SimConfig, int, int, float, SimConfig>? Set { get; init; }
    /// <summary>Added content or the original game's (<see cref="TuneScope"/>).</summary>
    public TuneScope Scope { get; init; } = TuneScope.Classic;
    /// <summary>For an added-content row: whether its target exists in a config (its flag loaded). Null: always (a Classic row).</summary>
    public Func<SimConfig, bool>? Loaded { get; init; }
    /// <summary>A whole number (counts, clip sizes): a fraction is refused.</summary>
    public bool Whole { get; init; }
    /// <summary>Shown only with the panel's Advanced switch (melee and jump hit times and durations: they move the simulation but not the animation; owner card 2026-12-19).</summary>
    public bool Advanced { get; init; }
    /// <summary>The host rule that sets this very value: the row is a read-only mirror of it (edited in host rules; architect notes section 2).</summary>
    public RuleId? Mirrors { get; init; }
    /// <summary>Whether the row cannot be edited here (no <see cref="Set"/>).</summary>
    public bool ReadOnly => Set is null;
    /// <summary>The smallest and largest value the wire or a record field holds (null: no limit beyond <see cref="Min"/> / <see cref="Max"/>), with why (<see cref="WireNote"/>).</summary>
    public float? WireMin { get; init; }
    /// <inheritdoc cref="WireMin"/>
    public float? WireMax { get; init; }
    /// <summary>What limits the value on the wire ("a u8 in the own record").</summary>
    public string? WireNote { get; init; }
    /// <summary>A relation the effective config must keep after the whole batch is applied (false: the entry is refused as <see cref="TuneRefusal.Relational"/>), with its words.</summary>
    public Func<SimConfig, int, int, bool>? Relation { get; init; }
    /// <inheritdoc cref="Relation"/>
    public string? RelationNote { get; init; }
    /// <summary>The names of a list row's targets in a config, by index (wargear names); null: a global row.</summary>
    public Func<SimConfig, IReadOnlyList<string>>? TargetNames { get; init; }
    /// <summary>The perk variants of a target (each the upgrade strings it needs, joined by <c>+</c>); null: the row has no variants.</summary>
    public Func<SimConfig, int, IReadOnlyList<string>>? VariantNames { get; init; }
    /// <summary>A note for the panel (where the value comes from, what it does not cover).</summary>
    public string? Note { get; init; }
    /// <summary>
    /// tuning-panel M2: whether a list row's target has this field at all (a heat row on a weapon without heat, a projectile row on a hit-scan gun). Null: every target has it. The panel lists a row
    /// for a target only when it has it; an entry for a target without it is refused as <see cref="TuneRefusal.UnknownTarget"/>.
    /// </summary>
    public Func<SimConfig, int, bool>? Has { get; init; }
    /// <summary>
    /// tuning-panel M2 (brief: "the SM1 data value marked where they differ"): the install's value before the owner's overrides (<c>OwnerBalance</c>, the owner's feel scales) where a config
    /// records one (<see cref="SimConfig.DataValues"/>); null: the data value is the config's own (no override touched it). Use <see cref="DataValue"/>.
    /// </summary>
    public Func<SimConfig, int, int, float?>? Data { get; init; }

    /// <summary>The placeholder a list row's key carries for the target's name.</summary>
    public const string TargetSlot = "{target}";

    /// <summary>Whether the row is over a list of the config (it has targets).</summary>
    public bool IsList => TargetNames is not null;

    /// <summary>Whether the row exists for a target of <paramref name="config"/> (a global row: always; a list row: the target is in the list and has the field, <see cref="Has"/>).</summary>
    public bool Applies(SimConfig config, int target)
    {
        if (!IsList) return target == TuneEntry.GlobalTarget;
        if (target < 0 || target >= TargetNames!(config).Count) return false;
        return Has is not { } has || has(config, target);
    }

    /// <summary>
    /// The SM1 data value of the row's value in <paramref name="config"/>: what the install gives before the owner's overrides (the panel's marker beside the Original column). Equal to
    /// <see cref="Get"/> wherever no override changed it. Never written to an export or a default (they hold changed values only).
    /// </summary>
    public float DataValue(SimConfig config, int target, int variant) => Data?.Invoke(config, target, variant) ?? Get(config, target, variant);

    /// <summary>Whether the SM1 data value differs from the config's own (the panel marks the row).</summary>
    public bool DataDiffers(SimConfig config, int target, int variant) => Data?.Invoke(config, target, variant) is { } d && d != Get(config, target, variant);

    /// <summary>The export key of an entry: the row's key with the target's name, and <c>@</c> and the variant's upgrades for a perk variant.</summary>
    public string KeyFor(string? target, string? variant = null)
    {
        string key = IsList ? Key.Replace(TargetSlot, target ?? "", StringComparison.Ordinal) : Key;
        return variant is null ? key : key + "@" + variant;
    }
}

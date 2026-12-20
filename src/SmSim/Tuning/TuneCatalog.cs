namespace SmSim;

/// <summary>
/// tuning-panel (brief tuning-panel v1; architect notes section 3.1): the table of every tunable value, as <see cref="RuleCatalog"/> is for host rules. The panel lists it, the override
/// layer (<see cref="TuningApply"/>) applies a <see cref="TuningSet"/> by it, the export file (<see cref="TuningFile"/>) names its rows by key and the wire by id.
/// <para>
/// M2 adds the Weapons tab and the Equipment tab's Classic rows (<c>TuneCatalog.Weapons.cs</c>, <c>TuneCatalog.Equipment.cs</c>). M1 rows: Body &amp; regen (the marine's health, armour and their regeneration: the <see cref="SimConfig"/> fields a class without a body of its own plays) and the Scoring tab's read-only
/// mirrors of the host rules that set the same values (respawn time, score and time limits, Seize capture and neutralise times, countdown, players per side). M2 and M3 add their tabs' rows
/// with new ids. Added-content rows come only from <c>Extras/Tuning/</c> through <see cref="ExtrasTuneRows"/>, with ids from <see cref="ExtrasFirstId"/>.
/// </para>
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of an added-content row (core rows stay below it, so an extras-off build numbers the core rows the same).</summary>
    public const ushort ExtrasFirstId = 0x8000;
    /// <summary>The catalog's version, hashed with a promoted default (<see cref="SimConfig.TuningDefault"/>) and written into export files. Raise it when a row's meaning changes.</summary>
    public const int CoreVersion = 1;

    readonly Dictionary<ushort, TuneRow> _byId;
    readonly Dictionary<string, TuneRow> _byKey;

    /// <summary>Every row, in panel order (core rows, then added content's).</summary>
    public IReadOnlyList<TuneRow> Rows { get; }
    /// <summary>The catalog's version (<see cref="CoreVersion"/> for <see cref="Default"/>).</summary>
    public int Version { get; }

    TuneCatalog(int version, IReadOnlyList<TuneRow> rows)
    {
        Version = version;
        Rows = rows;
        _byId = new Dictionary<ushort, TuneRow>(rows.Count);
        _byKey = new Dictionary<string, TuneRow>(rows.Count, StringComparer.Ordinal);
        foreach (var r in rows)
        {
            ArgumentNullException.ThrowIfNull(r);
            if (string.IsNullOrWhiteSpace(r.Key) || r.Key.Contains('@', StringComparison.Ordinal)) throw new InvalidOperationException($"TuneCatalog row {r.Id}: key '{r.Key}'");
            if (r.IsList != r.Key.Contains(TuneRow.TargetSlot, StringComparison.Ordinal)) throw new InvalidOperationException($"TuneCatalog {r.Key}: a list row and only a list row has {TuneRow.TargetSlot} in its key");
            if ((r.Scope == TuneScope.Extras) != (r.Id >= ExtrasFirstId)) throw new InvalidOperationException($"TuneCatalog {r.Key}: id {r.Id} is in the wrong range for its scope");
            if (!float.IsFinite(r.Min) || !float.IsFinite(r.Max) || r.Min > r.Max || !float.IsFinite(r.Step) || r.Step < 0f) throw new InvalidOperationException($"TuneCatalog {r.Key}: range");
            if (r.Id == TuneEntry.NoRow) throw new InvalidOperationException($"TuneCatalog {r.Key}: id {r.Id} is reserved");
            if (!_byId.TryAdd(r.Id, r)) throw new InvalidOperationException($"TuneCatalog: id {r.Id} twice ({r.Key})");
            if (!_byKey.TryAdd(r.Key, r)) throw new InvalidOperationException($"TuneCatalog: key {r.Key} twice");
        }
    }

    /// <summary>A catalog of these rows (tests and tools; the game uses <see cref="Default"/>). Throws for duplicate ids or keys, a bad range, or an id outside its scope's range.</summary>
    public static TuneCatalog Of(int version, IEnumerable<TuneRow> rows) => new(version, rows.ToArray());

    static readonly Lazy<TuneCatalog> DefaultLazy = new(() =>
    {
        var rows = new List<TuneRow>(CoreRows());
        ExtrasTuneRows(rows);   // EXTRAS-HOOK: added content's rows (Extras/Tuning/), ids from ExtrasFirstId
        return new TuneCatalog(CoreVersion, rows);
    });

    /// <summary>This build's catalog: the core rows and, where added content is compiled, its rows.</summary>
    public static TuneCatalog Default => DefaultLazy.Value;

    /// <summary>Hook for added content: may append rows (scope <see cref="TuneScope.Extras"/>, ids from <see cref="ExtrasFirstId"/>, each with <see cref="TuneRow.Loaded"/>). Implemented in <c>Extras/Tuning/</c>.</summary>
    static partial void ExtrasTuneRows(List<TuneRow> rows);

    /// <summary>The row with this id, or null.</summary>
    public TuneRow? Row(ushort id) => _byId.GetValueOrDefault(id);

    /// <summary>The row with this key (a list row by its pattern, <c>weapon/{target}/damage</c>), or null.</summary>
    public TuneRow? Find(string key) => _byKey.GetValueOrDefault(key);

    /// <summary>The rows of a tab, in order.</summary>
    public IEnumerable<TuneRow> InTab(TuneTab tab) => Rows.Where(r => r.Tab == tab);

    /// <summary>
    /// The export key of an entry in <paramref name="config"/> (<see cref="TuneRow.KeyFor"/>), or null when its row, target or variant is not one of this catalog's or this config's.
    /// </summary>
    public string? KeyOf(TuneEntry entry, SimConfig config)
    {
        if (Row(entry.Row) is not { } row) return null;
        if (!TryNames(row, config, entry.Target, entry.Variant, out string? target, out string? variant)) return null;
        return row.KeyFor(target, variant);
    }

    /// <summary>
    /// Reads an export key back into (row, target, variant) for <paramref name="config"/>: the row by its key, a list row's target by name, a perk variant (<c>@</c>) by its upgrades.
    /// False with a reason in words when the key names nothing in this catalog or this config.
    /// </summary>
    public bool TryParseKey(string key, SimConfig config, out ushort row, out ushort target, out byte variant, out string reason)
    {
        row = TuneEntry.NoRow; target = TuneEntry.GlobalTarget; variant = TuneEntry.BaseVariant; reason = "";
        string? variantName = null;
        int at = key.IndexOf('@', StringComparison.Ordinal);
        if (at >= 0) { variantName = key[(at + 1)..]; key = key[..at]; }
        if (_byKey.TryGetValue(key, out var global) && !global.IsList)
        {
            if (variantName is not null) { reason = $"{key}: has no perk variants"; return false; }
            row = global.Id;
            return true;
        }
        foreach (var r in Rows)
        {
            if (!r.IsList) continue;
            int slot = r.Key.IndexOf(TuneRow.TargetSlot, StringComparison.Ordinal);
            string prefix = r.Key[..slot], suffix = r.Key[(slot + TuneRow.TargetSlot.Length)..];
            if (key.Length <= prefix.Length + suffix.Length || !key.StartsWith(prefix, StringComparison.Ordinal) || !key.EndsWith(suffix, StringComparison.Ordinal)) continue;
            string name = key[prefix.Length..^suffix.Length];
            var names = r.TargetNames!(config);
            int index = IndexOf(names, name);
            if (index < 0 || index >= TuneEntry.GlobalTarget) { reason = $"{key}: no '{name}' in this match's content"; return false; }
            if (variantName is not null)
            {
                var variants = r.VariantNames?.Invoke(config, index) ?? [];
                int v = IndexOf(variants, variantName);
                if (v < 0 || v >= TuneEntry.BaseVariant) { reason = $"{key}@{variantName}: no such perk variant"; return false; }
                variant = (byte)v;
            }
            row = r.Id; target = (ushort)index;
            return true;
        }
        reason = $"{key}: not a tunable value of this build";
        return false;
    }

    static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++) if (string.Equals(names[i], name, StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>A target's and variant's names for a key (null for none); false when they do not exist in <paramref name="config"/>.</summary>
    internal static bool TryNames(TuneRow row, SimConfig config, ushort target, byte variant, out string? targetName, out string? variantName)
    {
        targetName = null; variantName = null;
        if (!row.IsList) return target == TuneEntry.GlobalTarget && variant == TuneEntry.BaseVariant;
        var names = row.TargetNames!(config);
        if (target == TuneEntry.GlobalTarget || target >= names.Count) return false;
        targetName = names[target];
        if (variant == TuneEntry.BaseVariant) return true;
        var variants = row.VariantNames?.Invoke(config, target) ?? [];
        if (variant >= variants.Count) return false;
        variantName = variants[variant];
        return true;
    }

    // ---- the core rows ----

    static TuneRow Body(ushort id, string field, string label, string unit, float max, TuneTiming timing, Func<SimConfig, float> get, Func<SimConfig, float, SimConfig> set, float min = 0f, string? note = null) =>
        new(id, "body/marine/" + field, TuneTab.BodyRegen, label, unit, min, max, 0f, timing) { Get = (c, _, _) => get(c), Set = (c, _, _, v) => set(c, v), Note = note };

    static TuneRow Mirror(ushort id, string field, RuleId rule, string label, string unit, Func<SimConfig, float> get)
    {
        var e = RuleCatalog.Of(rule);
        return new(id, "scoring/" + field, TuneTab.Scoring, label, unit, e.Min / (float)e.Scale, e.Max / (float)e.Scale, 0f, TuneTiming.NextMatch)
        {
            Get = (c, _, _) => get(c), Mirrors = rule, Note = $"set by the host rule \"{e.Label}\"",
        };
    }

    /// <summary>
    /// The original game's rows. Ranges are ours (generous editing bounds, not balance limits): health at least 1 (a body with none dies on spawn), armour, delays and rates from 0.
    /// The marine's fields are what every class without a body of its own plays (<see cref="SimConfig.For"/>); class bodies (the Ork Boy, added content) get their own rows from
    /// <c>Extras/Tuning/</c>. A perk that sets an absolute armour (the Iron Halo's <see cref="ShieldUpgrade"/>) keeps its own values; perks that add to a rate or delay add to the edited one.
    /// </summary>
    static IEnumerable<TuneRow> CoreRows() =>
    [
        // ---- Body & regen (ids 1..99) ----
        Body(1, "health_max", "Health", "health points", 10000f, TuneTiming.NextSpawn, c => c.HealthMax, (c, v) => c with { HealthMax = v }, min: 1f,
            note: "filled at the next spawn; regeneration tops up to the new maximum live"),
        Body(2, "health_regen_delay", "Health regeneration delay", "s after the last hit", 600f, TuneTiming.Live, c => c.HealthRegenDelay, (c, v) => c with { HealthRegenDelay = v }),
        Body(3, "health_regen_rate", "Health regeneration rate", "health/s", 10000f, TuneTiming.Live, c => c.HealthRegenRate, (c, v) => c with { HealthRegenRate = v }),
        Body(4, "armour_max", "Armour", "armour points", 10000f, TuneTiming.NextSpawn, c => c.ShieldMax, (c, v) => c with { ShieldMax = v },
            note: "filled at the next spawn; regeneration tops up to the new maximum live; the host rule Max armour scales it"),
        Body(5, "armour_regen_delay", "Armour regeneration delay", "s after the last hit", 600f, TuneTiming.Live, c => c.ShieldRegenDelay, (c, v) => c with { ShieldRegenDelay = v }),
        Body(6, "armour_regen_rate", "Armour regeneration rate", "armour/s", 10000f, TuneTiming.Live, c => c.ShieldRegenRate, (c, v) => c with { ShieldRegenRate = v },
            note: "time to full = armour / rate; the host rule Armour regeneration switches it off"),
        // ---- Scoring: read-only mirrors of host rules (ids 100..199) ----
        Mirror(100, "respawn_time", RuleId.RespawnTime, "Respawn time", "s", c => c.RespawnTime),
        Mirror(101, "score_limit", RuleId.ScoreLimit, "Score limit (Annihilation)", "points", c => c.Rules[RuleId.ScoreLimit]),
        Mirror(102, "seize_score_limit", RuleId.SeizeScoreLimit, "Score limit (Seize Ground)", "points", c => c.Rules[RuleId.SeizeScoreLimit]),
        Mirror(103, "time_limit", RuleId.TimeLimit, "Time limit", "s (0: none)", c => c.Rules.TimeLimitSeconds),
        Mirror(104, "capture_time", RuleId.CaptureTime, "Seize capture time", "s", c => c.Rules.CaptureSeconds),
        Mirror(105, "neutralise_time", RuleId.NeutraliseTime, "Seize neutralise time", "s", c => c.Rules.NeutraliseSeconds),
        Mirror(106, "countdown", RuleId.Countdown, "Match countdown", "s", c => c.Rules.CountdownSeconds),
        Mirror(107, "players_per_side", RuleId.PlayersPerSide, "Players per side", "players", c => c.Rules.PlayersPerSide),
        // ---- Weapons (ids 200..599; TuneCatalog.Weapons.cs) and Equipment (ids 600..699; TuneCatalog.Equipment.cs), M2 ----
        .. WeaponRows(),
        .. EquipmentRows(),
        // ---- M3 (plan m3-architect.md): one family per file, each in its own id range (registered by the interface commit M3-0; rows added by each family's task) ----
        .. MeleeRows(),        // ids 700..899, TuneCatalog.Melee.cs (M3a)
        .. PerkRows(),         // ids 900..999, TuneCatalog.Perks.cs (M3b)
        .. MovementRows(),     // ids 1000..1199, TuneCatalog.Movement.cs (M3c)
        .. DamageRuleRows(),   // ids 1200..1299, TuneCatalog.DamageRules.cs (M3d)
        .. ScoringRows(),      // ids 1300..1499, TuneCatalog.Scoring.cs (M3d)
    ];
}

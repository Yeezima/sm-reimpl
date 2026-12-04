namespace SmSim;

/// <summary>
/// Host rules M1 (decision 2026-12-01-host-rules-match-chooser): the Classic PvP host rules of one match, one whole-number value per <see cref="RuleCatalog"/> row (in that
/// row's unit). Pure and immutable: <see cref="With"/> makes a new set. The server sends it in its <c>Challenge</c> (<see cref="RuleSetCodec"/>); both sides apply it with
/// <see cref="Apply"/> (the simulation's part) and the server with <see cref="ApplyMatch"/> (the match flow's part), and the config hash covers it (<see cref="SimConfig.Rules"/>),
/// so a client that ignored it is refused. Rules never edit the class, weapon or perk lists: every index on the wire stays stable.
/// </summary>
public sealed record RuleSet
{
    readonly int[] _values;

    RuleSet(int[] values)
    {
        _values = values;
        IsDefault = true;
        for (int i = 0; i < values.Length; i++) if (values[i] != RuleCatalog.All[i].Default) { IsDefault = false; break; }
        TouchesBody = values[(int)RuleId.ArmourMax] != 100 || values[(int)RuleId.ArmourRegen] == 0;
    }

    /// <summary>Every rule at its original default (<see cref="RuleEntry.Default"/>): the set a server without <c>--rules</c> runs; 2 bytes on the wire.</summary>
    public static readonly RuleSet Default = new(RuleCatalog.All.Select(e => e.Default).ToArray());

    /// <summary>Whether every rule is at its default (the config hash then leaves the set out: older hashes unchanged).</summary>
    public bool IsDefault { get; }
    /// <summary>Whether a rule changes the players' bodies (<see cref="ApplyBody"/>): max armour or armour regeneration not at the default.</summary>
    public bool TouchesBody { get; }

    /// <summary>A rule's value in its catalog unit.</summary>
    public int this[RuleId id] => _values[(int)id];

    /// <summary>
    /// The set with one rule changed. Throws for a value the rule does not take (<see cref="RuleEntry.Accepts"/>); callers that read user input check
    /// <see cref="RuleEntry.Accepts"/> first (the codec refuses out-of-range values itself).
    /// </summary>
    public RuleSet With(RuleId id, int value)
    {
        var entry = RuleCatalog.Of(id);
        if (!entry.Accepts(value)) throw new ArgumentOutOfRangeException(nameof(value), $"{entry.Label}: {value} is not one of {entry.Min}..{entry.Max}{(entry.Step > 1 ? $" in steps of {entry.Step}" : "")}");
        if (_values[(int)id] == value) return this;
        var copy = (int[])_values.Clone();
        copy[(int)id] = value;
        return new RuleSet(copy);
    }

    /// <summary>The set with a rule back at its default.</summary>
    public RuleSet Reset(RuleId id) => With(id, RuleCatalog.Of(id).Default);

    /// <summary>The rules not at their default, in catalog order.</summary>
    public IEnumerable<RuleEntry> Changed => RuleCatalog.All.Where(e => _values[(int)e.Id] != e.Default);

    // ---- typed reads (catalog units turned into the simulation's) ----

    /// <summary>The score limit of <paramref name="mode"/> (each mode keeps its own: owner, mockup round 1).</summary>
    public int ScoreLimitFor(GameMode mode) => mode == GameMode.SeizeGround ? this[RuleId.SeizeScoreLimit] : this[RuleId.ScoreLimit];
    /// <summary>The time limit in seconds (0: none).</summary>
    public float TimeLimitSeconds => this[RuleId.TimeLimit];
    public int PlayersPerSide => this[RuleId.PlayersPerSide];
    public float CountdownSeconds => this[RuleId.Countdown] / 10f;
    public float RespawnSeconds => this[RuleId.RespawnTime] / 10f;
    /// <summary>Friendly fire on (choice 1). Reflect (choice 2, M4) does not harm the ally, so it reads false here.</summary>
    public bool FriendlyFire => this[RuleId.FriendlyFire] == 1;
    /// <summary>Max armour as a fraction of each class's own (1: the original).</summary>
    public float ArmourScale => this[RuleId.ArmourMax] / 100f;
    public bool ArmourRegen => this[RuleId.ArmourRegen] != 0;
    /// <summary>Perks on (off: <see cref="Loadouts.PerkIndex"/> gives no perk in either slot, the class default perk included).</summary>
    public bool Perks => this[RuleId.Perks] != 0;
    /// <summary>The player decorator HUD: a client-side switch the HUD obeys; off hides every overhead player decorator (name tags, the aimed name, the Tactical Readout / Signum Link enemy bars); spectator views are not affected.</summary>
    public bool Decorators => this[RuleId.Decorators] != 0;
    /// <summary>Host rules M2: a <c>--maps</c> rotation plays each round in a shuffled order (RotationSupervisor.RotationTurns).</summary>
    public bool ShuffledRotation => this[RuleId.ShuffledRotation] != 0;
    public float CaptureSeconds => this[RuleId.CaptureTime];
    public float NeutraliseSeconds => this[RuleId.NeutraliseTime];

    /// <summary>
    /// Whether this build may run the set: every rule that is not yet effective (<see cref="RuleEntry.Effective"/> false; wired in M4/M5) must be at its default, and an effective
    /// rule at most its <see cref="RuleEntry.EffectiveMax"/> (friendly fire's Reflect waits for M4). Variant rules are
    /// NOT refused on a Faithful-profile server (owner 2026-12-01); the variant code lives under the Extras hooks, so an extras-off build lacks it.
    /// </summary>
    public bool Validate(out string error)
    {
        var refused = RuleCatalog.All.Where(e => !e.AppliesValue(_values[(int)e.Id])).Select(e => e.Effective ? $"{e.Label} {e.Format(_values[(int)e.Id])}" : e.Label).ToList();
        error = refused.Count == 0 ? "" : $"not yet available in this build: {string.Join(", ", refused)}";
        return refused.Count == 0;
    }

    /// <summary>
    /// The simulation config with the rules applied and recorded (<see cref="SimConfig.Rules"/>, hashed): the respawn time; max armour, armour regeneration and perks are read
    /// from the recorded set by <see cref="Loadouts.Body"/> and <see cref="Loadouts.PerkIndex"/>. A default set on a config that has none returns the same instance. Server and
    /// client call it with the same base and set, so their hashes agree.
    /// </summary>
    public static SimConfig Apply(SimConfig baseConfig, RuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(baseConfig);
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.Equals(baseConfig.Rules)) return baseConfig;
        var c = baseConfig with { Rules = rules };
        if (rules[RuleId.RespawnTime] != RuleCatalog.Of(RuleId.RespawnTime).Default) c = c with { RespawnTime = rules.RespawnSeconds };
        return c;
    }

    /// <summary>The match flow's rules with the host rules applied: score limit of the mode, time limit, players per side, countdown, friendly fire, Seize capture and neutralise times.</summary>
    public static MatchRules ApplyMatch(MatchRules match, RuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(rules);
        return match with
        {
            ScoreLimit = rules.ScoreLimitFor(match.Mode), TimeLimit = rules.TimeLimitSeconds, MaxPerSide = rules.PlayersPerSide, CountdownTime = rules.CountdownSeconds,
            FriendlyFire = rules.FriendlyFire, CaptureTime = rules.CaptureSeconds, NeutraliseTime = rules.NeutraliseSeconds,
        };
    }

    /// <summary>A body (health and armour as the perks leave them) under these rules: armour × <see cref="ArmourScale"/>, no armour regeneration when it is off.</summary>
    public BodyStats ApplyBody(BodyStats body)
    {
        if (!TouchesBody) return body;
        if (this[RuleId.ArmourMax] != 100) body = body with { ShieldMax = body.ShieldMax * ArmourScale };
        if (!ArmourRegen) body = body with { ShieldRegenRate = 0f };
        return body;
    }

    /// <summary>The changed rules in words ("respawn time 2 s, perks off"), or "original rules".</summary>
    public string Describe()
    {
        var changed = Changed.Select(e => $"{e.Label.ToLowerInvariant()} {e.Format(this[e.Id])}").ToList();
        return changed.Count == 0 ? "original rules" : string.Join(", ", changed);
    }

    public bool Equals(RuleSet? other) => other is not null && (ReferenceEquals(this, other) || _values.AsSpan().SequenceEqual(other._values));

    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (int v in _values) h.Add(v);
        return h.ToHashCode();
    }

    public override string ToString() => $"RuleSet({Describe()})";

    /// <summary>A set from catalog-ordered values (the codec's reader; values already checked).</summary>
    internal static RuleSet FromValues(int[] values) => new(values);
}

/// <summary>Host rules (mockup round 1, owner 2026-12-02): the built-in presets every host offers; neither can be deleted or overwritten (<c>RulePresetStore</c>).</summary>
public static class RulePresets
{
    /// <summary>The original game's rules (every rule at its default).</summary>
    public static readonly RuleSet Original = RuleSet.Default;

    /// <summary>
    /// "Lethal" (owner 2026-12-02: one hit kills): 1000 % damage, armour regeneration off, health regeneration off; everything else original. Its damage scale and health
    /// regeneration are variant rules wired in M4/M5, so <see cref="RuleSet.Validate"/> refuses it in this build.
    /// </summary>
    public static readonly RuleSet Lethal = RuleSet.Default.With(RuleId.DamageScale, 1000).With(RuleId.ArmourRegen, 0).With(RuleId.HealthRegen, 0);

    /// <summary>The built-ins in the order the preset bar lists them.</summary>
    public static readonly IReadOnlyList<(string Name, RuleSet Rules)> BuiltIn = [("Original", Original), ("Lethal", Lethal)];

    /// <summary>Whether a name is a built-in's (case-insensitive, trimmed).</summary>
    public static bool IsBuiltIn(string name) => BuiltIn.Any(b => string.Equals(b.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
}

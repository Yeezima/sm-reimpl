namespace SmSim;

/// <summary>
/// Host rules M1 (owner decisions 2026-12-01, Classic PvP host rules): one host rule. The number is the rule's bit in <see cref="RuleSetCodec"/>'s presence mask, so it
/// never changes and new rules are appended at the end (a new rule needs a new <see cref="RuleSetCodec.Version"/> only when an older reader must refuse it).
/// </summary>
public enum RuleId : byte
{
    ScoreLimit = 0, SeizeScoreLimit = 1, TimeLimit = 2, PlayersPerSide = 3, Countdown = 4, RespawnTime = 5, FriendlyFire = 6, ArmourMax = 7, ArmourRegen = 8, Perks = 9,
    Decorators = 10, CaptureTime = 11, NeutraliseTime = 12, SeizePointSpawnExtra = 13, ShuffledRotation = 14,
    SpawnProtection = 15, ClassLimit = 16, WeaponLimit = 17, Equipment = 18, DamageScale = 19, HealthScale = 20,
    HealthRegen = 21, HeadshotScale = 22, Gravity = 23, JumpPackFuel = 24, JumpPackRecharge = 25, InfiniteAmmo = 26, Executions = 27,
}

/// <summary>How a rule's value reads: a number in its unit, an on/off switch (0 off, 1 on), or one of named choices (0..n-1).</summary>
public enum RuleKind : byte { Number, Toggle, Choice }

/// <summary>Core rules are the original's host options and the match's own timers; variants change how the match plays (both are allowed on a Faithful-profile server, owner 2026-12-01).</summary>
public enum RuleTier : byte { Core, Variant }

/// <summary>
/// One row of <see cref="RuleCatalog"/>: everything an editor, the review panel and the codec need. <paramref name="Default"/> is the value of the original game (or of this
/// reimplementation where the original's is unknown; <paramref name="Source"/> says which); a value equal to it is absent from the wire. Values are whole numbers in
/// <paramref name="Unit"/> divided by <paramref name="Scale"/> (a respawn of 25 with scale 10 reads 2.5 s). <paramref name="Bytes"/> is the value's width on the wire (1, 2 or 4,
/// little-endian). <paramref name="Effective"/> false: catalogued but not yet wired (M4/M5): <see cref="RuleSet.Validate"/> refuses any other value than the default.
/// <paramref name="EffectiveMax"/>: the largest value this build applies of an effective rule (friendly fire's Reflect, choice 2, comes with M4); larger ones are refused the same way.
/// </summary>
public sealed record RuleEntry(RuleId Id, string Key, string Label, string Group, RuleKind Kind, int Min, int Max, int Default, int Step, string Unit, int Scale, int Bytes,
    RuleTier Tier, bool Effective, string OriginalDefault, string Source, IReadOnlyList<string>? Choices = null, int EffectiveMax = int.MaxValue)
{
    /// <summary>Whether this build applies <paramref name="value"/> (the default always; otherwise an effective rule at most <see cref="EffectiveMax"/>).</summary>
    public bool AppliesValue(int value) => value == Default || (Effective && value <= EffectiveMax);

    /// <summary>Whether <paramref name="value"/> is one this rule takes (in range and on its step from <see cref="Min"/>).</summary>
    public bool Accepts(int value) => value >= Min && value <= Max && (Step <= 1 || (value - Min) % Step == 0);

    /// <summary>The value in words ("2.5 s", "on", "melee only", "mode default").</summary>
    public string Format(int value)
    {
        if (Kind == RuleKind.Toggle) return value != 0 ? "on" : "off";
        if (Kind == RuleKind.Choice) return Choices is { } c && value >= 0 && value < c.Count ? c[value] : value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Id == RuleId.TimeLimit && value == 0) return "none";
        string number = Scale == 1 ? value.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : (value / (double)Scale).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        return Unit.Length == 0 ? number : Unit == "%" ? number + "%" : $"{number} {Unit}";
    }
}

/// <summary>
/// Host rules M1: the one table of every Classic PvP host rule (decision 2026-12-01-host-rules-match-chooser). The codec (<see cref="RuleSetCodec"/>), the config hash
/// (<see cref="SimConfig.Rules"/>), the share code, the host panel's editors and the in-game review panel all read it. "Lethal" is a preset of several rules, not a rule;
/// there is no sprint-off rule (owner). Groups: Limits, Rotation, Respawn, Seize Ground, HUD, Loadout, Damage and health, Movement, Pacing (mockup round 1, owner 2026-12-02: shuffled rotation is core; the score
/// limit is stored per mode; health scale / armour max and health regen / armour regen are separate rules).
/// </summary>
public static class RuleCatalog
{
    const string Original = "original";
    static readonly string[] OffOn = ["off", "on"];

    /// <summary>Every rule, indexed by <see cref="RuleId"/>.</summary>
    public static readonly IReadOnlyList<RuleEntry> All = Array.AsReadOnly(new RuleEntry[]
    {
        // ---- core ----
        new(RuleId.ScoreLimit, "score-limit", "Score limit (Annihilation)", "Limits", RuleKind.Number, 1, 65535, 41, 1, "points", 1, 2, RuleTier.Core, true,
            "41 (provisional)", "original host option (HostOptions.gfx; values in the executable, provisional); stored per mode (owner, mockup round 1)"),
        new(RuleId.SeizeScoreLimit, "seize-score-limit", "Score limit (Seize Ground)", "Limits", RuleKind.Number, 1, 65535, MatchRules.SeizeGroundScoreLimit, 1, "points", 1, 2, RuleTier.Core, true,
            "1000 (provisional)", "original host option (values in the executable, provisional); stored per mode (owner, mockup round 1)"),
        new(RuleId.TimeLimit, "time-limit", "Time limit", "Limits", RuleKind.Number, 0, 86400, 600, 1, "s", 1, 4, RuleTier.Core, true,
            "10 min (provisional)", "original host option (Network_GetTimeLimit; value provisional); 0 = none"),
        new(RuleId.PlayersPerSide, "players-per-side", "Players per side", "Limits", RuleKind.Number, 1, 8, 8, 1, "", 1, 1, RuleTier.Core, true,
            "8 (8v8)", "original lobby size (8v8)"),
        new(RuleId.Countdown, "countdown", "Match countdown", "Limits", RuleKind.Number, 0, 6000, 50, 1, "s", 10, 2, RuleTier.Core, true,
            "5 s (ours)", "ours (MatchRules.DefaultCountdown; the original's length is in the executable)"),
        new(RuleId.RespawnTime, "respawn", "Respawn time", "Respawn", RuleKind.Number, 10, 600, 50, 1, "s", 10, 2, RuleTier.Core, true,
            "5 s (placeholder)", "ours (SimConfig.RespawnTime placeholder); Classic PvP since death screen M3b: the spawn room and a Homer carrier wait the base, times 0.6 with Rapid Deployment, a held Seize point (base + 5 s) times 0.7 (SpawnTimes); --old-spawn-times, Musou Mode and Warfront: Rapid Deployment min(base, 3 s)"),
        new(RuleId.FriendlyFire, "friendly-fire", "Friendly fire", "Respawn", RuleKind.Choice, 0, 2, 0, 1, "", 1, 1, RuleTier.Core, true,
            "off (provisional)", "original host option (friendly_fire_btn; default provisional); Reflect is ours (a variant value, M4: a reflect death counts as a suicide; lead 2026-12-02: one rule, no off + reflect combination)",
            ["off", "on", "reflect"], EffectiveMax: 1),
        new(RuleId.ArmourMax, "armour-max", "Max armour", "Damage and health", RuleKind.Number, 0, 200, 100, 5, "%", 1, 1, RuleTier.Core, true,
            "100% (each class's armour)", "original host option (lead ruling 2026-12-02); the percentage scale and range are ours (scales every class's armour shield, perks included)"),
        new(RuleId.ArmourRegen, "armour-regen", "Armour regeneration", "Damage and health", RuleKind.Toggle, 0, 1, 1, 1, "", 1, 1, RuleTier.Core, true,
            Original + ": on", "original host option (lead ruling 2026-12-02); off: the armour shield never comes back in a life", OffOn),
        new(RuleId.Perks, "perks", "Perks", "Loadout", RuleKind.Toggle, 0, 1, 1, 1, "", 1, 1, RuleTier.Core, true,
            Original + ": on", "original host option (lead ruling 2026-12-02); off: nobody has a perk, the class default perk included", OffOn),
        new(RuleId.Decorators, "decorators", "Player decorator HUD", "HUD", RuleKind.Toggle, 0, 1, 1, 1, "", 1, 1, RuleTier.Core, true,
            Original + ": on", "original host option (owner 2026-12-01); off hides every overhead player decorator: name tags, the aimed name and the Tactical Readout / Signum Link enemy bars (lead 2026-12-02); spectator views unaffected", OffOn),
        new(RuleId.CaptureTime, "capture-time", "Seize capture time", "Seize Ground", RuleKind.Number, 1, 120, 20, 1, "s", 1, 1, RuleTier.Core, true,
            "20 s", "original data (domination captureDuration 20); host option ours (owner 2026-12-01)"),
        new(RuleId.NeutraliseTime, "neutralise-time", "Seize neutralise time", "Seize Ground", RuleKind.Number, 1, 120, 10, 1, "s", 1, 1, RuleTier.Core, true,
            "10 s", "original data (domination decapDuration 10); host option ours (owner 2026-12-01)"),
        new(RuleId.SeizePointSpawnExtra, "point-spawn-extra", "Seize point spawn delay", "Respawn", RuleKind.Number, 0, 300, 50, 1, "s", 10, 2, RuleTier.Core, false,
            "+5 s", "owner's recollection (death screen M3b); wired after claude/death-screen-1201-m3b merges"),
        new(RuleId.ShuffledRotation, "shuffle", "Shuffled rotation", "Rotation", RuleKind.Toggle, 0, 1, 0, 1, "", 1, 1, RuleTier.Core, true,
            "off (fixed order)", "ours (core, beside map and rotation: owner, mockup round 1; host rules M2: a --maps rotation plays each round in a shuffled order, never the same map twice across a round's edge)", OffOn),
        // ---- variants ----
        new(RuleId.SpawnProtection, "spawn-protection", "Spawn protection", "Respawn", RuleKind.Choice, 0, 1, 0, 1, "", 1, 1, RuleTier.Variant, false,
            "off (the original had none)", "ours (owner 2026-12-01: 4 s, ends early on an attack, a faint shimmer)", ["off", "4 s, ends on attack"]),
        new(RuleId.ClassLimit, "class-limit", "Class limit", "Loadout", RuleKind.Choice, 0, 1, 0, 1, "", 1, 1, RuleTier.Variant, false,
            "all classes", "ours (no jump packs: Assault and Raptor cannot be picked)", ["all classes", "no jump packs"]),
        new(RuleId.WeaponLimit, "weapon-limit", "Weapon limit", "Loadout", RuleKind.Choice, 0, 3, 0, 1, "", 1, 1, RuleTier.Variant, false,
            "all weapons", "ours", ["all weapons", "pistols only", "melee only", "heavies only"]),
        new(RuleId.Equipment, "equipment", "Equipment", "Loadout", RuleKind.Toggle, 0, 1, 1, 1, "", 1, 1, RuleTier.Variant, false,
            Original + ": on", "ours", OffOn),
        new(RuleId.DamageScale, "damage", "Damage scale", "Damage and health", RuleKind.Number, 25, 1000, 100, 5, "%", 1, 2, RuleTier.Variant, false,
            "100%", "ours (the Lethal preset: 1000%)"),
        new(RuleId.HealthScale, "health", "Health scale", "Damage and health", RuleKind.Number, 25, 400, 100, 5, "%", 1, 2, RuleTier.Variant, false,
            "100%", "ours"),
        new(RuleId.HealthRegen, "health-regen", "Health regeneration", "Damage and health", RuleKind.Toggle, 0, 1, 1, 1, "", 1, 1, RuleTier.Variant, false,
            Original + ": on", "ours", OffOn),
        new(RuleId.HeadshotScale, "headshot", "Headshot multiplier scale", "Damage and health", RuleKind.Number, 0, 200, 100, 5, "%", 1, 1, RuleTier.Variant, false,
            "100% (each weapon's own)", "ours (0 = no headshot bonus, 200% the most; owner 2026-12-01)"),
        new(RuleId.Gravity, "gravity", "Gravity", "Movement", RuleKind.Number, 25, 200, 100, 5, "%", 1, 1, RuleTier.Variant, false,
            "100%", "ours"),
        new(RuleId.JumpPackFuel, "jump-fuel", "Jump pack fuel", "Movement", RuleKind.Number, 25, 400, 100, 5, "%", 1, 2, RuleTier.Variant, false,
            "100%", "ours"),
        new(RuleId.JumpPackRecharge, "jump-recharge", "Jump pack recharge", "Movement", RuleKind.Number, 25, 400, 100, 5, "%", 1, 2, RuleTier.Variant, false,
            "100%", "ours"),
        new(RuleId.InfiniteAmmo, "infinite-ammo", "Infinite ammo", "Movement", RuleKind.Toggle, 0, 1, 0, 1, "", 1, 1, RuleTier.Variant, false,
            "off", "ours (a bottomless reserve; reloads and heat are kept)", OffOn),
        new(RuleId.Executions, "executions", "Executions", "Pacing", RuleKind.Toggle, 0, 1, 1, 1, "", 1, 1, RuleTier.Variant, false,
            Original + ": on", "ours", OffOn),
    });

    /// <summary>Rules in the catalog (one presence bit each).</summary>
    public static int Count => All.Count;

    /// <summary>The row of a rule.</summary>
    public static RuleEntry Of(RuleId id) => All[(int)id];

    /// <summary>The rule with this key ("respawn"), or null.</summary>
    public static RuleEntry? Find(string key)
    {
        foreach (var e in All) if (string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase)) return e;
        return null;
    }

    /// <summary>The rules this build applies (the others are refused by <see cref="RuleSet.Validate"/> until M4/M5).</summary>
    public static IEnumerable<RuleEntry> Effective => All.Where(e => e.Effective);

    static RuleCatalog()
    {
        // The table is the wire format: catch a mistake at start, not as a mismatch in a match.
        for (int i = 0; i < All.Count; i++)
        {
            var e = All[i];
            if ((int)e.Id != i) throw new InvalidOperationException($"RuleCatalog row {i} is {e.Id}");
            if (e.Bytes is not (1 or 2 or 4)) throw new InvalidOperationException($"RuleCatalog {e.Id}: width {e.Bytes}");
            long cap = e.Bytes == 4 ? int.MaxValue : (1L << (8 * e.Bytes)) - 1;
            if (e.Min < 0 || e.Max > cap || e.Min > e.Max || !e.Accepts(e.Default)) throw new InvalidOperationException($"RuleCatalog {e.Id}: range");
            if (e.Kind == RuleKind.Choice && (e.Choices is null || e.Choices.Count != e.Max + 1)) throw new InvalidOperationException($"RuleCatalog {e.Id}: choices");
        }
    }
}

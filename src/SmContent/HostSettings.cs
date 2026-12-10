using System.Globalization;
using SmSim;

namespace SmContent;

/// <summary>
/// classic-ui-1210 M1 (owner-approved host screens, 2026-12-10, agent-coordination specifications/2026-12-08-classic-online/host-review): the words the GAME SETTINGS and MATCH RULES rows show for a rule
/// value, in the ramp's case (values as written, lower-case units, grouped digits): "1,000 pts", "10 minutes", "No limit", "5 seconds", "Normal" for the class's own armour, "125%", "On", "Off". One formatter
/// for both screens, so the same rule reads the same everywhere. Engine-free (the tests pin it). Ours.
/// </summary>
public static class HostRuleWords
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A rule's value in words.</summary>
    public static string Format(RuleEntry e, int value)
    {
        switch (e.Id)
        {
            case RuleId.ScoreLimit or RuleId.SeizeScoreLimit: return value.ToString("#,0", Inv) + " pts";
            case RuleId.TimeLimit: return value == 0 ? "No limit" : value % 60 == 0 ? Count(value / 60, "minute") : Count(value, "second");
            case RuleId.ArmourMax: return value == e.Default ? "Normal" : value.ToString(Inv) + "%";
            case RuleId.PlayersPerSide: return value.ToString(Inv);
        }
        if (e.Kind == RuleKind.Toggle) return value != 0 ? "On" : "Off";
        if (e.Kind == RuleKind.Choice) { string w = e.Format(value); return w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]; }
        if (e.Unit == "s")
        {
            double seconds = value / (double)e.Scale;
            string n = seconds.ToString("0.##", Inv);
            return n + (seconds == 1.0 ? " second" : " seconds");
        }
        return e.Format(value);
    }

    static string Count(int n, string unit) => n.ToString(Inv) + " " + unit + (n == 1 ? "" : "s");

    /// <summary>"Original", "1 rule changed" or "N rules changed".</summary>
    public static string ChangedText(RuleSet rules)
    {
        int n = rules.Changed.Count();
        return n == 0 ? "Original" : n == 1 ? "1 rule changed" : $"{n} rules changed";
    }

    /// <summary>The mode's name as the rows show it.</summary>
    public static string ModeName(string mode) => mode == ServerLaunch.ModeSeize ? "Seize Ground" : "Annihilation";
}

/// <summary>One row of the host screens: its label and the rule it edits (or one of the two host choices, mode and map).</summary>
public sealed record HostSettingsRow(string Label, RuleId? Rule, string Key);

/// <summary>
/// classic-ui-1210 M1: the rows of the two approved host screens. GAME SETTINGS shows the ten common settings in the approved order (the board: Game Type, Change Map, Respawn Time, Time Limit, Score
/// Limit, Max. Armour, Armour Regeneration, Friendly Fire, Allow Perks, Player Decorators); MATCH RULES shows every rule this build applies (<see cref="RuleCatalog.Effective"/>) in the board's groups:
/// Limits, Armour and Loadout, Capture Timings (Seize Ground only). The score limit row is the mode's own (<see cref="HostSettingsSession.ScoreRule"/>). Ours (labels "Armour", owner 2026-12-10).
/// </summary>
public static class HostSettingsRows
{
    public const string GameTypeKey = "game-type", MapKey = "map";

    /// <summary>GAME SETTINGS (the board's ten rows; the score limit stands for the mode's own).</summary>
    public static readonly IReadOnlyList<HostSettingsRow> GameSettings =
    [
        new("Game Type", null, GameTypeKey), new("Change Map", null, MapKey),
        new("Respawn Time", RuleId.RespawnTime, "respawn"), new("Time Limit", RuleId.TimeLimit, "time-limit"), new("Score Limit", RuleId.ScoreLimit, "score-limit"),
        new("Max. Armour", RuleId.ArmourMax, "armour-max"), new("Armour Regeneration", RuleId.ArmourRegen, "armour-regen"), new("Friendly Fire", RuleId.FriendlyFire, "friendly-fire"),
        new("Allow Perks", RuleId.Perks, "perks"), new("Player Decorators", RuleId.Decorators, "decorators"),
    ];

    /// <summary>MATCH RULES, left column (the board's Limits).</summary>
    public static readonly IReadOnlyList<HostSettingsRow> Limits =
    [
        new("Score Limit", RuleId.ScoreLimit, "score-limit"), new("Time Limit", RuleId.TimeLimit, "time-limit"), new("Players per Side", RuleId.PlayersPerSide, "players-per-side"),
        new("Match Countdown", RuleId.Countdown, "countdown"), new("Respawn Time", RuleId.RespawnTime, "respawn"), new("Friendly Fire", RuleId.FriendlyFire, "friendly-fire"),
        new("Shuffled Rotation", RuleId.ShuffledRotation, "shuffle"),
    ];

    /// <summary>MATCH RULES, right column, first group (Armour and Loadout).</summary>
    public static readonly IReadOnlyList<HostSettingsRow> ArmourAndLoadout =
    [
        new("Max Armour", RuleId.ArmourMax, "armour-max"), new("Armour Regeneration", RuleId.ArmourRegen, "armour-regen"), new("Allow Perks", RuleId.Perks, "perks"),
        new("Player Decorator HUD", RuleId.Decorators, "decorators"),
    ];

    /// <summary>MATCH RULES, right column, second group (Capture Timings: Seize Ground only).</summary>
    public static readonly IReadOnlyList<HostSettingsRow> CaptureTimings =
    [
        new("Capture Time", RuleId.CaptureTime, "capture-time"), new("Neutralise Time", RuleId.NeutraliseTime, "neutralise-time"),
    ];

    /// <summary>Every rule MATCH RULES edits (the score limit counts once: each mode's own row).</summary>
    public static IEnumerable<RuleId> MatchRulesRules => Limits.Concat(ArmourAndLoadout).Concat(CaptureTimings).Select(r => r.Rule!.Value).Append(RuleId.SeizeScoreLimit);
}

/// <summary>
/// classic-ui-1210 M1: the host's pre-launch configuration and the draft the two host screens edit (the approved design's semantics). <see cref="Open"/> copies the committed mode, map and rules into
/// a draft; GAME SETTINGS and MATCH RULES both edit that one draft (MATCH RULES' Back returns to GAME SETTINGS with it intact); <see cref="Accept"/> commits it for the next hosted match once,
/// <see cref="Cancel"/> discards it. A server already running is never changed (the editors are not open then). Engine-free (the tests pin it). Ours.
/// </summary>
public sealed class HostSettingsSession
{
    public string Mode { get; private set; }
    public string Map { get; private set; }
    public RuleSet Rules { get; private set; }

    public string DraftMode { get; private set; }
    public string DraftMap { get; private set; }
    public RuleSet DraftRules { get; private set; }
    public bool IsOpen { get; private set; }

    public HostSettingsSession(string mode, string map, RuleSet rules)
    {
        Mode = DraftMode = mode; Map = DraftMap = map; Rules = DraftRules = rules;
    }

    /// <summary>The score limit rule of a mode (each mode keeps its own value: owner, mockup round 1).</summary>
    public static RuleId ScoreRuleOf(string mode) => mode == ServerLaunch.ModeSeize ? RuleId.SeizeScoreLimit : RuleId.ScoreLimit;

    /// <summary>The draft mode's score limit rule.</summary>
    public RuleId ScoreRule => ScoreRuleOf(DraftMode);

    /// <summary>A row's rule in the draft (the score limit row follows the draft's mode).</summary>
    public RuleId RuleOf(HostSettingsRow row) => row.Rule is RuleId.ScoreLimit or RuleId.SeizeScoreLimit ? ScoreRule : row.Rule!.Value;

    /// <summary>Starts editing: the draft is the committed configuration.</summary>
    public void Open() { DraftMode = Mode; DraftMap = Map; DraftRules = Rules; IsOpen = true; }

    /// <summary>Commits the draft for the next hosted match; returns whether anything changed.</summary>
    public bool Accept()
    {
        bool changed = DraftMode != Mode || DraftMap != Map || !DraftRules.Equals(Rules);
        Mode = DraftMode; Map = DraftMap; Rules = DraftRules; IsOpen = false;
        return changed;
    }

    /// <summary>Discards the draft.</summary>
    public void Cancel() { DraftMode = Mode; DraftMap = Map; DraftRules = Rules; IsOpen = false; }

    public void SetMode(string mode) => DraftMode = mode is ServerLaunch.ModeSeize ? ServerLaunch.ModeSeize : ServerLaunch.ModeAnnihilation;
    public void SetMap(string map) => DraftMap = map;

    /// <summary>Sets one rule of the draft; false with the reason when this build cannot host the value.</summary>
    public bool TrySet(RuleId id, int value, out string refused)
    {
        var next = DraftRules.With(id, value);
        if (!next.Validate(out refused)) return false;
        DraftRules = next;
        return true;
    }

    /// <summary>Replaces the draft's rules (a preset, a share code, Reset All); false with the reason when this build cannot host them.</summary>
    public bool TrySetRules(RuleSet rules, out string refused)
    {
        if (!rules.Validate(out refused)) return false;
        DraftRules = rules;
        return true;
    }

    /// <summary>Changes the committed configuration from outside the editors (the lobby's own mode and map rows, a test aid); the draft follows when it is not open.</summary>
    public void SetCommitted(string? mode = null, string? map = null, RuleSet? rules = null)
    {
        if (mode is not null) Mode = mode;
        if (map is not null) Map = map;
        if (rules is not null) Rules = rules;
        if (!IsOpen) { DraftMode = Mode; DraftMap = Map; DraftRules = Rules; }
    }
}

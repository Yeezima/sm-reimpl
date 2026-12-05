namespace SmSim;

/// <summary>A bot loadout's preferred job in a fireteam pair (bot tactics M1; ours).</summary>
public enum BotPairJob { Either, Cover, Mover }

/// <summary>Which visible enemy a bot shoots first (owner 2026-12-01, profile round parts 2-3, "Targets"; read from M3).</summary>
public enum BotTargetPriority { Nearest, ThreatToCappers }

/// <summary>Where a bot holds when nothing is in sight (owner 2026-12-01, "Idle lines"; read from M2).</summary>
public enum BotIdleLine { Centre, Forward }

/// <summary>
/// One Classic PvP bot loadout's behaviour profile (bot tactics plan addendum, section 4, with the owner's profile round of 2026-12-01, parts 1-3; test script, **ours**, not
/// the original AI). Fireteam milestone M1 reads <see cref="Job"/>, the band, the peek windows, <see cref="Patience"/> and <see cref="HoldWhileTarget"/>; the other fields are the
/// owner's answers kept as data for M2 (flank, melee seek, push join, idle line, bracing, equipment-assisted advances) and M3 (capture weight, target priority). Every number is
/// kind "ours", confidence "estimate" unless the owner gave it (then still "ours": an owner value for a test bot).
/// </summary>
/// <param name="Key">The preset key it belongs to (<see cref="BotPreset.Key"/>), or the role for a role default.</param>
/// <param name="Job">The loadout's own job. Used only when the bot has no buddy (solo: cover overwatches, the others bound alone): what a pair agrees on is derived from the weapons
/// both ends can see (<c>BotFireteam</c> (removed by the bot rollback of 2026-12-06)), never from this private profile.</param>
/// <param name="BandMin">Overwatch range band, near edge (m, flat, from the enemy the bot covers).</param>
/// <param name="BandMax">Overwatch range band, far edge (m).</param>
/// <param name="PeekFire">Seconds of a peek cycle at the fire cell (jittered by <c>BotBound.PeekJitter</c>); the overwatch dwell before a bound.</param>
/// <param name="PeekHide">Seconds of a peek cycle at the hide cell (jittered).</param>
/// <param name="Patience">Seconds the bot waits for its buddy before it goes anyway (the deadlock breaker, <c>BotBound</c>).</param>
/// <param name="HoldWhileTarget">Owner (heavy bolters): "they never move while they have a target in vision and range, or while they are aware of an approaching enemy by sound":
/// no bound (displacement included) then. M1 applies the sight part; the sound part comes with hearing (M2, <c>BotBound.Facts.HeardApproach</c>).</param>
/// <param name="FlankChance">Share of moves that flank (M2).</param>
/// <param name="MeleeSeek">0-1, scales the melee push roll (M2).</param>
/// <param name="ChargeOnOpenings">Owner (Duelist, Berserker): charge only on openings, an enemy reloading, hurt or alone (M2).</param>
/// <param name="CaptureWeight">0-1, the capper queue's preference (M3; close Tacticals first, long-range bots rarely).</param>
/// <param name="PushJoin">0-1, the chance to join a team push window (M2).</param>
/// <param name="Line">Idle line: movers hold the forward line by the enemy half, cover bots the centre (M2).</param>
/// <param name="Target">Target priority (M3): cover bots the threat to cappers first, movers the nearest; everyone prefers a hurt or reloading enemy on a near tie.</param>
/// <param name="ChargedCover">0-1, the chance a cover turn holds charged shots for peekers (Gunner: "SOMETIMES acts as charged-shot cover"; M2).</param>
/// <param name="Brace">Brace while laying down fire in overwatch (heavy bolters; M2).</param>
/// <param name="EquipmentAdvance">Use frag, blind and stims to support its advance or flank while combat is active (Assaults, Grenadier's point denial; M2).</param>
/// <param name="SavePackForPound">Keeps jump pack power for a pound onto the target (Hammerfall; M2).</param>
public sealed record BotProfile(string Key, BotPairJob Job, float BandMin, float BandMax, float PeekFire, float PeekHide, float Patience = BotProfiles.DefaultPatience,
    bool HoldWhileTarget = false, float FlankChance = 0.3f, float MeleeSeek = 0.3f, bool ChargeOnOpenings = false, float CaptureWeight = 0.5f, float PushJoin = 0.7f,
    BotIdleLine Line = BotIdleLine.Centre, BotTargetPriority Target = BotTargetPriority.Nearest, float ChargedCover = 0f, bool Brace = false, bool EquipmentAdvance = false,
    bool SavePackForPound = false);

/// <summary>
/// The behaviour profiles, keyed by the named preset keys of the Classic presets (sniper, gunner, raider, shocktrooper, breacher, marksman, grenadier, duelist, berserker,
/// crusher, axeman, gunslinger, hammerfall, lancer, bombard, suppressor, anchor, tankhunter, outrider). Values: the owner's profile round of 2026-12-01 where it gave one (long
/// range 35-75 m, capture 10-20 %, push 20-40 %; heavy bolters 5-6 s windows and no move with a target; mobile heavies 20-45 m and push 60-70 %; close Tacticals capture 60-70 %
/// and join every push; heavy Assaults flank 60-70 %; Gunslinger 10-25 m), else the planner's starting table (addendum section 4). A bot without a preset, or with a key this
/// table does not know (the old letters a, b, c), uses its role's default (<see cref="RoleDefault"/>).
/// </summary>
public static class BotProfiles
{
    /// <summary>The deadlock breaker (s): plan tunable "Deadlock breaker 6 s"; the same for every profile.</summary>
    public const float DefaultPatience = 6f;

    /// <summary>Role defaults: the plan's overwatch bands (heavy 25-60 m, tactical 15-40 m, assault 10-25 m) and a 3 / 1.5 s peek (2 / 1 s for Assaults).</summary>
    public static readonly BotProfile Heavy = new("heavy", BotPairJob.Cover, 25f, 60f, 3f, 1.5f, CaptureWeight: 0.2f, PushJoin: 0.4f, Target: BotTargetPriority.ThreatToCappers);
    public static readonly BotProfile Tactical = new("tactical", BotPairJob.Either, 15f, 40f, 3f, 1.5f);
    public static readonly BotProfile Assault = new("assault", BotPairJob.Mover, 10f, 25f, 2f, 1f, FlankChance: 0.5f, MeleeSeek: 0.75f, PushJoin: 1f, Line: BotIdleLine.Forward, EquipmentAdvance: true);

    const BotTargetPriority Cappers = BotTargetPriority.ThreatToCappers;
    const BotIdleLine Forward = BotIdleLine.Forward;

    /// <summary>One row per preset.</summary>
    public static readonly IReadOnlyList<BotProfile> Presets =
    [
        // Tactical. Long-range cover (owner part 1): rear of the hold line at 35-75 m, capture 10-20 %, push 20-40 %.
        new("sniper", BotPairJob.Cover, 35f, 75f, 3f, 1.5f, FlankChance: 0.15f, MeleeSeek: 0.2f, CaptureWeight: 0.15f, PushJoin: 0.3f, Target: Cappers),        // stalker bolter + melta (old tactical a)
        new("marksman", BotPairJob.Cover, 35f, 75f, 3.5f, 2f, FlankChance: 0.1f, MeleeSeek: 0.1f, CaptureWeight: 0.1f, PushJoin: 0.2f, Target: Cappers),
        // Gunner (owner parts 2-3): a generalist mover with middle values that sometimes holds charged plasma for peekers.
        new("gunner", BotPairJob.Mover, 15f, 35f, 2.5f, 1.5f, FlankChance: 0.35f, MeleeSeek: 0.3f, CaptureWeight: 0.6f, PushJoin: 0.8f, Line: Forward, ChargedCover: 0.3f),   // plasma gun + bolter (old tactical b)
        // Close Tacticals (owner parts 2-3): front line, capture 60-70 %, forward line, every push; first into the capper slots.
        new("raider", BotPairJob.Mover, 8f, 25f, 2f, 1f, FlankChance: 0.4f, MeleeSeek: 0.5f, CaptureWeight: 0.7f, PushJoin: 1f, Line: Forward),               // storm bolter + melta (old tactical c)
        new("shocktrooper", BotPairJob.Mover, 8f, 25f, 2f, 1f, FlankChance: 0.4f, MeleeSeek: 0.4f, CaptureWeight: 0.7f, PushJoin: 1f, Line: Forward),
        new("breacher", BotPairJob.Mover, 5f, 18f, 1.5f, 1f, FlankChance: 0.5f, MeleeSeek: 0.6f, CaptureWeight: 0.65f, PushJoin: 1f, Line: Forward),         // closes to melta range through cover
        // Grenadier (owner part 1): mid range from cover; grenades to deny points or support assaults.
        new("grenadier", BotPairJob.Cover, 20f, 40f, 2.5f, 2f, FlankChance: 0.15f, MeleeSeek: 0.1f, CaptureWeight: 0.4f, PushJoin: 0.6f, Target: Cappers, EquipmentAdvance: true),
        // Assault. Sword and chainsword (owner parts 2-3): charge only on openings.
        new("duelist", BotPairJob.Mover, 5f, 20f, 1.5f, 1f, FlankChance: 0.5f, MeleeSeek: 0.75f, ChargeOnOpenings: true, CaptureWeight: 0.5f, PushJoin: 1f, Line: Forward, EquipmentAdvance: true),     // power sword (old assault a)
        new("berserker", BotPairJob.Mover, 5f, 20f, 1.5f, 1f, FlankChance: 0.5f, MeleeSeek: 0.8f, ChargeOnOpenings: true, CaptureWeight: 0.5f, PushJoin: 1f, Line: Forward, EquipmentAdvance: true),   // chainsword, plasma pistol (old assault b)
        // Heavy-hitting Assaults (owner parts 2-3): flank and pound on 60-70 % of moves; Hammerfall saves pack power for the pound.
        new("crusher", BotPairJob.Mover, 5f, 18f, 1.5f, 1f, FlankChance: 0.65f, MeleeSeek: 0.9f, CaptureWeight: 0.4f, PushJoin: 1f, Line: Forward, EquipmentAdvance: true),    // thunder hammer (old assault c)
        new("axeman", BotPairJob.Mover, 5f, 18f, 1.5f, 1f, FlankChance: 0.65f, MeleeSeek: 0.85f, CaptureWeight: 0.4f, PushJoin: 1f, Line: Forward, EquipmentAdvance: true),
        new("hammerfall", BotPairJob.Mover, 5f, 18f, 1.5f, 1f, FlankChance: 0.7f, MeleeSeek: 0.9f, CaptureWeight: 0.3f, PushJoin: 1f, Line: Forward, EquipmentAdvance: true, SavePackForPound: true),
        // Gunslinger (owner parts 2-3): a shooting mover at 10-25 m, melee only when close, first Assault onto a point.
        new("gunslinger", BotPairJob.Mover, 10f, 25f, 2f, 1f, FlankChance: 0.4f, MeleeSeek: 0.4f, CaptureWeight: 0.7f, PushJoin: 0.9f, Line: Forward, EquipmentAdvance: true),
        // Heavy. Long-range cover (owner part 1).
        new("lancer", BotPairJob.Cover, 35f, 75f, 4f, 2f, FlankChance: 0f, MeleeSeek: 0.05f, CaptureWeight: 0.1f, PushJoin: 0.2f, Target: Cappers),           // lascannon (old heavy a)
        new("tankhunter", BotPairJob.Cover, 35f, 75f, 4f, 2.5f, FlankChance: 0f, MeleeSeek: 0.05f, CaptureWeight: 0.1f, PushJoin: 0.2f, Target: Cappers),
        // Mobile heavies (owner part 1): advance with the team at mid range, 20-45 m behind the movers, push 60-70 %.
        new("bombard", BotPairJob.Cover, 20f, 45f, 3f, 2f, FlankChance: 0.1f, MeleeSeek: 0.1f, CaptureWeight: 0.3f, PushJoin: 0.65f, Target: Cappers),        // plasma cannon (old heavy b; the mover among heavies by its weapon)
        new("outrider", BotPairJob.Cover, 20f, 45f, 3f, 1.5f, FlankChance: 0.15f, MeleeSeek: 0.1f, CaptureWeight: 0.3f, PushJoin: 0.65f, Target: Cappers),    // autocannon (Extended only)
        // Heavy bolters (owner part 1): brace and fire 5-6 s windows from one cover spot; never move with a target in vision and range.
        new("suppressor", BotPairJob.Cover, 25f, 50f, 5f, 1.5f, HoldWhileTarget: true, FlankChance: 0f, MeleeSeek: 0.05f, CaptureWeight: 0.2f, PushJoin: 0.4f, Target: Cappers, Brace: true),
        new("anchor", BotPairJob.Cover, 25f, 50f, 6f, 1.5f, HoldWhileTarget: true, FlankChance: 0f, MeleeSeek: 0.05f, CaptureWeight: 0.2f, PushJoin: 0.3f, Target: Cappers, Brace: true),   // braced gunner
    ];

    static readonly Dictionary<string, BotProfile> ByKey = Presets.ToDictionary(p => p.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>The profile of a role (<see cref="ClassLoadout.Role"/>: heavy, tactical, assault); tactical for any other.</summary>
    public static BotProfile RoleDefault(string? role) => role switch { "heavy" => Heavy, "assault" => Assault, _ => Tactical };

    /// <summary>The profile of preset <paramref name="key"/>, else the role default (no preset, or a key not in the table).</summary>
    public static BotProfile For(string? key, string? role) => key is { Length: > 0 } && ByKey.TryGetValue(key, out var p) ? p : RoleDefault(role);

    /// <summary>Whether <paramref name="key"/> has a row of its own.</summary>
    public static bool Known(string? key) => key is { Length: > 0 } && ByKey.ContainsKey(key);
}

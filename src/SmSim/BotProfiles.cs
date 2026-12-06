namespace SmSim;

/// <summary>Where a bot holds when nothing is in sight (owner 2026-12-01, "Idle lines"): movers by the enemy half, cover loadouts in the centre.</summary>
public enum BotIdleLine { Centre, Forward }

/// <summary>
/// One Classic PvP bot loadout's behaviour profile (owner's profile round of 2026-12-01, parts 1-3; re-homed into the normal brain by the bot rollback, milestone R2, with only the
/// items the owner approved on 2026-12-06, agent-coordination <c>decisions/2026-12-06-bot-rollback.md</c> "Profiles: Approved"; test script, **ours**, not the original AI). Target
/// choice is not approved: every bot keeps shooting the nearest enemy. The pair-only fields of the removed fireteam layer (job, patience, peek windows) are gone; the heavy bolters'
/// peek window lives on as their burst (<see cref="BurstFire"/>, <see cref="BurstRest"/>) under the brace item. Every number is kind "ours", confidence "estimate".
/// </summary>
/// <param name="Key">The preset key it belongs to (<see cref="BotPreset.Key"/>), or the role for a role default.</param>
/// <param name="BandMin">Range band, near edge (m, flat): a bot without a melee combo backs off from a nearer enemy while it fights.</param>
/// <param name="BandMax">Range band, far edge (m, flat): beyond it the bot advances on the enemy while firing.</param>
/// <param name="FlankChance">Share of lives on which the bot is a flanker (outer routes and outer via points).</param>
/// <param name="MeleeSeek">0-1, the chance of each melee push roll (melee eagerness; replaces the role's push chance).</param>
/// <param name="ChargeOnOpenings">Owner (Duelist, Berserker): charge only on openings, an enemy reloading, hurt or alone.</param>
/// <param name="CaptureWeight">0-1, the order in which a side's bots take the capper slots of a Seize Ground point (capture eagerness).</param>
/// <param name="PushJoin">0-1, the chance to join a team push window (Annihilation).</param>
/// <param name="Line">Idle line: movers hold the forward line by the enemy half, cover bots the centre.</param>
/// <param name="HoldWhileTarget">Owner (heavy bolters): "they never move while they have a target in vision and range, or while they are aware of an approaching enemy by sound".</param>
/// <param name="Brace">Braces (the heavy bolter's stance) while it holds on a target.</param>
/// <param name="BurstFire">Seconds of a braced burst (the old peek window mapped onto "fire long 5-6 s windows"); 0: no bursts.</param>
/// <param name="BurstRest">Seconds between bursts.</param>
/// <param name="ChargedCover">0-1, the chance that the first shot at a newly seen enemy is a charged one (Gunner: "SOMETIMES acts as charged-shot cover").</param>
/// <param name="EquipmentAdvance">Uses its equipment (frag, blind, stims) on advances, pushes and on the way to a point (Assaults, Grenadier's point denial).</param>
/// <param name="SavePackForPound">Keeps jump pack power for a pound onto the target: dashes but no hops on an approach (Hammerfall).</param>
/// <param name="SupplyRun">0-1, the chance that the bot, low on ammunition or out of its equipment and not fighting, detours to a given nearby death drop (supply runs, <see cref="BotSupplyRules"/>; drawn per bot and drop).</param>
public sealed record BotProfile(string Key, float BandMin, float BandMax, float FlankChance = 0.3f, float MeleeSeek = 0.3f, bool ChargeOnOpenings = false, float CaptureWeight = 0.5f,
    float PushJoin = 0.7f, BotIdleLine Line = BotIdleLine.Centre, bool HoldWhileTarget = false, bool Brace = false, float BurstFire = 0f, float BurstRest = 0f, float ChargedCover = 0f,
    bool EquipmentAdvance = false, bool SavePackForPound = false, float SupplyRun = 0.6f);

/// <summary>
/// The behaviour profiles, keyed by the Classic presets' keys (sniper, gunner, raider, shocktrooper, breacher, marksman, grenadier, duelist, berserker, crusher, axeman, gunslinger,
/// hammerfall, lancer, bombard, suppressor, anchor, tankhunter, outrider). Values: the owner's profile round of 2026-12-01 where it gave one (long range 35-75 m, capture 10-20 %,
/// push 20-40 %; heavy bolters 5-6 s windows and no move with a target; mobile heavies 20-45 m and push 60-70 %; close Tacticals capture 60-70 % and join every push; heavy Assaults
/// flank 60-70 %; Gunslinger 10-25 m), else the planner's starting table. A bot without a preset, or with a key this table does not know, uses its role's default.
/// </summary>
public static class BotProfiles
{
    /// <summary>Role defaults: the plan's bands (heavy 25-60 m, tactical 15-40 m, assault 10-25 m).</summary>
    public static readonly BotProfile Heavy = new("heavy", 25f, 60f, FlankChance: 0f, MeleeSeek: 0.15f, CaptureWeight: 0.2f, PushJoin: 0.4f, SupplyRun: 0.85f);
    public static readonly BotProfile Tactical = new("tactical", 15f, 40f, MeleeSeek: 0.35f);
    public static readonly BotProfile Assault = new("assault", 10f, 25f, FlankChance: 0.5f, MeleeSeek: 0.75f, PushJoin: 1f, Line: BotIdleLine.Forward, EquipmentAdvance: true, SupplyRun: 0.4f);

    const BotIdleLine Forward = BotIdleLine.Forward;

    /// <summary>One row per preset.</summary>
    public static readonly IReadOnlyList<BotProfile> Presets =
    [
        // Tactical. Long-range cover (owner part 1): rear of the hold line at 35-75 m, capture 10-20 %, push 20-40 %.
        new("sniper", 35f, 75f, FlankChance: 0.15f, MeleeSeek: 0.2f, CaptureWeight: 0.15f, PushJoin: 0.3f, SupplyRun: 0.7f),
        new("marksman", 35f, 75f, FlankChance: 0.1f, MeleeSeek: 0.1f, CaptureWeight: 0.1f, PushJoin: 0.2f, SupplyRun: 0.7f),
        // Gunner (owner parts 2-3): a generalist mover with middle values that sometimes holds charged plasma for peekers.
        new("gunner", 15f, 35f, FlankChance: 0.35f, MeleeSeek: 0.3f, CaptureWeight: 0.6f, PushJoin: 0.8f, Line: Forward, ChargedCover: 0.3f),
        // Close Tacticals (owner parts 2-3): front line, capture 60-70 %, forward line, every push; first into the capper slots.
        new("raider", 8f, 25f, FlankChance: 0.4f, MeleeSeek: 0.5f, CaptureWeight: 0.7f, PushJoin: 1f, Line: Forward),
        new("shocktrooper", 8f, 25f, FlankChance: 0.4f, MeleeSeek: 0.4f, CaptureWeight: 0.7f, PushJoin: 1f, Line: Forward),
        new("breacher", 5f, 18f, FlankChance: 0.5f, MeleeSeek: 0.6f, CaptureWeight: 0.65f, PushJoin: 1f, Line: Forward),         // closes to melta range through cover
        // Grenadier (owner part 1): mid range from cover; grenades to deny points or support assaults.
        new("grenadier", 20f, 40f, FlankChance: 0.15f, MeleeSeek: 0.1f, CaptureWeight: 0.4f, PushJoin: 0.6f, EquipmentAdvance: true, SupplyRun: 0.8f),
        // Assault. Sword and chainsword (owner parts 2-3): charge only on openings.
        new("duelist", 5f, 20f, FlankChance: 0.5f, MeleeSeek: 0.75f, ChargeOnOpenings: true, CaptureWeight: 0.5f, PushJoin: 1f, Line: Forward, EquipmentAdvance: true, SupplyRun: 0.4f),
        new("berserker", 5f, 20f, FlankChance: 0.5f, MeleeSeek: 0.8f, ChargeOnOpenings: true, CaptureWeight: 0.5f, PushJoin: 1f, Line: Forward, EquipmentAdvance: true, SupplyRun: 0.4f),
        // Heavy-hitting Assaults (owner parts 2-3): flank and pound on 60-70 % of moves; Hammerfall saves pack power for the pound.
        new("crusher", 5f, 18f, FlankChance: 0.65f, MeleeSeek: 0.9f, CaptureWeight: 0.4f, PushJoin: 1f, Line: Forward, EquipmentAdvance: true, SupplyRun: 0.4f),
        new("axeman", 5f, 18f, FlankChance: 0.65f, MeleeSeek: 0.85f, CaptureWeight: 0.4f, PushJoin: 1f, Line: Forward, EquipmentAdvance: true, SupplyRun: 0.4f),
        new("hammerfall", 5f, 18f, FlankChance: 0.7f, MeleeSeek: 0.9f, CaptureWeight: 0.3f, PushJoin: 1f, Line: Forward, EquipmentAdvance: true, SavePackForPound: true, SupplyRun: 0.4f),
        // Gunslinger (owner parts 2-3): a shooting mover at 10-25 m, melee only when close, first Assault onto a point.
        new("gunslinger", 10f, 25f, FlankChance: 0.4f, MeleeSeek: 0.4f, CaptureWeight: 0.7f, PushJoin: 0.9f, Line: Forward, EquipmentAdvance: true, SupplyRun: 0.6f),
        // Heavy. Long-range cover (owner part 1).
        new("lancer", 35f, 75f, FlankChance: 0f, MeleeSeek: 0.05f, CaptureWeight: 0.1f, PushJoin: 0.2f, SupplyRun: 0.85f),
        new("tankhunter", 35f, 75f, FlankChance: 0f, MeleeSeek: 0.05f, CaptureWeight: 0.1f, PushJoin: 0.2f, SupplyRun: 0.85f),
        // Mobile heavies (owner part 1): advance with the team at mid range, 20-45 m behind the movers, push 60-70 %.
        new("bombard", 20f, 45f, FlankChance: 0.1f, MeleeSeek: 0.1f, CaptureWeight: 0.3f, PushJoin: 0.65f, SupplyRun: 0.85f),
        new("outrider", 20f, 45f, FlankChance: 0.15f, MeleeSeek: 0.1f, CaptureWeight: 0.3f, PushJoin: 0.65f, SupplyRun: 0.85f),    // autocannon (Extended only)
        // Heavy bolters (owner part 1): brace and fire 5-6 s windows from one spot; never move with a target in vision and range.
        new("suppressor", 25f, 50f, FlankChance: 0f, MeleeSeek: 0.05f, CaptureWeight: 0.2f, PushJoin: 0.4f, HoldWhileTarget: true, Brace: true, BurstFire: 5f, BurstRest: 1.5f, SupplyRun: 0.9f),
        new("anchor", 25f, 50f, FlankChance: 0f, MeleeSeek: 0.05f, CaptureWeight: 0.2f, PushJoin: 0.3f, HoldWhileTarget: true, Brace: true, BurstFire: 6f, BurstRest: 1.5f, SupplyRun: 0.9f),
    ];

    static readonly Dictionary<string, BotProfile> ByKey = Presets.ToDictionary(p => p.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>The profile of a role (<see cref="ClassLoadout.Role"/>: heavy, tactical, assault); tactical for any other.</summary>
    public static BotProfile RoleDefault(string? role) => role switch { "heavy" => Heavy, "assault" => Assault, _ => Tactical };

    /// <summary>The profile of preset <paramref name="key"/>, else the role default (no preset, or a key not in the table).</summary>
    public static BotProfile For(string? key, string? role) => key is { Length: > 0 } && ByKey.TryGetValue(key, out var p) ? p : RoleDefault(role);

    /// <summary>Whether <paramref name="key"/> has a row of its own.</summary>
    public static bool Known(string? key) => key is { Length: > 0 } && ByKey.ContainsKey(key);

    /// <summary>
    /// The preset key behind a bot's player name (names = loadouts, the Classic bot overhaul M0: "Breacher", "Breacher II", the Chaos twins "Scorcher", ...), or null for any other
    /// name (a human). Lets a bot read its teammates' profiles from the scoreboard without a new wire field.
    /// </summary>
    public static string? KeyFromName(SimConfig c, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string n = name.Trim();
        int space = n.LastIndexOf(' ');
        if (space > 0 && n[(space + 1)..].All(ch => ch is 'I' or 'V' or 'X')) n = n[..space];
        foreach (var p in BotLoadouts.ClassicAll(c))
            if (string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase) || string.Equals(p.ChaosName, n, StringComparison.OrdinalIgnoreCase)) return p.Key;
        return null;
    }
}

/// <summary>
/// The engine-free rules of the re-homed profile items (bot rollback R2; test script, **ours**, every value an estimate unless the owner gave it; spec/behavior.md "Classic PvP bots:
/// re-homed behaviour profiles").
/// </summary>
public static class BotProfileRules
{
    /// <summary>Charge on openings: the target's teammates farther than this (m, flat) leave it "alone".</summary>
    public const float AloneRadius = 10f;

    /// <summary>Owner (Duelist, Berserker): an opening is an enemy reloading (its weapon down, as the slim snapshot shows it), hurt (its health damaged) or alone.</summary>
    public static bool Opening(bool weaponDown, bool hurt, bool alone) => weaponDown || hurt || alone;

    /// <summary>Bold pushes (owner 2026-12-06): about 1 in 4 pushes at skill step 1, rising evenly to about 1 in 2 at step 5.</summary>
    public static double BoldChance(int step) => 0.25 + (BotSkillSteps.Clamp(step) - BotSkillSteps.Min) * 0.0625;

    /// <summary>Heavies move up: metres the nearest friendly mover may be ahead (nearer the enemy) and seconds with nothing in sight before a heavy leaves its hold (owner part 1, "about 35 m", "about 6 s").</summary>
    public const float MoverAhead = 35f;
    public const double HeavyQuiet = 6;

    /// <summary>Whether a holding heavy moves up: the nearest friendly mover is <see cref="MoverAhead"/> m or more ahead of it, or nothing was in sight for <see cref="HeavyQuiet"/> s.</summary>
    public static bool HeavyMovesUp(float moverAhead, double quietFor) => moverAhead >= MoverAhead || quietFor >= HeavyQuiet;

    /// <summary>Overwhelmed (owner part 3): seen enemies within this range (m), friendlies within this range of the bot (m), and the margin (enemies minus friendlies).</summary>
    public const float OverwhelmEnemyRange = 25f, OverwhelmFriendRange = 15f;
    public const int OverwhelmMargin = 2;
    /// <summary>Seconds after an overwhelmed retreat before the next can start (ours).</summary>
    public const double OverwhelmCooldown = 12;

    /// <summary>Whether the bot is overwhelmed: it sees <see cref="OverwhelmMargin"/> or more enemies than there are friendlies near it.</summary>
    public static bool Overwhelmed(int enemiesSeen, int friendsNear) => enemiesSeen - friendsNear >= OverwhelmMargin;

    /// <summary>Overwhelmed from two directions (R2c, lead ruling): seconds after the bot last lost health or armour, and the degrees two seen enemies must stand apart round it.</summary>
    public const double CrossfireHurtWindow = 1.5;
    public const float CrossfireAngle = 60f;

    /// <summary>Whether two of the <paramref name="bearings"/> (radians, the seen enemies round the bot) are more than <see cref="CrossfireAngle"/> degrees apart.</summary>
    public static bool Crossfire(IReadOnlyList<float> bearings)
    {
        float limit = CrossfireAngle * MathF.PI / 180f;
        for (int i = 0; i < bearings.Count; i++)
            for (int j = i + 1; j < bearings.Count; j++)
            {
                float d = MathF.Abs(MathF.IEEERemainder(bearings[i] - bearings[j], 2f * MathF.PI));
                if (d > limit) return true;
            }
        return false;
    }

    /// <summary>Hearing (owner part 3, "a bit lower than moderate"): the moderate ranges (m) of gunfire, footsteps and sprint, and a jump pack.</summary>
    public const float GunfireRange = 40f, FootstepRange = 15f, JumpPackRange = 30f;
    /// <summary>Hearing at step 1 is this share of the moderate ranges (owner: about 75 %); the step factor (<see cref="BotSkillSteps.Sound"/>) scales on top, so step 5 is about 1.1 times moderate.</summary>
    public const float HearingStepOne = 0.75f;
    /// <summary>Moderate flank reaction (s, the middle of 0.6-1.2 s); step 1 takes 1.25 times it (owner), shortened by <see cref="BotSkillSteps.Flank"/> per step.</summary>
    public const double HearingReaction = 0.9;
    /// <summary>Flat speed (m/s) above which an enemy's steps are heard (sprint and fast moves; ours).</summary>
    public const float FootstepSpeed = 4f;

    /// <summary>The range (m) at which a bot of <paramref name="step"/> hears an enemy that is firing (aiming), jumping or moving fast; 0 for a quiet one.</summary>
    public static float HearRange(int step, bool firing, bool jumping, float speed)
    {
        float r = MathF.Max(firing ? GunfireRange : 0f, MathF.Max(jumping ? JumpPackRange : 0f, speed >= FootstepSpeed ? FootstepRange : 0f));
        return r * HearingStepOne * BotSkillSteps.Sound(step);
    }

    /// <summary>Seconds before a bot of <paramref name="step"/> reacts to what it hears.</summary>
    public static double HearDelay(int step) => HearingReaction * 1.25 * BotSkillSteps.Flank(step);

    /// <summary>Team push windows (Annihilation): one every <see cref="TeamPushEvery"/> s of match time, lasting <see cref="TeamPushLength"/> s, the sides half a period apart (ours).</summary>
    public const double TeamPushEvery = 60, TeamPushLength = 15;

    /// <summary>The team push window at match time <paramref name="seconds"/> for the Chaos side (<paramref name="chaos"/>) or the other, or -1 outside a window.</summary>
    public static long TeamPushWindow(double seconds, bool chaos)
    {
        double t = seconds - (chaos ? TeamPushEvery / 2 : 0);
        if (t < 0) return -1;
        long k = (long)(t / TeamPushEvery);
        return t - k * TeamPushEvery < TeamPushLength ? k : -1;
    }

    /// <summary>Whether bot <paramref name="seed"/> joins window <paramref name="window"/> with join chance <paramref name="join"/> (deterministic).</summary>
    public static bool JoinsPush(int seed, long window, float join) => window >= 0 && new Random(unchecked(seed * 92821 + (int)window * 31337 + 7)).NextDouble() < join;

    /// <summary>Gunner's charged-shot cover: whether the first shot at enemy sighting <paramref name="sighting"/> is charged (deterministic).</summary>
    public static bool ChargedFirstShot(int seed, int sighting, float chance) => chance > 0f && new Random(unchecked(seed * 7349 + sighting * 101 + 3)).NextDouble() < chance;

    /// <summary>Forward idle line: metres a mover's centre hold moves toward the enemy's side (ours).</summary>
    public const float ForwardLine = 12f;
}

/// <summary>
/// Supply runs (approved profile item, bot rollback R2c, 2026-12-06; test script, **ours**, every value an estimate): Classic PvP deaths drop ammunition and equipment pickups
/// (<see cref="Pickups"/>; the install's <c>pickup_mp_drop_ammo</c> / <c>pickup_mp_drop_grenades</c>, interact radius 4 m, 25 s lifetime). A bot that is low on ammunition for a
/// carried weapon (the pickup refills it and it holds less than <see cref="LowShare"/> of a full reserve, or of a full clip for a weapon without a reserve) or out of its equipment
/// (none left and the pickup refills it), and has not fought for <see cref="Quiet"/> s, walks to a live drop within <see cref="Range"/> m that it can reach before the drop's
/// lifetime ends (<see cref="InTime"/>), when its profile's <see cref="BotProfile.SupplyRun"/> draw for that drop says so, and presses interact in reach. spec/behavior.md
/// "Classic PvP bots: supply runs".
/// </summary>
public static class BotSupplyRules
{
    /// <summary>Metres (flat) within which a drop counts as nearby.</summary>
    public const float Range = 25f;
    /// <summary>Metres of height between the bot's feet and the drop beyond which it is not taken (another floor).</summary>
    public const float MaxRise = 4f;
    /// <summary>Path length over straight distance assumed for the walk (the path is not built before the choice).</summary>
    public const float Detour = 1.4f;
    /// <summary>Seconds to spare before the drop's lifetime ends for the bot to set out.</summary>
    public const float Margin = 3f;
    /// <summary>Seconds without a fight before a run starts (not in a fight).</summary>
    public const double Quiet = 1.5;
    /// <summary>Share of a full reserve (or clip) under which a weapon is low.</summary>
    public const float LowShare = 0.5f;

    /// <summary>Whether collecting a pickup of <paramref name="type"/> would refill something the bot is short of: a low carried weapon it refills, or its empty equipment.</summary>
    public static bool Useful(SimConfig c, PlayerState s, PickupType type)
    {
        if (!s.Alive) return false;
        foreach (var slot in new[] { WeaponSlot.Ranged, WeaponSlot.Pistol, WeaponSlot.Second })
        {
            if (Loadouts.Weapon(c, s, slot) is not { } w || type.WeaponAmount(Loadouts.WeaponIndex(c, s, slot)) <= 0) continue;
            bool inHand = s.Slot == slot, isOther = !inHand && Loadouts.Other(s.Slot) == slot;
            int clip = inHand ? s.Clip : isOther ? s.OtherClip : s.ThirdClip, reserve = inHand ? s.Reserve : isOther ? s.OtherReserve : s.ThirdReserve;
            int have = w.ReserveSize > 0 ? reserve : clip, full = w.ReserveSize > 0 ? w.ReserveSize : w.ClipSize;
            if (full > 0 && have < full * LowShare) return true;
        }
        return Loadouts.Equipment(c, s) is not null && s.Grenades <= 0 && type.ThrownAmount(Loadouts.EquipmentIndex(c, s)) > 0;
    }

    /// <summary>
    /// Whether a walk of <paramref name="distance"/> m (straight) at <paramref name="speed"/> m/s reaches a drop of <paramref name="lifetime"/> s that has lain
    /// <paramref name="age"/> s (as far as the bot knows: since it first saw it) before it goes, with <see cref="Margin"/> s to spare.
    /// </summary>
    public static bool InTime(float distance, float speed, double age, float lifetime) =>
        speed > 0f && float.IsFinite(lifetime) && distance * Detour / speed + Margin <= lifetime - age;

    /// <summary>Whether bot <paramref name="seed"/> takes drop <paramref name="pickupId"/> with chance <paramref name="weight"/> (deterministic per bot and drop).</summary>
    public static bool Takes(int seed, int pickupId, float weight) => weight > 0f && (weight >= 1f || new Random(unchecked(seed * 15485863 + pickupId * 7919 + 11)).NextDouble() < weight);
}

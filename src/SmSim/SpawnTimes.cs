namespace SmSim;

public sealed partial record SimConfig
{
    /// <summary>
    /// Death screen M3b (owner rounds 5 and 6, 2026-12-01; <see cref="SpawnTimes"/>): Classic PvP's spawn-list timers. A control point waits (base + <see cref="TuneScoringConstants.PointExtraSeconds"/>), Rapid Deployment
    /// scales the home time by 0.6 and the point time by 0.7 (tuning-panel M3d: the three values are config, <see cref="SimConfig.Tunables"/>), and each death starts with the spawn room picked. False (restore switch <c>--old-spawn-times</c> on the server and every client; config hash): every
    /// choice waits the normal time, Rapid Deployment is min(base, 3 s) and a choice stands until changed (protocol 58's rule). Hashed when on outside Musou Mode (the Classic profiles' hashes moved with it; Musou and Warfront unchanged).
    /// </summary>
    public bool ClassicSpawnTimes { get; init; } = true;
}

/// <summary>
/// Death screen M3b (owner rounds 5 and 6 of 2026-12-01, decision <c>2026-12-01-death-screen</c>; the Rapid Deployment rule changed by the owner the same day): the spawn-list timers in Classic PvP,
/// Faithful and Extended alike. The owner's knowledge of the original: the top timer is the home spawn's, the lower ones a location's; Teleport Homer carriers add rows; the home spawn and a carrier wait the
/// normal respawn time, a point 5 seconds longer. The owner's later rule (2026-12-01, superseding "rapid deploy subtracts the same amount of seconds"): Rapid Deployment scales the timers, the home and Homer
/// time by <see cref="TuneScoringConstants.RapidHomeFactor"/> and the point time by <see cref="TuneScoringConstants.RapidPointFactor"/>.
/// <list type="bullet">
/// <item>Home (the spawn room) and a Teleport Homer carrier: <see cref="HomeTime"/> = base (<see cref="SimConfig.RespawnTime"/>, 5 s), times 0.6 with Rapid Deployment (3 s).</item>
/// <item>A held control point: <see cref="PointTime"/> = (base + <see cref="TuneScoringConstants.PointExtraSeconds"/>), times 0.7 with Rapid Deployment: 10 s, 7 s with the perk; never instant. When the home time runs out with a
/// valid point picked, the world holds the player dead for the difference (<see cref="PointExtra(SimConfig, float, bool)"/>: 5 s, 4 s with the perk; counted in ticks) and then spawns it there.</item>
/// <item>A pick that stops being valid (the point lost, the carrier dead) spawns in the spawn room on the spawn room's own time: at once when that time is already out.</item>
/// <item>Each death starts with the spawn room picked (this replaces "the choice stands until changed").</item>
/// </list>
/// The point extra and the two factors are config since tuning-panel M3d (<see cref="SimConfig.Tunables"/>, <see cref="TuneScoringConstants"/>; the defaults below, the developer tuning panel edits
/// them); a later host-rules milestone makes the base times configurable. Only Classic PvP (no Musou bit); Musou Mode and Warfront keep
/// <see cref="Loadouts.RespawnTime"/>'s old rule. <c>--old-spawn-times</c> (<see cref="SimConfig.ClassicSpawnTimes"/> false) restores the protocol 58 rules: every place on the respawn time, Rapid Deployment
/// min(base, 3 s), a standing choice. The developer tools' instant respawn skips the hold. Kind: the owner's knowledge of the original (the +5 s) and the owner's rule (the factors).
/// </summary>
public static class SpawnTimes
{
    /// <summary>
    /// The default of a control point's extra wait over the base respawn time, seconds (the owner's knowledge of the original: "spawning at a point takes 5 seconds longer"). Readers use
    /// <see cref="TuneScoringConstants.PointExtraSeconds"/> (tuning-panel M3d); this is its default and the hash's bytes at the default.
    /// </summary>
    public const float DefaultPointExtraSeconds = 5f;
    /// <summary>The default of Rapid Deployment's factor on the home and Teleport Homer time (owner 2026-12-01: 5 s to 3 s); readers use <see cref="TuneScoringConstants.RapidHomeFactor"/>.</summary>
    public const float DefaultRapidHomeFactor = 0.6f;
    /// <summary>The default of Rapid Deployment's factor on a control point's time (owner 2026-12-01: 10 s to 7 s); readers use <see cref="TuneScoringConstants.RapidPointFactor"/>.</summary>
    public const float DefaultRapidPointFactor = 0.7f;

    /// <summary>
    /// Whether the rule is on in this config: switched on and no Musou bit. A config test only: it does not look at the match's rules, so it is also true for a free-for-all or a world without rules. Every
    /// world use pairs it with <see cref="World.ClassicPvp"/> (a team match: Classic PvP); the client's uses act only where the respawn choice exists (classic PvP's spawn options).
    /// </summary>
    public static bool Active(SimConfig c) => c.ClassicSpawnTimes && (c.Extras & ContentExtras.Musou) == 0;

    /// <summary>The home and Teleport Homer wait for a base respawn time under this config's factor, seconds.</summary>
    public static float HomeTime(SimConfig c, float baseSeconds, bool rapid) => rapid ? baseSeconds * c.Tunables.Scoring.RapidHomeFactor : baseSeconds;

    /// <summary>A held control point's wait for a base respawn time under this config's extra and factor, seconds: (base + 5) times 0.7 with Rapid Deployment at the defaults.</summary>
    public static float PointTime(SimConfig c, float baseSeconds, bool rapid) =>
        (baseSeconds + c.Tunables.Scoring.PointExtraSeconds) * (rapid ? c.Tunables.Scoring.RapidPointFactor : 1f);

    /// <summary>A point's wait past the home time, seconds (never negative): 5 s, 4 s with Rapid Deployment at the default base and values.</summary>
    public static float PointExtra(SimConfig c, float baseSeconds, bool rapid) => MathF.Max(0f, PointTime(c, baseSeconds, rapid) - HomeTime(c, baseSeconds, rapid));

    /// <summary>The point extra for a dead player (its perks at the death) under this config: 0 with the rule off.</summary>
    public static float PointExtra(SimConfig c, PlayerState s) => Active(c) ? PointExtra(c, c.RespawnTime, Loadouts.HasPerk(c, s, Loadouts.RapidDeploymentPerk)) : 0f;

    /// <summary>The point extra in whole ticks (150 at 30 Hz without the perk, 120 with it, at the default base).</summary>
    public static int PointExtraTicks(SimConfig c, PlayerState s) => (int)MathF.Round(PointExtra(c, s) * c.TickRate);

    /// <summary>
    /// The time left until a held control point may be spawned at, seconds, from the own record's respawn time left (the home time's), the point extra (<see cref="PointExtra(SimConfig, PlayerState)"/>; 0 with the
    /// rule off) and the seconds dead since the home time ran out (<paramref name="overtime"/>).
    /// </summary>
    public static float PointLeft(float respawnLeft, float extra, float overtime)
    {
        float home = MathF.Max(0f, respawnLeft);
        return home > 0f ? home + extra : MathF.Max(0f, extra - MathF.Max(0f, overtime));
    }
}

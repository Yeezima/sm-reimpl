namespace SmSim;

public sealed partial record SimConfig
{
    /// <summary>
    /// Death screen M3b (owner rounds 5 and 6, 2026-12-01; <see cref="SpawnTimes"/>): Classic PvP's spawn-list timers. A control point spawns <see cref="SpawnTimes.PointExtraSeconds"/> after the normal respawn
    /// time (Rapid Deployment's shorter time included), and each death starts with the spawn room picked. False (restore switch <c>--old-spawn-times</c> on the server and every client; config hash): every
    /// choice waits the normal time and a choice stands until changed (protocol 58's rule). Hashed when on outside Musou Mode (the Classic profiles' hashes moved with it; Musou and Warfront unchanged).
    /// </summary>
    public bool ClassicSpawnTimes { get; init; } = true;
}

/// <summary>
/// Death screen M3b (owner rounds 5 and 6 of 2026-12-01, decision <c>2026-12-01-death-screen</c>): the original's spawn-list timers in Classic PvP, Faithful and Extended alike. The owner's knowledge of the
/// original (verbatim): "the top numbe ris the time to spawn at the home spawn point. the lower numbers are time until spawning at that location is available. teleport homers add additional rows if another
/// ally player has the perk equipped. the timer for spawning at the home spawn point or a teleport homer is the normal respawn time, spawning at a point takes 5 seconds longer. spawning with rapid deploy
/// subtracts the same amount of seconds from both home point spawns and capture point spawns."
/// <list type="bullet">
/// <item>The spawn room and a Teleport Homer carrier wait the normal respawn time (<see cref="Loadouts.RespawnTime"/>: 5 s, 3 s with Rapid Deployment).</item>
/// <item>A held control point waits that time plus <see cref="PointExtraSeconds"/> (10 s, 8 s with Rapid Deployment): when the respawn time runs out with a valid point picked, the world holds the player
/// dead for <see cref="PointExtraSeconds"/> more (counted in ticks) and then spawns it there.</item>
/// <item>A pick that stops being valid (the point lost, the carrier dead) spawns in the spawn room on the spawn room's own time: at once when that time is already out (never later than the spawn room
/// would have been).</item>
/// <item>Each death starts with the spawn room picked: the world forgets the choice on the first tick it sees the player dead, and the client resets its pick (this replaces "the choice stands until
/// changed").</item>
/// </list>
/// Only Classic PvP (<see cref="World.ClassicPvp"/>: no Musou bit); Musou Mode and Warfront unchanged. The developer tools' instant respawn skips the hold. Kind: the owner's knowledge of the original.
/// </summary>
public static class SpawnTimes
{
    /// <summary>The extra wait of a control point over the normal respawn time, seconds (the owner's knowledge of the original: "spawning at a point takes 5 seconds longer").</summary>
    public const float PointExtraSeconds = 5f;

    /// <summary>Whether the rule acts for this config: switched on and Classic (no Musou bit; the world also needs a team match, <see cref="World.ClassicPvp"/>).</summary>
    public static bool Active(SimConfig c) => c.ClassicSpawnTimes && (c.Extras & ContentExtras.Musou) == 0;

    /// <summary>The extra wait in whole ticks (150 at 30 Hz).</summary>
    public static int PointExtraTicks(SimConfig c) => (int)MathF.Round(PointExtraSeconds * c.TickRate);

    /// <summary>
    /// The time left until a held control point may be spawned at, seconds, from the own record's respawn time left and the seconds the player has been dead since it ran out
    /// (<paramref name="overtime"/>): the respawn time plus <see cref="PointExtraSeconds"/>, then the extra wait counting down. With the rule off: the respawn time.
    /// </summary>
    public static float PointLeft(bool active, float respawnLeft, float overtime)
    {
        float home = MathF.Max(0f, respawnLeft);
        if (!active) return home;
        return home > 0f ? home + PointExtraSeconds : MathF.Max(0f, PointExtraSeconds - MathF.Max(0f, overtime));
    }
}

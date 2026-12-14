namespace SmContent;

/// <summary>What became of a voice of a kept grenade loop (grenade-reliability-1214, the per-loop log): it took a player, waited virtual (out of range or no player free), took a player again from that
/// wait, was dropped as late (its decode did not arrive within <see cref="KeptLoopRules.MaxLate"/>), or failed (a one-shot out of range, no player to take).</summary>
public enum KeptVoiceFate { Started, Virtual, Revived, Late, Failed }

/// <summary>
/// grenade-reliability-1214 (owner 2026-12-14: "Only fix the loop"; brief item 1: the grenade's loop is never refused or stolen while audible): the voice rules of a kept grenade loop
/// (<c>SoundEmitter.KeepLoop</c>), engine-free so the sound system's choices are tested (<c>KeptLoopRulesTests</c>). Every value is ours (spec "Grenade reliability").
/// </summary>
public static class KeptLoopRules
{
    /// <summary>Seconds a kept loop's voice waits for its decode before it is dropped as late (every other voice: <c>SoundSystem.MaxLate</c>, 0.35 s); a late loop still sounds the rest of the fuse.</summary>
    public const double MaxLate = 3.0;

    /// <summary>The late limit of a pending voice.</summary>
    public static double LateLimit(bool keep, double normal) => keep ? Math.Max(normal, MaxLate) : normal;

    /// <summary>Whether a voice may not be taken by another sound's steal (the protected own lines, or a kept loop); such a newcomer also takes a player whatever its priority.</summary>
    public static bool Unstealable(bool shielded, bool keep) => shielded || keep;

    /// <summary>Whether a newcomer takes part in the data's instance limits (a protected or kept one does not).</summary>
    public static bool Limited(bool hasLimits, bool shielded, bool keep) => hasLimits && !shielded && !keep;

    /// <summary>Whether a playing voice is on the list another sound's instance limits may kill from (a kept loop never is).</summary>
    public static bool OnLimitList(bool keep) => !keep;
}

/// <summary>
/// Classic PvP's always-start pool (sounds-bubble-1213): the voice a newcomer takes at a full pool, as one pass over the voices (no allocation): never a kept grenade loop
/// (grenade-reliability-1214); unprotected voices before protected ones; then <see cref="SoundPool.Earlier"/> (closest to its end, fresh voices last, oldest first). <see cref="Best"/> -1: none.
/// </summary>
public struct EndingPick
{
    public int Best;
    float _left; double _started; bool _shielded;

    public EndingPick() { Best = -1; _left = float.PositiveInfinity; _started = 0; _shielded = true; }

    public void Offer(int index, bool keep, bool shielded, float left, double started, double now)
    {
        if (keep) return;
        if (Best < 0 || (_shielded && !shielded) || (shielded == _shielded && SoundPool.Earlier(left, started, _left, _started, now)))
        { Best = index; _left = left; _started = started; _shielded = shielded; }
    }
}

namespace SmContent;

/// <summary>
/// sound-reliability-1209 (ours; client sound only, the voice caps unchanged at 48 positioned and 16 flat): how on-hit voices (a ranged impact on a body or the level, the shooter's hit
/// confirmation, a melee hit, a blast's damage smack: every voice of a <c>SoundSystem.HitCall</c>) fare at a full voice cap.
/// <list type="bullet">
/// <item>A playing on-hit voice is not taken by a voice that is not an on-hit one while at most <see cref="Cap3D"/> (positioned) or <see cref="Cap2D"/> (flat) on-hit voices hold players.</item>
/// <item>Within that bound an on-hit voice at the cap takes a player whatever the data's priority (from the usual pick: lowest priority, then quietest, then oldest of the unprotected voices).</item>
/// <item>An on-hit voice that steals passes over voices that have not sounded yet (a start of the same frame whose <c>Play()</c> still waits) and other on-hit voices while any other voice
/// can be taken, so a burst of hits in one frame does not silence its own first hits.</item>
/// </list>
/// <c>--old-hit-steal</c> restores the voice cap's steal as before (every voice by priority, quietness and age alone).
/// </summary>
public static class HitVoiceRules
{
    /// <summary>The most positioned on-hit voices protected at once (ours: a third of the 48; beyond it on-hit voices are stolen as any other).</summary>
    public const int Cap3D = 16;
    /// <summary>The most flat (non-positioned) on-hit voices protected at once (ours: the hit confirmations' smack layers; a third of the 16, rounded up).</summary>
    public const int Cap2D = 6;

    /// <summary>The protection bound of a kind.</summary>
    public static int CapOf(bool positioned) => positioned ? Cap3D : Cap2D;

    /// <summary>Whether a playing voice is kept from a thief: it is an on-hit voice, the thief is not, and the on-hit voices holding players of its kind (<paramref name="heldHits"/>) are within the bound.</summary>
    public static bool Protects(bool on, bool victimIsHit, bool thiefIsHit, int heldHits, bool positioned) => on && victimIsHit && !thiefIsHit && heldHits <= CapOf(positioned);

    /// <summary>sounds-bubble-1213 (Fable review): on-hit voices within this many metres of the listener are protected from stealing by anything but another near hit.</summary>
    public const float NearM = 25f;

    /// <summary>
    /// sounds-bubble-1213 (default; <c>--old-hit-protect</c> restores <see cref="Protects"/>): a playing on-hit voice within <see cref="NearM"/> is never taken by a thief that is not itself a near on-hit
    /// voice, however many hold players; a far one is not protected at all.
    /// </summary>
    public static bool ProtectsNear(bool victimIsHit, float victimDistance, bool thiefIsHit, float thiefDistance) =>
        victimIsHit && victimDistance <= NearM && !(thiefIsHit && thiefDistance <= NearM);

    /// <summary>
    /// sounds-bubble-1213 round 3 (same-match measurement; Fable recheck F1, lead's ruling): an on-hit newcomer steals a player even from a louder voice, near or far, as on main (the rule that a
    /// clearly quieter newcomer fails applies to the other sounds among themselves; <see cref="ProtectsNear"/> still keeps a far hit off a near hit's voice). <c>--old-steal-level</c> turns the whole level rule off.
    /// </summary>
    public static bool StealsWhateverLevel(bool on, bool thiefIsHit) => on && thiefIsHit;

    /// <summary>Whether a starting voice takes a player whatever the data's priority: it is an on-hit voice and the on-hit voices of its kind are within the bound.</summary>
    public static bool Overrides(bool on, bool thiefIsHit, int heldHits, bool positioned) => on && thiefIsHit && heldHits <= CapOf(positioned);

    /// <summary>
    /// Whether a candidate is passed over in the first round of an on-hit thief's pick: it has not sounded yet (its start waits for the end of the frame), or it is itself an on-hit voice
    /// (another hit is taken only when no other voice can be).
    /// </summary>
    public static bool PassOver(bool on, bool thiefIsHit, bool candidateSounded, bool candidateIsHit = false) => on && thiefIsHit && (!candidateSounded || candidateIsHit);
}

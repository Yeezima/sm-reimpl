namespace SmContent;

/// <summary>
/// sounds-bubble-1213, owner 2026-12-14 ("i just want all sounds to play always in classic pvp"; card "Yes + bigger pool"; ours): Classic PvP's voice pool when every new sound starts. The data's
/// instance limits and the batch's level rules do not apply there; at a full pool the voice closest to its end is cut (<see cref="Earlier"/>).
/// </summary>
public static class SoundPool
{
    /// <summary>Positioned and flat voices at once in Classic PvP under the rollback policy <see cref="ClassicPoolPolicy.Capped"/> (main and the other modes: 48 and 16).</summary>
    public const int Classic3D = 128, Classic2D = 32;

    /// <summary>
    /// audio-1220 W2 (owner 2026-12-20 card "Yes, remove the cap (Recommended)", brief classic-pvp-audio-v1; ours): the client flag that restores the 128 positioned and 32 flat voice cap of
    /// Classic PvP with its replacement at a full pool (the voice closest to its end is cut), for comparison and rollback. Without it Classic PvP (Faithful and Extended) has no voice cap.
    /// </summary>
    public const string CapFlag = "--classic-sound-cap";

    /// <summary>The Classic PvP pool policy the command line selects: <see cref="ClassicPoolPolicy.Capped"/> with <see cref="CapFlag"/>, else <see cref="ClassicPoolPolicy.Uncapped"/>.</summary>
    public static ClassicPoolPolicy PolicyFrom(IEnumerable<string> args) => args.Contains(CapFlag) ? ClassicPoolPolicy.Capped : ClassicPoolPolicy.Uncapped;

    /// <summary>
    /// The number of voices of a kind (<paramref name="positioned"/> or flat) the always-start pool of Classic PvP holds under <paramref name="policy"/>: no limit (<see cref="int.MaxValue"/>) when
    /// uncapped, so no new voice ever cuts, demotes or is refused for capacity; <see cref="Classic3D"/> / <see cref="Classic2D"/> when capped.
    /// </summary>
    public static int Cap(ClassicPoolPolicy policy, bool positioned) => policy == ClassicPoolPolicy.Capped ? (positioned ? Classic3D : Classic2D) : int.MaxValue;

    /// <summary>Whether a pool holding <paramref name="holding"/> voices of a kind is full under <paramref name="cap"/> (a new voice must then take one: the capped policy's replacement).</summary>
    public static bool Full(int holding, int cap) => holding >= cap;

    /// <summary>The policy's name in the logs (<c>SOUND-POOL</c>, the start line).</summary>
    public static string Describe(ClassicPoolPolicy policy) => policy == ClassicPoolPolicy.Capped
        ? $"capped {Classic3D}+{Classic2D} with replacement ({CapFlag})"
        : "uncapped (every voice starts, none cut, demoted or refused for capacity)";

    /// <summary>
    /// Seconds a one-shot of <paramref name="lengthSeconds"/> (its length at pitch 1) still has to play at <paramref name="pitchScale"/> (the pitch the player plays at: below 1 it plays longer)
    /// after <paramref name="playedSeconds"/>. Negative once past its end.
    /// </summary>
    public static float TimeLeft(float lengthSeconds, float pitchScale, double playedSeconds) => lengthSeconds / Math.Max(0.05f, pitchScale) - (float)playedSeconds;

    /// <summary>
    /// A voice that started less than this many seconds ago is cut only when every other voice of its kind is as fresh (the measured own client: a short confirm smack, always "closest to its
    /// end", was cut in its first moments); ours, the coverage audit's 0.15 s bar.
    /// </summary>
    public const double FreshSeconds = 0.15;

    /// <summary>
    /// Whether a voice with <paramref name="left"/> seconds to go (infinite: a loop) that started at <paramref name="started"/> is cut before one with <paramref name="otherLeft"/> and
    /// <paramref name="otherStarted"/>, at the time <paramref name="now"/>: a voice past <see cref="FreshSeconds"/> before a fresher one; then the one closer to its end; between equals (two loops)
    /// the one that started first.
    /// </summary>
    public static bool Earlier(float left, double started, float otherLeft, double otherStarted, double now)
    {
        bool fresh = now - started < FreshSeconds, otherFresh = now - otherStarted < FreshSeconds;
        if (fresh != otherFresh) return otherFresh;
        if (left != otherLeft) return left < otherLeft || float.IsNaN(otherLeft);
        return started < otherStarted;
    }
}

/// <summary>Classic PvP's always-start pool (<see cref="SoundPool"/>): no cap (the default since audio-1220) or the 128 + 32 cap with replacement (<see cref="SoundPool.CapFlag"/>).</summary>
public enum ClassicPoolPolicy { Uncapped, Capped }

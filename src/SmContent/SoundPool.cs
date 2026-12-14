namespace SmContent;

/// <summary>
/// sounds-bubble-1213, owner 2026-12-14 ("i just want all sounds to play always in classic pvp"; card "Yes + bigger pool"; ours): Classic PvP's voice pool when every new sound starts. The data's
/// instance limits and the batch's level rules do not apply there; at a full pool the voice closest to its end is cut (<see cref="Earlier"/>).
/// </summary>
public static class SoundPool
{
    /// <summary>Positioned and flat voices at once in Classic PvP (main and the other modes: 48 and 16).</summary>
    public const int Classic3D = 128, Classic2D = 32;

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

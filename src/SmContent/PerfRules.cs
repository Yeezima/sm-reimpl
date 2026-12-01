namespace SmContent;

/// <summary>
/// perf-fx-sound E2 (2026-11-30, performance only; engine-free, tested in PerfRulesTests): the effect sprite buffers' size decision. Each sprite multimesh holds the smallest of
/// <see cref="Sizes"/> that fits the frame's quads: it grows at once, and shrinks to what the low period needed after <see cref="ShrinkSeconds"/> under half its size. Only the upload size
/// depends on it (the client's <c>FxBatch</c>; <c>--old-fx-buffer</c> keeps the full size); what is drawn is the same. Ours (spec/behavior.md, Effects).
/// </summary>
public static class FxBufferTiers
{
    /// <summary>The instance counts a sprite multimesh is sized to (ours); the last is the batch's full capacity.</summary>
    public static readonly int[] Sizes = [256, 512, 1024, 2048, 3072];

    /// <summary>Seconds a multimesh must stay under half its size before it shrinks (ours; wall clock).</summary>
    public const double ShrinkSeconds = 3.0;

    /// <summary>
    /// The size the multimesh should have for <paramref name="n"/> quads at <paramref name="now"/> (<paramref name="ticksPerSecond"/> ticks a second; a <paramref name="now"/> of 0 is
    /// not used by a real clock). Updates the low period in <paramref name="u"/>.
    /// </summary>
    public static int TierFor(FxBufferTierState u, int n, long now, long ticksPerSecond) => TierFor(Sizes, ShrinkSeconds, u, n, now, ticksPerSecond);

    /// <summary>As above with other sizes (ascending) and shrink delay.</summary>
    public static int TierFor(IReadOnlyList<int> sizes, double shrinkSeconds, FxBufferTierState u, int n, long now, long ticksPerSecond)
    {
        int need = sizes[^1];
        for (int i = 0; i < sizes.Count; i++) if (sizes[i] >= n) { need = sizes[i]; break; }
        if (need > u.Applied) { u.LowSince = 0; return need; }
        if (n * 2 >= u.Applied) { u.LowSince = 0; return u.Applied; }
        if (u.LowSince == 0) { u.LowSince = now; u.LowMax = n; return u.Applied; }
        u.LowMax = Math.Max(u.LowMax, n);
        if (now - u.LowSince < shrinkSeconds * ticksPerSecond) return u.Applied;
        u.LowSince = 0;
        for (int i = 0; i < sizes.Count; i++) if (sizes[i] >= u.LowMax) return Math.Min(sizes[i], u.Applied);
        return u.Applied;
    }

    /// <summary>A frame with no quads: it counts as under half (the low period starts if it has not); a shrink already due waits for the next frame with quads (nothing is uploaded now).</summary>
    public static void NoteEmpty(FxBufferTierState u, long now)
    {
        if (u.LowSince == 0) { u.LowSince = now; u.LowMax = 0; }
    }
}

/// <summary>perf-fx-sound E2: one sprite multimesh's size state (<see cref="FxBufferTiers"/>).</summary>
public class FxBufferTierState
{
    /// <summary>The instance count the multimesh has now.</summary>
    public int Applied;
    /// <summary>When the quads first fell under half the size (clock ticks; 0: not under), and the most quads since.</summary>
    public long LowSince;
    public int LowMax;

    public FxBufferTierState(int applied) { Applied = applied; }
}

/// <summary>
/// perf-fx-sound S2 (2026-11-30, identical output; engine-free, tested in PerfRulesTests): the sound pool's steal victim as the old LINQ query picked it
/// (<c>OrderBy(priority).ThenBy(level).ThenBy(started).FirstOrDefault()</c>): the lowest priority, then the quietest, then the oldest, each compared as <see cref="Comparer{T}.Default"/>
/// compares (a NaN level sorts first, NaN equals NaN, -0 equals 0), and of equal keys the first offered (OrderBy is stable). Offer the candidates in list order.
/// </summary>
public struct SoundStealPick
{
    bool _any;
    int _priority;
    float _level;
    double _started;

    /// <summary>True when this candidate is the pick so far (it goes before every earlier one).</summary>
    public bool Offer(int priority, float level, double started)
    {
        if (_any && !Before(priority, level, started, _priority, _level, _started)) return false;
        _any = true; _priority = priority; _level = level; _started = started;
        return true;
    }

    /// <summary>True when the first voice sorts strictly before the second.</summary>
    public static bool Before(int priority, float level, double started, int thanPriority, float thanLevel, double thanStarted)
    {
        int c = priority.CompareTo(thanPriority);
        if (c == 0) c = level.CompareTo(thanLevel);
        if (c == 0) c = started.CompareTo(thanStarted);
        return c < 0;
    }
}

/// <summary>perf-fx-sound S2: the deferred positioned starts' rule (engine-free, tested in PerfRulesTests).</summary>
public static class SoundStartRules
{
    /// <summary>
    /// Whether start <paramref name="index"/> of the frame's deferred starts calls <c>Play()</c>: its voice still holds the player it started on (<paramref name="holdsNow"/>) and no later
    /// start of the frame went to that player. <paramref name="playerOf"/> reads a start's player (a static lambda: nothing is allocated); players compare by reference.
    /// </summary>
    public static bool PlaysNow<T, TPlayer>(IReadOnlyList<T> starts, int index, bool holdsNow, Func<T, TPlayer> playerOf) where TPlayer : class
    {
        if (!holdsNow) return false;
        var player = playerOf(starts[index]);
        for (int j = index + 1; j < starts.Count; j++) if (ReferenceEquals(playerOf(starts[j]), player)) return false;
        return true;
    }
}

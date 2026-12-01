using SmContent;

namespace SmFormats.Tests;

/// <summary>
/// perf-fx-sound (Fable review M3): the engine-free rules behind the effect sprite buffers' sizes (<see cref="FxBufferTiers"/>), the sound pool's steal victim
/// (<see cref="SoundStealPick"/>, against the old LINQ query including NaN levels and ties) and the deferred positioned starts (<see cref="SoundStartRules"/>). Synthetic values only.
/// </summary>
public class PerfRulesTests
{
    const long Hz = 1000;   // a clock of 1000 ticks a second

    [Fact]
    public void The_sizes_and_the_delay_are_the_specified_ones()
    {
        Assert.Equal([256, 512, 1024, 2048, 3072], FxBufferTiers.Sizes);
        Assert.Equal(3.0, FxBufferTiers.ShrinkSeconds);
    }

    [Theory]
    [InlineData(0, 3072)]
    [InlineData(1, 3072)]
    [InlineData(3072, 3072)]
    public void From_full_nothing_grows_and_nothing_shrinks_at_once(int n, int expected)
    {
        var u = new FxBufferTierState(3072);
        Assert.Equal(expected, FxBufferTiers.TierFor(u, n, 1, Hz));
    }

    [Theory]
    [InlineData(257, 512)]
    [InlineData(512, 512)]
    [InlineData(513, 1024)]
    [InlineData(2049, 3072)]
    [InlineData(5000, 3072)]   // more than the capacity: the largest size (the batch never holds more)
    public void It_grows_at_once_to_the_smallest_size_that_fits(int n, int expected)
    {
        var u = new FxBufferTierState(256) { LowSince = 5 };
        Assert.Equal(expected, FxBufferTiers.TierFor(u, n, 10, Hz));
        Assert.Equal(0, u.LowSince);
    }

    [Fact]
    public void It_shrinks_only_after_three_seconds_under_half_to_what_the_low_period_needed()
    {
        var u = new FxBufferTierState(3072);
        Assert.Equal(3072, FxBufferTiers.TierFor(u, 100, 1000, Hz));   // the low period starts
        Assert.Equal(1000, u.LowSince);
        Assert.Equal(3072, FxBufferTiers.TierFor(u, 600, 2000, Hz));
        Assert.Equal(3072, FxBufferTiers.TierFor(u, 50, 3999, Hz));    // 2.999 s: not yet
        Assert.Equal(1024, FxBufferTiers.TierFor(u, 10, 4000, Hz));    // 3 s: down to the size the most quads (600) needed
        Assert.Equal(0, u.LowSince);
    }

    [Fact]
    public void Half_or_more_ends_the_low_period()
    {
        var u = new FxBufferTierState(1024);
        FxBufferTiers.TierFor(u, 100, 1000, Hz);
        Assert.Equal(1024, FxBufferTiers.TierFor(u, 512, 2000, Hz));   // exactly half: not under
        Assert.Equal(0, u.LowSince);
        Assert.Equal(1024, FxBufferTiers.TierFor(u, 100, 4500, Hz));   // a new low period starts here
        Assert.Equal(1024, FxBufferTiers.TierFor(u, 100, 7499, Hz));
        Assert.Equal(256, FxBufferTiers.TierFor(u, 100, 7500, Hz));
    }

    [Fact]
    public void An_empty_frame_starts_the_low_period_and_a_due_shrink_waits_for_quads()
    {
        var u = new FxBufferTierState(2048);
        FxBufferTiers.NoteEmpty(u, 1000);
        Assert.Equal(1000, u.LowSince);
        Assert.Equal(0, u.LowMax);
        FxBufferTiers.NoteEmpty(u, 9000);                               // already under: the start stays, and nothing changes the size now
        Assert.Equal(1000, u.LowSince);
        Assert.Equal(2048, u.Applied);
        Assert.Equal(256, FxBufferTiers.TierFor(u, 3, 9001, Hz));      // the next frame with quads takes the due shrink
    }

    [Fact]
    public void A_shrink_never_goes_below_the_frames_quads()
    {
        var rng = new Random(7);
        foreach (int start in FxBufferTiers.Sizes)
        {
            var u = new FxBufferTierState(start);
            long now = 1;
            for (int step = 0; step < 4000; step++)
            {
                now += rng.Next(0, 400);
                int n = rng.Next(0, 8) == 0 ? 0 : rng.Next(0, 3200);
                if (n == 0) { FxBufferTiers.NoteEmpty(u, now); continue; }
                int t = FxBufferTiers.TierFor(u, n, now, Hz);
                Assert.Contains(t, FxBufferTiers.Sizes);
                Assert.True(t >= Math.Min(n, 3072), $"size {t} under {n} quads");
                u.Applied = t;
            }
        }
    }

    // ---- the steal victim against the old query ----

    sealed record Voice(int Index, byte Priority, float Level, double Started);

    static Voice? Query(List<Voice> voices) => voices.OrderBy(x => x.Priority).ThenBy(x => x.Level).ThenBy(x => x.Started).FirstOrDefault();

    static Voice? Loop(List<Voice> voices)
    {
        Voice? best = null;
        var pick = new SoundStealPick();
        foreach (var x in voices) if (pick.Offer(x.Priority, x.Level, x.Started)) best = x;
        return best;
    }

    static readonly float[] Levels = [float.NaN, float.NegativeInfinity, -60f, -20f, -0f, 0f, 3f, float.PositiveInfinity];
    static readonly double[] Times = [double.NaN, 0.0, -0.0, 1.5, 2.0, double.PositiveInfinity];

    [Fact]
    public void The_pick_is_the_querys_on_random_pools_with_nan_and_ties()
    {
        var rng = new Random(11);
        for (int round = 0; round < 20000; round++)
        {
            int n = rng.Next(0, 12);
            var voices = new List<Voice>(n);
            for (int i = 0; i < n; i++)
                voices.Add(new Voice(i, (byte)rng.Next(0, 3), Levels[rng.Next(Levels.Length)], Times[rng.Next(Times.Length)]));
            Assert.Same(Query(voices), Loop(voices));
        }
    }

    [Fact]
    public void Ties_go_to_the_first_and_nan_sorts_first()
    {
        var tied = new List<Voice> { new(0, 1, -10f, 1.0), new(1, 1, -10f, 1.0), new(2, 1, -10f, 1.0) };
        Assert.Equal(0, Loop(tied)!.Index);
        var nan = new List<Voice> { new(0, 1, -90f, 0.0), new(1, 1, float.NaN, 5.0), new(2, 1, float.NaN, 5.0) };
        Assert.Equal(1, Loop(nan)!.Index);
        var zeros = new List<Voice> { new(0, 1, 0f, 2.0), new(1, 1, -0f, 1.0) };   // -0 equals 0: the older goes
        Assert.Equal(1, Loop(zeros)!.Index);
        var priority = new List<Voice> { new(0, 2, float.NaN, 0.0), new(1, 0, 10f, 9.0) };   // priority first
        Assert.Equal(1, Loop(priority)!.Index);
        Assert.Null(Loop([]));
    }

    // ---- the deferred starts ----

    sealed class Player;

    [Fact]
    public void Only_the_last_start_on_a_player_that_still_holds_it_plays()
    {
        Player p = new(), q = new();
        var starts = new List<(int Voice, Player Player)> { (0, p), (1, q), (2, p), (3, p) };
        Assert.False(SoundStartRules.PlaysNow(starts, 0, true, static s => s.Player));   // p taken again later
        Assert.True(SoundStartRules.PlaysNow(starts, 1, true, static s => s.Player));
        Assert.False(SoundStartRules.PlaysNow(starts, 2, true, static s => s.Player));
        Assert.True(SoundStartRules.PlaysNow(starts, 3, true, static s => s.Player));
        Assert.False(SoundStartRules.PlaysNow(starts, 3, false, static s => s.Player));  // its voice no longer holds the player
        Assert.False(SoundStartRules.PlaysNow(starts, 1, false, static s => s.Player));
    }

    [Fact]
    public void The_rule_matches_the_old_nested_loop_on_random_frames()
    {
        var rng = new Random(3);
        var players = Enumerable.Range(0, 4).Select(_ => new Player()).ToArray();
        for (int round = 0; round < 5000; round++)
        {
            int n = rng.Next(0, 8);
            var starts = new List<(Player Started, Player? HeldNow)>();
            for (int i = 0; i < n; i++) starts.Add((players[rng.Next(4)], rng.Next(5) == 0 ? null : players[rng.Next(4)]));
            for (int i = 0; i < n; i++)
            {
                var (player, held) = starts[i];
                bool last = held == player;   // the old FlushStarts: a.Player == player, then no later start on the player
                for (int j = i + 1; last && j < n; j++) if (starts[j].Started == player) last = false;
                Assert.Equal(last, SoundStartRules.PlaysNow(starts, i, ReferenceEquals(held, player), static s => s.Started));
            }
        }
    }
}

namespace SmNet;

/// <summary>
/// W4b (protocol 98): the server's rewards of the own player (<see cref="RewardEvents"/>: capture, uncapture, savior, reinforcement, death from above, long shot). The server repeats each with
/// every snapshot while it is recent, so the client keeps the first copy of each sequence and hands it out once (<see cref="TakeRewards"/>); a reward naming another player is ignored.
/// </summary>
public sealed partial class GameClient
{
    /// <summary>Rewards kept for handing out and for repeat detection (ours: far more than a player earns while one is repeated).</summary>
    public const int MaxKeptRewards = 32;
    readonly List<RewardView> _pendingRewards = new();
    readonly Queue<int> _seenRewards = new();

    void OnRewards(RewardEvents m)
    {
        foreach (var r in m.Rewards)
        {
            if (r.Player != PlayerId || _seenRewards.Contains(r.Sequence)) continue;   // not ours, or a repeat
            _seenRewards.Enqueue(r.Sequence);
            while (_seenRewards.Count > MaxKeptRewards) _seenRewards.Dequeue();
            _pendingRewards.Add(r);
        }
        if (_pendingRewards.Count > MaxKeptRewards) _pendingRewards.RemoveRange(0, _pendingRewards.Count - MaxKeptRewards);   // a view that never takes them
    }

    /// <summary>The own rewards received since the last call, each sequence once (oldest first; at most <see cref="MaxKeptRewards"/> kept).</summary>
    public IReadOnlyList<RewardView> TakeRewards()
    {
        if (_pendingRewards.Count == 0) return [];
        var rewards = _pendingRewards.ToArray();
        _pendingRewards.Clear();
        return rewards;
    }
}

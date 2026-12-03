namespace SmNet;

/// <summary>
/// Death screen redesign M4 (protocol 96): the <see cref="KillInfo"/> messages of the own deaths. The server repeats each with every snapshot that carries its kill entry, so
/// the client keeps the first copy of each sequence and hands it out once (<see cref="TakeKillInfo"/>); a copy may arrive before or after its kill entry.
/// </summary>
public sealed partial class GameClient
{
    /// <summary>Killer messages kept for handing out and for repeat detection (ours: far more than the deaths a client sees in a kill entry's life).</summary>
    public const int MaxKeptKillInfos = 16;
    readonly List<KillInfo> _pendingKillInfos = new();
    readonly Queue<int> _seenKillInfos = new();

    void OnKillInfo(KillInfo k)
    {
        if (_seenKillInfos.Contains(k.Sequence)) return;   // a repeat
        _seenKillInfos.Enqueue(k.Sequence);
        while (_seenKillInfos.Count > MaxKeptKillInfos) _seenKillInfos.Dequeue();
        _pendingKillInfos.Add(k);
        if (_pendingKillInfos.Count > MaxKeptKillInfos) _pendingKillInfos.RemoveRange(0, _pendingKillInfos.Count - MaxKeptKillInfos);   // a view that never takes them
    }

    /// <summary>The killer messages received since the last call, each sequence once (oldest first; at most <see cref="MaxKeptKillInfos"/> kept).</summary>
    public IReadOnlyList<KillInfo> TakeKillInfo()
    {
        if (_pendingKillInfos.Count == 0) return [];
        var infos = _pendingKillInfos.ToArray();
        _pendingKillInfos.Clear();
        return infos;
    }
}

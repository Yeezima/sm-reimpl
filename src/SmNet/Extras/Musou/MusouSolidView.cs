using SmSim;
using SmSim.Extras.Musou;

namespace SmNet.Extras.Musou;

/// <summary>
/// musou/boss-collision, the client's side (<see cref="MusouSolids"/>): the big Orks this client was sent (<see cref="MusouClientState.SolidsAt"/>) as solid bodies for the own
/// prediction and as melee-lock targets, built exactly as the server's World builds them from its record. The client's Musou view sets it on its <see cref="GameClient"/>.
/// <para>
/// perf-1221 P5 (nothing a player sees changes): a reconcile replays the whole unacknowledged input history, and every replayed step asks for the big Orks at its input's
/// body tick. Before, each ask scanned every crowd track (<see cref="MusouClientState.SolidsAt"/>), sorted and built a new body view, so a long history in a big Warfront
/// battle cost thousands of scans per frame. Now the answer is kept per body tick while the crowd record is unchanged (<see cref="Stamp"/>): the same Orks, the same
/// floats and an equal body view as a fresh build. Any change to the record (a section read, a death, a silent id dropped, the enemies forgotten, a restarted server
/// clock) drops every kept answer.
/// </para>
/// </summary>
public sealed class MusouSolidView : IExtrasSolids
{
    /// <summary>Most body ticks kept at once (ours: a replay's inputs name at most <see cref="PlayerCollision.MaxBodyLagTicks"/> + 1 distinct body ticks; past this the cache starts again).</summary>
    public const int MaxTicksKept = 64;

    readonly MusouClientState _state;
    readonly MusouRules _rules;
    readonly SimConfig _config;

    sealed class Entry
    {
        public readonly List<MusouSolid> Solids = new();
        public bool HasView;
        public BodyView? From;     // the view the kept one was built on (OldBodies: the result depends on all of it; else only on its Self)
        public BodyView? View;
    }

    readonly Dictionary<uint, Entry> _byTick = new();
    readonly Stack<Entry> _spare = new();
    (int, int, int, int, bool) _stamp = (-1, -1, -1, -1, false);

    public MusouSolidView(MusouClientState state, SimConfig config)
    {
        _state = state;
        _config = config;
        _rules = config.MusouRules ?? MusouRules.Default;
    }

    /// <summary>Test aid: how many times the crowd record was scanned for a tick's solids (a kept answer does not count).</summary>
    public int Scans { get; private set; }

    /// <summary>
    /// What the crowd record's solids depend on, as <see cref="MusouClientState"/> shows it. Every path that changes a track moves one of these:
    /// <see cref="MusouClientState.Apply"/> (<see cref="MusouClientState.SectionsRead"/>, <see cref="MusouClientState.Restarts"/>), the silence drop in
    /// <see cref="MusouClientState.Sample"/> (<see cref="MusouClientState.DroppedSilent"/>), <see cref="MusouClientState.ForgetEnemies"/> and <see cref="MusouClientState.Clear"/>
    /// (<see cref="MusouClientState.Count"/> to 0). The counters only grow, and the count only comes back up through a section read. <see cref="MusouSolids.OldBodies"/> changes who blocks.
    /// </summary>
    (int, int, int, int, bool) Stamp() => (_state.SectionsRead, _state.Restarts, _state.DroppedSilent, _state.Count, MusouSolids.OldBodies);

    Entry At(uint tick)
    {
        var stamp = Stamp();
        if (stamp != _stamp || _byTick.Count >= MaxTicksKept && !_byTick.ContainsKey(tick))
        {
            foreach (var e in _byTick.Values) _spare.Push(e);
            _byTick.Clear();
            _stamp = stamp;
        }
        if (_byTick.TryGetValue(tick, out var entry)) return entry;
        entry = _spare.Count > 0 ? _spare.Pop() : new Entry();
        _state.SolidsAt(tick, entry.Solids);
        Scans++;
        entry.HasView = false; entry.From = null; entry.View = null;
        _byTick[tick] = entry;
        return entry;
    }

    public void AddBodies(uint tick, ref BodyView? view)
    {
        if (view is null) return;
        var entry = At(tick);
        // MusouSolids.AddBodies: OldBodies adds the blockers to the view's own bodies (kept for that same view); else the blockers alone with the view's Self (kept for an equal Self).
        bool kept = entry.HasView && (ReferenceEquals(entry.From, view) || !MusouSolids.OldBodies && entry.From is { } from && from.Self == view.Self);
        if (!kept)
        {
            var built = view;
            MusouSolids.AddBodies(ref built, entry.Solids, _rules);
            entry.HasView = true; entry.From = view; entry.View = built;
        }
        view = entry.View;
    }

    public IReadOnlyDictionary<int, PlayerState> WithLockTargets(uint tick, in PlayerState self, IReadOnlyDictionary<int, PlayerState> view) =>
        MusouSolids.WithLockTargets(view, At(tick).Solids, self, _rules, _config);
}

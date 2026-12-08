using SmSim;

namespace SmNet;

/// <summary>
/// sim/player-collision (protocol 43): the other players' capsules the own prediction collides with. Each input names the newest snapshot this client
/// held when it was sampled (<see cref="PlayerInput.BodyTick"/>); the prediction, every replay of it and the server collide with the other players as
/// that snapshot had them (<see cref="PlayerCollision.See"/>; the server keeps the same floats, <c>World.RecordBodies</c>), so meeting a player is
/// predicted exactly.
/// </summary>
public sealed partial class GameClient
{
    /// <summary>The body tick for an input of tick <paramref name="tick"/>: the newest snapshot's, when there is one before it and no more than <see cref="PlayerCollision.MaxBodyLagTicks"/> back; else 0 (no bodies, on the server too).</summary>
    uint BodyTickFor(uint tick) =>
        _config.PlayerBodies && _snapshots.Count > 0 && _latestSnapshotTick > 0 && _latestSnapshotTick < tick && tick - _latestSnapshotTick <= PlayerCollision.MaxBodyLagTicks
            ? _latestSnapshotTick : 0;

    // Reconciliation can replay the same input several times. The base bodies depend only on its held snapshot,
    // tick, own id and config. Added-content updates can arrive between replays, so their bodies are applied anew.
    readonly (uint Snapshot, uint Input, int Self, SimConfig? Config, BodyView? View)[] _bodyViews =
        new (uint, uint, int, SimConfig?, BodyView?)[PlayerCollision.MaxBodyLagTicks + 1];

    /// <summary>The bodies an input collides with: the snapshot of its body tick (still held), seen from it to the input's tick; null without one.</summary>
    BodyView? BodiesFor(PlayerInput input)
    {
        if (!_config.PlayerBodies || input.BodyTick == 0 || _snapshots.Count == 0 || input.BodyTick < _snapshots[0].Tick) return null;
        ref var cached = ref _bodyViews[input.Tick % (uint)_bodyViews.Length];
        if (cached.Snapshot != input.BodyTick || cached.Input != input.Tick || cached.Self != PlayerId || !ReferenceEquals(cached.Config, _config))
        {
            int i = FirstSnapshotAtOrAfter(input.BodyTick);
            if (i < 0 || _snapshots[i].Tick != input.BodyTick) return null;
            var players = _snapshots[i].Players;
            cached = (input.BodyTick, input.Tick, PlayerId, _config, PlayerCollision.See(players.Values, PlayerId, input.BodyTick, input.Tick, _config));
        }
        var view = cached.View;
        ExtrasSolids?.AddBodies(input.BodyTick, ref view);   // EXTRAS-HOOK: added content's solid bodies at the same tick (Musou: the big Orks; World.MusouSolids.cs on the server)
        return view;
    }

    /// <summary>Test seam (N2 F2): <see cref="BodiesFor"/>, through the cache.</summary>
    internal BodyView? BodiesForTests(PlayerInput input) => BodiesFor(input);

    /// <summary>Test seam (N2 F2): what <see cref="BodiesFor"/> answers without the cache (computed afresh, added content's bodies added the same way).</summary>
    internal BodyView? UncachedBodiesForTests(PlayerInput input)
    {
        if (!_config.PlayerBodies || input.BodyTick == 0 || _snapshots.Count == 0 || input.BodyTick < _snapshots[0].Tick) return null;
        int i = FirstSnapshotAtOrAfter(input.BodyTick);
        if (i < 0 || _snapshots[i].Tick != input.BodyTick) return null;
        var view = PlayerCollision.See(_snapshots[i].Players.Values, PlayerId, input.BodyTick, input.Tick, _config);
        ExtrasSolids?.AddBodies(input.BodyTick, ref view);
        return view;
    }

    /// <summary>Test seam (N2 F2, F6): the inputs of the prediction history, oldest first, and the config the client predicts with now (replaceable, as a Challenge's rules do).</summary>
    internal IReadOnlyList<PlayerInput> HistoryInputsForTests => [.. _history.Values.Select(v => v.Input)];
    internal IReadOnlyList<uint> HistoryTicksForTests => [.. _history.Keys];
    internal SimConfig ConfigForTests { get => _config; set => _config = value; }

    /// <summary>
    /// Added content's solid bodies and melee-lock targets as this client knows them (musou/boss-collision; the client's added content sets it, null otherwise). The server's
    /// World answers the same questions from its own record (<c>World.ExtrasBodies</c>, <c>World.ExtrasLockView</c>).
    /// </summary>
    public IExtrasSolids? ExtrasSolids { get; set; }

    /// <summary>
    /// Added content's part of a reconcile (Musou: the Rapid Fire powerup): the own record as the snapshot of <c>tick</c> had it, returned with what added content knows and the wire leaves out
    /// (<see cref="PlayerState.FireBoostLeft"/>); null (the default, and always in Classic PvP) changes nothing.
    /// </summary>
    public Func<PlayerState, uint, PlayerState>? ExtrasCarry { get; set; }

    /// <summary>
    /// Executions (X1; docs/added-content.md section 13): the input the prediction steps the own player with at a tick (the first prediction and every replay), returned with added content's
    /// changes (a locked executor: no stick, no buttons, the view kept). The stored and sent input is never changed. Null (the default, and always without the executions flag) changes nothing.
    /// </summary>
    public Func<PlayerInput, uint, PlayerInput>? ExtrasPredictInput { get; set; }

    /// <summary>
    /// Executions (X1): the predicted own state after a tick's step (the first prediction and every replay), returned pinned as the server pins it (a locked executor's position, yaw and
    /// velocity on the alignment). Null (the default, and always without the executions flag) changes nothing.
    /// </summary>
    public Func<PlayerState, uint, PlayerState>? ExtrasPin { get; set; }

    /// <summary>
    /// The others a melee lock is chosen and checked against at view tick <paramref name="tick"/> for a player standing as <paramref name="self"/>: <see cref="ViewAt"/>, plus
    /// added content's lock targets (<see cref="ExtrasSolids"/>); null without a view. Only the lock reads it (the charge's contact keeps <see cref="ViewAt"/>, as the server).
    /// </summary>
    /// <summary>The lock target sent last (<see cref="MeleeLockTarget"/>) as the lock's view shows it at the newest held snapshot (presentation: an added-content target is no player); null without one.</summary>
    public PlayerState? LockTargetShown() =>
        MeleeLockTarget > 0 && HeldSnapshotTick(RenderTick()) is uint tick && LockViewAt(tick, Predicted) is { } view && view.TryGetValue(MeleeLockTarget, out var target) ? target : null;

    IReadOnlyDictionary<int, PlayerState>? LockViewAt(uint tick, in PlayerState self)
    {
        var view = ViewAt(tick);
        return view is not null && ExtrasSolids is { } extras ? extras.WithLockTargets(tick, self, view) : view;
    }

    /// <summary>The bodies the newest input collided with (tests and probes; null: none).</summary>
    public BodyView? LastBodies { get; private set; }
}

/// <summary>
/// Added content's solid bodies and melee-lock targets on a client (musou/boss-collision; <see cref="GameClient.ExtrasSolids"/>): what the server's World adds in its hooks, from
/// what this client was sent.
/// </summary>
public interface IExtrasSolids
{
    /// <summary>Adds the solid bodies as they stood at server tick <paramref name="tick"/> to <paramref name="view"/> (null stays null).</summary>
    void AddBodies(uint tick, ref BodyView? view);
    /// <summary><paramref name="view"/> with the lock targets at server tick <paramref name="tick"/> for a player standing as <paramref name="self"/>.</summary>
    IReadOnlyDictionary<int, PlayerState> WithLockTargets(uint tick, in PlayerState self, IReadOnlyDictionary<int, PlayerState> view);
}

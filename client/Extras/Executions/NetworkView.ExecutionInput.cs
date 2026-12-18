using System;
using System.Collections.Generic;
using Godot;
using SmNet;
using SmNet.Extras.Musou;
using SmSim;
using SmSim.Extras.Executions;
using SmSim.Extras.Musou;
using SmSim.Extras.Musou.Campaign;

namespace SmClient;

/// <summary>
/// Executions X6: the networked view's per-frame part (<see cref="ExecutionsViewFrame"/>, from the X5a dispatcher, only with <see cref="ContentExtras.Executions"/>):
/// <list type="bullet">
/// <item><b>Prediction</b>: <see cref="ExecutionPrediction"/> set on the client's <c>ExtrasPredictInput</c> and <c>ExtrasPin</c> once per connection (the own locked ticks stepped with no stick and no
/// buttons, the state pinned by <see cref="ExecutionTrack"/> as the server pins it); cleared with the flag off.</item>
/// <item><b>The Execute marker</b> (<see cref="ExecutionMarker"/>, owner 2026-11-25: a red dot, no text) over the one target the press would take: Classic PvP Extended, over the corpse while the own offer's window is open at the view tick; Warfront, over the Ork the press would take
/// (<see cref="ExecutionPromptRules.PickOrkVictim"/>, recomputed at most <see cref="ExecutionPromptRules.PromptHz"/> times a second after the cheap refusals). Nothing on cooldown (the prompt hides; no
/// cooldown indicator, lead 39), airborne, without a melee family, for a puppet, or while executing. A Chaos run (X4b) picks among its own kinds (<see cref="ExecutionKindMap.Chaos"/> of Warfront's
/// roster keys) with the dot over each body's top (<see cref="ExecutionPromptRules.ChaosMarkerHeight"/>); in the finale's relay only the duelist sees it, over the Lord under a tenth of his health.</item>
/// <item><b>The shell</b>: <see cref="OvershieldShell"/> on every living character with an overshield (the own from its Shield, the others from the server's overshield list), freed at 0, on death and
/// with the character.</item>
/// </list>
/// </summary>
public partial class NetworkView
{
    ExecutionPrediction? _execPrediction;
    GameClient? _execPredictClient;
    readonly PromptThrottle _execPromptThrottle = new();
    readonly List<MusouEnemy> _execNear = new();
    readonly List<System.Numerics.Vector3> _execBystanders = new();
    readonly HashSet<ushort> _execReserved = new();
    readonly Dictionary<int, OvershieldShell> _execShells = new();
    readonly Dictionary<int, PlayerState> _execOthers = new();
    ushort _execPickedOrk;
    int _execChoices;
    ExecutionPromptHidden _execPromptHidden = ExecutionPromptHidden.NotAlive;

    /// <summary>Why the prompt is hidden now (<see cref="ExecutionPromptHidden.None"/>: shown), the Warfront choices run and the Ork picked (the self-test and the log).</summary>
    internal ExecutionPromptHidden ExecutionPromptHiddenNow => _execPromptHidden;
    internal int ExecutionPromptChoices => _execChoices;
    internal ExecutionPrediction? ExecutionPredictionNow => _execPrediction;
    internal int ExecutionShellsShown => _execShells.Count;

    /// <summary>A row set the test aids put in place of the match's (null: the match's).</summary>
    ExecutionRowSet? _execRowsOverride;

    /// <summary>
    /// The match's row set: <see cref="SimConfig.Executions"/> (X3 puts the install's catalogue there through <c>GameplayTuning.ExecutionsLoad</c>; the server's rows are authoritative and a row
    /// this install lacks resolves to null). Empty: no execution is predicted or marked.
    /// </summary>
    ExecutionRowSet ExecutionRowsOf(SimConfig c) => _execRowsOverride ?? c.Executions;

    /// <summary>The dot's centre over a Classic corpse's feet and over a Warfront Ork's feet (metres; ours: about the stim cross's place over a standing marine's head, lower over a body on the ground).</summary>
    public const float MarkerOverCorpse = 1.3f, MarkerOverOrk = 2.45f;

    ExecutionMarker? _execMarker;
    /// <summary>Whether the Execute marker shows this frame (the self-test and the log).</summary>
    internal bool ExecutionMarkerShown => _execMarker is { } m && GodotObject.IsInstanceValid(m) && m.Visible;

    partial void ExecutionsViewFrame(PlayerState me, IReadOnlyList<PlayerState> others, double delta)
    {
        if (_client is not { } client || _config is not { } config) return;
        if (!me.Alive) ExecutionCameraReset();   // a death: the death camera starts from the camera as it is; nothing of the orbit carries over
        ExecutionsPredictionFrame(client, config);
        _execOthers.Clear();
        foreach (var o in others) _execOthers[o.PlayerId] = o;
        ExecutionsPromptFrame(client, config, me, others);
        ExecutionsShellFrame(config, me);
        ExecutionX6TestFrame(me, delta);   // --executions-x6-test / --executions-x6-demo (NetworkView.ExecutionX6Test.cs)
    }

    /// <summary>The prediction delegates, set once per connection (a new client object is a new connection).</summary>
    void ExecutionsPredictionFrame(GameClient client, SimConfig config)
    {
        if (ReferenceEquals(client, _execPredictClient)) return;
        _execPredictClient = client;
        _execPrediction = new ExecutionPrediction(ExecutionsState, () => _config is { } c ? ExecutionRowsOf(c) : ExecutionRowSet.Empty,
            () => client.Status == ClientStatus.Connected ? client.PlayerId : -1, config.TickRate) { VentAnywhere = config.VentAnywhere };   // plasma-vent-1206 pass 4: --old-vent keeps the vent through an execution
        ExecutionPrediction.Install(client, config, _execPrediction);
        _execPressesSeen = 0;   // the new prediction counts from 0 (re-review 1: a reconnect must not read as a press)
        _execClassicShown = false;
        ExecutionCameraReset();
        foreach (var shell in _execShells.Values) shell.Free();
        _execShells.Clear();
    }

    // ---- the prompt ----

    void ExecutionsPromptFrame(GameClient client, SimConfig config, PlayerState me, IReadOnlyList<PlayerState> others)
    {
        if (_execMarker is null || !GodotObject.IsInstanceValid(_execMarker)) AddChild(_execMarker = new ExecutionMarker());
        if (_hudView is not null) _hudView.ExecutionPrompt = null;   // no text (owner 2026-11-25): the marker replaces the X5a text prompt
        // A new press while the Classic dot showed (the previous frame) took that offer on the server (one try per corpse, a move fitting or not; X6 review X6-10), so the dot goes with it.
        // Synced every frame, whatever hides the dot now: a press refused before the offer (rolling, staggered, airborne, no offer, during a move) never spends a later offer (re-review 1, 4).
        if (ExecutionPromptRules.PressSpendsOffer(_execPrediction?.Presses ?? 0, ref _execPressesSeen, _execClassicShown)) ExecutionsState.SpendOffer();
        var rows = ExecutionRowsOf(config).Rows;
        var hidden = ExecutionPromptRules.Common(config, me, Spectate is not null, ExecutionsState.TryLive(client.PlayerId, out var ownRun) && _execPrediction?.Playing(ownRun, client.Tick) != false, rows);
        if (hidden == ExecutionPromptHidden.None && client.Match.State is MatchState.Countdown or MatchState.Ended) hidden = ExecutionPromptHidden.NotInPlay;   // X3: a press outside play is refused
        Vector3? anchor = null;
        if (hidden == ExecutionPromptHidden.None)
        {
            if (config.Extras.HasFlag(ContentExtras.Warfront)) hidden = OrkPrompt(client, config, me, others, rows, out anchor);
            else hidden = ClassicPrompt(client, out anchor);
        }
        else _execPickedOrk = 0;
        _execPromptHidden = hidden;
        _execClassicShown = hidden == ExecutionPromptHidden.None && !config.Extras.HasFlag(ContentExtras.Warfront);
        _execMarker.Place(hidden == ExecutionPromptHidden.None ? anchor : null);   // whatever the bindings (owner: no text, pad bound or not); visibility changes only when it flips
    }

    int _execPressesSeen;
    bool _execClassicShown;

    /// <summary>Classic PvP Extended: the corpse of the own open offer (the server sends it to the killer alone), while its window is open at the view tick.</summary>
    ExecutionPromptHidden ClassicPrompt(GameClient client, out Vector3? anchor)
    {
        anchor = null;
        if (ExecutionsState.Offer is not { } offer) return ExecutionPromptHidden.NoOffer;
        double viewTick = _othersTick;   // the frame's remote render tick (no second interpolation)
        bool open = viewTick > 0 && ExecutionPromptRules.ClassicOpen(offer, viewTick);
        if (!open) return ExecutionPromptHidden.NoOffer;   // X3: a press before the view tick reaches the kill is refused (NoOffer) and spends the edge, so no dot until then
        bool testTarget = offer.Victim >= X6TestTarget && (ExecutionX6Test || ExecutionX6Demo is not null);   // the test aids' non-player victim: the dot over the own standing player
        if (!_execOthers.TryGetValue(offer.Victim, out var corpse) && !testTarget) return ExecutionPromptHidden.NoOffer;
        var feet = testTarget ? client.Predicted.Position : corpse.Position;
        anchor = _gameSpace!.Transform * new Vector3(feet.X, feet.Y, feet.Z + (testTarget ? MarkerOverOrk : MarkerOverCorpse));
        // X6 review X6-11 (capture 2026-11-25, dot_real_corpse_*: at 1.3 m over the feet the dot sat inside the held, still upright body): over the body as it is drawn, where the stim cross
        // would float (its spine bone + CharacterViewer.StimCrossHeight), so it follows the death pose down; the feet's height only when no body is drawn.
        if (!testTarget && ExecVictimBody(offer.Victim) is { } body && GodotObject.IsInstanceValid(body) && body.Skeleton is { } skeleton)
        {
            int spine = skeleton.FindBone("RIG_SpineA");
            if (spine >= 0) anchor = skeleton.ToGlobal(skeleton.GetBoneGlobalPose(spine).Origin) + Vector3.Up * CharacterViewer.StimCrossHeight;
        }
        return ExecutionPromptHidden.None;
    }

    /// <summary>Warfront: the Ork the press would take, recomputed at most 10 times a second; its place follows the crowd view every frame.</summary>
    ExecutionPromptHidden OrkPrompt(GameClient client, SimConfig config, PlayerState me, IReadOnlyList<PlayerState> others, IReadOnlyList<ExecutionRow> rows, out Vector3? anchor)
    {
        anchor = null;
        bool inBattle = _tfwState.War is { Phase: TfwRunPhase.Battle or TfwRunPhase.Pickup or TfwRunPhase.FinalAssault };
        bool chaos = ExecutionsChaosRun();
        var hidden = ExecutionPromptRules.Warfront(config, me, inBattle, chaos, ExecutionsState.OwnLastDoneTick, client.Tick, _tfwShown);
        if (hidden != ExecutionPromptHidden.None) { _execPickedOrk = 0; return hidden; }
        // X4b: a Chaos run's kinds, and in the finale's relay nobody's dot but the duelist's, over the Lord alone under the duel's gate (the server's WarfrontDuelGate).
        var kinds = ExecutionKindMap.Orks;
        ushort lordOnly = 0;
        if (chaos)
        {
            var (duel, lord) = ExecutionsDuelGateShown(me.PlayerId);
            if (duel && lord == 0) { _execPickedOrk = 0; return ExecutionPromptHidden.Duel; }
            kinds = duel ? _execChaosKindsLord ??= ExecutionKindMap.Chaos(ExecutionsChaosUnitShown, lord: true) : _execChaosKinds ??= ExecutionKindMap.Chaos(ExecutionsChaosUnitShown);
            lordOnly = lord;
            if (lordOnly != 0 && _execPickedOrk != 0 && _execPickedOrk != lordOnly) _execPickedOrk = 0;   // the relay began since the last pick
        }
        if (_execPromptThrottle.Due(_connectedFor))
        {
            ExecutionPromptRules.Gather(me, _tfwShown, _execNear);
            if (lordOnly != 0) _execNear.RemoveAll(e => e.Id != lordOnly);
            ExecutionPromptRules.Bystanders(config, me, others, _tfwShown, _execBystanders);
            _execReserved.Clear();
            foreach (var run in ExecutionsState.Live.Values) if (run.TargetKind == ExecutionTargetKind.Enemy && run.Target is > 0 and <= ushort.MaxValue) _execReserved.Add((ushort)run.Target);
            _execPickedOrk = ExecutionPromptRules.PickOrkVictim(me, me.Yaw, config, rows, client.Collision, _execNear, _execBystanders, _execReserved, ref _execChoices, kinds);
        }
        if (_execPickedOrk == 0) return ExecutionPromptHidden.NoFit;
        foreach (var e in _tfwShown)
            if (e.Id == _execPickedOrk && e.State != MusouEnemyState.Dying)
            {
                float over = chaos ? ExecutionPromptRules.ChaosMarkerHeight(config.MusouRules, e.Type) : MarkerOverOrk;   // X4b: over each Chaos body's top (C3's heights; the Lord x1.35)
                anchor = _gameSpace!.Transform * new Vector3(e.Position.X, e.Position.Y, e.Position.Z + over);
                _execPickedType = e.Type;
                return ExecutionPromptHidden.None;
            }
        _execPickedOrk = 0;
        return ExecutionPromptHidden.NoFit;
    }

    /// <summary>
    /// Whether this Warfront run fights Chaos (Chaos C2's renegade roster on the Ork type bytes): executions are refused there until X4b. The server's refusal reads the stage's
    /// <c>SimConfig.WarfrontFaction</c> (X4 phase 2); the client's config carries the army once the Hub names it (C3's latch, <c>WarfrontChaosTuning.Apply</c>), so the dot never promises a press the
    /// server refuses (X6 review X6-12, lead 40; wired at the series-37 integration).
    /// </summary>
    bool ExecutionsChaosRun()
    {
        bool chaos = false;
        WarfrontChaosArmyShown(ref chaos);   // WARFRONT-HOOK: the latched army (client/Extras/Warfront/Chaos/NetworkView.WarfrontChaosArmy.cs); without Warfront compiled, never Chaos
        return chaos;
    }

    /// <summary>Hook for Warfront (Chaos C3's latch): sets <paramref name="chaos"/> when the client's config names the Chaos army.</summary>
    partial void WarfrontChaosArmyShown(ref bool chaos);

    ExecutionKindMap? _execChaosKinds, _execChaosKindsLord;
    MusouEnemyType _execPickedType;

    /// <summary>The type of the enemy the dot is over (the bot press aid's log).</summary>
    internal MusouEnemyType ExecutionPickedType => _execPickedType;
    /// <summary>The enemy the dot is over (0: none).</summary>
    internal ushort ExecutionPickedEnemy => _execPickedOrk;

    /// <summary>The roster key of a Chaos run's type byte (Warfront's; null without Warfront compiled or for an Ork-only kind).</summary>
    string? ExecutionsChaosUnitShown(MusouEnemyType type)
    {
        string? key = null;
        WarfrontChaosUnitShown(type, ref key);   // WARFRONT-HOOK: the Chaos roster's key (client/Extras/Warfront/Chaos/NetworkView.WarfrontChaosArmy.cs)
        return key;
    }

    /// <summary>The finale duel's gate as the client's duel state reads it (X4b; without Warfront compiled: no duel).</summary>
    (bool Duel, ushort Lord) ExecutionsDuelGateShown(int me)
    {
        bool duel = false;
        ushort lord = 0;
        WarfrontDuelGateShown(me, ref duel, ref lord);   // WARFRONT-HOOK: the duel state (client/Extras/Warfront/Chaos/NetworkView.WarfrontChaosArmy.cs)
        return (duel, lord);
    }

    /// <summary>Hook for Warfront (Chaos C2's roster, X4b): the roster key of a Chaos run's enemy of <paramref name="type"/>.</summary>
    partial void WarfrontChaosUnitShown(MusouEnemyType type, ref string? key);

    /// <summary>Hook for Warfront (Chaos C5's duel state, X4b): <paramref name="duel"/> while the relay holds the battle, <paramref name="lord"/> the Lord's id when <paramref name="me"/> may execute him now.</summary>
    partial void WarfrontDuelGateShown(int me, ref bool duel, ref ushort lord);

    // ---- the overshield shell ----

    // Remember the source selected for drawing. X6 stages its next override after this frame draws the executions shell.
    bool _executionsOwnShellSelected;

    void ExecutionsShellFrame(SimConfig config, PlayerState me)
    {
        if (_client is not { } client) return;
        int own = client.PlayerId;
        float? ownFraction = ExecutionCameraMath.OwnShellFraction(config, me, AddedEquipmentOn, ExecutionX6ShellOverride);
        _executionsOwnShellSelected = ownFraction.HasValue;
        if (_local is not null) ShellFor(own, _local, ownFraction.GetValueOrDefault());
        foreach (var (id, character) in _remotes)
            ShellFor(id, character, _execOthers.TryGetValue(id, out var o) && o.Alive ? ExecutionsState.OvershieldOf(id) : 0f);
        if (_execShells.Count == 0) return;
        List<int>? gone = null;
        foreach (var (id, shell) in _execShells)
            if (!GodotObject.IsInstanceValid(shell.Root) || (id != own && !_remotes.ContainsKey(id))) (gone ??= new()).Add(id);
        if (gone is not null) foreach (var id in gone) { _execShells[id].Free(); _execShells.Remove(id); }
    }

    void ShellFor(int id, CharacterViewer character, float fraction)
    {
        _execShells.TryGetValue(id, out var shell);
        if (!(fraction > 0f))
        {
            if (shell is not null)
            {
                shell.Set(0f);
                shell.Free();
                _execShells.Remove(id);
            }
            return;
        }
        if (shell is not null && !shell.Matches(character)) { shell.Free(); _execShells.Remove(id); shell = null; }
        if (shell is null)
        {
            if (OvershieldShell.Attach(character) is not { } made) return;
            _execShells[id] = shell = made;
        }
        shell.Set(fraction);
    }
}

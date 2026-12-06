using System.Numerics;
using SmClient;
using SmSim;
using SmSim.Extras.Executions;

namespace SmNet.Tests.Extras.Executions;

/// <summary>
/// Executions X6: the own executor's prediction (client/Extras/Executions/ExecutionPrediction.cs) on a real <see cref="GameClient"/> over the loopback harness. The server's pin is X3's
/// (<c>World.ExecutionsPin</c>: <see cref="ExecutionTrack.Pose"/> on ticks StartTick + 1 to the end); where a test needs the server to pin, the client's reconcile is handed the server's pinned record
/// through <see cref="GameClient.ExtrasCarry"/> (the record the snapshot carries once X3 pins), so these tests stand on the shared track, not on X3's state machine.
/// </summary>
public class ExecutionPredictionTests
{
    static SimConfig Config(ContentExtras extras = ContentExtras.Executions) => new() { Extras = extras, ClassicExecutions = true };   // Classic as --classic-executions turns it on (off by default since 2026-12-06)

    static readonly ExecutionRow Row = ExecutionTestKit.Row("C1.chainsword", gap: 1.6f, seconds: 3f, kill: 1.5f, end: 2.8f);
    static readonly ExecutionRowSet Set = ExecutionRowSet.OfAll([Row]);
    static int Wire => Set.WireIndexOf(Row.Id);

    /// <summary>A run of <see cref="Row"/> for <paramref name="executor"/> started at <paramref name="start"/>: a 0.8 m slide over 8 ticks, then the clip's 0.7 m walk.</summary>
    static ExecutionRun Run(int executor, uint start, Vector3 from, float yaw = 0.4f) =>
        new(executor, ExecutionTargetKind.Player, 99, Wire, 1.6f, from, from + new Vector3(0.8f, 0f, 0f), yaw, 8, start, false);

    static (Harness H, GameClient C, ExecutionClientState S, ExecutionPrediction P) Connected(LinkConditions link, SimConfig? config = null)
    {
        config ??= Config();
        var h = new Harness(link, 3, 0, config);
        var c = h.AddClient(nonce: 1);
        var s = new ExecutionClientState();
        var p = new ExecutionPrediction(s, () => Set, () => c.Status == ClientStatus.Connected ? c.PlayerId : -1, config.TickRate);
        Assert.True(ExecutionPrediction.Install(c, config, p));
        h.Run(TimeSpan.FromSeconds(1.5));
        Assert.Equal(ClientStatus.Connected, c.Status);
        return (h, c, s, p);
    }

    /// <summary>The server's pinned own record (what X3's snapshots carry) for the reconcile: the track on the run's held ticks.</summary>
    static Func<PlayerState, uint, PlayerState> ServerPin(Func<ExecutionRun?> run, int rate) => (record, tick) =>
        run() is { } r && record.Alive && ExecutionPrediction.HoldsTick(r, ExecutionTrack.EndTick(r, Row, rate), tick) ? ExecutionPrediction.PinTo(record, r, Row, tick, rate) : record;

    [Fact]
    public void PredictedPinMatchesServerPin()
    {
        var (h, c, s, p) = Connected(new LinkConditions(TimeSpan.FromMilliseconds(40), TimeSpan.Zero, 0));
        int rate = h.Config.TickRate;
        var from = c.Predicted.Position;
        uint start = c.Tick + 3;   // the Start is known before its first held tick (a client far behind the server learns it this way)
        var run = Run(c.PlayerId, start, from);
        c.ExtrasCarry = ServerPin(() => run, rate);
        s.Start(run, 0);
        uint end = ExecutionTrack.EndTick(run, Row, rate);
        int compared = 0;
        uint seen = c.Tick;
        h.Run(TimeSpan.FromSeconds(3.5), after: () =>
        {
            if (c.Tick == seen) return;
            seen = c.Tick;
            if (!ExecutionPrediction.HoldsTick(run, end, c.Tick)) return;
            var pose = ExecutionTrack.Pose(run, Row, c.Tick, rate);
            Assert.True(Vector3.Distance(pose.Feet, c.Predicted.Position) < 1e-4f, $"tick {c.Tick}: predicted {c.Predicted.Position}, track {pose.Feet}");
            Assert.Equal(pose.Yaw, c.Predicted.Yaw, 5);
            Assert.Equal(Vector3.Zero, c.Predicted.Velocity);
            compared++;
        });
        Assert.True(compared > (int)(end - start) - 4, $"{compared} ticks compared of {end - start}");
        // The first held tick is the one after the start (the server's step that starts a run runs after that tick's pin).
        Assert.False(ExecutionPrediction.HoldsTick(run, end, start));
        Assert.True(ExecutionPrediction.HoldsTick(run, end, start + 1));
        Assert.True(ExecutionPrediction.HoldsTick(run, end, end));
        Assert.False(ExecutionPrediction.HoldsTick(run, end, end + 1));
    }

    [Fact]
    public void CorrectionOnStartIsReplayNotSnap()
    {
        var (h, c, s, p) = Connected(new LinkConditions(TimeSpan.FromMilliseconds(60), TimeSpan.Zero, 0));
        int rate = h.Config.TickRate;
        var from = c.Predicted.Position;
        uint start = c.Tick - 2;   // the server started it two ticks before the client's newest tick: the client predicted those unpinned
        var run = Run(c.PlayerId, start, from);
        c.ExtrasCarry = ServerPin(() => run, rate);   // the server pins from start + 1 whatever the client knows
        h.Run(TimeSpan.FromMilliseconds(120));        // the Start is still on its way: the client predicts free (no speculative pin)
        Assert.Equal(0, p.Pins);
        s.Start(run, 0);                              // the Start arrives
        var corrections = new List<float>();
        int serial = c.CorrectionSerial;
        uint end = ExecutionTrack.EndTick(run, Row, rate);
        h.Run(TimeSpan.FromSeconds(1.5), after: () =>
        {
            if (c.CorrectionSerial == serial) return;
            serial = c.CorrectionSerial;
            corrections.Add(c.LastCorrection.Length());
            if (ExecutionPrediction.HoldsTick(run, end, c.Tick))
                Assert.True(Vector3.Distance(ExecutionTrack.Pose(run, Row, c.Tick, rate).Feet, c.Predicted.Position) < 1e-4f, $"tick {c.Tick}: the replay left the prediction off the track");
        });
        Assert.True(corrections.Count > 10, $"{corrections.Count} reconciles");
        Assert.True(p.Pins > 0);
        // After the replay that took the Start in, the prediction and the server agree: no rubber band.
        Assert.All(corrections.Skip(1), x => Assert.True(x < 0.05f, $"a correction of {x:F3} m after the Start"));
    }

    [Fact]
    public void LockedPredictedInputHasNoButtons()
    {
        var state = new ExecutionClientState();
        var p = new ExecutionPrediction(state, () => Set, () => 4, 30);
        var run = Run(4, 100, Vector3.Zero);
        state.Start(run, 0);
        var raw = new PlayerInput(101, 1f, -0.5f, 1.25f, InputButtons.Fire | InputButtons.Execute | InputButtons.Jump | InputButtons.Melee) { Pitch = 0.3f };
        var locked = p.Input(raw, 101);
        Assert.Equal(InputButtons.None, locked.Buttons);
        Assert.Equal(0f, locked.MoveX);
        Assert.Equal(0f, locked.MoveY);
        Assert.Equal(raw.Yaw, locked.Yaw);
        Assert.Equal(raw.Pitch, locked.Pitch);
        Assert.Equal(raw, p.Input(raw with { Tick = 100 }, 100) with { Tick = 101 });   // the start tick itself is free
        uint end = ExecutionTrack.EndTick(run, Row, 30);
        Assert.Equal(raw, p.Input(raw, end + 1));                                          // after the end: free
        Assert.Equal(InputButtons.None, p.Input(raw, end).Buttons);                       // the end tick is held
        Assert.Equal(2, p.LockedSteps);
        // Another player's run never locks the own input.
        var other = new ExecutionPrediction(state, () => Set, () => 5, 30);
        Assert.Equal(raw, other.Input(raw, 110));
    }

    /// <summary>X6 review X6-10: the Execute presses the marker spends its offer on: rising edges on newly predicted ticks only (replays of older ticks and a held key are not presses).</summary>
    [Fact]
    public void ExecutePressesCountRisingEdgesOnce()
    {
        var p = new ExecutionPrediction(new ExecutionClientState(), () => Set, () => 4, 30);
        var up = new PlayerInput(1, 0f, 0f, 0f, InputButtons.None);
        var down = up with { Buttons = InputButtons.Execute };
        p.Input(up, 10);
        p.Input(down, 11);
        p.Input(down, 12);                  // held
        Assert.Equal(1, p.Presses);
        p.Input(down, 11);                  // a replay of an older tick
        p.Input(up, 12);
        Assert.Equal(1, p.Presses);
        p.Input(up, 13);
        p.Input(down, 14);
        Assert.Equal(2, p.Presses);
    }

    [Fact]
    public void StoredInputStaysRaw()
    {
        var (h, c, s, p) = Connected(LinkConditions.Perfect);
        int rate = h.Config.TickRate;
        var from = c.Predicted.Position;
        var serverFrom = h.Server.World.Players[c.PlayerId].Position;
        var run = Run(c.PlayerId, c.Tick, from);
        s.Start(run, 0);
        // The player pushes the stick through the move: the prediction holds it on the track, the input sent is raw (this harness's server has no lock: it walks).
        h.Run(TimeSpan.FromSeconds(1.2), input: (_, t) => new PlayerInput(t, 0f, 1f, 0f, InputButtons.None));
        var server = h.Server.World.Players[c.PlayerId].Position;
        Assert.True(Vector3.Distance(server, serverFrom) > 1f, $"the server's player moved {Vector3.Distance(server, serverFrom):F2} m: the stick reached it");
        var pose = ExecutionTrack.Pose(run, Row, c.Tick, rate);
        Assert.True(Vector3.Distance(pose.Feet, c.Predicted.Position) < 1e-4f, $"predicted {c.Predicted.Position}, track {pose.Feet}");
        Assert.True(p.LockedSteps > 0);
    }

    [Fact]
    public void NoDelegatesWithoutFlag()
    {
        foreach (var extras in new[] { ContentExtras.None, ContentExtras.Musou, ContentExtras.All & ~ContentExtras.Executions })
        {
            var config = Config(extras);
            var h = new Harness(LinkConditions.Perfect, 1, 0, config);
            var c = h.AddClient(nonce: 2);
            c.ExtrasPin = (st, _) => st;   // left over from before: cleared
            var p = new ExecutionPrediction(new ExecutionClientState(), () => Set, () => c.PlayerId, config.TickRate);
            Assert.False(ExecutionPrediction.Install(c, config, p));
            Assert.Null(c.ExtrasPredictInput);
            Assert.Null(c.ExtrasPin);
        }
        {
            // Classic Extended with Classic executions off (the default since 2026-12-06): no delegates either
            var off = Config(ContentExtras.All) with { ClassicExecutions = false };
            var c = new Harness(LinkConditions.Perfect, 1, 0, off).AddClient(nonce: 4);
            Assert.False(ExecutionPrediction.Install(c, off, new ExecutionPrediction(new ExecutionClientState(), () => Set, () => c.PlayerId, off.TickRate)));
            Assert.Null(c.ExtrasPredictInput);
        }
        var on = Config();
        var client = new Harness(LinkConditions.Perfect, 1, 0, on).AddClient(nonce: 3);
        Assert.True(ExecutionPrediction.Install(client, on, new ExecutionPrediction(new ExecutionClientState(), () => Set, () => 1, on.TickRate)));
        Assert.NotNull(client.ExtrasPredictInput);
        Assert.NotNull(client.ExtrasPin);
        ExecutionPrediction.Uninstall(client);
        Assert.Null(client.ExtrasPredictInput);
        Assert.Null(client.ExtrasPin);
    }

    [Fact]
    public void EndedRunPinsUpToItsEndAndMissingRowPinsToTheOrigin()
    {
        var state = new ExecutionClientState();
        var p = new ExecutionPrediction(state, () => Set, () => 4, 30);
        var run = Run(4, 100, Vector3.Zero);
        state.Start(run, 0);
        state.Apply(SmNet.Extras.Executions.ExecutionWire.Encode(new SmNet.Extras.Executions.ExecutionEnd(120, 4, ExecutionEndReason.Invalid)), 0.1, 4);
        var s = new PlayerState(4, new Vector3(9f, 9f, 0f), Vector3.One, 0f, false) { Alive = true };
        Assert.Equal(ExecutionTrack.Pose(run, Row, 115, 30).Feet, p.Pin(s, 115).Position);   // an unacknowledged tick the server pinned before the End
        Assert.Equal(ExecutionTrack.Pose(run, Row, 120, 30).Feet, p.Pin(s, 120).Position);
        Assert.Equal(s, p.Pin(s, 121));                                                          // after the End: free
        Assert.Equal(s with { Alive = false }, p.Pin(s with { Alive = false }, 110));             // a dead state is never pinned
        // A row this install lacks (X3: the server's run still plays): locked and pinned to the Start's origin and yaw, until the End or at most 12 s.
        var lacking = new ExecutionPrediction(state, () => ExecutionRowSet.Empty, () => 4, 30);
        var later = run with { StartTick = 200 };
        state.Start(later, 1.0);
        var pinned = lacking.Pin(s, 205);
        Assert.Equal(later.Origin, pinned.Position);
        Assert.Equal(later.Yaw, pinned.Yaw);
        Assert.Equal(Vector3.Zero, pinned.Velocity);
        Assert.Equal(InputButtons.None, lacking.Input(new PlayerInput(205, 1f, 1f, 0f, InputButtons.Fire), 205).Buttons);
        uint cap = 200 + (uint)(ExecutionPrediction.UnknownRowSeconds * 30);
        Assert.Equal(later.Origin, lacking.Pin(s, cap).Position);
        Assert.Equal(s, lacking.Pin(s, cap + 1));                                                 // no End heard: over at the cap
        Assert.Equal(ExecutionTrack.Pose(later, Row, 205, 30).Feet, p.Pin(s, 205).Position);      // with the row: the track
    }

    [Fact]
    public void StartTickIsDisarmedAndHeldTicksPinnedDisarmed()
    {
        var state = new ExecutionClientState();
        var p = new ExecutionPrediction(state, () => Set, () => 4, 30);
        var run = Run(4, 100, Vector3.Zero);
        state.Start(run, 0);
        var swinging = new PlayerState(4, new Vector3(9f, 9f, 0f), Vector3.One, 0f, true) { Alive = true, MeleeStep = 2, MeleeTime = 0.3f, MeleeQueued = true, Charging = true, ChargeTime = 1f };
        var atStart = p.Pin(swinging, 100);   // as the server: disarmed when the run starts, not moved (the first pinned tick is the next)
        Assert.Equal(swinging.Position, atStart.Position);
        Assert.Equal(ExecutionTrack.Disarm(swinging, ventAnywhere: true), atStart);
        Assert.Equal(0, atStart.MeleeStep);
        Assert.False(atStart.Charging);
        Assert.Equal(ExecutionTrack.Pin(swinging, run, Row, 101, 30, ventAnywhere: true), p.Pin(swinging, 101));   // the shared pin: track and disarm
        Assert.Equal(1, p.Disarms);
        Assert.Equal(swinging, p.Pin(swinging, 99));
    }

    [Fact]
    public void RunExpiresAtItsOwnEndTickWhenEveryEndIsLost()
    {
        var state = new ExecutionClientState();
        var p = new ExecutionPrediction(state, () => Set, () => 4, 30);
        var run = Run(4, 100, Vector3.Zero);
        state.Start(run, 0);
        uint end = ExecutionTrack.EndTick(run, Row, 30);
        Assert.True(state.TryLive(4, out _));   // no End came
        Assert.True(p.Playing(run, end));
        Assert.False(p.Playing(run, end + 1));
        var s = new PlayerState(4, new Vector3(9f, 9f, 0f), Vector3.One, 0f, false) { Alive = true };
        Assert.Equal(s, p.Pin(s, end + 1));
        Assert.Equal(InputButtons.Fire, p.Input(new PlayerInput(end + 1, 0f, 0f, 0f, InputButtons.Fire), end + 1).Buttons);
    }
}

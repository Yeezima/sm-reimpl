using SmNet;
using SmServer;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M2-A (evidence PRED, the deterministic form review 3 asked for): on a loopback <c>--dev-tools</c> match a client moves and charges a weapon on scripted inputs; an edit of a value
/// that moves the player (the charge stage's move speed) is sent through the gate, and after the first round trip that brings the set to the client the prediction is never corrected: every
/// snapshot the client compares has a reconcile distance of zero (below 0.1 mm). The control: the same run with the client kept off the set (its prediction plays the old speed) is corrected.
/// Synthetic config only.
/// </summary>
public class TuningPredictionTests(ITestOutputHelper output)
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);

    static readonly WeaponSpec Charger = ChargeTests.Las with { Name = "test_charger", ClipSize = 500, ReserveSize = 2000 };

    static readonly SimConfig Config = TuningEmptyTests.Duel with
    {
        Weapons = [Charger],
        Classes = [new ClassLoadout("test", 0, -1, SimConfig.PlaceholderMeleeSteps) { PrimaryChoices = [0] }],
    };

    /// <summary>Forward and a slow turn; the trigger held 40 ticks, released 10 (the charge's first stage slows the player while held).</summary>
    static PlayerInput Script(int client, uint tick) =>
        new(tick, 1f, 0f, MathF.Sin(tick * 0.01f) * 0.5f, tick % 50 < 40 ? InputButtons.Fire : InputButtons.None);

    (Harness H, float Speed) Run(bool syncClient)
    {
        var options = new ServerOptions { DevTools = new DevToolsSetup(System.Net.IPAddress.Loopback, null) };
        var h = new Harness(Link, seed: 23, 0, Config, options);
        var client = h.AddClient(nonce: 731);
        var editor = h.AddClient(nonce: 732);
        h.Run(TimeSpan.FromSeconds(2.0), Script);
        var row = TuneCatalog.Default.Find("weapon/{target}/charge1_move_speed")!;
        var entry = new TuneEntry(row.Id, 0, TuneEntry.BaseVariant, 0.3f);
        if (syncClient) editor.SendTuneEdit(DevTuneOp.Apply, [entry]);
        else h.Server.SetTuning(TuningSet.FromEntries([entry]));   // the server alone: the clients' copies are then put back below
        var started = h.Clock.Now;
        // the first round trip: until the client plays the server's set (the control's client is held off it)
        h.Run(TimeSpan.FromMilliseconds(300), Script, () =>
        {
            if (!syncClient && !client.LiveTuning.IsEmpty)
                typeof(GameClient).GetMethod("PlayTuning", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(client, [TuningSet.Empty]);
        });
        Assert.Equal(0.3f, h.Server.World.Config.Weapons[0].Charge!.Stages[0].MoveSpeedMultiplier);
        if (syncClient) Assert.True(client.TuneInSync && client.LiveTuning == h.Server.LiveTuning);
        int from = client.CorrectionErrors.Count;
        var before = h.Server.World.Players[client.PlayerId].Position;
        h.Run(TimeSpan.FromSeconds(3.0), Script, () =>
        {
            if (!syncClient && !client.LiveTuning.IsEmpty)
                typeof(GameClient).GetMethod("PlayTuning", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(client, [TuningSet.Empty]);
        });
        float moved = System.Numerics.Vector3.Distance(before, h.Server.World.Players[client.PlayerId].Position);
        var after = client.CorrectionErrors.Skip(from).ToList();
        output.WriteLine($"sync {syncClient}: {after.Count} snapshots after the first round trip ({(h.Clock.Now - started).TotalSeconds:F2} s), max reconcile {after.DefaultIfEmpty().Max():F5} m, moved {moved:F2} m");
        return (h, after.DefaultIfEmpty().Max());
    }

    [Fact]
    public void After_the_first_round_trip_an_edit_that_moves_the_player_needs_no_prediction_correction()
    {
        var (h, max) = Run(syncClient: true);
        var client = h.Clients[0];
        Assert.True(client.CorrectionErrors.Count > 100);
        Assert.True(max < 1e-4f, $"max reconcile distance {max} m after the sync");
        Assert.Equal(h.Server.LiveTuning, h.Clients[1].LiveTuning);
    }

    [Fact]
    public void The_control_a_client_kept_off_the_set_is_corrected()
    {
        var (_, max) = Run(syncClient: false);
        Assert.True(max > 1e-3f, $"max reconcile distance {max} m: the edit should move the player");
    }
}

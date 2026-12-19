using System.Net;
using SmNet;
using SmServer;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M1-T2 (protocol 101): the live tuning set's wire messages, the developer-tools gate on them, an edit reaching the server's world and every client's and bot's config, the beacon's
/// resync, a late joiner, the join hash (a Hello after edits is still taken), Musou Mode and Warfront refusing it, and a new Challenge starting with no set. Synthetic configs only.
/// </summary>
public class TuningNetTests
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);
    const ushort Health = 1, HealthRegenDelay = 2, ArmourRegenRate = 6, RespawnMirror = 100;
    const ushort G = TuneEntry.GlobalTarget;
    const byte B = TuneEntry.BaseVariant;

    static TuneEntry E(ushort row, float value) => new(row, G, B, value);

    static Harness Make(bool tools = true, int clients = 1, SimConfig? config = null, IPAddress? bind = null)
    {
        var options = new ServerOptions { DevTools = tools ? new DevToolsSetup(bind ?? IPAddress.Loopback, null) : null };
        var h = new Harness(Link, seed: 11, 0, config ?? new SimConfig(), options);
        for (int i = 0; i < clients; i++) h.AddClient(nonce: (uint)(700 + i));
        return h;
    }

    static void Settle(Harness h, double seconds = 1.5) => h.Run(TimeSpan.FromSeconds(seconds));

    // ---- the wire ----

    [Fact]
    public void The_tuning_messages_round_trip_and_refuse_nonsense()
    {
        TuneEntry[] entries = [E(Health, 250f), new(7, 3, 0, -1.5f), new(0x8001, 0, B, 0f)];
        var edit = Assert.IsType<DevTuneEdit>(Protocol.Read(Protocol.Write(new DevTuneEdit(42u, DevTuneOp.Apply, entries))));
        Assert.Equal((42u, DevTuneOp.Apply), (edit.Session, edit.Op));
        Assert.Equal(entries, edit.Entries);
        var sync = Assert.IsType<DevTuneSync>(Protocol.Read(Protocol.Write(new DevTuneSync(0xDEADBEEF, 1, 3, entries))));
        Assert.Equal((0xDEADBEEFu, 1, 3), (sync.Hash, sync.Chunk, sync.Chunks));
        Assert.Equal(entries, sync.Entries);
        Assert.IsType<DevTuneSync>(Protocol.Read(Protocol.Write(new DevTuneSync(1u, 0, 0, []))));   // a beacon
        // 9 bytes an entry, the kind and the header: 100 entries fit one datagram
        Assert.Equal(1 + 4 + 1 + 1 + 9 * Protocol.MaxTuneEntries, Protocol.Write(new DevTuneEdit(1u, DevTuneOp.Apply, Enumerable.Repeat(E(Health, 2f), Protocol.MaxTuneEntries).ToList())).Length);
        // refused: an unknown op, reset-all with entries, a non-finite value, the reserved row, a chunk past the count, a beacon with entries
        Assert.Null(Protocol.Read(Protocol.Write(new DevTuneEdit(1u, (DevTuneOp)9, []))));
        Assert.Null(Protocol.Read(Protocol.Write(new DevTuneEdit(1u, DevTuneOp.ResetAll, entries))));
        Assert.Null(Protocol.Read(Protocol.Write(new DevTuneEdit(1u, DevTuneOp.Apply, [E(Health, float.NaN)]))));
        Assert.Null(Protocol.Read(Protocol.Write(new DevTuneEdit(1u, DevTuneOp.Apply, [E(TuneEntry.NoRow, 1f)]))));
        Assert.Null(Protocol.Read(Protocol.Write(new DevTuneSync(1u, 3, 3, []))));
        Assert.Null(Protocol.Read(Protocol.Write(new DevTuneSync(1u, 0, 0, entries))));
        var cmd = Assert.IsType<DevCommand>(Protocol.Read(Protocol.Write(new DevCommand(5u, DevCommandKind.TuneSync, 0, true))));
        Assert.Equal(DevCommandKind.TuneSync, cmd.Kind);
        Assert.Equal(101, Protocol.Version);   // tuning-panel M1 (DevTuneEdit 30, DevTuneSync 31, DevCommandKind.TuneSync 21)
    }

    [Fact]
    public void A_set_of_hundreds_of_entries_is_chunked_and_put_back_together_in_any_order()
    {
        var set = TuningSet.FromEntries(Enumerable.Range(0, 250).Select(i => new TuneEntry((ushort)(1 + i / 50), (ushort)(i % 50), B, i * 0.5f)));
        var chunks = Protocol.TuneSyncChunks(set)!;
        Assert.Equal(3, chunks.Count);
        Assert.All(chunks, c => Assert.True(c.Entries.Count <= Protocol.MaxTuneEntries));
        Assert.All(chunks, c => Assert.True(Protocol.Write(c).Length <= UdpServerTransport.MaxPacket));
        var assembler = new TuneSyncAssembler();
        var wire = chunks.Select(c => Assert.IsType<DevTuneSync>(Protocol.Read(Protocol.Write(c)))).ToList();
        Assert.False(assembler.Take(wire[2], out _));
        Assert.False(assembler.Take(new DevTuneSync(0x1234, 0, 2, [E(Health, 9f)]), out _));   // a chunk of another set starts over
        Assert.False(assembler.Take(wire[2], out _));
        Assert.False(assembler.Take(wire[0], out _));
        Assert.True(assembler.Take(wire[1], out var back));
        Assert.Equal(set, back);
        // an empty set is one chunk with none; too many entries is no sync at all
        Assert.Single(Protocol.TuneSyncChunks(TuningSet.Empty)!);
        Assert.True(new TuneSyncAssembler().Take(Protocol.TuneSyncChunks(TuningSet.Empty)![0], out var empty) && empty.IsEmpty);
        var huge = TuningSet.FromEntries(Enumerable.Range(0, Protocol.MaxTuneEntries * Protocol.MaxTuneChunks + 1).Select(i => new TuneEntry((ushort)(1 + i / 1000), (ushort)(i % 1000), B, 1f)));
        Assert.Null(Protocol.TuneSyncChunks(huge));
        // a set whose chunks do not give the announced hash is dropped
        Assert.False(new TuneSyncAssembler().Take(new DevTuneSync(0xBAD, 0, 1, [E(Health, 9f)]), out _));
        // edits split per datagram
        Assert.Equal(3, Protocol.TuneEditMessages(1u, DevTuneOp.Apply, set.Entries).Count);
        Assert.Single(Protocol.TuneEditMessages(1u, DevTuneOp.ResetAll, set.Entries));
    }

    // ---- the gate ----

    [Fact]
    public void A_server_without_the_tools_ignores_edits_and_sends_no_beacon()
    {
        var h = Make(tools: false);
        Settle(h);
        var client = h.Clients[0];
        Assert.True(client.SendTuneEdit(DevTuneOp.Apply, [E(Health, 321f)]));
        Settle(h);
        Assert.True(h.Server.LiveTuning.IsEmpty);
        Assert.Same(h.Server.World.JoinConfig, h.Server.World.Config);
        Assert.False(client.TuneAnnounced);
        Assert.Equal(0, client.TuneSyncs);
    }

    [Fact]
    public void A_server_bound_to_a_non_loopback_address_ignores_edits_even_with_the_switch()
    {
        var h = Make(bind: IPAddress.Parse("192.168.1.20"));
        Settle(h);
        h.Clients[0].SendTuneEdit(DevTuneOp.Apply, [E(Health, 321f)]);
        Settle(h);
        Assert.True(h.Server.LiveTuning.IsEmpty);
        Assert.False(h.Clients[0].TuneAnnounced);
    }

    [Fact]
    public void A_bot_and_a_spectator_cannot_edit_but_the_bot_plays_by_the_set()
    {
        var h = Make(clients: 0);
        var bot = h.AddClient(nonce: 801, options: new ClientOptions { Bot = true });
        var watcher = h.AddClient(nonce: 802, options: new ClientOptions { Observer = true });
        Settle(h, 2.0);
        Assert.True(bot.SendTuneEdit(DevTuneOp.Apply, [E(Health, 321f)]));
        Assert.False(watcher.SendTuneEdit(DevTuneOp.Apply, [E(Health, 322f)]));   // an observer's client refuses to send
        Settle(h, 1.5);
        Assert.True(h.Server.LiveTuning.IsEmpty);
        var human = h.AddClient(nonce: 803);
        Settle(h, 2.0);
        human.SendTuneEdit(DevTuneOp.Apply, [E(Health, 321f)]);
        Settle(h, 1.5);
        Assert.Equal(321f, h.Server.World.Config.HealthMax);   // a player still can
        Assert.Equal(321f, bot.Config.HealthMax);              // and the bot predicts with it
        Assert.True(bot.TuneInSync);
        Assert.True(watcher.TuneInSync);                       // M2 (review N3): a spectator is sent the set (read-only) ...
        Assert.Equal(321f, watcher.Config.HealthMax);          // ... and shows it
    }

    [Fact]
    public void A_spectator_gets_the_set_and_the_beacon_and_a_late_spectator_asks_for_it_but_neither_edits()
    {
        var h = Make();
        var watcher = h.AddClient(nonce: 811, options: new ClientOptions { Observer = true });
        Settle(h, 2.0);
        Assert.True(watcher.TuneAnnounced);                    // the beacon reaches a spectator (review N3)
        h.Clients[0].SendTuneEdit(DevTuneOp.Apply, [E(Health, 275f), E(ArmourRegenRate, 9f)]);
        Settle(h, 1.5);
        Assert.Equal(h.Server.LiveTuning, watcher.LiveTuning);
        Assert.True(watcher.TuneInSync);
        Assert.Equal(275f, watcher.Config.HealthMax);
        var late = h.AddClient(nonce: 812, options: new ClientOptions { Observer = true });
        Settle(h, 3.5);
        Assert.Equal(h.Server.LiveTuning, late.LiveTuning);    // a late spectator asks after the beacon and is answered
        Assert.True(late.TuneInSync);
        Assert.False(watcher.SendTuneEdit(DevTuneOp.ResetAll, []));   // still never an editor
        Settle(h, 1.0);
        Assert.Equal(2, h.Server.LiveTuning.Count);
    }

    [Fact]
    public void Edits_beyond_the_burst_are_refused_as_too_fast()
    {
        var h = Make();
        Settle(h, 2.0);
        var client = h.Clients[0];
        float[] values = Enumerable.Range(0, 80).Select(i => 400f + i).ToArray();
        foreach (var v in values) client.SendTuneEdit(DevTuneOp.Apply, [E(Health, v)]);
        Settle(h, 0.2);
        float now = h.Server.World.Config.HealthMax;
        Assert.NotEqual(values[^1], now);   // the last ones were dropped
        Assert.InRange(now, values[(int)GameServer.TuneEditBurst - 1], values[(int)GameServer.TuneEditBurst + 1]);
        Assert.Equal(DevNote.TooFast, client.Dev!.Note);
    }

    [Fact]
    public void A_non_loopback_requester_on_a_dev_server_cannot_edit_ask_or_receive_the_set()
    {
        var h = Make();   // a loopback --dev-tools server with one loopback player
        var remote = new GameClient(new SimConfig(), Harness.Fingerprint, h.Net.Connect(new IPEndPoint(IPAddress.Parse("10.0.0.5"), 4000)), h.Clock, null, nonce: 760);
        h.Clients.Add(remote);
        Settle(h, 2.0);
        Assert.Equal(ClientStatus.Connected, remote.Status);
        Assert.True(h.Clients[0].TuneAnnounced);   // the loopback player gets the beacon
        Assert.False(remote.TuneAnnounced);       // the remote one gets no beacon
        // its edit is ignored
        Assert.True(remote.SendTuneEdit(DevTuneOp.Apply, [E(Health, 321f)]));
        Settle(h, 1.0);
        Assert.True(h.Server.LiveTuning.IsEmpty);
        // a loopback edit is sent to the loopback player only
        h.Clients[0].SendTuneEdit(DevTuneOp.Apply, [E(Health, 333f)]);
        Settle(h, 1.0);
        Assert.Equal(333f, h.Clients[0].Config.HealthMax);
        Assert.Equal(0, remote.TuneSyncs);
        Assert.NotEqual(333f, remote.Config.HealthMax);
        // its sync request (forced past the client) is not answered
        Assert.True(remote.SendDevCommand(DevCommandKind.TuneSync, 0, true));
        Settle(h, 1.5);
        Assert.Equal(0, remote.TuneSyncs);
        Assert.False(remote.TuneAnnounced);
    }

    // ---- live apply and agreement ----

    [Fact]
    public void An_edit_through_the_gate_reaches_the_server_and_every_client_and_resets_undo_it()
    {
        var h = Make(clients: 2);
        Settle(h, 2.0);
        Assert.All(h.Clients, c => Assert.True(c.TuneInSync));   // the empty set everywhere: the beacons agree
        var join = h.Server.World.JoinConfig;
        h.Clients[0].SendTuneEdit(DevTuneOp.Apply, [E(Health, 321f), E(HealthRegenDelay, 7.25f), E(ArmourRegenRate, 12f)]);
        Settle(h, 1.5);
        var server = h.Server.World.Config;
        Assert.Equal((321f, 7.25f, 12f), (server.HealthMax, server.HealthRegenDelay, server.ShieldRegenRate));
        Assert.Equal(3, h.Server.LiveTuning.Count);
        Assert.Same(join, h.Server.World.JoinConfig);
        Assert.Equal(join.Hash(), h.Server.World.JoinConfig.Hash());   // the handshake hash did not move
        foreach (var c in h.Clients)
        {
            Assert.Equal(h.Server.LiveTuning, c.LiveTuning);
            Assert.True(c.TuneInSync);
            Assert.Equal((321f, 7.25f, 12f), (c.Config.HealthMax, c.Config.HealthRegenDelay, c.Config.ShieldRegenRate));
            Assert.Equal(join.HealthMax, c.TuneJoinConfig.HealthMax);
        }
        h.Clients[1].SendTuneEdit(DevTuneOp.ResetEntries, [E(HealthRegenDelay, 0f)]);
        Settle(h, 1.5);
        Assert.Equal(join.HealthRegenDelay, h.Server.World.Config.HealthRegenDelay);
        Assert.Equal(2, h.Server.LiveTuning.Count);
        Assert.All(h.Clients, c => Assert.Equal(join.HealthRegenDelay, c.Config.HealthRegenDelay));
        h.Clients[1].SendTuneEdit(DevTuneOp.ResetAll, []);
        Settle(h, 1.5);
        Assert.True(h.Server.LiveTuning.IsEmpty);
        Assert.Same(join, h.Server.World.Config);
        Assert.All(h.Clients, c => { Assert.True(c.LiveTuning.IsEmpty); Assert.Equal(join.HealthMax, c.Config.HealthMax); Assert.True(c.TuneInSync); });
    }

    [Fact]
    public void A_refused_entry_is_skipped_and_the_rest_of_the_batch_applies()
    {
        var h = Make();
        Settle(h, 2.0);
        var client = h.Clients[0];
        client.SendTuneEdit(DevTuneOp.Apply, [E(Health, 0f), E(HealthRegenDelay, 3f), E(RespawnMirror, 1f), E(999, 1f)]);   // health below 1, a read-only mirror, an unknown row
        Settle(h, 1.0);
        Assert.Equal(3f, h.Server.World.Config.HealthRegenDelay);
        Assert.Equal(h.Server.World.JoinConfig.HealthMax, h.Server.World.Config.HealthMax);
        Assert.Single(h.Server.LiveTuning.Entries);
        Assert.Equal(DevNote.BadValue, client.Dev!.Note);
        Assert.Contains("refused", client.Dev.Text);
    }

    [Fact]
    public void A_refused_edit_keeps_the_earlier_values_in_force_and_names_every_dropped_slot()
    {
        // review P3: fall-off start 210 and end 220 are in force (the rifle's original end is 200); an end of 205 is refused and the start stays
        var h = Make(config: TuningWeaponsTests.Armoury);
        Settle(h, 2.0);
        var client = h.Clients[0];
        ushort start = TuneCatalog.Default.Find("weapon/{target}/falloff_start")!.Id, end = TuneCatalog.Default.Find("weapon/{target}/falloff_end")!.Id;
        TuneEntry W(ushort row, float v) => new(row, 0, B, v);
        client.SendTuneEdit(DevTuneOp.Apply, [W(start, 210f), W(end, 220f)]);
        Settle(h, 1.0);
        Assert.Equal((210f, 220f), (h.Server.World.Config.Weapons[0].FallOffStart, h.Server.World.Config.Weapons[0].FallOffEnd));
        client.SendTuneEdit(DevTuneOp.Apply, [W(end, 205f)]);
        Settle(h, 1.0);
        Assert.Equal((210f, 220f), (h.Server.World.Config.Weapons[0].FallOffStart, h.Server.World.Config.Weapons[0].FallOffEnd));   // only the new value refused
        Assert.Equal(2, h.Server.LiveTuning.Count);
        Assert.Equal(DevNote.BadValue, client.Dev!.Note);
        Assert.Contains("falloff_end", client.Dev.Text);
        // a reset of the end would leave the start above the original end: refused too, and said so
        client.SendTuneEdit(DevTuneOp.ResetEntries, [W(end, 0f)]);
        Settle(h, 1.0);
        Assert.Equal((210f, 220f), (h.Server.World.Config.Weapons[0].FallOffStart, h.Server.World.Config.Weapons[0].FallOffEnd));
        Assert.Equal(DevNote.BadValue, client.Dev!.Note);
        Assert.Contains("falloff_end", client.Dev.Text);
        // an out-of-range value for a slot in force keeps the slot's value in force, not the original
        client.SendTuneEdit(DevTuneOp.Apply, [W(end, -5f)]);
        Settle(h, 1.0);
        Assert.Equal(220f, h.Server.World.Config.Weapons[0].FallOffEnd);
        Assert.All(h.Clients, c => Assert.Equal(h.Server.LiveTuning, c.LiveTuning));
    }

    [Fact]
    public void An_edit_changes_what_the_servers_simulation_does_on_the_next_spawn()
    {
        var h = Make();
        Settle(h, 1.5);
        var client = h.Clients[0];
        client.SendTuneEdit(DevTuneOp.Apply, [E(Health, 333f)]);
        Settle(h, 0.5);
        client.SendDevCommand(DevCommandKind.KillMe, 0, true);
        Settle(h, h.Server.World.Config.RespawnTime + 2.0);
        Assert.Equal(333f, h.Server.World.Players[client.PlayerId].Health);
        Assert.Equal(333f, client.Predicted.Health);   // the prediction spawns with it too
    }

    [Fact]
    public void A_client_whose_set_drifted_is_given_the_servers_again_by_the_beacon()
    {
        var h = Make();
        Settle(h, 2.0);
        var client = h.Clients[0];
        client.SendTuneEdit(DevTuneOp.Apply, [E(Health, 321f)]);
        Settle(h, 1.5);
        Assert.True(client.TuneInSync);
        int syncs = client.TuneSyncs;
        // a lost sync: the client plays something else
        typeof(GameClient).GetMethod("PlayTuning", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(client, [TuningSet.FromEntries([E(Health, 50f)])]);
        Assert.Equal(50f, client.Config.HealthMax);
        Assert.False(client.TuneInSync);
        Settle(h, 2.5);
        Assert.True(client.TuneInSync);
        Assert.Equal(321f, client.Config.HealthMax);
        Assert.True(client.TuneSyncs > syncs + 1);
    }

    [Fact]
    public void A_late_joiner_and_a_late_bot_get_the_set_within_about_a_second()
    {
        var h = Make();
        Settle(h, 2.0);
        h.Clients[0].SendTuneEdit(DevTuneOp.Apply, [E(Health, 321f), E(ArmourRegenRate, 12f)]);
        Settle(h, 1.0);
        var late = h.AddClient(nonce: 901);
        var lateBot = h.AddClient(nonce: 902, options: new ClientOptions { Bot = true });
        Settle(h, 3.5);
        foreach (var c in new[] { late, lateBot })
        {
            Assert.Equal(ClientStatus.Connected, c.Status);   // the Hello after edits was taken (join hash)
            Assert.True(c.TuneInSync);
            Assert.Equal(321f, c.Config.HealthMax);
            Assert.Equal(h.Server.LiveTuning, c.LiveTuning);
        }
    }

    [Fact]
    public void A_hello_after_edits_is_checked_against_the_join_config()
    {
        var h = Make(clients: 0);
        h.Server.World.DevSetTuning(TuningSet.FromEntries([E(Health, 321f)]));
        Assert.NotEqual(h.Server.World.JoinConfig.Hash(), h.Server.World.Config.Hash());
        var joiner = h.AddClient(nonce: 950);
        Settle(h, 2.0);
        Assert.Equal(ClientStatus.Connected, joiner.Status);
    }

    // ---- modes ----

    [Fact]
    public void Musou_Mode_refuses_edits_and_gets_no_beacon()
    {
        if (!ContentExtras.Compiled) return;   // a build without added content has no Musou Mode
        var h = Make(config: new SimConfig { Extras = ContentExtras.Musou });
        Settle(h, 2.5);
        var client = h.Clients[0];
        Assert.Equal(ClientStatus.Connected, client.Status);
        client.SendTuneEdit(DevTuneOp.Apply, [E(Health, 321f)]);
        Settle(h, 1.0);
        Assert.True(h.Server.LiveTuning.IsEmpty);
        Assert.Same(h.Server.World.JoinConfig, h.Server.World.Config);
        Assert.Equal(DevNote.NotInThisMode, client.Dev!.Note);
        Assert.False(client.TuneAnnounced);
    }

    [Fact]
    public void Warfront_refuses_a_set_on_the_server()
    {
        if (!ContentExtras.Compiled) return;
        var h = Make(clients: 0, config: new SimConfig { Extras = ContentExtras.Warfront });
        var r = h.Server.SetTuning(TuningSet.FromEntries([E(Health, 321f)]));
        Assert.True(r.Applied.IsEmpty);
        Assert.All(r.Refused, x => Assert.Equal(TuneRefusal.NotInThisMode, x.Reason));
        Assert.Same(h.Server.World.JoinConfig, h.Server.World.Config);
    }

    // ---- the client layer ----

    [Fact]
    public void A_new_challenge_starts_the_client_with_no_set()
    {
        var h = Make();
        Settle(h, 2.0);
        var client = h.Clients[0];
        client.SendTuneEdit(DevTuneOp.Apply, [E(Health, 321f)]);
        Settle(h, 1.5);
        Assert.Equal(321f, client.Config.HealthMax);
        var take = typeof(GameClient).GetMethod("TakeChallengeRules", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Assert.True((bool)take.Invoke(client, [new Challenge(1u, 2ul, 0u, "", ContentExtras.None, RuleSetCodec.Encode(RuleSet.Default))])!);
        Assert.True(client.LiveTuning.IsEmpty);
        Assert.Equal(h.Server.World.JoinConfig.HealthMax, client.Config.HealthMax);
        Assert.Equal(h.Server.World.JoinConfig.Hash(), client.Config.Hash());   // the Hello hash is the join config's again
        Assert.False(client.TuneInSync);
    }
}

using Xunit.Abstractions;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using SmServer;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// SEC-1 (protocol 98; agent-coordination specifications/2026-12-07-player-security-plan.md): hostile datagrams against a running server in process (no sockets) never
/// throw past crash isolation, never stall a tick and never disturb the honest players; an emblem upload chunk needs the uploader's session; lag compensation's rewind
/// is bounded by the measured round trip (<c>--old-rewind-bound</c> restores the acknowledgement-only bound). Synthetic data only, seeded.
/// </summary>
public class Sec1HardeningTests(ITestOutputHelper output)
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(10), TimeSpan.Zero, 0);

    static IPEndPoint At(string ip, int port) => new(IPAddress.Parse(ip), port);

    /// <summary>Message kinds whose session follows the kind byte (offset 1, u32): a hostile peer that knows its session reaches their handlers.</summary>
    static readonly HashSet<byte> SessionFirst = [4, 9, 11, 13, 14, 17, 19, 20, 22, 25, 26];

    static byte[] WithSession(byte[] packet, uint session)
    {
        if (packet.Length >= 5 && SessionFirst.Contains(packet[0])) BitConverter.TryWriteBytes(packet.AsSpan(1, 4), session);
        return packet;
    }

    [Fact]
    public void Hostile_datagrams_from_a_joined_peer_and_strangers_never_stall_or_disturb_the_match()
    {
        var h = new Harness(Link, seed: 3, clients: 2, serverOptions: new ServerOptions { JoinInterval = TimeSpan.Zero });
        h.Run(TimeSpan.FromSeconds(1), Harness.Scripted);
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));
        var hostile = h.Net.Connect(At("10.0.0.66", 4000));
        var (hostileId, session) = CustomFixture.Join(h, hostile, CustomFixture.HelloFor(h, 66));
        var strangers = Enumerable.Range(0, 4).Select(i => h.Net.Connect(At("10.0.1." + (i + 1), 5000 + i))).ToList();
        // The hostile peer's own valid samples leave out Leave and Hello (either would end its session at once, and the rest of the flood would only reach a stranger's paths).
        var samples = ProtocolFuzzTests.EveryKind().Where(m => m is not (Leave or Hello)).Select(m => Protocol.Write(m)).ToArray();
        var rng = new Random(1208);
        byte[] Hostile()
        {
            switch (rng.Next(6))
            {
                case 0: { var b = new byte[rng.Next(0, UdpServerTransport.MaxPacket + 1)]; rng.NextBytes(b); return b; }   // garbage of any size a datagram can carry (larger ones the transport drops)
                case 1: { var s = samples[rng.Next(samples.Length)]; return s[..rng.Next(0, s.Length)]; }   // truncated
                case 2:
                {
                    var s = samples[rng.Next(samples.Length)];   // trailing bytes, within a datagram
                    int extra = rng.Next(1, Math.Max(2, UdpServerTransport.MaxPacket - s.Length + 1));
                    return ((byte[])[.. s, .. new byte[extra]])[..Math.Min(UdpServerTransport.MaxPacket, s.Length + extra)];
                }
                case 3:
                {
                    var s = (byte[])samples[rng.Next(samples.Length)].Clone();   // corrupted, with the real session so the handlers see it
                    for (int f = rng.Next(1, 6); f > 0; f--) s[rng.Next(1, s.Length)] = (byte)rng.Next(256);
                    return WithSession(s, session);
                }
                case 4:
                {
                    // Well-formed inputs with hostile values: far-ahead and stale ticks, odd view and body ticks, every button.
                    uint now = h.Server.World.Tick;
                    var inputs = Enumerable.Range(0, rng.Next(1, Protocol.MaxInputsPerBatch + 1)).Select(_ => new PlayerInput((uint)(rng.Next(3) switch { 0 => (int)now + rng.Next(-50, 200), 1 => rng.Next(), _ => (int)now + 1 }),
                        rng.NextSingle() * 4 - 2, rng.NextSingle() * 4 - 2, rng.NextSingle() * 1000, (InputButtons)rng.Next(), rng.NextSingle() * 100, (uint)rng.Next(), MeleeTarget: rng.Next(70000))).ToArray();
                    return Protocol.Write(new InputBatch(inputs, session, (uint)rng.Next()));
                }
                default: return WithSession((byte[])samples[rng.Next(samples.Length)].Clone(), session);   // valid messages of every kind, from a player
            }
        }

        uint startTick = h.Server.World.Tick;
        int faultsBefore = h.Server.Faults;
        long worstUpdate = 0;
        var clock = new Stopwatch();
        for (int ms = 0; ms < 3000; ms++)
        {
            for (int k = 0; k < 8; k++) hostile.Send(Hostile());
            strangers[ms % strangers.Count].Send(Hostile());
            clock.Restart();
            h.Step(Harness.Scripted);   // a throw past crash isolation fails the test here
            worstUpdate = Math.Max(worstUpdate, clock.ElapsedTicks);
            while (hostile.TryReceive(out _)) { }
            foreach (var s in strangers) while (s.TryReceive(out _)) { }
        }
        double worstMs = worstUpdate * 1000.0 / Stopwatch.Frequency;
        output.WriteLine($"ticks {h.Server.World.Tick - startTick}, faults {h.Server.Faults - faultsBefore}, worst update {worstMs:0.0} ms, hostile still in: {h.Server.World.Players.ContainsKey(hostileId)}");
        Assert.InRange(h.Server.World.Tick - startTick, 88u, 92u);   // 3 s at 30 Hz: no tick stalled or skipped
        Assert.True(worstMs < 1000, $"an update took {worstMs:0} ms");
        Assert.Null(h.Server.FatalError);
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));
        Assert.All(h.Clients, c => Assert.True(h.Server.World.Players.ContainsKey(c.PlayerId)));
        Assert.True(h.Server.PeerIndexConsistentForTests());
        // SEC-1 re-review (follow-up 4): the hostile peer is still joined, so its whole flood reached a joined player's handlers and none of them threw.
        Assert.True(h.Server.World.Players.ContainsKey(hostileId), "the hostile peer is still joined");
        Assert.Equal(faultsBefore, h.Server.Faults);
    }

    [Fact]
    public void A_handler_fault_drops_only_its_sender_and_a_stranger_is_forgotten()
    {
        var h = new Harness(Link, seed: 4, clients: 2, serverOptions: new ServerOptions { JoinInterval = TimeSpan.Zero });
        h.Run(TimeSpan.FromSeconds(1));
        var bad = h.Net.Connect(At("10.0.0.9", 4000));
        var (badId, session) = CustomFixture.Join(h, bad, CustomFixture.HelloFor(h, 9));
        h.Server.PacketHookForTests = (connection, message) => { if (message is SpawnRequest) throw new InvalidOperationException("handler bug"); };
        bad.Send(Protocol.Write(new SpawnRequest(session, SpawnChoiceKind.SpawnRoom, 0)));
        h.Run(TimeSpan.FromMilliseconds(100));
        Assert.False(h.Server.World.Players.ContainsKey(badId));
        Assert.All(h.Clients, c => Assert.True(h.Server.World.Players.ContainsKey(c.PlayerId)));
        Assert.True(h.Server.Faults >= 1);
        Assert.True(h.Server.PeerIndexConsistentForTests());
    }

    [Fact]
    public void A_protocol_97_client_is_told_the_server_runs_protocol_98()
    {
        Assert.Equal(98, Protocol.Version);
        var h = new Harness(Link, seed: 1, clients: 0);
        var raw = h.Net.Connect(At("10.0.0.97", 4000));
        raw.Send(Protocol.Write(new Hello(97, Harness.Fingerprint, h.Config.Hash(), 97)));
        CustomFixture.RunUntil(h, () => false, TimeSpan.FromMilliseconds(30));
        var reject = Assert.IsType<Reject>(Assert.Single(CustomFixture.Drain(raw)));
        Assert.Equal((RejectReason.ProtocolMismatch, "server protocol 98", 97u), (reject.Reason, reject.Detail, reject.Nonce));
        Assert.Contains("another version", ConnectFailure.RejectText(reject.Reason, reject.Detail));
    }

    /// <summary>
    /// SEC-1 re-review (follow-up 3): random and corrupted added-content commands (kind 17, every tag, weather's tag 43 too) from joined players on an extended server,
    /// for 20 s at about the command rate: no handler throws (every sender stays joined), no tick stalls. Warfront's handlers have the same fuzz in
    /// <c>Extras/Warfront/Isolation/WarfrontCommandFuzzTests</c>.
    /// </summary>
    [Fact]
    public void Random_added_content_commands_on_an_extended_server_never_fault()
    {
        var h = new Harness(Link, seed: 12, clients: 3, new SimConfig { Extras = ContentExtras.All });
        h.Run(TimeSpan.FromSeconds(1), Harness.Scripted);
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));
        var rng = new Random(1209);
        int faultsBefore = h.Server.Faults;
        uint startTick = h.Server.World.Tick;
        for (int step = 0; step < 200; step++)
        {
            h.Run(TimeSpan.FromMilliseconds(100), Harness.Scripted);
            foreach (var c in h.Clients)
            {
                byte tag = rng.Next(3) switch { 0 => Protocol.WeatherCommandTag, 1 => (byte)rng.Next(1, 64), _ => (byte)rng.Next(1, 256) };
                var payload = new byte[rng.Next(4) == 0 ? rng.Next(0, Protocol.MaxExtrasCommandPayload + 1) : rng.Next(0, 9)];
                rng.NextBytes(payload);
                Assert.True(c.SendExtrasCommand(tag, payload));
            }
        }
        output.WriteLine($"accepted {h.Server.ExtrasCommandsAccepted}, dropped {h.Server.ExtrasCommandsDropped}, faults {h.Server.Faults - faultsBefore}");
        Assert.True(h.Server.ExtrasCommandsAccepted > 400);
        Assert.Equal(faultsBefore, h.Server.Faults);
        Assert.Null(h.Server.FatalError);
        Assert.InRange(h.Server.World.Tick - startTick, 590u, 610u);
        Assert.All(h.Clients, c => { Assert.Equal(ClientStatus.Connected, c.Status); Assert.True(h.Server.World.Players.ContainsKey(c.PlayerId)); });
    }

    // ---- emblem chunk session (protocol 98) ----

    [Fact]
    public void An_upload_chunk_needs_the_uploaders_session()
    {
        var blob = RandomNumberGenerator.GetBytes(EmblemHash.BlobBytes);
        var hash = EmblemHash.Of(blob);
        var h = new Harness(LinkConditions.Perfect, seed: 1, clients: 0, CustomFixture.Config, CustomFixture.Options);
        var raw = h.Net.Connect();
        var look = CustomFixture.Look(1).WithDecals(5, AppearanceCode.DecalEmblem, 2).WithEmblem(hash);
        var (_, session) = CustomFixture.Join(h, raw, CustomFixture.HelloFor(h, 3, CustomFixture.SmTac, sm: look));
        Assert.Equal(1, h.Server.EmblemUploads);
        // The right connection, but no session or a wrong one (what a sender spoofing the player's address could send): ignored.
        foreach (uint wrong in new[] { 0u, session ^ 0x10u })
        {
            for (int i = 0; i < BlobTransfer.MaxChunks; i++) raw.Send(Protocol.Write(BlobTransfer.Chunk(hash, blob, i, wrong)));
            CustomFixture.RunUntil(h, () => false, TimeSpan.FromMilliseconds(30));
            Assert.False(h.Server.HasEmblem(hash));
        }
        // With the session the server's own requests are answered and the emblem arrives.
        bool Serve()
        {
            raw.Send(Protocol.Write(new InputBatch([], session)));
            foreach (var r in CustomFixture.Drain(raw).OfType<BlobRequest>()) raw.Send(Protocol.Write(BlobTransfer.Chunk(r.Hash, blob, r.Chunk, session)));
            return h.Server.HasEmblem(hash);
        }
        Assert.True(CustomFixture.RunUntil(h, Serve, TimeSpan.FromSeconds(5)));
    }

    // ---- lag compensation bounded by the round trip (S2) ----

    [Fact]
    public void The_rewind_allowance_is_the_round_trip_the_wait_the_interpolation_delay_and_four_ticks()
    {
        var h = new Harness(Link, seed: 1, clients: 0);
        var rtt = new RttEstimator();
        Assert.Equal(0 + 3 + 4, h.Server.RewindAllowanceTicks(rtt, 0));   // not measured yet: as a 0 ms round trip
        rtt.Add(100);
        Assert.Equal(3 + 3 + 4, h.Server.RewindAllowanceTicks(rtt, 0));   // 100 ms = 3 ticks at 30 Hz
        Assert.Equal(5 + 3 + 4, h.Server.RewindAllowanceTicks(rtt, 50));   // + 50 ms waiting: 150 ms = 4.5, rounded up
        rtt.Add(400);   // a spike counts at once only up to 2 ticks over the smoothed 138 ms (SEC-1 re-review): 204.7 ms = 6.1 ticks, rounded up
        Assert.Equal(400, rtt.LastMs);
        Assert.Equal(138, rtt.Ms);
        Assert.Equal(7 + 3 + 4, h.Server.RewindAllowanceTicks(rtt, 0));
        rtt.Add(150);   // a sample under the smoothed value plus 2 ticks counts whole (smoothed 139.6 ms, latest 150 ms = 4.5 ticks)
        Assert.Equal(5 + 3 + 4, h.Server.RewindAllowanceTicks(rtt, 0));
        var low = new RttEstimator();
        low.Add(20);
        low.Add(10);   // a latest sample below the smoothed value never lowers it (smoothed 18.75 ms rounds to 19)
        Assert.Equal(1 + 3 + 4, h.Server.RewindAllowanceTicks(low, 0));
    }

    /// <summary>
    /// A raw client acknowledges honestly for a second (a 20 ms round trip), then keeps acknowledging the same old snapshot while its inputs name views ever further back:
    /// the old bound lets the rewind grow with the stale acknowledgement up to the 15-tick cap; the round trip's bound holds it near the measured ping.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_stalled_acknowledgement_cannot_fake_lag_behind_a_low_ping(bool rttBound)
    {
        var h = new Harness(Link, seed: 5, clients: 0, serverOptions: new ServerOptions { RttRewindBound = rttBound, JoinInterval = TimeSpan.Zero });
        var raw = h.Net.Connect(At("10.0.0.7", 4000));
        var (id, session) = CustomFixture.Join(h, raw, CustomFixture.HelloFor(h, 7));
        var rewinds = new List<(uint Tick, long Rewind)>();
        h.Server.AppliedInputHookForTests = (player, input) => { if (player == id && input.ViewTick != 0) rewinds.Add((input.Tick, (long)input.Tick - input.ViewTick)); };
        uint newest = 0, stalled = 0, lastSent = 0;
        uint lead = 2;
        for (int ms = 0; ms < 2000; ms++)
        {
            h.Step();
            foreach (var m in CustomFixture.Drain(raw)) if (m is Snapshot s) newest = Math.Max(newest, s.ServerTick);
            uint tick = h.Server.World.Tick + lead;
            if (newest == 0 || tick == lastSent) continue;
            lastSent = tick;
            bool stalling = ms >= 1000;
            if (stalling && stalled == 0) stalled = newest;
            uint ack = stalling ? stalled : newest;
            uint view = stalling ? Math.Max(1, ack - 3) : Math.Max(1, newest - 3);   // stalling: the view stays with the old snapshot as the ticks run on
            raw.Send(Protocol.Write(new InputBatch([new PlayerInput(tick, 0, 0, 0, InputButtons.None, ViewTick: view)], session, ack)));
        }
        Assert.NotEqual(0u, stalled);
        int ping = h.Server.PingOfForTests(id);
        long worstHonest = rewinds.Where(r => r.Tick < stalled).Max(r => r.Rewind);
        long worstStalled = rewinds.Where(r => r.Tick > stalled + 20).Max(r => r.Rewind);
        output.WriteLine($"rtt bound {rttBound}: ping {ping} ms, worst honest rewind {worstHonest}, worst stalled rewind {worstStalled}");
        Assert.InRange(ping, 15, 60);
        if (rttBound)
        {
            // ceil((ping + wait) / 33.3 ms) + 3 + 4 with a 2-tick lead: at most 10 ticks, whatever the stale acknowledgement says.
            Assert.True(worstStalled <= 10, $"stalled rewind {worstStalled} ticks");
            Assert.True(worstHonest <= worstStalled);
        }
        else Assert.True(worstStalled >= 20, $"the old bound follows the stale acknowledgement ({worstStalled} ticks)");   // the world's 15-tick cap applies later, in the shot itself
    }

    /// <summary>
    /// SEC-1 re-review (finding 1): a raw client on a 20 ms round trip pre-sends an empty placeholder for a tick 16 ahead, then, just before that tick runs, sends
    /// the same tick again with Fire and a view 20 ticks back. Before the fix the later copy inherited the placeholder's 530 ms wait and old acknowledgement
    /// (a rewind of 20 ticks, past the world's 15-tick cap); now a changed copy is stamped anew and the rewind stays within the honest bound of the stall test.
    /// </summary>
    [Fact]
    public void A_placeholder_sent_early_cannot_lend_its_wait_to_a_shot_added_later()
    {
        var h = new Harness(Link, seed: 6, clients: 0, serverOptions: new ServerOptions { JoinInterval = TimeSpan.Zero });
        var raw = h.Net.Connect(At("10.0.0.8", 4000));
        var (id, session) = CustomFixture.Join(h, raw, CustomFixture.HelloFor(h, 8));
        var applied = new Dictionary<uint, PlayerInput>();
        h.Server.AppliedInputHookForTests = (player, input) => { if (player == id) applied[input.Tick] = input; };
        uint newest = 0, lastSent = 0, target = 0;
        bool attacked = false;
        for (int ms = 0; ms < 2000; ms++)
        {
            h.Step();
            foreach (var m in CustomFixture.Drain(raw)) if (m is Snapshot s) newest = Math.Max(newest, s.ServerTick);
            uint tick = h.Server.World.Tick + 2;
            if (newest == 0 || tick == lastSent) continue;
            lastSent = tick;
            if (ms >= 1000 && target == 0)
            {
                target = h.Server.World.Tick + 16;   // the placeholder: no buttons, an honest view, sent 16 ticks early
                raw.Send(Protocol.Write(new InputBatch([new PlayerInput(target, 0, 0, 0, InputButtons.None, ViewTick: newest - 3)], session, newest)));
            }
            var input = new PlayerInput(tick, 0, 0, 0, InputButtons.None, ViewTick: Math.Max(1, newest - 3));
            if (tick == target) { input = input with { Buttons = InputButtons.Fire, ViewTick = target - 20 }; attacked = true; }   // the shot, 20 ticks back
            raw.Send(Protocol.Write(new InputBatch([input], session, newest)));
        }
        Assert.True(attacked);
        int ping = h.Server.PingOfForTests(id);
        var shot = applied[target];
        long rewind = (long)shot.Tick - shot.ViewTick;
        output.WriteLine($"ping {ping} ms, the shot's rewind {rewind} ticks");
        Assert.InRange(ping, 15, 60);
        Assert.True((shot.Buttons & InputButtons.Fire) != 0, "the later copy's content is taken");
        Assert.True(rewind <= 10, $"rewind {rewind} ticks");   // as an honest input with a 2-tick lead (the stall test's bound)
    }

    /// <summary>
    /// SEC-1 re-review (finding 2): a raw client on a 20 ms round trip withholds its acknowledgements for half a second, then acknowledges one snapshot newer (a single
    /// 500 ms sample) and stalls there while its views fall behind. Before the fix that one sample set the allowance (500 ms: 22 ticks); now the latest sample counts
    /// only 2 ticks over the smoothed round trip (which a single sample moves by 1/8), so the rewind stays near the measured ping.
    /// </summary>
    [Fact]
    public void One_withheld_then_released_acknowledgement_cannot_open_the_rewind()
    {
        var h = new Harness(Link, seed: 7, clients: 0, serverOptions: new ServerOptions { JoinInterval = TimeSpan.Zero });
        var raw = h.Net.Connect(At("10.0.0.9", 4000));
        var (id, session) = CustomFixture.Join(h, raw, CustomFixture.HelloFor(h, 9));
        var rewinds = new List<(uint Tick, long Rewind)>();
        h.Server.AppliedInputHookForTests = (player, input) => { if (player == id && input.ViewTick != 0) rewinds.Add((input.Tick, (long)input.Tick - input.ViewTick)); };
        uint newest = 0, held = 0, released = 0, lastSent = 0;
        int pingBefore = -1;
        for (int ms = 0; ms < 2500; ms++)
        {
            h.Step();
            foreach (var m in CustomFixture.Drain(raw)) if (m is Snapshot s) newest = Math.Max(newest, s.ServerTick);
            uint tick = h.Server.World.Tick + 2;
            if (newest == 0 || tick == lastSent) continue;
            lastSent = tick;
            if (ms >= 1000 && held == 0) { held = newest; pingBefore = h.Server.PingOfForTests(id); }
            uint ack = newest;
            if (held != 0)
            {
                if (released == 0 && ms >= 1500) released = held + 1;   // after 500 ms: one snapshot newer, sent about 500 ms ago
                ack = released != 0 ? released : held;
            }
            uint view = Math.Max(1, ack - 3);   // the view stays with the acknowledged snapshot as the ticks run on
            raw.Send(Protocol.Write(new InputBatch([new PlayerInput(tick, 0, 0, 0, InputButtons.None, ViewTick: view)], session, ack)));
        }
        Assert.NotEqual(0u, released);
        int pingAfter = h.Server.PingOfForTests(id);
        long worstAfter = rewinds.Where(r => r.Tick > h.Server.World.Tick - 20).Max(r => r.Rewind);
        output.WriteLine($"ping {pingBefore} ms before, {pingAfter} ms after the released acknowledgement; worst rewind at the end {worstAfter} ticks");
        Assert.InRange(pingBefore, 15, 60);
        Assert.True(pingAfter > pingBefore, "the released acknowledgement gave one long sample");
        // smoothed (about 20 + 480 / 8 = 80 ms) + 2 ticks + the 2-tick lead's wait: ceil(7.3) + 3 + 4 = 15 at most; the one sample alone would allow 22.
        Assert.True(worstAfter <= 15, $"rewind {worstAfter} ticks");
    }

    /// <summary>An honest client on a 150 ms round trip with jitter and loss: the round trip's bound moves (almost) none of its views.</summary>
    [Fact]
    public void Honest_high_ping_clients_keep_their_views()
    {
        var h = new Harness(CustomFixture.Lossy, seed: 11, clients: 1);
        var sent = new Dictionary<uint, uint>();   // input tick -> the view tick its first copy named
        h.Server.PacketHookForTests = (_, message) => { if (message is InputBatch b) foreach (var i in b.Inputs) sent.TryAdd(i.Tick, i.ViewTick); };
        int fresh = 0, moved = 0;
        h.Server.AppliedInputHookForTests = (_, input) =>
        {
            if (input.ViewTick == 0 || !sent.Remove(input.Tick, out uint view) || view == 0) return;
            fresh++;
            if (input.ViewTick != view) moved++;
        };
        h.Run(TimeSpan.FromSeconds(6), Harness.Scripted);
        output.WriteLine($"fresh inputs with a view {fresh}, moved {moved}, ping {h.Server.PingOfForTests(h.Clients[0].PlayerId)} ms");
        Assert.True(fresh > 100);
        Assert.True(moved <= fresh / 100, $"{moved} of {fresh} honest views moved");
    }

    // ---- N2 F3: the shared snapshot encoding inside fault isolation ----

    [Fact]
    public void A_failing_shared_encoding_drops_nobody_and_every_recipient_still_gets_snapshots()
    {
        var h = new Harness(Link, seed: 1, clients: 3);
        h.Run(TimeSpan.FromSeconds(1));
        h.Server.PrepareHookForTests = () => throw new InvalidOperationException("shared encoding bug");
        var counts = h.Clients.Select(c => c.CorrectionErrors.Count).ToArray();
        h.Run(TimeSpan.FromSeconds(1));
        for (int i = 0; i < h.Clients.Count; i++)
        {
            Assert.True(h.Server.World.Players.ContainsKey(h.Clients[i].PlayerId));
            Assert.True(h.Clients[i].CorrectionErrors.Count > counts[i] + 10, "snapshots still arrive");
        }
        Assert.True(h.Server.Faults >= 30);
        Assert.Null(h.Server.FatalError);
    }
}

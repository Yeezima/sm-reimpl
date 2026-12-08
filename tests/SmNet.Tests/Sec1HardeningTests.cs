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
        var samples = ProtocolFuzzTests.EveryKind().Select(m => Protocol.Write(m)).ToArray();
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
        rtt.Add(400);   // a spike counts at once (the latest sample), though the smoothed value is still 138 ms
        Assert.Equal(12 + 3 + 4, h.Server.RewindAllowanceTicks(rtt, 0));
        Assert.Equal(400, rtt.LastMs);
        Assert.Equal(138, rtt.Ms);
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

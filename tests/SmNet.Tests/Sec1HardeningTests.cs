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
    static readonly HashSet<byte> SessionFirst = [4, 9, 11, 13, 14, 17, 19, 20, 22, 25, 26, 29];   // W4b: 29 the next-map vote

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
    public void A_protocol_97_client_is_told_the_server_runs_the_current_protocol()
    {
        Assert.Equal(101, Protocol.Version);
        var h = new Harness(Link, seed: 1, clients: 0);
        var raw = h.Net.Connect(At("10.0.0.97", 4000));
        raw.Send(Protocol.Write(new Hello(97, Harness.Fingerprint, h.Config.Hash(), 97)));
        CustomFixture.RunUntil(h, () => false, TimeSpan.FromMilliseconds(30));
        var reject = Assert.IsType<Reject>(Assert.Single(CustomFixture.Drain(raw)));
        Assert.Equal((RejectReason.ProtocolMismatch, "server protocol 101", 97u), (reject.Reason, reject.Detail, reject.Nonce));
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
        double step = GameServer.RewindSpikeTicks * 1000.0 / 30;   // 66.7 ms
        var rtt = new RewindRttEstimator();
        Assert.Equal(0 + 3 + 4, h.Server.RewindAllowanceTicks(rtt, 0));   // not measured yet: as a 0 ms round trip
        for (int i = 0; i < 60; i++) rtt.Add(120, step);
        Assert.InRange(rtt.Ms, 119.5, 120.0);
        Assert.Equal(4 + 3 + 4, h.Server.RewindAllowanceTicks(rtt, 0));   // 120 ms = 3.6 ticks at 30 Hz, rounded up
        Assert.Equal(6 + 3 + 4, h.Server.RewindAllowanceTicks(rtt, 50));   // + 50 ms waiting: 170 ms = 5.1 ticks
        // SEC-1 second re-review (finding 3, raised in the polish): the wait counts up to 8 ticks (267 ms): 387 ms = 11.6 ticks, however long the input waited.
        Assert.Equal(12 + 3 + 4, h.Server.RewindAllowanceTicks(rtt, 10_000));
        Assert.Equal(h.Server.RewindAllowanceTicks(rtt, GameServer.RewindWaitTicks * 1000.0 / 30), h.Server.RewindAllowanceTicks(rtt, 600));
    }

    /// <summary>
    /// SEC-1 second re-review (findings 1 and 2): the rewind's round trip moves at most 2 ticks / 8 (8.3 ms) per sample, a late first sample sets it to at most 2 ticks,
    /// a stall decays it toward 0, and it never exceeds the scoreboard ping fed the same samples.
    /// </summary>
    [Fact]
    public void The_rewind_round_trip_moves_at_most_eight_ms_a_sample_and_never_above_the_scoreboard_ping()
    {
        double step = GameServer.RewindSpikeTicks * 1000.0 / 30;
        var first = new RewindRttEstimator();
        first.Add(999, step);
        Assert.Equal(step, first.Ms, 6);   // a late first acknowledgement: 66.7 ms, not 999
        var spiked = new RewindRttEstimator();
        for (int i = 0; i < 60; i++) spiked.Add(20, step);
        double before = spiked.Ms;
        spiked.Add(999, step);   // one withheld and then released acknowledgement
        Assert.InRange(spiked.Ms - before, 0.0, step / 8 + 1e-9);
        for (int i = 0; i < 60; i++) spiked.Decay();   // two seconds of a stall
        Assert.True(spiked.Ms < 1.0, $"decayed to {spiked.Ms} ms");
        spiked.Add(double.NaN, step);
        Assert.True(spiked.Ms < 1.0);
        // Never above the scoreboard ping fed the same samples (spikes, stalls, jitter).
        var rng = new Random(98);
        var rewind = new RewindRttEstimator();
        var ping = new RttEstimator();
        for (int i = 0; i < 5000; i++)
        {
            double sample = rng.Next(10) == 0 ? rng.Next(2000) : 20 + rng.Next(200);
            rewind.Add(sample, step);
            ping.Add(sample);
            if (rng.Next(50) == 0) for (int d = rng.Next(40); d > 0; d--) rewind.Decay();
            Assert.True(rewind.Ms <= ping.Ms + 0.5, $"sample {i}: rewind {rewind.Ms} ms above the ping {ping.Ms} ms");
        }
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

    /// <summary>The acknowledgement attacks of the SEC-1 reviews, each by a raw client on a 20 ms link round trip whose inputs name views 40 ticks back.</summary>
    public enum AckAttack
    {
        /// <summary>Withhold 500 ms, acknowledge one snapshot newer (one 500 ms sample), stall there (repair 1's test, now with the strict bound).</summary>
        Withheld500,
        /// <summary>Withhold until one snapshot is 999 ms old, acknowledge it (one 999 ms sample), then acknowledge honestly again.</summary>
        Spike999,
        /// <summary>As <see cref="Spike999"/>, then stall at that acknowledgement to the end.</summary>
        SpikeThenStall,
        /// <summary>Give no acknowledgement until the first snapshot is 999 ms old, acknowledge it (the first sample), stall there.</summary>
        DelayedFirstAck,
        /// <summary>Every 400 ms release one acknowledgement whose sample sits just inside the 2-tick clamp (a slow ramp), for 2.5 s, then stall.</summary>
        SlowRamp,
    }

    sealed record AttackResult(int Ping, double RewindRtt, long Window, long End, long Peak, double WorstRttOverPing);

    /// <summary>
    /// Runs one attack for 5.5 s: honest acknowledgements for the first second (except <see cref="AckAttack.DelayedFirstAck"/>), then the attack. Window: the worst
    /// rewind in the 400 ms after the attack's long sample (before a stall could decay anything); End: the worst in the last 20 ticks; Peak: the worst after the
    /// first second. WorstRttOverPing: the most the rewind's round trip ever stood above the scoreboard ping (ms; at most rounding).
    /// </summary>
    AttackResult RunAckAttack(AckAttack attack)
    {
        int n = 20 + (int)attack;
        var h = new Harness(Link, seed: n, clients: 0, serverOptions: new ServerOptions { JoinInterval = TimeSpan.Zero });
        var raw = h.Net.Connect(At($"10.0.0.{n}", 4000));
        var (id, session) = CustomFixture.Join(h, raw, CustomFixture.HelloFor(h, (uint)n));
        var rewinds = new List<(int Ms, long Rewind)>();
        int now = 0;
        h.Server.AppliedInputHookForTests = (player, input) => { if (player == id && input.ViewTick != 0) rewinds.Add((now, (long)input.Tick - input.ViewTick)); };
        var received = new SortedDictionary<uint, int>();   // snapshot tick -> ms it arrived (sent about 10 ms before)
        uint newest = 0, ack = 0, lastSent = 0;
        int spikeMs = -1, nextRelease = 1000;
        double worstOver = double.NegativeInfinity;
        for (now = 0; now < 5500; now++)
        {
            h.Step();
            foreach (var m in CustomFixture.Drain(raw)) if (m is Snapshot s) { newest = Math.Max(newest, s.ServerTick); received.TryAdd(s.ServerTick, now); }
            int ping = h.Server.PingOfForTests(id);
            if (ping >= 0) worstOver = Math.Max(worstOver, h.Server.RewindRttOfForTests(id) - ping);
            uint tick = h.Server.World.Tick + 2;
            if (newest == 0 || tick == lastSent) continue;
            lastSent = tick;
            int AgeOf(uint t) => now - received[t] + 10;
            switch (attack)
            {
                case AckAttack.Withheld500:
                    if (now < 1000) ack = newest;
                    else if (spikeMs < 0 && now >= 1500) { ack = received.Keys.First(t => t > ack); spikeMs = now; }
                    break;
                case AckAttack.Spike999:
                case AckAttack.SpikeThenStall:
                    if (now < 1000) ack = newest;
                    else if (spikeMs < 0) { uint next = received.Keys.First(t => t > ack); if (AgeOf(next) >= 999) { ack = next; spikeMs = now; } }
                    else if (attack == AckAttack.Spike999) ack = newest;
                    break;
                case AckAttack.DelayedFirstAck:
                    if (spikeMs < 0 && AgeOf(received.Keys.First()) >= 999) { ack = received.Keys.First(); spikeMs = now; }
                    break;
                case AckAttack.SlowRamp:
                    if (now < 1000) ack = newest;
                    else if (now < 3500 && now >= nextRelease)
                    {
                        // the oldest unacknowledged snapshot whose sample stays inside the clamp (the estimate + 2 ticks, less 5 ms for the send wait)
                        double limit = h.Server.RewindRttOfForTests(id) + GameServer.RewindSpikeTicks * 1000.0 / 30 - 5;
                        foreach (uint t in received.Keys) if (t > ack && AgeOf(t) <= limit) { ack = t; break; }
                        if (spikeMs < 0) spikeMs = now;
                        nextRelease = now + 400;
                    }
                    break;
            }
            uint view = tick > 40 ? tick - 40 : 1;
            raw.Send(Protocol.Write(new InputBatch([new PlayerInput(tick, 0, 0, 0, InputButtons.None, ViewTick: view)], session, ack)));
        }
        Assert.True(spikeMs > 0, "the attack ran");
        long Worst(Func<int, bool> when) => rewinds.Where(r => when(r.Ms)).Select(r => r.Rewind).DefaultIfEmpty(0).Max();
        var result = new AttackResult(h.Server.PingOfForTests(id), h.Server.RewindRttOfForTests(id),
            Worst(ms => ms > spikeMs + 40 && ms <= spikeMs + 400), Worst(ms => ms >= 5500 - 20 * 1000 / 30), Worst(ms => ms > 1000), worstOver);
        output.WriteLine($"{attack}: ping {result.Ping} ms, rewind round trip {result.RewindRtt:F1} ms; worst rewind after the long sample {result.Window}, at the end {result.End}, peak {result.Peak} ticks; rewind round trip over the ping at most {result.WorstRttOverPing:F1} ms");
        return result;
    }

    /// <summary>
    /// SEC-1 second re-review (findings 1 and 2): one withheld and then released acknowledgement (500 or 999 ms), a late first acknowledgement, the same followed by a stall,
    /// and a slow ramp of withheld acknowledgements each inside the clamp: every one ends at the honest bound of a 2-tick lead on a 20 ms link (10 ticks), the single
    /// long samples stay there right after the sample too, and the rewind's round trip never stands above the scoreboard ping. Before (a7dffbb20) one 999 ms sample moved
    /// the smoothed round trip by 1/8 and the latest sample added 2 ticks on top (14 ticks, kept for good by a stall); a late first sample was taken whole (15).
    /// </summary>
    [Theory]
    [InlineData(AckAttack.Withheld500)]
    [InlineData(AckAttack.Spike999)]
    [InlineData(AckAttack.SpikeThenStall)]
    [InlineData(AckAttack.DelayedFirstAck)]
    [InlineData(AckAttack.SlowRamp)]
    public void A_withheld_or_late_acknowledgement_cannot_open_the_rewind(AckAttack attack)
    {
        var r = RunAckAttack(attack);
        Assert.True(r.End <= 10, $"{attack}: rewind {r.End} ticks at the end");
        if (attack != AckAttack.SlowRamp) Assert.True(r.Window <= 10, $"{attack}: rewind {r.Window} ticks right after the long sample");
        else Assert.True(r.Peak <= 11, $"{attack}: rewind {r.Peak} ticks during the ramp");   // 2.5 s of samples each 2 ticks over the estimate: +8.3 ms per 400 ms
        Assert.True(r.WorstRttOverPing <= 0.5, $"{attack}: the rewind's round trip stood {r.WorstRttOverPing:F1} ms above the ping");
    }

    /// <summary>
    /// SEC-1 second re-review (finding 3): a raw client on a 20 ms link sends a shot 16 ticks before its tick (views 20 ticks back) and resends it unchanged as the tick
    /// nears. Before (a7dffbb20) the whole 530 ms wait counted (an allowance of 24 ticks: the shot rewound the full 20); now at most 8 ticks of wait count (17 ticks of rewind at this ping).
    /// </summary>
    [Fact]
    public void A_shot_sent_long_before_its_tick_earns_at_most_eight_ticks_of_wait()
    {
        var h = new Harness(Link, seed: 9, clients: 0, serverOptions: new ServerOptions { JoinInterval = TimeSpan.Zero });
        var raw = h.Net.Connect(At("10.0.0.31", 4000));
        var (id, session) = CustomFixture.Join(h, raw, CustomFixture.HelloFor(h, 31));
        var applied = new Dictionary<uint, PlayerInput>();
        h.Server.AppliedInputHookForTests = (player, input) => { if (player == id) applied[input.Tick] = input; };
        uint newest = 0, lastSent = 0, target = 0;
        PlayerInput shot = default;
        for (int ms = 0; ms < 2000; ms++)
        {
            h.Step();
            foreach (var m in CustomFixture.Drain(raw)) if (m is Snapshot s) newest = Math.Max(newest, s.ServerTick);
            uint tick = h.Server.World.Tick + 2;
            if (newest == 0 || tick == lastSent) continue;
            lastSent = tick;
            if (ms >= 1000 && target == 0)
            {
                target = h.Server.World.Tick + 16;
                shot = new PlayerInput(target, 0, 0, 0, InputButtons.Fire, ViewTick: target - 20);
                raw.Send(Protocol.Write(new InputBatch([shot], session, newest)));
            }
            var input = tick == target ? shot : new PlayerInput(tick, 0, 0, 0, InputButtons.None, ViewTick: Math.Max(1, newest - 3));
            raw.Send(Protocol.Write(new InputBatch([input], session, newest)));
        }
        Assert.NotEqual(0u, target);
        var applied_ = applied[target];
        long rewind = (long)applied_.Tick - applied_.ViewTick;
        double rtt = h.Server.RewindRttOfForTests(id);
        int bound = (int)Math.Ceiling((rtt + GameServer.RewindWaitTicks * 1000.0 / 30) * 30 / 1000) + 3 + GameServer.RewindMarginTicks;
        output.WriteLine($"ping {h.Server.PingOfForTests(id)} ms, rewind round trip {rtt:F1} ms; the early shot's rewind {rewind} ticks (bound {bound})");
        Assert.True((applied_.Buttons & InputButtons.Fire) != 0);
        Assert.True(rewind <= bound && rewind <= 17, $"rewind {rewind} ticks");
    }

    /// <summary>
    /// An honest client from its join: on a 150 ms round trip with 10 ms jitter and 10 % loss, on a 20 ms one with 5 ms jitter and 10 % loss (where the wait credit
    /// matters most: a lossy link makes the client wait longer, and at a high ping the world's 15-tick cap binds first), on a clean 20 ms one, and on a 250 ms one with
    /// 10 ms jitter and 10 % loss (above about 200 ms the join's ramp, 66.7 ms at the first sample and then at most 8.3 ms a sample, is short of the round trip by more than
    /// the margin for a fraction of a second: moves in the first second after the first sample are counted as the warm-up and reported, not asserted). Up to 150 ms the
    /// round trip's bound moves none of its views at all; at 250 ms none after the warm-up. After the warm-up every honest view leaves at least a tick of the allowance
    /// unused, and the rewind's round trip reaches 90 % of the scoreboard ping within two seconds of the first sample. It also reports the honest input wait.
    /// </summary>
    [Theory]
    [InlineData(75, 10, 10)]
    [InlineData(10, 5, 10)]
    [InlineData(10, 0, 0)]
    [InlineData(125, 10, 10)]
    public void Honest_high_ping_clients_keep_their_views(int oneWayMs, int jitterMs, int lossPercent)
    {
        const int WarmUpMs = 1000;
        var link = new LinkConditions(TimeSpan.FromMilliseconds(oneWayMs), TimeSpan.FromMilliseconds(jitterMs), lossPercent / 100.0);
        var h = new Harness(link, seed: 11, clients: 1);
        var sent = new Dictionary<uint, uint>();   // input tick -> the view tick its first copy named
        var arrived = new Dictionary<uint, TimeSpan>();   // input tick -> when its first copy arrived
        var waits = new List<float>();
        h.Server.PacketHookForTests = (_, message) =>
        {
            if (message is InputBatch b) foreach (var i in b.Inputs) { sent.TryAdd(i.Tick, i.ViewTick); arrived.TryAdd(i.Tick, h.Clock.Now); }
        };
        int firstSample = -1, ramped = -1, ms = 0;
        int fresh = 0, movedWarmUp = 0, movedAfter = 0;
        long headroom = long.MaxValue;   // the least allowance left over by an honest view after the warm-up (ticks)
        h.Server.AppliedInputHookForTests = (player, input) =>
        {
            if (arrived.Remove(input.Tick, out var at)) waits.Add((float)(h.Clock.Now - at).TotalMilliseconds);
            if (input.ViewTick == 0 || !sent.Remove(input.Tick, out uint view) || view == 0) return;
            fresh++;
            bool warmUp = firstSample < 0 || ms < firstSample + WarmUpMs;
            if (input.ViewTick != view) { if (warmUp) movedWarmUp++; else movedAfter++; }
            if (!warmUp) headroom = Math.Min(headroom, h.Server.RewindAllowanceOfForTests(player) - ((long)input.Tick - view));
        };
        h.Run(TimeSpan.FromSeconds(8), Harness.Scripted, () =>
        {
            ms++;
            int id = h.Clients[0].PlayerId;
            if (id < 0 || !h.Server.Players.Contains(id) || h.Server.PingSamplesOfForTests(id) == 0) return;
            if (firstSample < 0) firstSample = ms;
            if (ramped < 0 && h.Server.RewindRttOfForTests(id) >= 0.9 * h.Server.PingOfForTests(id)) ramped = ms;
        });
        int player = h.Clients[0].PlayerId;
        waits.Sort();
        output.WriteLine($"link {2 * oneWayMs} ms +- {jitterMs} ms, {lossPercent} % loss: fresh inputs with a view {fresh}, moved {movedWarmUp} in the warm-up and {movedAfter} after, " +
            $"ping {h.Server.PingOfForTests(player)} ms, rewind round trip {h.Server.RewindRttOfForTests(player):F1} ms, ramp to 90 % {ramped - firstSample} ms after the first sample; " +
            $"input wait median {Harness.Percentile(waits, 0.5):F0} ms, 99th percentile {Harness.Percentile(waits, 0.99):F0} ms, most {waits[^1]:F0} ms; least allowance headroom after the warm-up {headroom} ticks");
        Assert.True(fresh > 100);
        Assert.Equal(0, movedAfter);
        if (oneWayMs <= 75) Assert.Equal(0, movedWarmUp);
        Assert.True(headroom >= 1, $"least allowance headroom {headroom} ticks");
        Assert.InRange(ramped - firstSample, 0, 2000);
    }

    /// <summary>
    /// SEC-1 second re-review: a repeated input (none arrived for the tick) keeps the allowance of the input it repeats only while the rewind round trip allows it. A raw
    /// client on a 120 ms link round trip sends honest inputs (views 40 ticks back) for a second, then stops acknowledging and sends only stale inputs, which keep it heard
    /// but buffer nothing, so its last input repeats; the stall decays the round trip and the repeated input's allowance and rewind fall with it.
    /// </summary>
    [Fact]
    public void A_repeated_input_cannot_keep_a_raised_allowance_through_a_stall()
    {
        var link = new LinkConditions(TimeSpan.FromMilliseconds(60), TimeSpan.Zero, 0);
        var h = new Harness(link, seed: 12, clients: 0, serverOptions: new ServerOptions { JoinInterval = TimeSpan.Zero });
        var raw = h.Net.Connect(At("10.0.0.32", 4000));
        var (id, session) = CustomFixture.Join(h, raw, CustomFixture.HelloFor(h, 32));
        var rewinds = new List<(int Ms, long Rewind)>();
        int now = 0;
        h.Server.AppliedInputHookForTests = (player, input) => { if (player == id && input.ViewTick != 0) rewinds.Add((now, (long)input.Tick - input.ViewTick)); };
        uint newest = 0, ack = 0, lastSent = 0;
        int allowanceAtStall = -1;
        for (now = 0; now < 3000; now++)
        {
            h.Step();
            foreach (var m in CustomFixture.Drain(raw)) if (m is Snapshot s) newest = Math.Max(newest, s.ServerTick);
            uint tick = h.Server.World.Tick + 2;
            if (newest == 0 || tick == lastSent) continue;
            lastSent = tick;
            if (now < 1000)
            {
                ack = newest;
                raw.Send(Protocol.Write(new InputBatch([new PlayerInput(tick, 0, 0, 0, InputButtons.None, ViewTick: tick > 40 ? tick - 40 : 1)], session, ack)));
                continue;
            }
            if (allowanceAtStall < 0) allowanceAtStall = h.Server.RewindAllowanceOfForTests(id);
            uint stale = h.Server.World.Tick;   // already run: ignored, but the batch keeps the client heard
            raw.Send(Protocol.Write(new InputBatch([new PlayerInput(stale, 0, 0, 0, InputButtons.None, ViewTick: stale - 40)], session, ack)));
        }
        int allowanceEnd = h.Server.RewindAllowanceOfForTests(id);
        long before = rewinds.Where(r => r.Ms > 700 && r.Ms < 1000).Max(r => r.Rewind);
        long end = rewinds.Where(r => r.Ms >= 2800).Max(r => r.Rewind);
        output.WriteLine($"allowance {allowanceAtStall} ticks at the stall, {allowanceEnd} at the end; rewind {before} ticks before, {end} at the end of the repeats; rewind round trip {h.Server.RewindRttOfForTests(id):F1} ms");
        Assert.True(allowanceAtStall >= allowanceEnd + 3, $"allowance {allowanceAtStall} -> {allowanceEnd}");
        Assert.True(end <= allowanceEnd && end < before, $"rewind {before} -> {end} ticks");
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

using System.Numerics;
using SmNet;
using SmServer;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// Death screen redesign M4 (protocol 96; owner round 4, 2026-12-01): <see cref="KillInfo"/>, the victim's killer at the kill tick. The wire (29 bytes with the kind byte,
/// refusals, an unknown kind tolerated), the simulation's record (<see cref="World.KillerAtKillOf"/>: the post-tick state, a trade, a posthumous blast) and the server
/// (only the victim receives it, repeated with the kill entry until acknowledged and 3 snapshots after, handed out once by the client). Synthetic classes, weapons and perks only.
/// </summary>
public class KillInfoTests
{
    const int SmTac = 0, CsmTac = 1;
    const int RifleChoice = 0, DartChoice = 1;

    static readonly WeaponSpec Rifle = new("test_rifle", WeaponSlot.Ranged, TriggerKind.SemiAuto, 20f, 0.2f, 30, 90, 1f, 250f, 250f, 250f, 1f, 1f, 1f, 1f, 1f);
    static readonly WeaponSpec Sidearm = new("test_sidearm", WeaponSlot.Pistol, TriggerKind.SemiAuto, 10f, 0.2f, 10, 40, 1f, 250f, 250f, 250f, 1f, 1f, 1f, 1f, 1f);
    static readonly SplashSpec Blast = new(6f, new DamageSpec(75f, 0f, 1f, 1f, 0f, 0f, false), [new(0f, 1f), new(4f, 1f), new(5f, 0.5f), new(6f, 0.05f)], true, false, "target_all");
    /// <summary>A dart: 30 m/s, no gravity, a 6 m blast on impact.</summary>
    static readonly WeaponSpec DartGun = new("test_dart_gun", WeaponSlot.Ranged, TriggerKind.SemiAuto, 10f, 0.2f, 10, 20, 0.6f, 150f, 150f, 150f, 1f, 1f, 1f, 0f, 0f)
    { Delivery = DeliveryKind.Projectile, Projectile = new ProjectileSpec("ebps\\test\\dart", 30f, 0f, "raycast", 0f, [new(0f, 0f)], true, true, false, 0, 0f, 0f, 0, null, Blast) };

    static ClassLoadout Tac(string name, Team side) => new(name, 0, 2, SimConfig.PlaceholderMeleeSteps)
    { PrimaryChoices = [0, 1], PistolChoices = [2], EquipmentChoices = [0], Side = side, Role = "tactical", DefaultPerk = 0, PerkChoices = [0, 1, 2] };

    /// <summary>Two rifle hits kill (40 health, 30 armour that the first hit takes first is left out: no shield); a long respawn so a dead killer stays dead.</summary>
    static readonly SimConfig Config = new()
    {
        Weapons = [Rifle, DartGun, Sidearm],
        Thrown = [GrenadeTests.Frag],
        Classes = [Tac("sm - tactical", Team.SpaceMarines), Tac("csm - tactical", Team.Chaos)],
        Perks = [new PerkSpec("test_perk_a", null, PerkKind.Class, 1), new PerkSpec("test_perk_b", null, PerkKind.Class, 1), new PerkSpec("test_perk_c", null, PerkKind.Class, 1)],
        HealthMax = 40f, ShieldMax = 0f, HealthRegenDelay = 1e6f, RespawnTime = 60f, MaxRewindTicks = 40,
    };
    static readonly MatchRules Rules = new() { TimeLimit = 0f };

    static World Arena(params (int Class, Vector3 At, int Primary, int Perk2)[] players)
    {
        var world = new World(Config, null, players.Select(p => new SpawnPoint(p.At, 0f)).ToArray()) { Rules = Rules };
        for (int i = 0; i < players.Length; i++) world.Spawn(i + 1, players[i].Class, players[i].Primary, perk1Choice: 0, perk2Choice: players[i].Perk2);
        for (int i = 0; i < players.Length; i++) Assert.Equal(players[i].At, world.Players[i + 1].Position);   // a later join takes the point farthest from its enemies: the layouts allow for it
        return world;
    }

    static (int, Vector3, int, int) P(int cls, float x, float y, int primary = RifleChoice, int perk2 = -1) => (cls, new Vector3(x, y, 0), primary, perk2);
    static PlayerInput Idle(int id) => new(0, 0, 0, MathF.PI, InputButtons.None);

    // ---------------------------------------------------------------- wire

    [Fact]
    public void KillInfo_is_29_bytes_with_its_kind_and_round_trips()
    {
        Assert.Equal(100, Protocol.Version);
        var info = new KillInfo(70001, 5, 62.4f, 0f, 100f, 50f, 3, -1, 23.4f, true, Equipment: 2);
        var bytes = Protocol.Write(info);
        Assert.Equal(Protocol.KillInfoBytes, bytes.Length);
        Assert.Equal(29, bytes.Length);
        Assert.Equal(24, bytes[0]);   // message kind 24
        var back = Assert.IsType<KillInfo>(Protocol.Read(bytes));
        Assert.Equal(Protocol.Quantize(info), back);
        Assert.Equal(70001 & 0xFFFF, back.Sequence);
        Assert.Equal(2, back.Equipment);
        Assert.Equal(-1, Assert.IsType<KillInfo>(Protocol.Read(Protocol.Write(info with { Equipment = -1 }))).Equipment);   // none travels as 255
        var slain = Assert.IsType<KillInfo>(Protocol.Read(Protocol.Write(info with { Perk1 = -1, KillerAlive = false })));
        Assert.Equal((-1, false), (slain.Perk1, slain.KillerAlive));
        // Out-of-range perks and equipment travel as none; negative or non-finite points as 0.
        var odd = Assert.IsType<KillInfo>(Protocol.Read(Protocol.Write(info with { Perk1 = 300, Perk2 = 255, Equipment = 999, Health = float.NaN, Distance = -2f })));
        Assert.Equal((-1, -1, -1, 0f, 0f), (odd.Perk1, odd.Perk2, odd.Equipment, odd.Health, odd.Distance));
    }

    [Fact]
    public void A_malformed_KillInfo_is_refused_and_an_unknown_kind_is_ignored()
    {
        var bytes = Protocol.Write(new KillInfo(9, 5, 10f, 5f, 40f, 30f, 0, 1, 7f, true, 0));
        Assert.Null(Protocol.Read(bytes[..^1]));                                    // truncated
        Assert.Null(Protocol.Read([.. bytes, 0]));                                  // trailing byte
        var flags = (byte[])bytes.Clone(); flags[^1] = 2;                           // an unknown flag
        Assert.Null(Protocol.Read(flags));
        var noKiller = (byte[])bytes.Clone(); noKiller[3] = 0; noKiller[4] = 0;     // killer 0
        Assert.Null(Protocol.Read(noKiller));
        var nan = (byte[])bytes.Clone(); BitConverter.GetBytes(float.NaN).CopyTo(nan, 5);   // health not finite
        Assert.Null(Protocol.Read(nan));
        var negative = (byte[])bytes.Clone(); BitConverter.GetBytes(-1f).CopyTo(negative, 24);   // distance below 0 (after perk 1, perk 2 and the equipment byte)
        Assert.Null(Protocol.Read(negative));
        Assert.Throws<ArgumentException>(() => Protocol.Write(new KillInfo(9, 0, 1f, 1f, 1f, 1f, -1, -1, 1f, true)));
        // A kind this protocol does not know (as a protocol-95 client sees kind 24) reads as nothing, and the client carries on.
        var unknown = (byte[])bytes.Clone(); unknown[0] = 99;
        Assert.Null(Protocol.Read(unknown));
    }

    [Fact]
    public void Fuzzed_KillInfo_packets_never_throw_and_read_as_nothing_or_a_valid_message()
    {
        var good = Protocol.Write(new KillInfo(300, 7, 55.5f, 12f, 100f, 50f, 4, 9, 41.2f, true, 1));
        static void Valid(Message? m)
        {
            if (m is not KillInfo k) return;
            Assert.InRange(k.Killer, 1, ushort.MaxValue);
            Assert.InRange(k.Sequence, 0, ushort.MaxValue);
            foreach (float v in new[] { k.Health, k.Shield, k.HealthMax, k.ShieldMax, k.Distance }) Assert.True(float.IsFinite(v) && v >= 0f && v <= Protocol.KillInfoMaxValue);
            foreach (int i in new[] { k.Perk1, k.Perk2, k.Equipment }) Assert.InRange(i, -1, 254);
            Assert.Equal(k, Protocol.Quantize(k));                                 // a message read back is its own quantized form
        }
        for (int n = 0; n <= good.Length; n++) Valid(Protocol.Read(good[..n]));   // every truncation
        for (int i = 0; i < good.Length; i++)
            foreach (byte v in new byte[] { 0, 1, 127, 128, 254, 255 })
            {
                var b = (byte[])good.Clone(); b[i] = v;
                Valid(Protocol.Read(b));                                           // every byte at every edge value
            }
        var rng = new Random(9601);
        for (int k = 0; k < 20000; k++)
        {
            var b = new byte[rng.Next(1, 40)];
            rng.NextBytes(b);
            if (rng.Next(2) == 0) b[0] = 24;                                       // half of them claim to be a KillInfo
            Valid(Protocol.Read(b));
        }
        // The accept path: well-formed 29-byte packets (a killer, flags 0 or 1) with random float bits; many read as messages, huge values clamped.
        int accepted = 0;
        for (int k = 0; k < 20000; k++)
        {
            var b = new byte[Protocol.KillInfoBytes];
            rng.NextBytes(b);
            b[0] = 24;
            if (b[3] == 0 && b[4] == 0) b[3] = 1;                                 // killer 0 is refused: keep it nonzero
            b[Protocol.KillInfoBytes - 1] = (byte)rng.Next(2);                    // known flags only
            if (rng.Next(2) == 0) for (int f = 0; f < 4; f++) b[5 + 4 * f + 3] &= 0x4F;   // half with small positive floats (sign bit clear, exponent kept low)
            var m = Protocol.Read(b);
            Valid(m);
            if (m is KillInfo) accepted++;
        }
        Assert.True(accepted > 1000, $"{accepted} of 20000 well-formed packets read as a KillInfo");
    }

    [Fact]
    public void Huge_finite_values_clamp_to_a_million()
    {
        var back = Assert.IsType<KillInfo>(Protocol.Read(Protocol.Write(new KillInfo(5, 2, 3e30f, 1f, 2e7f, 1f, -1, -1, float.MaxValue, true))));
        Assert.Equal((1e6f, 1e6f, 1e6f), (back.Health, back.HealthMax, back.Distance));
        Assert.Equal(1f, back.Shield);
    }

    // ---------------------------------------------------------------- simulation

    [Fact]
    public void A_kill_records_the_killers_post_tick_health_maxima_perks_and_distance()
    {
        // Player 3 wounds the killer (player 1) once in the same tick player 1's second shot kills player 2: the record shows the wound.
        var w = Arena(P(SmTac, 0, 0, perk2: 1), P(CsmTac, 0, 5), P(CsmTac, 0, -4));
        w.Step(Idle);
        Assert.Equal(MatchState.Playing, w.State);
        int k = 0;
        for (; k < 200 && w.Players[2].Alive; k++)
            w.Step(id => id switch
            {
                1 => new PlayerInput(0, 0, 0, 0f, k % 2 == 0 ? InputButtons.Fire : InputButtons.None),
                3 => new PlayerInput(0, 0, 0, 0f, k == 0 ? InputButtons.Fire : InputButtons.None),   // one shot at player 1's back
                _ => Idle(id),
            });
        var kill = Assert.Single(w.LastKills);
        Assert.Equal((1, 2), (kill.Killer, kill.Victim));
        var at = Assert.IsType<KillerAtKill>(w.KillerAtKillOf(kill.Sequence));
        Assert.True(at.Alive);
        Assert.Equal(w.Players[1].Health, at.Health);                                // the state after the tick
        Assert.Equal(20f, at.Health);                                                // one rifle hit
        Assert.Equal((40f, 0f), (at.HealthMax, at.ShieldMax));
        Assert.Equal((0, 1, 0), (at.Perk1, at.Perk2, at.Equipment));   // the equipment slot: the class's frag grenade
        Assert.Equal(Vector3.Distance(w.Players[1].Position, w.Players[2].Position), at.Distance, 4);
        Assert.Equal(5f, at.Distance, 2);
        Assert.Equal(new KillInfo(kill.Sequence, 1, 20f, 0f, 40f, 0f, 0, 1, at.Distance, true, 0), Protocol.KillInfoOf(at));
        Assert.Null(w.KillerAtKillOf(kill.Sequence + 1));
    }

    [Fact]
    public void A_trade_in_one_tick_records_both_killers_as_slain()
    {
        var w = Arena(P(SmTac, 0, 0), P(CsmTac, 0, 5));
        w.Step(Idle);
        for (int k = 0; k < 200 && w.Players[1].Alive && w.Players[2].Alive; k++)
            w.Step(id => new PlayerInput(0, 0, 0, id == 1 ? 0f : MathF.PI, k % 2 == 0 ? InputButtons.Fire : InputButtons.None));
        Assert.False(w.Players[1].Alive);
        Assert.False(w.Players[2].Alive);
        Assert.Equal(2, w.LastKills.Count);                                           // the same tick
        foreach (var kill in w.LastKills)
        {
            var at = Assert.IsType<KillerAtKill>(w.KillerAtKillOf(kill.Sequence));
            Assert.Equal(3 - kill.Victim, at.Killer);
            Assert.False(at.Alive);
            Assert.Equal((0f, 0f), (at.Health, at.Shield));
            Assert.Equal((0, 0), (at.Perk1, at.Equipment));                            // the loadout is still known
        }
    }

    [Fact]
    public void A_blast_after_its_owner_died_records_the_killer_as_slain()
    {
        // Player 1 fires a dart at player 2 (15 m: half a second of flight); player 3 shoots player 1 dead before it lands.
        var w = Arena(P(SmTac, 0, 0, DartChoice), P(CsmTac, 0, 15), P(CsmTac, 0, -5));
        w.Step(Idle);
        uint ownerDied = 0;
        for (int k = 0; k < 120 && w.Players[2].Alive; k++)
        {
            w.Step(id => id switch
            {
                1 => new PlayerInput(0, 0, 0, 0f, k == 0 ? InputButtons.Fire : InputButtons.None),
                3 => new PlayerInput(0, 0, 0, 0f, k % 2 == 0 ? InputButtons.Fire : InputButtons.None),
                _ => Idle(id),
            });
            if (ownerDied == 0 && !w.Players[1].Alive) ownerDied = w.Tick;
        }
        Assert.False(w.Players[2].Alive);
        var kill = w.KillLog.Single(e => e.Victim == 2);
        Assert.Equal(1, kill.Killer);
        Assert.True(ownerDied > 0 && ownerDied < kill.Tick, $"owner died {ownerDied}, victim {kill.Tick}");
        var at = Assert.IsType<KillerAtKill>(w.KillerAtKillOf(kill.Sequence));
        Assert.False(at.Alive);
        Assert.Equal(0f, at.Health);
        // The owner's own death (by player 3) carries player 3's state, alive.
        var first = w.KillLog.Single(e => e.Victim == 1);
        Assert.True(Assert.IsType<KillerAtKill>(w.KillerAtKillOf(first.Sequence)).Alive);
    }

    [Fact]
    public void No_record_for_a_suicide_or_a_death_without_a_killer()
    {
        var w = Arena(P(SmTac, 0, 0, DartChoice), P(CsmTac, 0, 20));
        w.Step(Idle);
        w.Step(id => id == 1 ? new PlayerInput(0, 0, 0, 0f, InputButtons.Fire, -1.4f) : Idle(id));   // at its own feet
        for (int k = 0; k < 10 && w.Players[1].Alive; k++) w.Step(Idle);
        var kill = Assert.Single(w.KillLog);
        Assert.Equal((1, 1), (kill.Killer, kill.Victim));
        Assert.Null(w.KillerAtKillOf(kill.Sequence));
        Assert.Empty(w.KillersAtKill);
        Assert.Empty(GameServer.KillInfosFor(w, 0, 1));
    }

    /// <summary>Re-review (L3): a killer no longer in the world when his kill resolves gets no record (the card shows no killer rows, not a made-up slain killer); a present killer does.</summary>
    [Fact]
    public void No_record_when_the_killer_has_left_the_world()
    {
        // A real kill by player 1 (present: recorded), then a kill event whose killer (player 7) is not in the world: no second record.
        var w = Arena(P(SmTac, 0, 0), P(CsmTac, 0, 5));
        w.Step(Idle);
        for (int k = 0; k < 200 && w.Players[2].Alive; k++) w.Step(id => id == 1 ? new PlayerInput(0, 0, 0, 0f, k % 2 == 0 ? InputButtons.Fire : InputButtons.None) : Idle(id));
        var kill = Assert.Single(w.KillLog);
        var at = Assert.Single(w.KillersAtKill);
        Assert.Equal((kill.Sequence, 1, 2, true), (at.Sequence, at.Killer, at.Victim, at.Alive));
        w.NoteKillerAtKill(new KillEvent(kill.Sequence + 1, w.Tick, 7, 2, KillCause.Weapon, 0), w.Players[2]);
        Assert.Equal(at, Assert.Single(w.KillersAtKill));
        Assert.Null(w.KillerAtKillOf(kill.Sequence + 1));
    }

    // ---------------------------------------------------------------- server

    [Fact]
    public void KillInfosFor_follows_the_kill_entries_window_and_names_only_the_victim()
    {
        var w = Arena(P(SmTac, 0, 0), P(CsmTac, 0, 5));
        w.Step(Idle);
        for (int k = 0; k < 200 && w.Players[2].Alive; k++) w.Step(id => id == 1 ? new PlayerInput(0, 0, 0, 0f, k % 2 == 0 ? InputButtons.Fire : InputButtons.None) : Idle(id));
        var kill = Assert.Single(w.KillLog);
        var info = Assert.Single(GameServer.KillInfosFor(w, 0, 2));
        Assert.Equal(Protocol.KillInfoOf(w.KillerAtKillOf(kill.Sequence)!.Value), info);
        Assert.Empty(GameServer.KillInfosFor(w, 0, 1));                               // the killer gets none
        Assert.Empty(GameServer.KillInfosFor(w, 0, 0));                               // nor a spectator
        Assert.Empty(GameServer.KillInfosFor(w, kill.Sequence, 2));                   // acknowledged: no more
        for (int k = 0; k < 40; k++) w.Step(Idle);
        Assert.Single(GameServer.KillInfosFor(w, 0, 2));                              // until then it repeats (as the entry does)
    }

    /// <summary>Records every KillInfo the server sends and which player each connection's snapshots are for.</summary>
    sealed class KillInfoSpy(IServerTransport inner) : IServerTransport
    {
        public readonly List<(int Connection, KillInfo Info)> Sent = new();
        public readonly Dictionary<int, int> PlayerOf = new();
        public void Send(int connection, byte[] packet)
        {
            switch (Protocol.Read(packet))
            {
                case KillInfo k: Sent.Add((connection, k)); break;
                case Snapshot s when s.Self > 0: PlayerOf[connection] = s.Self; break;
            }
            inner.Send(connection, packet);
        }
        public bool TryReceive(out int connection, out byte[] packet) => inner.TryReceive(out connection, out packet);
        public void Disconnect(int connection) => inner.Disconnect(connection);
        public void Pin(int connection) => inner.Pin(connection);
    }

    [Fact]
    public void Only_the_victim_receives_it_repeated_with_the_kill_entry_and_handed_out_once()
    {
        KillInfoSpy? spy = null;
        var link = new LinkConditions(TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(5), 0.1);
        var h = new Harness(link, 17, 0, Config, new ServerOptions { Match = Rules }, wrapServer: t => spy = new KillInfoSpy(t));
        var a = h.AddClient(nonce: 100, options: new ClientOptions { RequestedClass = SmTac });
        var b = h.AddClient(nonce: 101, options: new ClientOptions { RequestedClass = CsmTac });
        var c = h.AddClient(nonce: 102, options: new ClientOptions { RequestedClass = CsmTac });
        h.Run(TimeSpan.FromSeconds(1));
        var world = h.Server.World;
        Assert.Equal(MatchState.Playing, world.State);
        var from = world.Players[a.PlayerId].Position; var to = world.Players[b.PlayerId].Position;
        float yaw = MathF.Atan2(-(to.X - from.X), to.Y - from.Y);
        h.Run(TimeSpan.FromSeconds(2), (i, t) => new PlayerInput(t, 0, 0, i == 0 ? yaw : 0f, i == 0 && t % 2 == 0 && world.ScoreOf(Team.SpaceMarines) == 0 ? InputButtons.Fire : InputButtons.None));
        h.Run(TimeSpan.FromSeconds(1.5));
        var kill = Assert.Single(world.KillLog);
        Assert.Equal((a.PlayerId, b.PlayerId), (kill.Killer, kill.Victim));
        var expected = Protocol.Quantize(Protocol.KillInfoOf(world.KillerAtKillOf(kill.Sequence)!.Value));
        Assert.True(expected.KillerAlive);
        Assert.Equal(40f, expected.Health);                                           // nobody shot back
        // On the wire: only to b's connection, more than once (with each snapshot carrying the entry until acknowledged), always the same values.
        Assert.NotNull(spy);
        Assert.NotEmpty(spy!.Sent);
        Assert.All(spy.Sent, s => Assert.Equal(b.PlayerId, spy.PlayerOf[s.Connection]));
        Assert.All(spy.Sent, s => Assert.Equal(expected, s.Info));
        Assert.True(spy.Sent.Count >= 2, $"{spy.Sent.Count} copies");
        // On the client: handed out once.
        Assert.Equal(expected, Assert.Single(b.TakeKillInfo()));
        Assert.Empty(b.TakeKillInfo());
        Assert.Empty(a.TakeKillInfo());
        Assert.Empty(c.TakeKillInfo());
        // Acknowledged: once the entry has left the snapshots and the 3 after-acknowledgement copies are out, no more copies.
        h.Run(TimeSpan.FromSeconds(1));
        int copies = spy.Sent.Count;
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(copies, spy.Sent.Count);
        Assert.Empty(b.TakeKillInfo());                                              // late copies are not handed out again
    }

    [Fact]
    public void A_killer_message_goes_out_with_three_snapshots_after_its_acknowledgement_then_stops()
    {
        var tail = new Dictionary<int, int>();
        Assert.Empty(GameServer.KillInfoTailStep(tail, acked: 4, current: [5]));    // unacknowledged: sent with the entry, nothing extra
        Assert.Empty(GameServer.KillInfoTailStep(tail, acked: 4, current: [5]));
        var after = new List<int>();
        for (int s = 0; s < 6; s++) after.AddRange(GameServer.KillInfoTailStep(tail, acked: 5, current: []));
        Assert.Equal([5, 5, 5], after);                                             // exactly 3 copies after the acknowledgement
        Assert.Empty(tail);
        // An entry that left the window unacknowledged (pruned) is dropped, not resent.
        GameServer.KillInfoTailStep(tail, acked: 0, current: [9]);
        Assert.Empty(GameServer.KillInfoTailStep(tail, acked: 0, current: []));
        Assert.Empty(tail);
    }
}

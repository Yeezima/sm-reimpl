using Xunit.Abstractions;
using System.Net;
using System.Numerics;
using SmServer;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// N2: the independent review's follow-ups on netcode 722eca7e (lead 50 notes, review-netcode-722eca7e-fable.md). F1 pins the snapshot wire of rich states against the
/// serializer before that change; F2 checks the client's body-view cache against a fresh computation under loss, a config change and added solids; F6 covers the
/// server's player index across join, leave, replacement and time-outs, the merged input buffer's first-copy acknowledgement and arrival, the client's sorted
/// prediction history under loss and reordering, and the UDP receive buffer. Synthetic data only.
/// </summary>
public class NetcodeFollowupTests(ITestOutputHelper output)
{
    // ---- F1: golden bytes of rich states ----

    /// <summary>
    /// Written once by the serializer of 2b032d296 (main before netcode 722eca7e; <c>Protocol.Write</c>, from a source export of that commit built apart) from exactly
    /// <see cref="RichSnapshot"/> below, and pinned as literals: the prepared fan-out and every later change must write the same bytes. Self 3 (a slim record made full),
    /// self 0 (a spectator) and self 16 (the last slim record, just before the lean block).
    /// sprint-ramp-1213 (protocol 100) recaptured self 3 and self 16 (self 0 has no own record and is unchanged): the own record's sprint ramp byte, one 00 right after the flinch byte
    /// (byte 254 for self 3, 878 for self 16), takes the 1200-byte snapshot to 1201, past <see cref="Protocol.SnapshotBudget"/>, so the writer's budget rule leaves out the last lean record:
    /// the lean count byte 4 becomes 3 and that record's 33 bytes go (1168 bytes). Checked 2026-12-14 by rebuilding each new string from the old one with exactly these three edits; nothing else differs.
    /// </summary>
    const string RichSelf3 = "05400D0300360D03000400F4FF05E803020000000000800000000000E903020101600000800000C0FFFFEA03020002C0000080000080FFFFEB0302010020010080000040FFFFEC0302000180010080000000FFFF9001000000000088C1000000000000803F000000800000003F0000A03F0000C0BF9A99993E83400000000000000000000002000000000068C10000403F0000A03F000000BF0000003F0000A03FB81EA5BFB91E853E228101011701CDCC4C3D010903000000000040C10000C03F0000C03F000080BF0000003F0000A03F713D8ABFAF47613E274202002642CDCCCC3D4212FF3F022200000000000000000000000000000000000000000200CDCC4C3E0000000000000000000080420000E0410C006600070015000000003E000000000000803F0000000000000000010000803E0000803F0000000000000000CDCC4C3E0000000000004A06000200B81E053F020202FF0000000000000000000004000000000008000204000000000018C1000010400000E03F0000C0BF0000003F0000A03F52B85EBFEC51383EA383030106039A99193E830B050000000000E0C00000404000000040000000C00000003F0000A03FC3F528BF2A5C0F3E034001001700CDCC4C3EC40406000000000090C00000704000001040000020C00000003F0000A03F6866E6BED0CCCC3D2A81020124010000803E051D07000000000000C00000904000002040000040C00000003F0000A03F90C275BE94C2753DA142010004029A99993E0006080000000000003F0000A84000003040000060C00000003F0000A03FC0C2F5BC10D7A33C2383010115433333B33E810F09000000000040400000C04000004040000080C00000003F0000A03FE851383E00D7A3BC134002002400CDCCCC3EC2100A0000000000B0400000D84000005040000090C00000003F0000A03F14AEC73E88C275BDA281040106016766E63E03090B000000000000410000F040000060400000A0C00000003F0000A03F9899193FC8CCCCBD2342010017020000003F44020C0000000000284100000441000070400000B0C00000003F0000A03F285C4F3F285C0FBE238302012603CDCC0C3F851B0D0000000000504100001041000080400000C0C00000003F0000A03F5C8F823FEA5138BE8340020004009A99193F00040E0000000000784100001C41000088400000D0C00000003F0000A03FA4709D3FAC4761BE2281010115016766263F010D0F0000000000904100002841000090400000E0C00000003F0000A03FEA51B83FB81E85BE2342020024023333333F4216100000000000A44100003441000098400000F0C00000003F0000A03F3233D33F989999BEA383000104030000403F830F031100C0050000030040010000FE20005000C84B26F2034001001500CDCC4C3FC4001200600600300300500100E0FD20005000565485F02281020126419A99593F05191300000700600300600100C0FD20005000E55CE3EEA342030004026766663F000212B80B000007000B0002370002000300FE01003800040001008300400205FF1A40090078002D0002040003008004010378A0002000C0FF540321A0002000C0FFA80378A0002000C0FFF10371A0002000C0FF";
    const string RichSelf0 = "05400D0300360D03000400F4FF05E803020000000000800000000000E903020101600000800000C0FFFFEA03020002C0000080000080FFFFEB0302010020010080000040FFFFEC0302000180010080000000FFFF9001000000000088C1000000000000803F000000800000003F0000A03F0000C0BF9A99993E83400000000000000000000002000000000068C10000403F0000A03F000000BF0000003F0000A03FB81EA5BFB91E853E228101011701CDCC4C3D010903000000000040C10000C03F0000C03F000080BF0000003F0000A03F713D8ABFAF47613E234202002642CDCCCC3D421204000000000018C1000010400000E03F0000C0BF0000003F0000A03F52B85EBFEC51383EA383030106039A99193E830B050000000000E0C00000404000000040000000C00000003F0000A03FC3F528BF2A5C0F3E034001001700CDCC4C3EC40406000000000090C00000704000001040000020C00000003F0000A03F6866E6BED0CCCC3D2A81020124010000803E051D07000000000000C00000904000002040000040C00000003F0000A03F90C275BE94C2753DA142010004029A99993E0006080000000000003F0000A84000003040000060C00000003F0000A03FC0C2F5BC10D7A33C2383010115433333B33E810F09000000000040400000C04000004040000080C00000003F0000A03FE851383E00D7A3BC134002002400CDCCCC3EC2100A0000000000B0400000D84000005040000090C00000003F0000A03F14AEC73E88C275BDA281040106016766E63E03090B000000000000410000F040000060400000A0C00000003F0000A03F9899193FC8CCCCBD2342010017020000003F44020C0000000000284100000441000070400000B0C00000003F0000A03F285C4F3F285C0FBE238302012603CDCC0C3F851B0D0000000000504100001041000080400000C0C00000003F0000A03F5C8F823FEA5138BE8340020004009A99193F00040E0000000000784100001C41000088400000D0C00000003F0000A03FA4709D3FAC4761BE2281010115016766263F010D0F0000000000904100002841000090400000E0C00000003F0000A03FEA51B83FB81E85BE2342020024023333333F4216100000000000A44100003441000098400000F0C00000003F0000A03F3233D33F989999BEA383000104030000403F830F041100C0050000030040010000FE20005000C84B26F2034001001500CDCC4C3FC4001200600600300300500100E0FD20005000565485F02281020126419A99593F05191300000700600300600100C0FD20005000E55CE3EEA342030004026766663F00021400A00700900300700100A0FD20005000736542ED2383010117033333733F810B12B80B000007000B0002370002000300FE01003800040001008300400205FF1A40090078002D0002040003008005010378A0002000C0FF540321A0002000C0FFA80378A0002000C0FFF10371A0002000C0FFC303F8A0002000C0FF";
    const string RichSelf16 = "05400D0300360D03000400F4FF05E803020000000000800000000000E903020101600000800000C0FFFFEA03020002C0000080000080FFFFEB0302010020010080000040FFFFEC0302000180010080000000FFFF9001000000000088C1000000000000803F000000800000003F0000A03F0000C0BF9A99993E83400000000000000000000002000000000068C10000403F0000A03F000000BF0000003F0000A03FB81EA5BFB91E853E228101011701CDCC4C3D010903000000000040C10000C03F0000C03F000080BF0000003F0000A03F713D8ABFAF47613E234202002642CDCCCC3D421204000000000018C1000010400000E03F0000C0BF0000003F0000A03F52B85EBFEC51383EA383030106039A99193E830B050000000000E0C00000404000000040000000C00000003F0000A03FC3F528BF2A5C0F3E034001001700CDCC4C3EC40406000000000090C00000704000001040000020C00000003F0000A03F6866E6BED0CCCC3D2A81020124010000803E051D07000000000000C00000904000002040000040C00000003F0000A03F90C275BE94C2753DA142010004029A99993E0006080000000000003F0000A84000003040000060C00000003F0000A03FC0C2F5BC10D7A33C2383010115433333B33E810F09000000000040400000C04000004040000080C00000003F0000A03FE851383E00D7A3BC134002002400CDCCCC3EC2100A0000000000B0400000D84000005040000090C00000003F0000A03F14AEC73E88C275BDA281040106016766E63E03090B000000000000410000F040000060400000A0C00000003F0000A03F9899193FC8CCCCBD2342010017020000003F44020C0000000000284100000441000070400000B0C00000003F0000A03F285C4F3F285C0FBE238302012603CDCC0C3F851B0D0000000000504100001041000080400000C0C00000003F0000A03F5C8F823FEA5138BE8340020004009A99193F00040E0000000000784100001C41000088400000D0C00000003F0000A03FA4709D3FAC4761BE2281010115016766263F010D0F0000000000904100002841000090400000E0C00000003F0000A03FEA51B83FB81E85BE2342020024023333333F4216100000000000A44100003441000098400000F0C00000003F0000A03F3233D33F989999BEA783000104030000403F830FFF3F027000000000000000000000000000000000000000000000CDCC4C3E00000000000000000000B4420000704119007300070015000000003E000000000000F0400000000000000000010000803E0000803F000000000000000000000000000000000000132D000F006666263F030000FF000000000000000000008100000000003C0003031100C0050000030040010000FE20005000C84B26F2034001001500CDCC4C3FC4001200600600300300500100E0FD20005000565485F02281020126419A99593F05191300000700600300600100C0FD20005000E55CE3EEA342030004026766663F000212B80B000007000B0002370002000300FE01003800040001008300400205FF1A40090078002D0002040003008004010378A0002000C0FF540321A0002000C0FFA80378A0002000C0FFF10371A0002000C0FF";

    static PlayerState Rich(int id, int k) => new(id, new Vector3(2.5f * k - 17f, 0.75f * k, 1f + 0.25f * k), new Vector3(-0.5f * k, 0.5f, 1.25f), 0.21f * k - 1.5f, k % 4 != 1)
    {
        Alive = k != 6, Class = k % 4, Team = k % 2 == 0 ? Team.SpaceMarines : Team.Chaos, Slot = (WeaponSlot)(k % 3), Primary = k % 5, Pistol = 1, Second = 2, MeleeChoice = k % 2,
        Pitch = 0.3f - 0.04f * k, Aiming = k % 3 == 0, Health = 60f + 2 * k, Shield = 30f - k, Clip = 10 + k, Reserve = 100 + k, OtherClip = 7, OtherReserve = 21, Grenades = k % 3,
        Cooldown = 0.125f, ReloadLeft = k == 3 ? 0.75f : 0f, SinceDamage = 0.5f * k, Heat = 0.25f, SinceHeat = 1f, MeleeLock = 0.2f,
        // melee: a heavy swing with a queued light follow-up and a direction
        MeleeStep = k % 4, MeleeTime = 0.05f * k, MeleeQueued = k % 2 == 1, MeleeHeld = k % 3 == 1, MeleeHeavy = k % 5 == 2, MeleeQueuedHeavy = k % 2 == 1, MeleeHeavyHeld = k == 3,
        MeleeDirection = k % 4 == 0 ? EvadeDirection.Forward : (EvadeDirection)(k % 8),
        // evade
        EvadeTicks = k % 6, EvadeDirection = (EvadeDirection)((k + 3) % 8), EvadeLock = k % 3,
        // jump pack
        Jump = (JumpPhase)(k % 4), JumpTicks = 3 * k, JumpMark = k, JumpPower = 0.5f + 0.01f * k, JumpHeld = k % 2 == 0, JumpHolding = k % 3 == 0, JumpCut = k % 4 == 2 && k % 3 != 0,
        JumpDashDirection = (EvadeDirection)(k % 8),
        // brace
        Brace = (BracePhase)(k % 3), BraceTicks = (BracePhase)(k % 3) is BracePhase.Entering or BracePhase.Exiting ? 1 + k % 5 : 0,
        // damage mark
        DamageCount = (byte)(k % 8), DamageShield = k % 2 == 1, DamageHealth = k % 3 == 2,
        Charging = k == 5, Throwing = k == 8, FlinchTicks = k % 3,  BlindTicks = k == 3 ? 12 : 0,
        FireHeld = k % 2 == 0, SwitchHeld = k == 3, ChargeTime = 0.1f * (k % 3), ReadyTicks = 4 * k, RaiseTicks = k % 6,
    };

    /// <summary>20 records (the last 4 lean), every other block filled: projectiles, the match, kills, Seize Ground points, the hit block and shots from slim and lean shooters.</summary>
    static Snapshot RichSnapshot(int self)
    {
        var players = Enumerable.Range(0, 20).Select(k => Rich(k + 1, k)).ToArray();
        return new Snapshot(200_000, 199_990, 4, players, Self: self,
            Projectiles: [.. Enumerable.Range(0, 5).Select(k => new ProjectileView(1000 + k, 2, k % 2, new Vector3(k * 1.5f, 2f, -k), (ProjectileFlags)(k % 3)))],
            Match: new MatchView(MatchState.Playing, Team.None, 3000, 7, 11, GameMode.SeizeGround),
            Kills: [new KillView(55, 2, 3, KillCause.Weapon, 1, Vector3.UnitZ, true), new KillView(56, 4, 1, KillCause.Melee, 0, -Vector3.UnitX, false)],
            Points: [new ControlPointView(Team.SpaceMarines, Team.SpaceMarines, 1f, false), new ControlPointView(Team.Chaos, Team.SpaceMarines, 0.25f, true)],
            Hits: new HitView(9, 120, 45, 2, 4, HitFlags.Head | HitFlags.Killed, 0f, 0.5f),
            Shots: [.. new[] { 2, 5, 9, 18, 20 }.Select((shooter, k) => new ShotView(shooter, 3, k % 2, (ShotHit)(k % 4), (ShotHit)(k % 4) == ShotHit.World ? 4 : -1, players[shooter - 1].Position + new Vector3(5f, 1f, -2f), k, k == 1))],
            InputSlack: -12, Lean: 4);
    }

    [Theory]
    [InlineData(3, RichSelf3)]
    [InlineData(0, RichSelf0)]
    [InlineData(16, RichSelf16)]
    public void Rich_snapshots_write_the_bytes_of_the_serializer_before_netcode_722eca7e(int self, string golden)
    {
        var snapshot = RichSnapshot(self);
        var bytes = Protocol.Write(snapshot);
        Assert.Equal(golden, Convert.ToHexString(bytes));
        // The prepared fan-out shares the slim records only without a lean block; with one it falls back: the same bytes either way.
        Assert.Equal(golden, Convert.ToHexString(Protocol.WriteSnapshot(snapshot, Protocol.PrepareSnapshotPlayers(snapshot.Players))));
        var plain = snapshot with { Lean = 0, Players = snapshot.Players[..16] };
        Assert.Equal(Protocol.Write(plain), Protocol.WriteSnapshot(plain, Protocol.PrepareSnapshotPlayers(plain.Players)));
        Assert.NotNull(Protocol.Read(bytes));
    }

    // ---- F2: the body-view cache ----

    /// <summary>Added content's solids as a stub: one fixed body more at every tick (a new view each time, as MusouSolids does).</summary>
    sealed class OneSolid : IExtrasSolids
    {
        public int Calls;
        public void AddBodies(uint tick, ref BodyView? view)
        {
            if (view is null) return;
            Calls++;
            view = view.With([new PlayerBody(60_000, new Vector3(3, 0, 3), new Vector3(3, 0, 3), 1f, 3f, Fixed: true)]);
        }
        public IReadOnlyDictionary<int, PlayerState> WithLockTargets(uint tick, in PlayerState self, IReadOnlyDictionary<int, PlayerState> view) => view;
    }

    static void AssertSameBodies(BodyView? expected, BodyView? actual)
    {
        Assert.Equal(expected is null, actual is null);
        if (expected is null) return;
        Assert.Equal(expected.Self, actual!.Self);
        Assert.Equal(expected.Bodies, actual.Bodies);
    }

    [Fact]
    public void The_body_view_cache_answers_as_a_fresh_computation_under_loss_a_config_change_and_added_solids()
    {
        var h = new Harness(CustomFixture.Lossy, seed: 21, clients: 4);
        var c = h.Clients[0];
        int compared = 0, withSolid = 0;
        void Compare()
        {
            foreach (var input in c.HistoryInputsForTests)
            {
                // Twice through the cache (a replay hits it), then afresh.
                var first = c.BodiesForTests(input);
                var again = c.BodiesForTests(input);
                AssertSameBodies(c.UncachedBodiesForTests(input), first);
                AssertSameBodies(first, again);
                if (first is not null) compared++;
                if (c.ExtrasSolids is not null && first is not null) { Assert.Single(first.Bodies, b => b.Id == 60_000); withSolid++; }
            }
        }
        h.Run(TimeSpan.FromSeconds(3), Harness.Scripted, after: () => { if (h.Clock.Now.Milliseconds % 50 == 0) Compare(); });
        // A config change between replays (a Challenge's rules do this): the cache must not answer from the old config.
        c.ConfigForTests = c.ConfigForTests with { CapsuleRadius = c.ConfigForTests.CapsuleRadius * 1.5f };
        Compare();
        // Added solids: added on each answer, never stored in the cached view (no second copy on a replay).
        var solid = new OneSolid();
        c.ExtrasSolids = solid;
        h.Run(TimeSpan.FromSeconds(1), Harness.Scripted, after: () => { if (h.Clock.Now.Milliseconds % 50 == 0) Compare(); });
        output.WriteLine($"compared {compared} views, {withSolid} with the solid ({solid.Calls} calls)");
        Assert.True(compared > 500);
        Assert.True(withSolid > 100);
    }

    // ---- F6: the player index, the merged input buffer, the history, the receive buffer ----

    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(10), TimeSpan.Zero, 0);
    static IPEndPoint At(string ip, int port) => new(IPAddress.Parse(ip), port);

    [Fact]
    public void The_player_index_follows_joins_leaves_replacements_spectators_and_time_outs()
    {
        var h = new Harness(Link, seed: 2, clients: 0, serverOptions: new ServerOptions { JoinInterval = TimeSpan.Zero });
        void Check(int players)
        {
            Assert.True(h.Server.PeerIndexConsistentForTests());
            Assert.Equal(players, h.Server.Players.Count + h.Server.Spectators.Count);
        }
        var a = h.Net.Connect(At("10.0.0.1", 1000));
        var (idA, sessionA) = CustomFixture.Join(h, a, CustomFixture.HelloFor(h, 1));
        var b = h.Net.Connect(At("10.0.0.2", 1000));
        var (idB, _) = CustomFixture.Join(h, b, CustomFixture.HelloFor(h, 2));
        var spectator = h.Net.Connect(At("10.0.0.3", 1000));
        CustomFixture.Join(h, spectator, CustomFixture.HelloFor(h, 3) with { Flags = Hello.SpectatorFlag });
        Check(3);
        // Replaced: a new client (another nonce) on b's address takes a new id; the old one is gone from the index.
        var (idB2, _) = CustomFixture.Join(h, b, CustomFixture.HelloFor(h, 22));
        Assert.NotEqual(idB, idB2);
        Assert.False(h.Server.World.Players.ContainsKey(idB));
        Check(3);
        // Left.
        a.Send(Protocol.Write(new Leave(sessionA)));
        CustomFixture.RunUntil(h, () => false, TimeSpan.FromMilliseconds(30));
        Assert.False(h.Server.World.Players.ContainsKey(idA));
        Check(2);
        // Timed out: the replacing client and the spectator stay silent past the 5 s peer timeout.
        CustomFixture.RunUntil(h, () => false, TimeSpan.FromSeconds(6));
        Assert.False(h.Server.World.Players.ContainsKey(idB2));
        Check(0);
        // A fresh join after all that indexes cleanly.
        var c = h.Net.Connect(At("10.0.0.4", 1000));
        var (idC, _) = CustomFixture.Join(h, c, CustomFixture.HelloFor(h, 4));
        Assert.True(h.Server.World.Players.ContainsKey(idC));
        Check(1);
    }

    /// <summary>
    /// SEC-1 re-review (finding 1): an identical later copy (the client's redundancy) keeps the first copy's acknowledgement and arrival, so a lost first copy costs
    /// the input nothing; a copy whose content differs is a new input, stamped with its own arrival and the acknowledgement of its batch (so an early placeholder
    /// cannot lend its wait to a shot added later: <see cref="Sec1HardeningTests"/> has the attack).
    /// </summary>
    [Fact]
    public void A_repeated_input_keeps_its_first_copys_acknowledgement_and_arrival_and_a_changed_one_is_stamped_anew()
    {
        var h = new Harness(Link, seed: 3, clients: 0, serverOptions: new ServerOptions { JoinInterval = TimeSpan.Zero });
        var raw = h.Net.Connect(At("10.0.0.5", 1000));
        var (id, session) = CustomFixture.Join(h, raw, CustomFixture.HelloFor(h, 5));
        CustomFixture.RunUntil(h, () => h.Server.World.Tick > 60, TimeSpan.FromSeconds(3));
        uint w = h.Server.World.Tick;
        uint same = w + 6, changed = w + 7, ack1 = w - 5;
        var first = new PlayerInput(same, 0.1f, 0, 0, InputButtons.None, BodyTick: same - PlayerCollision.MaxBodyLagTicks);
        var other = first with { Tick = changed, BodyTick = changed - PlayerCollision.MaxBodyLagTicks };
        raw.Send(Protocol.Write(new InputBatch([first, other], session, ack1)));
        CustomFixture.RunUntil(h, () => h.Server.BufferedInputsForTests(id).Count > 1, TimeSpan.FromMilliseconds(50));
        var (_, bufferedAck, arrival, _) = Assert.Single(h.Server.BufferedInputsForTests(id), b => b.Tick == same);
        Assert.Equal(ack1, bufferedAck);
        var otherArrival = Assert.Single(h.Server.BufferedInputsForTests(id), b => b.Tick == changed).Arrival;
        CustomFixture.RunUntil(h, () => false, TimeSpan.FromMilliseconds(60));
        uint ack2 = h.Server.World.Tick;
        // The redundancy resends the first input unchanged; the second comes again with other content (what an honest client never sends).
        raw.Send(Protocol.Write(new InputBatch([first, other with { MoveX = 0.9f }], session, ack2)));
        CustomFixture.RunUntil(h, () => false, TimeSpan.FromMilliseconds(15));
        var again = Assert.Single(h.Server.BufferedInputsForTests(id), b => b.Tick == same);
        Assert.Equal((ack1, arrival, 0.1f), (again.Ack, again.Arrival, again.Input.MoveX));   // the identical copy: first copy's ack and arrival
        var restamped = Assert.Single(h.Server.BufferedInputsForTests(id), b => b.Tick == changed);
        Assert.Equal((ack2, 0.9f), (restamped.Ack, restamped.Input.MoveX));   // the changed copy: its own batch's ack, its own content
        Assert.True(restamped.Arrival > otherArrival, "the changed copy is stamped with its own arrival");
        var applied = new Dictionary<uint, PlayerInput>();
        h.Server.AppliedInputHookForTests = (player, input) => { if (player == id && input.Tick is var t && (t == same || t == changed)) applied[t] = input; };
        Assert.True(CustomFixture.RunUntil(h, () => applied.Count == 2, TimeSpan.FromMilliseconds(400)));
        Assert.Equal(0.9f, applied[changed].MoveX);
        // The body tick is bounded by the acknowledgement each buffered copy holds (ack - 7): the first copy's for the identical resend, the later batch's for the changed one.
        Assert.Equal(ack1 - 7, applied[same].BodyTick);
        Assert.Equal(ack2 - 7, applied[changed].BodyTick);
        Assert.DoesNotContain(h.Server.BufferedInputsForTests(id), b => b.Tick <= changed);
    }

    [Fact]
    public void The_prediction_history_stays_sorted_contiguous_and_bounded_under_loss_and_reordering()
    {
        // 60 ms one way with 40 ms jitter (packets overtake each other) and 15 % loss.
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(40), 0.15), seed: 31, clients: 2);
        var c = h.Clients[0];
        int checks = 0;
        h.Run(TimeSpan.FromSeconds(6), Harness.Scripted, after: () =>
        {
            if (c.Status != ClientStatus.Connected || h.Clock.Now.Milliseconds % 25 != 0) return;
            var ticks = c.HistoryTicksForTests;
            Assert.True(ticks.Count <= new ClientOptions().MaxHistory);
            for (int i = 1; i < ticks.Count; i++) Assert.Equal(ticks[i - 1] + 1, ticks[i]);   // ascending, one per predicted tick
            Assert.Equal(ticks, c.HistoryInputsForTests.Select(x => x.Tick));
            if (ticks.Count > 0) Assert.Equal(c.Tick, ticks[^1]);
            checks++;
        });
        Assert.True(checks > 100);
        Assert.Equal(ClientStatus.Connected, c.Status);
        var errors = c.CorrectionErrors.Skip(c.CorrectionErrors.Count / 2).ToList();
        output.WriteLine($"checks {checks}, history {c.HistoryTicksForTests.Count}, p95 correction {Harness.Percentile(errors, 0.95):0.000} m");
        Assert.True(Harness.Percentile(errors, 0.95) < 0.05, "prediction still agrees with the server");
    }

    [Fact]
    public void The_server_socket_asks_for_a_large_receive_buffer()
    {
        using var server = new UdpServerTransport(new IPEndPoint(IPAddress.Loopback, 0));
        output.WriteLine($"receive buffer {server.ReceiveBufferBytesForTests} bytes");
        if (OperatingSystem.IsWindows()) Assert.True(server.ReceiveBufferBytesForTests >= UdpServerTransport.RequestedReceiveBufferBytes);
        else Assert.True(server.ReceiveBufferBytesForTests > 0);   // Linux clamps to net.core.rmem_max (docs/dedicated-server.md)
    }
}

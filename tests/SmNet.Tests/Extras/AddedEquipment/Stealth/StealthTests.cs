using System.Numerics;
using SmContent.Extras.AddedEquipment;
using SmNet.Extras.AddedEquipment;
using SmNet.Extras.LaserSight;
using SmServer;
using SmSim;
using SmSim.Extras.AddedEquipment;
using SmSim.Extras.LaserSight;

namespace SmNet.Tests.Extras.AddedEquipment.Stealth;

/// <summary>
/// stims-1213 T4: the stealth field (Classic Extended; docs/added-content.md section 21). Activation at the release for 8 s; each attack kind ends it and no non-attack does; the 30 s cooldown and
/// the charge back; the kill reset in and out of the window; the server leaves the stealthed player out of an enemy's snapshot and sends the list only to himself (and allies); outside Classic
/// Extended nothing. Synthetic configs only.
/// </summary>
public class StealthTests
{
    static readonly ThrownSpec Frag = GrenadeTests.Frag with { Name = AddedEquipmentItems.FragFile };

    /// <summary>Stim 0, frag 1, smoke 2, stealth 3, overshield 4; one-hit kills (health 1) when <paramref name="fragile"/>.</summary>
    static SimConfig Extended(bool fragile = false)
    {
        var c = AddedEquipmentItems.Append(StimTests.Config with { Thrown = [StimTests.Config.Thrown[0], Frag] }, null) with { Extras = ContentExtras.All };
        return fragile ? c with { HealthMax = 1f } : c;
    }

    const int StealthItem = 3;

    static World Arena(SimConfig c, float gap = 10f)
    {
        var w = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0f, gap, 0f), 0f)]);
        w.Spawn(1, 0, equipmentChoice: StealthItem);
        w.Spawn(2, 1, equipmentChoice: 0);
        return w;
    }

    static void Step(World w, InputButtons one = InputButtons.None) =>
        w.Step(id => new PlayerInput(0, 0f, 0f, id == 2 ? MathF.PI : 0f, id == 1 ? one : InputButtons.None) with { ViewTick = w.Tick });

    /// <summary>Presses the item and steps past its release (0.3 s): the field is on.</summary>
    static StealthField Activate(World w)
    {
        Step(w, InputButtons.Grenade);
        for (int k = 0; k < 15 && !w.Stealthed(1); k++) Step(w);
        Assert.True(w.Stealthed(1));
        return w.StealthFields[1];
    }

    [Fact]
    public void The_field_starts_at_the_release_lasts_8_s_and_spends_the_item_for_30_s()
    {
        var c = Extended();
        var w = Arena(c);
        var f = Activate(w);
        Assert.Equal(f.StartTick + 8u * (uint)c.TickRate, f.EndTick);
        Assert.Equal(f, Assert.Single(w.StealthStartedThisTick));
        Assert.Equal(0, w.Players[1].Grenades);
        Assert.InRange(w.Players[1].GrenadeCooldown, 29.5f, 30f);
        while (w.Tick < f.EndTick - 1) Step(w);
        Assert.True(w.Stealthed(1));
        Step(w);
        Assert.False(w.Stealthed(1));
        Assert.Equal(StealthEnd.Expired, Assert.Single(w.StealthEndedThisTick).Why);
        // Charge back: spent until the cooldown runs out, then ready again.
        while (w.Players[1].GrenadeCooldown > 0f) { Assert.Equal(0, w.Players[1].Grenades); Step(w); }
        Step(w);
        Assert.Equal(1, w.Players[1].Grenades);
        Assert.True(w.Tick - f.StartTick <= 30u * (uint)c.TickRate + 2);
    }

    [Fact]
    public void A_shot_ends_it_on_the_tick_it_leaves_the_barrel()
    {
        var w = Arena(Extended());
        Activate(w);
        for (int k = 0; k < 40 && w.Stealthed(1); k++) Step(w, k % 2 == 0 ? InputButtons.Fire : InputButtons.None);   // the use blocks the weapon to 0.9 s, then the trigger
        Assert.False(w.Stealthed(1));
        Assert.Contains(w.LastShots, s => s.Shooter == 1);
        var ended = Assert.Single(w.StealthEndedThisTick);
        Assert.Equal((StealthEnd.Attack, "shot"), (ended.Why, ended.Attack));
    }

    [Fact]
    public void Each_attack_start_ends_it_and_no_other_change_does()
    {
        var idle = new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Alive = true, Health = 100f };
        Assert.Equal("charge", StealthRules.AttackStarted(idle, idle with { Charging = true }));
        Assert.Equal("melee", StealthRules.AttackStarted(idle, idle with { MeleeStep = 1 }));
        Assert.Equal("melee", StealthRules.AttackStarted(idle with { MeleeStep = 1, MeleeTime = 0.4f }, idle with { MeleeStep = 2, MeleeTime = 0f }));   // the next combo step
        Assert.Equal("melee", StealthRules.AttackStarted(idle with { MeleeStep = 1, MeleeTime = 0.4f }, idle with { MeleeStep = 1, MeleeTime = 0.03f }));   // the same step again
        Assert.Equal("melee", StealthRules.AttackStarted(idle, idle with { MeleeStep = 1, MeleeHeavy = true }));   // a heavy strike
        Assert.Equal("rush", StealthRules.AttackStarted(idle, idle with { Rush = RushPhase.Rush }));
        Assert.Equal("rush", StealthRules.AttackStarted(idle, idle with { Rush = RushPhase.DashAttack }));
        Assert.Equal("rush", StealthRules.AttackStarted(idle, idle with { Rush = RushPhase.Collision }));
        Assert.Equal("rush", StealthRules.AttackStarted(idle, idle with { Rush = RushPhase.DashCollision }));
        Assert.Equal("ground pound", StealthRules.AttackStarted(idle with { Jump = JumpPhase.Hang }, idle with { Jump = JumpPhase.Dive }));
        Assert.Equal("slash", StealthRules.AttackStarted(idle with { Jump = JumpPhase.Hang }, idle with { Jump = JumpPhase.Dive, JumpSlash = true }));
        Assert.Equal("remote detonation", StealthRules.AttackStarted(idle, idle with { DetonateHeld = true }));
        // No attack: a melee step running on, a charge held, reloading, switching, aiming, sprinting, jumping, using equipment, picking up, damage taken, dying.
        Assert.Null(StealthRules.AttackStarted(idle with { MeleeStep = 1, MeleeTime = 0.1f }, idle with { MeleeStep = 1, MeleeTime = 0.13f }));
        Assert.Null(StealthRules.AttackStarted(idle with { Charging = true }, idle with { Charging = true }));
        Assert.Null(StealthRules.AttackStarted(idle with { Rush = RushPhase.Rush }, idle with { Rush = RushPhase.Collision }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { ReloadHeld = true }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { Aiming = true }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { Jump = JumpPhase.TakeOff }));
        Assert.Null(StealthRules.AttackStarted(idle with { Jump = JumpPhase.TakeOff }, idle with { Jump = JumpPhase.Ascent }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { Throwing = true, Grenades = 0 }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { Health = 20f, Shield = 0f }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { Alive = false, MeleeStep = 1 }));   // death is its own end
    }

    [Fact]
    public void Walking_and_pressing_the_spent_item_again_do_not_end_it()
    {
        var w = Arena(Extended());
        Activate(w);
        for (int k = 0; k < 30; k++)
            w.Step(id => new PlayerInput(0, id == 1 ? 1f : 0f, 0f, id == 2 ? MathF.PI : 0f, id == 1 && k % 10 == 0 ? InputButtons.Grenade : InputButtons.None) with { ViewTick = w.Tick });
        Assert.True(w.Stealthed(1));
        Assert.Empty(w.StealthEndedThisTick);
    }

    /// <summary>Fires until player 2 dies (one hit kills); returns the kill's tick.</summary>
    static uint ShootUntilKill(World w)
    {
        for (int k = 0; k < 60; k++)
        {
            Step(w, k % 2 == 0 ? InputButtons.Fire : InputButtons.None);
            if (w.LastKills.Count > 0) return w.LastKills[0].Tick;
        }
        throw new Xunit.Sdk.XunitException("no kill in 60 ticks");
    }

    [Fact]
    public void An_enemy_kill_within_8_s_makes_the_item_ready_at_once()
    {
        var w = Arena(Extended(fragile: true));
        var f = Activate(w);
        uint kill = ShootUntilKill(w);
        Assert.True(kill - f.StartTick < 8u * 30u);
        Step(w);
        var reset = Assert.Single(w.StealthResetsThisTick);
        Assert.Equal((1, 2, kill), reset);
        Assert.Equal((1, 0f), (w.Players[1].Grenades, w.Players[1].GrenadeCooldown));
    }

    [Fact]
    public void A_kill_after_the_window_does_not()
    {
        var w = Arena(Extended(fragile: true));
        var f = Activate(w);
        while (w.Tick < f.StartTick + 8u * 30u + 5) Step(w);
        ShootUntilKill(w);
        Step(w);
        Assert.Empty(w.StealthResetsThisTick);
        Assert.Equal(0, w.Players[1].Grenades);
        Assert.True(w.Players[1].GrenadeCooldown > 20f);
    }

    [Fact]
    public void A_kill_while_the_field_runs_ends_it_and_makes_the_item_ready()
    {
        // A slow round fired before the activation kills the enemy while the field runs (the owner, 2026-12-14: "Reset ends the field"); the first gap where that happens is checked.
        var gaps = new List<float>();
        for (float gap = 8f; gap <= 40f; gap += 2f) if (KillWhileStealthed(gap)) gaps.Add(gap);
        Assert.NotEmpty(gaps);
    }

    static bool KillWhileStealthed(float gap)
    {
        var c0 = Extended(fragile: true);
        var c = c0 with { Weapons = [c0.Weapons[0] with { Delivery = DeliveryKind.Projectile, Projectile = GrenadeTests.FragBall }] };
        var w = Arena(c, gap);
        for (int k = 0; k < 6 && w.Projectiles.Count == 0; k++) Step(w, k % 2 == 0 ? InputButtons.Fire : InputButtons.None);
        if (w.Projectiles.Count == 0) return false;
        for (int k = 0; k < 20 && !w.Stealthed(1) && w.Players[2].Alive; k++) Step(w, k % 2 == 0 ? InputButtons.Grenade : InputButtons.None);
        if (!w.Stealthed(1) || !w.Players[2].Alive) return false;
        for (int k = 0; k < 150 && w.LastKills.Count == 0 && w.Stealthed(1); k++) Step(w);
        if (w.LastKills.Count == 0 || !w.Stealthed(1) || w.LastKills[0].Killer != 1) return false;
        Step(w);
        Assert.Single(w.StealthResetsThisTick);
        Assert.False(w.Stealthed(1));
        Assert.Equal(StealthEnd.Kill, Assert.Single(w.StealthEndedThisTick).Why);
        Assert.Equal((1, 0f), (w.Players[1].Grenades, w.Players[1].GrenadeCooldown));
        return true;
    }


    [Fact]
    public void Outside_Classic_Extended_no_field()
    {
        foreach (var extras in new[] { ContentExtras.None, ContentExtras.All & ~ContentExtras.FirstShot })
        {
            var w = Arena(Extended() with { Extras = extras });
            Step(w, InputButtons.Grenade);
            for (int k = 0; k < 20; k++) Step(w);
            Assert.False(w.Stealthed(1));
            Assert.Empty(w.StealthFields);
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public void Readout_bars_exclude_hidden_enemies_and_restore_them_at_expiry(byte perkChoice, bool mixed)
    {
        var basis = NetConfig;
        var config = basis with
        {
            Perks =
            [
                new PerkSpec(Loadouts.TacticalReadoutPerk, null, PerkKind.Class, 1),
                new PerkSpec(Loadouts.SignumLinkPerk, null, PerkKind.Class, 1),
            ],
            Classes = [.. basis.Classes.Select(loadout => loadout with { PerkChoices = [0, 1], DefaultPerk = -1 })],
        };
        List<(int Connection, EnemyBars Bars)> packets = [];
        var h = new Harness(LinkConditions.Perfect, 7, 0, config,
            new ServerOptions { Match = new MatchRules { HonorSideRequests = true } },
            wrapServer: transport => new ReadoutTap(transport, packets));
        var hider = h.AddClient(nonce: 601, options: new ClientOptions { RequestedClass = 0, RequestedSide = Team.SpaceMarines });
        var reader = h.AddClient(nonce: 602, options: new ClientOptions { RequestedClass = 1, RequestedSide = Team.Chaos, RequestedPerk1 = perkChoice });
        var plain = h.AddClient(nonce: 603, options: new ClientOptions { RequestedClass = 1, RequestedSide = Team.Chaos });
        var reference = mixed
            ? h.AddClient(nonce: 604, options: new ClientOptions { RequestedClass = 0, RequestedSide = Team.SpaceMarines })
            : null;

        h.Run(TimeSpan.FromSeconds(1));
        Assert.All(h.Clients, client => Assert.Equal(ClientStatus.Connected, client.Status));
        var world = h.Server.World;
        int hiddenId = hider.PlayerId;
        int readerConnection = h.Clients.IndexOf(reader);
        string perk = perkChoice == 0 ? Loadouts.TacticalReadoutPerk : Loadouts.SignumLinkPerk;
        Assert.True(Loadouts.HasPerk(config, world.Players[reader.PlayerId], perk));
        Assert.False(Loadouts.ShowsEnemyBars(config, world.Players[plain.PlayerId]));
        Assert.True(World.Hostile(world.Players[hiddenId].Team, world.Players[reader.PlayerId].Team));
        Assert.Equal(world.Players[reader.PlayerId].Team, world.Players[plain.PlayerId].Team);
        if (reference is not null)
            Assert.Equal(world.Players[hiddenId].Team, world.Players[reference.PlayerId].Team);

        int[] visibleIds = reference is null ? [hiddenId] : [hiddenId, reference.PlayerId];
        int[] activeIds = reference is null ? [] : [reference.PlayerId];
        void VerifyPackets(uint firstTick, uint lastTick, int[] expected)
        {
            Assert.All(packets, packet => Assert.Equal(readerConnection, packet.Connection));
            var dueTicks = Enumerable.Range(0, (int)(lastTick - firstTick + 1))
                .Select(offset => firstTick + (uint)offset).Where(tick => tick % GameServer.BarsInterval == 0);
            var delivered = packets.Select(packet => packet.Bars)
                .Where(bars => bars.ServerTick >= firstTick && bars.ServerTick <= lastTick).ToArray();
            Assert.NotEmpty(delivered);
            Assert.Equal(dueTicks, delivered.Select(bars => bars.ServerTick));
            Assert.All(delivered, bars => Assert.Equal(expected, bars.Entries.Select(entry => entry.PlayerId)));
        }

        void VerifyReadout(uint firstTick, int[] expected)
        {
            VerifyPackets(firstTick, world.Tick, expected);
            Assert.True(reader.HasEnemyBars);   // a fresh empty message keeps eligibility but clears the old entries
            foreach (int target in visibleIds)
            {
                var bar = reader.EnemyBarFor(target);
                if (expected.Contains(target)) Assert.NotNull(bar);
                else Assert.Null(bar);
            }
            Assert.False(plain.HasEnemyBars);
        }

        VerifyReadout(world.Tick - 12, visibleIds);
        Assert.True(reader.ViewAt(reader.LatestSnapshotTick)!.ContainsKey(hiddenId));

        h.Run(TimeSpan.FromMilliseconds(70), (i, tick) => new PlayerInput(tick, 0, 0, 0,
            i == 0 ? InputButtons.Grenade : InputButtons.None));
        h.Run(TimeSpan.FromMilliseconds(700));
        var field = world.StealthFields[hiddenId];
        Assert.InRange(world.Tick, field.StartTick, field.EndTick - 1);
        foreach (var enemy in new[] { reader, plain })
        {
            var snapshot = enemy.ViewAt(enemy.LatestSnapshotTick)!;
            Assert.False(snapshot.ContainsKey(hiddenId));
            if (reference is not null) Assert.True(snapshot.ContainsKey(reference.PlayerId));
        }
        VerifyReadout(field.StartTick, activeIds);

        h.Run(TimeSpan.FromSeconds(8));
        Assert.False(world.Stealthed(hiddenId));
        Assert.True(reader.ViewAt(reader.LatestSnapshotTick)!.ContainsKey(hiddenId));
        VerifyPackets(field.StartTick, field.EndTick - 1, activeIds);
        VerifyReadout(field.EndTick, visibleIds);
    }

    sealed class ReadoutTap(IServerTransport inner, List<(int Connection, EnemyBars Bars)> packets) : IServerTransport
    {
        public void Send(int connection, byte[] packet)
        {
            if (Protocol.Read(packet) is EnemyBars bars)
                packets.Add((connection, bars));
            inner.Send(connection, packet);
        }

        public bool TryReceive(out int connection, out byte[] packet) => inner.TryReceive(out connection, out packet);
        public void Disconnect(int connection) => inner.Disconnect(connection);
        public void Pin(int connection) => inner.Pin(connection);
    }

    static SimConfig NetConfig => Extended() with { Classes = [.. Extended().Classes.Select(k => k with { EquipmentChoices = [StealthItem] })] };

    [Fact]
    public void The_server_leaves_him_out_of_an_enemys_snapshot_and_tells_only_him()
    {
        var c = NetConfig;
        var h = new Harness(LinkConditions.Perfect, 7, 0, c);
        var hider = h.AddClient(nonce: 501, options: new ClientOptions { RequestedClass = 0 });
        var seeker = h.AddClient(nonce: 502, options: new ClientOptions { RequestedClass = 1 });
        h.Run(TimeSpan.FromSeconds(1));
        Assert.All(h.Clients, x => Assert.Equal(ClientStatus.Connected, x.Status));
        int hid = hider.PlayerId, sid = seeker.PlayerId;
        Assert.True(World.Hostile(h.Server.World.Players[hid].Team, h.Server.World.Players[sid].Team));
        Assert.True(seeker.ViewAt(seeker.LatestSnapshotTick)!.ContainsKey(hid));   // seen before
        h.Run(TimeSpan.FromMilliseconds(70), (i, t) => new PlayerInput(t, 0, 0, 0, i == 0 ? InputButtons.Grenade : InputButtons.None));
        h.Run(TimeSpan.FromMilliseconds(600));
        Assert.True(h.Server.World.Stealthed(hid));
        h.Run(TimeSpan.FromMilliseconds(100));
        Assert.False(seeker.ViewAt(seeker.LatestSnapshotTick)!.ContainsKey(hid));   // gone from the enemy's snapshots
        Assert.True(hider.ViewAt(hider.LatestSnapshotTick) is not null);
        Assert.True(h.Server.StealthRecordsHidden > 0);
        // The list (kind 1) reached the hider only; the flash (kind 4) both.
        var hiderKinds = hider.TakeExtras().Where(s => s.Tag == AddedEquipmentWire.Tag).Select(s => AddedEquipmentWire.KindOf(s.Payload)).ToList();
        var seekerKinds = seeker.TakeExtras().Where(s => s.Tag == AddedEquipmentWire.Tag).Select(s => AddedEquipmentWire.KindOf(s.Payload)).ToList();
        Assert.Contains(AddedEquipmentWire.StealthKind, hiderKinds);
        Assert.DoesNotContain(AddedEquipmentWire.StealthKind, seekerKinds);
        Assert.Contains(AddedEquipmentWire.FlashKind, hiderKinds);
        Assert.Contains(AddedEquipmentWire.FlashKind, seekerKinds);
        // Back in the snapshot once it ends (8 s).
        h.Run(TimeSpan.FromSeconds(8));
        Assert.False(h.Server.World.Stealthed(hid));
        Assert.True(seeker.ViewAt(seeker.LatestSnapshotTick)!.ContainsKey(hid));
    }

    [Theory]
    [InlineData(false, false, RushPhase.Collision)]
    [InlineData(true, false, RushPhase.DashHit)]
    [InlineData(false, true, RushPhase.Collision)]
    [InlineData(true, true, RushPhase.DashCollision)]
    public void A_point_blank_rush_or_dash_attack_breaks_stealth_on_the_impact_tick(bool dash, bool wall, RushPhase stopped)
    {
        var baseConfig = dash ? JumpPackAttackTests.Config : RushTests.Config;
        var c = AddedEquipmentItems.Append(baseConfig with { Thrown = [StimTests.Config.Thrown[0], Frag] }, null) with
        {
            Extras = ContentExtras.All, HealthMax = 1000f, MeleeVerticalReach = 2.5f,
            Classes = [.. baseConfig.Classes.Select(loadout => loadout with
            {
                EquipmentChoices = [StealthItem],
                MeleeRush = loadout.MeleeRush is { } rush ? rush with { WallFrom = 0f } : null,
            })],
        };

        World Ready(float? targetY = null, float? wallY = null)
        {
            SpawnPoint start = new(Vector3.Zero, 0f);
            Vector3[] floor = [new(-20f, -20f, 0f), new(20f, -20f, 0f), new(20f, 30f, 0f), new(-20f, 30f, 0f)];
            var mesh = wallY is { } barrier
                ? new StaticMesh([.. floor, new(-20f, barrier, 0f), new(20f, barrier, 0f), new(20f, barrier, 6f), new(-20f, barrier, 6f)], [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7])
                : new StaticMesh(floor, [0, 1, 2, 0, 2, 3]);
            var level = BarrelShotTests.Level(mesh);
            var arena = new World(c, level, targetY is { } y ? [start, new(new Vector3(0f, y, 0f), MathF.PI)] : [start]);
            arena.Spawn(1, 0, equipmentChoice: 0);
            if (targetY.HasValue) arena.Spawn(2, 1);
            Activate(arena);
            for (int k = 0; k < 26; k++) Step(arena);
            if (dash)
            {
                arena.Step(id => new PlayerInput(0, 0f, id == 1 ? 1f : 0f, id == 1 ? 0f : MathF.PI, id == 1 ? InputButtons.Jump : InputButtons.None));
                for (int k = 0; k < 20 && !Rush.CanDashAttack(arena.Players[1], c, level); k++) Step(arena);
                Assert.True(Rush.CanDashAttack(arena.Players[1], c, level));
            }
            Assert.True(arena.Stealthed(1));
            Assert.Equal(RushPhase.None, arena.Players[1].Rush);
            return arena;
        }

        float readyY = Ready().Players[1].Position.Y;
        var w = wall ? Ready(wallY: readyY + c.CapsuleRadius + (dash ? 0.06f : 0.02f)) : Ready(readyY + 2f * c.CapsuleRadius + 0.13f);
        w.Step(id => new PlayerInput(0, 0f, id == 1 && !dash ? 1f : 0f, id == 1 ? 0f : MathF.PI,
            id != 1 ? InputButtons.None : dash ? InputButtons.Melee : InputButtons.Sprint | InputButtons.MeleeHeavy) with { ViewTick = w.Tick });
        if (wall) Assert.Empty(w.LastRushes);
        else
        {
            Assert.Equal(new RushEvent(w.Tick, 1, 2, true), Assert.Single(w.LastRushes));
            Assert.True(w.Players[2].Alive);
        }
        Assert.Equal(stopped, w.Players[1].Rush);
        Assert.False(w.Stealthed(1));
        var ended = Assert.Single(w.StealthEndedThisTick);
        Assert.Equal((StealthEnd.Attack, "rush"), (ended.Why, ended.Attack));
    }

    static readonly SpawnPoint[] LaserSpawns =
    [new(Vector3.Zero, 0f), new(new Vector3(0f, 20f, 0f), 0f), new(new Vector3(20f, 0f, 0f), 0f), new(new Vector3(20f, 20f, 0f), 0f)];

    static (Harness Harness, Func<Team, bool, GameClient> Join) LaserArena(bool barrel = true, bool wallBehindTarget = false)
    {
        var setup = NetConfig;
        var config = setup with
        {
            BarrelShots = barrel,
            Weapons = [setup.Weapons[0], setup.Weapons[0] with { Name = "sm_mp_exotic_las_cannon" }],
            Classes = [.. setup.Classes.Select(x => x with { PrimaryChoices = [0, 1] })],
        };
        var floor = new StaticMesh([new(-25f, -25f, 0f), new(45f, -25f, 0f), new(45f, 45f, 0f), new(-25f, 45f, 0f)], [0, 1, 2, 0, 2, 3]);
        var collision = new CollisionWorld(floor, wallBehindTarget ? BarrelShotTests.WallAcross(-10f, -50f, 50f, 10f) : floor);
        var map = new GameMap("flat", collision, LaserSpawns, 93);
        var h = new Harness(LinkConditions.Perfect, 71, 0, config, new ServerOptions { Match = new MatchRules { HonorSideRequests = true } }, map: map);
        return (h, (side, lascannon) => h.AddClient(nonce: (uint)(601 + h.Clients.Count), options: new ClientOptions
        {
            Observer = side == Team.None,
            RequestedSide = side,
            RequestedClass = side == Team.Chaos ? (byte)1 : (byte)0,
            RequestedPrimary = lascannon ? (byte)1 : (byte)0,
            LoadMap = _ => new LoadedMap(collision, map.Hash),
        }));
    }

    static (uint Tick, LaserSightWireEnd[] Ends)[] Lasers(GameClient client) =>
        client.TakeExtras().Where(s => s.Tag == LaserSightCodec.Tag).Select(s => (s.ServerTick, LaserSightCodec.Read(s.Payload)!)).ToArray();

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Enemies_lose_only_the_hidden_holder_and_recover_him_when_stealth_ends(bool mixed, bool attack)
    {
        var (h, join) = LaserArena();
        var holder = join(Team.SpaceMarines, true);
        var enemy = join(Team.Chaos, mixed);
        var ally = join(Team.SpaceMarines, false);
        var observer = join(Team.None, false);
        h.Run(TimeSpan.FromSeconds(1));
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));
        Assert.True(observer.Observer);
        int hid = holder.PlayerId;
        Assert.Equal(h.Server.World.Players[holder.PlayerId].Team, h.Server.World.Players[ally.PlayerId].Team);
        Assert.True(World.Hostile(h.Server.World.Players[holder.PlayerId].Team, h.Server.World.Players[enemy.PlayerId].Team));
        foreach (var client in h.Clients) Assert.Contains(Lasers(client).Last().Ends, e => e.PlayerId == hid);

        h.Run(TimeSpan.FromMilliseconds(70), (i, t) => new PlayerInput(t, 0, 0, 0, i == 0 ? InputButtons.Grenade : InputButtons.None));
        h.Run(TimeSpan.FromMilliseconds(700));
        var field = h.Server.World.StealthFields[hid];
        var seen = Lasers(enemy).Where(x => x.Tick >= field.StartTick).ToArray();
        Assert.NotEmpty(seen);
        if (mixed)
            Assert.All(seen, x => Assert.Equal(enemy.PlayerId, Assert.Single(x.Ends).PlayerId));
        else
        {
            Assert.Equal(Enumerable.Range(0, LaserSightCodec.TrailTicks).Select(n => field.StartTick + (uint)n), seen.Select(x => x.Tick));
            Assert.All(seen, x => Assert.Empty(x.Ends));
        }
        foreach (var client in new[] { holder, ally, observer })
        {
            var allowed = Lasers(client).Where(x => x.Tick >= field.StartTick).ToArray();
            Assert.NotEmpty(allowed);
            Assert.All(allowed, x => Assert.Contains(x.Ends, e => e.PlayerId == hid));
        }
        var newcomer = join(Team.Chaos, false);
        h.Run(TimeSpan.FromMilliseconds(650));
        Assert.True(h.Server.World.Stealthed(hid));
        Assert.Equal(ClientStatus.Connected, newcomer.Status);
        if (mixed)
        {
            var visible = Lasers(newcomer);
            Assert.NotEmpty(visible);
            Assert.All(visible, x => Assert.Equal(enemy.PlayerId, Assert.Single(x.Ends).PlayerId));
        }
        else
        {
            Assert.Empty(Lasers(newcomer));
            Assert.Empty(Lasers(enemy));
        }

        if (attack) h.Run(TimeSpan.FromMilliseconds(180), (i, t) => new PlayerInput(t, 0, 0, 0, i == 0 ? InputButtons.Fire : InputButtons.None));
        else h.Run(TimeSpan.FromSeconds(8));
        Assert.False(h.Server.World.Stealthed(hid));
        foreach (var client in new[] { enemy, newcomer }) Assert.Contains(Lasers(client).Last().Ends, e => e.PlayerId == hid);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void A_visible_laser_cannot_paint_a_hidden_enemy_even_though_the_real_shot_can_hit_him(bool barrel, bool wall)
    {
        var (h, join) = LaserArena(barrel, wall);
        var target = join(Team.SpaceMarines, false);
        var holder = join(Team.Chaos, true);
        var targetAlly = join(Team.SpaceMarines, false);
        var hostile = join(Team.Chaos, false);
        var observer = join(Team.None, false);
        h.Run(TimeSpan.FromSeconds(1));
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));
        var world = h.Server.World;
        int holderId = holder.PlayerId, targetId = target.PlayerId;
        var direction = Vector3.Normalize(world.Players[targetId].Position + new Vector3(0f, 0f, 1.6f) - Combat.EyePosition(world.Players[holderId], h.Config));
        float yaw = MathF.Atan2(-direction.X, direction.Y), pitch = MathF.Asin(direction.Z);
        PlayerInput Inputs(int i, uint t, InputButtons targetButtons = InputButtons.None, InputButtons holderButtons = InputButtons.None) =>
            i == 1 ? new PlayerInput(t, 0f, 0f, yaw, holderButtons, pitch) : new PlayerInput(t, 0f, 0f, 0f, i == 0 ? targetButtons : InputButtons.None);
        h.Run(TimeSpan.FromMilliseconds(400), (i, t) => Inputs(i, t));
        Assert.Equal(LaserEndKind.Body, Assert.Single(Lasers(hostile).Last().Ends).Kind);

        h.Run(TimeSpan.FromMilliseconds(70), (i, t) => Inputs(i, t, InputButtons.Grenade));
        h.Run(TimeSpan.FromMilliseconds(650), (i, t) => Inputs(i, t));
        var field = world.StealthFields[targetId];
        foreach (var client in new[] { holder, hostile })
        {
            var sections = Lasers(client).Where(s => s.Tick >= field.StartTick).ToArray();
            Assert.NotEmpty(sections);
            Assert.All(sections, s =>
            {
                var end = Assert.Single(s.Ends);
                Assert.Equal((holderId, wall ? LaserEndKind.World : LaserEndKind.None), (end.PlayerId, end.Kind));
                if (wall) Assert.InRange((world.Players[holderId].Position + end.Offset).Y, -10.05f, -9.95f);
            });
        }
        foreach (var client in new[] { target, targetAlly, observer })
        {
            var allowed = Assert.Single(Lasers(client).Last().Ends);
            Assert.Equal((holderId, LaserEndKind.Body), (allowed.PlayerId, allowed.Kind));
            Assert.InRange(Vector3.Distance(world.Players[holderId].Position + allowed.Offset, world.Players[targetId].Position + new Vector3(0f, 0f, 1.6f)), 0f, 0.8f);
        }
        float health = world.Players[targetId].Health;
        h.Run(TimeSpan.FromMilliseconds(120), (i, t) => Inputs(i, t, holderButtons: InputButtons.Fire));
        Assert.True(world.Players[targetId].Health < health);
        Assert.True(world.Stealthed(targetId));
        if (barrel) h.Run(TimeSpan.FromMilliseconds(220), (i, t) => Inputs(i, t, targetButtons: InputButtons.Fire));
        else h.Run(TimeSpan.FromSeconds(8), (i, t) => Inputs(i, t));
        Assert.False(world.Stealthed(targetId));
        Assert.Equal(LaserEndKind.Body, Assert.Single(Lasers(hostile).Last().Ends).Kind);
    }
}

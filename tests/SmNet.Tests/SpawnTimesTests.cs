using System.Numerics;
using SmClient.Looks;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// Death screen M3b (owner rounds 5 and 6 of 2026-12-01; <see cref="SpawnTimes"/>): the spawn-list timers in Classic PvP. The spawn room and a Teleport Homer carrier wait the normal respawn time, a held
/// control point 5 s more ((base + 5 s)); Rapid Deployment scales the home and carrier time by 0.6 and a point's by 0.7 (the owner's rule of the same day, which replaced "the same seconds
/// off all of them"); a pick that is not valid when the time is out spawns in the spawn room at once; each death starts with the spawn
/// room picked; <c>--old-spawn-times</c> (<see cref="SimConfig.ClassicSpawnTimes"/> false) restores protocol 58's rule; Musou Mode and Warfront are unchanged. Then the client's list rules
/// (<see cref="SpawnListRules"/>). Synthetic classes, weapons and points; no game data.
/// </summary>
public class SpawnTimesTests(ITestOutputHelper output)
{
    const int SmTac = 0, CsmTac = 1;
    const int ChPlain = 0, ChHomer = 1, ChRapid = 2;   // indices into PerkChoices
    const int Shooter = 9;

    static readonly WeaponSpec Rifle = new("test_rifle", WeaponSlot.Ranged, TriggerKind.SemiAuto, 20f, 0.2f, 30, 90, 1f, 250f, 250f, 250f, 1f, 1f, 1f, 1f, 1f);
    static readonly WeaponSpec Sidearm = new("test_sidearm", WeaponSlot.Pistol, TriggerKind.SemiAuto, 10f, 0.2f, 10, 40, 1f, 250f, 250f, 250f, 1f, 1f, 1f, 1f, 1f);

    static ClassLoadout Tac(string name, Team side) => new(name, 0, 1, SimConfig.PlaceholderMeleeSteps)
    { PrimaryChoices = [0], PistolChoices = [1], Side = side, Role = "tactical", PerkChoices = [0, 1, 2], DefaultPerk = 0 };

    static readonly SimConfig Config = new()
    {
        Weapons = [Rifle, Sidearm],
        Classes = [Tac("sm - tactical", Team.SpaceMarines), Tac("csm - tactical", Team.Chaos)],
        Perks = [new PerkSpec("mp_perk_plain", null, PerkKind.Class, 1), new PerkSpec(Loadouts.TeleportHomerPerk, null, PerkKind.Class, 1), new PerkSpec(Loadouts.RapidDeploymentPerk, null, PerkKind.Class, 1)],
        HealthMax = 40f, ShieldMax = 0f, HealthRegenDelay = 1e6f, RespawnTime = 5f, MaxRewindTicks = 40,
    };
    static readonly SimConfig Old = Config with { ClassicSpawnTimes = false };
    static readonly MatchRules Annihilation = new() { TimeLimit = 0f, ScoreLimit = 1000 };
    static readonly MatchRules Seize = MatchRules.For(GameMode.SeizeGround) with { TimeLimit = 0f };

    static readonly Vector3 MarineRoom = new(-8, 0, 0), ChaosRoom = new(8, 0, 0);
    static readonly ControlPoint A = new("mkr_objective_1", new Vector3(0, 30, 0), 5f, 10f);
    static readonly ControlPoint B = new("mkr_objective_2", new Vector3(0, -30, 0), 5f, 10f);

    static int Ticks(float seconds) => (int)MathF.Round(seconds * Config.TickRate);

    static World Arena(MatchRules rules, SimConfig? config = null) => new(config ?? Config)
    {
        Rules = rules, ControlPoints = [A, B],
        StartAreas = [new StartArea(Team.SpaceMarines, MarineRoom, new Vector3(6, 6, 2), 0f), new StartArea(Team.Chaos, ChaosRoom, new Vector3(6, 6, 2), MathF.PI)],
    };

    static bool InRoom(Vector3 p, Vector3 room) => MathF.Abs(p.X - room.X) <= 3f && MathF.Abs(p.Y - room.Y) <= 3f;
    static float YawTo(Vector3 from, Vector3 to) => MathF.Atan2(-(to.X - from.X), to.Y - from.Y);

    static Func<int, PlayerInput> Idle(World w) => id => new PlayerInput(0, 0, 0, w.Players[id].Yaw, InputButtons.None);

    /// <summary>The Chaos shooter fires at <paramref name="target"/> until it dies; the tick it died on.</summary>
    static uint Kill(World w, int target)
    {
        for (int k = 0; k < 600 && w.Players[target].Alive; k++)
        {
            float yaw = YawTo(w.Players[Shooter].Position, w.Players[target].Position);
            w.Step(id => id == Shooter ? new PlayerInput(0, 0, 0, yaw, k % 2 == 0 ? InputButtons.Fire : InputButtons.None) : Idle(w)(id));
        }
        Assert.False(w.Players[target].Alive);
        return w.Tick;
    }

    /// <summary>Steps until <paramref name="id"/> is alive again; the ticks since <paramref name="deathTick"/>.</summary>
    static int UntilAlive(World w, int id, uint deathTick, int limit = 600)
    {
        for (int k = 0; k < limit && !w.Players[id].Alive; k++) w.Step(Idle(w));
        Assert.True(w.Players[id].Alive, "never respawned");
        return (int)(w.Tick - deathTick);
    }

    /// <summary>Player 1 walks onto A and stays until the Space Marines own it.</summary>
    static void CaptureA(World w)
    {
        for (int k = 0; k < 900 && !A.Contains(w.Players[1].Position); k++)
        {
            float yaw = YawTo(w.Players[1].Position, A.Center);
            w.Step(id => id == 1 ? new PlayerInput(0, 0f, 1f, yaw, InputButtons.Sprint) : Idle(w)(id));
        }
        for (int k = 0; k < 8; k++) { float yaw = YawTo(w.Players[1].Position, A.Center); w.Step(id => id == 1 ? new PlayerInput(0, 0f, 1f, yaw, InputButtons.None) : Idle(w)(id)); }
        for (int k = 0; k < 900 && w.Points[0].Owner != Team.SpaceMarines; k++) w.Step(Idle(w));
        Assert.Equal(Team.SpaceMarines, w.Points[0].Owner);
    }

    static World SeizeWithA(SimConfig? config = null, int targetPerk = ChPlain)
    {
        var w = Arena(Seize, config);
        w.Spawn(1, SmTac); w.Spawn(2, SmTac, perk1Choice: targetPerk); w.Spawn(Shooter, CsmTac);
        w.Step(Idle(w));
        Assert.Equal(MatchState.Playing, w.State);
        CaptureA(w);
        return w;
    }

    // ================================================================= the server rule

    [Theory]
    [InlineData(ChPlain, 5f, 5f)]
    [InlineData(ChRapid, 5f, 3f)]    // the owner's rule: Rapid Deployment's home time is the base times 0.6
    [InlineData(ChRapid, 10f, 6f)]   // a scaled base (the later host rules): 10 s gives 6 s
    public void The_spawn_room_waits_the_home_time_with_or_without_Rapid_Deployment(int perk, float baseSeconds, float seconds)
    {
        var w = Arena(Annihilation, Config with { RespawnTime = baseSeconds });
        w.Spawn(2, SmTac, perk1Choice: perk); w.Spawn(Shooter, CsmTac);
        w.Step(Idle(w));
        uint died = Kill(w, 2);
        int ticks = UntilAlive(w, 2, died);
        output.WriteLine($"perk {perk}: back after {ticks} ticks");
        Assert.InRange(ticks, Ticks(seconds), Ticks(seconds) + 1);
        Assert.True(InRoom(w.Players[2].Position, MarineRoom));
    }

    [Theory]
    [InlineData(ChPlain, 5f)]
    [InlineData(ChRapid, 3f)]
    public void A_Teleport_Homer_carrier_waits_the_normal_respawn_time(int perk, float seconds)
    {
        var w = Arena(Annihilation);
        w.Spawn(1, SmTac, perk1Choice: ChHomer); w.Spawn(2, SmTac, perk1Choice: perk); w.Spawn(Shooter, CsmTac);
        w.Step(Idle(w));
        for (int k = 0; k < 60; k++) { float yaw = YawTo(w.Players[1].Position, new Vector3(-8, 25, 0)); w.Step(id => id == 1 ? new PlayerInput(0, 0f, 1f, yaw, InputButtons.Sprint) : Idle(w)(id)); }
        uint died = Kill(w, 2);
        Assert.True(w.SetSpawnChoice(2, new SpawnChoice(SpawnChoiceKind.Homer, 1)));   // picked while dead, as the client sends it
        int ticks = UntilAlive(w, 2, died);
        float d = Vector3.Distance(w.Players[2].Position, w.Players[1].Position);
        output.WriteLine($"perk {perk}: back after {ticks} ticks, {d:F2} m from the carrier");
        Assert.InRange(ticks, Ticks(seconds), Ticks(seconds) + 1);
        Assert.InRange(d, 0.9f, 3.2f);
    }

    [Theory]
    [InlineData(ChPlain, 5f, 5f, 10f)]
    [InlineData(ChRapid, 5f, 3f, 7f)]       // (5 + 5) x 0.7: never instant
    [InlineData(ChRapid, 10f, 6f, 10.5f)]   // a scaled base: (10 + 5) x 0.7
    public void A_held_control_point_waits_the_base_plus_five_and_Rapid_Deployment_scales_it_by_seven_tenths(int perk, float baseSeconds, float seconds, float pointSeconds)
    {
        var w = SeizeWithA(Config with { RespawnTime = baseSeconds }, targetPerk: perk);
        uint died = Kill(w, 2);
        Assert.True(w.SetSpawnChoice(2, new SpawnChoice(SpawnChoiceKind.ControlPoint, 0)));
        // The spawn room's time passes: still dead, held for the point.
        for (int k = 0; k < Ticks(seconds) + 2; k++) w.Step(Idle(w));
        Assert.False(w.Players[2].Alive);
        Assert.True(w.PointHoldTicks(2) > 0);
        int ticks = UntilAlive(w, 2, died);
        output.WriteLine($"perk {perk}: back after {ticks} ticks at {w.Players[2].Position}");
        int want = Ticks(pointSeconds);
        Assert.InRange(ticks, want, want + 1);
        Assert.True(A.Contains(w.Players[2].Position), $"{w.Players[2].Position}");
    }

    /// <summary>tuning-panel M3d: the scoring constants as config (<see cref="SimConfig.Tunables"/>): a point extra of 2 s, Rapid Deployment 0.4 at home and 0.5 at a point.</summary>
    static readonly SimConfig Tuned = Config with { Tunables = TuneConstants.Default with { Scoring = TuneScoringConstants.Default with { PointExtraSeconds = 2f, RapidHomeFactor = 0.4f, RapidPointFactor = 0.5f } } };

    [Theory]
    [InlineData(ChPlain, 5f, 7f)]     // 5 + 2
    [InlineData(ChRapid, 2f, 3.5f)]   // home 5 x 0.4; point (5 + 2) x 0.5
    public void Tuned_spawn_times_reach_the_world_at_the_next_death(int perk, float seconds, float pointSeconds)
    {
        var w = SeizeWithA(Tuned, targetPerk: perk);
        uint died = Kill(w, 2);
        Assert.True(w.SetSpawnChoice(2, new SpawnChoice(SpawnChoiceKind.ControlPoint, 0)));
        int ticks = UntilAlive(w, 2, died);
        output.WriteLine($"perk {perk}: back after {ticks} ticks");
        Assert.InRange(ticks, Ticks(pointSeconds), Ticks(pointSeconds) + 1);
        Assert.True(A.Contains(w.Players[2].Position));
        Assert.Equal(seconds, Loadouts.RespawnTime(Tuned, w.Players[2]), 4);
        // the spawn room on the tuned home time
        died = Kill(w, 2);
        ticks = UntilAlive(w, 2, died);
        Assert.InRange(ticks, Ticks(seconds), Ticks(seconds) + 1);
        Assert.True(InRoom(w.Players[2].Position, MarineRoom));
    }

    [Fact]
    public void A_point_the_side_does_not_hold_and_a_pick_changed_to_the_spawn_room_during_the_wait_spawn_on_the_spawn_rooms_time()
    {
        var w = SeizeWithA();
        // B is not held: the spawn room, on its own time.
        uint died = Kill(w, 2);
        Assert.True(w.SetSpawnChoice(2, new SpawnChoice(SpawnChoiceKind.ControlPoint, 1)));
        int ticks = UntilAlive(w, 2, died);
        Assert.InRange(ticks, Ticks(5f), Ticks(5f) + 1);
        Assert.True(InRoom(w.Players[2].Position, MarineRoom));
        // A picked, held 30 ticks into its extra wait, then the spawn room picked: back at once (the spawn room's time is long out), never later.
        died = Kill(w, 2);
        Assert.True(w.SetSpawnChoice(2, new SpawnChoice(SpawnChoiceKind.ControlPoint, 0)));
        for (int k = 0; k < Ticks(5f) + 31; k++) w.Step(Idle(w));
        Assert.False(w.Players[2].Alive);
        Assert.True(w.SetSpawnChoice(2, SpawnChoice.SpawnRoom));
        w.Step(Idle(w));
        Assert.True(w.Players[2].Alive);
        Assert.True(InRoom(w.Players[2].Position, MarineRoom));
        output.WriteLine($"switched back after {w.Tick - died} ticks");
    }

    [Fact]
    public void Each_death_starts_with_the_spawn_room_picked()
    {
        var w = SeizeWithA();
        uint died = Kill(w, 2);
        Assert.True(w.SetSpawnChoice(2, new SpawnChoice(SpawnChoiceKind.ControlPoint, 0)));
        UntilAlive(w, 2, died);
        Assert.True(A.Contains(w.Players[2].Position));
        Assert.Equal(new SpawnChoice(SpawnChoiceKind.ControlPoint, 0), w.SpawnChoiceOf(2));   // kept while alive
        died = Kill(w, 2);
        Assert.Equal(SpawnChoice.SpawnRoom, w.SpawnChoiceOf(2));   // forgotten in the tick of the death
        Assert.Equal(0, w.PointHoldTicks(2));
        int ticks = UntilAlive(w, 2, died);
        Assert.InRange(ticks, Ticks(5f), Ticks(5f) + 1);
        Assert.True(InRoom(w.Players[2].Position, MarineRoom));
    }

    [Fact]
    public void The_restore_switch_gives_the_normal_time_at_a_point_and_a_standing_choice()
    {
        var w = SeizeWithA(Old);
        Assert.False(SpawnTimes.Active(w.Config));
        uint died = Kill(w, 2);
        Assert.True(w.SetSpawnChoice(2, new SpawnChoice(SpawnChoiceKind.ControlPoint, 0)));
        int ticks = UntilAlive(w, 2, died);
        Assert.InRange(ticks, Ticks(5f), Ticks(5f) + 1);   // no extra wait
        Assert.True(A.Contains(w.Players[2].Position));
        died = Kill(w, 2);
        Assert.Equal(new SpawnChoice(SpawnChoiceKind.ControlPoint, 0), w.SpawnChoiceOf(2));   // the choice stands
        UntilAlive(w, 2, died);
        Assert.True(A.Contains(w.Players[2].Position));
    }

    [Fact]
    public void The_developer_tools_instant_respawn_skips_the_points_wait()
    {
        var w = SeizeWithA();
        uint died = Kill(w, 2);
        Assert.True(w.SetSpawnChoice(2, new SpawnChoice(SpawnChoiceKind.ControlPoint, 0)));
        w.DevFlags = DevToolsFlags.InstantRespawn;
        w.ApplyDevTools();
        int ticks = UntilAlive(w, 2, died, 5);
        Assert.InRange(ticks, 1, 3);
        Assert.True(A.Contains(w.Players[2].Position));
    }

    [Fact]
    public void Musou_Mode_and_Warfront_are_untouched_and_their_hashes_do_not_move()
    {
        foreach (var extras in new[] { ContentExtras.Musou, ContentExtras.Musou | ContentExtras.Warfront })
        {
            var on = new SimConfig { Extras = extras };
            Assert.False(SpawnTimes.Active(on));
            Assert.Equal(on.Hash(), (on with { ClassicSpawnTimes = false }).Hash());
        }
        foreach (var extras in new[] { ContentExtras.None, ContentExtras.All, ContentExtras.Orks, ContentExtras.Autocannon })
        {
            var on = new SimConfig { Extras = extras };
            Assert.True(SpawnTimes.Active(on));
            Assert.NotEqual(on.Hash(), (on with { ClassicSpawnTimes = false }).Hash());   // the switch must match on both ends
        }
        // A Musou world has no choices and no hold (protocol 58's isolation stands).
        var musou = Arena(Annihilation, Config with { Extras = ContentExtras.Musou });
        musou.Spawn(2, SmTac); musou.Spawn(Shooter, CsmTac);
        musou.Step(Idle(musou));
        Assert.False(musou.ClassicPvp);
        Assert.Empty(musou.SpawnOptions(2));
    }

    [Fact]
    public void The_times_are_the_owners_scaled_rule_and_the_point_timer_runs_behind_the_home_timer()
    {
        // The named values (the later host rules make the base configurable).
        Assert.Equal((5f, 0.6f, 0.7f), (SpawnTimes.DefaultPointExtraSeconds, SpawnTimes.DefaultRapidHomeFactor, SpawnTimes.DefaultRapidPointFactor));
        Assert.Equal(5f, SpawnTimes.HomeTime(Config, 5f, false));
        Assert.Equal(3f, SpawnTimes.HomeTime(Config, 5f, true), 4);
        Assert.Equal(10f, SpawnTimes.PointTime(Config, 5f, false));
        Assert.Equal(7f, SpawnTimes.PointTime(Config, 5f, true), 4);
        Assert.Equal(6f, SpawnTimes.HomeTime(Config, 10f, true), 4);
        Assert.Equal(10.5f, SpawnTimes.PointTime(Config, 10f, true), 4);
        Assert.Equal(4f, SpawnTimes.PointExtra(Config, 5f, true), 4);
        Assert.Equal(5f, SpawnTimes.PointExtra(Config, 5f, false), 4);
        // The point timer: the home time left plus the extra, then the extra counting down.
        Assert.Equal(10f, SpawnTimes.PointLeft(5f, 5f, 0f));
        Assert.Equal(7f, SpawnTimes.PointLeft(3f, 4f, 0f), 4);   // Rapid Deployment
        Assert.Equal(5f, SpawnTimes.PointLeft(0f, 5f, 0f));
        Assert.Equal(2f, SpawnTimes.PointLeft(0f, 5f, 3f), 4);
        Assert.Equal(0f, SpawnTimes.PointLeft(0f, 5f, 9f));
        Assert.Equal(3f, SpawnTimes.PointLeft(3f, 0f, 0f));   // restore switch: no extra
        // Per player and config: ticks at 30 Hz; the restore switch gives no extra and Rapid Deployment min(base, 3 s); Musou keeps the old rule.
        var w = Arena(Annihilation);
        w.Spawn(1, SmTac); w.Spawn(2, SmTac, perk1Choice: ChRapid);
        Assert.Equal(150, SpawnTimes.PointExtraTicks(Config, w.Players[1]));
        Assert.Equal(120, SpawnTimes.PointExtraTicks(Config, w.Players[2]));
        Assert.Equal(0, SpawnTimes.PointExtraTicks(Old, w.Players[1]));
        Assert.Equal(6f, Loadouts.RespawnTime(Config with { RespawnTime = 10f }, w.Players[2]), 4);
        Assert.Equal(3f, Loadouts.RespawnTime(Old with { RespawnTime = 10f }, w.Players[2]), 4);
        Assert.Equal(3f, Loadouts.RespawnTime(Config with { RespawnTime = 10f, Extras = ContentExtras.Musou }, w.Players[2]), 4);
    }

    // ================================================================= the client's list

    static ControlPointView P(Team owner) => new(owner, owner, 1f, false);
    static readonly IReadOnlyList<ControlPointView> Points4 = [P(Team.SpaceMarines), P(Team.Chaos), P(Team.SpaceMarines), P(Team.None)];
    static readonly SpawnChoice CpA = new(SpawnChoiceKind.ControlPoint, 0), CpB = new(SpawnChoiceKind.ControlPoint, 1), CpC = new(SpawnChoiceKind.ControlPoint, 2), H7 = new(SpawnChoiceKind.Homer, 7);
    static string Name(int id) => "Brother " + id;

    [Fact]
    public void The_list_has_the_spawn_room_the_carriers_then_every_point_with_the_unheld_ones_greyed()
    {
        var list = SpawnListRules.Build([SpawnChoice.SpawnRoom, CpA, CpC, H7], true, Points4, Name, SpawnChoice.SpawnRoom, 2.3f, 0f, 5f);
        Assert.Equal(["Default Spawn", "Brother 7", "Capture Point A", "Capture Point B", "Capture Point C", "Capture Point D"], list.Rows.Select(r => r.Label));
        Assert.Equal([true, true, true, false, true, false], list.Rows.Select(r => r.Pickable));
        Assert.Equal(2, list.TopCount);
        Assert.True(list.HasPoints);
        Assert.True(list.Rows[0].Picked);
        Assert.Equal("00:03", list.HomeTimer);
        Assert.Equal("00:08", list.PointTimer);
        Assert.Equal(2.3f, list.PickedLeft, 4);
        // Annihilation: no point rows and no point timer.
        var ann = SpawnListRules.Build([SpawnChoice.SpawnRoom, H7], false, Points4, Name, H7, 4f, 0f, 5f);
        Assert.Equal(["Default Spawn", "Brother 7"], ann.Rows.Select(r => r.Label));
        Assert.Equal("", ann.PointTimer);
        Assert.True(ann.Rows[1].Picked);
        Assert.Equal(4f, ann.PickedLeft);   // a carrier waits the normal time
    }

    [Fact]
    public void A_picked_point_runs_five_seconds_behind_and_lights_up_at_zero_and_a_lost_pick_reads_as_the_spawn_room()
    {
        var picked = SpawnListRules.Build([SpawnChoice.SpawnRoom, CpA, CpC], true, Points4, Name, CpC, 1f, 0f, 5f);
        Assert.True(picked.Rows.Single(r => r.Choice == CpC).Picked);
        Assert.Equal(6f, picked.PickedLeft);
        var rapid = SpawnListRules.Build([SpawnChoice.SpawnRoom, CpA, CpC], true, Points4, Name, CpC, 3f, 0f, SpawnTimes.PointExtra(Config, 5f, true));
        Assert.Equal("00:03", rapid.HomeTimer);
        Assert.Equal("00:07", rapid.PointTimer);   // Rapid Deployment: 3 s home, 7 s point
        Assert.False(picked.Rows.Single(r => r.Choice == CpC).Ready);
        var later = SpawnListRules.Build([SpawnChoice.SpawnRoom, CpA, CpC], true, Points4, Name, CpC, 0f, 5f, 5f);
        Assert.True(later.Rows.Where(r => r.Pickable && r.Kind == SpawnRowKind.Point).All(r => r.Ready));
        Assert.True(later.Rows[0].Ready);                                // the spawn room's time is out too
        Assert.False(later.Rows.Single(r => r.Choice == CpB).Ready);     // not held: never lit
        // C lost (no longer offered): the spawn room is the pick, on its own time.
        var lost = SpawnListRules.Build([SpawnChoice.SpawnRoom, CpA], true, [P(Team.SpaceMarines), P(Team.Chaos), P(Team.Chaos), P(Team.None)], Name, CpC, 0f, 2f, 5f);
        Assert.True(lost.Rows[0].Picked);
        Assert.Equal(0f, lost.PickedLeft);
        // The restore switch: a point on the normal time.
        var old = SpawnListRules.Build([SpawnChoice.SpawnRoom, CpA], true, Points4, Name, CpA, 2f, 0f, 0f);
        Assert.Equal(2f, old.PickedLeft);
        Assert.Equal(old.HomeTimer, old.PointTimer);
    }

    [Fact]
    public void The_pick_moves_down_the_pickable_rows_in_the_lists_order_and_wraps()
    {
        var list = SpawnListRules.Build([SpawnChoice.SpawnRoom, CpA, CpC, H7], true, Points4, Name, SpawnChoice.SpawnRoom, 3f, 0f, 5f);
        var order = new List<SpawnChoice>();
        var at = SpawnChoice.SpawnRoom;
        for (int k = 0; k < 5; k++)
        {
            at = SpawnListRules.Next(SpawnListRules.Build([SpawnChoice.SpawnRoom, CpA, CpC, H7], true, Points4, Name, at, 3f, 0f, 5f));
            order.Add(at);
        }
        Assert.Equal([H7, CpA, CpC, SpawnChoice.SpawnRoom, H7], order);   // B and D are not held: skipped
        Assert.Equal(CpC, SpawnListRules.Next(list, -1));                  // back from the spawn room wraps to the last
        Assert.Equal(SpawnChoice.SpawnRoom, SpawnListRules.Next(SpawnListRules.Build([SpawnChoice.SpawnRoom], false, [], Name, SpawnChoice.SpawnRoom, 3f, 0f, 5f)));
    }

    [Fact]
    public void The_timers_read_minutes_and_seconds_rounded_up_and_the_clock_counts_only_after_the_respawn_time()
    {
        Assert.Equal("00:02", SpawnListRules.Clock(1.2f));
        Assert.Equal("00:00", SpawnListRules.Clock(0f));
        Assert.Equal("00:00", SpawnListRules.Clock(-3f));
        Assert.Equal("00:10", SpawnListRules.Clock(10f));
        Assert.Equal("01:05", SpawnListRules.Clock(64.5f));
        // The clock takes a monotonic wall time (seconds): 1 s left at t 10 runs out at t 11; frames at t 11.5 and 11.75 read 0.5 and 0.75 s past it.
        var clock = new SpawnTimerClock();
        clock.Step(true, 1f, 10.0);
        Assert.Equal(0f, clock.Overtime);
        clock.Step(true, 0f, 11.5); clock.Step(true, 0f, 11.75);
        Assert.Equal(0.75f, clock.Overtime, 4);
        clock.Step(false, 0f, 12.0);
        Assert.Equal(0f, clock.Overtime);
    }

    /// <summary>
    /// Timer fix (2026-12-03): the point's extra time runs on the wall clock from the moment the server's time runs out, so a stalled client keeps step with the server's respawn.
    /// The capture that found it: frames about 1 s apart whose frame times summed far less, so the summed clock still showed 00:02 at the point when the server respawned the player.
    /// </summary>
    [Fact]
    public void The_point_timer_keeps_step_with_the_server_through_a_stall()
    {
        const float extra = 5f;
        var clock = new SpawnTimerClock();
        // Dead with 2.0 s of the home time left at t 100: the server's home time runs out at t 102 and its point respawn comes at t 107.
        for (int i = 0; i < 20; i++) clock.Step(true, 2f - 0.1f * i, 100.0 + 0.1 * i);
        // A stall: one frame every 1.0 s of wall time, whatever the engine reports as the frame time.
        for (int s = 0; s < 5; s++)
        {
            double t = 102.0 + s;
            clock.Step(true, 0f, t);
            Assert.Equal((float)(107.0 - t), SpawnTimes.PointLeft(0f, extra, clock.Overtime), 3);
        }
        clock.Step(true, 0f, 107.0);
        Assert.Equal(0f, SpawnTimes.PointLeft(0f, extra, clock.Overtime), 3);   // the timer reads 0 when the server spawns the player
        // A frame that reads the snapshot late (the time left not yet updated) projects a later run-out; the earliest projection stands.
        var late = new SpawnTimerClock();
        late.Step(true, 1f, 50.0);   // runs out at t 51
        late.Step(true, 1f, 50.6);   // the same snapshot read again 0.6 s later would project t 51.6
        late.Step(true, 0f, 52.0);
        Assert.Equal(1f, late.Overtime, 3);
        // A stall that spans the run-out: the last frame before it (0.4 s left at t 20) sets the moment; the first frame after (t 23) is 2.6 s past it.
        var span = new SpawnTimerClock();
        span.Step(true, 0.4f, 20.0);
        span.Step(true, 0f, 23.0);
        Assert.Equal(2.6f, span.Overtime, 3);
        // A death first seen already at 0 counts from that frame; a new death (alive in between, or a time left that grows) starts again.
        var fresh = new SpawnTimerClock();
        fresh.Step(true, 0f, 5.0); fresh.Step(true, 0f, 6.0);
        Assert.Equal(1f, fresh.Overtime, 3);
        fresh.Step(false, 0f, 7.0);
        fresh.Step(true, 5f, 8.0); fresh.Step(true, 0f, 14.0);
        Assert.Equal(1f, fresh.Overtime, 3);
        fresh.Step(true, 5f, 15.0); fresh.Step(true, 0f, 21.0);   // a new death with no alive frame between (the time left grew): runs out at t 20
        Assert.Equal(1f, fresh.Overtime, 3);
    }
}

using System.Numerics;
using SmBots;
using SmContent;
using SmSim;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests;

/// <summary>
/// Bot rollback R2d (BR-10, owner card 2026-12-06 "One more pass"; test aids, ours): the Seize sync prefers via points and support spots whose navigation paths cross no
/// drop links, flights or tight corners (<see cref="BotSeizeSync.RiskOf(NavPath?)"/>, <see cref="BotSeizeSync.PickVia"/>, <see cref="BotSeizeSync.PickSpot"/>), and falls
/// back to the old choice when nothing scores lower. The via options are <see cref="BotMapPlan.ViaFor"/>'s own, its pick first.
/// </summary>
public class BotSeizeTerrainTests
{
    static NavWaypoint W(float x, float y, NavLinkKind kind = NavLinkKind.Walk, float z = 0f) => new(new Vector3(x, y, z), kind, 0);
    static NavPath P(bool partial, params NavWaypoint[] w) => new(w, 0f, partial, 0, w.Length);

    [Fact]
    public void Path_risk_counts_drops_flights_and_tight_corners_and_a_partial_path_is_unreachable()
    {
        Assert.True(BotSeizeSync.RiskOf(P(false, W(0, 0), W(10, 0), W(20, 5))).Clear);                        // a gentle bend
        Assert.True(BotSeizeSync.RiskOf(P(false, W(0, 0), W(10, 0), W(10, 10))).Clear);                       // a right-angle corner is not tight
        var hairpin = BotSeizeSync.RiskOf(P(false, W(0, 0), W(10, 0), W(2, 2)));                              // back round a wall end
        Assert.Equal(new BotSeizeSync.PathRisk(0, 0, 1, false), hairpin);
        var ledge = BotSeizeSync.RiskOf(P(false, W(0, 0, z: 5f), W(2, 0, NavLinkKind.Drop), W(2, 10, NavLinkKind.Jump, 4f), W(2, 20)));
        Assert.Equal((1, 1, 0), (ledge.Drops, ledge.Jumps, ledge.TightTurns));
        Assert.Equal(2, ledge.Score);
        Assert.Equal(new BotSeizeSync.PathRisk(0, 0, 0, true), BotSeizeSync.RiskOf(P(true, W(0, 0), W(5, 0))));
        Assert.Equal(BotSeizeSync.UnreachableScore, BotSeizeSync.RiskOf((NavPath?)null).Score);
        Assert.Equal(new BotSeizeSync.PathRisk(1, 1, 1, true), new BotSeizeSync.PathRisk(1, 0, 0, false) + new BotSeizeSync.PathRisk(0, 1, 1, true));
    }

    [Fact]
    public void On_a_built_graph_the_way_off_a_deck_has_a_drop_and_the_floor_walk_has_none()
    {
        var level = new NavigationTests.Level()
            .Floor(-20, -20, 20, 20)
            .Box(new Vector3(-20, -20, 0), new Vector3(-10, 20, 2));   // a 2 m deck along the west side, open to the east
        var graph = NavGraph.Build(level.Mesh(), null, NavSettings.From(new SimConfig()));
        var off = BotSeizeSync.RiskOf(graph, new Vector3(-15, 0, 2), new Vector3(10, 0, 0));
        Assert.False(off.Unreachable);
        Assert.True(off.Drops >= 1, off.ToString());
        Assert.True(BotSeizeSync.RiskOf(graph, new Vector3(-5, -10, 0), new Vector3(15, 10, 0)).Clear);
        Assert.NotEmpty(graph.DropLinksNear(new Vector3(-10.5f, 0, 2), BotSeizeSync.SpotLedgeRadius, 2f));   // a spot at the deck's edge is a ledge spot
        Assert.Empty(graph.DropLinksNear(new Vector3(10, 0, 0), BotSeizeSync.SpotLedgeRadius, 2f));
    }

    // The yard of BotMapPlanTests: three corridors between the two starts.
    static readonly Vector3 MarinesStart = new(70, 0, 0), ChaosStart = new(-70, 0, 0);
    static readonly Lazy<BotMapPlan> Yard = new(() =>
    {
        var level = new NavigationTests.Level()
            .Floor(-80, -40, 80, 40)
            .Wall(-3, 6, 3, 6).Wall(-3, -6, 3, -6).Wall(6, -3, 6, 3).Wall(-6, -3, -6, 3)
            .Wall(-30, -14, 30, -14).Wall(-30, 14, 30, 14);
        var mesh = level.Mesh();
        var world = new CollisionWorld(mesh, mesh, null, []);
        var graph = NavGraph.Build(world.CharacterFor(Team.SpaceMarines), null, NavSettings.From(new SimConfig()));
        return BotMapPlan.Build(graph, MarinesStart, ChaosStart, new Vector3(-55, 0, 0), Vector3.Zero, world)!;
    });

    [Fact]
    public void Via_candidates_are_ViaFors_options_with_its_own_pick_first()
    {
        var plan = Yard.Value;
        var target = new Vector3(-35, 0, 0);
        for (int rank = 0; rank < 6; rank++)
        {
            var c = BotSeizeSync.ViaCandidates(plan, MarinesStart, target, rank);
            Assert.True(c.Count >= 3);
            Assert.Equal(plan.ViaFor(MarinesStart, target, rank), c[0]);
            Assert.Equal(c.Count, c.Distinct().Count());
        }
        Assert.Empty(BotSeizeSync.ViaCandidates(plan, MarinesStart, MarinesStart + new Vector3(-20, 0, 0), 0));   // short walks have no via, as with ViaFor
    }

    static readonly Vector3 Me = new(0, 0, 0), Stand = new(100, 0, 0), Old = new(50, 20, 0), A = new(50, 30, 0), B = new(50, 40, 0), C = new(50, 50, 0), D = new(50, 60, 0);

    static Func<Vector3, Vector3, BotSeizeSync.PathRisk> Risky(params Vector3[] dropsVia) =>
        (from, to) => dropsVia.Contains(to) ? new BotSeizeSync.PathRisk(1, 0, 0, false) : default;

    [Fact]
    public void A_via_with_a_cleaner_walk_replaces_the_old_choice_and_the_old_choice_stays_when_none_is_cleaner()
    {
        // The old via is clean: kept, nothing else checked.
        int calls = 0;
        var (via, swapped, risk) = BotSeizeSync.PickVia((f, t) => { calls++; return default; }, [Old, A], Old, Me, Stand);
        Assert.Equal((Old, false, true, 2), (via, swapped, risk.Clear, calls));
        // The old via's walk crosses a drop, A's does too, B's does not: B.
        (via, swapped, risk) = BotSeizeSync.PickVia(Risky(Old, A), [Old, A, B, C], Old, Me, Stand);
        Assert.Equal((B, true, true), (via, swapped, risk.Clear));
        // Every option as risky as the old one: the old one stays (no swap for an equal score).
        (via, swapped, risk) = BotSeizeSync.PickVia(Risky(Old, A, B, C, D), [Old, A, B, C, D], Old, Me, Stand);
        Assert.Equal((Old, false, 1), (via, swapped, risk.Score));
        // Only the first MaxTerrainChecks options besides the old one are checked.
        var many = new[] { A, B, C, D, new Vector3(50, 70, 0) };
        (via, _, _) = BotSeizeSync.PickVia(Risky(Old, A, B, C, D), many, Old, Me, Stand);
        Assert.Equal(4, BotSeizeSync.MaxTerrainChecks);
        Assert.Equal(Old, via);
        // No old via (the walk would go straight, e.g. the old pick was a via this bot got stuck on): a clean via replaces a risky straight walk.
        (via, swapped, _) = BotSeizeSync.PickVia((f, t) => f == Me && t == Stand ? new BotSeizeSync.PathRisk(1, 0, 0, false) : default, [A], null, Me, Stand);
        Assert.Equal((A, true), (via!.Value, swapped));
        (via, swapped, _) = BotSeizeSync.PickVia(Risky(), [A], null, Me, Stand);
        Assert.Equal(((Vector3?)null, false), (via, swapped));
        // No options at all: the old choice.
        Assert.Equal(Old, BotSeizeSync.PickVia(Risky(Old), [], Old, Me, Stand).Via);
    }

    [Fact]
    public void A_support_spot_on_a_clean_path_off_a_ledge_is_preferred_in_fan_order_else_the_first()
    {
        var spots = new[] { A, B, C, D, new Vector3(1, 2, 3) };
        Assert.Equal(0, BotSeizeSync.PickSpot(spots, _ => true));
        Assert.Equal(2, BotSeizeSync.PickSpot(spots, s => s == C || s == D));
        Assert.Equal(0, BotSeizeSync.PickSpot(spots, _ => false));
        Assert.Equal(0, BotSeizeSync.PickSpot(spots, s => s == spots[4]));   // beyond the check cap: the old choice
        Assert.Equal(0, BotSeizeSync.PickSpot([], _ => true));
    }

    // ---- review B1: a teammate's death and respawn do not flip the bot's job, stand or via ----

    /// <summary>A flat Seize Ground world without collision: the bot (player 1, Space Marines), three bot teammates and one point 120 m north.</summary>
    sealed class SeizeWorld(SimConfig c) : IBotWorldView
    {
        public PlayerState Me;
        public List<PlayerState> Mates = [];
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => Mates;
        public double ConnectedFor { get; set; }
        public SimConfig? Config => c;
        public CollisionWorld? Collision { get; set; }
        public bool Seize = true;
        public MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<ControlPointView> Points => Seize ? [new ControlPointView(Team.None, Team.None, 0f, false)] : [];
        public SeizeGroundInfo? SeizeLayout => Seize ? Layout : null;
        static readonly SeizeGroundInfo Layout = new(10f, 10f, 1, 1f, [new ControlPointInfo("A", new Vector3(0f, 120f, 0f), 6f, 3f)]);
        public bool SeizeGround => Seize;
        public string MapName => "";
        public TimeSpan CurrentInterpolationDelay => TimeSpan.Zero;
        public IEnumerable<ProjectileView> NewestProjectiles() => [];
        public IReadOnlyList<ProjectileView> Projectiles() => [];
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public float GrenadesOutFor => 0f;
        public int OwnShotsFired => 0;
        public ContentExtras MatchExtras => c.Extras;
        public StimSpec? StimOf(PlayerState s) => null;
        public BotWork Work { get; } = new();
    }

    [Fact]
    public void A_teammate_dying_and_respawning_keeps_the_bots_job_stand_and_via()
    {
        var c = Faithful;
        var world = new SeizeWorld(c) { Me = Fresh(c, Tactical, WeaponSlot.Ranged) with { Team = Team.SpaceMarines } };
        for (int id = 2; id <= 4; id++) world.Mates.Add(Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = id, Team = Team.SpaceMarines, Position = new Vector3(id * 3f, 0f, 0f) });
        // The least eager bot of four (marksman 0.1): two cappers, a cover bot, and this one on push slot 1.
        var brain = new ClassicBotBrain(world, BotArgs.None, new ClassicBotOptions(), BotLog.None) { ProfileOverride = BotProfiles.For("marksman", "tactical") };
        void Run(int from, int to) { for (int k = from; k < to; k++) { world.ConnectedFor = k * Dt; brain.Hold(brain.Step((uint)k)); world.Me = world.Me with { Position = Vector3.Zero }; } }
        Run(0, 60);
        var job = brain.SeizeJobNow;
        var stand = brain.SeizeStandNow;
        int draws = brain.SeizeViaDraws;
        Assert.Equal((BotSeizeSync.Job.Push, 1), job);
        // A capper dies (10 s: longer than the job hold), then respawns at the start.
        int capper = 2;
        world.Mates[0] = world.Mates[0] with { Alive = false };
        Run(60, 360);
        Assert.Equal(job, brain.SeizeJobNow);
        Assert.Equal(stand, brain.SeizeStandNow);
        world.Mates[0] = world.Mates[0] with { Alive = true, Position = new Vector3(0f, -40f, 0f) };
        Run(360, 600);
        Assert.Equal(capper, world.Mates[0].PlayerId);
        Assert.Equal(job, brain.SeizeJobNow);
        Assert.Equal(stand, brain.SeizeStandNow);
        Assert.Equal(draws, brain.SeizeViaDraws);   // no new via key: the via and its timer stay
    }

    [Fact]
    public void The_capper_flag_is_cleared_when_the_Seize_walk_does_not_run()
    {
        // R2d (review polish 5): the supply runs and the range band read "a capper keeps its point" from the Seize walk of this tick, not a stale job.
        var c = Faithful;
        var world = new SeizeWorld(c) { Me = Fresh(c, Tactical, WeaponSlot.Ranged) with { Team = Team.SpaceMarines } };
        for (int id = 2; id <= 4; id++) world.Mates.Add(Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = id, Team = Team.SpaceMarines, Position = new Vector3(id * 3f, 0f, 0f) });
        var brain = new ClassicBotBrain(world, BotArgs.None, new ClassicBotOptions(), BotLog.None) { ProfileOverride = BotProfiles.For("raider", "tactical") };   // the most eager: a capper
        for (int k = 0; k < 30; k++) { world.ConnectedFor = k * Dt; brain.Hold(brain.Step((uint)k)); }
        Assert.Equal(BotSeizeSync.Job.Capture, brain.SeizeJobNow.Job);
        Assert.True(brain.SeizeCapperNow);
        world.Me = world.Me with { Alive = false };
        for (int k = 30; k < 35; k++) { world.ConnectedFor = k * Dt; brain.Hold(brain.Step((uint)k)); }
        Assert.False(brain.SeizeCapperNow);
    }

    [Fact]
    public void Two_enemies_apart_round_an_unhurt_bot_from_its_first_tick_are_no_crossfire()
    {
        // R2d (review polish 7): the first health the bot sees is its reference; before, the first tick counted as damage taken, so a crossfire retreat could start unhurt.
        var c = Faithful;
        var m = new NavigationTests.Level().Floor(-60, -60, 60, 60).Mesh();
        var world = new SeizeWorld(c) { Seize = false, Collision = new CollisionWorld(m, m, null, []), Me = Fresh(c, Tactical, WeaponSlot.Ranged) with { Team = Team.SpaceMarines } };
        world.Mates.Add(Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = 2, Team = Team.SpaceMarines, Position = new Vector3(3f, 0f, 0f) });
        world.Mates.Add(Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = 3, Team = Team.Chaos, Position = new Vector3(0f, 15f, 0f) });
        world.Mates.Add(Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = 4, Team = Team.Chaos, Position = new Vector3(15f, 0f, 0f) });
        var brain = new ClassicBotBrain(world, BotArgs.None, new ClassicBotOptions(), BotLog.None) { ProfileOverride = BotProfiles.For("raider", "tactical") };
        for (int k = 0; k < 60; k++) { world.ConnectedFor = k * Dt; brain.Hold(brain.Step((uint)k)); }
        Assert.Equal(0, brain.CrossfiresSoFar);
        // Hurt now: the crossfire starts.
        world.Me = world.Me with { Health = world.Me.Health - 20f };
        for (int k = 60; k < 70; k++) { world.ConnectedFor = k * Dt; brain.Hold(brain.Step((uint)k)); }
        Assert.True(brain.CrossfiresSoFar > 0, "a hit while two seen enemies stand 90 deg apart is a crossfire");
    }

    [Fact]
    public void A_job_holds_for_its_minimum_time_unless_the_point_life_or_humans_on_it_change()
    {
        var cover = (BotSeizeSync.Job.Cover, 0);
        var cap = (BotSeizeSync.Job.Capture, 0);
        Assert.Equal(cover, BotSeizeSync.HoldJob(cover, cap, 3.0, false, false));
        Assert.Equal(cap, BotSeizeSync.HoldJob(cover, cap, BotSeizeSync.JobHoldSeconds, false, false));
        Assert.Equal(cap, BotSeizeSync.HoldJob(cover, cap, 0.1, true, false));    // a new point or life
        Assert.Equal(cap, BotSeizeSync.HoldJob(cover, cap, 0.1, false, true));    // a human stepped on or off the point
        Assert.Equal(BotSeizeSync.ViaKey(1, 3), BotSeizeSync.ViaKey(1, 3));
        Assert.NotEqual(BotSeizeSync.ViaKey(1, 3), BotSeizeSync.ViaKey(2, 3));
        Assert.NotEqual(BotSeizeSync.ViaKey(1, 3), BotSeizeSync.ViaKey(1, 4));
    }
}

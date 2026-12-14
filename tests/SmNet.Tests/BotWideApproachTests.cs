using System.Numerics;
using SmBots;
using SmNet;
using SmSim;
using Xunit.Abstractions;
using Vector2 = System.Numerics.Vector2;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests;

/// <summary>
/// The wide approach (sg-bot-flank-1212, owner 2026-12-12: "approach enemies at a wide angle - they should move out sideways to try and get shots in not approach an enemy running forwards,
/// when they know the enemy is around a corner as a prime example"; test bots, ours): the restore switch's pins against main, the pure geometry (BotWideApproach) and the brain's
/// chase round a corner, fight approach and Seize walk. Synthetic worlds only.
/// </summary>
public class BotWideApproachTests(ITestOutputHelper output)
{
    /// <summary>A world with any players (Others), optional collision and an optional Seize Ground layout with one point.</summary>
    internal sealed class WideWorld(SimConfig c) : IBotWorldView
    {
        public PlayerState Me;
        public List<PlayerState> Players = [];
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => Players;
        public double ConnectedFor { get; set; }
        public SimConfig? Config => c;
        public CollisionWorld? Collision { get; set; }
        public SeizeGroundInfo? Layout;
        public MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<ControlPointView> Points => Layout is null ? [] : [new ControlPointView(Team.None, Team.None, 0f, false)];
        public SeizeGroundInfo? SeizeLayout => Layout;
        public bool SeizeGround => Layout is not null;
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

    static readonly SimConfig C = CancelGateTests.Plays(Faithful, CancelData.Shipped);

    static PlayerState Player(int id, Team team, Vector3 at, float yaw = 0f) =>
        Fresh(C, Tactical, WeaponSlot.Ranged) with { PlayerId = id, Team = team, Position = at, Yaw = yaw, Grenades = 0 };

    static ClassicBotBrain Brain(WideWorld world, string profile, params string[] args) =>
        new(world, new BotArgs(["--bot-accuracy", "1", .. args]), new ClassicBotOptions { SyncPlans = true }, BotLog.None)
        { BusyOverride = true, ProfileOverride = BotProfiles.For(profile, "tactical") };

    /// <summary>FNV-1a over every field of every input sent (exact bits).</summary>
    sealed class InputHash
    {
        ulong _h = 14695981039346656037UL;
        void Add(uint v) { for (int i = 0; i < 4; i++) { _h ^= (v >> (8 * i)) & 0xFF; _h *= 1099511628211UL; } }
        void Add(float f) => Add((uint)BitConverter.SingleToInt32Bits(f));
        public void Add(PlayerInput p)
        {
            Add(p.Tick); Add(p.MoveX); Add(p.MoveY); Add(p.Yaw); Add((uint)p.Buttons); Add(p.Pitch); Add(p.ViewTick); Add(p.ShotYawOffset); Add(p.ShotPitchOffset);
            Add(p.ShotOriginX); Add(p.ShotOriginY); Add(p.ShotOriginZ); Add((uint)p.MeleeTarget); Add(p.ViewFraction); Add(p.BodyTick);
        }
        public string Value => _h.ToString("x16");
    }

    /// <summary>Full health and shield of a fresh Tactical (kept every tick: no low-health retreat).</summary>
    static readonly PlayerState Full = Fresh(C, Tactical, WeaponSlot.Ranged);

    /// <summary>One tick: the brain's input through its hold, the bot stepped by the simulation (with the world's collision), the others kept alive and unhurt.</summary>
    static PlayerInput Tick(ClassicBotBrain brain, WideWorld world, int k)
    {
        world.ConnectedFor = k * Dt;
        for (int i = 0; i < world.Players.Count; i++) world.Players[i] = world.Players[i] with { Health = Full.Health, Shield = Full.Shield, Alive = true };
        var sent = brain.Hold(brain.Step((uint)k));
        world.Me = Combat.StepPlayer(world.Me, sent, C, out _, world.Collision) with { Health = Full.Health, Shield = Full.Shield, Alive = true };
        return sent;
    }

    // ---- the scenarios (the pins' and the brain tests') ----

    static NavGraph OpenFloor(float half) => NavGraph.Build(new NavigationTests.Level().Floor(-half, -half, half, half).Mesh(), null, NavSettings.From(C));

    /// <summary>Annihilation, open ground: the bot (Tactical) with a teammate, an enemy 60 m north that faces the teammate and drifts sideways.</summary>
    internal static (ClassicBotBrain, WideWorld) TeamFight(params string[] args)
    {
        var world = new WideWorld(C) { Me = Player(1, Team.SpaceMarines, Vector3.Zero) };
        world.Players.Add(Player(2, Team.SpaceMarines, new Vector3(8f, 2f, 0f)));
        world.Players.Add(Player(3, Team.Chaos, new Vector3(0f, 60f, 0f), MathF.PI));
        var brain = Brain(world, "raider", args);
        brain.NavOverride = OpenFloor(90f);
        return (brain, world);
    }

    static void MoveTeamFightEnemy(WideWorld world, int k)
    {
        float t = k * Dt;
        var e = world.Players[1];
        var at = new Vector3(6f * MathF.Sin(t * 0.4f), 60f - MathF.Min(t, 20f), 0f);
        var mate = world.Players[0].Position;
        world.Players[1] = e with { Position = at, Yaw = MathF.Atan2(-(mate.X - at.X), mate.Y - at.Y) };
    }

    /// <summary>Seize Ground: the bot (the most eager profile: a capper) and three teammates; one point 100 m north with an enemy on it facing south.</summary>
    internal static (ClassicBotBrain, WideWorld) SeizeApproach(params string[] args)
    {
        var world = new WideWorld(C) { Me = Player(1, Team.SpaceMarines, Vector3.Zero), Layout = new SeizeGroundInfo(10f, 10f, 1, 1f, [new ControlPointInfo("A", new Vector3(0f, 100f, 0f), 6f, 3f)]) };
        for (int id = 2; id <= 4; id++) world.Players.Add(Player(id, Team.SpaceMarines, new Vector3(id * 3f, -4f, 0f)));
        world.Players.Add(Player(5, Team.Chaos, new Vector3(1f, 98f, 0f), MathF.PI));
        var brain = Brain(world, "raider", args);
        brain.NavOverride = OpenFloor(130f);
        return (brain, world);
    }

    /// <summary>
    /// An L corridor (8 m wide): north from y -10 to 38 along x -4..4, then east along y 30..38 to x 40; the inner corner at (4, 30). The bot starts at (0, 12); the enemy stands in the east
    /// arm at (20, 34) facing the corner, aiming (so the bot hears him within 30 m: the wide approach's "known"; owner card "Only seen, heard or fought"). The bot cannot see him until it
    /// rounds the corner.
    /// </summary>
    internal static readonly Lazy<(NavGraph Graph, CollisionWorld World)> Corner = new(() =>
    {
        var level = new NavigationTests.Level().Floor(-4, -10, 4, 38).Floor(4, 30, 40, 38)
            .Wall(-4, -10, -4, 38).Wall(4, -10, 4, 30).Wall(4, 30, 40, 30).Wall(-4, 38, 40, 38).Wall(-4, -10, 4, -10).Wall(40, 30, 40, 38);
        var mesh = level.Mesh();
        var world = new CollisionWorld(mesh, mesh, null, []);
        return (NavGraph.Build(world.CharacterFor(Team.SpaceMarines), null, NavSettings.From(C)), world);
    });

    internal static readonly Vector3 CornerEnemy = new(20f, 34f, 0f);

    internal static (ClassicBotBrain, WideWorld) CornerChase(params string[] args) => CornerChaseWith(true, args);

    /// <summary>The corner chase; <paramref name="heard"/> false: a silent enemy the bot neither sees, hears nor learns of from a teammate.</summary>
    internal static (ClassicBotBrain, WideWorld) CornerChaseWith(bool heard, params string[] args)
    {
        var (graph, collision) = Corner.Value;
        var world = new WideWorld(C) { Me = Player(1, Team.SpaceMarines, new Vector3(0f, 12f, 0f)), Collision = collision };
        world.Players.Add(Player(2, Team.Chaos, CornerEnemy, MathF.PI / 2f) with { Aiming = heard });
        var brain = Brain(world, "raider", args);
        brain.NavOverride = graph;
        return (brain, world);
    }

    static string Run((ClassicBotBrain Brain, WideWorld World) s, int ticks, Action<WideWorld, int>? move = null)
    {
        var hash = new InputHash();
        for (int k = 0; k < ticks; k++) { move?.Invoke(s.World, k); hash.Add(Tick(s.Brain, s.World, k)); }
        return hash.Value;
    }

    // ---- the pins: recorded on unmodified main 38ced11f3 before any product edit ----

    /// <summary>The input-sequence hashes of the three scenarios on main 38ced11f3 (the team fight and Seize hashes recorded there before any product edit; the corner hash re-recorded there after the scenario fix, see commit 1f4217f1).</summary>
    const string MainTeamFight = "cbc991fe43f472fa", MainSeizeApproach = "aa7064ffd96c3f4a", MainCornerChase = "d10322d2f657a425";

    [Theory]
    [InlineData("--bot-old-approach")]
    [InlineData("--bot-old-flank")]
    [InlineData("--bot-old-busy")]
    public void With_the_restore_switch_the_scenarios_send_what_main_sent(string flag)
    {
        // --bot-old-flank and --bot-old-busy turn the wide approach off with the older layers: main with those flags is not pinned here, only that the run still equals itself on main's code
        // paths is covered by the first switch; for them the check is that no wide-approach input is sent (the plan and the step stay empty).
        if (flag == "--bot-old-approach")
        {
            // barrel-shots-1213: main's bots fired with a blocked barrel too (--bot-old-barrel-fire; the corner chase's shots meet the corner at the barrel, ClassicBotBrain.BarrelHold.cs).
            Assert.Equal(MainTeamFight, Run(TeamFight(flag, "--bot-old-barrel-fire"), 600, MoveTeamFightEnemy));
            Assert.Equal(MainSeizeApproach, Run(SeizeApproach(flag, "--bot-old-barrel-fire"), 600));
            Assert.Equal(MainCornerChase, Run(CornerChase(flag, "--bot-old-barrel-fire"), 450));
            return;
        }
        foreach (var s in new[] { TeamFight(flag), SeizeApproach(flag), CornerChase(flag) })
        {
            for (int k = 0; k < 450; k++) Tick(s.Item1, s.Item2, k);
            Assert.False(s.Item1.WideOn);
            Assert.Null(s.Item1.WidePlanNow);
            Assert.Equal(0, s.Item1.WideStepsNow);
        }
    }

    [Fact]
    public void Without_the_switch_the_scenarios_change()
    {
        Assert.NotEqual(MainTeamFight, Run(TeamFight(), 600, MoveTeamFightEnemy));
        Assert.NotEqual(MainSeizeApproach, Run(SeizeApproach(), 600));
        Assert.NotEqual(MainCornerChase, Run(CornerChase(), 450));
    }

    // ---- the pure geometry ----

    static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Y), new(b.X, b.Y));
    static Vector3? OnFloor(Vector3 p) => p;

    static bool SeesOn(CollisionWorld world, Vector3 from, Vector3 to)
    {
        var a = from + new Vector3(0, 0, C.EyeHeight);
        var b = to + new Vector3(0, 0, ClassicBotBrain.BotTargetHeight);
        var line = b - a;
        float length = line.Length();
        return length <= 0.3f || world.Weapons.Raycast(a, line / length, length - 0.15f) is null;
    }

    static bool OffWallOn(CollisionWorld world, Vector3 spot)
    {
        for (int k = 0; k < 8; k++)
        {
            float a = k * MathF.PI / 4f;
            if (world.Weapons.Raycast(spot + new Vector3(0, 0, 1.0f), new Vector3(MathF.Cos(a), MathF.Sin(a), 0), BotWideRules.WallClear) is not null) return false;
        }
        return true;
    }

    static Vector3? SnapOn(NavGraph g, Vector3 p) => g.Nearest(p, 3f, 3f) is var n and >= 0 ? g.Position(n) : null;

    [Fact]
    public void Round_a_corner_the_plan_stages_hidden_and_off_the_wall_then_peeks_from_range_wide_of_the_inside_corner()
    {
        var (graph, world) = Corner.Value;
        var me = new Vector3(0f, 8f, 0f);
        Assert.False(SeesOn(world, me, CornerEnemy));
        var plan = BotWideApproach.Plan(me, CornerEnemy, MathF.PI / 2f, 18f, 0, p => SnapOn(graph, p), s => SeesOn(world, s, CornerEnemy), s => OffWallOn(world, s))!.Value;
        output.WriteLine($"stage {plan.Stage}, peek {plan.Peek} ({Flat(plan.Peek, CornerEnemy):F1} m from the enemy), corner {plan.Corner}");
        Assert.True(plan.Corner, "a corner plan");
        Assert.True(SeesOn(world, plan.Peek, CornerEnemy), "the peek point sees the enemy");
        Assert.False(SeesOn(world, plan.Stage, CornerEnemy), "the stage is hidden from it");
        Assert.True(OffWallOn(world, plan.Stage), "the stage is off the wall");
        Assert.True(Flat(plan.Peek, CornerEnemy) >= BotWideRules.PeekMin, "seen from a distance first");
        Assert.InRange(Flat(plan.Stage, plan.Peek), 1f, 6f);
        // Wide of the inside corner (4, 30): the peek point stands off it, out in the corridor.
        Assert.True(Flat(plan.Peek, new Vector3(4f, 30f, 0f)) > 2.5f, $"peek {plan.Peek} hugs the corner");
        // The strafe out runs across the line to the enemy, not at him.
        var strafe = plan.Peek - plan.Stage;
        var toEnemy = CornerEnemy - plan.Stage;
        float off = MathF.Acos(Vector2.Dot(Vector2.Normalize(new(strafe.X, strafe.Y)), Vector2.Normalize(new(toEnemy.X, toEnemy.Y)))) * 180f / MathF.PI;
        output.WriteLine($"strafe out {off:F0} deg off the bearing to the enemy");
        Assert.True(off >= 50f, $"strafe out {off:F0} deg off the bearing");
    }

    [Fact]
    public void In_the_open_the_plan_has_no_stage_and_a_bound_or_a_blind_world_gives_none()
    {
        var me = new Vector3(0f, -25f, 0f);
        var enemy = Vector3.Zero;
        var plan = BotWideApproach.Plan(me, enemy, MathF.PI, 18f, 0, OnFloor, _ => true)!.Value;
        Assert.False(plan.Corner);
        Assert.Equal(plan.Stage, plan.Peek);
        float wide = MathF.Abs(BotBusyRules.Wrap(BotBusyRules.YawTo(enemy, plan.Peek)!.Value - BotBusyRules.YawTo(enemy, me)!.Value)) * 180f / MathF.PI;
        output.WriteLine($"open peek {plan.Peek}: {wide:F0} deg round the enemy off the bot's straight line");
        Assert.True(wide >= 30f, "a wide angle, not the straight line");
        Assert.Null(BotWideApproach.Plan(me, enemy, MathF.PI, 18f, 0, OnFloor, _ => false));
        // A bound (the Seize gain) is kept by every point.
        var stand = new Vector3(0f, 10f, 0f);
        var bounded = BotWideApproach.Plan(me, enemy, MathF.PI, 18f, 0, OnFloor, _ => true, avoid: p => Flat(p, stand) > Flat(me, stand) - BotWideRules.CapperGain);
        Assert.NotNull(bounded);   // review N6: the bound is met, not dodged by a null
        Assert.True(Flat(bounded.Value.Peek, stand) <= Flat(me, stand) - BotWideRules.CapperGain);
        Assert.True(Flat(bounded.Value.Stage, stand) <= Flat(me, stand) - BotWideRules.CapperGain);
        // Review S5: an accept rule (the capper's detour) that refuses every stage and peek point gives none.
        Assert.Null(BotWideApproach.Plan(me, enemy, MathF.PI, 18f, 0, OnFloor, _ => true, accept: (_, _) => false));
        // Review N2: the rings are capped below the engage range.
        var capped = BotWideApproach.Plan(me, enemy, MathF.PI, 40f, 0, OnFloor, _ => true, maxRange: 16f)!.Value;
        Assert.True(Flat(capped.Peek, enemy) <= 16.5f, $"peek {Flat(capped.Peek, enemy):F1} m from the enemy");
    }

    [Fact]
    public void Against_an_enemy_busy_with_a_teammate_the_peek_point_and_the_side_step_take_his_flank()
    {
        // Third round (the A/B: busy flanks fell in Seize): with the teammate he fights the peek point and the side step go round him, away from that teammate's line.
        var enemy = Vector3.Zero;
        var me = new Vector3(4f, -28f, 0f);
        static float Sep(Vector3 e, Vector3 a, Vector3 b) => MathF.Abs(BotBusyRules.Wrap(BotBusyRules.YawTo(e, a)!.Value - BotBusyRules.YawTo(e, b)!.Value)) * 180f / MathF.PI;
        var plain = BotWideApproach.Plan(me, enemy, MathF.PI, 18f, 0, OnFloor, _ => true)!.Value;
        // Recheck 3, N1: the teammate stands 20 m from him on the bearing of the plain pick, so without the flank term the pick is on his line (0 degrees) and the assertion below fails.
        var bearing = Vector3.Normalize(plain.Peek - enemy);
        var opponent = enemy + bearing * 20f;
        var flank = BotWideApproach.Plan(me, enemy, MathF.PI, 18f, 0, OnFloor, _ => true, opponent: opponent)!.Value;
        output.WriteLine($"peek {Sep(enemy, flank.Peek, opponent):F0} deg round him from the teammate (without the term: {Sep(enemy, plain.Peek, opponent):F0} deg)");
        Assert.True(Sep(enemy, plain.Peek, opponent) < BotAngleRules.FlankWant, "the plain pick is on the teammate's line (the geometry separates the two)");
        Assert.True(Sep(enemy, flank.Peek, opponent) >= BotAngleRules.FlankWant, $"the flank pick is {Sep(enemy, flank.Peek, opponent):F0} deg round him");
        var step = BotWideApproach.SideStep(new Vector3(0f, -40f, 0f), enemy, new Vector3(0f, 10f, 0f), 0f, 0, OnFloor, _ => true, opponent: new Vector3(-3f, -20f, 0f))!.Value;
        Assert.True(step.Spot.X > 0f, $"the step {step.Spot} goes to his side away from the teammate");
    }

    [Fact]
    public void A_peek_point_never_backs_away_from_the_enemy_and_a_near_enemy_gets_no_plan()
    {
        // Review S4: the bot 9 m from the enemy, a 20 m weapon: every ring (15-26 m) is farther from him than the bot plus 2 m.
        var enemy = Vector3.Zero;
        Assert.Null(BotWideApproach.Plan(new Vector3(0f, -9f, 0f), enemy, MathF.PI, 20f, 0, OnFloor, _ => true));
        // From 25 m the peek point is at most 2 m farther than the bot.
        var me = new Vector3(0f, -25f, 0f);
        var plan = BotWideApproach.Plan(me, enemy, MathF.PI, 20f, 0, OnFloor, _ => true)!.Value;
        Assert.True(Flat(plan.Peek, enemy) <= Flat(me, enemy) + BotWideRules.NoBackOff + 0.01f);
    }

    [Fact]
    public void A_stage_across_an_unwalkable_line_from_its_peek_point_is_not_taken()
    {
        // Review S2: the corner's stage must be walkable to its peek point (no thin wall between them).
        var (graph, world) = Corner.Value;
        var me = new Vector3(0f, 8f, 0f);
        var plan = BotWideApproach.Plan(me, CornerEnemy, MathF.PI / 2f, 18f, 0, p => SnapOn(graph, p), s => SeesOn(world, s, CornerEnemy), s => OffWallOn(world, s),
            walkable: (_, _) => false);
        Assert.True(plan is null || !plan.Value.Corner);
        var walkable = BotWideApproach.Plan(me, CornerEnemy, MathF.PI / 2f, 18f, 0, p => SnapOn(graph, p), s => SeesOn(world, s, CornerEnemy), s => OffWallOn(world, s),
            walkable: (a, b) => graph.FloorAlong(a, b, 0.5f, 0.75f))!.Value;
        Assert.True(walkable.Corner);
    }

    [Fact]
    public void A_side_step_gains_ground_toward_the_goal_and_runs_sideways_to_the_enemy()
    {
        var me = Vector3.Zero;
        var goal = new Vector3(0f, 60f, 0f);
        var enemy = new Vector3(0f, 40f, 0f);   // on the way, between the bot and its point
        var step = BotWideApproach.SideStep(me, enemy, goal, BotWideRules.CapperGain, 0, OnFloor, _ => true)!.Value;
        output.WriteLine($"step {step.Spot}: gain {step.Gain:F1} m, {step.Sideways:F0} deg off the line to the enemy");
        Assert.True(step.Gain >= BotWideRules.CapperGain);
        Assert.True(step.Sideways >= BotWideRules.StepSideways);
        Assert.True(Flat(step.Spot, goal) <= Flat(me, goal) - BotWideRules.CapperGain);
        // No step sees the enemy, or the gain cannot be had: none.
        Assert.Null(BotWideApproach.SideStep(me, enemy, goal, BotWideRules.CapperGain, 0, OnFloor, _ => false));
        Assert.Null(BotWideApproach.SideStep(me, enemy, goal, 9f, 0, OnFloor, _ => true));
        // A support bot (no gain asked) may step fully sideways.
        var support = BotWideApproach.SideStep(me, enemy, goal, BotWideRules.SupportGain, 0, OnFloor, _ => true)!.Value;
        Assert.True(support.Sideways >= step.Sideways - 0.5f);
    }

    [Fact]
    public void The_approach_classes_split_straight_oblique_and_sideways_moves()
    {
        Assert.Equal(0, BotWideApproach.ApproachClass(0f, 5f, 0f, 10f));
        Assert.Equal(1, BotWideApproach.ApproachClass(3f, 5f, 0f, 10f));     // 31 deg
        Assert.Equal(2, BotWideApproach.ApproachClass(5f, 1f, 0f, 10f));     // 79 deg
        Assert.Equal(-1, BotWideApproach.ApproachClass(0f, -5f, 0f, 10f));   // away from him
        Assert.Equal(-1, BotWideApproach.ApproachClass(0f, 0.2f, 0f, 10f));  // too slow
    }

    [Fact]
    public void The_fight_approach_steps_go_out_wide_with_the_wide_approach_and_as_before_without()
    {
        var me = new Vector3(0f, -60f, 0f);
        var enemy = Vector3.Zero;
        static float OffLine(Vector3 me, Vector3 enemy, Vector3 spot) =>
            MathF.Abs(BotBusyRules.Wrap(BotBusyRules.YawTo(me, spot)!.Value - BotBusyRules.YawTo(me, enemy)!.Value)) * 180f / MathF.PI;
        var wide = BotFightAngle.Pick(me, enemy, MathF.PI, 15f, [], 0, OnFloor, _ => true, wide: true)!.Value;
        var old = BotFightAngle.Pick(me, enemy, MathF.PI, 15f, [], 0, OnFloor, _ => true)!.Value;
        output.WriteLine($"wide step {OffLine(me, enemy, wide.Spot):F0} deg off the line, old {OffLine(me, enemy, old.Spot):F0} deg");
        Assert.True(OffLine(me, enemy, wide.Spot) >= 44f);
        Assert.InRange(OffLine(me, enemy, old.Spot), 15f, 40f);   // round 2: 20-35 degree steps
    }

    // ---- the brain ----

    /// <summary>
    /// The chase round the corner: the distance (flat) at which the bot first sees the enemy, the move's angle off the bearing over the last half second before it, the longest still run (s),
    /// how far it is from the inside corner (4, 30) then, and how far its view is off the bearing to the enemy then (deg).
    /// </summary>
    static (float SightAt, float OffBefore, double LongestStill, ClassicBotBrain Brain, float FromCorner, float ViewOff) ChaseToSight(params string[] args)
    {
        var (brain, world) = CornerChase(args);
        var (_, collision) = Corner.Value;
        var offs = new List<float>();
        double still = 0, longest = 0;
        for (int k = 0; k < 900; k++)
        {
            var before = world.Me.Position;
            var sent = Tick(brain, world, k);
            var me = world.Me.Position;
            var moved = new Vector2(me.X - before.X, me.Y - before.Y);
            if (moved.Length() < 0.01f) { still += Dt; longest = Math.Max(longest, still); } else still = 0;
            if (moved.Length() > 0.01f)
            {
                var toEnemy = new Vector2(CornerEnemy.X - me.X, CornerEnemy.Y - me.Y);
                offs.Add(MathF.Acos(Math.Clamp(Vector2.Dot(Vector2.Normalize(moved), Vector2.Normalize(toEnemy)), -1f, 1f)) * 180f / MathF.PI);
                if (offs.Count > 15) offs.RemoveAt(0);
            }
            if (SeesOn(collision, me, CornerEnemy))
            {
                float bearing = MathF.Atan2(-(CornerEnemy.X - me.X), CornerEnemy.Y - me.Y);
                return (Flat(me, CornerEnemy), offs.Count > 0 ? offs.Average() : 0f, longest, brain, Flat(me, new Vector3(4f, 30f, 0f)),
                    MathF.Abs(BotBusyRules.Wrap(sent.Yaw - bearing)) * 180f / MathF.PI);
            }
        }
        return (0f, 0f, longest, brain, 0f, 180f);
    }

    [Fact]
    public void Round_the_corner_the_bot_keeps_off_the_wall_strafes_out_facing_him_and_sees_him_from_farther_than_with_the_switch()
    {
        var wide = ChaseToSight();
        var old = ChaseToSight("--bot-old-approach");
        output.WriteLine($"wide: first sight at {wide.SightAt:F1} m, {wide.FromCorner:F1} m from the inside corner, the move {wide.OffBefore:F0} deg off the bearing before it, the view {wide.ViewOff:F0} deg off, " +
                         $"longest still {wide.LongestStill:F2} s; --bot-old-approach: {old.SightAt:F1} m, {old.FromCorner:F1} m from the corner, {old.OffBefore:F0} deg, view {old.ViewOff:F0} deg off");
        Assert.True(wide.SightAt > 0f && old.SightAt > 0f, "both come round the corner");
        Assert.True(wide.SightAt >= old.SightAt + 3f, "seen from a distance first");
        Assert.True(wide.FromCorner >= old.FromCorner + 2f, "off the inside corner's wall");
        Assert.True(wide.OffBefore >= 45f, "it strafes out sideways");
        Assert.True(wide.ViewOff <= 30f, "already facing him when he comes into view");
        Assert.True(wide.LongestStill <= 0.2, "never stands still");
        Assert.True(wide.Brain.WidePlanNow is { Corner: true }, "on its corner plan when the enemy came in sight");
    }

    [Fact]
    public void A_capper_side_steps_only_where_it_gains_ground_never_stands_and_still_reaches_its_point()
    {
        static (int Ticks, int Steps, float WorstGain, int Still, int[] Seen) Walk(params string[] args)
        {
            var (brain, world) = SeizeApproach(args);
            var point = new Vector3(0f, 100f, 0f);
            BotSideStep? last = null;
            float worst = float.MaxValue;
            int still = 0, stillRun = 0;
            for (int k = 0; k < 1800; k++)
            {
                var before = world.Me.Position;
                var sent = Tick(brain, world, k);
                if (brain.WideStepNow is { } step && (last is not { } l || l.Spot != step.Spot))
                {
                    worst = MathF.Min(worst, Flat(before, brain.SeizeStandNow) - Flat(step.Spot, brain.SeizeStandNow));
                    last = step;
                }
                bool moving = MathF.Abs(sent.MoveX) + MathF.Abs(sent.MoveY) > 0.05f;
                stillRun = moving ? 0 : stillRun + 1;
                still = Math.Max(still, stillRun);
                if (Flat(world.Me.Position, point) <= 6f * 0.6f) return (k, brain.WideStepsNow, worst, still, (int[])brain.WideClassesNow.Seen.Clone());
            }
            return (1800, brain.WideStepsNow, worst, still, (int[])brain.WideClassesNow.Seen.Clone());
        }
        var wide = Walk();
        var old = Walk("--bot-old-approach");
        output.WriteLine($"wide: inside after {wide.Ticks} ticks, {wide.Steps} side steps (least gain {wide.WorstGain:F1} m), longest input stand {wide.Still} ticks, in-sight classes {string.Join("/", wide.Seen)}; " +
                         $"--bot-old-approach: {old.Ticks} ticks, classes {string.Join("/", old.Seen)}");
        Assert.True(wide.Steps > 0, "side steps on the way");
        Assert.True(wide.WorstGain >= BotWideRules.CapperGain - 0.6f, $"every step gains ground (least {wide.WorstGain:F1} m)");   // snapped to the graph's 0.5 m cells
        Assert.True(wide.Ticks < 1800 && wide.Ticks <= old.Ticks * 1.35, $"reaches the point: {wide.Ticks} ticks, the switch {old.Ticks}");
        Assert.True(wide.Still <= 6, "never stands");
        Assert.True(wide.Seen[2] + wide.Seen[1] > old.Seen[2] + old.Seen[1], "more of the approach off the straight line");
    }

    [Fact]
    public void A_capper_inside_its_point_takes_no_side_step()
    {
        var (brain, world) = SeizeApproach();
        world.Me = world.Me with { Position = new Vector3(0f, 99f, 0f) };
        world.Players[3] = world.Players[3] with { Position = new Vector3(0f, 120f, 0f) };
        for (int k = 0; k < 300; k++)
        {
            Tick(brain, world, k);
            world.Me = world.Me with { Position = new Vector3(Math.Clamp(world.Me.Position.X, -1f, 1f), Math.Clamp(world.Me.Position.Y, 98f, 100f), 0f) };
        }
        Assert.Equal(0, brain.WideStepsNow);
        Assert.Null(brain.WidePlanNow);
    }

    [Fact]
    public void In_a_fight_from_far_the_approach_runs_more_sideways_than_with_the_switch()
    {
        static int[] Classes(params string[] args)
        {
            var (brain, world) = TeamFight(args);
            for (int k = 0; k < 600; k++) { MoveTeamFightEnemy(world, k); Tick(brain, world, k); }
            return brain.WideClassesNow.Seen;
        }
        var wide = Classes();
        var old = Classes("--bot-old-approach");
        output.WriteLine($"in-sight approach ticks straight/oblique/sideways: wide {string.Join("/", wide)}, --bot-old-approach {string.Join("/", old)}");
        static float Share(int[] c) => c.Sum() > 0 ? (float)c[2] / c.Sum() : 0f;
        Assert.True(Share(wide) > Share(old), "a larger sideways share");
    }

    [Fact]
    public void An_enemy_the_bot_has_not_seen_heard_or_learned_of_is_chased_as_before()
    {
        // Owner card 2026-12-12 "Only seen, heard or fought": a silent enemy behind the corner gets no wide plan; until the bot sees him it sends what the switch sends.
        var (wide, ww) = CornerChaseWith(false);
        var (old, ow) = CornerChaseWith(false, "--bot-old-approach");
        var (_, collision) = Corner.Value;
        int k = 0;
        for (; k < 900 && !SeesOn(collision, ww.Me.Position, CornerEnemy); k++)
        {
            var a = Tick(wide, ww, k);
            var b = Tick(old, ow, k);
            Assert.Equal(b, a);
        }
        output.WriteLine($"same inputs for {k} ticks until first sight");
        Assert.True(k > 30, "the chase ran a while");
        Assert.Equal(0, wide.WidePlanCallsNow);
        Assert.False(wide.WideKnowsNow(2) && k < 900 && wide.WidePlanNow is not null);
    }

    [Fact]
    public void Plans_are_made_at_most_every_PlanEvery_seconds()
    {
        // Review S3: the corner chase with a heard enemy, 15 s.
        var (brain, world) = CornerChase();
        const int ticks = 450;
        for (int k = 0; k < ticks; k++) Tick(brain, world, k);
        double seconds = ticks * Dt;
        output.WriteLine($"{brain.WidePlanCallsNow} plans in {seconds:F0} s");
        Assert.True(brain.WidePlanCallsNow > 0);
        Assert.True(brain.WidePlanCallsNow <= seconds / BotWideRules.PlanEvery + 1);
    }

    /// <summary>
    /// Review S6, re-review R1: the corner chase with the enemy pacing 16-24 m along the east arm, both arms over the same absolute window (ticks 0-1199): the tick of first sight, the ticks
    /// with him in sight, the changes from a fight tick to a chase tick (any non-fight tick after a fight tick while he is out of sight), and the longest still run.
    /// </summary>
    static (int First, int SeenTicks, int FightToChase, double LongestStill, float SightAt) Window(params string[] args)
    {
        var (brain, world) = CornerChase(args);
        var (_, collision) = Corner.Value;
        int first = -1, seenTicks = 0, changes = 0;
        bool lastFight = false;
        double still = 0, longest = 0;
        float sightAt = 0f;
        for (int k = 0; k < 1200; k++)
        {
            float x = 20f + 4f * MathF.Sin(k * Dt * 0.6f);
            world.Players[0] = world.Players[0] with { Position = new Vector3(x, 34f, 0f) };
            var before = world.Me.Position;
            Tick(brain, world, k);
            var me = world.Me.Position;
            if (new Vector2(me.X - before.X, me.Y - before.Y).Length() < 0.01f) { still += Dt; longest = Math.Max(longest, still); } else still = 0;
            bool sees = SeesOn(collision, me, world.Players[0].Position);
            if (first < 0 && sees) { first = k; sightAt = Flat(me, world.Players[0].Position); }
            if (sees) seenTicks++;
            bool fight = brain.Note.StartsWith("fighting");
            if (lastFight && !fight && !sees) changes++;
            lastFight = fight;
        }
        return (first, seenTicks, changes, longest, sightAt);
    }

    [Fact]
    public void Over_the_same_window_both_arms_hold_the_pacing_enemy_in_sight_without_flapping()
    {
        var wide = Window();
        var old = Window("--bot-old-approach");
        output.WriteLine($"ticks 0-1199, pacing enemy: wide first sight tick {wide.First} at {wide.SightAt:F1} m, in sight {wide.SeenTicks} ticks, fight-to-chase {wide.FightToChase}, longest still {wide.LongestStill:F2} s; " +
                         $"--bot-old-approach first sight tick {old.First} at {old.SightAt:F1} m, in sight {old.SeenTicks} ticks, fight-to-chase {old.FightToChase}, longest still {old.LongestStill:F2} s");
        Assert.True(wide.First >= 0 && old.First >= 0, "both see him");
        Assert.True(wide.SightAt >= old.SightAt + 3f, "seen from farther");
        Assert.True(wide.SeenTicks >= 0.8 * old.SeenTicks, $"in sight {wide.SeenTicks} ticks against the switch's {old.SeenTicks}");
        Assert.True(wide.FightToChase <= old.FightToChase + 2, $"{wide.FightToChase} fight-to-chase changes against the switch's {old.FightToChase}");
    }

    // ---- re-review R1 and R6: the brain's knowledge ----

    /// <summary>The corner world with a silent enemy (never aiming) the test moves itself.</summary>
    static (ClassicBotBrain, WideWorld) Corner2(Vector3 me, Vector3 enemy, params string[] args)
    {
        var (graph, collision) = Corner.Value;
        var world = new WideWorld(C) { Me = Player(1, Team.SpaceMarines, me), Collision = collision };
        world.Players.Add(Player(2, Team.Chaos, enemy, MathF.PI));
        var brain = Brain(world, "raider", args);
        brain.NavOverride = graph;
        return (brain, world);
    }

    [Fact]
    public void An_enemy_seen_and_then_lost_round_the_corner_gets_the_corner_move()
    {
        // Re-review R1, the owner's prime case: the bot sees him up the corridor, he walks round the corner (silent), and within 3 s of losing him the bot makes a corner plan.
        var (brain, world) = Corner2(new Vector3(0f, 4f, 0f), new Vector3(0f, 32f, 0f));
        var (_, collision) = Corner.Value;
        int lost = -1, cornerAt = -1, k = 0;
        for (; k < 600; k++)
        {
            var e = world.Players[0].Position;
            if (k >= 45 && e.X < 20f) world.Players[0] = world.Players[0] with { Position = new Vector3(MathF.Min(20f, e.X + 0.15f), 34f, 0f), Yaw = -MathF.PI / 2f };
            Tick(brain, world, k);
            bool sees = SeesOn(collision, world.Me.Position, world.Players[0].Position);
            if (sees) lost = -1; else if (lost < 0 && k > 45) lost = k;
            if (lost >= 0 && brain.WidePlanNow is { Corner: true }) { cornerAt = k; break; }
        }
        output.WriteLine($"lost at tick {lost}, corner plan at tick {cornerAt} ({(cornerAt - lost) * Dt:F1} s later); known at {brain.WideKnownPosNow(2)}");
        Assert.True(lost >= 0, "he went out of sight");
        Assert.True(cornerAt >= 0 && (cornerAt - lost) * Dt <= 1.5, "a corner plan within 1.5 s of losing him (recheck 2, F2: the old 3 s hold would fail this)");
        // The plan aims at where the bot last saw him, not where he is now.
        Assert.NotNull(brain.WideKnownPosNow(2));
        Assert.True(Flat(brain.WideKnownPosNow(2)!.Value, world.Players[0].Position) > 1f || world.Players[0].Position.X >= 20f);
    }

    [Fact]
    public void The_plan_uses_the_last_known_position_and_a_peek_reached_without_him_forgets_him()
    {
        // R6: heard at (20, 34) for 2 s, then silent and gone behind the east end wall: the known position stays at (20, 34) and the bot, reaching its peek point without seeing him, forgets him.
        var (brain, world) = CornerChase();
        for (int k = 0; k < 60; k++) Tick(brain, world, k);
        Assert.True(brain.WideKnowsNow(2));
        world.Players[0] = world.Players[0] with { Aiming = false, Position = new Vector3(60f, 34f, 0f) };
        bool forgot = false;
        int forgotAt = -1;
        for (int k = 60; k < 900 && !forgot; k++)
        {
            Tick(brain, world, k);
            if (brain.WideKnownPosNow(2) is { } at) Assert.True(Flat(at, CornerEnemy) < 0.5f, $"known at {at}, not his live position");
            forgot = !brain.WideKnowsNow(2);
            if (forgot) forgotAt = k;
        }
        output.WriteLine($"forgot him: {forgot}, peeks reached unseen {brain.WidePeeksUnseenNow}");
        Assert.True(forgot, "forgotten");
        Assert.True(brain.WidePeeksUnseenNow >= 1, "at the peek point, not by the 20 s memory (recheck 2, F6)");
        Assert.True((forgotAt - 60) * Dt < 15.0, $"forgotten {(forgotAt - 60) * Dt:F1} s after he went silent");
    }

    [Fact]
    public void A_teammate_fighting_him_makes_him_known_only_when_that_teammate_sees_him()
    {
        // R3, R6: a firing teammate in the east arm facing him: known. A firing teammate facing him through the wall: not known.
        // Recheck 3, N1: both teammates stand where the flank point they give (BotTactics.FlankPoint) is off the graph, so the chase takes no flank goal and the wide approach's
        // knowledge (the sight ray of R3) is what decides; every tick is checked to be a plain chase, not the flank chase.
        bool Known(Vector3 matePos, float mateYaw)
        {
            var (brain, world) = Corner2(new Vector3(0f, 12f, 0f), CornerEnemy);
            world.Players.Add(Player(3, Team.SpaceMarines, matePos, mateYaw) with { FireHeld = true, Aiming = true });
            for (int k = 0; k < 60; k++)
            {
                world.Players[1] = world.Players[1] with { FireHeld = true, Aiming = true };
                Tick(brain, world, k);
                Assert.DoesNotContain("flank", brain.Note);
            }
            output.WriteLine($"teammate at {matePos}: known {brain.WideKnowsNow(2)}, note \"{brain.Note}\"");
            return brain.WideKnowsNow(2);
        }
        Assert.True(Known(new Vector3(34f, 34f, 0f), MathF.PI / 2f), "a teammate who sees and fires at him");
        // East-south-east of him behind the east arm's south wall, facing him: his flank point (about (14, 20)) is off the graph.
        Assert.False(Known(new Vector3(40f, 26f, 0f), MathF.Atan2(20f, 8f)), "a teammate firing at him through the wall");
    }

    [Fact]
    public void The_wide_approach_keeps_its_enemy_when_another_known_one_becomes_the_nearer()
    {
        // R6, review S3: two heard enemies; the plan goes for P2; P3 then becomes the chase's nearer enemy; the wide approach stays on P2 while he is known.
        var (brain, world) = CornerChase();
        world.Players.Add(Player(3, Team.Chaos, new Vector3(30f, 36f, 0f), MathF.PI / 2f) with { Aiming = true });
        int k = 0;
        for (; k < 45; k++) Tick(brain, world, k);
        Assert.Equal(2, brain.WideTargetNow);
        world.Players[1] = world.Players[1] with { Position = new Vector3(12f, 36f, 0f) };   // P3 now nearer the bot than P2
        // F6: past several plan intervals and a 4 s keep. Recheck 3, N1: the target is asserted on every tick (a switch to P3, with or without a plan, fails), and plans must exist.
        int planned = 0;
        for (; k < 200; k++)
        {
            Tick(brain, world, k);
            Assert.True(brain.WideTargetNow == 2, $"tick {k}: target {brain.WideTargetNow}");
            if (brain.WidePlanNow is not null) planned++;
        }
        output.WriteLine($"{planned} of {200 - 45} ticks on a plan for P2, {brain.WidePlanCallsNow} plan calls");
        Assert.True(planned >= 30, $"on a plan for P2 for {planned} ticks");
    }

    /// <summary>A Seize world on the corner: one point at the end of the east arm (38, 34), the bot a capper at (-2, 24), a heard enemy at (24, 34) between it and the point.</summary>
    [Fact]
    public void A_cappers_unseen_plan_keeps_the_gain_and_detour_rules()
    {
        var (graph, collision) = Corner.Value;
        var stand = new Vector3(38f, 34f, 0f);
        var world = new WideWorld(C) { Me = Player(1, Team.SpaceMarines, new Vector3(-2f, 24f, 0f)), Collision = collision, Layout = new SeizeGroundInfo(10f, 10f, 1, 1f, [new ControlPointInfo("A", stand, 3f, 3f)]) };
        world.Players.Add(Player(2, Team.Chaos, new Vector3(24f, 34f, 0f), MathF.PI / 2f) with { Aiming = true });
        world.Players.Add(Player(3, Team.SpaceMarines, new Vector3(34f, 34f, 0f), MathF.PI / 2f) with { FireHeld = true, Aiming = true });   // a teammate who sees and fires at him: known from the start
        var brain = Brain(world, "raider", []);
        brain.NavOverride = graph;
        BotWidePlan? last = null;
        int plans = 0;
        for (int k = 0; k < 300; k++)
        {
            var before = world.Me.Position;
            Tick(brain, world, k);
            if (brain.WidePlanNow is { } p && (last is not { } l || l.Peek != p.Peek))
            {
                plans++;
                float won = Flat(before, stand) - Flat(p.Peek, stand);
                Assert.True(won >= BotWideRules.CapperGain - 0.6f, $"gain {won:F1} m");
                Assert.True(Flat(before, p.Stage) + Flat(p.Stage, p.Peek) <= BotWideRules.CapperDetour * won + 1.5f, $"walk {Flat(before, p.Stage) + Flat(p.Stage, p.Peek):F1} m for {won:F1} m");
            }
            last = brain.WidePlanNow;
        }
        output.WriteLine($"{plans} capper plans, all within the rules; capper {brain.SeizeCapperNow}");
        Assert.True(brain.SeizeCapperNow, "the bot is a capper (recheck 2, F6: a support bot has no detour rule)");
        Assert.True(plans > 0, "the capper made a plan (the rules were exercised)");
    }

    // ---- recheck 3, N1 and N2: the round-3 reordering, F3b, F5 and the flank term's position ----

    [Fact]
    public void A_known_enemy_a_teammate_engages_gets_the_flank_chase_and_otherwise_the_wide_plan()
    {
        // Third round (ClassicBotBrain.Chase.cs): a teammate who faces him and gives a flank point on the graph keeps main's flank chase (no wide plan is made); a teammate whose flank
        // point is off the graph leaves the wide plan to run. The heard enemy of the corner chase, until the bot first sees him.
        (int FlankTicks, int PlanCalls, int PlanTicks) Chase(Vector3 mate, float mateYaw)
        {
            var (brain, world) = CornerChase();
            world.Players.Add(Player(3, Team.SpaceMarines, mate, mateYaw));
            var (_, collision) = Corner.Value;
            int flank = 0, planTicks = 0, k = 0;
            for (; k < 120 && !SeesOn(collision, world.Me.Position, CornerEnemy); k++)
            {
                Tick(brain, world, k);
                if (brain.Note.Contains("flank")) flank++;
                if (brain.WidePlanNow is not null) planTicks++;
            }
            output.WriteLine($"teammate at {mate}: {k} ticks out of sight, flank chase {flank} ticks, plan calls {brain.WidePlanCallsNow}, on a plan {planTicks} ticks");
            return (flank, brain.WidePlanCallsNow, planTicks);
        }
        // South of him behind the east arm's wall, facing north at him: flank point (5, 34), in the corridor.
        var busy = Chase(new Vector3(20f, 25f, 0f), 0f);
        Assert.True(busy.FlankTicks >= 20, $"the flank chase ran ({busy.FlankTicks} ticks)");
        Assert.Equal(0, busy.PlanCalls);
        Assert.Equal(0, busy.PlanTicks);
        // East of him in the arm, facing west at him: flank point (20, 19), off the graph.
        var open = Chase(new Vector3(34f, 34f, 0f), MathF.PI / 2f);
        Assert.Equal(0, open.FlankTicks);
        Assert.True(open.PlanCalls > 0 && open.PlanTicks >= 20, $"the wide plan ran ({open.PlanCalls} calls, {open.PlanTicks} ticks)");
    }

    [Fact]
    public void After_a_fight_with_another_enemy_the_wide_approach_goes_for_the_one_just_fought()
    {
        // Recheck 2, F3b: the plan goes for P2 (heard round the corner), who then falls silent (still known, from where he was heard); P3 comes into sight up the corridor and is fought;
        // he steps out of sight round the corner. The bot knows of P3 more recently than of P2, so after the brief hold its next plan goes for P3, not back to the sticky P2.
        var (brain, world) = CornerChase();
        var (_, collision) = Corner.Value;
        int k = 0;
        for (; k < 45 && brain.WideTargetNow != 2; k++) Tick(brain, world, k);
        Assert.Equal(2, brain.WideTargetNow);
        world.Players[0] = world.Players[0] with { Aiming = false };
        // P3 at the corridor's north end, far enough that the plan on him after the fight is not refused as too near (review S4).
        var p3 = new Vector3(0f, 37f, 0f);
        world.Players.Add(Player(3, Team.Chaos, p3, MathF.PI));
        int seen = 0;
        // A fight longer than FromPeekYoung (4 s): it began while the P2 plan moved the bot, and only a young such fight holds the next plan for AfterFight (3 s) instead of AfterFightBrief (1 s).
        for (int end = k + 150; k < end; k++) { Tick(brain, world, k); if (SeesOn(collision, world.Me.Position, world.Players[1].Position)) seen++; }
        Assert.True(seen >= 140, $"P3 in sight {seen} ticks");
        Assert.True(brain.WideKnowsNow(3), "P3 fought, so known");
        world.Players[1] = world.Players[1] with { Position = new Vector3(12f, 34f, 0f) };   // round the corner, silent
        int gone = k, switched = -1;
        for (; k < gone + 120; k++)
        {
            Tick(brain, world, k);
            if (brain.WideTargetNow == 3 && brain.WidePlanNow is not null) { switched = k; break; }
        }
        output.WriteLine($"P3 seen {seen} ticks at {p3}; out of sight at tick {gone}; plan on P3 at tick {switched} ({(switched - gone) * Dt:F1} s); target {brain.WideTargetNow}");
        Assert.True(switched >= 0, $"a plan on P3 (target {brain.WideTargetNow})");
        Assert.True((switched - gone) * Dt <= 2.0, "within 2 s (the 1 s brief hold and a plan)");
    }

    [Fact]
    public void A_capper_whose_unseen_enemy_comes_into_sight_drops_the_wide_plan_for_side_steps()
    {
        // Recheck 2, F5: on the Seize walk a wide plan toward a known enemy out of sight; when he comes into sight the side steps take over and the wide plan is dropped (it is never
        // kept under a side step).
        var (graph, collision) = Corner.Value;
        var stand = new Vector3(38f, 34f, 0f);
        var world = new WideWorld(C) { Me = Player(1, Team.SpaceMarines, new Vector3(-2f, 24f, 0f)), Collision = collision, Layout = new SeizeGroundInfo(10f, 10f, 1, 1f, [new ControlPointInfo("A", stand, 3f, 3f)]) };
        world.Players.Add(Player(2, Team.Chaos, new Vector3(24f, 34f, 0f), MathF.PI / 2f) with { Aiming = true });
        world.Players.Add(Player(3, Team.SpaceMarines, new Vector3(34f, 34f, 0f), MathF.PI / 2f) with { FireHeld = true, Aiming = true });
        var brain = Brain(world, "raider", []);
        brain.NavOverride = graph;
        int planTicks = 0, stepTicks = 0, firstStep = -1;
        for (int k = 0; k < 300; k++)
        {
            Tick(brain, world, k);
            if (brain.WideStepNow is not null)
            {
                stepTicks++;
                if (firstStep < 0) firstStep = k;
                Assert.True(brain.WidePlanNow is null, $"tick {k}: a wide plan kept under a side step");
            }
            else if (firstStep < 0 && brain.WidePlanNow is not null) planTicks++;
        }
        output.WriteLine($"on a wide plan {planTicks} ticks before the first side step (tick {firstStep}), side steps {brain.WideStepsNow}, stepping {stepTicks} ticks");
        Assert.True(planTicks > 0, "a wide plan before he came into sight");
        Assert.True(stepTicks > 0, "side steps once he was in sight");
    }

    /// <summary>A walled square room, 60 m a side (x and y -30..30), with nothing inside: open ground for the plan's rings, walls to hide what is outside.</summary>
    internal static readonly Lazy<(NavGraph Graph, CollisionWorld World)> Room = new(() =>
    {
        var level = new NavigationTests.Level().Floor(-30, -30, 30, 30).Wall(-30, -30, 30, -30).Wall(30, -30, 30, 30).Wall(-30, 30, 30, 30).Wall(-30, -30, -30, 30);
        var mesh = level.Mesh();
        var world = new CollisionWorld(mesh, mesh, null, []);
        return (NavGraph.Build(world.CharacterFor(Team.SpaceMarines), null, NavSettings.From(C)), world);
    });

    [Fact]
    public void The_plans_flank_term_reads_the_teammate_at_the_known_position_not_the_live_one()
    {
        // Recheck 3, N2: in the walled room the bot (0, -20) sees P2 at K (0, 5); he then goes, silent, to L (45, -10) outside the east wall (out of sight). A teammate at (20, -10) faces
        // either L (east), K (north-west, 25 m) or away (west). The wide plan after the brief hold is made against K: a teammate facing K engages him there and moves the peek point (the
        // flank term is live in this geometry); a teammate facing only L must change nothing, exactly as one facing away. With the live position (the defect) facing L engages him too.
        var known = new Vector3(0f, 5f, 0f);
        var live = new Vector3(45f, -10f, 0f);
        var mate = new Vector3(20f, -10f, 0f);
        static float YawTo(Vector3 from, Vector3 to) => MathF.Atan2(-(to.X - from.X), to.Y - from.Y);
        Vector3 FirstPeek(float mateYaw)
        {
            var (graph, collision) = Room.Value;
            var world = new WideWorld(C) { Me = Player(1, Team.SpaceMarines, new Vector3(0f, -20f, 0f)), Collision = collision };
            world.Players.Add(Player(2, Team.Chaos, known, MathF.PI));
            world.Players.Add(Player(3, Team.SpaceMarines, mate, mateYaw));
            var brain = Brain(world, "raider", []);
            brain.NavOverride = graph;
            int seen = 0;
            for (int k = 0; k < 240; k++)
            {
                if (k == 15) world.Players[0] = world.Players[0] with { Position = live };
                Tick(brain, world, k);
                if (k < 15 && SeesOn(collision, world.Me.Position, known)) seen++;
                if (k >= 15)
                {
                    Assert.False(SeesOn(collision, world.Me.Position, live), $"tick {k}: he is out of sight");
                    Assert.DoesNotContain("flank", brain.Note);
                    if (brain.WidePlanNow is { } p)
                    {
                        output.WriteLine($"teammate yaw {mateYaw:F2}: seen {seen} ticks, known at {brain.WideKnownPosNow(2)}, first plan at tick {k}: peek {p.Peek} ({MathF.Abs(BotBusyRules.Wrap(YawTo(known, p.Peek) - YawTo(known, mate))) * 180f / MathF.PI:F0} deg round K from the teammate)");
                        Assert.True(Flat(brain.WideKnownPosNow(2)!.Value, known) < 0.5f, "planned against the known position");
                        return p.Peek;
                    }
                }
            }
            Assert.Fail($"teammate yaw {mateYaw:F2}: no plan (seen {seen} ticks, note \"{brain.Note}\")");
            return default;
        }
        var away = FirstPeek(YawTo(mate, mate - (known - mate)));   // facing away from K (and from L by 37 degrees, outside the 25 degree cone)
        var facingKnown = FirstPeek(YawTo(mate, known));
        var facingLive = FirstPeek(YawTo(mate, live));
        Assert.Equal(away, facingLive);       // the defect (the live position) fails here: facing L counts as engaging him
        Assert.NotEqual(away, facingKnown);   // the term moves the pick in this geometry: the assertion above is not vacuous
    }
}

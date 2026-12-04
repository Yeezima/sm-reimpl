using System.Numerics;
using SmBots;
using SmContent;
using SmSim;
using Vector2 = System.Numerics.Vector2;

namespace SmNet.Tests;

/// <summary>
/// Bot tactics M1 isolation (test aids, ours): on a Classic map with collision and a graph, where the fireteam layer runs, <c>--bot-no-fireteams</c> gives the same input stream
/// as the strategy of before the overhaul (the old <see cref="ClassicBotStrategy"/>: a pass-through to the brain's <c>Classic*</c> methods); with the layer on two brains fed the
/// same inputs and sharing their background jobs give the same input every tick (what the client's <c>--bot-shadow</c> checks); and the layer does run there.
/// </summary>
public class BotFireteamIsolationTests
{
    static readonly SimConfig Config = new();
    static readonly MapContent Map = new("mp_fireteam_test", "", [], [], 0);
    static readonly Lazy<(NavGraph Graph, CollisionWorld World)> Yard = new(() =>
    {
        var level = new NavigationTests.Level().Floor(-40, -10, 40, 70).Wall(-3, 20, 3, 20).Wall(-3, 35, 3, 35).Wall(10, 45, 16, 45);
        var mesh = level.Mesh();
        var world = new CollisionWorld(mesh, mesh, null, []);
        return (NavGraph.Build(world.CharacterFor(Team.SpaceMarines), null, NavSettings.From(Config)), world);
    });
    /// <summary>M1 pass 3: the same yard without its walls (no cover cell anywhere).</summary>
    static readonly Lazy<(NavGraph Graph, CollisionWorld World)> OpenYard = new(() =>
    {
        var mesh = new NavigationTests.Level().Floor(-40, -10, 40, 70).Mesh();
        var world = new CollisionWorld(mesh, mesh, null, []);
        return (NavGraph.Build(world.CharacterFor(Team.SpaceMarines), null, NavSettings.From(Config)), world);
    });

    /// <summary>The Classic strategy as it was before the overhaul (every member the brain's own Classic method).</summary>
    sealed class TodayStrategy : IBotStrategy
    {
        public void Begin(ClassicBotBrain brain, PlayerState me) => brain.ClassicBegin(me);
        public PlayerInput? BeforeFight(ClassicBotBrain brain, PlayerState me, uint tick, double phase) => brain.ClassicBeforeFight(me, tick, phase);
        public void NoteFight(ClassicBotBrain brain, PlayerState me, PlayerState target) => brain.ClassicNoteFight();
        public PlayerInput? FightMove(ClassicBotBrain brain, PlayerState me, PlayerState target, uint tick, float horizontal) => brain.ClassicFightMove(me, target, tick, horizontal);
        public BotPost? Post(ClassicBotBrain brain, PlayerState me) => brain.ClassicPost(me);
        public Vector3? PostReturn(ClassicBotBrain brain, PlayerState me) => brain.ClassicPostReturn(me);
        public PlayerInput? Idle(ClassicBotBrain brain, PlayerState me, uint tick) => brain.ClassicIdle(me, tick);
    }

    internal sealed class YardWorld(BotWork work, bool open = false) : IBotWorldView
    {
        public readonly (NavGraph Graph, CollisionWorld World) Ground = open ? OpenYard.Value : Yard.Value;
        public PlayerState Me = Combat.Respawned(new PlayerState(1, new Vector3(14, 55, 0), Vector3.Zero, 0f, true), BotFireteamIsolationTests.Config) with { Team = Team.SpaceMarines };
        public List<PlayerState> OthersList = [];
        public double Now;
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => OthersList;
        public double ConnectedFor => Now;
        public SimConfig? Config => BotFireteamIsolationTests.Config;
        public CollisionWorld? Collision => Ground.World;
        public MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<ControlPointView> Points => [];
        public SeizeGroundInfo? SeizeLayout => null;
        public bool SeizeGround => false;
        public string MapName => Map.Name;
        public TimeSpan CurrentInterpolationDelay => TimeSpan.Zero;
        public IEnumerable<ProjectileView> NewestProjectiles() => [];
        public IReadOnlyList<ProjectileView> Projectiles() => [];
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public float GrenadesOutFor => 0f;
        public int OwnShotsFired => 0;
        public ContentExtras MatchExtras => ContentExtras.None;
        public StimSpec? StimOf(PlayerState s) => null;
        public BotWork Work { get; } = work;
    }

    static PlayerState Player(int id, Team team, Vector3 at) => Combat.Respawned(new PlayerState(id, at, Vector3.Zero, 0f, true), Config) with { Team = team };

    internal static ClassicBotBrain Brain(YardWorld world, string[] args, IBotStrategy? strategy = null)
    {
        var brain = new ClassicBotBrain(world, new BotArgs(args), new ClassicBotOptions { SyncPlans = true, WorkLane = "bot" }, BotLog.None, IBotHooks.None, strategy);
        var (graph, collision) = world.Ground;
        Assert.True(brain.UseGraph(Map, collision, graph, Team.SpaceMarines, ""));
        return brain;
    }

    /// <summary>
    /// The scripted scene at <paramref name="tick"/>: an enemy walking a slow loop 25 to 60 m south of the bot, a teammate standing beside it (<paramref name="buddyMoves"/>:
    /// walking 3 m/s back and forth beside it), the bot walking its own input.
    /// </summary>
    internal static void Scene(YardWorld w, uint tick, PlayerInput? last, bool buddyMoves = false)
    {
        w.Now = tick / 30.0;
        var enemyAt = new Vector3(12f * MathF.Sin(tick * 0.01f), 8f + 6f * MathF.Cos(tick * 0.007f), 0f);
        w.OthersList.Clear();
        w.OthersList.Add(Player(2, Team.Chaos, enemyAt));
        if (!buddyMoves) w.OthersList.Add(Player(3, Team.SpaceMarines, new Vector3(22, 55, 0)));
        else
        {
            uint leg = tick % 120;   // 4 s each way at 3 m/s
            float x = leg < 60 ? 18f + leg * 0.1f : 24f - (leg - 60) * 0.1f;
            w.OthersList.Add(Player(3, Team.SpaceMarines, new Vector3(x, 58, 0)) with { Velocity = new Vector3(leg < 60 ? 3f : -3f, 0f, 0f) });
        }
        if (last is { } input)   // the bot moves by its own input (a crude kinematic, the same for every brain fed the same input)
        {
            var forward = new Vector2(-MathF.Sin(input.Yaw), MathF.Cos(input.Yaw));
            var right = new Vector2(forward.Y, -forward.X);
            var move = (right * input.MoveX + forward * input.MoveY) * (5f / 30f);
            var p = w.Me.Position + new Vector3(move.X, move.Y, 0f);
            p = new Vector3(Math.Clamp(p.X, -38f, 38f), Math.Clamp(p.Y, -8f, 68f), 0f);
            w.Me = w.Me with { Position = p, Velocity = new Vector3(move.X * 30f, move.Y * 30f, 0f) };
        }
    }

    [Fact]
    public void With_bot_no_fireteams_the_input_stream_is_the_old_strategys_on_a_scene_where_the_layer_runs()
    {
        var work = new BotWork();
        var a = new YardWorld(work); var b = new YardWorld(work);
        var off = Brain(a, ["--bot-no-fireteams"]);                 // the Classic strategy with the switch
        var today = Brain(b, [], new TodayStrategy());              // the strategy of before the overhaul
        PlayerInput? last = null;
        for (uint tick = 1; tick <= 900; tick++)
        {
            Scene(a, tick, last, buddyMoves: true); Scene(b, tick, last, buddyMoves: true);   // M1 pass 3: a moving buddy holds no strafe under the switch either
            b.Me = a.Me;
            b.Yaw = a.Yaw; b.Pitch = a.Pitch;
            work.Poll();
            var ia = off.Hold(off.Step(tick));
            var ib = today.Hold(today.Step(tick));
            Assert.Equal(ib, ia);
            Assert.Equal(today.Note, off.Note);
            Assert.False(ClassicBotStrategy.Instance.HoldStill(off, a.Me));   // M1 fix pass: the switch never holds the strafe
            last = ia;
        }
    }

    [Fact]
    public void With_the_layer_on_two_brains_on_the_same_inputs_give_the_same_input_every_tick_and_the_layer_runs()
    {
        var work = new BotWork();
        var a = new YardWorld(work); var b = new YardWorld(work);
        var live = Brain(a, []); var shadow = Brain(b, []);
        PlayerInput? last = null;
        bool fireteam = false;
        for (uint tick = 1; tick <= 1500; tick++)
        {
            Scene(a, tick, last); Scene(b, tick, last);
            b.Me = a.Me;
            b.Yaw = a.Yaw; b.Pitch = a.Pitch;
            work.Poll();
            var ia = live.Hold(live.Step(tick));
            var ib = shadow.Hold(shadow.Step(tick));
            Assert.Equal(ia, ib);
            Assert.Equal(live.Note, shadow.Note);
            fireteam |= live.Note.StartsWith("fireteam", StringComparison.Ordinal);
            Assert.Equal(ClassicBotStrategy.Instance.HoldStill(live, a.Me), ClassicBotStrategy.Instance.HoldStill(shadow, b.Me));
            last = ia;
            if (tick % 30 == 0) Thread.Sleep(5);   // give the pool's cover map and searches time to land (they are handed on at a poll, the same one for both)
            if (!fireteam && tick < 600) Thread.Sleep(10);   // M1 pass 4: a loaded test host (the filtered run) got there late
        }
        Assert.True(fireteam, "the fireteam layer drove the bot at some tick");
    }

    [Fact]
    public void Without_a_cover_cell_the_bot_holds_about_three_seconds_strafing_a_and_d_round_its_spot_then_fights()
    {
        var work = new BotWork();
        var a = new YardWorld(work, open: true); var b = new YardWorld(work, open: true);
        var live = Brain(a, []); var shadow = Brain(b, []);
        PlayerInput? last = null;
        int holding = 0, run = 0, longest = 0, left = 0, right = 0, after = 0;
        for (uint tick = 1; tick <= 1500; tick++)
        {
            Scene(a, tick, last); Scene(b, tick, last);
            b.Me = a.Me;
            b.Yaw = a.Yaw; b.Pitch = a.Pitch;
            work.Poll();
            var ia = live.Hold(live.Step(tick));
            var ib = shadow.Hold(shadow.Step(tick));
            Assert.Equal(ia, ib);
            Assert.Equal(live.FireteamGoalText, shadow.FireteamGoalText);
            if (live.FireteamGoalText == "Hold")
            {
                holding++; run++; longest = Math.Max(longest, run);
                var spot = live.FireteamSpot;
                Assert.True(new Vector2(a.Me.Position.X - spot.X, a.Me.Position.Y - spot.Y).Length() <= 2.6f, $"tick {tick}: {a.Me.Position} strayed from the hold at {spot}");
                if (ia.MoveX < -0.5f) left++;
                if (ia.MoveX > 0.5f) right++;
            }
            else run = 0;
            if (live.FireteamGoalText == "HoldDone")
            {
                after++;
                Assert.Null(ClassicBotStrategy.Instance.Post(live, a.Me));          // the layer stands aside: the normal fight
                Assert.Null(ClassicBotStrategy.Instance.PostReturn(live, a.Me));
            }
            last = ia;
            if (tick % 30 == 0) Thread.Sleep(5);
            if (live.FireteamGoalText == "None" && tick < 600) Thread.Sleep(10);   // a loaded test host: let the pool's cover map land before the scene runs on
        }
        Assert.True(holding >= 60, $"the bot held in place ({holding} ticks)");
        Assert.True(longest <= (ClassicBotBrain.FtHoldTime + 0.2) * 30, $"a hold lasted {longest} ticks (about {ClassicBotBrain.FtHoldTime} s wanted)");
        Assert.True(left > 5 && right > 5, $"the hold strafes both ways (A {left} ticks, D {right} ticks)");
        Assert.True(after > 300, $"the bot fought on after the hold ({after} ticks)");
        Assert.True(live.FireteamHoldEnds >= 1);
    }

    [Fact]
    public void The_holds_strafe_stays_inside_the_holds_arrival_so_an_idle_bot_does_not_flip_between_walking_back_and_strafing()
    {
        // M1 pass 5 (pass 4's nav stuck 65 vs 2: 51 at "fireteam hold", 1.3 to 2.3 m from the spot): the swing's farthest point (its turn-back across the line, the W/S
        // nudge's slack along it, one tick of overshoot at 5 m/s) must lie inside the distance at which the idle bot counts as at its hold.
        float farthest = MathF.Sqrt(ClassicBotBrain.FtHoldSwing * ClassicBotBrain.FtHoldSwing + ClassicBotBrain.FtHoldLine * ClassicBotBrain.FtHoldLine) + 5f / 30f;
        Assert.True(ClassicBotBrain.FtHoldArrive >= farthest + 0.25f, $"hold arrival {ClassicBotBrain.FtHoldArrive} m vs strafe reach {farthest:F2} m");
        Assert.Equal(ClassicBotBrain.FtFireStray, ClassicBotBrain.FtHoldArrive);   // the same limit as the fight's step-back (FireteamPostReturn)
    }

    [Fact]
    public void The_hold_strafes_a_and_d_even_while_the_buddy_moves_and_that_strafe_is_not_counted_as_moving()
    {
        var work = new BotWork();
        var a = new YardWorld(work, open: true); var b = new YardWorld(work, open: true);
        var live = Brain(a, []); var shadow = Brain(b, []);
        PlayerInput? last = null;
        int swings = 0;
        double bothInHold = 0, rawInHold = 0;
        for (uint tick = 1; tick <= 900; tick++)
        {
            Scene(a, tick, last, buddyMoves: true); Scene(b, tick, last, buddyMoves: true);
            b.Me = a.Me;
            b.Yaw = a.Yaw; b.Pitch = a.Pitch;
            work.Poll();
            double both0 = live.FireteamBothBuddy, raw0 = live.FireteamBothBuddyRaw;
            bool held = live.FireteamGoalText == "Hold";
            var ia = live.Hold(live.Step(tick));
            var ib = shadow.Hold(shadow.Step(tick));
            Assert.Equal(ia, ib);
            if (held && live.FireteamGoalText == "Hold")
            {
                bothInHold += live.FireteamBothBuddy - both0;
                rawInHold += live.FireteamBothBuddyRaw - raw0;
                if (live.FireteamBuddyMoving && MathF.Abs(ia.MoveX) > 0.5f) swings++;
            }
            last = ia;
            if (tick % 30 == 0) Thread.Sleep(5);
            if (live.FireteamGoalText == "None" && tick < 450) Thread.Sleep(10);   // a loaded test host: let the pool's cover map land before the scene runs on
        }
        Assert.True(swings > 5, $"the hold strafed while the buddy moved ({swings} ticks)");
        Assert.True(rawInHold > 0, $"the strict definition counted the hold's strafe ({rawInHold:F1} s)");
        Assert.Equal(0.0, bothInHold);   // the gate's definition: a strafe within 2 m of the hold spot is not moving
    }

    [Fact]
    public void A_bot_does_not_strafe_while_its_buddy_moves()
    {
        var work = new BotWork();
        var a = new YardWorld(work); var b = new YardWorld(work);
        var live = Brain(a, []); var shadow = Brain(b, []);
        PlayerInput? last = null;
        int moving = 0;
        for (uint tick = 1; tick <= 1200; tick++)
        {
            Scene(a, tick, last, buddyMoves: true); Scene(b, tick, last, buddyMoves: true);
            b.Me = a.Me;
            b.Yaw = a.Yaw; b.Pitch = a.Pitch;
            work.Poll();
            var ia = live.Hold(live.Step(tick));
            var ib = shadow.Hold(shadow.Step(tick));
            Assert.Equal(ia, ib);
            Assert.Equal(live.FireteamBuddyMoving, shadow.FireteamBuddyMoving);
            if (live.FireteamBuddyMoving)
            {
                moving++;
                Assert.True(ClassicBotStrategy.Instance.HoldStill(live, a.Me), $"tick {tick}: the buddy moves, so no strafe");
                if (live.FireteamGoalText != "Hold")   // M1 pass 4: only the no-cover hold strafes (A/D within its radius) while the buddy moves
                    Assert.Equal(0f, ClassicBotStrategy.Instance.FightStrafe(live, a.Me, 1f, out _));
            }
            last = ia;
            if (tick % 30 == 0) Thread.Sleep(5);
        }
        Assert.True(moving > 100, $"the buddy counted as moving ({moving} ticks)");
    }
}

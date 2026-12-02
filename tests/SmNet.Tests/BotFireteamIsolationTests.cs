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

    internal sealed class YardWorld(BotWork work) : IBotWorldView
    {
        public PlayerState Me = Combat.Respawned(new PlayerState(1, new Vector3(14, 55, 0), Vector3.Zero, 0f, true), BotFireteamIsolationTests.Config) with { Team = Team.SpaceMarines };
        public List<PlayerState> OthersList = [];
        public double Now;
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => OthersList;
        public double ConnectedFor => Now;
        public SimConfig? Config => BotFireteamIsolationTests.Config;
        public CollisionWorld? Collision => Yard.Value.World;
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
        var (graph, collision) = Yard.Value;
        Assert.True(brain.UseGraph(Map, collision, graph, Team.SpaceMarines, ""));
        return brain;
    }

    /// <summary>The scripted scene at <paramref name="tick"/>: an enemy walking a slow loop 25 to 60 m south of the bot, a teammate standing beside it, the bot walking its own input.</summary>
    internal static void Scene(YardWorld w, uint tick, PlayerInput? last)
    {
        w.Now = tick / 30.0;
        var enemyAt = new Vector3(12f * MathF.Sin(tick * 0.01f), 8f + 6f * MathF.Cos(tick * 0.007f), 0f);
        w.OthersList.Clear();
        w.OthersList.Add(Player(2, Team.Chaos, enemyAt));
        w.OthersList.Add(Player(3, Team.SpaceMarines, new Vector3(22, 55, 0)));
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
            Scene(a, tick, last); Scene(b, tick, last);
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
        }
        Assert.True(fireteam, "the fireteam layer drove the bot at some tick");
    }
}

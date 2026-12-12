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

    /// <summary>One tick: the brain's input through its hold, the bot stepped by the simulation (with the world's collision), the others kept alive and unhurt.</summary>
    static PlayerInput Tick(ClassicBotBrain brain, WideWorld world, int k)
    {
        world.ConnectedFor = k * Dt;
        for (int i = 0; i < world.Players.Count; i++) world.Players[i] = world.Players[i] with { Health = 100f, Shield = 100f, Alive = true };
        var sent = brain.Hold(brain.Step((uint)k));
        world.Me = Combat.StepPlayer(world.Me, sent, C, out _, world.Collision) with { Health = 100f, Shield = 100f, Alive = true };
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
    /// An L corridor (8 m wide): north from y -10 to 38 along x -4..4, then east along y 30..38 to x 40; the inner corner at (4, 30). The bot starts at (0, 5); the enemy stands in the east
    /// arm at (20, 34) facing the corner. The bot cannot see it until it rounds the corner.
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

    internal static (ClassicBotBrain, WideWorld) CornerChase(params string[] args)
    {
        var (graph, collision) = Corner.Value;
        var world = new WideWorld(C) { Me = Player(1, Team.SpaceMarines, new Vector3(0f, 5f, 0f)), Collision = collision };
        world.Players.Add(Player(2, Team.Chaos, CornerEnemy, MathF.PI / 2f));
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

    /// <summary>The input-sequence hashes of the three scenarios on main 38ced11f3 (recorded there before any product edit of this batch).</summary>
    const string MainTeamFight = "cbc991fe43f472fa", MainSeizeApproach = "aa7064ffd96c3f4a", MainCornerChase = "5a4de02d8a43fe1e";

    [Fact]
    public void The_scenarios_send_what_main_sent()
    {
        Assert.Equal(MainTeamFight, Run(TeamFight(), 600, MoveTeamFightEnemy));
        Assert.Equal(MainSeizeApproach, Run(SeizeApproach(), 600));
        Assert.Equal(MainCornerChase, Run(CornerChase(), 450));
    }
}

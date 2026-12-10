using System.Numerics;
using SmBots;
using SmNet;
using SmSim;
using Xunit.Abstractions;
using Vector2 = System.Numerics.Vector2;
using static SmNet.Tests.BotMeleeComboTests;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests;

/// <summary>
/// Classic bots always busy, round 3 (bot-busy-1210): the 1 s kept facing leaves a tick that aims by another path alone (review B1), the angle input with no spot and no retry due (the round-2
/// crash, 25cb1d641), the re-face at round 1's speed with the trigger held while the lead is clamped (review F2), the smoothed turn toward a newly seen enemy (owner card "Smooth the turn"),
/// the flank on an enemy busy with a teammate with the remembered given-up spots and the spread on approach steps (review F1), and the target's opponent. Synthetic worlds only.
/// </summary>
public class BotFightRound3Tests(ITestOutputHelper output)
{
    const float Deg = MathF.PI / 180f;

    static float Around(Vector3 enemy, Vector3 p) => MathF.Atan2(-(p.X - enemy.X), p.Y - enemy.Y);
    static float SepDeg(Vector3 enemy, Vector3 a, Vector3 b) => MathF.Abs(BotBusyRules.Wrap(Around(enemy, a) - Around(enemy, b))) / Deg;
    static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Y), new(b.X, b.Y));
    static Vector3? OpenFloor(Vector3 p) => p;

    static (ClassicBotBrain Brain, DuelWorld World, SimConfig C) Duel(float enemyX, float enemyY, params string[] args)
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var world = DuelWorld.Make(c, Tactical, 14f);
        world.Me = world.Me with { Grenades = 0 };
        world.Enemy = world.Enemy with { Position = new Vector3(enemyX, enemyY, 0f) };
        var brain = new ClassicBotBrain(world, new BotArgs(["--bot-accuracy", "1", .. args]), new ClassicBotOptions(), BotLog.None) { BusyOverride = true };
        return (brain, world, c);
    }

    static float BearingTo(DuelWorld w) => MathF.Atan2(-(w.Enemy.Position.X - w.Me.Position.X), w.Enemy.Position.Y - w.Me.Position.Y);

    // ---- review B1: the kept facing and the other aiming paths ----

    [Fact]
    public void The_kept_facing_leaves_a_tick_that_aims_and_fires_by_another_path_alone()
    {
        var (brain, world, c) = Duel(0f, 14f);
        int k = 0;
        for (; k < 60; k++) { world.Enemy = world.Enemy with { Health = 100f, Shield = 100f }; Tick(brain, world, c, k); }
        world.Enemy = world.Enemy with { Alive = false, Health = 0f };   // the main fight ends; the keep is armed for 1 s
        Tick(brain, world, c, k++);
        float face = brain.FightFaceNow;
        float elsewhere = BotBusyRules.Wrap(face + 0.6f);   // a retreat (or a Seize walk) aiming and firing at another bearing
        var firing = brain.BotFightFaceKeep(new PlayerInput((uint)k, 0f, 1f, elsewhere, InputButtons.Fire, 0f));
        Assert.Equal(elsewhere, firing.Yaw);
        var aiming = brain.BotFightFaceKeep(new PlayerInput((uint)k, 0f, 1f, elsewhere, InputButtons.Aim, 0f));
        Assert.Equal(elsewhere, aiming.Yaw);
        // A plain walk is still kept on the held facing (round 2's keep).
        var walking = brain.BotFightFaceKeep(new PlayerInput((uint)k, 0f, 1f, elsewhere, InputButtons.None, 0f));
        Assert.Equal(face, walking.Yaw, 5);
    }

    [Fact]
    public void The_kept_facing_keeps_a_forward_sprint_and_lets_a_sideways_run_face_its_way_after_a_moment()
    {
        var (brain, world, c) = Duel(0f, 14f);
        int k = 0;
        for (; k < 60; k++) { world.Enemy = world.Enemy with { Health = 100f, Shield = 100f }; Tick(brain, world, c, k); }
        world.Enemy = world.Enemy with { Alive = false, Health = 0f };
        Tick(brain, world, c, k++);
        float face = brain.FightFaceNow;
        var ahead = brain.BotFightFaceKeep(new PlayerInput((uint)k, 0f, 1f, BotBusyRules.Wrap(face + 20f * Deg), InputButtons.Sprint, 0f));
        Assert.Equal(face, ahead.Yaw, 5);
        Assert.True((ahead.Buttons & InputButtons.Sprint) != 0, "a run within 45 degrees of the facing keeps its sprint");
        var side = brain.BotFightFaceKeep(new PlayerInput((uint)k, 0f, 1f, BotBusyRules.Wrap(face + 100f * Deg), InputButtons.Sprint, 0f));
        Assert.Equal(face, side.Yaw, 5);   // within 0.4 s: still kept (a sight flicker), without the sprint
        Assert.True((side.Buttons & InputButtons.Sprint) == 0);
        for (int n = 0; n < 15; n++) Tick(brain, world, c, k++);   // 0.5 s later
        float run = BotBusyRules.Wrap(face + 100f * Deg);
        var later = brain.BotFightFaceKeep(new PlayerInput((uint)k, 0f, 1f, run, InputButtons.Sprint, 0f));
        Assert.Equal(run, later.Yaw);
        // --bot-old-sprint: round 2's keep (no sprint).
        var (old, ow, oc) = Duel(0f, 14f, "--bot-old-sprint");
        int j = 0;
        for (; j < 60; j++) { ow.Enemy = ow.Enemy with { Health = 100f, Shield = 100f }; Tick(old, ow, oc, j); }
        ow.Enemy = ow.Enemy with { Alive = false, Health = 0f };
        Tick(old, ow, oc, j++);
        var oldAhead = old.BotFightFaceKeep(new PlayerInput((uint)j, 0f, 1f, BotBusyRules.Wrap(old.FightFaceNow + 20f * Deg), InputButtons.Sprint, 0f));
        Assert.True((oldAhead.Buttons & InputButtons.Sprint) == 0);
    }

    [Fact]
    public void When_the_kept_facing_ends_the_view_turns_to_the_walk_at_the_acquire_rate_and_the_switch_snaps()
    {
        static (float Biggest, int Ticks) Run(params string[] args)
        {
            var (brain, world, c) = Duel(0f, 14f, args);
            int k = 0;
            for (; k < 60; k++) { world.Enemy = world.Enemy with { Health = 100f, Shield = 100f }; Tick(brain, world, c, k); }
            world.Enemy = world.Enemy with { Alive = false, Health = 0f };
            float last = brain.FightFaceNow, biggest = 0f;
            for (; k < 60 + 60; k++)   // the keep (1 s) and the walk after it (the idle circle's stand at 8 s turns the busy strafe's own facing: not this rule)
            {
                var sent = Tick(brain, world, c, k);
                biggest = MathF.Max(biggest, MathF.Abs(BotBusyRules.Wrap(sent.Yaw - last)));
                last = sent.Yaw;
            }
            return (biggest, k);
        }
        var smooth = Run();
        var snap = Run("--bot-old-acquire");
        output.WriteLine($"largest one-tick view turn over the 2 s after sight was lost: {smooth.Biggest / Deg:F1} deg; --bot-old-acquire {snap.Biggest / Deg:F1} deg");
        Assert.True(smooth.Biggest <= BotAngleRules.AcquireRate[0] * Deg * Dt + 1e-3f, "no snap out of the keep");
        Assert.True(snap.Biggest > 30f * Deg, "--bot-old-acquire: the walk's view comes back in one tick");
    }

    // ---- review F2: the re-face ----

    [Fact]
    public void The_re_face_is_at_once_without_a_rate_and_a_slow_one_reports_the_clamped_lead()
    {
        var f = new BotFightFacing();
        f.Step(0, Dt, 0f);
        var (face, lead, clamped) = f.Step(Dt, Dt, 1.2f);   // the target jumped 69 degrees: beyond 10 m the facing goes there at once
        Assert.Equal(1.2f, face, 5);
        Assert.Equal(0f, lead, 5);
        Assert.False(clamped);
        var g = new BotFightFacing();
        g.Step(0, Dt, 0f);
        var slow = g.Step(Dt, Dt, 1.2f, 160f * Deg);   // inside 10 m at the step-1 cap: one tick turns 5.3 degrees, the shot cannot reach
        Assert.Equal(160f * Deg * Dt, slow.Face, 4);
        Assert.True(slow.Clamped);
        Assert.Equal(BotAngleRules.ShotLead * Deg, slow.Lead, 4);
    }

    // ---- the turn toward a newly seen enemy ----

    [Fact]
    public void A_new_target_is_turned_to_at_the_acquire_rate_and_one_within_the_hold_cone_is_not()
    {
        var t = new BotAcquireTurn();
        float rate = 300f * Deg;
        float view = t.Step(Dt, 2, 1.5f, 0f, rate);
        Assert.True(t.Active);
        Assert.Equal(rate * Dt, view, 4);
        int ticks = 1;
        while (t.Active && ticks < 100) { view = t.Step(Dt, 2, 1.5f, view, rate); ticks++; }
        Assert.Equal(1.5f, view, 5);
        output.WriteLine($"86 degrees at 300 deg/s: {ticks} ticks ({ticks * Dt:F2} s)");
        Assert.InRange(ticks, 9, 11);
        // The same target next tick: no new turn. Another target: a new turn. A new target within the hold cone: none.
        Assert.Equal(1.7f, t.Step(Dt, 2, 1.7f, 1.5f, rate), 5);
        Assert.False(t.Active);
        t.Step(Dt, 3, -0.5f, 1.7f, rate);
        Assert.True(t.Active);
        t.NoFight();
        Assert.Equal(0.1f, t.Step(Dt, 4, 0.1f, 0.0f, rate), 5);
        Assert.False(t.Active);
    }

    /// <summary>A ranged fight against an enemy 14 m off to the side of the view: the sent views and buttons of the first ticks, and the bearing.</summary>
    static (List<PlayerInput> Sent, float Bearing) Acquire(params string[] args)
    {
        var (brain, world, c) = Duel(14f, 0.5f, args);   // bearing about -88 degrees from the view at 0
        var sent = new List<PlayerInput>();
        for (int k = 0; k < 30; k++) { world.Enemy = world.Enemy with { Health = 100f, Shield = 100f }; sent.Add(Tick(brain, world, c, k)); }
        return (sent, BearingTo(world));
    }

    [Fact]
    public void A_newly_seen_enemy_is_swung_to_over_a_short_moment_without_firing_until_the_aim_is_on_and_the_switch_snaps()
    {
        var (sent, bearing) = Acquire();
        float most = BotAngleRules.AcquireRate[0] * Deg * Dt + 1e-4f;
        float last = 0f; int onAt = -1;
        for (int k = 0; k < sent.Count; k++)
        {
            var s = sent[k];
            float step = MathF.Abs(BotBusyRules.Wrap(s.Yaw - last));
            Assert.True(step <= most, $"tick {k}: turned {step / Deg / Dt:F0} deg/s");
            float off = MathF.Abs(BotBusyRules.Wrap(bearing - s.Yaw)) / Deg;
            if (off > BotAngleRules.ShotLead + 0.5f) Assert.True((s.Buttons & InputButtons.Fire) == 0, $"tick {k}: fired {off:F0} degrees off the target");
            if (onAt < 0 && off <= BotAngleRules.HoldCone + 0.5f) onAt = k;   // the held facing: on once within its hold cone (the shot's lead does the rest)
            last = s.Yaw;
        }
        output.WriteLine($"on the target after {onAt} ticks ({onAt * Dt:F2} s)");
        Assert.InRange(onAt, 6, 11);   // about 78 degrees to the hold cone at 300 deg/s: 0.26 s
        Assert.Contains(sent, s => (s.Buttons & InputButtons.Fire) != 0);
        var (old, oldBearing) = Acquire("--bot-old-acquire");
        float snap = 0f, prev = 0f;
        foreach (var s in old) { snap = MathF.Max(snap, MathF.Abs(BotBusyRules.Wrap(s.Yaw - prev))); prev = s.Yaw; }
        output.WriteLine($"--bot-old-acquire: largest one-tick turn {snap / Deg:F0} deg (bearing {oldBearing / Deg:F0} deg)");
        Assert.True(snap > 60f * Deg, "--bot-old-acquire snaps to the target in one tick");
    }

    // ---- the angle input (the round-2 crash) ----

    static NavGraph Floor(float half) =>
        NavGraph.Build(new NavigationTests.Level().Floor(-half, -half, half, half).Mesh(), null, NavSettings.From(CancelGateTests.Plays(Faithful, CancelData.Shipped)));

    [Fact]
    public void An_angle_fight_with_no_spot_and_no_retry_due_falls_back_every_tick_and_a_spot_is_walked_to_on_open_ground()
    {
        // A floor only round the bot: every spot at the ideal range is off the graph, so the pick finds none and the retry waits (round 2 read the missing spot here and threw every tick).
        var (brain, world, c) = Duel(0f, 30f);
        brain.ProfileOverride = BotProfiles.For(null, "tactical");
        brain.NavOverride = Floor(5f);
        for (int k = 0; k < 90; k++)
        {
            world.Enemy = world.Enemy with { Health = 100f, Shield = 100f };
            var sent = Tick(brain, world, c, k);
            Assert.Null(brain.AngleSpotNow);
            Assert.True(MathF.Abs(sent.MoveX) + MathF.Abs(sent.MoveY) > 0f || (sent.Buttons & InputButtons.Fire) != 0, $"tick {k}: neither moves nor fires");
        }
        // Open ground: a spot is picked and walked to.
        var (open, ow, oc) = Duel(0f, 30f);
        open.ProfileOverride = BotProfiles.For(null, "tactical");
        open.NavOverride = Floor(80f);
        bool picked = false;
        for (int k = 0; k < 90; k++) { ow.Enemy = ow.Enemy with { Health = 100f, Shield = 100f }; Tick(open, ow, oc, k); picked |= open.AngleSpotNow is not null; }
        Assert.True(picked, "a spot on open ground");
    }

    // ---- review F1: the flank ----

    [Fact]
    public void An_enemy_busy_with_a_teammate_is_flanked_from_the_side_of_their_line()
    {
        var enemy = Vector3.Zero;
        var opponent = new Vector3(20f, 0f, 0f);
        float enemyYaw = -MathF.PI / 2f;   // facing +x, at the opponent
        var me = new Vector3(14f, 8f, 0f);  // near the opponent's side: about 30 degrees round from it
        Assert.True(SepDeg(enemy, me, opponent) < 40f);
        var spot = BotFightAngle.Pick(me, enemy, enemyYaw, 15f, [opponent], 0, OpenFloor, _ => true, null, opponent)!.Value;
        float sep = SepDeg(enemy, spot.Spot, opponent);
        output.WriteLine($"flank spot {spot.Spot}: {sep:F0} deg round from the opponent, {Flat(spot.Spot, enemy):F1} m from the enemy, walk {Flat(spot.Spot, me):F1} m");
        Assert.True(sep >= BotAngleRules.FlankWant, "a flank");
        Assert.True(spot.Spot.Y > 0f, "on the bot's own side of the opponent's line");
        Assert.InRange(Flat(spot.Spot, enemy), 15f * (1 - BotAngleRules.RangeFit), 15f * (1 + BotAngleRules.RangeFit));
        Assert.True(Flat(spot.Spot, me) <= BotAngleRules.FlankWalk);
        // Already flanking at a fitting range: the bot's own spot.
        var flanker = new Vector3(0f, 15f, 0f);
        var stay = BotFightAngle.Pick(flanker, enemy, enemyYaw, 15f, [opponent], 0, OpenFloor, _ => true, null, opponent)!.Value;
        Assert.True(Flat(stay.Spot, flanker) < 0.01f, $"stays: {stay.Spot}");
        // A spot given up is not picked again.
        var again = BotFightAngle.Pick(me, enemy, enemyYaw, 15f, [opponent], 0, OpenFloor, _ => true, null, opponent, p => Flat(p, spot.Spot) < BotAngleRules.GiveUpRadius)!.Value;
        Assert.True(Flat(again.Spot, spot.Spot) >= BotAngleRules.GiveUpRadius);
        Assert.True(SepDeg(enemy, again.Spot, opponent) >= BotAngleRules.FlankWant * 0.8f);
        // An area to stay in (a Seize defender) bounds the spot; none inside it that flanks: the plain pick, inside too.
        var inArea = BotFightAngle.Pick(me, enemy, enemyYaw, 15f, [opponent], 0, OpenFloor, _ => true, null, opponent, p => Flat(p, me) > 4f);
        Assert.True(inArea is null || Flat(inArea.Value.Spot, me) <= 4f);
    }

    [Fact]
    public void Far_from_an_enemy_busy_with_a_teammate_the_steps_go_toward_its_flank_and_steps_spread_from_teammates()
    {
        var enemy = Vector3.Zero;
        var opponent = new Vector3(0f, -20f, 0f);
        float enemyYaw = MathF.PI;   // facing -y, at the opponent
        var me = new Vector3(10f, -50f, 0f);   // far, near the opponent's line
        var flankPoint = new Vector3(15f, 0f, 0f);   // the ideal range a right angle round from the opponent, on the bot's side
        var step = BotFightAngle.Pick(me, enemy, enemyYaw, 15f, [opponent], 0, OpenFloor, _ => true, null, opponent)!.Value;
        var plain = BotFightAngle.Pick(me, enemy, enemyYaw, 15f, [opponent], 0, OpenFloor, _ => true)!.Value;
        output.WriteLine($"flank step {step.Spot} ({SepDeg(enemy, step.Spot, opponent):F0} deg from the opponent, {Flat(step.Spot, flankPoint):F1} m to the flank point); " +
                         $"plain step {plain.Spot} ({SepDeg(enemy, plain.Spot, opponent):F0} deg, {Flat(plain.Spot, flankPoint):F1} m)");
        Assert.True(Flat(me, flankPoint) - Flat(step.Spot, flankPoint) >= 8f, "the step heads for the flank point");
        Assert.True(Flat(step.Spot, flankPoint) <= Flat(plain.Spot, flankPoint) + 0.5f);
        Assert.True(SepDeg(enemy, step.Spot, opponent) > SepDeg(enemy, me, opponent), "and opens the angle from the opponent");
        Assert.True(Flat(step.Spot, enemy) < Flat(me, enemy), "and closes in");
        // A teammate already on the plain step's line round the enemy: with the spread on steps the bot takes another line.
        var mate = enemy + Vector3.Normalize(plain.Spot - enemy) * 30f;
        var spread = BotFightAngle.Pick(me, enemy, MathF.PI, 15f, [mate], 0, OpenFloor, _ => true, spreadSteps: true)!.Value;
        var crowd = BotFightAngle.Pick(me, enemy, MathF.PI, 15f, [mate], 0, OpenFloor, _ => true)!.Value;
        Assert.True(SepDeg(enemy, spread.Spot, mate) >= SepDeg(enemy, crowd.Spot, mate), $"spread {SepDeg(enemy, spread.Spot, mate):F0} deg, round 2 {SepDeg(enemy, crowd.Spot, mate):F0} deg");
    }

    /// <summary>A world with a teammate and an enemy (Others), for the target's opponent.</summary>
    sealed class TeamWorld(SimConfig c) : IBotWorldView
    {
        public PlayerState Me, Mate, Enemy;
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => [Mate, Enemy];
        public double ConnectedFor { get; set; }
        public SimConfig? Config => c;
        public CollisionWorld? Collision => null;
        public MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<ControlPointView> Points => [];
        public SeizeGroundInfo? SeizeLayout => null;
        public bool SeizeGround => false;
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
        public float AimHeightOf(PlayerState target) => ClassicBotBrain.BotTargetHeight;
        public BotWork Work { get; } = new();
    }

    [Fact]
    public void The_target_s_opponent_is_the_teammate_it_faces_and_none_when_it_faces_the_bot()
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var w = new TeamWorld(c);
        w.Me = DuelWorld.Make(c, Tactical, 14f).Me with { Position = new Vector3(0f, -20f, 0f) };
        w.Mate = w.Me with { PlayerId = 3, Position = new Vector3(20f, 0f, 0f) };
        w.Enemy = DuelWorld.Make(c, Tactical, 14f).Enemy with { Position = Vector3.Zero, Yaw = -MathF.PI / 2f };   // facing +x: the mate
        var brain = new ClassicBotBrain(w, new BotArgs(["--bot-accuracy", "1"]), new ClassicBotOptions(), BotLog.None) { BusyOverride = true };
        w.ConnectedFor = 0; brain.Step(0);   // reads the others
        var busy = brain.BotTargetOpponent(w.Me, w.Enemy);
        Assert.NotNull(busy);
        Assert.Equal(20f, busy!.Value.X, 3);
        w.Enemy = w.Enemy with { Yaw = MathF.PI };   // facing -y: the bot
        w.ConnectedFor = Dt; brain.Step(1);
        Assert.Null(brain.BotTargetOpponent(w.Me, w.Enemy));
    }

    /// <summary>Round 3 review F2: a jump or roll already under way keeps its own input; only a grounded, non-rolling bot holds them back while it turns to a new target (source pin).</summary>
    [Fact]
    public void A_jump_or_roll_under_way_is_not_held_back_by_the_acquire_turn()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "SmReimpl.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var brain = File.ReadAllText(Path.Combine(root!.FullName, "src", "SmBots", "ClassicBotBrain.cs"));
        Assert.Contains("bool acquiring = me.Jump == JumpPhase.None && !Evade.Evading(me) && BotAcquiring(target);", brain);
    }
}

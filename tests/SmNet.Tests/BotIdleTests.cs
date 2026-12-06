using System.Numerics;
using SmBots;
using SmSim;
using Xunit.Abstractions;
using Vector2 = System.Numerics.Vector2;
using static SmNet.Tests.BotMeleeComboTests;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests;

/// <summary>
/// Bot rollback R3 (owner 2026-12-06: no standing still in the open with no one to fight; cover behind boxes and peeks near the centre; always patrol, hunt or assist; cards "Mostly
/// moving", Seize cappers may stand, heavy bolter braces only on a target): <see cref="BotIdleRules"/>, <see cref="BotIdleCycle"/> and the brain's switches. Synthetic levels only.
/// </summary>
public class BotIdleTests(ITestOutputHelper output)
{
    static readonly SimConfig Config = new();
    static readonly Vector3 EnemyFace = new(0, 60, 0);

    /// <summary>
    /// A yard with one crate (2 m wide, 1 m deep, 1.5 m high) whose south face looks away from the enemy side (north), and a low crate (1.0 m high, under the bots' 1.2 m sight line) at
    /// x 15.
    /// </summary>
    static readonly Lazy<(NavGraph Graph, CollisionWorld World)> Crate = new(() =>
    {
        var level = new NavigationTests.Level().Floor(-30, -30, 30, 30).Box(new Vector3(-1, 9, 0), new Vector3(1, 10, 1.5f)).Box(new Vector3(14, 9, 0), new Vector3(16, 10, 1.0f));
        var mesh = level.Mesh();
        var world = new CollisionWorld(mesh, mesh, null, []);
        return (NavGraph.Build(world.CharacterFor(Team.SpaceMarines), null, NavSettings.From(Config)), world);
    });

    static readonly Vector2 North = new(0, 1);

    [Fact]
    public void Cover_is_geometry_between_the_bot_and_the_enemy_side_within_2_m()
    {
        var world = Crate.Value.World;
        Assert.True(BotIdleRules.Covered(world, new Vector3(0, 8.4f, 0), North));      // behind the crate
        Assert.False(BotIdleRules.Covered(world, new Vector3(0, 6.5f, 0), North));     // 2.5 m back: too far from it
        Assert.False(BotIdleRules.Covered(world, new Vector3(0, 11f, 0), North));      // in front of it
        Assert.False(BotIdleRules.Covered(world, new Vector3(12, 0, 0), North));       // the open yard
        Assert.False(BotIdleRules.Covered(world, new Vector3(0, 8.4f, 0), -North));    // the crate is no cover from the south
        Assert.False(BotIdleRules.Covered(world, new Vector3(1.3f, 8.4f, 0), North));  // past its edge: only one of the side rays would hit, the centre ray misses
        Assert.False(BotIdleRules.Covered(world, new Vector3(15, 8.4f, 0), North));    // R3 repair: a 1.0 m crate is under the bots' sight line (they look at the chest, 1.2 m)
        Assert.Equal(ClassicBotBrain.BotTargetHeight, BotIdleRules.CoverHeight);
    }

    [Fact]
    public void Cover_spots_lie_behind_the_crate_with_a_peek_cell_to_the_side_and_none_in_the_open()
    {
        var (graph, world) = Crate.Value;
        var spots = BotIdleRules.Spots(graph, world, [(Vector3.Zero, 25f)], EnemyFace, Config.EyeHeight);
        output.WriteLine($"{spots.Count} spots: {string.Join(" ", spots.Select(s => $"{s.Spot.X:F1},{s.Spot.Y:F1}>{s.Peek.X:F1},{s.Peek.Y:F1}"))}");
        Assert.NotEmpty(spots);
        foreach (var s in spots)
        {
            Assert.InRange(s.Spot.Y, 7f, 9f);          // just south of the crate
            Assert.InRange(s.Spot.X, -1.5f, 1.5f);
            Assert.True(BotIdleRules.Covered(world, s.Spot, s.Face));
            float step = MathF.Abs(s.Peek.X - s.Spot.X);
            Assert.InRange(step, 1.0f, 2.3f);          // the peek steps sideways
            Assert.True(BotIdleRules.OpenView(world, s.Peek, s.Face, Config.EyeHeight));
        }
        // The no-loiter rule drops spots, and an area that leaves the crate out finds none.
        Assert.Empty(BotIdleRules.Spots(graph, world, [(Vector3.Zero, 25f)], EnemyFace, Config.EyeHeight, p => true));
        Assert.Empty(BotIdleRules.Spots(graph, world, [(new Vector3(-20, -20, 0), 6f)], EnemyFace, Config.EyeHeight));
        Assert.Empty(BotIdleRules.Spots(graph, world, [(new Vector3(15, 5, 0), 6f)], EnemyFace, Config.EyeHeight));   // the low crate gives none
    }

    [Fact]
    public void A_pause_takes_the_nearest_free_spot_in_reach_and_never_a_teammates_or_the_last_one()
    {
        var face = new Vector2(0, 1);
        var spots = new List<BotCoverSpot>
        {
            new(new Vector3(0, 8, 0), new Vector3(1.4f, 8, 0), face),
            new(new Vector3(10, 8, 0), new Vector3(11.4f, 8, 0), face),
            new(new Vector3(30, 8, 0), new Vector3(31.4f, 8, 0), face),
        };
        Assert.Equal(0, BotIdleRules.PickSpot(spots, new Vector3(0, 0, 0), Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, 1, null, []));
        Assert.Equal(1, BotIdleRules.PickSpot(spots, new Vector3(0, 0, 0), Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, 1, null, [new Vector3(0.5f, 8, 0)]));   // a teammate is on it
        Assert.Equal(1, BotIdleRules.PickSpot(spots, new Vector3(0, 0, 0), Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, 1, new Vector3(0, 8, 0), []));       // the last pause's
        Assert.Equal(-1, BotIdleRules.PickSpot(spots, new Vector3(0, 0, 0), Vector3.Zero, 5f, BotIdleRules.PauseReach, 1, 1, null, []));                        // outside the area
        Assert.Equal(-1, BotIdleRules.PickSpot(spots, new Vector3(0, -20, 0), Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, 1, null, []));                     // out of reach
        Assert.Equal(-1, BotIdleRules.PickSpot(spots, new Vector3(0, 0, 5), Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, 1, null, []));                       // another floor
    }

    [Fact]
    public void A_chase_pause_takes_only_a_spot_whose_cover_faces_the_chased_enemy()
    {
        var spots = new List<BotCoverSpot>
        {
            new(new Vector3(0, 4, 0), new Vector3(1.4f, 4, 0), new Vector2(0, -1)),    // cover facing south
            new(new Vector3(12, 4, 0), new Vector3(13.4f, 4, 0), new Vector2(0, 1)),   // cover facing north, farther
        };
        Assert.True(BotIdleRules.FacesToward(spots[1], new Vector3(12, 40, 0)));
        Assert.True(BotIdleRules.FacesToward(spots[1], new Vector3(36, 30, 0)));        // about 43 degrees off
        Assert.False(BotIdleRules.FacesToward(spots[1], new Vector3(40, 4, 0)));        // 90 degrees off
        Assert.False(BotIdleRules.FacesToward(spots[0], new Vector3(6, 40, 0)));
        Assert.Equal(0, BotIdleRules.PickSpot(spots, Vector3.Zero, Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, 1, null, []));                                 // the nearest, no enemy given
        Assert.Equal(1, BotIdleRules.PickSpot(spots, Vector3.Zero, Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, 1, null, [], toward: new Vector3(0, 40, 0)));  // the one facing it
        Assert.Equal(-1, BotIdleRules.PickSpot(spots, Vector3.Zero, Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, 1, null, [], toward: new Vector3(40, 4, 0)));  // none faces it
    }

    [Fact]
    public void A_chase_pause_spot_must_hide_the_bot_from_the_chased_enemy_itself()
    {
        // R3 repair: the spot behind the crate faces north (the enemy's door), but an enemy 60 degrees off to the north-east sees round the crate: the live cover test drops it.
        var (graph, world) = Crate.Value;
        var spots = BotIdleRules.Spots(graph, world, [(Vector3.Zero, 25f)], EnemyFace, Config.EyeHeight);
        var me = new Vector3(0, 4, 0);
        bool HiddenFrom(BotCoverSpot s, Vector3 enemy) => BotIdleRules.Covered(world, s.Spot, new Vector2(enemy.X - s.Spot.X, enemy.Y - s.Spot.Y));
        var ahead = new Vector3(0, 40, 0);
        var aside = new Vector3(28, 24, 0);   // about 60 degrees off north: every spot's bearing test passes, but the crate covers only some spots from it
        Assert.True(spots.All(s => BotIdleRules.FacesToward(s, aside)));
        int open = spots.Count(s => !HiddenFrom(s, aside));
        output.WriteLine($"{spots.Count} spots, {open} open toward the enemy aside");
        Assert.True(open > 0);
        int straight = BotIdleRules.PickSpot(spots, me, Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, 1, null, [], ahead, s => HiddenFrom(s, ahead));
        Assert.True(straight >= 0);
        for (int draw = 1; draw <= 30; draw++)
        {
            int pick = BotIdleRules.PickSpot(spots, me, Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, draw, null, [], aside, s => HiddenFrom(s, aside));
            if (pick >= 0) Assert.True(HiddenFrom(spots[pick], aside));
        }
        // The test is asked only of a spot that would win, and a refused spot leaves the next one in.
        var two = new List<BotCoverSpot> { new(new Vector3(0, 1, 0), new Vector3(1.4f, 1, 0), North), new(new Vector3(5, 1, 0), new Vector3(6.4f, 1, 0), North) };
        Assert.Equal(1, BotIdleRules.PickSpot(two, Vector3.Zero, Vector3.Zero, 40f, BotIdleRules.PauseReach, 1, 1, null, [], accept: s => s.Spot.X > 1f));
    }

    [Fact]
    public void Two_peeks_keep_time_back_in_cover_between_them_and_a_short_pause_peeks_once()
    {
        // R3 repair: two peeks in a 3 s pause were 0.1 s apart (one 2 s stand at the open peek cell).
        Assert.Single(BotIdleCycle.PeekTimes(0, 3.0, 2));
        Assert.Single(BotIdleCycle.PeekTimes(0, 4.5, 2));
        Assert.Single(BotIdleCycle.PeekTimes(0, 5.0, 1));
        for (double len = 4.65; len <= BotIdleRules.PauseMax; len += 0.1)
        {
            var t = BotIdleCycle.PeekTimes(10, 10 + len, 2);
            Assert.Equal(2, t.Count);
            Assert.True(t[1] - (t[0] + BotIdleRules.PeekOut) >= BotIdleRules.PeekGap - 1e-9, $"gap at {len:F1} s");
            Assert.True(t[0] >= 10 && t[1] + BotIdleRules.PeekOut <= 10 + len);
        }
        var one = BotIdleCycle.PeekTimes(0, 3.0, 1);
        Assert.Equal(1.05, one[0], 6);   // in the middle
        // Over many seeded pauses, peek windows never overlap and the gap rule holds.
        var c = new BotIdleCycle(9);
        c.Reset(0, BotIdleRules.Mix(null));
        int pairs = 0;
        for (int k = 0; k < 200; k++)
        {
            double at = 100 + k * 20;
            c.BeginPause(at);
            if (c.PeeksPlanned == 2) pairs++;
            bool wasPeeking = false; double backAt = double.NegativeInfinity;
            for (double t = at; t < at + c.PauseLength; t += 1.0 / 30)
            {
                bool p = c.Peeking(t);
                if (p && !wasPeeking) { Assert.True(t - backAt >= BotIdleRules.PeekGap - 0.05, $"pause {k}: peeks {t - backAt:F2} s apart"); }
                if (!p && wasPeeking) backAt = t;
                wasPeeking = p;
            }
            c.Reset(at + c.PauseLength, BotIdleRules.Mix(null));
        }
        output.WriteLine($"{pairs} of 200 pauses peek twice");
        Assert.InRange(pairs, 20, 120);
    }

    // ---- the still guard's clock ----

    const double Tick30 = 1.0 / 30;

    /// <summary>Steps <paramref name="timer"/> from <paramref name="from"/> for <paramref name="seconds"/> at 30 Hz; the first tick it shuffles at (s after <paramref name="from"/>), or null.</summary>
    static double? StepFor(BotStillTimer timer, double from, double seconds, bool moving = false, bool inputMoves = false, bool exempt = false, bool covered = false)
    {
        for (double t = from; t < from + seconds - 1e-9; t += Tick30)
            if (timer.Step(t, moving, inputMoves, exempt, () => covered)) return t - from;
        return null;
    }

    [Fact]
    public void The_still_guard_steps_a_bot_told_to_stand_in_the_open_after_0_6_s_and_never_one_in_cover()
    {
        var timer = new BotStillTimer();
        var at = StepFor(timer, 0, 3);
        Assert.NotNull(at);
        Assert.InRange(at!.Value, BotIdleRules.OpenStillGuard - 0.01, BotIdleRules.OpenStillGuard + 0.05);
        Assert.True(timer.Shuffling(at.Value + 0.5));
        Assert.Equal(1, timer.Fired);
        Assert.Null(StepFor(new BotStillTimer(), 0, 10, covered: true));
        Assert.Null(StepFor(new BotStillTimer(), 0, 10, moving: true));
    }

    [Fact]
    public void The_still_guard_leaves_a_walk_into_a_block_to_the_navigations_stuck_recovery()
    {
        // R3 repair: a bot whose input walks but that does not move (the blocked Chaos spawn exit) is the navigation's: the guard used to side-step it, breaking the stuck runs
        // and replacing the recovery steps, so blocked episodes lasted longer.
        var timer = new BotStillTimer();
        Assert.Null(StepFor(timer, 0, 10, inputMoves: true));
        Assert.Equal(0, timer.Fired);
        // A shuffle under way gives the input back as soon as the input walks again (a recovery step is never replaced).
        var shuffled = StepFor(timer, 20, 1);
        Assert.NotNull(shuffled);
        double t0 = 20 + shuffled!.Value + Tick30;
        Assert.True(timer.Step(t0, false, false, false, () => false));
        Assert.False(timer.Step(t0 + Tick30, false, true, false, () => false));
        Assert.False(timer.Shuffling(t0 + 2 * Tick30));
    }

    [Fact]
    public void The_still_guard_clock_never_carries_over_a_fight_and_a_braced_heavy_bolter_is_never_stepped()
    {
        // R3 repair: 262 of 304 logged guards were the heavy bolter's: a clock left over from before a braced fight fired at the first idle tick after it.
        var timer = new BotStillTimer();
        Assert.Null(StepFor(timer, 0, 0.5));                    // 0.5 s still, then a fight: the guard is not asked for 4 s
        Assert.Null(StepFor(timer, 4.5, 0.5));                  // back: a fresh clock, nothing within 0.5 s
        Assert.NotNull(StepFor(timer, 5.0, 0.3));               // ... and it fires 0.6 s after the return, not at once
        var braced = new BotStillTimer();
        Assert.Null(StepFor(braced, 0, 10, exempt: true));      // braced (or an enemy in sight): never
        Assert.Equal(0, braced.Fired);
        Assert.Null(StepFor(braced, 10, 0.5));                  // the exempt ticks cleared the clock
        var reset = new BotStillTimer();
        Assert.Null(StepFor(reset, 0, 0.5));
        reset.Reset();                                          // BotIdleSaw: an enemy seen
        Assert.Null(StepFor(reset, 0.5 + Tick30, 0.5));
    }

    [Fact]
    public void The_mix_keeps_about_a_quarter_of_idle_time_in_cover_pauses_and_movers_hunt_more()
    {
        foreach (var line in new BotIdleLine?[] { null, BotIdleLine.Centre, BotIdleLine.Forward })
        {
            double share = BotIdleRules.PauseShare(BotIdleRules.Mix(line));
            output.WriteLine($"{line?.ToString() ?? "default"}: pause share {share:P0}");
            Assert.InRange(share, 0.18, 0.32);   // owner card: about 3/4 moving
        }
        Assert.True(BotIdleRules.Mix(BotIdleLine.Forward).HuntShare > BotIdleRules.Mix(BotIdleLine.Centre).HuntShare);
        Assert.True(BotIdleRules.PauseShare(BotIdleRules.Mix(BotIdleLine.Centre)) > BotIdleRules.PauseShare(BotIdleRules.Mix(BotIdleLine.Forward)));
        Assert.Equal(1.0, BotIdleRules.OpenStillMax);
        Assert.True(BotIdleRules.OpenStillGuard < BotIdleRules.OpenStillMax);
    }

    [Fact]
    public void A_pause_lasts_3_to_6_s_with_1_or_2_peeks_inside_it_and_the_cycle_repeats_per_seed()
    {
        var mix = BotIdleRules.Mix(null);
        var a = new BotIdleCycle(5);
        var b = new BotIdleCycle(5);
        var other = new BotIdleCycle(6);
        double now = 0;
        var seqA = new List<string>(); var seqB = new List<string>(); var seqO = new List<string>();
        a.Reset(now, mix); b.Reset(now, mix); other.Reset(now, mix);
        Assert.False(a.PauseDue(0));
        for (int k = 0; k < 40; k++)
        {
            now += 30;
            foreach (var (c, seq) in new[] { (a, seqA), (b, seqB), (other, seqO) })
            {
                Assert.True(c.PauseDue(now));
                c.BeginPause(now);
                Assert.InRange(c.PauseLength, BotIdleRules.PauseMin, BotIdleRules.PauseMax);
                Assert.InRange(c.PeeksPlanned, BotIdleRules.PeeksMin, BotIdleRules.PeeksMax);
                int peekTicks = 0;
                for (double t = now; t < now + c.PauseLength; t += 1.0 / 30) if (c.Peeking(t)) peekTicks++;
                Assert.InRange(peekTicks, c.PeeksPlanned * 25, c.PeeksPlanned * 29);   // 0.9 s each, all inside the pause
                Assert.False(c.Peeking(now + c.PauseLength + 0.01));
                Assert.True(c.PauseOver(now + c.PauseLength));
                seq.Add($"{c.PauseLength:F2}/{c.PeeksPlanned}/{c.NextMove(false, false, mix.HuntShare)}");
                c.Reset(now + c.PauseLength, mix);
            }
        }
        Assert.Equal(seqA, seqB);
        Assert.NotEqual(seqA, seqO);
        Assert.Contains(seqA, s => s.EndsWith("Hunt"));
        Assert.Contains(seqA, s => s.EndsWith("Patrol"));
    }

    [Fact]
    public void Assist_comes_first_and_a_known_enemy_raises_the_hunt()
    {
        var c = new BotIdleCycle(3);
        Assert.Equal(BotIdleDoing.Assist, c.NextMove(true, false, 0.0));
        int hunts = 0, huntsKnown = 0;
        for (int k = 0; k < 2000; k++) { if (c.NextMove(false, false, 0.35) == BotIdleDoing.Hunt) hunts++; if (c.NextMove(false, true, 0.35) == BotIdleDoing.Hunt) huntsKnown++; }
        output.WriteLine($"hunts {hunts}, with a known enemy {huntsKnown} of 2000");
        Assert.InRange(hunts, 600, 800);
        Assert.InRange(huntsKnown, 1200, 1400);
    }

    [Fact]
    public void Each_bot_patrols_its_own_line_round_the_loop()
    {
        var a = new BotIdleCycle(2); var b = new BotIdleCycle(3);
        var la = Enumerable.Range(0, 30).Select(_ => a.NextPatrol(8, 0)).ToList();
        var lb = Enumerable.Range(0, 30).Select(_ => b.NextPatrol(8, 4)).ToList();
        output.WriteLine($"{string.Join(",", la)} | {string.Join(",", lb)}");
        Assert.Equal(0, la[0]); Assert.Equal(4, lb[0]);
        Assert.True(la.Distinct().Count() >= 6, "the loop visits most points");
        Assert.NotEqual(la, lb);
        for (int i = 1; i < la.Count; i++) Assert.NotEqual(la[i - 1], la[i]);   // never stays on a point
        a.RestartPatrol();
        Assert.Equal(0, a.NextPatrol(8, 0));
    }

    [Fact]
    public void A_hunt_never_goes_into_the_no_loiter_zone()
    {
        var face = new Vector3(100, 0, 0);
        var kept = BotIdleRules.KeepOutOfZone(new Vector3(90, 5, 0), face);
        Assert.True(Vector2.Distance(new Vector2(kept.X, kept.Y), new Vector2(face.X, face.Y)) >= BotMapPlan.NoLoiterRadius + BotIdleRules.HuntZoneMargin - 0.01f);
        Assert.Equal(new Vector3(40, 3, 0), BotIdleRules.KeepOutOfZone(new Vector3(40, 3, 0), face));   // far enough already
        // The enemy-half point: nearer the enemy than the centre, and outside the zone (BotMapPlanTests' yard).
        var level = new NavigationTests.Level().Floor(-80, -40, 80, 40).Wall(-3, 6, 3, 6).Wall(-3, -6, 3, -6);
        var mesh = level.Mesh();
        var world = new CollisionWorld(mesh, mesh, null, []);
        var graph = NavGraph.Build(world.CharacterFor(Team.SpaceMarines), null, NavSettings.From(Config));
        var plan = BotMapPlan.Build(graph, new Vector3(70, 0, 0), new Vector3(-70, 0, 0), new Vector3(-55, 0, 0), Vector3.Zero, world)!;
        var rng = new Random(1);
        for (int k = 0; k < 50; k++)
        {
            var p = BotIdleRules.EnemyHalfPoint(plan, plan.EnemyDoor!.Value, rng);
            Assert.NotNull(p);
            Assert.True(p!.Value.X < 0f, $"{p} not in the enemy half");
            Assert.False(plan.InNoLoiterZone(p.Value));
        }
        // The patrol: centre holds and near roam points round the centre, none in the zone, ordered by angle.
        var loop = BotIdleRules.PatrolPoints(plan, null);
        output.WriteLine($"patrol {string.Join(" ", loop.Select(p => $"{p.X:F0},{p.Y:F0}"))}");
        Assert.True(loop.Count >= 4);
        Assert.All(loop, p => Assert.True(new Vector2(p.X, p.Y).Length() <= BotIdleRules.PatrolRadius + 0.1f && !plan.InNoLoiterZone(p)));
        var angles = loop.Select(p => MathF.Atan2(p.Y, p.X)).ToList();
        Assert.Equal(angles.OrderBy(x => x), angles);
    }

    // ---- the brain ----

    [Fact]
    public void The_idle_behaviour_runs_only_for_the_Classic_strategy_on_a_Classic_map_and_the_switch_restores_the_old_one()
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var world = DuelWorld.Make(c, Tactical, 20f);
        var brain = new ClassicBotBrain(world, BotArgs.None, new ClassicBotOptions(), BotLog.None);
        Assert.False(brain.IdleOn);   // the duel world's map is not an mp_ map
        brain.IdleOverride = true;
        Assert.True(brain.IdleOn);
        var old = new ClassicBotBrain(world, new BotArgs(["--bot-old-idle"]), new ClassicBotOptions(), BotLog.None) { IdleOverride = true };
        Assert.False(old.IdleOn);
        var retainer = new ClassicBotBrain(world, BotArgs.None, new ClassicBotOptions(), BotLog.None, strategy: new OtherStrategy()) { IdleOverride = true };
        Assert.False(retainer.IdleOn);
    }

    sealed class OtherStrategy : IBotStrategy
    {
        public void Begin(ClassicBotBrain brain, PlayerState me) { }
        public PlayerInput? BeforeFight(ClassicBotBrain brain, PlayerState me, uint tick, double phase) => null;
        public void NoteFight(ClassicBotBrain brain, PlayerState me, PlayerState target) { }
        public PlayerInput? FightMove(ClassicBotBrain brain, PlayerState me, PlayerState target, uint tick, float horizontal) => null;
        public BotPost? Post(ClassicBotBrain brain, PlayerState me) => null;
        public Vector3? PostReturn(ClassicBotBrain brain, PlayerState me) => null;
        public PlayerInput? Idle(ClassicBotBrain brain, PlayerState me, uint tick) => null;
    }

    /// <summary>A heavy bolter fights its target in the stance, then the target dies: the ticks until it presses Reload to leave the stance.</summary>
    static int BraceExitTicks(bool idle, params string[] args)
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var world = DuelWorld.Make(c, Devastator, 30f);
        var brain = new ClassicBotBrain(world, new BotArgs(args), new ClassicBotOptions(), BotLog.None) { ProfileOverride = BotProfiles.For("anchor", "heavy"), IdleOverride = idle };
        int k = 0;
        for (; k < 240; k++) Tick(brain, world, c, k);
        world.Enemy = world.Enemy with { Alive = false, Health = 0f };
        int gone = k;
        for (; k < gone + 120; k++)
        {
            world.Me = world.Me with { Brace = BracePhase.Braced, ReloadHeld = false };   // held in the stance (the synthetic kit has no brace weapon of its own)
            var sent = Tick(brain, world, c, k);
            if ((sent.Buttons & InputButtons.Reload) != 0) return k - gone;
        }
        return int.MaxValue;
    }

    [Fact]
    public void A_heavy_bolter_leaves_its_brace_a_second_after_its_target_with_the_idle_behaviour()
    {
        int r3 = BraceExitTicks(true), old = BraceExitTicks(true, "--bot-old-idle");
        output.WriteLine($"brace exit after {r3} ticks (R3), {old} ticks (--bot-old-idle)");
        Assert.InRange(r3, 27, 35);    // 1.0 s at 30 Hz (R3 repair; R3 had 0.5 s)
        Assert.InRange(old, 42, 50);   // 1.5 s, as before
    }
}

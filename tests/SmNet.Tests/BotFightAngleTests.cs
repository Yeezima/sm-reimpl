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
/// Classic bots always busy, round 2 (bot-busy-1210, owner 2026-12-10 items 4 and 16): the held fight facing (<see cref="BotFightFacing"/>: fight strafes hold one facing, the shot follows the
/// target), the angle spot (<see cref="BotFightAngle"/>: flank for a line of fire at the weapon's ideal range, teammates spread), the ideal range (<see cref="BotAngleRules.IdealRange"/>), and
/// the patrol helpers of review F3 (<see cref="BotBusyRules.WidePatrolPoints"/>, <see cref="BotBusyRules.FallbackPoints"/>, <see cref="BotBusyRules.NextFallback"/>). Synthetic worlds only.
/// </summary>
public class BotFightAngleTests(ITestOutputHelper output)
{
    const float Deg = MathF.PI / 180f;

    // ---- the held fight facing ----

    [Fact]
    public void The_fight_facing_holds_through_small_bearing_moves_follows_big_ones_smoothly_and_the_shot_stays_on_the_target()
    {
        var f = new BotFightFacing();
        float first = f.Step(0, Dt, 0.5f).Face;
        Assert.Equal(0.5f, first, 5);
        double turned = 0; float last = first;
        // 10 s of a bearing swinging +-8 degrees at 0.8 Hz (the bot's own A/D swing at 12 m): the facing never moves, the shot lands on the bearing.
        for (int k = 1; k < 300; k++)
        {
            float bearing = 0.5f + 8f * Deg * MathF.Sin(k * Dt * 2f * MathF.PI * 0.8f);
            var (face, lead, _) = f.Step(k * Dt, Dt, bearing);
            turned += MathF.Abs(BotBusyRules.Wrap(face - last)); last = face;
            Assert.Equal(bearing, face + lead, 4);
        }
        Assert.Equal(0.0, turned, 6);
        // The target walks round the bot at 60 degrees per second: the facing follows in steps no faster than the turn rate passed (round 2's 90 deg/s here), the shot stays within the lead.
        float b = 0.5f;
        for (int k = 300; k < 450; k++)
        {
            b += 60f * Deg * Dt;
            var (face, lead, clamped) = f.Step(k * Dt, Dt, b, BotAngleRules.RoundTwoTurnRate * Deg);
            Assert.False(clamped);
            float step = MathF.Abs(BotBusyRules.Wrap(face - last));
            Assert.True(step <= BotAngleRules.RoundTwoTurnRate * Deg * Dt + 1e-5f, $"tick {k}: turned {step / Deg / Dt:F0} deg/s");
            Assert.True(MathF.Abs(BotBusyRules.Wrap(b - face)) <= (BotAngleRules.HoldCone + 1f) * Deg, $"tick {k}: facing {MathF.Abs(BotBusyRules.Wrap(b - face)) / Deg:F1} deg behind");
            Assert.Equal(0f, BotBusyRules.Wrap(face + lead - b), 4);
            last = face;
        }
        // A new fight after a gap faces its target at once.
        Assert.Equal(2.5f, f.Step(20.0, Dt, 2.5f).Face, 5);
    }

    static (ClassicBotBrain Brain, DuelWorld World, SimConfig C) Duel(params string[] args)
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var world = DuelWorld.Make(c, Tactical, 14f);
        world.Me = world.Me with { Grenades = 0 };   // no throws: a throw aims at its landing point, not the target
        var brain = new ClassicBotBrain(world, new BotArgs(["--bot-accuracy", "1", .. args]), new ClassicBotOptions(), BotLog.None) { BusyOverride = true };
        return (brain, world, c);
    }

    /// <summary>
    /// 12 s of a ranged fight against an enemy 14 m ahead strafing +-1.5 m across the line: the view's turn rate on the bot's A/D strafe ticks (deg/s), the share of strafe ticks, and the worst
    /// miss of the shot (view + shot offset) against the exact bearing on the aimed ticks (degrees).
    /// </summary>
    static (double YawRate, double StrafeShare, double WorstMiss) FightRun(params string[] args)
    {
        var (brain, world, c) = Duel(args);
        double turned = 0, strafeTime = 0, worst = 0; int ticks = 0, strafes = 0;
        float? lastYaw = null;
        for (int k = 0; k < 360; k++)
        {
            float ex = 1.5f * MathF.Sin(k * Dt * 2f * MathF.PI / 2.4f);
            world.Enemy = world.Enemy with { Position = new Vector3(ex, world.Me.Position.Y + 14f, 0f), Health = 100f, Shield = 100f };
            var sent = Tick(brain, world, c, k);
            ticks++;
            if (lastYaw is { } ly && MathF.Abs(sent.MoveX) >= 0.3f) { turned += MathF.Abs(BotBusyRules.Wrap(sent.Yaw - ly)); strafeTime += Dt; strafes++; }
            lastYaw = sent.Yaw;
            if ((sent.Buttons & InputButtons.Fire) != 0 && (sent.Buttons & InputButtons.Grenade) == 0)
            {
                var me = world.Me;
                float bearing = MathF.Atan2(-(world.Enemy.Position.X - me.Position.X), world.Enemy.Position.Y - me.Position.Y);
                double miss = MathF.Abs(BotBusyRules.Wrap(sent.Yaw + sent.ShotYawOffset - bearing)) / Deg;
                worst = Math.Max(worst, miss);
            }
        }
        return (strafeTime > 0 ? turned / Deg / strafeTime : 0, (double)strafes / ticks, worst);
    }

    [Fact]
    public void A_fight_strafe_holds_one_facing_while_the_shot_follows_the_target_and_the_switch_restores_the_sweep()
    {
        var held = FightRun();
        var old = FightRun("--bot-old-fight-face");
        var allOld = FightRun("--bot-old-busy");
        output.WriteLine($"fight-strafe view turn: held {held.YawRate:F1} deg/s (strafe {held.StrafeShare:P0}, worst shot miss {held.WorstMiss:F2} deg); --bot-old-fight-face {old.YawRate:F1} deg/s " +
                         $"(miss {old.WorstMiss:F2}); --bot-old-busy {allOld.YawRate:F1} deg/s");
        Assert.True(held.StrafeShare > 0.5, "the bot still strafes A/D in the fight");
        Assert.True(held.YawRate < 10.0, "the view does not sweep during the strafe");
        // Round 3: the re-face is at once beyond 10 m (round 1's speed, review F2), so the held facing's turn here rose from 1.4 to 2.7 deg/s; the old sweep is 8.7.
        Assert.True(old.YawRate > 3 * held.YawRate, "the old behaviour turns the view with every step");
        Assert.True(allOld.YawRate > 3 * held.YawRate);
        Assert.True(held.WorstMiss < 1.0 && held.WorstMiss <= old.WorstMiss + 0.1, "the shot stays on the target through the lead (the rest is the one tick the target moves)");
    }

    [Fact]
    public void Sight_lost_for_a_moment_keeps_the_held_facing_then_the_idle_view_comes_back()
    {
        static (int Kept, int After) Run(params string[] args)
        {
            var (brain, world, c) = Duel(args);
            int k = 0;
            for (; k < 60; k++) { world.Enemy = world.Enemy with { Health = 100f, Shield = 100f }; Tick(brain, world, c, k); }
            float face = brain.FightFaceNow;
            world.Enemy = world.Enemy with { Alive = false, Health = 0f };   // gone from sight
            int kept = 0, after = 0;
            for (; k < 60 + 90; k++)
            {
                var sent = Tick(brain, world, c, k);
                bool same = MathF.Abs(BotBusyRules.Wrap(sent.Yaw - face)) < 0.01f;
                if (k < 60 + 27 && same) kept++;
                if (k >= 60 + 33 && !same) after++;
            }
            return (kept, after);
        }
        var held = Run("--bot-old-sprint");   // round 3's keep lets a sideways sprint face its run after 0.4 s (BotFightRound3Tests); round 2's keep here
        var old = Run("--bot-old-fight-face");
        output.WriteLine($"held facing kept {held.Kept} of 27 ticks after sight was lost, idle view after the keep {held.After} of 57; --bot-old-fight-face kept {old.Kept}");
        Assert.Equal(27, held.Kept);
        Assert.True(held.After > 40, "after the keep the idle view runs again");
        Assert.True(old.Kept < 27);
    }

    // ---- the ideal range ----

    static WeaponSpec Gun(DeliveryKind delivery, float fallStart, float fallEnd, float maxRange) =>
        new("synthetic_gun", WeaponSlot.Ranged, TriggerKind.FullAuto, 10f, 0.1f, 30, 90, 2f, maxRange, fallStart, fallEnd, 0.5f, 2f, 1f, 2f, 1f) { Delivery = delivery };

    [Fact]
    public void The_ideal_range_is_the_fall_off_start_inside_the_band_else_the_band_middle_and_never_past_the_weapon()
    {
        Assert.Equal(22f, BotAngleRules.IdealRange(15f, 40f, Gun(DeliveryKind.Raycast, 22f, 60f, 250f)));    // the fall-off's start
        Assert.Equal(15f, BotAngleRules.IdealRange(15f, 40f, Gun(DeliveryKind.Raycast, 8f, 60f, 250f)));     // kept inside the band
        Assert.Equal(40f, BotAngleRules.IdealRange(15f, 40f, Gun(DeliveryKind.Raycast, 90f, 120f, 250f)));
        Assert.Equal(27.5f, BotAngleRules.IdealRange(15f, 40f, Gun(DeliveryKind.Raycast, 0f, 0f, 250f)));    // no fall-off: the band's middle
        Assert.Equal(27.5f, BotAngleRules.IdealRange(15f, 40f, Gun(DeliveryKind.Projectile, 22f, 60f, 250f)));// a projectile's fall-off fields are unused
        Assert.Equal(16f, BotAngleRules.IdealRange(15f, 40f, Gun(DeliveryKind.Raycast, 0f, 0f, 20f)));       // 80 % of the weapon's range
        Assert.Equal(27.5f, BotAngleRules.IdealRange(15f, 40f, null));
    }

    // ---- the angle spot ----

    /// <summary>An open floor (every point on the graph) with a wall along y = <paramref name="wallY"/> from x = <paramref name="wallFrom"/> to <paramref name="wallTo"/> that blocks sight.</summary>
    static Func<Vector3, bool> SeesPast(Vector3 enemy, float wallY, float wallFrom, float wallTo) => s =>
    {
        if ((s.Y - wallY) * (enemy.Y - wallY) >= 0) return true;
        float t = (wallY - s.Y) / (enemy.Y - s.Y);
        float x = s.X + (enemy.X - s.X) * t;
        return x < wallFrom || x > wallTo;
    };

    static Vector3? OpenFloor(Vector3 p) => p;

    [Fact]
    public void An_angle_spot_flanks_at_the_ideal_range_instead_of_walking_at_the_enemy()
    {
        var enemy = new Vector3(0, 30, 0);
        float enemyYaw = MathF.PI;   // facing -y, straight at the bot
        var me = new Vector3(0, 0, 0);
        var spot = BotFightAngle.Pick(me, enemy, enemyYaw, 20f, [], 0, OpenFloor, _ => true);
        Assert.NotNull(spot);
        var s = spot!.Value;
        float range = Vector2.Distance(new(s.Spot.X, s.Spot.Y), new(enemy.X, enemy.Y));
        output.WriteLine($"spot {s.Spot}, range {range:F1} m, off the enemy's facing {s.OffFacing:F0} deg, walk {Vector2.Distance(new(s.Spot.X, s.Spot.Y), Vector2.Zero):F1} m");
        Assert.InRange(range, 20f * (1 - BotAngleRules.RangeFit), 20f * (1 + BotAngleRules.RangeFit));
        Assert.True(s.OffFacing >= 25f, "not straight down the enemy's line of fire");
        Assert.True(Vector2.Distance(new(s.Spot.X, s.Spot.Y), Vector2.Zero) <= BotAngleRules.MaxWalk);
        // An enemy facing away (fighting someone else): the bot keeps its own side and gets a flank angle.
        var behind = BotFightAngle.Pick(me, enemy, 0f, 20f, [], 0, OpenFloor, _ => true)!.Value;
        Assert.True(behind.OffFacing >= 120f, $"behind the enemy: {behind.OffFacing:F0} deg");
    }

    [Fact]
    public void Far_beyond_the_ideal_range_the_bot_steps_in_obliquely_not_straight_at_the_enemy()
    {
        var enemy = new Vector3(0, 50, 0);
        var me = Vector3.Zero;
        var step = BotFightAngle.Pick(me, enemy, MathF.PI, 15f, [], 0, OpenFloor, _ => true)!.Value;
        float before = 50f, after = Vector2.Distance(new(step.Spot.X, step.Spot.Y), new(enemy.X, enemy.Y));
        float heading = MathF.Abs(MathF.Atan2(step.Spot.X, step.Spot.Y)) / Deg;   // degrees off the straight line (+y)
        output.WriteLine($"approach step {step.Spot}: {before - after:F1} m nearer, {heading:F0} deg off the straight line");
        Assert.True(before - after >= 5f, "it closes in");
        Assert.InRange(heading, 15f, 60f);
        // Every oblique step blocked from sight: the straight one is still taken.
        var straight = BotFightAngle.Pick(me, enemy, MathF.PI, 15f, [], 0, OpenFloor, s => MathF.Abs(s.X) < 0.5f)!.Value;
        Assert.True(MathF.Abs(straight.Spot.X) < 0.5f);
    }

    [Fact]
    public void Teammates_on_the_same_enemy_spread_round_it_instead_of_stacking()
    {
        var enemy = new Vector3(0, 30, 0);
        var a = new Vector3(0, 2, 0);
        var b = new Vector3(1.5f, 1, 0);
        var spotA = BotFightAngle.Pick(a, enemy, MathF.PI, 20f, [b], 0, OpenFloor, _ => true)!.Value;
        var spotB = BotFightAngle.Pick(b, enemy, MathF.PI, 20f, [spotA.Spot], 0, OpenFloor, _ => true)!.Value;   // the same seed: the same side first
        float around(Vector3 p) => MathF.Atan2(-(p.X - enemy.X), p.Y - enemy.Y);
        float sep = MathF.Abs(BotBusyRules.Wrap(around(spotA.Spot) - around(spotB.Spot))) / Deg;
        output.WriteLine($"A at {spotA.Spot}, B at {spotB.Spot}: {sep:F0} deg apart round the enemy");
        Assert.True(sep >= BotAngleRules.MateSpread * 0.9f, "spread round the enemy");
        Assert.True(Vector2.Distance(new(spotA.Spot.X, spotA.Spot.Y), new(spotB.Spot.X, spotB.Spot.Y)) >= BotAngleRules.MateClear);
    }

    [Fact]
    public void A_spot_must_see_the_enemy_and_be_on_the_graph_and_none_is_found_behind_a_full_wall()
    {
        var enemy = new Vector3(0, 30, 0);
        var me = new Vector3(0, 0, 0);
        // A wall at y = 20 from x = -6 to 30: sight only past its left end; the pick goes left.
        var sees = SeesPast(enemy, 20f, -3f, 30f);
        var left = BotFightAngle.Pick(me, enemy, MathF.PI, 20f, [], 0, OpenFloor, sees)!.Value;
        output.WriteLine($"spot past the wall's end {left.Spot}");
        Assert.True(sees(left.Spot));
        Assert.True(left.Spot.X < 0f);
        // A spot off the graph (the right half of the floor) is never taken.
        var offGraph = BotFightAngle.Pick(me, enemy, MathF.PI, 20f, [], 1, p => p.X > 0.5f ? null : p, _ => true)!.Value;
        Assert.True(offGraph.Spot.X <= 0.5f);
        // A wall across the whole floor: no spot (the old advance and swing run).
        Assert.Null(BotFightAngle.Pick(me, enemy, MathF.PI, 20f, [], 0, OpenFloor, SeesPast(enemy, 20f, -100f, 100f)));
        // A spot beside a wall wins over an open one at a like angle.
        var covered = BotFightAngle.Pick(me, enemy, 0f, 20f, [], 0, OpenFloor, _ => true, p => p.X > 0f)!.Value;
        Assert.True(covered.Covered);
    }

    // ---- patrols (review F3) ----

    [Fact]
    public void Wide_patrol_points_cover_the_map_outside_the_no_loiter_zone_and_away_from_the_bot()
    {
        var roam = new List<Vector3> { new(-80, -60, 0), new(80, -60, 0), new(-80, 60, 0), new(0, 0, 0), new(5, 3, 0) };
        var lanes = new List<Vector3> { new(-40, -20, 0), new(40, -20, 0) };
        var routes = new List<IReadOnlyList<Vector3>> { new List<Vector3> { new(0, -90, 0), new(-60, 0, 0), new(0, 90, 0) }, new List<Vector3> { new(1, 1, 0), new(2, 2, 0) } };
        var caps = new List<Vector3> { new(0, 40, 0), new(70, 70, 0) };
        var enemyStart = new Vector3(80, 80, 0);
        var me = new Vector3(2, 2, 0);
        var points = BotBusyRules.WidePatrolPoints(roam, lanes, routes, caps, me, p => Vector2.Distance(new(p.X, p.Y), new(enemyStart.X, enemyStart.Y)) < SmSim.BotMapPlan.NoLoiterRadius);
        output.WriteLine(string.Join("; ", points));
        Assert.DoesNotContain(new Vector3(70, 70, 0), points);          // in the enemy's no-loiter zone
        Assert.DoesNotContain(new Vector3(0, 0, 0), points);            // under 15 m from the bot
        Assert.DoesNotContain(new Vector3(5, 3, 0), points);
        Assert.Contains(new Vector3(-60, 0, 0), points);                // a route's middle
        Assert.True(points.Max(p => p.X) - points.Min(p => p.X) >= 150f && points.Max(p => p.Y) - points.Min(p => p.Y) >= 100f, "the whole map, not the centre");
    }

    [Fact]
    public void The_patrol_without_a_plan_visits_every_point_before_it_repeats()
    {
        var caps = new List<Vector3> { new(0, 0, 0), new(30, 0, 0) };
        var spawns = new List<Vector3> { new(-70, 5, 0), new(-72, -5, 0), new(70, 5, 0), new(72, -5, 0), new(0, 60, 0), new(0, -60, 0) };
        var all = BotBusyRules.FallbackPoints(caps, spawns, new Vector3(1, 1, 0), null);
        Assert.Equal(9, all.Count);
        var mine = BotBusyRules.FallbackPoints(caps, spawns, new Vector3(1, 1, 0), new Vector3(71, 0, 0));
        Assert.Equal(7, mine.Count);                                    // the enemy side's spawns left out
        for (int count = 1; count <= 12; count++)
            for (int seed = 0; seed < 9; seed++)
            {
                var seen = new HashSet<int>();
                int i = -1;
                for (int leg = 0; leg < count; leg++) { i = BotBusyRules.NextFallback(i, seed, count); seen.Add(i); }
                Assert.True(seen.Count == count, $"{count} points, seed {seed}: visited {seen.Count}");
            }
    }
}

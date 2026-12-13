using System;
using System.Collections.Generic;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// The wide approach (sg-bot-flank-1212, owner 2026-12-12, agent-coordination <c>decisions/2026-12-12-approve-batches-ui-flank-flaky.md</c>: "for flanking i want the bots to generally approach
/// enemies at a wide angle - they should move out sideways to try and get shots in not approach an enemy running forwards, when they know the enemy is around a corner as a prime example";
/// cards: both Classic modes, a Seize capper keeps heading for its point, round a corner "wide arc, then strafe out"). Test bots, **ours** (the original had no bots); every value an estimate.
/// The engine-free rules; the brain's glue is ClassicBotBrain.WideApproach.cs. Restore switch <c>--bot-old-approach</c>.
/// </summary>
public static class BotWideRules
{
    /// <summary>Metres (flat) within which a known enemy out of sight is approached wide (ours; farther away the chase, routes and vias run as before).</summary>
    public const float Range = 35f;
    /// <summary>Most metres of height between the bot and the enemy for the wide approach (ours: another floor is the path's business).</summary>
    public const float MaxDz = 4f;
    /// <summary>Shares of the ideal range at which peek points are tried round the enemy, the far ring first (ours: "from a distance first").</summary>
    public static readonly float[] PeekRings = [1.3f, 1.0f, 0.75f];
    /// <summary>Least and most metres from the enemy of a peek ring (ours).</summary>
    public const float PeekMin = 10f, PeekMax = 30f;
    /// <summary>Degrees between the peek points tried round the enemy, and how many steps either way from the bot's own side of it (ours: 0 to +-90 degrees in 7.5 degree steps).</summary>
    public const float PeekStep = 7.5f;
    public const int PeekSteps = 12;
    /// <summary>Share of the ideal range up to which a peek point's distance from the enemy costs nothing (ours; inside the ideal range it costs more: "from a distance first").</summary>
    public const float PeekFarOk = 1.4f;
    /// <summary>Least metres (flat) from the enemy of any peek point (ours).</summary>
    public const float PeekNear = 8f;
    /// <summary>Metres within which two candidate peek points count as the same (ours).</summary>
    public const float PeekSame = 1f;
    /// <summary>Metres below the bot's engage range at which the outer peek ring is capped (review N2: a ring beyond the engage range reaches sight but no fight).</summary>
    public const float EngageMargin = 2f;
    /// <summary>Seconds a known enemy (seen, heard or fought by a teammate) is remembered at his last known position for the wide approach (owner card 2026-12-12 "Only seen, heard or fought"; the idle hunt's 20 s memory).</summary>
    public const double KnownMemory = 20.0;
    /// <summary>Least seconds between two plans for any cause but the first (review S3).</summary>
    public const double PlanEvery = 0.4;
    /// <summary>Seconds a Seize side step is kept through a loss of sight (review S3).</summary>
    public const double StepKeepUnseen = 1.0;
    /// <summary>Most metres of the straight walk to a peek point when the path follower counts it arrived (review S2).</summary>
    public const float StraightLast = 1.5f;
    /// <summary>Metres from the bot's own start within which no peek point or stage is taken (review S2: its spawn room; <c>BotMapPlan.OwnStartClearance</c>).</summary>
    public const float OwnStartClear = 20f;
    /// <summary>Most metres (flat) from the bot to a peek point (ours).</summary>
    public const float PeekWalk = 35f;
    /// <summary>Most sight rays tested per plan (ours: the CPU budget; the best-scored points first).</summary>
    public const int PeekSightTests = 12;
    /// <summary>Degrees round the enemy off the bot's straight line up to which the width scores (ours).</summary>
    public const float WideWant = 60f;
    /// <summary>Metres sideways (perpendicular to the enemy-peek line, toward the hidden side) at which the stage behind a corner is tried, and metres back from the enemy (ours).</summary>
    public static readonly float[] StageSide = [1.5f, 2.5f, 4f, 6f];
    /// <summary>Metres per step and most steps of the search back from a peek point deep in sight toward the bot for a stage on its own way (ours: 18 m at most).</summary>
    public const float BackStep = 1.5f;
    public const int BackSteps = 12;
    public const float StageBack = 1f;
    /// <summary>Metres within which no wall may stand round the stage, at waist height in 8 directions (ours: "keep off the wall").</summary>
    public const float WallClear = 1.0f;
    /// <summary>Metres a stage may be farther from the bot than its peek point (ours: the stage is on the bot's side of the corner).</summary>
    public const float StageExtra = 3f;
    /// <summary>Metres from a stage at which it counts as reached, and from a peek point (ours: the strafe out goes all the way to the edge of sight).</summary>
    public const float Arrive = 1.2f, PeekArrive = 0.35f;
    /// <summary>Metres the strafe out goes on past a peek point reached with the enemy not yet in sight, once (ours).</summary>
    public const float PeekExtend = 1.5f;
    /// <summary>Metres from the stage within which the view turns to the enemy before the strafe out (ours), and metres from an open plan's peek point within which it faces the enemy.</summary>
    public const float TurnBeforeStage = 4f, FaceBeforePeek = 6f;
    /// <summary>Metres the enemy may move from where it stood at the pick before the plan is made again (ours).</summary>
    public const float EnemyMoved = 6f;
    /// <summary>Seconds a plan is kept at most, seconds without getting nearer before it is given up, seconds before the next try after none or a give-up (ours).</summary>
    public const double Keep = 4.0, NoProgress = 2.0, Retry = 1.0;
    /// <summary>Seconds a given-up peek point is not picked again, and metres round it that count as the same (ours).</summary>
    public const double GiveUpMemory = 10.0;
    public const float GiveUpRadius = 2.5f;
    /// <summary>Most metres a peek point may be farther from the enemy's known position than the bot (review S4, always: never backing away from him; ours).</summary>
    public const float NoBackOff = 2f;
    /// <summary>Seconds after the last fight tick, in a fight the bot entered from a wide plan, during which that enemy is chased as before, not by a new wide plan (review S6, re-review R1: no flapping between the fight and a peek point round him; ours).</summary>
    public const double AfterFight = 3.0;
    /// <summary>Seconds after a fight not entered from a wide plan during which the lost enemy is chased as before (re-review R1: a sight flicker; ours).</summary>
    public const double AfterFightBrief = 1.0;
    /// <summary>Seconds a fight entered from a wide plan counts as young: only such a fight holds the next plan for AfterFight s (recheck 2, F3; ours).</summary>
    public const double FromPeekYoung = 4.0;
    /// <summary>Seconds wide plans on an enemy are held after a plan was given up for a jump link on its path (recheck 2, F4; ours).</summary>
    public const double JumpHold = 6.0;
    /// <summary>Weight of the flank term (the angle round an enemy busy with a teammate, from that teammate) in a peek point's and a side step's score (third round; ours).</summary>
    public const float FlankWeight = 1.2f;

    // ---- the side step (an enemy in sight, a goal to keep heading for) ----

    /// <summary>Metres of a side step (ours).</summary>
    public const float Step = 8f;
    /// <summary>Least metres of a side step after snapping to the graph (ours).</summary>
    public const float StepMinWalk = 3f;
    /// <summary>Metres (flat) within which an enemy in sight is met with side steps on a Seize walk (ours: farther off the plain walk keeps the capture tempo).</summary>
    public const float StepRange = 30f;
    /// <summary>Degrees off the line to the goal at which side steps are tried (ours: wide first).</summary>
    public static readonly float[] StepOffsets = [50f, -50f, 65f, -65f, 80f, -80f, 35f, -35f];
    /// <summary>Least degrees between a side step and the line to the enemy (ours: sideways, not at him).</summary>
    public const float StepSideways = 40f;
    /// <summary>Least metres (flat) from the enemy at a side step's end (ours).</summary>
    public const float StepNear = 6f;
    /// <summary>Seconds a side step is walked at most, seconds without progress before it is dropped (ours).</summary>
    public const double StepKeep = 3.0, StepNoProgress = 1.5;
    /// <summary>Seize: metres a capper's step or peek point must bring it nearer its stand (the planner's 3 m rule, owner card "Keep heading for the point"), and a support bot's (ours).</summary>
    public const float CapperGain = 3f, SupportGain = 0f;
    /// <summary>Seize: most metres a capper walks on a side step per metre it gains toward its stand (ours: capture tempo; 2 allows the 50 degree steps near the point, where a sideways step gains less than its projection).</summary>
    public const float CapperDetour = 2f;

    // ---- the fight's approach step ----

    /// <summary>Degrees off the line to the enemy of the fight's approach steps with the wide approach on (ours; off: <see cref="BotAngleRules.ApproachOffsets"/>), no straight step.</summary>
    public static readonly float[] ApproachOffsets = [60f, -60f, 45f, -45f, 75f, -75f, 35f, -35f];

    // ---- the measurement ----

    /// <summary>Degrees between the move and the bearing to the enemy below which an approach tick is straight, and from which it is sideways (ours, the measurement).</summary>
    public const float StraightBelow = 30f, SidewaysFrom = 60f;
    /// <summary>Most degrees off the bearing for a tick to count as an approach, and the least speed (m/s) (ours).</summary>
    public const float ApproachCone = 100f, ApproachSpeed = 0.5f;
}

/// <summary>A wide approach plan: the stage behind the corner (hidden from the enemy; the peek point itself on an open plan), the peek point that sees him, whether it is a corner plan.</summary>
public readonly record struct BotWidePlan(V3 Stage, V3 Peek, bool Corner, float Score);

/// <summary>A side step: where to, its score, how far it gains toward the goal (m), how far off the line to the enemy it runs (degrees).</summary>
public readonly record struct BotSideStep(V3 Spot, float Score, float Gain, float Sideways);

/// <summary>
/// The wide approach's picks (ours). Pure: the world comes in as delegates (<c>snap</c>: the graph cell for a point, null when off the graph or not allowed; <c>sees</c>: the enemy in sight
/// from a cell; <c>offWall</c>: no wall within <see cref="BotWideRules.WallClear"/> m round a cell).
/// </summary>
public static class BotWideApproach
{
    const float Deg = MathF.PI / 180f;

    /// <summary>The ring radii (m) for a weapon whose ideal range is <paramref name="ideal"/>.</summary>
    public static float RingRadius(float ideal, float share, float maxRange = float.PositiveInfinity) =>
        Math.Clamp(ideal * share, BotWideRules.PeekMin, MathF.Max(BotWideRules.PeekMin, MathF.Min(BotWideRules.PeekMax, maxRange)));

    /// <summary>
    /// The plan toward an enemy at <paramref name="enemy"/> (facing <paramref name="enemyYaw"/>) that the bot at <paramref name="me"/> knows of but does not see: a peek point on a ring round the
    /// enemy that sees it (the far ring and a wide angle off the bot's straight line first, a flank, a short walk, away from teammates), and, when one exists, a stage beside it hidden from
    /// the enemy and off the wall (the corner: walk to the stage, strafe out to the peek point). Null when no point in reach sees the enemy.
    /// <para>Repair round (review S2, S4, S5, N2): <paramref name="maxRange"/> caps the rings (the engage range less a margin); a peek point is never more than
    /// <see cref="BotWideRules.NoBackOff"/> m farther from the enemy than the bot; <paramref name="walkable"/> must hold from the stage to the peek point (the strafe out's line);
    /// <paramref name="accept"/> (the capper's detour rule) must hold for the stage and peek point chosen.</para>
    /// </summary>
    public static BotWidePlan? Plan(V3 me, V3 enemy, float enemyYaw, float ideal, int seed, Func<V3, V3?> snap, Func<V3, bool> sees, Func<V3, bool>? offWall = null,
        Func<V3, bool>? avoid = null, IReadOnlyList<V3>? mates = null, float maxRange = float.PositiveInfinity, Func<V3, V3, bool>? accept = null, Func<V3, V3, bool>? walkable = null,
        Func<V3, bool>? acceptPeek = null, V3? opponent = null)
    {
        float mine = Flat(me, enemy);
        float? oppAround = opponent is { } op ? BotBusyRules.YawTo(enemy, op) : null;
        if (avoid is not null) { var inner = snap; snap = p => inner(p) is { } at && !avoid(at) ? at : null; }
        float fromEnemy = BotBusyRules.YawTo(enemy, me) ?? enemyYaw;
        int sideFirst = (seed & 1) == 0 ? 1 : -1;
        var found = new List<(V3 Spot, float Score)>();
        foreach (float share in BotWideRules.PeekRings)
        {
            float r = RingRadius(ideal, share, maxRange);
            for (int i = 0; i <= 2 * BotWideRules.PeekSteps; i++)
            {
                // 0, then +-1, +-2 ... steps of PeekStep degrees round the enemy, the bot's side first.
                float offDeg = (i + 1) / 2 * BotWideRules.PeekStep * (i % 2 == 1 ? 1f : -1f);
                float a = fromEnemy + offDeg * sideFirst * Deg;
                var want = new V3(enemy.X - MathF.Sin(a) * r, enemy.Y + MathF.Cos(a) * r, me.Z);
                if (snap(want) is not { } spot) continue;
                float range = Flat(spot, enemy), walk = Flat(spot, me);
                if (range < BotWideRules.PeekNear || walk > BotWideRules.PeekWalk || range > mine + BotWideRules.NoBackOff) continue;   // never backing away from him (review S4)
                bool dup = false;
                foreach (var f in found) if (Flat(f.Spot, spot) < BotWideRules.PeekSame) { dup = true; break; }
                if (dup) continue;
                float wide = BotBusyRules.YawTo(enemy, spot) is { } around ? MathF.Abs(BotBusyRules.Wrap(around - fromEnemy)) / Deg : 0f;
                float score = MathF.Min(wide, BotWideRules.WideWant) / BotWideRules.WideWant * 0.6f;     // a wide angle off the straight line
                score += MathF.Min(BotAngleRules.OffFacing(enemy, enemyYaw, spot), 120f) / 90f * 0.4f;   // off the enemy's facing
                score -= walk / BotWideRules.PeekWalk * 0.8f;                                            // a short walk
                float id = MathF.Max(ideal, 1f);
                score -= MathF.Max(0f, id - range) / id * 0.8f;                                           // from a distance first: not inside the ideal range
                score -= MathF.Max(0f, range - id * BotWideRules.PeekFarOk) / id * 0.4f;                   // nor far beyond it
                if (mates is not null) foreach (var m in mates) if (Flat(spot, m) < BotAngleRules.MateClear) score -= 1f;
                // Third round: an enemy busy with a teammate is flanked from his side (the round-3 flank's angle round him from that teammate, BotAngleRules.FlankWant).
                if (oppAround is { } oa && BotBusyRules.YawTo(enemy, spot) is { } around2)
                {
                    float sep = MathF.Abs(BotBusyRules.Wrap(around2 - oa)) / Deg;
                    score += MathF.Min(sep, 100f) / 90f * BotWideRules.FlankWeight;
                    if (sep < BotAngleRules.FlankWant) score -= 1f;
                }
                found.Add((spot, score));
            }
        }
        found.Sort((x, y) => y.Score.CompareTo(x.Score));
        int tests = 0;
        foreach (var (peek, score) in found)
        {
            if (acceptPeek is not null && !acceptPeek(peek)) continue;   // re-review R5: the cheap necessary test (the capper's detour on the peek point alone) before any ray
            if (tests++ >= BotWideRules.PeekSightTests) break;
            if (!sees(peek)) continue;
            BotWidePlan plan = Stage(me, enemy, peek, snap, sees, offWall, walkable) is { } staged ? new BotWidePlan(staged.Stage, staged.Peek, true, score + 0.2f) : new BotWidePlan(peek, peek, false, score);
            if (accept is not null && !accept(plan.Stage, plan.Peek)) continue;
            return plan;
        }
        return null;
    }

    /// <summary>
    /// The stage for <paramref name="peek"/> (the corner): along the perpendicular to the enemy-peek line, either side, <see cref="BotWideRules.StageBack"/> m back from the enemy, the nearest of
    /// <see cref="BotWideRules.StageSide"/> m that is on the graph, hidden from the enemy, off the wall and not farther from the bot than the peek point plus
    /// <see cref="BotWideRules.StageExtra"/> m; the peek point is then moved to the first cell from that stage back toward it that sees the enemy (1 m steps), so the strafe out ends where he
    /// first comes into view. Null: none (no corner, the open plan).
    /// </summary>
    public static (V3 Stage, V3 Peek)? Stage(V3 me, V3 enemy, V3 peek, Func<V3, V3?> snap, Func<V3, bool> sees, Func<V3, bool>? offWall, Func<V3, V3, bool>? walkable = null)
    {
        float dx = peek.X - enemy.X, dy = peek.Y - enemy.Y, len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1e-3f) return null;
        float ux = dx / len, uy = dy / len;   // from the enemy out through the peek point
        float limit = Flat(me, peek) + BotWideRules.StageExtra;
        (V3 Stage, V3 Peek)? best = null; float bestSide = float.MaxValue;
        foreach (int s in (ReadOnlySpan<int>)[1, -1])
            foreach (float side in BotWideRules.StageSide)
            {
                if (side >= bestSide) break;
                var want = new V3(peek.X + ux * BotWideRules.StageBack - uy * side * s, peek.Y + uy * BotWideRules.StageBack + ux * side * s, peek.Z);
                if (snap(want) is not { } at) continue;
                if (Flat(me, at) > limit || Flat(at, peek) < 1f || sees(at)) continue;
                if (offWall is not null && !offWall(at)) continue;
                // The edge: from the stage back toward the peek point, the first cell that sees him.
                var edge = peek;
                float back = Flat(at, peek);
                for (float d = 1f; d < back; d += 1f)
                {
                    var p = V3.Lerp(at, peek, d / back);
                    if (snap(p) is { } cell && Flat(cell, at) >= 1f && sees(cell)) { edge = cell; break; }
                }
                if (walkable is not null && !walkable(at, edge)) continue;   // review S2: not across a thin wall from its peek point
                best = (at, edge); bestSide = side;
                break;
            }
        if (best is null && Behind(me, peek, snap, sees, offWall) is { } behind && (walkable is null || walkable(behind.Stage, behind.Peek))) best = behind;
        return best;
    }

    /// <summary>
    /// The stage on the bot's own way to <paramref name="peek"/> (the corner when the sideways search found none: the peek point deep in sight): from the peek point back toward the bot in
    /// <see cref="BotWideRules.BackStep"/> m steps (at most <see cref="BotWideRules.BackSteps"/>), the first graph cell hidden from the enemy and off the wall is the stage; the last cell
    /// in sight before it is the peek point. Null when none.
    /// </summary>
    static (V3 Stage, V3 Peek)? Behind(V3 me, V3 peek, Func<V3, V3?> snap, Func<V3, bool> sees, Func<V3, bool>? offWall)
    {
        float len = Flat(me, peek);
        if (len < BotWideRules.BackStep * 2f) return null;
        var lastSeen = peek;
        for (int k = 1; k <= BotWideRules.BackSteps; k++)
        {
            float d = k * BotWideRules.BackStep;
            if (d >= len - 1f) break;
            if (snap(V3.Lerp(peek, me, d / len)) is not { } cell) continue;
            if (sees(cell)) { lastSeen = cell; continue; }
            if (offWall is not null && !offWall(cell)) continue;
            return Flat(cell, lastSeen) >= 1f ? (cell, lastSeen) : null;
        }
        return null;
    }

    /// <summary>
    /// A side step for a bot at <paramref name="me"/> that sees its enemy and keeps heading for <paramref name="goal"/>: <see cref="BotWideRules.Step"/> m at
    /// <see cref="BotWideRules.StepOffsets"/> degrees off the line to the goal, gaining at least <paramref name="minGain"/> m toward it, at least <see cref="BotWideRules.StepSideways"/> degrees
    /// off the line to the enemy, at least <see cref="BotWideRules.StepNear"/> m from him, and still seeing him. Scored for the sideways angle, the gain and no teammate on it. Null when none.
    /// </summary>
    public static BotSideStep? SideStep(V3 me, V3 enemy, V3 goal, float minGain, int seed, Func<V3, V3?> snap, Func<V3, bool> sees, IReadOnlyList<V3>? mates = null,
        float maxDetour = float.PositiveInfinity, V3? opponent = null)
    {
        float? oppAround = opponent is { } op ? BotBusyRules.YawTo(enemy, op) : null;
        if (BotBusyRules.YawTo(me, goal) is not { } toGoal || BotBusyRules.YawTo(me, enemy) is not { } toEnemy) return null;
        int sideFirst = (seed & 1) == 0 ? 1 : -1;
        float before = Flat(me, goal);
        BotSideStep? best = null;
        foreach (float offDeg in BotWideRules.StepOffsets)
        {
            float a = toGoal + offDeg * sideFirst * Deg;
            var want = new V3(me.X - MathF.Sin(a) * BotWideRules.Step, me.Y + MathF.Cos(a) * BotWideRules.Step, me.Z);
            if (snap(want) is not { } spot) continue;
            float walk = Flat(spot, me);
            if (walk < BotWideRules.StepMinWalk) continue;
            float gain = before - Flat(spot, goal);
            if (gain < minGain || gain * maxDetour < walk || Flat(spot, enemy) < BotWideRules.StepNear) continue;
            if (BotBusyRules.YawTo(me, spot) is not { } run) continue;
            float sideways = MathF.Abs(BotBusyRules.Wrap(run - toEnemy)) / Deg;
            if (sideways < BotWideRules.StepSideways) continue;
            float score = MathF.Min(sideways, 90f) / 90f + gain / BotWideRules.Step * 0.5f;
            // Third round: against an enemy busy with a teammate, the step toward his side (away from that teammate's line).
            if (oppAround is { } oa && BotBusyRules.YawTo(enemy, spot) is { } around) score += MathF.Min(MathF.Abs(BotBusyRules.Wrap(around - oa)) / Deg, 100f) / 90f * BotWideRules.FlankWeight;
            if (mates is not null) foreach (var m in mates) if (Flat(spot, m) < BotAngleRules.MateClear) score -= 1f;
            if (best is { } b && score <= b.Score) continue;
            if (!sees(spot)) continue;
            best = new BotSideStep(spot, score, gain, sideways);
        }
        return best;
    }

    /// <summary>The measurement's class of a move (ground plane) against the bearing to the enemy: -1 not an approach (too slow or more than <see cref="BotWideRules.ApproachCone"/> off), 0 straight, 1 oblique, 2 sideways.</summary>
    public static int ApproachClass(float vx, float vy, float toEnemyX, float toEnemyY)
    {
        float speed = MathF.Sqrt(vx * vx + vy * vy), dist = MathF.Sqrt(toEnemyX * toEnemyX + toEnemyY * toEnemyY);
        if (speed < BotWideRules.ApproachSpeed || dist < 1e-3f) return -1;
        float cos = Math.Clamp((vx * toEnemyX + vy * toEnemyY) / (speed * dist), -1f, 1f);
        float off = MathF.Acos(cos) / Deg;
        if (off > BotWideRules.ApproachCone) return -1;
        return off < BotWideRules.StraightBelow ? 0 : off < BotWideRules.SidewaysFrom ? 1 : 2;
    }

    static float Flat(V3 a, V3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

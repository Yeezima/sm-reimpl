using System;
using System.Collections.Generic;
using System.Threading;
using SmSim;
using N2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// Bot rollback R3, idle behaviour (owner 2026-12-06, agent-coordination <c>decisions/2026-12-06-owner-cards-lead48.md</c> "Batch 5 approval and bot idle behaviour"; test script,
/// **ours**, not the original AI): "they need to take cover behind boxes and peek out occasionally to check for enemies, around the center of the map, but never just standing out in
/// the open still. they need to always move around and patrol/hunt/assist their teammates." Card "Mostly moving": with no enemy in sight about 3/4 of the time hunting, patrolling or
/// helping teammates; cover pauses of 3-6 s behind real cover near the centre with 1-2 peeks; never more than ~1 s still in the open. The engine-free rules (every value ours, an
/// estimate, except the owner's pause length, peek count and the 1 s); the brain's glue is ClassicBotBrain.Idle.cs.
/// </summary>
public static class BotIdleRules
{
    /// <summary>Seconds a bot with no enemy in sight may stand still in the open at most (owner card: "never more than ~1 s").</summary>
    public const double OpenStillMax = 1.0;
    /// <summary>Seconds still in the open after which the guard steps the bot sideways (ours: inside <see cref="OpenStillMax"/>).</summary>
    public const double OpenStillGuard = 0.6;
    /// <summary>A cover pause's length (s, uniform; owner card 3-6 s) and its peeks (owner card 1-2).</summary>
    public const double PauseMin = 3.0, PauseMax = 6.0;
    public const int PeeksMin = 1, PeeksMax = 2;
    /// <summary>Seconds a peek holds the bot out of cover looking (ours).</summary>
    public const double PeekOut = 0.9;
    /// <summary>
    /// Two peeks (R3 repair): the first starts <see cref="PeekEdge"/> s into the pause and the second ends <see cref="PeekEdge"/> s before its end, with at least <see cref="PeekGap"/> s
    /// back in cover between them; a pause too short for that gets one peek in its middle (two peeks in a 3 s pause merged into one 2 s stand at the open peek cell). Ours.
    /// </summary>
    public const double PeekEdge = 0.8, PeekGap = 1.2;
    /// <summary>
    /// Cover (ours): a ray at <see cref="CoverHeight"/> m above the feet toward the enemy side meets geometry within <see cref="CoverReach"/> m, and so does one of the two rays
    /// <see cref="CoverSpread"/> degrees either side of it (a box or wall between the bot and the enemy side, not a post's edge). The height is the bots' own sight line: they look at a
    /// target's chest (<see cref="ClassicBotBrain.BotTargetHeight"/>, 1.2 m), so a lower crate hides nothing from them (R3 repair; was 1.0 m).
    /// </summary>
    public const float CoverHeight = ClassicBotBrain.BotTargetHeight, CoverReach = 2.0f, CoverSpread = 25f;
    /// <summary>A peek steps <see cref="PeekStep"/> m sideways (or the far step) to a cell with <see cref="PeekView"/> m of open view toward the enemy side at eye height (ours).</summary>
    public const float PeekStep = 1.4f, PeekStepFar = 2.0f, PeekView = 8f;
    /// <summary>The patrol's area: the centre holds and the roam points within this many metres (flat) of the map centre (ours).</summary>
    public const float PatrolRadius = 35f;
    /// <summary>Cover spots are found within <see cref="CentreCoverRadius"/> m of the centre and <see cref="PointCoverMargin"/> m beyond each Seize point's radius (ours).</summary>
    public const float CentreCoverRadius = 40f, PointCoverMargin = 14f;
    /// <summary>A pause takes a cover spot within <see cref="PauseReach"/> m of the bot (flat; ours), at most <see cref="PauseRise"/> m above or below it.</summary>
    public const float PauseReach = 14f, PauseRise = 2.5f;
    /// <summary>
    /// The chase's cover pauses (Annihilation chases any enemy outside its spawn area, so the chase is most of the time with no enemy in sight): only within
    /// <see cref="ChaseCentreRadius"/> m of the centre (owner: "around the center of the map"), at a spot whose cover faces within about 70 degrees of the chased enemy
    /// (<see cref="ChaseFaceDot"/>, the cosine; ours).
    /// </summary>
    public const float ChaseCentreRadius = 40f, ChaseFaceDot = 0.3f;
    /// <summary>Seize support bots: their cover spots and loop within <see cref="SupportReach"/> m of the support stand (ours).</summary>
    public const float SupportReach = 10f, SupportLoop = 6f;
    /// <summary>Seconds a move leg or a walk to a cover spot may take before the bot moves on (ours).</summary>
    public const double LegTimeout = 20.0, SpotWalkTimeout = 8.0;
    /// <summary>Metres within which a leg's goal (and a cover spot, <see cref="SpotArrive"/>) counts as reached (ours).</summary>
    public const float ArriveRadius = 2.5f, SpotArrive = 1.2f;   // the spot: past the navigation's own 1 m arrive radius (R3 repair; 0.9 m left a bot halted at 1 m waiting)
    /// <summary>Seconds an enemy last seen or heard stays the hunt's goal, and the metres a hunt keeps outside the enemy's no-loiter zone (ours).</summary>
    public const double HuntMemory = 20.0;
    public const float HuntZoneMargin = 8f;
    /// <summary>Assist (ours): a fighting teammate within <see cref="AssistRange"/> m (flat); the bot goes to a spot <see cref="AssistStand"/> m off it toward the enemy side, never onto it.</summary>
    public const float AssistRange = 40f, AssistStand = 7f;
    /// <summary>Seconds between the sideways shuffle's turns (ours).</summary>
    public const double ShuffleTurnMin = 0.8, ShuffleTurnMax = 1.4;

    /// <summary>
    /// The idle mix of a profile's idle line (owner card: about 3/4 moving; profiles may weight it): seconds of moving between cover pauses (uniform) and the share of moves that hunt.
    /// Movers (the forward line) hunt more and pause less (about 22 % paused at a 4.5 s mean pause), cover loadouts (the centre line) pause more (about 29 %), the default about 25 %.
    /// </summary>
    public static (double MoveMin, double MoveMax, double HuntShare) Mix(BotIdleLine? line) => line switch
    {
        BotIdleLine.Forward => (12.0, 20.0, 0.5),
        BotIdleLine.Centre => (8.0, 14.0, 0.2),
        _ => (10.0, 17.0, 0.35),
    };

    /// <summary>The share of idle time spent in cover pauses for a mix, at the mean pause (for the docs and tests).</summary>
    public static double PauseShare((double MoveMin, double MoveMax, double HuntShare) mix)
    {
        double pause = (PauseMin + PauseMax) / 2, move = (mix.MoveMin + mix.MoveMax) / 2;
        return pause / (pause + move);
    }

    static N2 Rotate(N2 v, float degrees)
    {
        float r = degrees * MathF.PI / 180f, c = MathF.Cos(r), s = MathF.Sin(r);
        return new N2(v.X * c - v.Y * s, v.X * s + v.Y * c);
    }

    /// <summary>Whether a body at <paramref name="feet"/> has cover toward <paramref name="enemyDir"/> (a unit ground direction; see <see cref="CoverHeight"/>).</summary>
    public static bool Covered(CollisionWorld world, V3 feet, N2 enemyDir)
    {
        if (enemyDir.LengthSquared() < 1e-6f) return false;
        enemyDir = N2.Normalize(enemyDir);
        var from = feet + new V3(0, 0, CoverHeight);
        bool Hit(N2 d) => world.Weapons.Raycast(from, new V3(d.X, d.Y, 0), CoverReach) is not null;
        return Hit(enemyDir) && (Hit(Rotate(enemyDir, CoverSpread)) || Hit(Rotate(enemyDir, -CoverSpread)));
    }

    /// <summary>Whether the view from <paramref name="feet"/> at eye height toward <paramref name="dir"/> is open for <see cref="PeekView"/> m.</summary>
    public static bool OpenView(CollisionWorld world, V3 feet, N2 dir, float eye)
    {
        if (dir.LengthSquared() < 1e-6f) return false;
        dir = N2.Normalize(dir);
        return world.Weapons.Raycast(feet + new V3(0, 0, eye), new V3(dir.X, dir.Y, 0), PeekView) is null;
    }

    static float Flat(V3 a, V3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>
    /// The cover spots in <paramref name="areas"/> (centre and flat radius each): graph cells on a 1 m grid that have cover toward <paramref name="enemyFace"/> (<see cref="Covered"/>) and a
    /// peek cell <see cref="PeekStep"/> or <see cref="PeekStepFar"/> m to one side, walkable from the spot, with an open view (<see cref="OpenView"/>). <paramref name="excluded"/> drops cells
    /// (the enemy's no-loiter zone). Built once per side and graph off the frame loop.
    /// </summary>
    public static List<BotCoverSpot> Spots(NavGraph graph, CollisionWorld world, IReadOnlyList<(V3 Centre, float Radius)> areas, V3 enemyFace, float eye,
        Func<V3, bool>? excluded = null, CancellationToken cancel = default)
    {
        var spots = new List<BotCoverSpot>();
        var seen = new HashSet<(int, int, int)>();
        for (int n = 0; n < graph.NodeCount; n++)
        {
            if ((n & 4095) == 0) cancel.ThrowIfCancellationRequested();
            var p = graph.Position(n);
            bool inside = false;
            foreach (var (c, r) in areas) if (Flat(p, c) <= r && MathF.Abs(p.Z - c.Z) <= 6f) { inside = true; break; }
            if (!inside) continue;
            var key = ((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z / 2f));
            if (seen.Contains(key)) continue;   // one spot per metre of floor (the first cell of it that qualifies)
            if (excluded?.Invoke(p) == true) continue;
            var face = new N2(enemyFace.X - p.X, enemyFace.Y - p.Y);
            if (face.LengthSquared() < 4f) continue;
            face = N2.Normalize(face);
            if (!Covered(world, p, face)) continue;
            var side = new N2(face.Y, -face.X);
            V3? peek = null;
            foreach (float step in new[] { PeekStep, PeekStepFar })
            {
                foreach (int s in new[] { 1, -1 })
                {
                    var offset = side * (s * step);
                    if (!graph.CanWalk(p, offset)) continue;
                    int m = graph.Nearest(new V3(p.X + offset.X, p.Y + offset.Y, p.Z), 0.6f, 1f);
                    if (m < 0) continue;
                    var q = graph.Position(m);
                    if (OpenView(world, q, face, eye)) { peek = q; break; }
                }
                if (peek is not null) break;
            }
            if (peek is { } pk) { spots.Add(new BotCoverSpot(p, pk, face)); seen.Add(key); }
        }
        return spots;
    }

    /// <summary>
    /// The cover spot for a pause (index into <paramref name="spots"/>, -1 for none): within <paramref name="reach"/> m of <paramref name="me"/> (and <see cref="PauseRise"/> m of its height)
    /// and <paramref name="areaRadius"/> m of <paramref name="anchor"/>, not <paramref name="avoid"/> (the last pause's) and not within 2.5 m of a teammate; nearest first, with a small
    /// seeded spread (<paramref name="seed"/>, <paramref name="draw"/>) so a side's bots take different boxes. With <paramref name="toward"/> (the chase's enemy) only spots whose cover
    /// faces it (<see cref="FacesToward"/>). <paramref name="accept"/> (the chase: the spot is <see cref="Covered"/> toward the chased enemy itself) is asked last.
    /// </summary>
    public static int PickSpot(IReadOnlyList<BotCoverSpot> spots, V3 me, V3 anchor, float areaRadius, float reach, int seed, int draw, V3? avoid, IReadOnlyList<V3> mates, V3? toward = null,
        Func<BotCoverSpot, bool>? accept = null)
    {
        int best = -1;
        float bestScore = float.MaxValue;
        var rng = new Random(seed * 7919 + draw * 104729 + 3);
        for (int i = 0; i < spots.Count; i++)
        {
            var s = spots[i].Spot;
            float d = Flat(s, me);
            if (d > reach || MathF.Abs(s.Z - me.Z) > PauseRise || Flat(s, anchor) > areaRadius) continue;
            if (avoid is { } a && Flat(a, s) < 3f) continue;
            if (toward is { } t && !FacesToward(spots[i], t)) continue;
            bool taken = false;
            foreach (var m in mates) if (Flat(m, s) < 2.5f) { taken = true; break; }
            if (taken) continue;
            float score = d + (float)rng.NextDouble() * 6f;
            if (score >= bestScore) continue;
            if (accept is not null && !accept(spots[i])) continue;   // the costly test (rays) last, only for a spot that would win
            bestScore = score; best = i;
        }
        return best;
    }

    /// <summary>Whether <paramref name="spot"/>'s cover faces <paramref name="enemy"/> (the cosine at least <see cref="ChaseFaceDot"/>; true when the enemy stands on the spot).</summary>
    public static bool FacesToward(BotCoverSpot spot, V3 enemy)
    {
        var to = new N2(enemy.X - spot.Spot.X, enemy.Y - spot.Spot.Y);
        float len = to.Length();
        return len < 1e-3f || N2.Dot(spot.Face, to / len) >= ChaseFaceDot;
    }

    /// <summary>
    /// The patrol's points round the centre (owner: "around the center of the map"): the plan's centre holds (moved by <paramref name="shift"/>, the idle line) and its roam points within
    /// <see cref="PatrolRadius"/> m of the centre, outside the no-loiter zone, ordered by angle about the centre (so a loop goes round it).
    /// </summary>
    public static List<V3> PatrolPoints(BotMapPlan plan, Func<V3, V3>? shift)
    {
        var points = new List<V3>();
        foreach (var h in plan.CentreHolds) points.Add(shift is null ? h : shift(h));
        foreach (var r in plan.RoamPoints) if (Flat(r, plan.Centre) <= PatrolRadius) points.Add(r);
        points.RemoveAll(plan.InNoLoiterZone);
        var c = plan.Centre;
        points.Sort((a, b) => MathF.Atan2(a.Y - c.Y, a.X - c.X).CompareTo(MathF.Atan2(b.Y - c.Y, b.X - c.X)));
        for (int i = points.Count - 1; i > 0; i--) if (Flat(points[i], points[i - 1]) < 3f) points.RemoveAt(i);
        return points;
    }

    /// <summary>
    /// The hunt's goal into the enemy half when nobody was seen or heard: one of the plan's roam points, holds and lanes nearer <paramref name="enemyFace"/> than the centre is, and at least
    /// the no-loiter radius plus <see cref="HuntZoneMargin"/> m from it (never into the no-loiter zone); drawn by <paramref name="rng"/>. Null when none qualifies.
    /// </summary>
    public static V3? EnemyHalfPoint(BotMapPlan plan, V3 enemyFace, Random rng)
    {
        float centreToEnemy = Flat(plan.Centre, enemyFace);
        var options = new List<V3>();
        foreach (var list in new[] { plan.RoamPoints, plan.CentreHolds, plan.Lanes })
            foreach (var p in list)
                if (Flat(p, enemyFace) < centreToEnemy && Flat(p, enemyFace) >= BotMapPlan.NoLoiterRadius + HuntZoneMargin && !plan.InNoLoiterZone(p)
                    && (plan.EnemyDoor is not { } door || Flat(p, door) >= BotMapPlan.NoLoiterRadius + HuntZoneMargin))
                    options.Add(p);
        return options.Count == 0 ? null : options[rng.Next(options.Count)];
    }

    /// <summary>
    /// A hunt toward <paramref name="seen"/> (an enemy's last seen or heard position) kept out of the no-loiter zone: pulled back along the line from <paramref name="enemyFace"/> to the
    /// no-loiter radius plus <see cref="HuntZoneMargin"/> m when nearer.
    /// </summary>
    public static V3 KeepOutOfZone(V3 seen, V3 enemyFace)
    {
        float keep = BotMapPlan.NoLoiterRadius + HuntZoneMargin;
        var away = new N2(seen.X - enemyFace.X, seen.Y - enemyFace.Y);
        float d = away.Length();
        if (d >= keep) return seen;
        away = d < 1e-3f ? new N2(0, 1) : away / d;
        return new V3(enemyFace.X + away.X * keep, enemyFace.Y + away.Y * keep, seen.Z);
    }
}

/// <summary>A cover spot (<see cref="BotIdleRules.Spots"/>): where the bot pauses, the cell it peeks from and the way it faces (toward the enemy side).</summary>
public readonly record struct BotCoverSpot(V3 Spot, V3 Peek, N2 Face);

/// <summary>What an idle bot does (<see cref="BotIdleCycle"/>).</summary>
public enum BotIdleDoing { Patrol, Hunt, Assist, Pause }

/// <summary>
/// One bot's idle cycle (bot rollback R3; ours): moving stretches (<see cref="BotIdleRules.Mix"/>) between cover pauses of <see cref="BotIdleRules.PauseMin"/> to
/// <see cref="BotIdleRules.PauseMax"/> s with <see cref="BotIdleRules.PeeksMin"/> to <see cref="BotIdleRules.PeeksMax"/> peeks, and each move's kind (patrol, hunt, assist). Seeded per bot
/// (the player id), so a run repeats for the same inputs.
/// </summary>
public sealed class BotIdleCycle(int seed)
{
    readonly Random _rng = new(seed * 31 + 7);
    double _moveUntil = double.NaN, _pauseStart, _pauseEnd;
    readonly List<double> _peekAt = new();
    int _patrolIndex = -1, _patrolDir;

    /// <summary>The current activity.</summary>
    public BotIdleDoing Doing { get; private set; } = BotIdleDoing.Patrol;
    /// <summary>Counts for the log.</summary>
    public int Pauses { get; private set; }
    public int PatrolLegs { get; private set; }
    public int HuntLegs { get; private set; }
    public int AssistLegs { get; private set; }
    /// <summary>The seeded draw stream (the brain's hunt picks use it too, so the cycle stays one deterministic sequence).</summary>
    public Random Rng => _rng;

    /// <summary>Starts a moving stretch at <paramref name="now"/> (a new life, a fight just ended, the area changed).</summary>
    public void Reset(double now, (double MoveMin, double MoveMax, double HuntShare) mix)
    {
        _moveUntil = now + mix.MoveMin + _rng.NextDouble() * (mix.MoveMax - mix.MoveMin);
        if (Doing == BotIdleDoing.Pause) Doing = BotIdleDoing.Patrol;
        _peekAt.Clear();
    }

    /// <summary>Whether the moving stretch is over (a pause is due); false before the first <see cref="Reset"/>.</summary>
    public bool PauseDue(double now) => Doing != BotIdleDoing.Pause && !double.IsNaN(_moveUntil) && now >= _moveUntil;

    /// <summary>No cover spot for the due pause: the stretch goes on <paramref name="seconds"/> more before the next try.</summary>
    public void PostponePause(double now, double seconds) => _moveUntil = now + seconds;

    /// <summary>The bot reached its cover spot: the pause runs from <paramref name="now"/> for 3-6 s with 1-2 peeks spread through it.</summary>
    public void BeginPause(double now)
    {
        Doing = BotIdleDoing.Pause;
        Pauses++;
        _pauseStart = now;
        _pauseEnd = now + BotIdleRules.PauseMin + _rng.NextDouble() * (BotIdleRules.PauseMax - BotIdleRules.PauseMin);
        int peeks = _rng.Next(BotIdleRules.PeeksMin, BotIdleRules.PeeksMax + 1);
        _peekAt.Clear();
        _peekAt.AddRange(PeekTimes(_pauseStart, _pauseEnd, peeks));
    }

    /// <summary>
    /// The peeks' start times for a pause from <paramref name="start"/> to <paramref name="end"/> (s): one in the middle, or two (<see cref="BotIdleRules.PeekEdge"/> s from each end) when
    /// the pause leaves <see cref="BotIdleRules.PeekGap"/> s in cover between them, else one.
    /// </summary>
    public static List<double> PeekTimes(double start, double end, int peeks)
    {
        double span = end - start;
        if (peeks >= 2 && span - 2 * BotIdleRules.PeekEdge - 2 * BotIdleRules.PeekOut >= BotIdleRules.PeekGap)
            return [start + BotIdleRules.PeekEdge, end - BotIdleRules.PeekEdge - BotIdleRules.PeekOut];
        return peeks <= 0 ? [] : [start + span / 2 - BotIdleRules.PeekOut / 2];
    }

    /// <summary>Whether the pause is over at <paramref name="now"/>.</summary>
    public bool PauseOver(double now) => Doing == BotIdleDoing.Pause && now >= _pauseEnd;

    /// <summary>Whether the bot is leaning out on a peek at <paramref name="now"/> (in a pause).</summary>
    public bool Peeking(double now)
    {
        if (Doing != BotIdleDoing.Pause) return false;
        foreach (var t in _peekAt) if (now >= t && now < t + BotIdleRules.PeekOut) return true;
        return false;
    }

    /// <summary>The peeks of the current pause (for tests and the log).</summary>
    public int PeeksPlanned => _peekAt.Count;
    /// <summary>The current pause's length (s).</summary>
    public double PauseLength => _pauseEnd - _pauseStart;

    /// <summary>
    /// The next move's kind: assist when a teammate needs it (<paramref name="assist"/>), else a hunt with chance <paramref name="huntShare"/> (raised by 0.3 when an enemy was seen or
    /// heard lately, <paramref name="huntKnown"/>), else a patrol leg.
    /// </summary>
    public BotIdleDoing NextMove(bool assist, bool huntKnown, double huntShare)
    {
        double roll = _rng.NextDouble();
        Doing = assist ? BotIdleDoing.Assist : roll < huntShare + (huntKnown ? 0.3 : 0.0) ? BotIdleDoing.Hunt : BotIdleDoing.Patrol;
        if (Doing == BotIdleDoing.Assist) AssistLegs++; else if (Doing == BotIdleDoing.Hunt) HuntLegs++; else PatrolLegs++;
        return Doing;
    }

    /// <summary>A hunt or assist found no goal and patrols instead: the counts follow.</summary>
    public void CountFallback(BotIdleDoing wanted)
    {
        if (wanted == BotIdleDoing.Hunt) HuntLegs--; else if (wanted == BotIdleDoing.Assist) AssistLegs--; else return;
        PatrolLegs++;
        Doing = BotIdleDoing.Patrol;
    }

    /// <summary>A new area: the next patrol leg starts the loop again at its start.</summary>
    public void RestartPatrol() => _patrolIndex = -1;

    /// <summary>
    /// The next patrol point's index in a loop of <paramref name="count"/> (each bot its own line, owner: "patrol"): starts at <paramref name="start"/>, goes round in a seeded direction
    /// with a stride of 1 or 2 points, and turns round now and then (1 in 5 legs).
    /// </summary>
    public int NextPatrol(int count, int start)
    {
        if (count <= 0) return -1;
        if (_patrolIndex < 0 || _patrolIndex >= count) { _patrolDir = (seed & 1) == 0 ? 1 : -1; _patrolIndex = ((start % count) + count) % count; return _patrolIndex; }
        if (_rng.Next(5) == 0) _patrolDir = -_patrolDir;
        int stride = count > 3 ? 1 + _rng.Next(2) : 1;
        _patrolIndex = (((_patrolIndex + _patrolDir * stride) % count) + count) % count;
        return _patrolIndex;
    }

    /// <summary>A uniform draw in [<paramref name="min"/>, <paramref name="max"/>).</summary>
    public double Draw(double min, double max) => min + _rng.NextDouble() * (max - min);
}

/// <summary>
/// The still guard's clock (bot rollback R3, owner card: never more than ~1 s still in the open; R3 repair round 1): decides per tick whether the guard steps a still bot sideways.
/// <list type="bullet">
/// <item>Only a bot told to stand: when the scripted input already moves (a walk into a block, the navigation's recovery steps), the navigation's own stuck handling runs and the guard
/// stays out (it broke the stuck runs and replaced the recovery steps, so blocked spawn exits lasted longer).</item>
/// <item>No stale clock: a tick the guard was not asked about (a fight, a pause, a brace, a walk elsewhere), or an exempt one (a braced heavy bolter, a jump), clears it.</item>
/// </list>
/// Engine-free, so the rules are tested without a brain.
/// </summary>
public sealed class BotStillTimer
{
    /// <summary>Seconds without a call after which the clock counts as interrupted (more than a few input ticks).</summary>
    public const double CallGap = 0.15;
    /// <summary>Seconds a guard's sideways shuffle lasts (ours).</summary>
    public const double ShuffleSeconds = 1.0;

    double _since = double.NaN, _guardUntil = double.NegativeInfinity, _lastCall = double.NegativeInfinity;

    /// <summary>Guards fired so far.</summary>
    public int Fired { get; private set; }
    /// <summary>Whether a guard shuffle runs at <paramref name="now"/>.</summary>
    public bool Shuffling(double now) => now < _guardUntil;

    /// <summary>Clears the clock and any shuffle (a fight saw an enemy, a new life).</summary>
    public void Reset() { _since = double.NaN; _guardUntil = double.NegativeInfinity; }

    /// <summary>
    /// One tick at <paramref name="now"/>: true when the bot shuffles instead of its input. <paramref name="moving"/>: the body moves (0.4 m/s or more, or airborne);
    /// <paramref name="inputMoves"/>: the scripted input has a move; <paramref name="exempt"/>: an enemy in sight, a brace, a jump; <paramref name="covered"/>: asked only once the bot
    /// has stood <see cref="BotIdleRules.OpenStillGuard"/> s, whether geometry hides it toward the enemy side.
    /// </summary>
    public bool Step(double now, bool moving, bool inputMoves, bool exempt, Func<bool> covered)
    {
        if (now - _lastCall > CallGap) Reset();
        _lastCall = now;
        if (exempt || inputMoves) { Reset(); return false; }
        if (now < _guardUntil) return true;
        if (moving) { _since = double.NaN; return false; }
        if (double.IsNaN(_since)) _since = now;
        if (now - _since < BotIdleRules.OpenStillGuard || covered()) return false;
        _since = double.NaN;
        _guardUntil = now + ShuffleSeconds;
        Fired++;
        return true;
    }
}

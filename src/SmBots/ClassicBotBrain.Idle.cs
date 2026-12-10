using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SmNet;
using SmSim;
using N2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// Bot rollback R3, idle behaviour (owner 2026-12-06: "i see the bots sometimes just standing in the center of the map still when there is no one to fight. they need to take cover
/// behind boxes and peek out occasionally to check for enemies, around the center of the map, but never just standing out in the open still. they need to always move around and
/// patrol/hunt/assist their teammates."; cards "Mostly moving", Seize cappers "may stand", heavy bolter "brace only on a target"). Test script, **ours**; rules and values in
/// <see cref="BotIdleRules"/> and <see cref="BotIdleCycle"/>. Classic PvP strategy on an <c>mp_</c> map only (the Warfront retainers and Musou Mode's bot never get here):
/// <list type="bullet">
/// <item>nobody to chase (every living enemy in or near its spawn, or none alive): the old hold-and-roam cycle at the centre gives way to moving stretches (patrol loops round the centre
/// through the centre holds, moved by the idle line, and the near roam points; hunts toward the enemy last seen or heard, else into the enemy half outside the no-loiter zone; assists to a
/// fighting teammate) between cover pauses behind real cover near the centre with peeks (<see cref="BotIdleCentreInput"/>);</item>
/// <item>Seize Ground: a cover or push bot at its support spot does the same round the spot (<see cref="BotSupportIdleInput"/>); a capper shuffles and uses cover inside the point, and
/// may stand (<see cref="BotCapperIdleInput"/>);</item>
/// <item>a still bot in the open with no enemy in sight is stepped sideways after <see cref="BotIdleRules.OpenStillGuard"/> s (<see cref="BotStillGuard"/>; the chase, the idle walks, the
/// Seize walk, an uncovered vantage hold);</item>
/// <item>the heavy bolter leaves its brace 1 s after its last target and no longer stands to face a heard enemy (it hunts toward it).</item>
/// </list>
/// The bot log gains an idle classification every 10 s ("idle stats:"). <c>--bot-old-idle</c> restores 509f9a57's idle behaviour (the classification still runs).
/// </summary>
public sealed partial class ClassicBotBrain
{
    bool? _botOldIdle;
    /// <summary><c>--bot-old-idle</c> (restore switch): the idle behaviour of 509f9a57 (centre hold and roam, still support spots, heard-enemy hold, 1.5 s brace exit).</summary>
    bool BotOldIdle => _botOldIdle ??= CmdFlag("bot-old-idle");
    /// <summary>Test seam: the idle behaviour on any map (the tests' maps are not <c>mp_</c>).</summary>
    internal bool IdleOverride { get; set; }
    /// <summary>Whether the R3 idle behaviour runs: the Classic strategy on a Classic PvP map (or a test's override), not with <c>--bot-old-idle</c>.</summary>
    internal bool IdleOn => !BotOldIdle && _strategy is ClassicBotStrategy && (OnClassicMap || IdleOverride);

    BotIdleCycle? _idleCycle;
    BotIdleCycle IdleCycle => _idleCycle ??= new BotIdleCycle(BotSeed * 7919 + 101);
    (double MoveMin, double MoveMax, double HuntShare) IdleMix => BotIdleRules.Mix(ProfilesOn ? Profile.Line : null);

    /// <summary>The idle area the cycle runs in (centre, a support spot, a capped point; <see cref="BotIdleArea"/>).</summary>
    readonly record struct IdleArea(int Key, V3 Anchor, float SpotRadius, IReadOnlyList<V3> Loop, int LoopStart, bool Hunts, bool Assists, bool MayStand,
        (double MoveMin, double MoveMax, double HuntShare) Mix, V3 Face, string Name, float Arrive = BotIdleRules.ArriveRadius, bool FaceArea = false);

    int _idleAreaKey = int.MinValue;
    bool _idleInterrupted = true;
    V3? _idleGoal;
    double _idleLegSince, _idleLastTick = double.NegativeInfinity;
    string _idleLegWhat = "";
    BotCoverSpot? _idleSpot;
    bool _idleSpotWalk;
    double _idleSpotSince;
    V3? _idleLastSpot;
    int _idleSpotDraws;
    V3? _idleSeenAt;
    double _idleSeenTime = double.NegativeInfinity;
    readonly BotStillTimer _stillTimer = new();
    double _shuffleTurnAt = double.NegativeInfinity;
    int _shuffleSide = 1;

    /// <summary>What the idle code made the bot do this tick (the classification; reset every tick).</summary>
    enum IdleState { None, Move, Pause, Peek, CapperStand, Guard }
    IdleState _idleState;
    /// <summary>Whether a fight target was found this tick (<see cref="BotFightTarget"/>).</summary>
    bool _botSawEnemy;

    /// <summary>Test seams: the cycle, the current pause spot and the cover spots.</summary>
    internal BotIdleCycle? IdleCycleNow => _idleCycle;
    internal BotCoverSpot? IdleSpotNow => _idleSpot;
    internal IReadOnlyList<BotCoverSpot>? IdleSpotsNow => _idleSpots;

    /// <summary>Per tick at the top of <see cref="BotInput"/>.</summary>
    void BotIdleTickStart() { _idleState = IdleState.None; _idleCtx = IdleCtx.None; _botSawEnemy = false; }

    /// <summary>Which idle cycle ran this tick (the classification's split; R3 repair): the centre lull, the chase near the centre, a Seize support spot, a Seize capper.</summary>
    enum IdleCtx { None, Lull, Chase, Support, Capper }
    IdleCtx _idleCtx;
    readonly double[] _ctxTime = new double[5], _ctxPause = new double[5];

    /// <summary>The fight saw <paramref name="enemy"/>: the hunt's memory, and the idle cycle starts again after the fight.</summary>
    void BotIdleSaw(PlayerState enemy)
    {
        _botSawEnemy = true;
        _idleSeenAt = enemy.Position; _idleSeenTime = _connectedFor;
        _idleInterrupted = true;
        _stillTimer.Reset();   // R3 repair: no still clock carried out of a fight
    }

    // ---- cover spots (one build per side's plan) ----

    List<BotCoverSpot>? _idleSpots;
    Task<List<BotCoverSpot>>? _idleSpotsTask;
    BotMapPlan? _idleSpotsPlan;

    /// <summary>The side's cover spots (<see cref="BotIdleRules.Spots"/>) once built for <paramref name="plan"/>; empty before.</summary>
    IReadOnlyList<BotCoverSpot> IdleSpots(BotMapPlan plan)
    {
        if (!ReferenceEquals(plan, _idleSpotsPlan))
        {
            _idleSpotsPlan = plan; _idleSpots = null; _idleSpotsTask = null;
            if (_nav is { } graph && _client?.Collision is { } world && _navCurrent is { } slot)
            {
                var areas = new List<(V3, float)> { (plan.Centre, BotIdleRules.CentreCoverRadius) };
                if (_world.SeizeLayout is { } layout) foreach (var p in layout.Points) areas.Add((p.Center, p.Radius + BotIdleRules.PointCoverMargin));
                var face = plan.EnemyDoor ?? plan.EnemyStart;
                float eye = _config?.EyeHeight ?? 1.7f;
                var cancel = _navCancel.Token;
                _idleSpotsTask = MapJob($"idle cover {slot.Key}", () => BotIdleRules.Spots(graph, world, areas, face, eye, plan.InNoLoiterZone, cancel), cancel);
            }
        }
        if (_idleSpots is null && _idleSpotsTask is { IsCompleted: true } task)
        {
            _idleSpotsTask = null;
            _idleSpots = task.IsCompletedSuccessfully ? task.Result : new List<BotCoverSpot>();
            GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} idle cover spots: {_idleSpots.Count}{(task.IsCompletedSuccessfully ? "" : $" (failed: {task.Exception?.GetBaseException().Message})")}");
        }
        return _idleSpots ?? (IReadOnlyList<BotCoverSpot>)Array.Empty<BotCoverSpot>();
    }

    // ---- the areas ----

    BotMapPlan? _patrolPlan;
    List<V3> _patrolPoints = new();

    /// <summary>The way an idle bot watches: the enemy last seen or heard (fresh), else the enemy's door or start area, else the map's named enemy start.</summary>
    V3 IdleFace(PlayerState me, BotMapPlan? plan)
    {
        if (_idleSeenAt is { } seen && _connectedFor - _idleSeenTime <= BotIdleRules.HuntMemory) return seen;
        if (plan is not null) return plan.EnemyDoor ?? plan.EnemyStart;
        return BotEnemySide(me) ?? me.Position + new V3(0, 10, 0);
    }

    /// <summary>
    /// Nobody to chase (from <see cref="BotIdleInput"/>, replacing the centre hold and roam): the centre area (patrol loop, hunts, assists, cover pauses near the centre). Null without a
    /// plan or a loop (the old walk to the centre runs then).
    /// </summary>
    PlayerInput? BotIdleCentreInput(PlayerState me, uint tick, BotMapPlan plan)
    {
        if (!ReferenceEquals(plan, _patrolPlan)) { _patrolPlan = plan; _patrolPoints = BotIdleRules.PatrolPoints(plan, BotForwardHold(plan)); }
        if (_patrolPoints.Count == 0) return null;
        var area = new IdleArea(1, plan.Centre, BotIdleRules.PatrolRadius + 5f, _patrolPoints, BotMapPlan.Spread(BotRank(me), _patrolPoints.Count), true, true, false, IdleMix,
            IdleFace(me, plan), "centre");
        return BotIdleArea(me, tick, area, plan);
    }

    readonly Dictionary<(int Key, V3 At), List<V3>> _idleLoops = new();
    NavGraph? _idleLoopsGraph;

    /// <summary>A loop of four graph cells <paramref name="radius"/> m round <paramref name="at"/> (snapped; cells in the no-loiter zone left out); the point itself when none snaps.</summary>
    List<V3> IdleLoopRound(int key, V3 at, float radius, Func<V3, bool>? keep = null)
    {
        if (!ReferenceEquals(_nav, _idleLoopsGraph)) { _idleLoopsGraph = _nav; _idleLoops.Clear(); }
        if (_idleLoops.TryGetValue((key, at), out var loop)) return loop;
        loop = new List<V3>();
        var plan = Plan;
        for (int k = 0; k < 4; k++)
        {
            float a = k * MathF.PI / 2f + 0.4f;
            var want = new V3(at.X + MathF.Cos(a) * radius, at.Y + MathF.Sin(a) * radius, at.Z);
            if (_nav is { } graph && graph.Nearest(want, 2.5f, 2.5f) is var n and >= 0)
            {
                var p = graph.Position(n);
                if (plan?.InNoLoiterZone(p) == true || keep?.Invoke(p) == false) continue;
                loop.Add(p);
            }
        }
        if (loop.Count == 0) loop.Add(at);
        _idleLoops[(key, at)] = loop;
        return loop;
    }

    /// <summary>
    /// Seize Ground, a cover or push bot at its support spot with nothing in sight (owner card: "cover and push bots follow the same no-standing-in-the-open rule"): cover pauses and short
    /// loops within <see cref="BotIdleRules.SupportReach"/> m of the spot, facing the enemy's side.
    /// </summary>
    PlayerInput BotSupportIdleInput(PlayerState me, uint tick, int point, BotSeizeSync.Job job, int slot, V3 stand)
    {
        var plan = Plan;
        int key = 1000 + point * 100 + (int)job * 10 + slot;
        var area = new IdleArea(key, stand, BotIdleRules.SupportReach, IdleLoopRound(key, stand, BotIdleRules.SupportLoop), 0, false, false, false, IdleMix,
            plan is null ? BotEnemySide(me) ?? IdleFace(me, null) : IdleFace(me, plan), $"{job.ToString().ToLowerInvariant()} spot {PointLetter(point)}", 2f);
        return BotIdleArea(me, tick, area, plan) ?? BotShuffle(me, tick, stand, 2f);
    }

    /// <summary>Whether the bot is in its support area (arrived once, within <see cref="BotIdleRules.SupportReach"/> + 2 m of the spot), so the Seize walk does not pull it back.</summary>
    bool BotInSupportArea(int point, BotSeizeSync.Job job, int slot, float toStand) =>
        IdleOn && _idleAreaKey == 1000 + point * 100 + (int)job * 10 + slot && toStand <= BotIdleRules.SupportReach + 2f;

    /// <summary>
    /// Seize Ground, a capper inside its point with nothing in sight (owner card: "capturers stay inside the point but shuffle and use any cover there ... cappers in seize ground may
    /// stand"): short moves round a loop inside the point and pauses (behind a cover spot inside it, else standing where it is, which the owner allows).
    /// </summary>
    PlayerInput BotCapperIdleInput(PlayerState me, uint tick, int point, ControlPointInfo goal, V3 stand)
    {
        // bot-busy-1210 (owner: a capper stays inside and A/D strafes facing the likely enemy approach; no standing, no circles): the busy strafe (ClassicBotBrain.Busy.cs).
        if (BusyMovesOn) return BotBusyCapperInput(me, tick, point, goal, stand);
        var plan = Plan;
        int key = 2000 + point;
        var centre = new V3(goal.Center.X, goal.Center.Y, stand.Z);
        float inside = goal.Radius * BotPointInside;
        var loop = IdleLoopRound(key, centre, inside * 0.6f, p => Flat(p, goal.Center) <= inside * 0.9f);
        var area = new IdleArea(key, centre, inside * 0.85f, loop, 0, false, false, true, (4.0, 7.0, 0.0), IdleFace(me, plan), $"point {PointLetter(point)}", 1f);
        return BotIdleArea(me, tick, area, plan) ?? new PlayerInput(tick, 0f, 0f, _yaw, InputButtons.None, 0f);
    }

    // ---- the cycle ----

    /// <summary>
    /// The idle cycle in <paramref name="area"/>: a cover pause when its moving stretch is over (walk to a cover spot, pause 3-6 s facing the enemy side, 1-2 peeks out to the side and back),
    /// else the current move leg (patrol, hunt or assist), every walk under the still guard. Null when the area has no loop.
    /// </summary>
    PlayerInput? BotIdleArea(PlayerState me, uint tick, IdleArea area, BotMapPlan? plan)
    {
        if (area.Loop.Count == 0) return null;
        _idleCtx = area.Key >= 2000 ? IdleCtx.Capper : area.Key >= 1000 ? IdleCtx.Support : IdleCtx.Lull;
        double now = _connectedFor;
        var cycle = IdleCycle;
        if (now - _idleLastTick > 1.0) _idleInterrupted = true;   // back from a chase, a walk to a point or a retreat: a fresh stretch, no stale goal
        _idleLastTick = now;
        if (area.Key != _idleAreaKey || _idleInterrupted)
        {
            bool newArea = area.Key != _idleAreaKey;
            if (newArea) cycle.RestartPatrol();
            _idleAreaKey = area.Key; _idleInterrupted = false;
            // A lull after a fight or a chase is often short: its first stretch is 3 s to the mix's shortest, so short lulls see cover pauses too; later stretches follow the mix.
            cycle.Reset(now, newArea ? area.Mix : (Math.Min(3.0, area.Mix.MoveMin), area.Mix.MoveMin, area.Mix.HuntShare));
            _idleGoal = null; _idleSpot = null; _idleSpotWalk = false;
        }
        if (BotIdlePauseStep(me, tick, area, plan, null) is { } paused) return paused;
        // The move leg.
        if (_idleGoal is { } reached && (Flat(me.Position, reached) <= area.Arrive || now - _idleLegSince > BotIdleRules.LegTimeout || IdleWalkStuck())) _idleGoal = null;
        if (_idleGoal is null) BotIdleNextLeg(me, area, plan);
        var goal = _idleGoal ?? area.Anchor;
        _idleState = IdleState.Move;
        _botNote = $"idle ({area.Name}): {_idleLegWhat} {Flat(me.Position, goal):F0} m";
        return BotStillGuard(me, tick, BotIdleWalk(me, tick, goal, $"idle {_idleLegWhat}", true), area.Anchor);
    }

    /// <summary>
    /// The chase near the centre (bot rollback R3): Annihilation chases any enemy outside its spawn area at any range, so a chase is most of the time a bot has with no enemy in sight.
    /// Within <see cref="BotIdleRules.ChaseCentreRadius"/> m of the centre (owner: "take cover behind boxes and peek out occasionally to check for enemies, around the center of the map")
    /// the centre's cycle runs on: its cover pauses come due on the same clock (card "Mostly moving": about a quarter of the time), at a spot whose cover faces the chased enemy, and the
    /// chase is the moving part. Not for a bot in its side's team push or retreating (the push, the post, the vantage and the lane leg return before the chase). Null: chase on.
    /// </summary>
    PlayerInput? BotChasePauseInput(PlayerState me, uint tick, PlayerState enemy)
    {
        if (!IdleOn || Plan is not { } plan || BotRetreating || BotTeamPush(me)) return null;
        bool pausing = _idleAreaKey == 1 && _idleSpot is not null;
        if (Flat(me.Position, plan.Centre) > BotIdleRules.ChaseCentreRadius + (pausing ? 5f : 0f)) return null;
        if (!ReferenceEquals(plan, _patrolPlan)) { _patrolPlan = plan; _patrolPoints = BotIdleRules.PatrolPoints(plan, BotForwardHold(plan)); }
        _idleCtx = IdleCtx.Chase;
        var area = new IdleArea(1, plan.Centre, BotIdleRules.ChaseCentreRadius + 5f, _patrolPoints, BotMapPlan.Spread(BotRank(me), Math.Max(_patrolPoints.Count, 1)), true, true, false,
            IdleMix, enemy.Position, "chase centre", FaceArea: true);
        double now = _connectedFor;
        var cycle = IdleCycle;
        if (area.Key != _idleAreaKey)
        {
            cycle.RestartPatrol(); _idleAreaKey = area.Key; _idleSpot = null; _idleSpotWalk = false;
            if (cycle.Doing == BotIdleDoing.Pause) cycle.Reset(now, area.Mix);   // R3 repair: a pause left behind elsewhere (a capper's) must not block the chase's pauses
        }
        // A fight (or time away from the centre) drops a pause under way but keeps the stretch's clock: fights come more often than a whole stretch, so a clock reset by
        // each one would never bring a pause due (the first R3 runs: no chase pause in 4 minutes).
        if (_idleInterrupted || now - _idleLastTick > 1.0)
        {
            if (_idleSpot is not null || cycle.Doing == BotIdleDoing.Pause) { _idleSpot = null; _idleSpotWalk = false; cycle.Reset(now, area.Mix); }
            _idleInterrupted = false;
        }
        double dt = Math.Clamp(now - _chaseClockTick, 0.0, 0.25);
        _chaseClockTick = now; _idleLastTick = now;
        // The stretch counts chase time near the centre with no enemy in sight (not the fights, not time elsewhere); a new one is drawn when a pause begins.
        if (double.IsNaN(_chaseStretchLeft) || cycle.Pauses != _chasePausesSeen) { _chaseStretchLeft = cycle.Draw(area.Mix.MoveMin, area.Mix.MoveMax); _chasePausesSeen = cycle.Pauses; }
        if (_idleSpot is null) { _chaseStretchLeft -= dt; cycle.PostponePause(now, Math.Max(0.0, _chaseStretchLeft)); }
        _idleGoal = null;   // the lull after the chase picks a fresh leg
        var paused = BotIdlePauseStep(me, tick, area, plan, enemy.Position);
        if (paused is null && _idleSpot is null && _chaseStretchLeft <= 0) _chaseStretchLeft = 2.5;   // no spot facing the enemy in reach: the chase goes on 2.5 s, then tries again
        return paused;
    }

    double _chaseStretchLeft = double.NaN, _chaseClockTick = double.NegativeInfinity;
    int _chasePausesSeen = -1;

    /// <summary>
    /// The pause part of the cycle in <paramref name="area"/>: the walk to the cover spot, the pause with its peeks, and a due pause's pick (with <paramref name="toward"/>, the chase's
    /// enemy, only spots facing it). Null when no pause runs (the move leg or the chase goes on).
    /// </summary>
    PlayerInput? BotIdlePauseStep(PlayerState me, uint tick, IdleArea area, BotMapPlan? plan, V3? toward)
    {
        double now = _connectedFor;
        var cycle = IdleCycle;
        for (int pass = 0; pass < 2; pass++)
        {
            if (BotIdleSpotStep(me, tick, area, cycle, now) is { } held) return held;
            if (pass > 0 || !cycle.PauseDue(now)) return null;
            // A pause is due: the nearest free cover spot in reach, else (a capper) a pause where it stands, else the stretch goes on.
            var spots = plan is null ? (IReadOnlyList<BotCoverSpot>)Array.Empty<BotCoverSpot>() : IdleSpots(plan);
            var mates = _lastOthers.Where(o => o.Alive && o.Team == me.Team && o.PlayerId != me.PlayerId).Select(o => o.Position).ToList();
            mates.AddRange(_idleBadSpots);   // spots this bot got stuck walking to are skipped like a teammate's
            // R3 repair: a chase pause's spot must hide the bot from the chased enemy itself, not only from the enemy's door (the spot's own bearing).
            Func<BotCoverSpot, bool>? accept = toward is { } chased && _client?.Collision is { } world
                ? s => BotIdleRules.Covered(world, s.Spot, new N2(chased.X - s.Spot.X, chased.Y - s.Spot.Y))
                : null;
            int pick = BotIdleRules.PickSpot(spots, me.Position, area.Anchor, area.SpotRadius, BotIdleRules.PauseReach, BotSeed, ++_idleSpotDraws, _idleLastSpot, mates, toward, accept);
            if (pick >= 0) { _idleSpot = spots[pick]; _idleSpotWalk = true; _idleSpotSince = now; IdleWalkBegin(); continue; }
            if (area.MayStand)
            {
                var dir = new N2(area.Face.X - me.Position.X, area.Face.Y - me.Position.Y);
                _idleSpot = new BotCoverSpot(me.Position, me.Position, dir.LengthSquared() > 1e-4f ? N2.Normalize(dir) : new N2(0, 1));
                _idleSpotWalk = false;
                cycle.BeginPause(now);
                return BotPauseInput(me, tick, _idleSpot.Value, area);
            }
            cycle.PostponePause(now, 2.5);
            return null;
        }
        return null;
    }

    /// <summary>The current pause spot's step: the walk to it, then the hold and peeks; null when there is none or the pause just ended (a new moving stretch starts).</summary>
    PlayerInput? BotIdleSpotStep(PlayerState me, uint tick, IdleArea area, BotIdleCycle cycle, double now)
    {
        if (_idleSpot is { } spot)
        {
            if (_idleSpotWalk)
            {
                if (Flat(me.Position, spot.Spot) <= BotIdleRules.SpotArrive && MathF.Abs(me.Position.Z - spot.Spot.Z) < 1.5f)
                {
                    _idleSpotWalk = false;
                    cycle.BeginPause(now);
                    NoteIdle($"{area.Name}: cover pause at {spot.Spot.X:F0},{spot.Spot.Y:F0},{spot.Spot.Z:F0} for {cycle.PauseLength:F1} s, {cycle.PeeksPlanned} peek(s)");
                }
                else if (now - _idleSpotSince > BotIdleRules.SpotWalkTimeout || IdleWalkStuck())
                {
                    NoteIdle($"{area.Name}: cover spot {spot.Spot.X:F0},{spot.Spot.Y:F0} not reached");
                    if (_idleBadSpots.Count >= 16) _idleBadSpots.RemoveAt(0);
                    _idleBadSpots.Add(spot.Spot);
                    _idleLastSpot = spot.Spot; _idleSpot = null; _idleSpotWalk = false;
                    cycle.PostponePause(now, 3.0);
                }
                else
                {
                    _idleState = IdleState.Move;
                    _botNote = $"idle ({area.Name}): to cover {Flat(me.Position, spot.Spot):F0} m";
                    return BotStillGuard(me, tick, BotIdleWalk(me, tick, spot.Spot, "cover pause", Flat(me.Position, spot.Spot) > 1.5f), spot.Spot);
                }
            }
            if (_idleSpot is { } held && !_idleSpotWalk)
            {
                if (!cycle.PauseOver(now)) return BotPauseInput(me, tick, held, area);
                _idleLastSpot = held.Spot; _idleSpot = null;
                cycle.Reset(now, area.Mix);
                _idleGoal = null;
            }
        }
        return null;
    }

    /// <summary>Chooses the next move leg (<see cref="BotIdleCycle.NextMove"/>) and its goal, snapped to the graph.</summary>
    void BotIdleNextLeg(PlayerState me, IdleArea area, BotMapPlan? plan)
    {
        var cycle = IdleCycle;
        PlayerState? mate = area.Assists ? BotAssistMate(me) : null;
        if (area.Hunts && ProfilesOn && BotHeard(me) is { } heard) { _idleSeenAt = heard.Position; _idleSeenTime = _connectedFor; }
        bool known = area.Hunts && _idleSeenAt is not null && _connectedFor - _idleSeenTime <= BotIdleRules.HuntMemory;
        var kind = cycle.NextMove(mate is not null, known, area.Hunts ? area.Mix.HuntShare : 0.0);
        V3? goal = null;
        string what = "";
        if (kind == BotIdleDoing.Assist && mate is { } m)
        {
            var toEnemy = new N2(area.Face.X - m.Position.X, area.Face.Y - m.Position.Y);
            toEnemy = toEnemy.LengthSquared() > 1e-4f ? N2.Normalize(toEnemy) : new N2(0, 1);
            float turn = (BotSeed & 1) == 0 ? 1.05f : -1.05f;   // 60 degrees to the bot's own side: beside the teammate, never on it
            var off = new N2(toEnemy.X * MathF.Cos(turn) - toEnemy.Y * MathF.Sin(turn), toEnemy.X * MathF.Sin(turn) + toEnemy.Y * MathF.Cos(turn)) * BotIdleRules.AssistStand;
            goal = BotIdleSnap(new V3(m.Position.X + off.X, m.Position.Y + off.Y, m.Position.Z), plan) ?? m.Position;
            what = $"assist P{m.PlayerId}";
        }
        else if (kind == BotIdleDoing.Hunt && plan is not null)
        {
            var face = plan.EnemyDoor ?? plan.EnemyStart;
            if (known && _idleSeenAt is { } seen)
            {
                var kept = BotIdleRules.KeepOutOfZone(BotIdleRules.KeepOutOfZone(seen, plan.EnemyStart), face);
                goal = BotIdleSnap(kept, plan);
                what = "hunt last seen";
            }
            if (goal is null && BotIdleRules.EnemyHalfPoint(plan, face, cycle.Rng) is { } half) { goal = BotIdleSnap(half, plan) ?? half; what = "hunt enemy half"; }
        }
        // bot-busy-1210 (owner: patrols cover the map, not only near the centre): a share of the centre's patrol legs go anywhere on the map (ClassicBotBrain.Busy.cs).
        if (goal is null && kind == BotIdleDoing.Patrol && area.Hunts && plan is not null && WidePatrolOn && cycle.Rng.NextDouble() < BotBusyRules.WidePatrolShare
            && BusyWidePatrolPoint(me, plan, cycle.Rng) is { } wide)
        {
            goal = wide; what = "patrol wide"; _busyWideLegs++;
        }
        if (goal is null)
        {
            int i = cycle.NextPatrol(area.Loop.Count, area.LoopStart);
            goal = area.Loop[Math.Max(i, 0)];
            what = area.Hunts ? "patrol" : "loop";
            if (kind != BotIdleDoing.Patrol) cycle.CountFallback(kind);
        }
        _idleGoal = goal; _idleLegSince = _connectedFor; _idleLegWhat = what; IdleWalkBegin();
        NoteIdle($"{area.Name}: {what} to {goal.Value.X:F0},{goal.Value.Y:F0},{goal.Value.Z:F0}");
    }

    /// <summary>A graph cell within 4 m of <paramref name="p"/>, outside the no-loiter zone; null when none.</summary>
    V3? BotIdleSnap(V3 p, BotMapPlan? plan)
    {
        if (_nav is not { } graph) return plan?.InNoLoiterZone(p) == true ? null : p;
        int n = graph.Nearest(p, 4f, 3f);
        if (n < 0) return null;
        var q = graph.Position(n);
        return plan?.InNoLoiterZone(q) == true ? null : q;
    }

    /// <summary>
    /// A teammate to assist (owner: "assist their teammates"): the nearest living one within <see cref="BotIdleRules.AssistRange"/> m that is fighting (firing, aiming, charging or in a
    /// melee attack), or in Seize Ground capturing (inside a point its side does not fully hold); null when none.
    /// </summary>
    PlayerState? BotAssistMate(PlayerState me)
    {
        PlayerState? best = null;
        float bestD = float.MaxValue;
        var layout = SeizeGround ? _world.SeizeLayout : null;
        var points = _client?.Points;
        foreach (var o in _lastOthers)
        {
            if (!o.Alive || o.Team != me.Team || o.PlayerId == me.PlayerId) continue;
            float d = Flat(o.Position, me.Position);
            if (d > BotIdleRules.AssistRange || d >= bestD) continue;
            bool fighting = o.FireHeld || o.Aiming || o.Charging || o.MeleeStep > 0;
            bool capturing = false;
            if (layout is not null && points is not null)
                for (int i = 0; i < layout.Points.Length && i < points.Count; i++)
                    if ((points[i].Owner != me.Team || points[i].Contested || points[i].Progress < 0.999f) && Flat(o.Position, layout.Points[i].Center) <= layout.Points[i].Radius) capturing = true;
            if (!fighting && !capturing) continue;
            best = o; bestD = d;
        }
        return best;
    }

    /// <summary>A walk toward <paramref name="goal"/> on the graph (<see cref="BotWalkTo"/>; no sprint unless <paramref name="sprint"/>).</summary>
    PlayerInput BotIdleWalk(PlayerState me, uint tick, V3 goal, string purpose, bool sprint)
    {
        var input = BotWalkTo(me, tick, goal, purpose);
        if (!sprint) input = input with { Buttons = input.Buttons & ~InputButtons.Sprint };
        return input;
    }

    /// <summary>
    /// A cover pause at <paramref name="spot"/>: facing the enemy side (a heard enemy first; the chase's enemy on a chase pause), stepping back onto the spot when off it, and on a peek out to the peek cell (looking) and back.
    /// </summary>
    PlayerInput BotPauseInput(PlayerState me, uint tick, BotCoverSpot spot, IdleArea area)
    {
        bool peeking = IdleCycle.Peeking(_connectedFor) && Flat(spot.Peek, spot.Spot) > 0.3f;
        var face = spot.Face;
        if (area.FaceArea && new N2(area.Face.X - me.Position.X, area.Face.Y - me.Position.Y) is var toArea && toArea.LengthSquared() > 1e-4f) face = N2.Normalize(toArea);   // the chase: toward its enemy
        if (!BotFaceHeard(me)) _yaw = MathF.Atan2(-face.X, face.Y);
        _pitch = 0f;
        // bot-busy-1210 (owner: the short cover peeks become movement): a strafe-peek instead of the stand and the peeks (ClassicBotBrain.Busy.cs).
        if (BusyMovesOn) { _botNote = peeking ? $"idle ({area.Name}): strafe-peek out" : $"idle ({area.Name}): strafe-peek"; return BotBusyPauseInput(me, tick, spot, area, peeking, _yaw); }
        var target = peeking ? spot.Peek : spot.Spot;
        float off = Flat(me.Position, target);
        _idleState = peeking ? IdleState.Peek : area.MayStand && Flat(spot.Peek, spot.Spot) <= 0.3f ? IdleState.CapperStand : IdleState.Pause;
        _botNote = peeking ? $"idle ({area.Name}): peeking" : $"idle ({area.Name}): cover pause";
        if (off <= 0.25f) return new PlayerInput(tick, 0f, 0f, _yaw, InputButtons.None, 0f);
        var to = new Vector2(target.X - me.Position.X, target.Y - me.Position.Y).Normalized();
        return BotMoveInput(tick, to * (off < 0.7f ? 0.5f : 1f), InputButtons.None);
    }

    /// <summary>
    /// Sideways steps round <paramref name="anchor"/> (within <paramref name="radius"/> m), keeping the view: the shuffle that replaces a still stand in the open. Turns every
    /// <see cref="BotIdleRules.ShuffleTurnMin"/> to <see cref="BotIdleRules.ShuffleTurnMax"/> s and where the graph has no floor to the side.
    /// </summary>
    PlayerInput BotShuffle(PlayerState me, uint tick, V3 anchor, float radius)
    {
        _idleState = IdleState.Guard;
        if (_connectedFor >= _shuffleTurnAt)
        {
            _shuffleSide = -_shuffleSide;
            _shuffleTurnAt = _connectedFor + IdleCycle.Draw(BotIdleRules.ShuffleTurnMin, BotIdleRules.ShuffleTurnMax);
        }
        if (Flat(me.Position, anchor) > radius)
        {
            var back = new Vector2(anchor.X - me.Position.X, anchor.Y - me.Position.Y).Normalized();
            return BotMoveInput(tick, back * 0.7f, InputButtons.None);
        }
        var forward = new N2(-MathF.Sin(_yaw), MathF.Cos(_yaw));
        var right = new N2(forward.Y, -forward.X);
        if (_nav is { } nav && !nav.CanWalk(me.Position, right * (_shuffleSide * BotStrafeCheck)))
        {
            _shuffleSide = -_shuffleSide;
            if (!nav.CanWalk(me.Position, right * (_shuffleSide * BotStrafeCheck))) return new PlayerInput(tick, 0f, 0.6f, _yaw, InputButtons.None, 0f);
        }
        return new PlayerInput(tick, _shuffleSide * 0.7f, 0f, _yaw, InputButtons.None, 0f);
    }

    /// <summary>
    /// The still guard (owner: "never just standing out in the open still"; card: never more than ~1 s): when the bot, with no enemy in sight and told to stand (<paramref name="input"/>
    /// has no move), has stood still for <see cref="BotIdleRules.OpenStillGuard"/> s where it has no cover toward the enemy side, it shuffles sideways for about a second instead.
    /// R3 repair round 1 (<see cref="BotStillTimer"/>): a moving input (a walk into a block, the navigation's recovery) is left to the navigation's stuck handling; a braced bot and a
    /// jump are exempt; the clock never carries over a tick it was not asked about.
    /// </summary>
    PlayerInput BotStillGuard(PlayerState me, uint tick, PlayerInput input, V3 anchor)
    {
        if (!IdleOn || !me.Alive || _idleState is IdleState.Pause or IdleState.Peek or IdleState.CapperStand) return input;
        double now = _connectedFor;
        // Not at a jump link's take-off (standing for the jump is part of the walk), in a navigation jump, or braced (the heavy bolter's stance holds it; BotBraceExit leaves it).
        bool exempt = _botSawEnemy || me.Brace != BracePhase.None || _navAgent is { OnJumpLink: true } or { JumpInProgress: true } or { WaitingAtTakeOff: true };
        bool inputMoves = MathF.Abs(input.MoveX) > 0.05f || MathF.Abs(input.MoveY) > 0.05f;
        float speed = MathF.Sqrt(me.Velocity.X * me.Velocity.X + me.Velocity.Y * me.Velocity.Y);
        int fired = _stillTimer.Fired;
        bool shuffle = _stillTimer.Step(now, speed >= 0.4f || !me.Grounded, inputMoves, exempt, () =>
        {
            var face = IdleFace(me, Plan);
            return _client?.Collision is { } world && BotIdleRules.Covered(world, me.Position, new N2(face.X - me.Position.X, face.Y - me.Position.Y));
        });
        if (!shuffle) return input;
        if (_stillTimer.Fired != fired && _stillTimer.Fired <= 200) GD.Print($"t {now:F1} s: id {_client?.PlayerId} still guard {_stillTimer.Fired} at {me.Position.X:F0},{me.Position.Y:F0},{me.Position.Z:F0} ({_botNote})");
        return BotShuffle(me, tick, anchor, 3f);
    }


    int _idleStuckBase;
    readonly List<V3> _idleBadSpots = new();
    /// <summary>Starts watching the navigation's stuck count for an idle walk (a leg or the walk to a cover spot).</summary>
    void IdleWalkBegin() => _idleStuckBase = _navAgent?.StuckCount ?? 0;
    /// <summary>
    /// Whether the current idle walk got stuck (the navigation counted a stuck since <see cref="IdleWalkBegin"/>): the walk gives its goal up at once instead of pressing on to the
    /// leg's or the spot walk's timeout (R3 runs: cover spots and loop cells at Seize point C that a bot could not reach counted a stuck every 1.5 s).
    /// </summary>
    bool IdleWalkStuck()
    {
        int now = _navAgent?.StuckCount ?? 0;
        if (now < _idleStuckBase) _idleStuckBase = now;   // a new path restarts the count
        return now > _idleStuckBase;
    }

    /// <summary>
    /// Seconds after its last target a braced heavy bolter leaves the stance with the idle behaviour (card "brace only on a target"; ours; 1.5 s before). R3 repair: 1.0 s (R3 had 0.5 s,
    /// and a target out of sight for a moment made the bot leave and re-enter the stance about a quarter more often than before).
    /// </summary>
    internal const double BraceExitAfterIdle = 1.0;

    // ---- the classification (the "idle stats:" line) ----

    double _idleMoving, _idlePause, _idlePeek, _idleOpen, _idleCover, _idleCapper, _idleRetreat, _idleOther, _idleOpenRun = double.NaN, _idleOpenLongest;
    int _idleOpenOver;

    /// <summary>
    /// Per input tick (alive, in play, no enemy in sight): which bucket the tick falls in. Moving (0.4 m/s or more), cover pause, peek, capper standing (allowed), retreat (the low-health
    /// cover), still in cover (geometry toward the enemy side, <see cref="BotIdleRules.Covered"/>) or still in the open, whose runs over <see cref="BotIdleRules.OpenStillMax"/> s are counted.
    /// </summary>
    void BotNoteIdleTick(PlayerInput input)
    {
        _blockedThisTick = false;
        BotNoteIdleTickCore(input);
        if (!_blockedThisTick) EndBlockedRun();
    }

    bool _blockedThisTick;

    void BotNoteIdleTickCore(PlayerInput input)
    {
        if (_client is null || _config is null || _strategy is not ClassicBotStrategy) return;
        var me = _client.Predicted;
        if (!me.Alive || _botSawEnemy || _botExtrasTick || _client.Match.Effective() is MatchState.Countdown or MatchState.Ended) { EndOpenRun(); EndPeekRun(); return; }
        double dt = _config.TickSeconds;
        float speed = MathF.Sqrt(me.Velocity.X * me.Velocity.X + me.Velocity.Y * me.Velocity.Y);
        bool moving = speed >= 0.4f || !me.Grounded;
        _ctxTime[(int)_idleCtx] += dt;
        if (_idleState is IdleState.Pause or IdleState.Peek) _ctxPause[(int)_idleCtx] += dt;
        // R3 repair: the still time a pause spends off its cover spot (at the peek cell), per excursion; two peeks that merge show here as one long stand.
        if (_idleState is IdleState.Pause or IdleState.Peek && _idleSpot is { } sp && Flat(me.Position, sp.Spot) > 0.5f)
        {
            if (!moving) _peekRunStill += dt;
            _peekRunOn = true;
        }
        else EndPeekRun();
        if (_idleState == IdleState.Peek) { _idlePeek += dt; EndOpenRun(); return; }
        if (moving) { _idleMoving += dt; EndOpenRun(); return; }
        if (_idleState == IdleState.Pause) { _idlePause += dt; EndOpenRun(); return; }
        if (_idleState == IdleState.CapperStand || (SeizeGround && _seizeCapper)) { _idleCapper += dt; EndOpenRun(); return; }
        if (BotRetreating) { _idleRetreat += dt; EndOpenRun(); return; }
        if (me.Brace != BracePhase.None || me.Throwing || me.MeleeStep > 0) { _idleOther += dt; EndOpenRun(); return; }
        // R3 repair: still while the input walks (a block; the navigation's stuck handling owns it, not the still guard): its own bucket.
        if (MathF.Abs(input.MoveX) > 0.05f || MathF.Abs(input.MoveY) > 0.05f)
        {
            _idleBlocked += dt; EndOpenRun(); _blockedThisTick = true;
            if (double.IsNaN(_idleBlockedRun)) _idleBlockedRun = _connectedFor;
            return;
        }
        var face = IdleFace(me, Plan);
        if (_client.Collision is { } world && BotIdleRules.Covered(world, me.Position, new N2(face.X - me.Position.X, face.Y - me.Position.Y))) { _idleCover += dt; EndOpenRun(); return; }
        _idleOpen += dt;
        if (double.IsNaN(_idleOpenRun)) _idleOpenRun = _connectedFor;
    }

    double _idleBlocked, _idleBlockedRun = double.NaN, _idleBlockedLongest;
    int _idleBlockedOver;

    void EndBlockedRun()
    {
        if (double.IsNaN(_idleBlockedRun)) return;
        double run = _connectedFor - _idleBlockedRun;
        _idleBlockedRun = double.NaN;
        _idleBlockedLongest = Math.Max(_idleBlockedLongest, run);
        if (run > BotIdleRules.OpenStillMax) _idleBlockedOver++;
    }

    double _peekRunStill, _peekStillLongest;
    bool _peekRunOn;
    int _peekStillOver;

    void EndPeekRun()
    {
        if (!_peekRunOn) return;
        _peekRunOn = false;
        _peekStillLongest = Math.Max(_peekStillLongest, _peekRunStill);
        if (_peekRunStill > BotIdleRules.OpenStillMax) _peekStillOver++;
        _peekRunStill = 0;
    }

    void EndOpenRun()
    {
        if (double.IsNaN(_idleOpenRun)) return;
        double run = _connectedFor - _idleOpenRun;
        _idleOpenRun = double.NaN;
        _idleOpenLongest = Math.Max(_idleOpenLongest, run);
        if (run > BotIdleRules.OpenStillMax) _idleOpenOver++;
    }

    /// <summary>
    /// The "idle stats:" line (every 10 s with the tactics line): cumulative seconds per bucket, the longest still run in the open and the runs over 1 s, the cycle's counts, and (R3
    /// repair) the longest still time one pause excursion spent off its cover spot and the excursions over 1 s.
    /// </summary>
    void LogBotIdle()
    {
        if (_strategy is not ClassicBotStrategy) return;   // the Warfront retainers' logs stay as they were
        var c = _idleCycle;
        GD.Print($"t {_connectedFor:F1} s: id {_client!.PlayerId} idle stats{(IdleOn ? "" : " (old idle)")}: moving {_idleMoving:F1} s, cover pause {_idlePause:F1} s, peek {_idlePeek:F1} s, " +
                 $"still open {_idleOpen:F1} s (longest {_idleOpenLongest:F1} s, over 1 s {_idleOpenOver}), still cover {_idleCover:F1} s, capper still {_idleCapper:F1} s, retreat {_idleRetreat:F1} s, " +
                 $"other {_idleOther:F1} s; pauses {c?.Pauses ?? 0}, patrol legs {c?.PatrolLegs ?? 0}, hunt legs {c?.HuntLegs ?? 0}, assist legs {c?.AssistLegs ?? 0}, guards {_stillTimer.Fired}; " +
                 $"peek still off cover longest {Math.Max(_peekStillLongest, _peekRunStill):F1} s, over 1 s {_peekStillOver}; blocked walking {_idleBlocked:F1} s (longest {_idleBlockedLongest:F1} s, over 1 s {_idleBlockedOver}); " +
                 $"cycle lull {_ctxTime[1]:F1} s (paused {_ctxPause[1]:F1} s), chase centre {_ctxTime[2]:F1} s (paused {_ctxPause[2]:F1} s), support {_ctxTime[3]:F1} s (paused {_ctxPause[3]:F1} s), capper {_ctxTime[4]:F1} s (paused {_ctxPause[4]:F1} s)");
    }
}

using System;
using System.Linq;
using System.Threading.Tasks;
using SmNet;
using SmSim;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// The owner's Classic PvP bot behaviour of 2026-11-07 (test script, **ours**, not the original AI; engine-free parts in <see cref="BotMapPlan"/> and <see cref="BotRoamer"/>):
/// "when there are no enemies left on the map (outside of the enemy spawn zone) - or after wiping the enemy team, the bots should default to holding defensive positions
/// around the center of the map. the bots should generally take different routes out around the map as well and spread out more on annihilation game mode in particular."
/// and "the bot should never wait directly outside the spawn area of the enemy. they will simply roam around the map until the enemy has spread out and pressured the center
/// of the map after respawning and returning." Here:
/// <list type="bullet">
/// <item>an enemy in its spawn room or in the no-loiter zone around it is not chased (<see cref="BotChaseTarget"/>); one the bot sees is still fought;</item>
/// <item>with nobody to chase, the bot walks to its own centre hold (by team rank), holds it facing the enemy's side, then roams a point and comes back
/// (<see cref="BotIdleInput"/>);</item>
/// <item>Annihilation: each life starts with a lane leg (left, middle or right; by rank and life) and a long chase bends through a via point by rank, so a side's bots
/// spread over the map (<see cref="BotLaneInput"/>, <see cref="BotChaseVia"/>). Seize Ground keeps its point logic; the idle hold runs only when it falls back to the
/// Annihilation behaviour (every point held).</item>
/// </list>
/// The plan is built on the thread pool after the spawn watch; until then the bot behaves as before, except that it never chases into the spawn room.
/// </summary>
public sealed partial class ClassicBotBrain
{
    BotRoamer? _botRoamer;
    int _botLife = -1;
    bool _botWasAlive;
    string _botIdleNote = "";
    int _viaFor = -1;
    V3? _viaPoint;
    double _viaSince;
    bool _viaDone;

    /// <summary>The current side's map plan once built (null before, without teams, or when none could be built).</summary>
    BotMapPlan? Plan
    {
        get
        {
            if (!_bot || _navCurrent is not { } slot) return null;
            _ = Watch;   // the watch's build goes first (the door)
            if (!slot.PlanDone && slot.PlanTask is null && slot.Graph is { } graph && (slot.WatchDone || BotNoSpawnWait) && _navMap is { } map && _navWorld is { } world
                && _client is { } client && _mapCentre3 is { } centre)
            {
                var team = client.Predicted.Team;
                var door = slot.Watch?.Door;
                var cancel = _navCancel.Token;
                string mapName = client.MapName;
                float eye = _config?.EyeHeight ?? 1.7f;
                // bot-busy-1210: a map without a start area for both sides takes them from its spawns (BotStartAreas; --bot-old-start-areas), the bot's own side the cluster where it spawned.
                bool derive = StartAreasOn;
                var spawns = map.Spawns.Select(s => s.Position).ToList();
                V3? hint = client.Predicted.Alive ? client.Predicted.Position : null;
                slot.PlanTask = MapJob($"plan {slot.Key}", () =>
                {
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    var own = map.StartAreas.FirstOrDefault(a => a.Side == team);
                    var theirs = map.StartAreas.FirstOrDefault(a => a.Side == MatchRules.Other(team));
                    if (team == Team.None) return ((BotMapPlan?)null, "no start area for both sides");
                    string derived = "";
                    V3 ownAt, theirAt;
                    if (own is not null && theirs is not null) { ownAt = own.Position; theirAt = theirs.Position; }
                    else if (derive && BotStartAreas.Derive(spawns, own?.Position, theirs?.Position, hint) is { } d)
                    {
                        (ownAt, theirAt) = d;
                        derived = $"; start areas from the spawns: own {ownAt.X:F0},{ownAt.Y:F0},{ownAt.Z:F0}, enemy {theirAt.X:F0},{theirAt.Y:F0},{theirAt.Z:F0}";
                    }
                    else return ((BotMapPlan?)null, "no start area for both sides");
                    var plan = BotMapPlan.Build(graph, ownAt, theirAt, door, centre, world, cancel, eye);
                    // 2026-11-08: the ramp and balcony posts (ClassicBotBrain.BotPosts.cs).
                    if (plan is not null) plan.Posts = BotPosts.Build(mapName, graph, world, ownAt, theirAt, map.ControlPoints.Select(p => p.Position).ToList(), eye, cancel);
                    return (plan, $"{System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms{derived}");
                }, cancel);
            }
            if (!slot.PlanDone && slot.PlanTask is { IsCompleted: true } task)
            {
                slot.PlanTask = null;
                slot.PlanDone = true;
                if (task.IsCompletedSuccessfully)
                {
                    slot.Plan = task.Result.Item1;
                    if (slot.Plan is not null && task.Result.Item2.Contains("start areas from the spawns")) _busyDerivedPlans++;
                    static string P(V3 p) => $"{p.X:F0},{p.Y:F0},{p.Z:F0}";
                    GD.Print($"t {_connectedFor:F1} s: id {_client!.PlayerId} map plan ({task.Result.Item2}): {slot.Plan?.Note ?? task.Result.Item2}");
                    if (slot.Plan is { } p)
                        GD.Print($"  holds [{string.Join(" ", p.CentreHolds.Select(P))}] roam [{string.Join(" ", p.RoamPoints.Select(P))}] lanes [{string.Join(" ", p.Lanes.Select(P))}] routes [{string.Join(" | ", p.Routes.Select(r => $"{r.Count} pts via {P(r[r.Count / 2])}"))}] vantages [{string.Join(" ", p.Vantages.Select(v => $"{P(v.Spot)} r{v.Rise:F0} s{v.Sight}"))}] posts [{string.Join(" ", p.Posts.Select(kv => $"{kv.Key} {kv.Value.Name} {P(kv.Value.Spot)}"))}]");
                }
                else GD.PrintErr($"map plan failed: {task.Exception?.GetBaseException().Message}");
            }
            return slot.Plan;
        }
    }

    /// <summary>Whether <paramref name="enemy"/> stands in the no-loiter zone around its own spawn (<see cref="BotMapPlan.InNoLoiterZone"/>); false until the plan is built.</summary>
    bool InEnemyZone(PlayerState me, PlayerState enemy) =>
        me.Team != Team.None && enemy.Team == MatchRules.Other(me.Team) && Plan is { } plan && plan.InNoLoiterZone(enemy.Position);

    /// <summary>The bot's rank on its side by player id (0 for the lowest id): picks its hold, roam sequence, lane and via side.</summary>
    int BotRank(PlayerState me) => _lastOthers.Count(o => o.Team == me.Team && o.PlayerId > 0 && o.PlayerId < me.PlayerId);

    /// <summary>Counts the bot's lives (called every bot tick): a respawn starts a new lane leg and sends the idle cycle back to the hold.</summary>
    void BotTrackLife(PlayerState me)
    {
        if (me.Alive && !_botWasAlive) { _botLife++; _botRoamer?.Reset(); _viaFor = -1; _idleInterrupted = true; }
        _botWasAlive = me.Alive;
    }

    /// <summary>
    /// The bot is dead (called from the input sampling, which skips <see cref="BotInput"/> while dead): the next life is counted when it lives again, and a push
    /// under way ends.
    /// </summary>
    void BotNoteDead()
    {
        _botWasAlive = false;
        _botHunt.End(); _huntLastTarget = -1; _seizeSurplus.End();
        if (_botPush is { Active: true } push) { push.End(_connectedFor, "died"); GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} push ends: died"); }
        if (_botRetreat is { Active: true } retreat) { retreat.End(); _cover = null; GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} retreat ends: died"); }
    }

    /// <summary>The bot has an enemy to fight: the lane leg ends and the idle cycle starts again at the hold afterwards.</summary>
    void BotNoteFight()
    {
        _botRoamer?.EndLane();
        _botRoamer?.Reset();
        _viaFor = -1;
        _routeLegDone = true;   // bots A2: the route leg ends too
        _lastFightAt = _connectedFor;   // bots A2: a vantage holder that fights stays (VantageQuiet)
    }

    void NoteIdle(string note)
    {
        if (note == _botIdleNote) return;
        _botIdleNote = note;
        GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} idle: {note}");
    }

    /// <summary>A walk input toward <paramref name="goal"/> along the graph, sprinting while far (as the chase does).</summary>
    PlayerInput BotWalkTo(PlayerState me, uint tick, V3 goal, string purpose, float alsoAfter = 0f)
    {
        var (to, speed, _, dropAhead) = BotSteer(me, goal, purpose);
        if (to.LengthSquared() < 1e-6f) { _busyStaleYaw = true; return new PlayerInput(tick, 0f, 0f, _yaw, InputButtons.None, 0f); }   // bot-busy-1210: a stale view (ClassicBotBrain.Busy.cs)
        _yaw = MathF.Atan2(-to.X, to.Y);
        _pitch = 0f;
        // alsoAfter (bots A2): metres the walk goes on past this goal (the rest of a route), so a route walked point by point still sprints like a chase.
        float remaining = (_navAgent is { Path: not null } agent ? agent.Remaining : new Vector2(me.Position.X, me.Position.Y).DistanceTo(new Vector2(goal.X, goal.Y))) + alsoAfter;
        return BotMoveInput(tick, to * speed, (remaining > BotChaseSprint && !dropAhead && _navAgent is not { OnJumpLink: true } ? InputButtons.Sprint : InputButtons.None) | _navJump);
    }

    /// <summary>
    /// Nobody to chase (every living enemy is in or near its spawn, or none is alive): the bot's centre hold, held facing the enemy's side, then a roam point and back
    /// (<see cref="BotRoamer"/>). Null without a plan (the old walk to the centre runs then).
    /// </summary>
    PlayerInput? BotIdleInput(PlayerState me, uint tick)
    {
        if (!me.Alive || me.Team == Team.None || Plan is not { } plan) return null;
        // Bot rollback R3 (owner 2026-12-06): no stand at the centre hold; patrol, hunt, assist and cover pauses with peeks instead (ClassicBotBrain.Idle.cs).
        if (IdleOn && BotIdleCentreInput(me, tick, plan) is { } r3) return r3;
        _idleCtx = IdleCtx.Lull;   // R3 repair: the classification's lull split for the old hold too (ClassicBotBrain.Idle.cs)
        _botRoamer ??= new BotRoamer(Math.Max(_client?.PlayerId ?? 0, 0) * 7919 + 17);
        int rank = BotRank(me);
        _botRoamer.HoldShift = BotForwardHold(plan);   // bot rollback R2: the idle line, movers forward (ClassicBotBrain.BotProfile.cs)
        bool anyAlive = _lastOthers.Any(o => o.Alive && World.Hostile(me.Team, o.Team));
        if (_botRoamer.IdleGoal(plan, rank, me.Position, _connectedFor, out bool holding) is not { } goal) return null;
        string why = anyAlive ? "enemies only in or near their spawn" : "no enemy alive";
        if (holding)
        {
            var face = plan.EnemyDoor ?? plan.EnemyStart;
            if (!BotFaceHeard(me)) _yaw = MathF.Atan2(-(face.X - me.Position.X), face.Y - me.Position.Y);   // bot rollback R2: a heard enemy first
            _pitch = 0f;
            _botNote = $"holding centre spot {goal.X:F0},{goal.Y:F0} ({why})";
            NoteIdle($"holding centre spot {goal.X:F0},{goal.Y:F0},{goal.Z:F0} (rank {rank}; {why})");
            return new PlayerInput(tick, 0f, 0f, _yaw, InputButtons.None, 0f);
        }
        string what = _botRoamer.Doing == BotRoamer.Activity.Hold ? "to centre spot" : "roaming to";
        _botNote = $"{what} {goal.X:F0},{goal.Y:F0} ({why})";
        NoteIdle($"{what} {goal.X:F0},{goal.Y:F0},{goal.Z:F0} (rank {rank}; {why})");
        return BotWalkTo(me, tick, goal, _botRoamer.Doing == BotRoamer.Activity.Hold ? "centre hold" : "roam");
    }

    /// <summary>
    /// Annihilation: the first leg of a life goes through this life's lane (<see cref="BotRoamer.LaneGoal"/>), unless the chased enemy is already near (30 m). Null when the
    /// leg is over, in Seize Ground, or without a plan.
    /// </summary>
    PlayerInput? BotLaneInput(PlayerState me, uint tick, PlayerState? chased)
    {
        if (SeizeGround || !me.Alive || me.Team == Team.None || Plan is not { } plan) return null;
        if (RoutesOn(plan)) return BotRouteLegInput(me, tick, chased, plan);   // bots A2: the life's route leg instead (ClassicBotBrain.BotRoutes.cs)
        _botRoamer ??= new BotRoamer(Math.Max(_client?.PlayerId ?? 0, 0) * 7919 + 17);
        if (chased is { } c && V3.Distance(c.Position, me.Position) < 30f) { _botRoamer.EndLane(); return null; }
        if (_botRoamer.LaneGoal(plan, BotRank(me), _botLife, me.Position, _connectedFor) is not { } lane) return null;
        _botNote = $"lane leg to {lane.X:F0},{lane.Y:F0}";
        NoteIdle($"life {_botLife}: lane leg to {lane.X:F0},{lane.Y:F0},{lane.Z:F0} (rank {BotRank(me)})");
        return BotWalkTo(me, tick, lane, "lane");
    }

    /// <summary>
    /// Annihilation: the point a long chase of <paramref name="enemy"/> bends through (<see cref="BotMapPlan.ViaFor"/>, by rank), kept until reached (4 m) or 20 s; null
    /// when there is none, it was passed, or in Seize Ground.
    /// </summary>
    V3? BotChaseVia(PlayerState me, PlayerState enemy)
    {
        if (SeizeGround || Plan is not { } plan) return null;
        if (enemy.PlayerId != _viaFor)
        {
            _viaFor = enemy.PlayerId; _viaSince = _connectedFor; _viaDone = false;
            _viaPoint = plan.ViaFor(me.Position, enemy.Position, BotRank(me));
            if (_viaPoint is { } v) NoteIdle($"chase P{enemy.PlayerId} via {v.X:F0},{v.Y:F0},{v.Z:F0} (rank {BotRank(me)})");
        }
        if (_viaDone || _viaPoint is not { } via) return null;
        if (new Vector2(me.Position.X - via.X, me.Position.Y - via.Y).Length() <= BotRoamer.PassRadius || _connectedFor - _viaSince > 20.0) { _viaDone = true; return null; }
        return via;
    }
}

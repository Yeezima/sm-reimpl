using System;
using System.Collections.Generic;
using System.Linq;
using SmNet;
using SmSim;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// The wide approach (sg-bot-flank-1212; rules and values in <see cref="BotWideRules"/>, picks in <see cref="BotWideApproach"/>), on a Classic PvP bot with the round-3 flank on:
/// <list type="bullet">
/// <item>the chase (both modes): a known enemy out of sight within <see cref="BotWideRules.Range"/> m is approached through a peek point that sees his last known position from range at a
/// wide angle; round a corner the bot first walks to a stage beside that point, hidden from him and off the wall, then strafes out to it facing him (<see cref="BotWideKnownInput"/>).
/// "Known" (owner card 2026-12-12 "Only seen, heard or fought"): an enemy the bot saw in the last <see cref="BotWideRules.KnownMemory"/> s, heard, or that a teammate is fighting, at the
/// position where it last saw, heard or learned of him; any other enemy is chased as before;</item>
/// <item>the fight (both modes): the approach steps from far beyond the ideal range go out wide (<see cref="BotWideRules.ApproachOffsets"/>, in <see cref="BotFightAngle"/>);</item>
/// <item>the Seize walk (cappers and support bots on the way): an enemy in sight is fought from side steps that also gain ground toward the stand (3 m a capper, 0 m a support bot;
/// <see cref="BotWideSeizeStep"/>); a known enemy out of sight is approached by the peek plan bounded the same way (a capper also by the detour rule). Inside the point or the support area
/// nothing changes.</item>
/// </list>
/// <c>--bot-old-approach</c> restores the old moves (also off with <c>--bot-old-busy</c>, <c>--bot-old-angle</c>, <c>--bot-old-flank</c>, <c>--bot-old-profiles</c>; the Seize part also with
/// <c>--bot-old-seize</c>). The "wide stats:" line measures every bot's approaches either way.
/// </summary>
public sealed partial class ClassicBotBrain
{
    bool? _botOldApproach;
    /// <summary>The wide approach (off with <c>--bot-old-approach</c> and with the round-3 flank off).</summary>
    internal bool WideOn => FlankOn && !(_botOldApproach ??= CmdFlag("bot-old-approach"));
    /// <summary>The Seize walk's part of the wide approach (also off with <c>--bot-old-seize</c>).</summary>
    internal bool WideSeizeOn => WideOn && SeizeGround && !BotOldSeize;

    BotWidePlan? _wide;
    int _wideTarget = -1, _widePickCount;
    V3 _wideEnemyAt;
    double _wideAt = double.NegativeInfinity, _wideRetryAt = double.NegativeInfinity, _wideProgressAt, _wideLastMoveAt = double.NegativeInfinity;
    float _wideBest;
    bool _wideStaged, _wideExtended;
    readonly List<(V3 Spot, double Until)> _wideGivenUp = new();
    /// <summary>The last tick (time) the bot aimed at an enemy (a fight or a Seize walk firing), and that enemy.</summary>
    double _wideFightAt = double.NegativeInfinity;
    /// <summary>The enemy of the last fight tick, and whether that fight began while a wide plan moved the bot (re-review R1: only such a fight holds the next plan for AfterFight s).</summary>
    int _wideFightTarget = -1;
    bool _wideFightFromPeek;
    /// <summary>When the current fight began (recheck 2, F3: the 3 s hold only while that fight is young), and the enemy whose wide plans wait after a jump-link exit until when (F4).</summary>
    double _wideFightBeganAt = double.NegativeInfinity, _wideJumpHoldUntil = double.NegativeInfinity;
    int _wideJumpHoldEnemy = -1;
    /// <summary>Whether a wide plan (not a side step) moved the bot this tick (recheck 2, F5).</summary>
    bool _widePlanThisTick;
    /// <summary>Whether a wide plan (or a side step) moved the bot this tick, for the measurement.</summary>
    bool _wideThisTick;
    /// <summary>The enemies known for the wide approach: where and facing which way the bot last saw, heard or learned of each, and when.</summary>
    readonly Dictionary<int, (V3 Pos, float Yaw, double At)> _wideKnown = new();

    BotSideStep? _wideStep;
    double _wideStepAt, _wideStepRetryAt = double.NegativeInfinity, _wideStepProgressAt;
    float _wideStepBest;
    int _wideStepPicks;

    int _widePlansCorner, _widePlansOpen, _widePlansNone, _widePlansGivenUp, _wideStagesReached, _widePeeksReached, _wideMoveTicks, _wideStrafeTicks, _widePlanCalls, _wideNear, _wideUnreachable, _wideAfterFight, _wideJumpExits;
    int _wideSteps, _wideStepsNone, _wideStepTicks, _wideSeizePlans;

    /// <summary>Test seams: the plan and the side step now.</summary>
    internal BotWidePlan? WidePlanNow => _wide;
    internal BotSideStep? WideStepNow => _wideStep;
    internal bool WideStagedNow => _wideStaged;
    /// <summary>Test seams: the approach ticks by class (straight, oblique, sideways) in sight and out of sight, the side steps picked, the plans made, the known enemies.</summary>
    internal (int[] Seen, int[] Unseen) WideClassesNow => (_wideSeenClass, _wideUnseenClass);
    internal int WideStepsNow => _wideSteps;
    internal int WidePlanCallsNow => _widePlanCalls;
    internal bool WideKnowsNow(int id) => _wideKnown.ContainsKey(id);
    internal V3? WideKnownPosNow(int id) => _wideKnown.TryGetValue(id, out var k) ? k.Pos : null;
    internal int WideTargetNow => _wideTarget;
    internal int WidePeeksUnseenNow => _widePeeksReached;

    /// <summary>No wall within <see cref="BotWideRules.WallClear"/> m round <paramref name="spot"/> at waist height in 8 directions (always without collision).</summary>
    bool BotOffWall(V3 spot)
    {
        if (_client?.Collision is not { } world) return true;
        for (int k = 0; k < 8; k++)
        {
            float a = k * MathF.PI / 4f;
            if (world.Weapons.Raycast(spot + new V3(0, 0, 1.0f), new V3(MathF.Cos(a), MathF.Sin(a), 0), BotWideRules.WallClear) is not null) return false;
        }
        return true;
    }

    /// <summary>The graph cell for <paramref name="p"/> outside the no-loiter zone and, review S2, outside <see cref="BotWideRules.OwnStartClear"/> m of the bot's own start (its spawn room).</summary>
    V3? BotWideSnap(NavGraph nav, V3 p, V3? home)
    {
        var plan = Plan;
        if (nav.Nearest(p, 3f, 3f) is not (var n and >= 0)) return null;
        var at = nav.Position(n);
        if (plan?.InNoLoiterZone(at) ?? false) return null;
        if (home is { } h && Flat(at, h) < BotWideRules.OwnStartClear) return null;
        return at;
    }

    V3? BotOwnStart(PlayerState me) => me.Team != Team.None && _namedPoints.TryGetValue(me.Team == Team.SpaceMarines ? "marines" : "chaos", out var home) ? home : null;

    List<V3> BotWideMates(PlayerState me) =>
        _lastOthers.Where(o => o.Alive && me.Team != Team.None && o.Team == me.Team && o.PlayerId != me.PlayerId).Select(o => o.Position).ToList();

    void BotWideDrop() { _wide = null; _wideStaged = false; }

    readonly List<int> _wideExpired = new();

    /// <summary>Re-review R3: whether <paramref name="mate"/> has <paramref name="enemy"/> in sight (one ray from its eye to his chest; always without map collision).</summary>
    bool BotMateSees(PlayerState mate, PlayerState enemy)
    {
        if (_client?.Collision is not { } world || _config is null) return true;
        var from = mate.Position + new V3(0, 0, _config.EyeHeight);
        var to = enemy.Position + new V3(0, 0, AimHeightOf(enemy));
        if (_client.SightBlocked(from, to)) return false;   // stims-1213 T3: smoke (false by default)
        var line = to - from;
        float length = line.Length();
        return length <= 0.3f || world.Weapons.Raycast(from, line / length, length - 0.15f) is null;
    }

    void BotWideRemember(PlayerState o) => _wideKnown[o.PlayerId] = (o.Position, o.Yaw, _connectedFor);

    /// <summary>
    /// The enemy the wide approach goes for (owner card "Only seen, heard or fought"): the one it went for (kept while still known: review S3's stickiness), else <paramref name="candidate"/>
    /// (the chase's enemy), when the bot saw him in the last <see cref="BotWideRules.KnownMemory"/> s, hears him, or a teammate fights him (both refresh his known position now); alive, outside
    /// his spawn room and zone, his known position within <see cref="BotWideRules.Range"/> m and <see cref="BotWideRules.MaxDz"/> m of height. Null: none (the chase as before).
    /// </summary>
    PlayerState? BotWideTarget(PlayerState me, PlayerState? candidate, out (V3 Pos, float Yaw) known)
    {
        known = default;
        double now = _connectedFor;
        if (_wideKnown.Count > 0)
        {
            _wideExpired.Clear();
            foreach (var k in _wideKnown) if (now - k.Value.At > BotWideRules.KnownMemory) _wideExpired.Add(k.Key);
            foreach (var id in _wideExpired) _wideKnown.Remove(id);
        }
        var heard = BotHeard(me);
        // Recheck 2, F3: the enemy just fought comes before the sticky target when the bot knows of him more recently.
        int fought = _wideFightTarget >= 0 && _wideFightTarget != _wideTarget && _wideKnown.TryGetValue(_wideFightTarget, out var fk)
            && (!_wideKnown.TryGetValue(_wideTarget, out var tk) || fk.At > tk.At) ? _wideFightTarget : -1;
        foreach (int id in (ReadOnlySpan<int>)[fought, _wideTarget, candidate?.PlayerId ?? -1])
        {
            if (id < 0) continue;
            PlayerState? found = null;
            foreach (var o in _lastOthers) if (o.PlayerId == id) { found = o; break; }
            if (found is not { } e || !e.Alive || me.Team == Team.None || !World.Hostile(me.Team, e.Team) || InEnemyRoom(me, e) || InEnemyZone(me, e)) continue;
            if (heard is { } h && h.PlayerId == id) BotWideRemember(e);
            else if (BotEngagingAlly(me, e) is { } ally && (ally.FireHeld || ally.Aiming || ally.Charging || ally.MeleeStep > 0) && BotMateSees(ally, e)) BotWideRemember(e);   // re-review R3: that teammate sees him
            if (!_wideKnown.TryGetValue(id, out var k)) continue;
            if (Flat(me.Position, k.Pos) > BotWideRules.Range || MathF.Abs(k.Pos.Z - me.Position.Z) > BotWideRules.MaxDz) continue;
            known = (k.Pos, k.Yaw);
            return e;
        }
        return null;
    }

    /// <summary>
    /// The wide approach toward a known enemy out of sight (see the class), <paramref name="candidate"/> the chase's own enemy: the walk to the stage, the strafe out or the walk to the peek
    /// point; null (the caller's own walk runs) when off, no enemy is known, he is nearer than the smallest ring (review S4), there is no plan, or on the tick a plan ends.
    /// <paramref name="bound"/> rejects points (the Seize gain rule); <paramref name="accept"/> rejects a stage and peek point together (the capper's detour rule); <paramref name="what"/> names the walk.
    /// </summary>
    PlayerInput? BotWideKnownInput(PlayerState me, PlayerState? candidate, uint tick, Func<V3, bool>? bound, Func<V3, V3, bool>? accept, string what, Func<V3, bool>? acceptPeek = null)
    {
        if (!WideOn || _config is null || Nav is not { } nav || !me.Alive) { BotWideDrop(); return null; }
        if (BotWideTarget(me, candidate, out var known) is not { } enemy) { BotWideDrop(); return null; }
        var ghost = enemy with { Position = known.Pos, Yaw = known.Yaw };   // where the bot last knew him: never his live position (owner card)
        float mine = Flat(me.Position, known.Pos);
        float ideal = BotIdealRange(me), maxRange = BotEngageRange(me) - BotWideRules.EngageMargin;
        if (mine < BotWideApproach.RingRadius(ideal, BotWideRules.PeekRings.Min(), maxRange)) { _wideNear++; BotWideDrop(); return null; }   // review S4: close in as before
        double now = _connectedFor;
        // Review S6, narrowed by re-review R1: sight of this enemy lost a moment ago in a fight the bot entered from a wide plan's peek point: the chase as before goes straight back into
        // it for AfterFight s (a new wide plan would set off round him and flap between the two); after any other fight only for AfterFightBrief s (a sight flicker), so a bot that just
        // watched him go round a corner takes the corner move.
        bool young = _wideFightFromPeek && _wideFightAt - _wideFightBeganAt <= BotWideRules.FromPeekYoung;   // recheck 2, F3: the flag ages with the fight
        if (enemy.PlayerId == _wideFightTarget && now - _wideFightAt < (young ? BotWideRules.AfterFight : BotWideRules.AfterFightBrief)) { _wideAfterFight++; BotWideDrop(); return null; }
        if (enemy.PlayerId == _wideJumpHoldEnemy && now < _wideJumpHoldUntil) { BotWideDrop(); return null; }   // recheck 2, F4
        if (_wideGivenUp.Count > 0) _wideGivenUp.RemoveAll(g => g.Until <= now);
        bool wanted = _wide is null
            ? now >= _wideRetryAt || enemy.PlayerId != _wideTarget
            : enemy.PlayerId != _wideTarget || Flat(known.Pos, _wideEnemyAt) > BotWideRules.EnemyMoved || now - _wideAt > BotWideRules.Keep;
        bool replan = wanted && now - _wideAt >= BotWideRules.PlanEvery;   // review S3: never more than one plan per PlanEvery s
        if (replan)
        {
            var home = BotOwnStart(me);
            Func<V3, bool> avoid = p => _wideGivenUp.Exists(g => Flat(g.Spot, p) < BotWideRules.GiveUpRadius) || (bound?.Invoke(p) ?? false);
            _widePlanCalls++;
            var plan = BotWideApproach.Plan(me.Position, known.Pos, known.Yaw, ideal, BotSeed + ++_widePickCount, p => BotWideSnap(nav, p, home),
                s => BotSeesFrom(s, ghost), BotOffWall, avoid, BotWideMates(me), maxRange, accept, (a, b) => nav.FloorAlong(a, b, 0.5f, 0.75f), acceptPeek, BotEngagingAlly(me, ghost)?.Position);
            _wideTarget = enemy.PlayerId; _wideEnemyAt = known.Pos; _wideAt = now;
            if (plan is not { } chosen) { BotWideDrop(); _widePlansNone++; _wideRetryAt = now + BotWideRules.Retry; return null; }
            bool same = _wide is { } old && Flat(old.Peek, chosen.Peek) < 1.5f && old.Corner == chosen.Corner;
            if (!same)
            {
                _wideStaged = false; _wideExtended = false;
                _wideBest = Flat(me.Position, chosen.Corner ? chosen.Stage : chosen.Peek); _wideProgressAt = now;
                if (chosen.Corner) _widePlansCorner++; else _widePlansOpen++;
                if (bound is not null) _wideSeizePlans++;
            }
            _wide = chosen;
        }
        if (_wide is not { } w) return null;
        if (w.Corner && !_wideStaged && Flat(me.Position, w.Stage) <= BotWideRules.Arrive)
        {
            _wideStaged = true; _wideStagesReached++;
            _wideBest = Flat(me.Position, w.Peek); _wideProgressAt = now;
        }
        bool toPeek = !w.Corner || _wideStaged;
        var goal = toPeek ? w.Peek : w.Stage;
        float to = Flat(me.Position, goal);
        if (toPeek && to <= BotWideRules.PeekArrive && w.Corner && !_wideExtended && w.Peek - w.Stage is var outward && Flat(w.Peek, w.Stage) > 0.5f
            && BotWideSnap(nav, w.Peek + outward / Flat(w.Peek, w.Stage) * BotWideRules.PeekExtend, null) is { } further && Flat(further, w.Peek) > 0.5f)
        {
            // The strafe out reached its peek point and he is not in sight yet (the eye's line differs a little from the cell's): once, a little further the same way.
            _wideExtended = true;
            _wide = w = w with { Peek = further };
            _wideBest = to = Flat(me.Position, further); _wideProgressAt = now;
            goal = further;
        }
        if (toPeek && to <= BotWideRules.PeekArrive)
        {
            // At the peek point and the enemy not in sight (else the fight would have this tick): he is not where the bot knew him; forget him (the chase as before) and the point.
            _widePeeksReached++;
            _wideGivenUp.Add((w.Peek, now + BotWideRules.GiveUpMemory));
            _wideKnown.Remove(enemy.PlayerId);
            BotWideDrop(); _wideRetryAt = now + BotWideRules.PlanEvery;
            return null;
        }
        if (to < _wideBest - 0.3f) { _wideBest = to; _wideProgressAt = now; }
        else if (now - _wideProgressAt > BotWideRules.NoProgress) { BotWideGiveUp(w, now); return null; }
        var (dir, speed, _, dropAhead) = BotSteer(me, goal, $"{what} wide P{enemy.PlayerId}");
        // Review S2: a goal the graph does not reach (the path is partial) is given up at once.
        bool ours = _navAgent is { } agent && Flat(agent.PlannedGoal, goal) < 0.5f;   // recheck 2, F4: the path the agent holds was planned for this goal
        if (ours && _navAgent is { Unreachable: true }) { _wideUnreachable++; BotWideGiveUp(w, now); return null; }
        // Review N5: a path over a jump link is left to the plain walk (its take-off needs the agent's own controls).
        // Re-review R2: given up through BotWideGiveUp, so the peek point is remembered and not planned again every second.
        if (ours && BotWidePathJumps()) { _wideJumpExits++; BotWideGiveUp(w, now); _wideJumpHoldEnemy = enemy.PlayerId; _wideJumpHoldUntil = now + BotWideRules.JumpHold; return null; }
        // The path's own arrival (1 m) comes before the peek point's: the last metre or so of the strafe out goes straight (review S2: at most StraightLast m).
        if (dir.LengthSquared() < 1e-6f && toPeek && to > BotWideRules.PeekArrive && to <= BotWideRules.StraightLast) { dir = new Vector2(goal.X - me.Position.X, goal.Y - me.Position.Y).Normalized(); speed = 1f; }
        if (dir.LengthSquared() < 1e-6f) return null;
        bool face = toPeek ? w.Corner || to <= BotWideRules.FaceBeforePeek : to <= BotWideRules.TurnBeforeStage;
        InputButtons buttons;
        if (face)
        {
            // The strafe out (and the last metres before it): the view on where he was known, the move sideways across it; no sprint (it needs the stick forward).
            _yaw = MathF.Atan2(-(known.Pos.X - me.Position.X), known.Pos.Y - me.Position.Y);
            buttons = _navJump;
            _wideStrafeTicks++;
        }
        else
        {
            _yaw = MathF.Atan2(-dir.X, dir.Y);
            buttons = (!dropAhead && _navAgent is not { OnJumpLink: true } && to > 8f ? InputButtons.Sprint : InputButtons.None) | _navJump;
        }
        _pitch = 0f;
        _wideMoveTicks++;
        _wideThisTick = true; _widePlanThisTick = true; _wideLastMoveAt = now;
        _botNote = $"{what}: wide on P{enemy.PlayerId} {(toPeek ? w.Corner ? "strafing out" : "to a peek point" : "to the stage")} {to:F0} m";
        return BotMoveInput(tick, dir * speed, buttons);
    }

    /// <summary>Whether the navigation path has a jump link within its next 6 waypoints (no allocation).</summary>
    bool BotWidePathJumps()
    {
        if (_navAgent?.Path is not { } path) return false;
        int from = Math.Max(_navAgent.Waypoint, 0), to = Math.Min(path.Waypoints.Count, from + 6);
        for (int i = from; i < to; i++) if (path.Waypoints[i].Kind == NavLinkKind.Jump) return true;
        return false;
    }

    void BotWideGiveUp(BotWidePlan w, double now)
    {
        _widePlansGivenUp++;
        _wideGivenUp.Add((w.Peek, now + BotWideRules.GiveUpMemory));
        BotWideDrop(); _wideRetryAt = now + BotWideRules.Retry;
    }

    /// <summary>
    /// The Seize walk's side step (see the class) against <paramref name="enemy"/> in sight, heading for <paramref name="stand"/> with at least <paramref name="gain"/> m per step: the point to walk
    /// to this tick, or null (the plain walk) when off or none. A step reached, kept <see cref="BotWideRules.StepKeep"/> s, or without progress <see cref="BotWideRules.StepNoProgress"/> s
    /// gives way to the next pick at once (no hold; a step given up is not picked again for <see cref="BotWideRules.GiveUpMemory"/> s, review N3); none found waits <see cref="BotWideRules.Retry"/> s.
    /// </summary>
    V3? BotWideSeizeStep(PlayerState me, PlayerState enemy, V3 stand, float gain)
    {
        if (!WideSeizeOn || Nav is not { } nav) { _wideStep = null; return null; }
        if (Flat(me.Position, enemy.Position) > BotWideRules.StepRange) { _wideStep = null; return null; }   // a distant enemy: the plain walk (capture tempo)
        double now = _connectedFor;
        BotWideDrop();   // recheck 2, F5: in sight, the side steps replace any wide plan
        if (BotWideStepHeld(me, now) is { } held) return held;
        if (now < _wideStepRetryAt) return null;
        if (_wideGivenUp.Count > 0) _wideGivenUp.RemoveAll(g => g.Until <= now);
        var home = BotOwnStart(me);
        var step = BotWideApproach.SideStep(me.Position, enemy.Position, stand, gain, BotSeed + ++_wideStepPicks,
            p => BotWideSnap(nav, p, home) is { } at && !_wideGivenUp.Exists(g => Flat(g.Spot, at) < BotWideRules.GiveUpRadius) ? at : null, s => BotSeesFrom(s, enemy), BotWideMates(me),
            gain > 0f ? BotWideRules.CapperDetour : float.PositiveInfinity, BotTargetOpponent(me, enemy));
        if (step is not { } chosen) { _wideStepsNone++; _wideStepRetryAt = now + BotWideRules.Retry; return null; }
        _wideStep = chosen; _wideStepAt = now; _wideStepBest = Flat(me.Position, chosen.Spot); _wideStepProgressAt = now; _wideSteps++;
        _wideStepTicks++; _wideThisTick = true; _wideLastMoveAt = now;
        return chosen.Spot;
    }

    /// <summary>The side step under way, kept (null when none, reached, past its keep or without progress; the next pick is then due at once).</summary>
    V3? BotWideStepHeld(PlayerState me, double now)
    {
        if (_wideStep is not { } held) return null;
        float to = Flat(me.Position, held.Spot);
        bool done = to <= BotWideRules.Arrive || now - _wideStepAt > BotWideRules.StepKeep;
        if (!done && to < _wideStepBest - 0.3f) { _wideStepBest = to; _wideStepProgressAt = now; }
        else if (!done && now - _wideStepProgressAt > BotWideRules.StepNoProgress) { done = true; _wideGivenUp.Add((held.Spot, now + BotWideRules.GiveUpMemory)); }
        if (done) { _wideStep = null; _wideStepRetryAt = now; return null; }
        _wideStepTicks++; _wideThisTick = true; _wideLastMoveAt = now;
        return held.Spot;
    }

    /// <summary>Review S3: the side step under way goes on through a loss of sight shorter than <see cref="BotWideRules.StepKeepUnseen"/> s (a sight flicker does not drop it).</summary>
    V3? BotWideSeizeStepUnseen(PlayerState me)
    {
        if (!WideSeizeOn || _wideStep is null) return null;
        double now = _connectedFor;
        if (now - _wideFightAt > BotWideRules.StepKeepUnseen) { _wideStep = null; return null; }
        return BotWideStepHeld(me, now);
    }

    // ---- the measurement ("wide stats:"; switch on or off) ----

    readonly int[] _wideSeenClass = new int[3], _wideUnseenClass = new int[3];
    int _wideFirstSights, _wideFirstSightsWide, _wideToFightCount, _wideCapperTrips, _wideStuck, _wideStuckLast;
    double _wideFirstSightSum, _wideFirstSightWideSum, _wideLastSeen = double.NegativeInfinity, _wideAlive, _wideToFightSum, _wideCapperSum;
    double _wideEpisodeAt = double.NaN, _wideCapperTripAt = double.NaN;
    int _wideSeenTicks, _wideCornerTicks;
    bool _wideWasOnPlan;
    /// <summary>Set by the Seize walk each tick: a capper outside its point, a capper inside it (the capper trip time).</summary>
    bool _wideCapperOutside, _wideCapperInside;

    /// <summary>
    /// Per input tick (from <see cref="BotApplyAim"/>): the approach class of the bot's move against the enemy it aims at (in sight) or the nearest living enemy within
    /// <see cref="BotWideRules.Range"/> m (out of sight); the first sight after a second or more without one (its distance, and whether a wide plan was running); the time from an enemy coming
    /// within 35 m out of sight to the first fight tick; a capper's time from leaving to reaching its point; nav stuck detections; alive seconds. Also the seen enemy's memory (the wide
    /// approach's "known").
    /// </summary>
    void BotNoteWide()
    {
        bool moved = _wideThisTick; _wideThisTick = false;
        bool onPlan = _widePlanThisTick; _widePlanThisTick = false;
        bool capOut = _wideCapperOutside, capIn = _wideCapperInside; _wideCapperOutside = false; _wideCapperInside = false;
        if (_client is null || _config is null || _strategy is not ClassicBotStrategy || _botExtrasTick) return;
        var me = _client.Predicted;
        int sc = _navAgent?.StuckCount ?? 0;
        if (sc > _wideStuckLast) _wideStuck += sc - _wideStuckLast;
        _wideStuckLast = sc;
        if (!me.Alive || _client.Match.Effective() != MatchState.Playing) { _wideWasOnPlan = false; _wideEpisodeAt = double.NaN; _wideCapperTripAt = double.NaN; return; }
        double now = _connectedFor;
        _wideAlive += _config.TickSeconds;
        if (_wide is { Corner: true } && onPlan) _wideCornerTicks++;
        if (capOut && double.IsNaN(_wideCapperTripAt)) _wideCapperTripAt = now;
        else if (capIn && !double.IsNaN(_wideCapperTripAt)) { _wideCapperTrips++; _wideCapperSum += now - _wideCapperTripAt; _wideCapperTripAt = double.NaN; }
        else if (!capOut && !capIn) _wideCapperTripAt = double.NaN;
        var seen = _botAcqEnemy ?? _botTickEnemy;
        if (seen is { } s)
        {
            if (now - _wideLastSeen >= 1.0)
            {
                float d = Flat(me.Position, s.Position);
                _wideFirstSights++; _wideFirstSightSum += d;
                if (_wideWasOnPlan) { _wideFirstSightsWide++; _wideFirstSightWideSum += d; }
            }
            if (!double.IsNaN(_wideEpisodeAt)) { _wideToFightCount++; _wideToFightSum += now - _wideEpisodeAt; _wideEpisodeAt = double.NaN; }
            if (now - _wideLastSeen >= 1.0 || s.PlayerId != _wideFightTarget) { _wideFightFromPeek = _wideWasOnPlan; _wideFightBeganAt = now; }   // a new fight: entered from a wide plan or not
            _wideLastSeen = now; _wideFightAt = now; _wideFightTarget = s.PlayerId; _wideSeenTicks++;
            BotWideRemember(s);
        }
        _wideWasOnPlan = onPlan && _wide is not null;   // recheck 2, F5: a wide plan's move, not a side step
        var enemy = seen;
        if (enemy is null)
        {
            float best = BotWideRules.Range;
            foreach (var o in _lastOthers)
            {
                if (!o.Alive || (me.Team != Team.None && !World.Hostile(me.Team, o.Team)) || MathF.Abs(o.Position.Z - me.Position.Z) > BotWideRules.MaxDz) continue;
                float d = Flat(me.Position, o.Position);
                if (d <= best) { best = d; enemy = o; }
            }
            if (enemy is null) _wideEpisodeAt = double.NaN;
            else if (double.IsNaN(_wideEpisodeAt)) _wideEpisodeAt = now;
        }
        if (enemy is not { } e) return;
        int cls = BotWideApproach.ApproachClass(me.Velocity.X, me.Velocity.Y, e.Position.X - me.Position.X, e.Position.Y - me.Position.Y);
        if (cls < 0) return;
        if (seen is not null) _wideSeenClass[cls]++; else _wideUnseenClass[cls]++;
    }

    /// <summary>The "wide stats:" line (every 10 s with the tactics line; Classic strategy only).</summary>
    void LogBotWide()
    {
        if (_strategy is not ClassicBotStrategy) return;
        GD.Print($"t {_connectedFor:F1} s: id {_client!.PlayerId} wide stats{(WideOn ? "" : " (old)")}: approach ticks in sight straight {_wideSeenClass[0]}, oblique {_wideSeenClass[1]}, sideways {_wideSeenClass[2]}; " +
                 $"out of sight straight {_wideUnseenClass[0]}, oblique {_wideUnseenClass[1]}, sideways {_wideUnseenClass[2]}; first sights {_wideFirstSights} (mean {(_wideFirstSights > 0 ? _wideFirstSightSum / _wideFirstSights : 0):F1} m), " +
                 $"on a wide plan {_wideFirstSightsWide} (mean {(_wideFirstSightsWide > 0 ? _wideFirstSightWideSum / _wideFirstSightsWide : 0):F1} m); plans corner {_widePlansCorner}, open {_widePlansOpen}, none {_widePlansNone}, " +
                 $"given up {_widePlansGivenUp}, seize {_wideSeizePlans}, stages reached {_wideStagesReached}, peeks reached unseen {_widePeeksReached}, walking {_wideMoveTicks} ticks, facing out {_wideStrafeTicks}; " +
                 $"seize side steps {_wideSteps}, none {_wideStepsNone}, stepping {_wideStepTicks} ticks; fight approach steps {_angleWideSteps}; repair: alive {_wideAlive:F1} s, plan calls {_widePlanCalls}, " +
                 $"too near {_wideNear}, after a fight {_wideAfterFight}, unreachable {_wideUnreachable}, known {_wideKnown.Count}, to first fight {_wideToFightCount} (mean {(_wideToFightCount > 0 ? _wideToFightSum / _wideToFightCount : 0):F1} s), " +
                 $"capper trips {_wideCapperTrips} (mean {(_wideCapperTrips > 0 ? _wideCapperSum / _wideCapperTrips : 0):F1} s), nav stuck {_wideStuck}; " +
                 $"round 2: in sight {_wideSeenTicks} ticks, on a corner plan {_wideCornerTicks} ticks, jump-link exits {_wideJumpExits}, nav jumps {_navAgent?.JumpsStarted ?? 0}");
    }
}

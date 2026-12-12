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
/// <item>the chase (both modes): a known enemy (the one the chase or hunt walks to) out of sight within <see cref="BotWideRules.Range"/> m is approached through a peek point that sees him from
/// range at a wide angle; round a corner the bot first walks to a stage beside that point, hidden from him and off the wall, then strafes out to it facing him (<see cref="BotWideKnownInput"/>);</item>
/// <item>the fight (both modes): the approach steps from far beyond the ideal range go out wide (<see cref="BotWideRules.ApproachOffsets"/>, in <see cref="BotFightAngle"/>);</item>
/// <item>the Seize walk (cappers and support bots on the way): an enemy in sight is fought from side steps that also gain ground toward the stand (3 m a capper, 0 m a support bot;
/// <see cref="BotWideSeizeStep"/>); a known enemy out of sight is approached by the peek plan bounded the same way. Inside the point or the support area nothing changes.</item>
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
    double _wideAt, _wideRetryAt = double.NegativeInfinity, _wideProgressAt;
    float _wideBest;
    bool _wideStaged, _wideExtended;
    readonly List<(V3 Spot, double Until)> _wideGivenUp = new();
    /// <summary>The last tick (time) the bot aimed at an enemy (a fight or a Seize walk firing), and that enemy.</summary>
    double _wideFightAt = double.NegativeInfinity;
    int _wideFightTarget = -1;
    /// <summary>Whether a wide plan (or a side step) moved the bot this tick, for the measurement.</summary>
    bool _wideThisTick;

    BotSideStep? _wideStep;
    double _wideStepAt, _wideStepRetryAt = double.NegativeInfinity, _wideStepProgressAt;
    float _wideStepBest;
    int _wideStepPicks;

    int _widePlansCorner, _widePlansOpen, _widePlansNone, _widePlansGivenUp, _wideStagesReached, _widePeeksReached, _wideMoveTicks, _wideStrafeTicks;
    int _wideSteps, _wideStepsNone, _wideStepTicks, _wideSeizePlans;

    /// <summary>Test seams: the plan and the side step now.</summary>
    internal BotWidePlan? WidePlanNow => _wide;
    internal BotSideStep? WideStepNow => _wideStep;
    internal bool WideStagedNow => _wideStaged;
    /// <summary>Test seams: the approach ticks by class (straight, oblique, sideways) in sight and out of sight, and the side steps picked.</summary>
    internal (int[] Seen, int[] Unseen) WideClassesNow => (_wideSeenClass, _wideUnseenClass);
    internal int WideStepsNow => _wideSteps;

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

    /// <summary>The graph cell for <paramref name="p"/> outside the no-loiter zone (the angle picker's snap).</summary>
    V3? BotWideSnap(NavGraph nav, V3 p)
    {
        var plan = Plan;
        return nav.Nearest(p, 3f, 3f) is var n and >= 0 && nav.Position(n) is var at && !(plan?.InNoLoiterZone(at) ?? false) ? at : null;
    }

    List<V3> BotWideMates(PlayerState me) =>
        _lastOthers.Where(o => o.Alive && me.Team != Team.None && o.Team == me.Team && o.PlayerId != me.PlayerId).Select(o => o.Position).ToList();

    void BotWideDrop() { _wide = null; _wideStaged = false; }

    /// <summary>
    /// The wide approach toward <paramref name="enemy"/>, known but not in sight (see the class): the walk to the stage, the strafe out or the walk to the peek point; null (the caller's own
    /// walk runs) when off, out of range, with no plan, or on the tick a plan ends. <paramref name="bound"/> rejects points (the Seize gain rule); <paramref name="what"/> names the walk.
    /// </summary>
    PlayerInput? BotWideKnownInput(PlayerState me, PlayerState enemy, uint tick, Func<V3, bool>? bound, string what)
    {
        if (!WideOn || _config is null || Nav is not { } nav || !me.Alive) { BotWideDrop(); return null; }
        if (Flat(me.Position, enemy.Position) > BotWideRules.Range || MathF.Abs(enemy.Position.Z - me.Position.Z) > BotWideRules.MaxDz) { BotWideDrop(); return null; }
        double now = _connectedFor;
        if (_wideGivenUp.Count > 0) _wideGivenUp.RemoveAll(g => g.Until <= now);
        bool replan = _wide is null
            ? now >= _wideRetryAt || enemy.PlayerId != _wideTarget
            : enemy.PlayerId != _wideTarget || Flat(enemy.Position, _wideEnemyAt) > BotWideRules.EnemyMoved || now - _wideAt > BotWideRules.Keep
              || _wideFightAt > _wideAt;   // a fight since the pick: plan again from here (never back to a stage it passed)
        if (replan)
        {
            float mine = Flat(me.Position, enemy.Position);
            bool afterFight = _wideFightTarget == enemy.PlayerId && now - _wideFightAt <= BotWideRules.AfterFight;
            Func<V3, bool> avoid = p => _wideGivenUp.Exists(g => Flat(g.Spot, p) < BotWideRules.GiveUpRadius)
                || (afterFight && Flat(p, enemy.Position) > mine + BotWideRules.NoBackOff) || (bound?.Invoke(p) ?? false);
            var plan = BotWideApproach.Plan(me.Position, enemy.Position, enemy.Yaw, BotIdealRange(me), BotSeed + ++_widePickCount, p => BotWideSnap(nav, p),
                s => BotSeesFrom(s, enemy), BotOffWall, avoid, BotWideMates(me));
            _wideTarget = enemy.PlayerId; _wideEnemyAt = enemy.Position; _wideAt = now;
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
            && BotWideSnap(nav, w.Peek + outward / Flat(w.Peek, w.Stage) * BotWideRules.PeekExtend) is { } further && Flat(further, w.Peek) > 0.5f)
        {
            // The strafe out reached its peek point and he is not in sight yet (the eye's line differs a little from the cell's): once, a little further the same way.
            _wideExtended = true;
            _wide = w = w with { Peek = further };
            _wideBest = to = Flat(me.Position, further); _wideProgressAt = now;
            goal = further;
        }
        if (toPeek && to <= BotWideRules.PeekArrive)
        {
            // At the peek point and the enemy still not in sight (else the fight would have this tick): plan again at once, not from this point.
            _widePeeksReached++;
            _wideGivenUp.Add((w.Peek, now + BotWideRules.GiveUpMemory));
            BotWideDrop(); _wideRetryAt = now;
            return null;
        }
        if (to < _wideBest - 0.3f) { _wideBest = to; _wideProgressAt = now; }
        else if (now - _wideProgressAt > BotWideRules.NoProgress)
        {
            _widePlansGivenUp++;
            _wideGivenUp.Add((w.Peek, now + BotWideRules.GiveUpMemory));
            BotWideDrop(); _wideRetryAt = now + BotWideRules.Retry;
            return null;
        }
        var (dir, speed, _, dropAhead) = BotSteer(me, goal, $"{what} wide P{enemy.PlayerId}");
        // The path's own arrival (1 m) comes before the peek point's: the last metre of the strafe out goes straight (both cells are on the graph, a few metres apart).
        if (dir.LengthSquared() < 1e-6f && toPeek && to > BotWideRules.PeekArrive) { dir = new Vector2(goal.X - me.Position.X, goal.Y - me.Position.Y).Normalized(); speed = 1f; }
        if (dir.LengthSquared() < 1e-6f) return null;
        bool face = toPeek ? w.Corner || to <= BotWideRules.FaceBeforePeek : to <= BotWideRules.TurnBeforeStage;
        InputButtons buttons;
        if (face)
        {
            // The strafe out (and the last metres before it): the view on the enemy, the move sideways across it; no sprint (it needs the stick forward).
            _yaw = MathF.Atan2(-(enemy.Position.X - me.Position.X), enemy.Position.Y - me.Position.Y);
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
        _wideThisTick = true;
        _botNote = $"{what}: wide on P{enemy.PlayerId} {(toPeek ? w.Corner ? "strafing out" : "to a peek point" : "to the stage")} {to:F0} m";
        return BotMoveInput(tick, dir * speed, buttons);
    }

    /// <summary>
    /// The Seize walk's side step (see the class) against <paramref name="enemy"/> in sight, heading for <paramref name="stand"/> with at least <paramref name="gain"/> m per step: the point to walk
    /// to this tick, or null (the plain walk) when off or none. A step reached, kept <see cref="BotWideRules.StepKeep"/> s, or without progress <see cref="BotWideRules.StepNoProgress"/> s
    /// gives way to the next pick at once (no hold); none found waits <see cref="BotWideRules.Retry"/> s.
    /// </summary>
    V3? BotWideSeizeStep(PlayerState me, PlayerState enemy, V3 stand, float gain)
    {
        if (!WideSeizeOn || Nav is not { } nav) { _wideStep = null; return null; }
        if (Flat(me.Position, enemy.Position) > BotWideRules.StepRange) { _wideStep = null; return null; }   // a distant enemy: the plain walk (capture tempo)
        double now = _connectedFor;
        if (_wideStep is { } held)
        {
            float to = Flat(me.Position, held.Spot);
            bool done = to <= BotWideRules.Arrive || now - _wideStepAt > BotWideRules.StepKeep;
            if (!done && to < _wideStepBest - 0.3f) { _wideStepBest = to; _wideStepProgressAt = now; }
            else if (!done && now - _wideStepProgressAt > BotWideRules.StepNoProgress) done = true;
            if (!done) { _wideStepTicks++; _wideThisTick = true; return held.Spot; }
            _wideStep = null; _wideStepRetryAt = now;   // the next step at once
        }
        if (now < _wideStepRetryAt) return null;
        var step = BotWideApproach.SideStep(me.Position, enemy.Position, stand, gain, BotSeed + ++_wideStepPicks, p => BotWideSnap(nav, p), s => BotSeesFrom(s, enemy), BotWideMates(me),
            gain > 0f ? BotWideRules.CapperDetour : float.PositiveInfinity);
        if (step is not { } chosen) { _wideStepsNone++; _wideStepRetryAt = now + BotWideRules.Retry; return null; }
        _wideStep = chosen; _wideStepAt = now; _wideStepBest = Flat(me.Position, chosen.Spot); _wideStepProgressAt = now; _wideSteps++;
        _wideStepTicks++; _wideThisTick = true;
        return chosen.Spot;
    }

    // ---- the measurement ("wide stats:"; switch on or off) ----

    readonly int[] _wideSeenClass = new int[3], _wideUnseenClass = new int[3];
    int _wideFirstSights, _wideFirstSightsWide;
    double _wideFirstSightSum, _wideFirstSightWideSum, _wideLastSeen = double.NegativeInfinity;
    bool _wideWasOnPlan;

    /// <summary>
    /// Per input tick (from <see cref="BotApplyAim"/>): the approach class of the bot's move against the enemy it aims at (in sight) or the nearest living enemy within
    /// <see cref="BotWideRules.Range"/> m (out of sight), and the first sight after a second or more without one (its distance, and whether a wide plan was running).
    /// </summary>
    void BotNoteWide()
    {
        bool moved = _wideThisTick; _wideThisTick = false;
        if (_client is null || _config is null || _strategy is not ClassicBotStrategy || _botExtrasTick) return;
        var me = _client.Predicted;
        if (!me.Alive || _client.Match.Effective() != MatchState.Playing) { _wideWasOnPlan = false; return; }
        double now = _connectedFor;
        var seen = _botAcqEnemy ?? _botTickEnemy;
        if (seen is { } s)
        {
            if (now - _wideLastSeen >= 1.0)
            {
                float d = Flat(me.Position, s.Position);
                _wideFirstSights++; _wideFirstSightSum += d;
                if (_wideWasOnPlan) { _wideFirstSightsWide++; _wideFirstSightWideSum += d; }
            }
            _wideLastSeen = now; _wideFightAt = now; _wideFightTarget = s.PlayerId;
        }
        _wideWasOnPlan = moved && _wide is not null;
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
                 $"seize side steps {_wideSteps}, none {_wideStepsNone}, stepping {_wideStepTicks} ticks; fight approach steps {_angleWideSteps}");
    }
}

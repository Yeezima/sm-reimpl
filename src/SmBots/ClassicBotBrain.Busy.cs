using System;
using System.Collections.Generic;
using System.Linq;
using SmNet;
using SmSim;
using N2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// Classic bots always busy (bot-busy-1210, owner 2026-12-10; test script, **ours**; rules and values in <see cref="BotBusyRules"/>): a layer on the Classic PvP brain (the Classic
/// strategy on an <c>mp_</c> or <c>cm_</c> map; the Warfront retainers, Musou Mode's bot and every other strategy never get here):
/// <list type="bullet">
/// <item>the busy pass (<see cref="BotBusyPass"/>): an input that would stand the bot still (a hold, a walk with nowhere to go, a door wait, a vantage or post hold, the retreat's cover)
/// becomes, after <see cref="BotBusyRules.Grace"/> s, an A/D strafe along a line perpendicular to a held facing: the threat direction (a heard enemy, the enemy last seen or heard, the
/// facing the hold chose, else the enemy's door or start), so a strafe never turns the bot. Exempt: the countdown, a melee attack or charge, a roll, a jump, a throw, a pick-up, the fight
/// code's own move (the A/D swing, a heavy bolter holding on its target), the test aids;</item>
/// <item>the cover pauses and peeks become a strafe-peek between the cover spot and its peek cell (half way out between the planned peeks, all the way on a peek), and a Seize capper inside
/// its point strafes A/D facing the likely enemy approach, staying inside (ClassicBotBrain.Idle.cs);</item>
/// <item>a heavy bolter that braces stays braced at least <see cref="BotBusyRules.BraceMin"/> s, turning toward threats while nothing is in sight (ClassicBotBrain.BotProfile.cs);</item>
/// <item>a share of the idle patrol legs goes anywhere on the map, and the old turning circle (the strategy had nothing) becomes a patrol over the map's points;</item>
/// <item>a map without a start area for both sides gets them from its spawns (<see cref="BotStartAreas"/>), so the plan builds (ClassicBotBrain.BotRoam.cs).</item>
/// </list>
/// Restore switches: <c>--bot-old-busy</c> (all of it), <c>--bot-old-busy-moves</c> (the busy pass, strafe-peeks, capper strafe, braced facing), <c>--bot-old-brace-hold</c>,
/// <c>--bot-old-patrol</c>, <c>--bot-old-start-areas</c>. A "busy stats:" line every 10 s with the tactics line.
/// </summary>
public sealed partial class ClassicBotBrain
{
    bool? _botOldBusy, _botOldBusyMoves, _botOldBraceHold, _botOldPatrol, _botOldStartAreas;
    /// <summary><c>--bot-old-busy</c> (restore switch): every part of the busy layer off (the brain of origin/main d03e9c910).</summary>
    bool BotOldBusy => _botOldBusy ??= CmdFlag("bot-old-busy");
    /// <summary>Test seam: the busy layer on any map (the tests' maps are not <c>mp_</c>).</summary>
    internal bool BusyOverride { get; set; }
    bool BusyBase => !BotOldBusy && _strategy is ClassicBotStrategy && (OnClassicMap || BusyOverride);
    /// <summary>The busy pass, strafe-peeks, the capper's strafe and the braced facing (off with <c>--bot-old-busy-moves</c>).</summary>
    internal bool BusyMovesOn => BusyBase && !(_botOldBusyMoves ??= CmdFlag("bot-old-busy-moves"));
    /// <summary>The 5 s minimum brace (off with <c>--bot-old-brace-hold</c>).</summary>
    internal bool BraceHoldOn => BusyBase && !(_botOldBraceHold ??= CmdFlag("bot-old-brace-hold"));
    /// <summary>The map-wide patrol legs and the patrol in place of the old turning circle (off with <c>--bot-old-patrol</c>).</summary>
    internal bool WidePatrolOn => BusyBase && !(_botOldPatrol ??= CmdFlag("bot-old-patrol"));
    /// <summary>Start areas derived from the spawns on a map without both (off with <c>--bot-old-start-areas</c>).</summary>
    internal bool StartAreasOn => BusyBase && !(_botOldStartAreas ??= CmdFlag("bot-old-start-areas"));

    BotBusyLine? _busyLineModel;
    BotBusyLine BusyLine => _busyLineModel ??= new BotBusyLine(BotSeed);
    readonly BotHeldFacing _busyFace = new();
    /// <summary>Set by the code that returns an input the busy pass must leave alone this tick (a test aid, a navigation flight, the countdown, a pick-up press).</summary>
    bool _busySkip;
    /// <summary>Set by a walk that had nowhere to go this tick (its view is the last walk's, not a choice): the busy pass faces the threat direction instead.</summary>
    bool _busyStaleYaw;
    double _busyStillSince = double.NaN;
    bool _busyStrafing;
    BracePhase _busyBracePrev = BracePhase.None;
    double _braceSince = double.NegativeInfinity;
    bool _busyBraceCounted;
    bool _busyPeekOut = true, _busyWasPeeking;
    // The "busy stats:" counts.
    double _busyStrafeTime, _busyBracedWatch, _busyPeekStrafe, _busyCapperStrafe;
    int _busyStarts, _busyWideLegs, _busyFallbackLegs, _busyBraceHeld, _busyDerivedPlans;

    /// <summary>Test seams: the busy strafe's state and the time the brace started.</summary>
    internal (V3 Anchor, int Side) BusyLineState => BusyLine.State;
    internal double BraceSinceNow => _braceSince;

    /// <summary>Per tick at the top of <see cref="BotInput"/>: the brace's start (for <see cref="BotBusyRules.BraceMin"/>) and the per-tick flags.</summary>
    void BusyTickStart(PlayerState me)
    {
        _busySkip = false; _busyStaleYaw = false;
        if (me.Brace != BracePhase.None && (_busyBracePrev == BracePhase.None || !me.Alive)) { _braceSince = _connectedFor; _busyBraceCounted = false; }
        _busyBracePrev = me.Alive ? me.Brace : BracePhase.None;
    }

    /// <summary>Whether a braced bot is still inside its minimum brace (<see cref="BotBusyRules.BraceMin"/>): it does not leave the stance yet.</summary>
    bool BraceHeld(PlayerState me)
    {
        if (!BraceHoldOn || me.Brace == BracePhase.None || _connectedFor - _braceSince >= BotBusyRules.BraceMin) return false;
        return true;
    }

    /// <summary>The threat direction for a still bot: a heard enemy, the enemy last seen or heard (fresh), <paramref name="chosen"/> (a hold's own facing), else the enemy's door or start.</summary>
    float BusyThreatYaw(PlayerState me, float? chosen)
    {
        if (BotHeard(me) is { } heard && BotBusyRules.YawTo(me.Position, heard.Position) is { } h) return h;
        if (_idleSeenAt is { } seen && _connectedFor - _idleSeenTime <= BotIdleRules.HuntMemory && BotBusyRules.YawTo(me.Position, seen) is { } s) return s;
        if (chosen is { } c) return c;
        var plan = Plan;
        V3? face = plan is not null ? plan.EnemyDoor ?? plan.EnemyStart : BotEnemySide(me) ?? _mapCentre3;
        if (face is { } f && BotBusyRules.YawTo(me.Position, f) is { } y) return y;
        return _yaw;
    }

    /// <summary>The walkable test for a strafe step (world offset from the bot), null without a graph.</summary>
    Func<N2, bool>? BusyWalkable(PlayerState me) => Nav is { } nav ? d => nav.CanWalk(me.Position, d) : null;

    /// <summary>
    /// The busy pass on the brain's input (see the class): a still input becomes a strafe facing the threat direction, a braced bot with nothing in sight faces it. Every other input
    /// passes unchanged.
    /// </summary>
    internal PlayerInput BotBusyPass(PlayerInput input)
    {
        if (_client is null || _config is null) return input;
        var me = _client.Predicted;
        double now = _connectedFor;
        if (!BusyMovesOn || _busySkip || _botExtrasTick || !me.Alive || BotGoal is not null || BotRoute is not null) { BusyEnd(); return input; }
        // A braced heavy bolter with nothing in sight keeps turning toward threats (owner: "it keeps aiming and turning toward threats"); the stance holds it in place.
        if (me.Brace != BracePhase.None)
        {
            BusyEnd();
            if (_botTickEnemy is not null || _botSawEnemy) return input;
            float watch = BusyThreatYaw(me, _busyStaleYaw || MathF.Abs(input.MoveX) + MathF.Abs(input.MoveY) > 0.05f ? null : input.Yaw);
            _yaw = watch; _pitch = 0f;
            _busyBracedWatch += _config.TickSeconds;
            return input with { MoveX = 0f, MoveY = 0f, Yaw = watch, Pitch = 0f, Buttons = input.Buttons & ~(InputButtons.Sprint | InputButtons.Fire) };
        }
        bool moves = MathF.Abs(input.MoveX) > 0.05f || MathF.Abs(input.MoveY) > 0.05f;
        const InputButtons acting = InputButtons.Melee | InputButtons.MeleeHeavy | InputButtons.Grenade | InputButtons.Interact | InputButtons.Jump;
        bool action = me.MeleeStep > 0 || me.MeleeHeld || me.MeleeHeavyHeld || me.MeleeQueued || me.Rush != RushPhase.None || Evade.Evading(me) || me.Jump != JumpPhase.None
            || !me.Grounded || me.Throwing || (input.Buttons & acting) != 0 || _navAgent is { OnJumpLink: true } or { JumpInProgress: true } or { WaitingAtTakeOff: true };
        if (moves || action || _botTickEnemy is not null) { BusyEnd(); return input; }
        if (double.IsNaN(_busyStillSince)) _busyStillSince = now;
        if (!_busyStrafing && now - _busyStillSince < BotBusyRules.Grace) return input;
        if (!_busyStrafing) { _busyStrafing = true; _busyStarts++; }
        // An enemy seen this tick (the retreat firing from its cover): the strafe faces it exactly; otherwise the held threat direction.
        bool seen = _botSawEnemy;
        float face = seen ? input.Yaw : _busyFace.Step(now, BusyThreatYaw(me, _busyStaleYaw ? null : input.Yaw));
        float half = BotRetreating ? BotBusyRules.RetreatHalf : BotBusyRules.Half;
        var (mx, my) = BusyLine.Step(now, me.Position, face, half, BusyWalkable(me));
        _yaw = face;
        if (!seen) _pitch = 0f;
        _busyStrafeTime += _config.TickSeconds;
        return input with { MoveX = mx, MoveY = my, Yaw = face, Pitch = seen ? input.Pitch : 0f, Buttons = input.Buttons & ~InputButtons.Sprint };
    }

    void BusyEnd() { _busyStillSince = double.NaN; _busyStrafing = false; }

    /// <summary>
    /// A cover pause as movement (busy layer; replaces the stand and peeks of <see cref="BotPauseInput"/>): with a peek cell, a strafe between the spot and a point half way to the peek cell,
    /// all the way out during the cycle's planned peeks; without one (a capper's pause where it stands), the busy strafe round the spot. The view stays on <paramref name="faceYaw"/>.
    /// </summary>
    PlayerInput BotBusyPauseInput(PlayerState me, uint tick, BotCoverSpot spot, IdleArea area, bool peeking, float faceYaw)
    {
        double now = _connectedFor;
        _yaw = faceYaw; _pitch = 0f;
        float span = Flat(spot.Peek, spot.Spot);
        if (span <= 0.3f)
        {
            _idleState = area.MayStand ? IdleState.CapperStand : IdleState.Pause;
            BusyLine.Anchor(spot.Spot, now);
            var (mx, my) = BusyLine.Step(now, me.Position, faceYaw, 1.0f, BusyWalkable(me));
            _busyPeekStrafe += _config!.TickSeconds;
            return new PlayerInput(tick, mx, my, _yaw, InputButtons.None, 0f);
        }
        var outEnd = peeking || span * BotBusyRules.PeekHalfWay < 0.8f ? spot.Peek : V3.Lerp(spot.Spot, spot.Peek, BotBusyRules.PeekHalfWay);
        if (peeking && !_busyWasPeeking) _busyPeekOut = true;   // a planned peek starts: out
        _busyWasPeeking = peeking;
        if (_busyPeekOut && Flat(me.Position, outEnd) <= BotBusyRules.PeekTurn) _busyPeekOut = false;
        else if (!_busyPeekOut && Flat(me.Position, spot.Spot) <= BotBusyRules.PeekTurn && !peeking) _busyPeekOut = true;
        if (peeking && !_busyPeekOut && Flat(me.Position, spot.Peek) <= BotBusyRules.PeekTurn) _busyPeekOut = false;
        var target = _busyPeekOut ? outEnd : spot.Spot;
        _idleState = peeking ? IdleState.Peek : IdleState.Pause;
        _busyPeekStrafe += _config!.TickSeconds;
        var to = new Vector2(target.X - me.Position.X, target.Y - me.Position.Y);
        if (to.LengthSquared() < 1e-4f) { _busyPeekOut = !_busyPeekOut; to = new Vector2(spot.Peek.X - spot.Spot.X, spot.Peek.Y - spot.Spot.Y); }
        return BotMoveInput(tick, to.Normalized() * BotBusyRules.Speed, InputButtons.None);
    }

    /// <summary>
    /// A Seize capper inside its point with nothing in sight (owner 2026-12-10: "it stays inside the capture area and A/D strafes facing the likely enemy approach. No standing still and no
    /// circles"): the busy strafe round its stand, never out of the inner part of the capture zone, facing the likely approach (a heard enemy, the enemy last seen, else the enemy's door).
    /// </summary>
    internal PlayerInput BotBusyCapperInput(PlayerState me, uint tick, int point, ControlPointInfo goal, V3 stand)
    {
        double now = _connectedFor;
        _idleCtx = IdleCtx.Capper;
        _idleState = IdleState.CapperStand;
        float inside = goal.Radius * BotPointInside;
        float approach = BusyThreatYaw(me, BotBusyRules.YawTo(me.Position, IdleFace(me, Plan)));
        float face = _busyFace.Step(now, approach);
        BusyLine.Anchor(stand, now);
        float half = Math.Clamp(inside * 0.6f, 0.75f, 2.0f);
        var centre = goal.Center;
        var (mx, my) = BusyLine.Step(now, me.Position, face, half, BusyWalkable(me), p => Flat(p, centre) <= inside * 0.95f);
        _yaw = face; _pitch = 0f;
        _botNote = $"idle (point {PointLetter(point)}): strafing";
        _busyCapperStrafe += _config!.TickSeconds;
        // Pushed out of the inner zone: back toward the stand first.
        if (Flat(me.Position, centre) > inside * 0.95f && (stand - me.Position) is var back && back.X * back.X + back.Y * back.Y > 1e-4f)
            return BotMoveInput(tick, new Vector2(back.X, back.Y).Normalized() * BotBusyRules.Speed, InputButtons.None);
        return new PlayerInput(tick, mx, my, face, InputButtons.None, 0f);
    }

    // ---- the sticky target ----

    bool? _botOldTarget;
    /// <summary>The sticky fight target (off with <c>--bot-old-target</c> and with every busy part off).</summary>
    internal bool StickyTargetOn => BusyBase && !(_botOldTarget ??= CmdFlag("bot-old-target"));
    int _stickyTarget = -1;
    int _busyTargetKeeps, _busyTargetSwitches;

    /// <summary>
    /// The target fought last, kept while it can still be fought (<see cref="BotCanFight"/>) and no other enemy that can be fought is nearer than <see cref="BotBusyRules.TargetSwitch"/> of its
    /// distance (the base runs: 4 in 10 of the strafing bots' big view jumps flipped back within half a second, the nearest-enemy pick swapping between two enemies at about the same
    /// distance). Null when there is none to keep (the nearest-first pick runs then).
    /// </summary>
    PlayerState? BotStickyTarget(PlayerState me, out float distance)
    {
        distance = float.MaxValue;
        if (_stickyTarget < 0 || !StickyTargetOn) return null;
        PlayerState? kept = null;
        foreach (var o in _lastOthers) if (o.PlayerId == _stickyTarget) { kept = o; break; }
        if (kept is not { Alive: true } k || !(me.Team == Team.None || World.Hostile(me.Team, k.Team)) || !BotCanFight(me, k, out float keptAt)) { _stickyTarget = -1; return null; }
        float within = keptAt * BotBusyRules.TargetSwitch;
        foreach (var o in _lastOthers.Where(o => o.Alive && o.PlayerId != k.PlayerId && (me.Team == Team.None || World.Hostile(me.Team, o.Team)))
                     .OrderBy(o => System.Numerics.Vector3.DistanceSquared(o.Position, me.Position)))
        {
            float flat = Flat(o.Position, me.Position);
            if (flat >= within) break;
            if (BotCanFight(me, o, out float d)) { _stickyTarget = o.PlayerId; _busyTargetSwitches++; distance = d; return o; }
        }
        BotCanFight(me, k, out keptAt);   // the note names the kept target again
        _busyTargetKeeps++;
        distance = keptAt;
        return k;
    }

    // ---- patrols over the whole map ----

    /// <summary>A map-wide patrol point for an idle patrol leg (roam points, lanes, route middles and capture points outside the no-loiter zone), by the cycle's draw; null when none.</summary>
    V3? BusyWidePatrolPoint(PlayerState me, BotMapPlan plan, Random rng)
    {
        var points = new List<V3>(plan.RoamPoints);
        points.AddRange(plan.Lanes);
        foreach (var r in plan.Routes) if (r.Count > 2) points.Add(r[r.Count / 2]);
        if (_navMap is { } map) points.AddRange(map.ControlPoints.Select(p => p.Position));
        points.RemoveAll(p => plan.InNoLoiterZone(p) || Flat(p, me.Position) < 15f);
        if (points.Count == 0) return null;
        var pick = points[rng.Next(points.Count)];
        return BotIdleSnap(pick, plan) ?? pick;
    }

    int _fallbackIndex = -1;
    V3? _fallbackGoal;
    double _fallbackSince;

    /// <summary>
    /// The strategy had nothing for the bot (no plan, no enemy to chase, at the map centre): instead of the old turning circle, a patrol over the map's points (spawns, capture points, start
    /// areas, the centre; the enemy's own start left out), walked one after another by the bot's seed. Null on a map without points (the circle stays).
    /// </summary>
    PlayerInput? BotFallbackPatrol(PlayerState me, uint tick)
    {
        if (!WidePatrolOn || _client?.Collision is null || _navMap is not { } map) return null;
        var points = new List<V3>();
        points.AddRange(map.ControlPoints.Select(p => p.Position));
        points.AddRange(map.Spawns.Select(s => s.Position));
        if (_mapCentre3 is { } c) points.Add(c);
        var enemySide = BotEnemySide(me);
        if (enemySide is { } e) points.RemoveAll(p => Flat(p, e) < BotMapPlan.NoLoiterRadius);
        if (points.Count == 0) return null;
        bool reached = _fallbackGoal is { } g && (Flat(me.Position, g) <= 3f || _connectedFor - _fallbackSince > BotIdleRules.LegTimeout);
        if (_fallbackGoal is null || reached)
        {
            _fallbackIndex = _fallbackIndex < 0 ? BotSeed * 7 % points.Count : (_fallbackIndex + 1 + BotSeed % 3) % points.Count;
            _fallbackGoal = points[_fallbackIndex];
            if (Flat(me.Position, _fallbackGoal.Value) <= 3f) _fallbackGoal = points[(_fallbackIndex + 1) % points.Count];
            _fallbackSince = _connectedFor;
            _busyFallbackLegs++;
            NoteIdle($"patrol (no plan) to {_fallbackGoal.Value.X:F0},{_fallbackGoal.Value.Y:F0},{_fallbackGoal.Value.Z:F0}");
        }
        _botNote = $"patrol (no plan) {Flat(me.Position, _fallbackGoal.Value):F0} m";
        return BotWalkTo(me, tick, _fallbackGoal.Value, "patrol");
    }

    /// <summary>The "busy stats:" line (every 10 s with the tactics line).</summary>
    void LogBotBusy()
    {
        if (_strategy is not ClassicBotStrategy) return;
        GD.Print($"t {_connectedFor:F1} s: id {_client!.PlayerId} busy stats{(BusyBase ? "" : " (old)")}: strafes {_busyStarts} ({_busyStrafeTime:F1} s), strafe-peek {_busyPeekStrafe:F1} s, capper strafe {_busyCapperStrafe:F1} s, " +
                 $"braced watch {_busyBracedWatch:F1} s, braces held to {BotBusyRules.BraceMin:F0} s {_busyBraceHeld}, wide patrol legs {_busyWideLegs}, patrol legs without a plan {_busyFallbackLegs}, plans from derived start areas {_busyDerivedPlans}, target kept {_busyTargetKeeps} ticks, switched {_busyTargetSwitches}");
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using SmNet;
using SmSim;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// Classic bots always busy, round 2 (bot-busy-1210; test script, **ours**; rules and values in <see cref="BotAngleRules"/>), on the ranged fight of a Classic PvP bot (the Classic strategy on
/// an <c>mp_</c> or <c>cm_</c> map, with the busy layer on):
/// <list type="bullet">
/// <item>the held fight facing (<see cref="BotFightFaceStep"/>, <see cref="BotFightFacing"/>): the view stays on one facing while the target moves a little, the shot follows the target through
/// the protocol's shot offset, and the A/D swing runs across the held facing, so a fight strafe does not sweep the view; off with <c>--bot-old-fight-face</c>;</item>
/// <item>the angle spot (<see cref="BotAngleInput"/>, <see cref="BotFightAngle"/>): instead of walking at the enemy (beyond the band) or standing in the line (inside it), the bot walks, firing,
/// to a graph cell at its weapon's ideal range (<see cref="BotAngleRules.IdealRange"/>) that sees the enemy from the side or beside a wall, away from teammates near the same enemy, and swings
/// A/D there; picked again every 5-8 s, when the enemy moved or the spot lost sight of it. Off with <c>--bot-old-angle</c>. Not for a heavy bolter holding on its target, a bot on a post, a
/// melee push or a Seize capper (they keep their own moves).</item>
/// </list>
/// Melee (the push, the jump, the charge, the stand-and-tap) is decided before either and is unchanged.
/// </summary>
public sealed partial class ClassicBotBrain
{
    bool? _botOldFightFace, _botOldAngle;
    /// <summary>The held fight facing (off with <c>--bot-old-fight-face</c> and with every busy part off).</summary>
    internal bool FightFaceOn => BusyBase && !BotOldTactics && !BotOldStrafe && !(_botOldFightFace ??= CmdFlag("bot-old-fight-face"));
    /// <summary>The angle spots (off with <c>--bot-old-angle</c> and with every busy part off).</summary>
    internal bool FightAngleOn => BusyBase && ProfilesOn && !BotOldTactics && !(_botOldAngle ??= CmdFlag("bot-old-angle"));

    readonly BotFightFacing _fightFacing = new();
    /// <summary>This tick's shot lead (radians, added to the shot's yaw offset by <see cref="BotApplyAim"/> on an aimed tick); 0 unless the held facing set it.</summary>
    float _botFaceLead;
    /// <summary>The exact bearing to the fought target this tick (before the held facing), for the measurements.</summary>
    float _botFaceBearing;

    /// <summary>Test seams: the held facing and the angle spot now.</summary>
    internal float FightFaceNow => _fightFacing.Face;
    internal V3? AngleSpotNow => _angleSpot;
    internal bool AngleHoldsNow => _botAngleHolds;

    /// <summary>
    /// The held fight facing for this ranged-fight tick (<see cref="BotFightFacing"/>): <see cref="_yaw"/> (the exact bearing to the target on entry) becomes the held facing and
    /// <see cref="_botFaceLead"/> the shot's lead toward the target. Unchanged when off.
    /// </summary>
    void BotFightFaceStep()
    {
        _botFaceBearing = _yaw;
        if (!FightFaceOn || _config is null) return;
        var (face, lead) = _fightFacing.Step(_connectedFor, _config.TickSeconds, _yaw);
        _faceLastAt = _connectedFor;
        _faceLeadSum += MathF.Abs(lead);
        _faceTicks++;
        _yaw = face;
        _botFaceLead = lead;
    }

    double _faceLastAt = double.NegativeInfinity;
    int _faceKeepTicks;

    /// <summary>
    /// Sight lost for a moment (<see cref="BotAngleRules.FaceKeep"/>): an input of a tick without a fought target keeps the held fight facing, its move turned to go the same way in the world and
    /// Sprint dropped, so the view does not swing to the walk and back when the target shows again. Not for an action (melee, charge, roll, jump, throw, pick-up), a navigation jump, a test aid
    /// or added content's bot. Unchanged when the held facing is off.
    /// </summary>
    internal PlayerInput BotFightFaceKeep(PlayerInput input)
    {
        if (!FightFaceOn || _client is null || _botTickEnemy is not null || _busySkip || _botExtrasTick || _connectedFor - _faceLastAt > BotAngleRules.FaceKeep) return input;
        var me = _client.Predicted;
        const InputButtons acting = InputButtons.Melee | InputButtons.MeleeHeavy | InputButtons.Grenade | InputButtons.Interact | InputButtons.Jump;
        if (!me.Alive || me.MeleeStep > 0 || me.Rush != RushPhase.None || Evade.Evading(me) || me.Jump != JumpPhase.None || me.Throwing || (input.Buttons & acting) != 0
            || _navAgent is { OnJumpLink: true } or { JumpInProgress: true } or { WaitingAtTakeOff: true })
            return input;
        float face = _fightFacing.Face;
        float dy = BotBusyRules.Wrap(face - input.Yaw);
        float c = MathF.Cos(dy), s = MathF.Sin(dy);
        float mx = input.MoveX * c + input.MoveY * s, my = -input.MoveX * s + input.MoveY * c;
        _yaw = face;
        _faceKeepTicks++;
        return input with { Yaw = face, MoveX = Math.Clamp(mx, -1f, 1f), MoveY = Math.Clamp(my, -1f, 1f), Buttons = input.Buttons & ~InputButtons.Sprint };
    }

    /// <summary>A throw (or another exact aim) took the view this tick: no lead, and the held facing continues from the view.</summary>
    void BotFightFaceExact()
    {
        _botFaceLead = 0f;
        if (FightFaceOn) _fightFacing.Set(_connectedFor, _yaw);
    }

    // ---- the angle spot ----

    V3? _angleSpot;
    int _angleTarget = -1;
    V3 _angleEnemyAt;
    double _angleAt, _angleKeep, _angleRetryAt, _angleCheckAt, _angleProgressAt;
    float _angleBest;
    bool _angleArrived, _botAngleHolds;
    int _anglePicks, _angleFails, _angleDrops, _angleMoveTicks, _angleHoldTicks, _angleFlankTicks, _angleRangeTicks, _angleFightTicks, _anglePickCount;
    double _faceLeadSum; int _faceTicks;

    /// <summary>The ideal range (m) of the weapon in hand for this bot (<see cref="BotAngleRules.IdealRange"/> of its profile band).</summary>
    internal float BotIdealRange(PlayerState me) => BotAngleRules.IdealRange(Profile.BandMin, Profile.BandMax, _config is null ? null : Loadouts.InHand(_config, me));

    /// <summary>Whether the enemy's chest is in sight from a standing bot's eye at <paramref name="spot"/> (always without map collision).</summary>
    bool BotSeesFrom(V3 spot, PlayerState target)
    {
        if (_client?.Collision is not { } world) return true;
        var from = spot + new V3(0, 0, _config!.EyeHeight);
        var to = target.Position + new V3(0, 0, AimHeightOf(target));
        var line = to - from;
        float length = line.Length();
        return length <= 0.3f || world.Weapons.Raycast(from, line / length, length - 0.15f) is null;
    }

    /// <summary>A wall beside <paramref name="spot"/>: 1 to 4 of 8 directions blocked within 1.5 m at waist height (the plan's cover test; never without collision).</summary>
    bool BotCoveredAt(V3 spot)
    {
        if (_client?.Collision is not { } world) return false;
        int blocked = 0;
        for (int k = 0; k < 8; k++)
        {
            float a = k * MathF.PI / 4f;
            if (world.Weapons.Raycast(spot + new V3(0, 0, 1.0f), new V3(MathF.Cos(a), MathF.Sin(a), 0), 1.5f) is not null) blocked++;
        }
        return blocked is >= 1 and <= 4;
    }

    /// <summary>
    /// The angle spot's move this ranged-fight tick (see the class): the walk to the spot, firing (<paramref name="buttons"/>), or null when the bot is at its spot (it swings there; see
    /// <see cref="_botAngleHolds"/>), has none, or the rule is off.
    /// </summary>
    PlayerInput? BotAngleInput(PlayerState me, PlayerState target, uint tick, InputButtons buttons)
    {
        _botAngleHolds = false;
        if (!FightAngleOn || _config is null || Nav is not { } nav || BotHoldsOnTarget || _strategy.Post(this, me) is not null || PushTarget() is not null
            || (SeizeGround && !BotOldSeize && _seizeCapper))
        { _angleSpot = null; return null; }
        double now = _connectedFor;
        float ideal = BotIdealRange(me);
        bool repick;
        if (_angleSpot is not { } held) repick = now >= _angleRetryAt;
        else
        {
            repick = now - _angleAt >= _angleKeep || target.PlayerId != _angleTarget || Flat(target.Position, _angleEnemyAt) > BotAngleRules.EnemyMoved;
            if (!repick && now - _angleCheckAt >= BotAngleRules.Recheck)
            {
                _angleCheckAt = now;
                repick = MathF.Abs(Flat(held, target.Position) - ideal) > BotAngleRules.RangeFit * ideal * 1.3f || !BotSeesFrom(held, target);
            }
        }
        if (repick)
        {
            var mates = _lastOthers.Where(o => o.Alive && me.Team != Team.None && o.Team == me.Team && o.PlayerId != me.PlayerId && Flat(o.Position, target.Position) <= BotAngleRules.MateNear)
                .Select(o => o.Position).ToList();
            var plan = Plan;
            _anglePickCount++;
            var pick = BotFightAngle.Pick(me.Position, target.Position, target.Yaw, ideal, mates, BotSeed + _anglePickCount,
                p => nav.Nearest(p, 3f, 3f) is var n and >= 0 && nav.Position(n) is var at && !(plan?.InNoLoiterZone(at) ?? false) ? at : null,
                s => BotSeesFrom(s, target), BotCoveredAt);
            if (pick is not { } chosen) { _angleSpot = null; _angleFails++; _angleRetryAt = now + BotAngleRules.Retry; return null; }
            bool same = _angleSpot is { } old && Flat(old, chosen.Spot) < 1.5f;
            _angleSpot = chosen.Spot; _angleTarget = target.PlayerId; _angleEnemyAt = target.Position; _angleAt = now; _angleCheckAt = now;
            _angleKeep = BotAngleRules.KeepMin + (BotAngleRules.KeepMax - BotAngleRules.KeepMin) * (((BotSeed * 31 + _anglePickCount * 17) % 100) / 100.0);
            if (!same) { _angleArrived = false; _angleBest = Flat(me.Position, chosen.Spot); _angleProgressAt = now; _anglePicks++; }
        }
        if (_angleSpot is not { } spot) return null;   // none yet and the retry not due: the old advance and back-off
        float to = Flat(me.Position, spot);
        if (to <= BotAngleRules.Arrive) _angleArrived = true;
        else if (to > BotAngleRules.Leave) _angleArrived = false;
        if (_angleArrived)
        {
            // An approach step reached while still far beyond the ideal range: the next step at once (no 5-8 s stand-off at long range).
            if (Flat(me.Position, target.Position) > ideal * (1f + BotAngleRules.RangeFit) + BotAngleRules.ApproachBeyond) _angleAt = double.NegativeInfinity;
            _botAngleHolds = true; _angleHoldTicks++; return null;
        }
        if (to < _angleBest - 0.3f) { _angleBest = to; _angleProgressAt = now; }
        else if (now - _angleProgressAt > BotAngleRules.NoProgress) { _angleSpot = null; _angleDrops++; _angleRetryAt = now + BotAngleRules.Retry; return null; }
        var (dir, speed, arrived, _) = BotSteer(me, spot, $"angle on P{target.PlayerId}");
        bool flies = _navAgent?.Path is { } path && path.Waypoints.Skip(Math.Max(_navAgent.Waypoint, 0)).Take(6).Any(w => w.Kind == NavLinkKind.Jump);
        if (arrived) { _angleArrived = true; _botAngleHolds = true; _angleHoldTicks++; return null; }
        if (dir.LengthSquared() < 1e-6f || flies) return null;
        _botSwingSeen = double.NegativeInfinity;   // the A/D swing takes a new spot when the bot gets there
        _angleMoveTicks++;
        _botNote = $"fighting P{target.PlayerId}: to an angle {to:F0} m";
        return BotMoveInput(tick, dir * MathF.Min(speed, 1f), (buttons & ~InputButtons.Sprint) | _navJump);
    }

    /// <summary>The measurements of every ranged-fight tick (switches on or off): the bot off the target's facing by <see cref="BotAngleRules.FlankDegrees"/> or more, and within the ideal range's fit.</summary>
    void BotNoteAngle(PlayerState me, PlayerState target)
    {
        if (_config is null) return;
        float ideal = BotIdealRange(me);
        _traceOff = BotAngleRules.OffFacing(target.Position, target.Yaw, me.Position);
        _traceRange = Flat(me.Position, target.Position);
        _traceIdeal = ideal;
        _angleFightTicks++;
        if (_traceOff >= BotAngleRules.FlankDegrees) _angleFlankTicks++;
        if (MathF.Abs(_traceRange - ideal) <= BotAngleRules.RangeFit * ideal) _angleRangeTicks++;
    }

    /// <summary>This tick's fight measurements for the trace (degrees off the target's facing, range, ideal range; -1 outside a ranged fight).</summary>
    float _traceOff = -1f, _traceRange = -1f, _traceIdeal = -1f;

    /// <summary>The fight part of the "busy stats:" line.</summary>
    string BotAngleLog => $"fight face {(FightFaceOn ? "on" : "off")} (kept after sight lost {_faceKeepTicks} ticks, mean lead {(_faceTicks > 0 ? _faceLeadSum / _faceTicks * 180.0 / Math.PI : 0):F1} deg), angle {(FightAngleOn ? "on" : "off")}: picks {_anglePicks}, none {_angleFails}, " +
        $"given up {_angleDrops}, walking {_angleMoveTicks} ticks, at spot {_angleHoldTicks}, fight ticks {_angleFightTicks}, flank {_angleFlankTicks}, in ideal range {_angleRangeTicks}";
}

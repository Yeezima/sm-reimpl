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
    bool? _botOldFightFace, _botOldAngle, _botOldReface, _botOldSprint, _botOldFlank, _botOldAcquire;
    /// <summary>The held fight facing (off with <c>--bot-old-fight-face</c> and with every busy part off).</summary>
    internal bool FightFaceOn => BusyBase && !BotOldTactics && !BotOldStrafe && !(_botOldFightFace ??= CmdFlag("bot-old-fight-face"));
    /// <summary>The angle spots (off with <c>--bot-old-angle</c> and with every busy part off).</summary>
    internal bool FightAngleOn => BusyBase && ProfilesOn && !BotOldTactics && !(_botOldAngle ??= CmdFlag("bot-old-angle"));
    /// <summary>Round 3 (review F2): the held facing re-faces at round 1's speed and holds the trigger while the lead is clamped (<c>--bot-old-reface</c>: round 2's flat 90 deg/s, firing on).</summary>
    internal bool RefaceOn => FightFaceOn && !(_botOldReface ??= CmdFlag("bot-old-reface"));
    /// <summary>Round 3 (review F3): the kept facing keeps a forward walk's Sprint and lets a sideways run go; the angle walk sprints while reloading (<c>--bot-old-sprint</c>: round 2's keep without Sprint).</summary>
    internal bool KeepSprintOn => FightFaceOn && !(_botOldSprint ??= CmdFlag("bot-old-sprint"));
    /// <summary>Round 3 (review F1, F7): the flank on an enemy busy with a teammate, the kept spot and the remembered given-up spots, the spread on approach steps, the flank strafe at a spot,
    /// a Seize defender's spots inside its area (<c>--bot-old-flank</c>: round 2's picker).</summary>
    internal bool FlankOn => FightAngleOn && !(_botOldFlank ??= CmdFlag("bot-old-flank"));
    /// <summary>Round 3 (owner card "Smooth the turn"): the smoothed turn toward a newly seen enemy (<c>--bot-old-acquire</c>: the snap; also off with every busy part off).</summary>
    internal bool AcquireOn => BusyBase && !BotOldTactics && !(_botOldAcquire ??= CmdFlag("bot-old-acquire"));

    readonly BotFightFacing _fightFacing = new();
    /// <summary>This tick's shot lead (radians, added to the shot's yaw offset by <see cref="BotApplyAim"/> on an aimed tick); 0 unless the held facing set it.</summary>
    float _botFaceLead;
    /// <summary>The exact bearing to the fought target this tick (before the held facing), for the measurements.</summary>
    float _botFaceBearing;
    /// <summary>Round 3: this tick's shot cannot reach the target from the view (the lead is clamped): <see cref="BotApplyAim"/> holds the trigger on an aimed tick (not a charge being held).</summary>
    bool _botFaceHoldFire;
    /// <summary>Round 3: the enemy this tick's input aims at (the fight, the Seize walk, the retreat), for the turn toward a newly seen enemy; null without one.</summary>
    PlayerState? _botAcqEnemy;
    /// <summary>The view sent last tick (after the aim error), where a turn toward a newly seen enemy starts.</summary>
    float _botSentYaw;
    readonly BotAcquireTurn _acquire = new();
    int _acqTicks, _faceFireHeld, _keepSprintTicks, _keepReleases;

    /// <summary>Test seams: the held facing and the angle spot now.</summary>
    internal float FightFaceNow => _fightFacing.Face;
    internal V3? AngleSpotNow => _angleSpot;
    internal bool AngleHoldsNow => _botAngleHolds;

    /// <summary>
    /// The held fight facing for this ranged-fight tick (<see cref="BotFightFacing"/>): <see cref="_yaw"/> (the exact bearing to the target on entry) becomes the held facing and
    /// <see cref="_botFaceLead"/> the shot's lead toward the target. Unchanged when off.
    /// </summary>
    void BotFightFaceStep(PlayerState me, PlayerState target)
    {
        _botFaceBearing = _yaw;
        if (!FightFaceOn || _config is null) return;
        // Round 3 (review F2): the re-face at round 1's speed: at once beyond the close range, the close-range turn cap of the skill step inside it (when that limit applies to this bot).
        float rate = !RefaceOn ? BotAngleRules.RoundTwoTurnRate * MathF.PI / 180f
            : BotTurnLimitOn && System.Numerics.Vector3.Distance(target.Position, me.Position) <= BotTurnLimit.CloseRange ? BotTurnLimit.CapRadiansPerSecond(SkillStep) : float.PositiveInfinity;
        var (face, lead, clamped) = _fightFacing.Step(_connectedFor, _config.TickSeconds, _yaw, rate);
        _faceLastAt = _connectedFor;
        _faceKeepReleased = false;
        _faceLeadSum += MathF.Abs(lead);
        _faceTicks++;
        _yaw = face;
        _botFaceLead = lead;
        _botFaceHoldFire = clamped && RefaceOn;
    }

    double _faceLastAt = double.NegativeInfinity;
    int _faceKeepTicks;
    bool _faceKeepReleased;

    /// <summary>
    /// Sight lost for a moment (<see cref="BotAngleRules.FaceKeep"/>): an input of a tick without a fought target keeps the held fight facing, its move turned to go the same way in the world and
    /// Sprint dropped, so the view does not swing to the walk and back when the target shows again. Not for an action (melee, charge, roll, jump, throw, pick-up), a navigation jump, a test aid
    /// or added content's bot. Unchanged when the held facing is off.
    /// <para>Round 3: never on a tick that aims at an enemy by another path (the low-health retreat firing, the Seize walk firing: <see cref="_botAimNow"/>, Fire or Aim; review B1, a fix, not
    /// switched). With <see cref="KeepSprintOn"/> (review F3) a walk within <see cref="BotAngleRules.FaceKeepSprintCone"/> degrees of the facing keeps its Sprint, and a walk that wants Sprint
    /// farther off ends the keep after <see cref="BotAngleRules.FaceKeepSprintAfter"/> s (it faces its run; the next fight's turn is the smoothed one).</para>
    /// </summary>
    internal PlayerInput BotFightFaceKeep(PlayerInput input)
    {
        if (!FightFaceOn || _client is null || _botTickEnemy is not null || _busySkip || _botExtrasTick || _faceKeepReleased || _connectedFor - _faceLastAt > BotAngleRules.FaceKeep) return input;
        if (_botAimNow || (input.Buttons & (InputButtons.Fire | InputButtons.Aim)) != 0) return input;   // review B1: another path aims at an enemy this tick
        var me = _client.Predicted;
        if (BotActing(me, input)) return input;
        float face = _fightFacing.Face;
        float dy = BotBusyRules.Wrap(face - input.Yaw);
        float c = MathF.Cos(dy), s = MathF.Sin(dy);
        float mx = input.MoveX * c + input.MoveY * s, my = -input.MoveX * s + input.MoveY * c;
        var buttons = input.Buttons & ~InputButtons.Sprint;
        if (KeepSprintOn && (input.Buttons & InputButtons.Sprint) != 0 && mx * mx + my * my > 0.04f)
        {
            float off = MathF.Abs(MathF.Atan2(mx, my)) * 180f / MathF.PI;   // the walk's angle off the facing (0: straight ahead)
            if (off <= BotAngleRules.FaceKeepSprintCone) { buttons |= InputButtons.Sprint; _keepSprintTicks++; }
            else if (_connectedFor - _faceLastAt > BotAngleRules.FaceKeepSprintAfter) { _faceKeepReleased = true; _keepReleases++; return input; }
        }
        _yaw = face;
        _faceKeepTicks++;
        _keptLastTick = true;
        return input with { Yaw = face, MoveX = Math.Clamp(mx, -1f, 1f), MoveY = Math.Clamp(my, -1f, 1f), Buttons = buttons };
    }

    /// <summary>
    /// Whether this tick is an action that owns the view (dead, melee, charge, roll, jump, throw, pick-up) or, with <paramref name="nav"/>, a walk on a navigation jump link (the agent's state;
    /// a fight's own walks leave a path over a jump link alone, so the turn toward a new enemy does not ask).
    /// </summary>
    bool BotActing(PlayerState me, PlayerInput input, bool nav = true)
    {
        const InputButtons acting = InputButtons.Melee | InputButtons.MeleeHeavy | InputButtons.Grenade | InputButtons.Interact | InputButtons.Jump;
        return !me.Alive || me.MeleeStep > 0 || me.Rush != RushPhase.None || Evade.Evading(me) || me.Jump != JumpPhase.None || me.Throwing || (input.Buttons & acting) != 0
            || (nav && _navAgent is { OnJumpLink: true } or { JumpInProgress: true } or { WaitingAtTakeOff: true });
    }

    readonly BotAcquireTurn _keepExit = new();
    bool _keptLastTick, _keptPrev;
    int _keepExitTicks;

    /// <summary>
    /// Round 3 (with the turn toward a new enemy, <c>--bot-old-acquire</c>): when the 1 s kept facing ends (its time is up or a sideways run let it go) the view turns from the kept facing to the
    /// walk's at the same rate (<see cref="BotAngleRules.AcquireRate"/>) instead of snapping, its move turned to go the same way in the world and Sprint dropped while the view is more than
    /// <see cref="BotAngleRules.FaceKeepSprintCone"/> degrees off the walk. A fight tick, an action or a navigation jump ends the turn.
    /// </summary>
    internal PlayerInput BotKeepExitPass(PlayerInput input)
    {
        bool keptNow = _keptLastTick, keptBefore = _keptPrev;
        _keptLastTick = false; _keptPrev = keptNow;
        if (keptNow || !AcquireOn || _client is null || _config is null || _busySkip || _botExtrasTick || _botAcqEnemy is not null || _botAimNow) { _keepExit.NoFight(); return input; }
        var me = _client.Predicted;
        if (BotActing(me, input)) { _keepExit.NoFight(); return input; }
        if (!keptBefore && !_keepExit.Active) return input;   // only right after a kept tick, or a turn under way
        float rate = BotAngleRules.AcquireRate[BotSkillSteps.Clamp(SkillStep) - BotSkillSteps.Min] * MathF.PI / 180f;
        float view = _keepExit.Step(_config.TickSeconds, -2, input.Yaw, _botSentYaw, rate);
        if (view == input.Yaw) return input;
        _keepExitTicks++;
        float dy = BotBusyRules.Wrap(view - input.Yaw);
        float c = MathF.Cos(dy), s = MathF.Sin(dy);
        float mx = input.MoveX * c + input.MoveY * s, my = -input.MoveX * s + input.MoveY * c;
        var buttons = MathF.Abs(dy) > BotAngleRules.FaceKeepSprintCone * MathF.PI / 180f ? input.Buttons & ~InputButtons.Sprint : input.Buttons;
        _yaw = view;
        return input with { Yaw = view, MoveX = Math.Clamp(mx, -1f, 1f), MoveY = Math.Clamp(my, -1f, 1f), Buttons = buttons };
    }

    /// <summary>Whether the turn toward <paramref name="target"/> (newly seen) runs or would start this tick: the jump-pack jump and the roll wait for it (the view would snap with them).</summary>
    bool BotAcquiring(PlayerState target)
    {
        if (!AcquireOn || _client is null) return false;
        var me = _client.Predicted;
        float bearing = MathF.Atan2(-(target.Position.X - me.Position.X), target.Position.Y - me.Position.Y);
        return _acquire.WouldTurn(target.PlayerId, bearing, _botSentYaw);
    }

    /// <summary>
    /// Round 3 (owner card "Smooth the turn", 2026-12-10; <see cref="BotAcquireTurn"/>): on a tick that aims at an enemy newly in sight (or another enemy than last tick's) the view swings from
    /// where it was toward the wanted aim at <see cref="BotAngleRules.AcquireRate"/> degrees per second for the bot's skill step instead of snapping, its move turned to go the same way in the
    /// world; the shot is led toward the target within <see cref="BotAngleRules.ShotLead"/> degrees, and farther off the trigger is held (<see cref="_botFaceHoldFire"/>). Not for an action, a
    /// navigation jump, a test aid or added content's bot. Off with <c>--bot-old-acquire</c>.
    /// </summary>
    internal PlayerInput BotAcquirePass(PlayerInput input)
    {
        if (!AcquireOn || _client is null || _config is null || _busySkip || _botExtrasTick) { _acquire.NoFight(); return input; }
        var me = _client.Predicted;
        if (_botAcqEnemy is not { } enemy || !me.Alive) { _acquire.NoFight(); return input; }
        if (BotActing(me, input, nav: false)) { _acquire.Taken(enemy.PlayerId); return input; }
        float rate = BotAngleRules.AcquireRate[BotSkillSteps.Clamp(SkillStep) - BotSkillSteps.Min] * MathF.PI / 180f;
        float view = _acquire.Step(_config.TickSeconds, enemy.PlayerId, input.Yaw, _botSentYaw, rate);
        if (view == input.Yaw) return input;
        _acqTicks++;
        float dy = BotBusyRules.Wrap(view - input.Yaw);
        float c = MathF.Cos(dy), s = MathF.Sin(dy);
        float mx = input.MoveX * c + input.MoveY * s, my = -input.MoveX * s + input.MoveY * c;
        float bearing = MathF.Atan2(-(enemy.Position.X - me.Position.X), enemy.Position.Y - me.Position.Y);
        float rest = BotBusyRules.Wrap(bearing - view);
        const float most = BotAngleRules.ShotLead * MathF.PI / 180f;
        _botFaceLead = Math.Clamp(rest, -most, most);
        _botFaceHoldFire = MathF.Abs(rest) > most;
        _yaw = view;
        if (FightFaceOn && _botTickEnemy is not null) _fightFacing.Set(_connectedFor, view);   // the held facing goes on from the view
        return input with { Yaw = view, MoveX = Math.Clamp(mx, -1f, 1f), MoveY = Math.Clamp(my, -1f, 1f) };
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
    bool _angleArrived, _botAngleHolds, _angleBusyPick, _botAngleFlankStrafe, _angleRetryBusy;
    int _angleBlind;
    int _anglePicks, _angleFails, _angleDrops, _angleMoveTicks, _angleHoldTicks, _angleFlankTicks, _angleRangeTicks, _angleFightTicks, _anglePickCount;
    int _angleFlankPicks, _angleBusyTicks, _angleBusyFightTicks, _angleBusyFlankTicks, _angleKeptOnSwitch, _angleSprintTicks, _angleFlankStrafeTicks;
    double _faceLeadSum; int _faceTicks;
    /// <summary>sg-bot-flank-1212: approach steps picked with the wide approach on (the "wide stats:" line).</summary>
    int _angleWideSteps;
    /// <summary>Round 3 (review F1): spots given up lately (not reached), each with the time it is forgotten.</summary>
    readonly List<(V3 Spot, double Until)> _angleGivenUp = new();
    /// <summary>Round 3 (review F7): a Seize defender fighting inside its area keeps its spots within it (centre, radius m); null otherwise. Set by the Seize walk each tick.</summary>
    (V3 Centre, float Radius)? _seizeFightArea;
    /// <summary>The ideal range (m) of the weapon in hand for this bot (<see cref="BotAngleRules.IdealRange"/> of its profile band).</summary>
    internal float BotIdealRange(PlayerState me) => BotAngleRules.IdealRange(Profile.BandMin, Profile.BandMax, _config is null ? null : Loadouts.InHand(_config, me));

    /// <summary>Whether the enemy's chest is in sight from a standing bot's eye at <paramref name="spot"/> (always without map collision).</summary>
    bool BotSeesFrom(V3 spot, PlayerState target)
    {
        if (_client?.Collision is not { } world) return true;
        var from = spot + new V3(0, 0, _config!.EyeHeight);
        var to = target.Position + new V3(0, 0, AimHeightOf(target));
        if (_client.SightBlocked(from, to)) return false;   // stims-1213 T3: smoke (false by default)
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
    /// Round 3 (review F1): the teammate <paramref name="target"/> fights now, judged from its facing: of this bot's living teammates within <see cref="BotAngleRules.MateNear"/> m of it, the one
    /// nearest its line of sight, within <see cref="BotAngleRules.OpponentCone"/> degrees and nearer that line than this bot. Null: it fights this bot or nobody seen.
    /// </summary>
    internal V3? BotTargetOpponent(PlayerState me, PlayerState target)
    {
        if (me.Team == Team.None) return null;
        float mine = BotAngleRules.OffFacing(target.Position, target.Yaw, me.Position);
        V3? best = null; float bestOff = BotAngleRules.OpponentCone;
        foreach (var o in _lastOthers)
        {
            if (!o.Alive || o.Team != me.Team || o.PlayerId == me.PlayerId || o.PlayerId == target.PlayerId || Flat(o.Position, target.Position) > BotAngleRules.MateNear) continue;
            float off = BotAngleRules.OffFacing(target.Position, target.Yaw, o.Position);
            if (off <= bestOff && off < mine) { bestOff = off; best = o.Position; }
        }
        return best;
    }

    /// <summary>
    /// The angle spot's move this ranged-fight tick (see the class): the walk to the spot, firing (<paramref name="buttons"/>), or null when the bot is at its spot (it swings there; see
    /// <see cref="_botAngleHolds"/>), has none, or the rule is off.
    /// <para>Round 3 (<see cref="FlankOn"/>, review F1): against an enemy that fights a teammate (<see cref="BotTargetOpponent"/>) the pick is a flank round it from that teammate; a spot is
    /// kept at least <see cref="BotAngleRules.CommitMin"/> s whatever the enemy does (and through a change of target that it still serves), until it cannot be reached or stops serving (sight
    /// lost <see cref="BotAngleRules.SightFails"/> checks in a row, the range off by more than <see cref="BotAngleRules.KeepFit"/>); spots given up are not picked again for
    /// <see cref="BotAngleRules.GiveUpMemory"/> s; at the spot the old ally-flank strafe runs while it still opens the angle (the spot follows it); a Seize defender's spots stay in its
    /// area (review F7). <see cref="KeepSprintOn"/> (review F3): the walk sprints while the weapon reloads.</para>
    /// </summary>
    PlayerInput? BotAngleInput(PlayerState me, PlayerState target, uint tick, InputButtons buttons)
    {
        _botAngleHolds = false; _botAngleFlankStrafe = false;
        if (!FightAngleOn || _config is null || Nav is not { } nav || BotHoldsOnTarget || _strategy.Post(this, me) is not null || PushTarget() is not null
            || (SeizeGround && !BotOldSeize && _seizeCapper))
        { _angleSpot = null; return null; }
        double now = _connectedFor;
        float ideal = BotIdealRange(me);
        bool flank = FlankOn;
        V3? opponent = flank ? BotTargetOpponent(me, target) : null;
        if (opponent is not null) _angleBusyTicks++;
        if (flank && _angleGivenUp.Count > 0) _angleGivenUp.RemoveAll(g => g.Until <= now);   // review: no delegate when the list is empty
        var area = flank ? _seizeFightArea : null;
        bool repick;
        if (_angleSpot is not { } held) repick = now >= _angleRetryAt || (opponent is not null && !_angleRetryBusy);   // round 3: an enemy turning to a teammate is worth a try at once
        else if (!flank)
        {
            repick = now - _angleAt >= _angleKeep || target.PlayerId != _angleTarget || Flat(target.Position, _angleEnemyAt) > BotAngleRules.EnemyMoved;
            if (!repick && now - _angleCheckAt >= BotAngleRules.Recheck)
            {
                _angleCheckAt = now;
                repick = MathF.Abs(Flat(held, target.Position) - ideal) > BotAngleRules.RangeFit * ideal * 1.3f || !BotSeesFrom(held, target);
            }
        }
        else
        {
            // Round 3: commit to the spot. Useless (sight lost twice in a row, the range far off) or past its keep time: pick again; before CommitMin nothing else moves it.
            bool useless = false;
            if (now - _angleCheckAt >= BotAngleRules.Recheck || target.PlayerId != _angleTarget)
            {
                _angleCheckAt = now;
                _angleBlind = BotSeesFrom(held, target) ? 0 : _angleBlind + 1;
                useless = _angleBlind >= BotAngleRules.SightFails || MathF.Abs(Flat(held, target.Position) - ideal) > BotAngleRules.KeepFit * ideal;
            }
            if (target.PlayerId != _angleTarget && !useless) { _angleTarget = target.PlayerId; _angleEnemyAt = target.Position; _angleKeptOnSwitch++; }   // the spot serves the new target too
            bool committed = now - _angleAt < BotAngleRules.CommitMin;
            // An enemy that turned to a teammate since the pick: a flank at once (after a short settle); the other way round, or a moved enemy, only after the commitment.
            bool turnedAway = opponent is not null && !_angleBusyPick && now - _angleAt >= BotAngleRules.Recheck;
            repick = useless || turnedAway || now - _angleAt >= _angleKeep
                || (!committed && (Flat(target.Position, _angleEnemyAt) > BotAngleRules.EnemyMoved || (opponent is not null) != _angleBusyPick));
        }
        if (repick)
        {
            var mates = _lastOthers.Where(o => o.Alive && me.Team != Team.None && o.Team == me.Team && o.PlayerId != me.PlayerId && Flat(o.Position, target.Position) <= BotAngleRules.MateNear)
                .Select(o => o.Position).ToList();
            var plan = Plan;
            _anglePickCount++;
            Func<V3, bool>? avoid = flank
                ? p => (area is { } ar && Flat(p, ar.Centre) > ar.Radius) || _angleGivenUp.Exists(g => Flat(g.Spot, p) < BotAngleRules.GiveUpRadius)
                : null;
            var pick = BotFightAngle.Pick(me.Position, target.Position, target.Yaw, ideal, mates, BotSeed + _anglePickCount,
                p => nav.Nearest(p, 3f, 3f) is var n and >= 0 && nav.Position(n) is var at && !(plan?.InNoLoiterZone(at) ?? false) ? at : null,
                s => BotSeesFrom(s, target), BotCoveredAt, opponent, avoid, spreadSteps: flank, wide: WideOn);   // sg-bot-flank-1212: the wide approach steps (ClassicBotBrain.WideApproach.cs)
            if (pick is not { } chosen) { _angleSpot = null; _angleFails++; _angleRetryAt = now + BotAngleRules.Retry; _angleRetryBusy = opponent is not null; return null; }
            bool same = _angleSpot is { } old && Flat(old, chosen.Spot) < 1.5f;
            _angleSpot = chosen.Spot; _angleTarget = target.PlayerId; _angleEnemyAt = target.Position; _angleAt = now; _angleCheckAt = now; _angleBlind = 0;
            _angleBusyPick = opponent is not null;
            _angleKeep = BotAngleRules.KeepMin + (BotAngleRules.KeepMax - BotAngleRules.KeepMin) * (((BotSeed * 31 + _anglePickCount * 17) % 100) / 100.0);
            if (!same) { _angleArrived = false; _angleBest = Flat(me.Position, chosen.Spot); _angleProgressAt = now; _anglePicks++; if (_angleBusyPick) _angleFlankPicks++; }
            if (!same && WideOn && opponent is null && Flat(me.Position, target.Position) > ideal * (1f + BotAngleRules.RangeFit) + BotAngleRules.ApproachBeyond) _angleWideSteps++;
        }
        if (_angleSpot is not { } spot) return null;   // none yet and the retry not due: the old advance and back-off (and the ally-flank strafe)
        float to = Flat(me.Position, spot);
        if (to <= BotAngleRules.Arrive) _angleArrived = true;
        else if (to > BotAngleRules.Leave) _angleArrived = false;
        if (_angleArrived)
        {
            // An approach step reached while still far beyond the ideal range: the next step at once (no 5-8 s stand-off at long range).
            if (Flat(me.Position, target.Position) > ideal * (1f + BotAngleRules.RangeFit) + BotAngleRules.ApproachBeyond) _angleAt = double.NegativeInfinity;
            // Round 3: the ally-flank strafe still opens the angle on an enemy a teammate engages: it runs, and the spot goes with the bot.
            if (flank && _botStrafeFlanking) { _botAngleFlankStrafe = true; _angleSpot = me.Position; _angleFlankStrafeTicks++; }
            _botAngleHolds = true; _angleHoldTicks++; return null;
        }
        if (to < _angleBest - 0.3f) { _angleBest = to; _angleProgressAt = now; }
        else if (now - _angleProgressAt > BotAngleRules.NoProgress)
        {
            if (flank) _angleGivenUp.Add((spot, now + BotAngleRules.GiveUpMemory));
            _angleSpot = null; _angleDrops++; _angleRetryAt = now + BotAngleRules.Retry; _angleRetryBusy = opponent is not null; return null;
        }
        var (dir, speed, arrived, _) = BotSteer(me, spot, $"angle on P{target.PlayerId}");
        bool flies = _navAgent?.Path is { } path && path.Waypoints.Skip(Math.Max(_navAgent.Waypoint, 0)).Take(6).Any(w => w.Kind == NavLinkKind.Jump);
        if (arrived) { _angleArrived = true; _botAngleHolds = true; _angleHoldTicks++; return null; }
        if (dir.LengthSquared() < 1e-6f || flies) return null;
        _botSwingSeen = double.NegativeInfinity;   // the A/D swing takes a new spot when the bot gets there
        _angleMoveTicks++;
        _botNote = $"fighting P{target.PlayerId}: to an angle {to:F0} m";
        var walk = (buttons & ~InputButtons.Sprint) | _navJump;
        // Round 3 (review F3): nothing to fire while the weapon reloads: the walk sprints (Aim would stop the sprint).
        if (KeepSprintOn && (buttons & InputButtons.Fire) == 0 && !me.Charging && me.PendingShot == 0 && me.ReloadLeft > 0f)
        { walk = (walk & ~InputButtons.Aim) | InputButtons.Sprint; _angleSprintTicks++; }
        return BotMoveInput(tick, dir * MathF.Min(speed, 1f), walk);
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
        if (BotTargetOpponent(me, target) is not null) { _angleBusyFightTicks++; if (_traceOff >= BotAngleRules.FlankDegrees) _angleBusyFlankTicks++; }
        if (MathF.Abs(_traceRange - ideal) <= BotAngleRules.RangeFit * ideal) _angleRangeTicks++;
    }

    /// <summary>This tick's fight measurements for the trace (degrees off the target's facing, range, ideal range; -1 outside a ranged fight).</summary>
    float _traceOff = -1f, _traceRange = -1f, _traceIdeal = -1f;

    /// <summary>The fight part of the "busy stats:" line.</summary>
    string BotAngleLog => $"fight face {(FightFaceOn ? "on" : "off")} (kept after sight lost {_faceKeepTicks} ticks, mean lead {(_faceTicks > 0 ? _faceLeadSum / _faceTicks * 180.0 / Math.PI : 0):F1} deg), angle {(FightAngleOn ? "on" : "off")}: picks {_anglePicks}, none {_angleFails}, " +
        $"given up {_angleDrops}, walking {_angleMoveTicks} ticks, at spot {_angleHoldTicks}, fight ticks {_angleFightTicks}, flank {_angleFlankTicks}, in ideal range {_angleRangeTicks}; " +
        $"round 3: flank {(FlankOn ? "on" : "off")} (flank picks {_angleFlankPicks}, target busy {_angleBusyFightTicks} fight ticks, flank then {_angleBusyFlankTicks}, kept through a target switch {_angleKeptOnSwitch}, " +
        $"flank strafe at a spot {_angleFlankStrafeTicks}, reload sprints {_angleSprintTicks}), re-face {(RefaceOn ? "on" : "off")} (fire held {_faceFireHeld}), keep sprint {(KeepSprintOn ? "on" : "off")} " +
        $"(sprint kept {_keepSprintTicks}, released {_keepReleases}), acquire {(AcquireOn ? "on" : "off")} (turns {_acquire.Starts}, turning ticks {_acqTicks}; after the keep: turns {_keepExit.Starts}, ticks {_keepExitTicks})";
}

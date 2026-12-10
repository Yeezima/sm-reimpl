using System;
using System.Collections.Generic;
using System.Linq;
using SmNet;
using SmSim;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// Bot rollback milestone R2 (owner 2026-12-06, agent-coordination <c>decisions/2026-12-06-bot-rollback.md</c> "Profiles: Approved"; test script, **ours**, not the original AI): the
/// approved items of the Classic PvP behaviour profiles (<see cref="BotProfiles"/>, by the bot's preset) read by the normal brain, without the removed fireteam layer:
/// <list type="bullet">
/// <item>range band: advance on an enemy beyond <see cref="BotProfile.BandMax"/>, a heavy or Tactical backs off from one nearer than <see cref="BotProfile.BandMin"/> (ClassicBotBrain.cs);</item>
/// <item>charge only on openings (<see cref="BotChargeHeldForOpening"/>), melee eagerness as the push chance and bold pushes (ClassicBotBrain.BotPush.cs);</item>
/// <item>flank chance per life (ClassicBotBrain.BotRoutes.cs, ClassicBotBrain.Seize.cs), the idle line (<see cref="BotForwardHold"/>), heavies move up (ClassicBotBrain.BotRoutes.cs),
/// heavy bolters hold, brace and fire long bursts while they have a target (<see cref="BotHoldsOnTarget"/>, <see cref="BotBraceButtons"/>);</item>
/// <item>capture eagerness (Seize sync), Annihilation team pushes (<see cref="BotTeamPush"/>), Gunner charged cover (<see cref="BotChargedCover"/>), equipment on advances
/// (<see cref="BotProfileThrow"/>), Hammerfall's saved pack power (ClassicBotBrain.BotPush.cs);</item>
/// <item>hearing (<see cref="BotHeard"/>), overwhelmed retreat (<see cref="BotOverwhelmed"/>), movement style (Assault hops while advancing) and the Gunslinger's style (its row).</item>
/// </list>
/// Not target choice: bots keep shooting the nearest enemy (<see cref="BotFightTarget"/>, unchanged). Supply runs: ClassicBotBrain.SupplyRun.cs (bot rollback R2c).
/// <c>--bot-old-profiles</c> restores the R1 behaviour (role rules only). Classic PvP strategy only: the Warfront retainers and Musou Mode's bot never read a profile.
/// </summary>
public sealed partial class ClassicBotBrain
{
    bool? _botOldProfiles;
    /// <summary><c>--bot-old-profiles</c> (restore switch): no profile item applies (the bot rollback R1 behaviour).</summary>
    bool BotOldProfiles => _botOldProfiles ??= CmdFlag("bot-old-profiles");
    /// <summary>Test seam: a profile used in place of the preset's (and on any map).</summary>
    internal BotProfile? ProfileOverride { get; set; }

    /// <summary>Whether the profile items apply: the Classic strategy on a Classic PvP map (or a test's profile), not with <c>--bot-old-profiles</c>.</summary>
    internal bool ProfilesOn => !BotOldProfiles && _strategy is ClassicBotStrategy && (OnClassicMap || ProfileOverride is not null);

    /// <summary>The bot's profile: its preset's row, else its role's default.</summary>
    internal BotProfile Profile => ProfileOverride ?? BotProfiles.For(_botPreset?.Preset.Key, _client is { } w ? BotRole(w.Predicted) : null);

    int BotSeed => Math.Max(_client?.PlayerId ?? 0, 0);

    // ---- charge on openings ----

    /// <summary>
    /// Duelist and Berserker (owner: "charge ONLY ON OPENINGS: an enemy reloading, hurt or alone"): true when a new charge at <paramref name="target"/> waits, because it shows no
    /// opening (<see cref="BotProfileRules.Opening"/>: its weapon down, its health damaged, or no living teammate within <see cref="BotProfileRules.AloneRadius"/> m). A charge
    /// under way goes on.
    /// </summary>
    bool BotChargeHeldForOpening(PlayerState me, PlayerState target)
    {
        if (!ProfilesOn || !Profile.ChargeOnOpenings || me.Rush != RushPhase.None || _botChargeRunSince >= 0) return false;
        bool alone = !_lastOthers.Any(o => o.Alive && o.PlayerId != target.PlayerId && o.Team == target.Team && Flat(o.Position, target.Position) <= BotProfileRules.AloneRadius);
        bool open = BotProfileRules.Opening(target.ReadyTicks == 0 && target.MeleeStep == 0, target.DamageHealth, alone);
        if (!open) _botChargesWaited++;
        return !open;
    }

    int _botChargesWaited;

    // ---- range band ----

    /// <summary>Metres beyond which the bot advances on its enemy while firing: the band's far edge (the near edge in a team push), else the old <see cref="BotAdvanceBeyond"/>.</summary>
    float BotAdvanceFrom(PlayerState me) => !ProfilesOn ? BotAdvanceBeyond : BotTeamPush(me) ? Profile.BandMin : Profile.BandMax;

    /// <summary>
    /// The range band's near edge: a heavy or Tactical (not an Assault, whose melee wants it close) that fights an enemy nearer than <see cref="BotProfile.BandMin"/> backs off
    /// (-1, onto walkable ground only); 0 otherwise.
    /// </summary>
    float BotBandBack(PlayerState me, float horizontal)
    {
        if (!ProfilesOn || horizontal >= Profile.BandMin || BotRole(me) == "assault" || PushTarget() is not null) return 0f;
        if (SeizeGround && !BotOldSeize && _seizeCapper) return 0f;   // a Seize capper keeps its point
        if (Nav is { } nav && !nav.CanWalk(me.Position, new System.Numerics.Vector2(MathF.Sin(_yaw), -MathF.Cos(_yaw)) * BotStrafeCheck)) return 0f;
        _botBandBackTicks++;
        return -1f;
    }

    int _botBandBackTicks;

    // ---- heavy bolters: hold, brace, bursts ----

    /// <summary>Heavy bolters (owner: "never move while they have a target in vision and range"): no advance, roll or strafe while fighting.</summary>
    bool BotHoldsOnTarget => ProfilesOn && Profile.HoldWhileTarget;

    double _botBurstSince = double.NegativeInfinity, _botBurstSeen = double.NegativeInfinity;

    /// <summary>
    /// The heavy bolter's brace and bursts in a fight (owner: "Brace and fire long 5-6 s windows"): Reload (the stance change) once while unbraced with the brace weapon in hand,
    /// and Fire dropped for <see cref="BotProfile.BurstRest"/> s after every <see cref="BotProfile.BurstFire"/> s of fire. Returns the weapon buttons to send.
    /// </summary>
    InputButtons BotBraceButtons(PlayerState me, InputButtons weaponButtons)
    {
        if (!ProfilesOn || !Profile.Brace || _config is null) return weaponButtons;
        if (_connectedFor - _botBurstSeen > 1.0) _botBurstSince = _connectedFor;   // a new fight: a new burst
        _botBurstSeen = _connectedFor;
        if (Loadouts.InHand(_config, me)?.Brace is not null && me.Brace == BracePhase.None && me.Grounded && me.MeleeStep == 0 && me.SwitchLeft <= 0f && (weaponButtons & InputButtons.Switch) == 0)
        {
            if (!me.ReloadHeld) { _botBraces++; return (weaponButtons & ~InputButtons.Fire) | InputButtons.Reload; }
            return weaponButtons & ~InputButtons.Fire;
        }
        if (Profile.BurstFire > 0f && Profile.BurstRest > 0f && (_connectedFor - _botBurstSince) % (Profile.BurstFire + Profile.BurstRest) >= Profile.BurstFire) weaponButtons &= ~InputButtons.Fire;
        return weaponButtons;
    }

    int _botBraces;

    /// <summary>
    /// A braced bot with nothing fought for 1.5 s leaves the stance (Reload once), so it can walk again, and stands while the stance changes (a walk then would only stall: the
    /// stance holds the bot in place); null otherwise. A heavy bolter that hears an enemy still holds and faces it afterwards (<c>ClassicIdle</c>), unbraced.
    /// </summary>
    PlayerInput? BotBraceExit(PlayerState me, uint tick)
    {
        // Bot rollback R3 (card "brace only on a target"): BraceExitAfterIdle (1 s; R3 repair, was 0.5 s) after the last target with the idle behaviour, 1.5 s before (ClassicBotBrain.Idle.cs).
        if (!ProfilesOn || me.Brace == BracePhase.None || _connectedFor - _lastFightAt < (IdleOn ? BraceExitAfterIdle : 1.5)) return null;
        // bot-busy-1210 (owner: once it braces it stays braced at least 5 s): not before BotBusyRules.BraceMin after the brace began (ClassicBotBrain.Busy.cs; --bot-old-brace-hold).
        if (BraceHeld(me)) { if (!_busyBraceCounted) { _busyBraceCounted = true; _busyBraceHeld++; } _botNote = "braced (holding the stance)"; return null; }
        _busyBraceCounted = false;
        bool press = me.Brace == BracePhase.Braced && !me.ReloadHeld;
        _botNote = me.Brace == BracePhase.Braced ? "leaving the brace" : "brace changing";
        return new PlayerInput(tick, 0f, 0f, _yaw, press ? InputButtons.Reload : InputButtons.None, _pitch);
    }

    // ---- Gunner: charged-shot cover ----

    int _ccSighting, _ccTarget = -1;
    double _ccSeen = double.NegativeInfinity, _ccSightAt;
    bool _ccCharge;

    /// <summary>
    /// Gunner (owner: "SOMETIMES acts as charged-shot cover, holding charged plasma for peekers"): with chance <see cref="BotProfile.ChargedCover"/> per sighting (a new enemy, or one
    /// seen again after 2 s), the first press at it in the sighting's first 1.5 s starts a charge (its release then waits for the firing stage as every charge does).
    /// </summary>
    bool BotChargedCover(PlayerState? target)
    {
        if (target is not { } t || !ProfilesOn || Profile.ChargedCover <= 0f) return false;
        if (t.PlayerId != _ccTarget || _connectedFor - _ccSeen > 2.0)
        {
            _ccTarget = t.PlayerId; _ccSighting++; _ccSightAt = _connectedFor;
            _ccCharge = BotProfileRules.ChargedFirstShot(BotSeed, _ccSighting, Profile.ChargedCover);
        }
        _ccSeen = _connectedFor;
        return _ccCharge && _connectedFor - _ccSightAt < 1.5;
    }

    // ---- equipment on advances ----

    /// <summary>
    /// A throw at <paramref name="target"/> on an advance, push or walk to a point (owner: Assaults "use their equipment ... to support their advance or flanks"; the Grenadier's point
    /// denial; a bold push's opener): the brain's own throw rule (<see cref="BotThrow"/>: cooldown, spacing, the blast safety), aimed as the fight aims a throw. None when the
    /// profile does not use equipment on advances and no bold push waits for its opener.
    /// </summary>
    InputButtons BotProfileThrow(PlayerState me, PlayerState target, float horizontal)
    {
        if (!ProfilesOn || !(Profile.EquipmentAdvance || _botBoldOpen)) return InputButtons.None;
        var grenade = BotThrow(me, target, horizontal);
        if (grenade != InputButtons.None || (me.Throwing && me.ThrowTime <= _config!.ThrowRelease + 0.05f))
        {
            if (BotThrowAimPoint(me, target) is { } landing) { _botThrowAim = landing; BotAimThrow(me, landing); }
            else _pitch = Math.Clamp(MathF.Atan2(target.Position.Z - (me.Position.Z + _config!.EyeHeight), BotGrenadeSafety.OldAimDistance(horizontal)), -MaxPitchDown, MaxPitchUp);
        }
        if (grenade != InputButtons.None) _botAdvanceThrows++;
        return grenade;
    }

    /// <summary>A bold push has started and not yet thrown its opener (its throw skips the throw spacing once).</summary>
    bool _botBoldOpen;
    int _botAdvanceThrows, _botBoldOpeners;

    // ---- team pushes (Annihilation) ----

    /// <summary>
    /// Annihilation team pushes (approved item; ours): in a side's push window (<see cref="BotProfileRules.TeamPushWindow"/>, on the match clock every bot of a side shares) a bot
    /// that joins it (<see cref="BotProfile.PushJoin"/>, drawn per window) takes no vantage holds and advances on what it fights from its band's near edge.
    /// </summary>
    bool BotTeamPush(PlayerState me)
    {
        if (!ProfilesOn || SeizeGround || me.Team == Team.None || _config is null || _client is null) return false;
        long window = BotProfileRules.TeamPushWindow(_client.Match.TicksLeft * (double)_config.TickSeconds, me.Team == Team.Chaos);
        if (window != _teamPushWindow)
        {
            _teamPushWindow = window;
            _teamPushJoined = BotProfileRules.JoinsPush(BotSeed, window, Profile.PushJoin);
            if (_teamPushJoined) { _teamPushes++; GD.Print($"t {_connectedFor:F1} s: id {_client.PlayerId} joins team push {window} ({Profile.Key}, join {Profile.PushJoin:F2})"); }
        }
        return _teamPushJoined;
    }

    long _teamPushWindow = -2;
    bool _teamPushJoined;
    int _teamPushes;

    // ---- idle line ----

    readonly Dictionary<V3, V3> _forwardHolds = new();
    BotMapPlan? _forwardPlan;
    Func<V3, V3>? _forwardShift;

    /// <summary>
    /// The idle line (owner: "movers ... hold the forward line by the enemy half. Cover bots ... hold the centre"): a forward-line mover's centre hold moved
    /// <see cref="BotProfileRules.ForwardLine"/> m toward the enemy's door (snapped to the navigation graph; kept when no cell is near), else null (the hold itself).
    /// </summary>
    Func<V3, V3>? BotForwardHold(BotMapPlan plan)
    {
        if (!ProfilesOn || Profile.Line != BotIdleLine.Forward) return null;
        if (ReferenceEquals(plan, _forwardPlan) && _forwardShift is { } kept) return kept;
        _forwardPlan = plan; _forwardHolds.Clear();
        return _forwardShift = hold =>
        {
            if (_forwardHolds.TryGetValue(hold, out var shifted)) return shifted;
            var face = plan.EnemyDoor ?? plan.EnemyStart;
            var line = new System.Numerics.Vector2(face.X - hold.X, face.Y - hold.Y);
            shifted = hold;
            if (line.Length() > BotProfileRules.ForwardLine + 5f)
            {
                var d = System.Numerics.Vector2.Normalize(line) * BotProfileRules.ForwardLine;
                var want = new V3(hold.X + d.X, hold.Y + d.Y, hold.Z);
                if (_nav is { } graph && graph.Nearest(want, 4f, 3f) is var n and >= 0 && !plan.InNoLoiterZone(graph.Position(n))) shifted = graph.Position(n);
            }
            _forwardHolds[hold] = shifted;
            return shifted;
        };
    }

    // ---- hearing ----

    readonly Dictionary<int, double> _heardSince = new();

    /// <summary>
    /// Hearing (owner part 3): the nearest enemy outside its spawn room the bot cannot see but hears (<see cref="BotProfileRules.HearRange"/>: firing, jumping or moving fast, scaled
    /// by the skill step) for at least the reaction delay (<see cref="BotProfileRules.HearDelay"/>), or null. Holds (idle, Seize, heavy bolters) face it.
    /// </summary>
    PlayerState? BotHeard(PlayerState me)
    {
        if (!ProfilesOn || me.Team == Team.None) return null;
        PlayerState? best = null;
        float bestD = float.MaxValue;
        double delay = BotProfileRules.HearDelay(SkillStep);
        foreach (var o in _lastOthers)
        {
            if (!o.Alive || !World.Hostile(me.Team, o.Team) || InEnemyRoom(me, o)) { _heardSince.Remove(o.PlayerId); continue; }
            float d = Flat(o.Position, me.Position);
            float speed = MathF.Sqrt(o.Velocity.X * o.Velocity.X + o.Velocity.Y * o.Velocity.Y);
            if (d > BotProfileRules.HearRange(SkillStep, o.Aiming || o.Charging, o.Jump != JumpPhase.None, speed)) { _heardSince.Remove(o.PlayerId); continue; }
            if (!_heardSince.TryGetValue(o.PlayerId, out var since)) _heardSince[o.PlayerId] = since = _connectedFor;
            if (_connectedFor - since >= delay && d < bestD) { bestD = d; best = o; }
        }
        return best;
    }

    /// <summary>Turns the view toward a heard enemy (see <see cref="BotHeard"/>); false when none is heard.</summary>
    bool BotFaceHeard(PlayerState me)
    {
        if (BotHeard(me) is not { } heard) return false;
        _yaw = MathF.Atan2(-(heard.Position.X - me.Position.X), heard.Position.Y - me.Position.Y);
        _botHeardTurns++;
        return true;
    }

    int _botHeardTurns;

    // ---- overwhelmed ----

    /// <summary>
    /// Overwhelmed (owner part 3): the bot sees <see cref="BotProfileRules.OverwhelmMargin"/> or more enemies within their range than living teammates are near it, or (R2c, "shot from
    /// two directions") it took damage in the last <see cref="BotProfileRules.CrossfireHurtWindow"/> s while two seen enemies stand more than
    /// <see cref="BotProfileRules.CrossfireAngle"/> degrees apart round it (<see cref="BotProfileRules.Crossfire"/>; the damage's direction itself is not in the snapshot).
    /// </summary>
    bool BotOverwhelmed(PlayerState me)
    {
        if (!ProfilesOn || me.Team == Team.None || _client?.Collision is null) return false;
        float hp = me.Health + me.Shield;
        if (me.Alive && !float.IsNaN(_overwhelmLastHp) && hp < _overwhelmLastHp - 0.01f) _overwhelmHurtAt = _connectedFor;
        _overwhelmLastHp = me.Alive ? hp : float.NaN;   // R2d (review polish 7): the first health seen (a match start, a respawn) is the reference, not a loss
        int enemies = 0, friends = 0;
        _overwhelmBearings.Clear();
        foreach (var o in _lastOthers)
        {
            if (!o.Alive) continue;
            float d = Flat(o.Position, me.Position);
            if (o.Team == me.Team) { if (d <= BotProfileRules.OverwhelmFriendRange) friends++; }
            else if (World.Hostile(me.Team, o.Team) && d <= BotProfileRules.OverwhelmEnemyRange && !InEnemyRoom(me, o) && BotSees(me, o))
            {
                enemies++;
                _overwhelmBearings.Add(MathF.Atan2(-(o.Position.X - me.Position.X), o.Position.Y - me.Position.Y));
            }
        }
        if (BotProfileRules.Overwhelmed(enemies, friends)) return true;
        if (_connectedFor - _overwhelmHurtAt > BotProfileRules.CrossfireHurtWindow || !BotProfileRules.Crossfire(_overwhelmBearings)) return false;
        _botCrossfires++;
        return true;
    }

    float _overwhelmLastHp = float.NaN;
    double _overwhelmHurtAt = double.NegativeInfinity;
    readonly List<float> _overwhelmBearings = new();
    int _botCrossfires;
    /// <summary>Test seam (R2d): crossfire retreats started so far.</summary>
    internal int CrossfiresSoFar => _botCrossfires;

    // ---- the log ----

    /// <summary>The profile part of the "tactics:" line.</summary>
    string BotProfileLog => !ProfilesOn ? "profiles off" :
        $"profile {Profile.Key}: band back {_botBandBackTicks}, charges waited {_botChargesWaited}, braces {_botBraces}, advance throws {_botAdvanceThrows}, bold openers {_botBoldOpeners}, " +
        $"team pushes {_teamPushes}, heard turns {_botHeardTurns}, overwhelmed {_botRetreat?.Overwhelms ?? 0} (crossfire {_botCrossfires})";
}

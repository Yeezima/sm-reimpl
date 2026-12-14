using System;
using SmNet;
using SmSim;

namespace SmBots;

/// <summary>
/// barrel-shots-1213 (owner 2026-12-13, "Bots hold fire when barrel blocked"; test script behaviour, ours, not the original AI): under barrel shots (<see cref="BarrelShots"/>) a shot whose barrel is
/// blocked hits the cover in front of it. A bot that would fire such a shot at its target holds the trigger instead and steps sideways to clear the barrel: it strafes one way, and after
/// <see cref="BarrelSidestepFlipSeconds"/> still blocked the other way (onto walkable ground only, as the fight strafe checks it). A charge already held goes on (letting go would release it).
/// The check is the server's own (<see cref="BarrelShots.WeaponRay"/> for this tick's input, the level and the other players as last seen). Off with the rule off (<c>--old-camera-ray-shots</c>)
/// and with <c>--bot-old-barrel-fire</c> (the bot fires into the cover as before this change).
/// <para>
/// A way out (review S1, lead 58): a braced or low-muzzle bot (the heavy bolter's barrel under the top of waist-high cover) cannot clear the barrel by a step. After
/// <see cref="BarrelNoLineAfterSeconds"/> of unbroken hold at an aimed target the bot takes that target as out of its line of fire for <see cref="BarrelNoLineSeconds"/>
/// (<see cref="BarrelNoLine"/> makes <c>BotSees</c> false for it), so the fight drops it: the brain repositions (chase, wide approach) and a braced heavy leaves the stance by its usual exit.
/// The "aim:" line logs the longest unbroken hold and how often the bot gave up a line.
/// </para>
/// </summary>
public sealed partial class ClassicBotBrain
{
    /// <summary>Seconds of a blocked barrel after which the sidestep turns the other way (ours).</summary>
    public const float BarrelSidestepFlipSeconds = 0.8f;
    /// <summary>Seconds of unbroken hold at one aimed target after which the bot takes it as out of its line of fire (ours, review S1: two sidestep turns).</summary>
    public const float BarrelNoLineAfterSeconds = 1.6f;
    /// <summary>Seconds a target given up for a blocked barrel counts as not seen (ours).</summary>
    public const float BarrelNoLineSeconds = 2.0f;

    /// <summary>The longest unbroken hold for a blocked barrel so far, seconds (the "aim:" line; read by tests).</summary>
    public float BarrelLongestHold { get; private set; }
    /// <summary>How often the bot gave up a target's line for a blocked barrel (the "aim:" line; read by tests).</summary>
    public int BarrelLinesGivenUp { get; private set; }

    float _barrelHoldRun;
    int _barrelNoLineTarget = -1;
    double _barrelNoLineUntil = double.NegativeInfinity;

    /// <summary>Whether <paramref name="target"/> counts as out of the bot's line of fire after a long blocked-barrel hold (see the class); <c>BotSees</c> asks.</summary>
    bool BarrelNoLine(PlayerState target) => target.PlayerId == _barrelNoLineTarget && _connectedFor < _barrelNoLineUntil;

    /// <summary>Ticks on which the bot held its trigger for a blocked barrel (the "aim:" line; read by tests).</summary>
    public int BarrelFireHeld { get; private set; }

    bool? _botOldBarrelFire;
    /// <summary><c>--bot-old-barrel-fire</c>: the bot fires with a blocked barrel, as before (test aid).</summary>
    bool BotOldBarrelFire => _botOldBarrelFire ??= CmdFlag("bot-old-barrel-fire");

    float _barrelBlockedFor;
    float _barrelSidestep = 1f;

    /// <summary>
    /// From <see cref="BotApplyAim"/> on every tick: <paramref name="input"/> without Fire when its shot's barrel is blocked (a bot standing also steps sideways; a strafe or walk under way goes on);
    /// else as it is. Only while the trigger is pressed and no charge is held.
    /// </summary>
    PlayerInput BotBarrelHold(PlayerInput input, int? target)
    {
        if ((input.Buttons & InputButtons.Fire) == 0 || BotOldBarrelFire || _config is null || _client is null || !BarrelShots.Active(_config)) { _barrelBlockedFor = 0f; _barrelHoldRun = 0f; return input; }
        var me = _client.Predicted;
        if (me.Charging || !BotBarrelBlocked(me, input)) { _barrelBlockedFor = 0f; _barrelHoldRun = 0f; return input; }
        _barrelBlockedFor += _config.TickSeconds;
        _barrelHoldRun += _config.TickSeconds;
        BarrelLongestHold = MathF.Max(BarrelLongestHold, _barrelHoldRun);
        if (_barrelHoldRun >= BarrelNoLineAfterSeconds && target is int id)
        {
            // Review S1: no step clears it (braced, or the muzzle under the cover's top): the target counts as out of line, so the brain repositions instead of holding on.
            _barrelNoLineTarget = id; _barrelNoLineUntil = _connectedFor + BarrelNoLineSeconds; _barrelHoldRun = 0f; BarrelLinesGivenUp++;
        }
        if (_barrelBlockedFor >= BarrelSidestepFlipSeconds) { _barrelSidestep = -_barrelSidestep; _barrelBlockedFor = 0f; }
        BarrelFireHeld++;
        return input with { Buttons = input.Buttons & ~InputButtons.Fire, MoveX = input.MoveX != 0f ? input.MoveX : BarrelStep(me) };   // a strafe or walk under way goes on; a bot standing steps aside
    }

    /// <summary>The sidestep's side (-1, 0 or 1; positive: right of the view): the current one when the ground <see cref="BotStrafeCheck"/> m that way is walkable, else the other (which then becomes the current), else none. Without a graph the current one.</summary>
    float BarrelStep(PlayerState me)
    {
        if (Nav is not { } nav) return _barrelSidestep;
        var forward = new System.Numerics.Vector2(-MathF.Sin(_yaw), MathF.Cos(_yaw));
        var right = new System.Numerics.Vector2(forward.Y, -forward.X);
        if (nav.CanWalk(me.Position, right * (_barrelSidestep * BotStrafeCheck))) return _barrelSidestep;
        if (nav.CanWalk(me.Position, right * (-_barrelSidestep * BotStrafeCheck))) { _barrelSidestep = -_barrelSidestep; _barrelBlockedFor = 0f; return _barrelSidestep; }
        return 0f;
    }

    /// <summary>Whether the shot of <paramref name="input"/> from <paramref name="me"/> would hit the cover at its barrel (<see cref="BarrelRay.Blocked"/>).</summary>
    bool BotBarrelBlocked(PlayerState me, PlayerInput input)
    {
        if (Loadouts.InHand(_config!, me) is not { } weapon) return false;
        return BarrelShots.WeaponRay(me, input, _config!, _client!.Collision, BotBarrelTargets, weapon) is { Blocked: true };
    }

    /// <summary>The other living players as last seen (<see cref="AimTargets"/>, allies included as the server's), with their class bodies.</summary>
    float? BotBarrelTargets(System.Numerics.Vector3 origin, System.Numerics.Vector3 direction, float maxDistance)
    {
        float? best = null;
        foreach (var other in _lastOthers)
        {
            if (!other.Alive) continue;
            var (zone, distance) = Combat.HitShapes(origin, direction, other.Position, _config!.For(other.Class), maxDistance, other.Yaw);
            if (zone != HitZone.None && distance <= maxDistance && (best is null || distance < best)) best = distance;
        }
        return best;
    }
}

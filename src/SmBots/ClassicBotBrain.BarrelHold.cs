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
/// </summary>
public sealed partial class ClassicBotBrain
{
    /// <summary>Seconds of a blocked barrel after which the sidestep turns the other way (ours).</summary>
    public const float BarrelSidestepFlipSeconds = 0.8f;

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
    PlayerInput BotBarrelHold(PlayerInput input)
    {
        if ((input.Buttons & InputButtons.Fire) == 0 || BotOldBarrelFire || _config is null || _client is null || !BarrelShots.Active(_config)) { _barrelBlockedFor = 0f; return input; }
        var me = _client.Predicted;
        if (me.Charging || !BotBarrelBlocked(me, input)) { _barrelBlockedFor = 0f; return input; }
        _barrelBlockedFor += _config.TickSeconds;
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

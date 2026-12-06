using System;
using SmNet;
using SmSim;

namespace SmBots;

/// <summary>
/// Bot rollback R2c (2026-12-06; approved profile item "hammer specials", the owner's profile round of 2026-12-01: "ALL hammer marines use the hop>swing combo as part of their
/// melee"; test script, **ours**, values estimates): a Classic PvP bot whose first light attack has the hop-swing rule (<see cref="MeleeStep.HopSwing"/>: the thunder hammer and the
/// maul) closes the last metres to its target with the jump-pack hop (a Jump tap: the dash) and presses melee during the hop, which the simulation turns into the weapon's light swing
/// (sim/hop-swing); the rest of the string runs through the normal combo code. Starts with the target <see cref="HopSwingMin"/>-<see cref="HopSwingMax"/> m away (flat), the bot free
/// on the ground and its dash not cooling, at most once every <see cref="HopSwingEvery"/> s. Off with <c>--bot-old-profiles</c> and for every other strategy (the Warfront retainers).
/// </summary>
public sealed partial class ClassicBotBrain
{
    /// <summary>Metres (flat) to the target within which a hop-swing may start: beyond the melee distance, within a short hop.</summary>
    internal const float HopSwingMin = 3.2f, HopSwingMax = 7f;
    /// <summary>Seconds between hop-swings (ours).</summary>
    internal const double HopSwingEvery = 2.5;
    /// <summary>Seconds into the hop after which the swing is pressed even if the target is not yet within the melee distance.</summary>
    const double HopSwingPressBy = 0.3;

    double _hopSwingAt = double.NegativeInfinity;
    bool _hopSwingFlying;
    int _hopSwings;

    /// <summary>Hop-swings started (for the tests and the "tactics:" line).</summary>
    internal int HopSwings => _hopSwings;

    /// <summary>The hop-swing's input this tick (the hop's tap, its flight toward the target, the swing press), or null (the fight goes on as before).</summary>
    PlayerInput? BotHopSwingInput(PlayerState me, PlayerState target, uint tick, float horizontal)
    {
        if (!ProfilesOn || _config is not { } c || Loadouts.Melee(c, me) is not { Count: > 0 } light || !light[0].HopSwing) return null;
        if (Loadouts.JumpPack(c, me) is null || Loadouts.Evade(c, me) is not { Dash: true }) return null;
        if (_hopSwingFlying)
        {
            // Our hop under way: fly at the target and press melee once it is in reach or the hop has run long enough; the swing (MeleeStep 1) ends the special.
            if (me.MeleeStep > 0 || !me.Alive || _connectedFor - _hopSwingAt > 1.0) { _hopSwingFlying = false; return null; }
            bool press = (horizontal <= BotMeleeDistance || _connectedFor - _hopSwingAt >= HopSwingPressBy) && Evade.Evading(me) && !me.MeleeHeld;
            _botNote = $"hop-swing at P{target.PlayerId} ({horizontal:F1} m)";
            return new PlayerInput(tick, 0f, 1f, _yaw, press ? InputButtons.Melee : InputButtons.None, _pitch);
        }
        if (horizontal < HopSwingMin || horizontal > HopSwingMax || _connectedFor - _hopSwingAt < HopSwingEvery) return null;
        bool free = me.Alive && me.Grounded && me.Jump == JumpPhase.None && !me.JumpHeld && me.MeleeStep == 0 && !me.Throwing && me.SwitchLeft <= 0f && !me.Charging
                    && me.PendingShot == 0 && me.Rush == RushPhase.None && me.Reaction == ReactionKind.None && !Evade.Evading(me) && !Evade.Cooling(me);
        if (!free) return null;
        if (!BotFloorBetween(me, target.Position)) return null;   // bots/new-maps: no hop over a hole
        _hopSwingAt = _connectedFor; _hopSwingFlying = true; _hopSwings++;
        _botNote = $"hop-swing at P{target.PlayerId} ({horizontal:F1} m)";
        return new PlayerInput(tick, 0f, 1f, _yaw, InputButtons.Jump, _pitch);   // one tick: a tap is the hop (released before the hold decides a jump)
    }
}

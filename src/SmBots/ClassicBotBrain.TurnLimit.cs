using System;
using SmNet;
using SmSim;

namespace SmBots;

/// <summary>
/// Bot rollback R2 (2026-12-06): the close-range turn limit (<see cref="SmBots.BotTurnLimit"/>; ours, estimates). A Classic PvP bot (the Classic strategy on an <c>mp_*</c> map) with an
/// enemy within <see cref="SmBots.BotTurnLimit.CloseRange"/> m turns its view at a capped rate that grows with its skill step, and holds still for a moment after that enemy jumps
/// over or dashes across it. Off with <c>--bot-old-turn</c> (the restore switch), with a perfect aim (the probe flags) and with <c>--bot-no-discipline</c>; the Warfront retainers
/// and every other strategy or map keep the old instant turn.
/// </summary>
public sealed partial class ClassicBotBrain
{
    BotTurnLimit? _botTurnLimit;
    bool? _botOldTurn;

    /// <summary><c>--bot-old-turn</c>: the restore switch (the bot turns at once at every range, as before 2026-12-06).</summary>
    bool BotOldTurn => _botOldTurn ??= CmdFlag("bot-old-turn");

    /// <summary>Whether the close-range turn limit applies to this bot now.</summary>
    bool BotTurnLimitOn => _strategy is ClassicBotStrategy && OnClassicMap && !BotOldTurn && BotAccuracy < BotAimModel.Perfect && !CmdFlag("bot-no-discipline");

    /// <summary>
    /// The scripted input with the view turned no faster than the cap (and held during a re-track pause), the world's view set to match, and the stick turned back so the body
    /// still goes the same way in the world. Unchanged when the limit is off or no enemy is close.
    /// </summary>
    PlayerInput BotLimitTurn(PlayerInput input)
    {
        if (!BotTurnLimitOn || _config is null || _client is null) return input;
        var me = _client.Predicted;
        _botTurnLimit ??= new BotTurnLimit(Math.Max(_client.PlayerId, 0) * 49979687 + 3);
        int? closeId = null;
        float bearing = 0f, closeDistance = float.MaxValue;
        if (NearestLivingTarget(me) is { } near && System.Numerics.Vector3.Distance(near.Position, me.Position) <= BotTurnLimit.CloseRange)
        {
            closeId = near.PlayerId;
            bearing = MathF.Atan2(-(near.Position.X - me.Position.X), near.Position.Y - me.Position.Y);   // direction (-sin yaw, cos yaw)
            closeDistance = System.Numerics.Vector3.Distance(near.Position, me.Position);   // 3D: an enemy jumping over the bot is not point-blank (review 2 polish 2)
        }
        int pausesBefore = _botTurnLimit.Pauses;
        var (yaw, pitch) = _botTurnLimit.Step(_connectedFor, _config.TickSeconds, input.Yaw, input.Pitch, closeId, bearing, SkillStep, closeDistance);
        if (_botTurnLimit.Pauses != pausesBefore && _bot)
            GD.Print($"t {_connectedFor:F1} s: id {_client.PlayerId} turn: pause {_botTurnLimit.Pauses} after P{closeId} jumped round it (step {SkillStep}, cap {BotTurnLimit.CapDegreesPerSecond[SkillStep - BotSkillSteps.Min]:F0} deg/s)");
        float dy = BotTurnLimit.Wrap(yaw - input.Yaw);
        if (dy == 0f && pitch == input.Pitch) return input;
        _yaw = yaw; _pitch = pitch;
        // The view turned by dy turns the move vector with it: rotate the stick the other way (as BotApplyAim does for the aim wander).
        float c = MathF.Cos(dy), s = MathF.Sin(dy);
        float mx = input.MoveX * c + input.MoveY * s, my = -input.MoveX * s + input.MoveY * c;
        return input with { Yaw = yaw, Pitch = pitch, MoveX = Math.Clamp(mx, -1f, 1f), MoveY = Math.Clamp(my, -1f, 1f) };
    }
}

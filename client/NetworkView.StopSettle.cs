using System;
using Godot;
using SmSim;

namespace SmClient;

/// <summary>
/// Player feel item 2 (movement transitions): the stop settle, its restore switches and the <c>--feel-trace</c> feed of the own marine.
/// </summary>
public partial class NetworkView
{
    /// <summary>Test aid (<c>--feel-trace</c>): hands this frame's own state to the trace (written after posing, <see cref="FeelTrace"/>). <paramref name="shown"/> is the state <c>Place</c> was given.</summary>
    void FeelTraceFeed(CharacterViewer character, PlayerState shown)
    {
        if (_client is null) return;
        var me = _client.Predicted;
        FeelTrace.Own = character; FeelTrace.Tick = _client.Tick; FeelTrace.Time = _connectedFor;
        FeelTrace.PredPos = new Vector3(me.Position.X, me.Position.Y, me.Position.Z); FeelTrace.PredVel = new Vector3(me.Velocity.X, me.Velocity.Y, me.Velocity.Z);
        FeelTrace.ShownPos = new Vector3(shown.Position.X, shown.Position.Y, shown.Position.Z);
        FeelTrace.BodyYaw = BodyYawOf(me); FeelTrace.AimYaw = me.Yaw;
        FeelTrace.State = $"{(me.Aiming ? "aim" : "")}{(HipReady(me) ? "ready" : "")}{(me.Grounded ? "" : "air")}/{me.Brace}/r{me.ReloadLeft:F2}/{me.Slot}/c{me.Clip}/cd{me.Cooldown:F2}/sw{me.SwitchLeft:F2}/m{me.MeleeStep}/j{me.Jump}/e{me.EvadeTicks}/{me.Rush}";
    }
}

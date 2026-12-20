using System;
using System.Collections.Generic;
using Godot;
using SmClient.Extras.MeleeOverhaul;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// melee-1221 M2, the death fling (added content, client cosmetics only; brief melee-1221 v1): in Classic PvP Extended and Warfront the killing blow's push on a new ragdoll
/// becomes a throw (<see cref="DeathFlingRules"/>): a melee kill along the hit, a heavy strike or charge further, a stomp or pound up and out, and in Classic PvP Extended a blast kill
/// away from its centre; every body takes the same throw and no spin is added. Gunfire, falls, Faithful and Musou Mode alone keep the original push (<c>DeathKick</c>).
/// The killer's strike (heavy, the heavy combo's stomp, a charge) is read from its state when the kill arrives, since the ragdoll may start a death clip later.
/// Rollback: <c>--no-death-fling</c>; tuning: <c>--death-fling-scale &lt;f&gt;</c> (0..3). Nothing reaches the server.
/// </summary>
public partial class NetworkView
{
    /// <summary>Each victim's latest kill (its sequence) and the killer's strike when it arrived.</summary>
    readonly Dictionary<int, (int Sequence, KillerStrike Strike)> _flingStrikes = new();

    static readonly bool DeathFlingOff = CmdFlag(DeathFlingRules.OffFlag);
    static readonly DeathFlingTuning DeathFling = DeathFlingTuning.Default with { Scale = DeathFlingScaleArg() };

    static float DeathFlingScaleArg()
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, "--" + DeathFlingRules.ScaleFlag);
        return DeathFlingTuning.ParseScale(i >= 0 && i + 1 < a.Length ? a[i + 1] : null);
    }

    partial void ExtrasDeathCause(KillView kill)
    {
        if (_config is not { } config || !DeathFlingRules.Applies(config.Extras, DeathFlingOff)) return;
        if (kill.Cause != KillCause.Melee) { _flingStrikes.Remove(kill.Victim); return; }
        PlayerState? killer = null;
        if (_client is not null && kill.Killer == _client.PlayerId) killer = _client.Predicted;
        else foreach (var o in _lastOthers) if (o.PlayerId == kill.Killer) { killer = o; break; }
        var strike = default(KillerStrike);
        if (killer is { } k)
        {
            bool heavy = k.MeleeHeavy && k.MeleeStep > 0;
            bool stomp = heavy && Combat.MeleeStepOf(config, k) is { Stomp: not null };
            strike = new KillerStrike(heavy, stomp, k.Rush != RushPhase.None);
        }
        _flingStrikes[kill.Victim] = (kill.Sequence, strike);
    }

    partial void ExtrasDeathFling(PlayerState victim, KillView? kill, ref Vector3 kick, ref string why, ref bool even)
    {
        if (kill is not { } k || _config is not { } config) return;
        bool blastWeapon = k.Cause == KillCause.Weapon && k.Index >= 0 && k.Index < config.Weapons.Count && Shots.ProjectileOf(config.Weapons[k.Index], 0)?.Splash is not null;
        var strike = _flingStrikes.TryGetValue(k.Victim, out var noted) && noted.Sequence == k.Sequence ? noted.Strike : default;
        var kind = DeathFlingRules.Classify(config.Extras, DeathFlingOff, k.Cause, blastWeapon, strike);
        if (kind == FlingKind.None) return;
        _flingStrikes.Remove(k.Victim);
        var hit = k.HasDirection ? k.Direction : System.Numerics.Vector3.Zero;
        var fallback = new System.Numerics.Vector3(kick.X, kick.Y, kick.Z);   // the original push's way: away from the killer, else backward from the facing
        if (fallback.LengthSquared() < 1e-6f) fallback = new System.Numerics.Vector3(MathF.Sin(victim.Yaw), -MathF.Cos(victim.Yaw), 0f);
        var v = DeathFlingRules.Velocity(kind, hit, fallback, DeathFling);
        kick = new Vector3(v.X, v.Y, v.Z);
        even = true;
        why = $"death fling {kind}: out {new System.Numerics.Vector2(v.X, v.Y).Length():F1} m/s, up {v.Z:F1} m/s (flight about {DeathFlingRules.FlightDistance(v):F1} m, {DeathFlingRules.PeakHeight(v):F1} m high; ours), was {why}";
    }
}

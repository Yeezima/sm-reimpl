using System;

namespace SmClient.Bullets;

/// <summary>
/// plasma-gas-1210 (owner, 2026-12-10: after every plasma cannon shot the automatic gas "stays where it was spawned and floats in the air as the marine moves away"; client presentation only,
/// no simulation, heat, server, wire, protocol or config-hash change; engine-free, tested; <c>--old-plasma-gas</c> restores the old release).
/// <para>
/// The plasma cannon's <c>stop_fire_fx</c> (both sides: <c>plasma_gun_venting</c>, Chaos <c>csm_plasma_gun_venting</c>, at <c>fx_l_vent_top</c>, <c>fx_r_vent_top</c>,
/// <c>fx_l_vent_bottom</c>, <c>fx_r_vent_bottom</c>) is the gas the gun lets out 0.3 s after its last shot. The data plays it with <c>attach_to_marker = True</c>, like the
/// vent input's gas (the same effect at the same four markers under <c>vent_stages</c>, which already follows for its whole life). The client's stop-fire smoke followed every
/// weapon's marker for only <c>NetworkView.ShotAttachSeconds</c> (the owner's 2026-10-29 rule for casings and smoke), so the cannon's gas was left hanging. A plasma gas now
/// follows its marker for its whole life (<see cref="FollowsWholeLife"/>): the data's attach rule, kind original. Other stop-fire smoke (the bolters', the plasma pistol's
/// <c>bolter_smoke</c>) keeps the 0.08 s.
/// </para>
/// </summary>
public static class PlasmaGasFollow
{
    /// <summary>Whether a stop-fire effect is a plasma gas: an effect whose name holds both <c>plasma</c> and <c>venting</c> (<c>plasma_gun_venting</c>, <c>csm_plasma_gun_venting</c>, <c>chaos_plasma_gun_venting</c>).</summary>
    public static bool IsPlasmaGas(string? effect) =>
        effect is { Length: > 0 } n && n.Contains("plasma", StringComparison.OrdinalIgnoreCase) && n.Contains("venting", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a stop-fire effect the data attaches (<paramref name="attached"/>) follows its marker for its whole life: a plasma gas, unless <paramref name="old"/>
    /// (<c>--old-plasma-gas</c>: the 0.08 s of every stop-fire smoke, as before).
    /// </summary>
    public static bool FollowsWholeLife(string? effect, bool attached, bool old) => attached && !old && IsPlasmaGas(effect);
}

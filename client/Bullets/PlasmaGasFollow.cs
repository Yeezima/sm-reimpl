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
/// <para>
/// The Chaos cannon's <c>csm_plasma_gun_venting</c> is not in the install's effect package, so the Chaos cannon showed no post-fire gas at all. The owner chose (2026-12-10,
/// "Use Chaos vent gas") to play its vent input's <c>chaos_plasma_gun_venting</c> there instead, at the same vent markers and attached the same way (<see cref="StopFireName"/>;
/// kind ours), tinted the Chaos plasma purple (owner, 2026-12-10, "Tint it purple"; <see cref="StopFireTint"/>; kind ours). How an attached cloud moves (rigidly with the gun, the effect evaluated from its marker each frame) is our renderer's reading, shared with the vent input's gas.
/// </para>
/// </summary>
public static class PlasmaGasFollow
{
    /// <summary>Whether a stop-fire effect is a plasma gas: an effect whose name holds both <c>plasma</c> and <c>venting</c> (<c>plasma_gun_venting</c>, <c>csm_plasma_gun_venting</c>, <c>chaos_plasma_gun_venting</c>).</summary>
    public static bool IsPlasmaGas(string? effect) =>
        effect is { Length: > 0 } n && n.Contains("plasma", StringComparison.OrdinalIgnoreCase) && n.Contains("venting", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Chaos plasma cannon's <c>stop_fire_fx</c> as its wargear names it; the install ships no effect of that name.</summary>
    public const string ChaosStopFireGas = "csm_plasma_gun_venting";

    /// <summary>The Chaos plasma cannon's vent-input gas (<c>vent_stages</c>), which the install does ship; it stands in for <see cref="ChaosStopFireGas"/>.</summary>
    public const string ChaosVentGas = "chaos_plasma_gun_venting";

    /// <summary>
    /// The effect a stop-fire binding plays: <see cref="ChaosVentGas"/> for <see cref="ChaosStopFireGas"/> (owner, 2026-12-10, kind ours), unless <paramref name="old"/>
    /// (<c>--old-plasma-gas</c>: the data's missing name, so nothing plays, as before); any other name unchanged.
    /// </summary>
    public static string StopFireName(string effect, bool old) =>
        !old && string.Equals(effect, ChaosStopFireGas, StringComparison.OrdinalIgnoreCase) ? ChaosVentGas : effect;

    /// <summary>
    /// The tint (0..1 RGB) a stop-fire binding's gas takes, or null (the data's colours, or the race tint): <see cref="SmContent.PlasmaColour.ChaosPurple"/> for the Chaos stand-in
    /// (<paramref name="dataName"/> is <see cref="ChaosStopFireGas"/>, played as <see cref="ChaosVentGas"/>). The owner, 2026-12-10 ("Tint it purple"): the stand-in's data colours read blue
    /// (its smoke fades to (35, 22, 168); its "cool" textures turn even its purple keys blue), so it takes the one Chaos plasma purple of the Chaos muzzle flash, tracer and recoloured effects (kind ours), drawn with its textures' own hue dropped (<c>FxEffect.NeutralHue</c>; the tint alone still read blue in the first capture). The vent input's own
    /// <see cref="ChaosVentGas"/> and the loyalist gas are never tinted here; <paramref name="old"/> (<c>--old-plasma-gas</c>): null (nothing plays, as before).
    /// </summary>
    public static (float R, float G, float B)? StopFireTint(string dataName, bool old) =>
        !old && string.Equals(dataName, ChaosStopFireGas, StringComparison.OrdinalIgnoreCase) ? SmContent.PlasmaColour.ChaosPurple : null;

    /// <summary>
    /// Whether a stop-fire effect the data attaches (<paramref name="attached"/>) follows its marker for its whole life: a plasma gas, unless <paramref name="old"/>
    /// (<c>--old-plasma-gas</c>: the 0.08 s of every stop-fire smoke, as before).
    /// </summary>
    public static bool FollowsWholeLife(string? effect, bool attached, bool old) => attached && !old && IsPlasmaGas(effect);
}

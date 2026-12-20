namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md, task M3c): the Movement &amp; jump pack constants made tunable. Declared by the interface commit (M3-0); M3c converted the reader
/// (<see cref="LedgeChargeAir.GravityScale"/> reads <see cref="LedgeChargeAirGravity"/>) and renamed the constant to <see cref="LedgeChargeAir.DefaultGravity"/>. Hashed (in declaration order)
/// only when not <see cref="Default"/> (<see cref="TuneConstants.Write"/>). Edited by the Movement tab's row <c>movement/fall_ledge_charge_gravity</c> (<c>TuneCatalog.Movement.cs</c>).
/// </summary>
public sealed record TuneMovementConstants
{
    /// <summary>Every value at today's constant.</summary>
    public static readonly TuneMovementConstants Default = new();

    /// <summary>
    /// The gravity multiplier on a Classic PvP bull rush held in the air (<see cref="LedgeChargeAir.DefaultGravity"/>, 2; owner 2026-11-24, kind ours): its air time and travel from a ledge are
    /// 1/√k of the protocol 89 fall.
    /// </summary>
    public float LedgeChargeAirGravity { get; init; } = LedgeChargeAir.DefaultGravity;

    internal void Write(BinaryWriter w)
    {
        w.Write(LedgeChargeAirGravity);
    }
}

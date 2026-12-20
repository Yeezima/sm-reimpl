namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md, task M3c): the Movement &amp; jump pack constants that become tunable. Declared by the interface commit (M3-0) with defaults that read today's
/// constants, so nothing changes yet; M3c converts the readers, renames the constants to <c>Default*</c> and owns this file. Hashed (in declaration order) only when not <see cref="Default"/>
/// (<see cref="TuneConstants.Write"/>).
/// </summary>
public sealed record TuneMovementConstants
{
    /// <summary>Every value at today's constant.</summary>
    public static readonly TuneMovementConstants Default = new();

    /// <summary>The gravity multiplier on a Classic PvP bull rush held in the air (<see cref="LedgeChargeAir.Gravity"/>, 2).</summary>
    public float LedgeChargeAirGravity { get; init; } = LedgeChargeAir.Gravity;

    internal void Write(BinaryWriter w)
    {
        w.Write(LedgeChargeAirGravity);
    }
}

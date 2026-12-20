namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md, task M3a): the Melee &amp; actions constants that become tunable. Declared by the interface commit (M3-0) with defaults that read today's constants,
/// so nothing changes yet; M3a converts the readers, renames the constants to <c>Default*</c> and owns this file. Hashed (in declaration order) only when not <see cref="Default"/>
/// (<see cref="TuneConstants.Write"/>).
/// </summary>
public sealed record TuneMeleeConstants
{
    /// <summary>Every value at today's constant.</summary>
    public static readonly TuneMeleeConstants Default = new();

    /// <summary>The factor on the kick's knockback distance (<see cref="KickTuning.PushScale"/>, 0.4).</summary>
    public float KickPushScale { get; init; } = KickTuning.PushScale;

    /// <summary>Seconds into the stomp's clip at which the player is released (<see cref="StompTuning.ReleaseAt"/>, 1.2 s).</summary>
    public float StompReleaseAt { get; init; } = StompTuning.ReleaseAt;

    /// <summary>The share of the melee wait still running that a hop leaves (<see cref="HopTuning.LockKeep"/>, 0.5).</summary>
    public float HopLockKeep { get; init; } = HopTuning.LockKeep;

    /// <summary>The least wait a hop leaves, s (<see cref="HopTuning.LockFloor"/>, 0.25 s).</summary>
    public float HopLockFloor { get; init; } = HopTuning.LockFloor;

    /// <summary>Time constant, s, of a ledge hop's carried speed easing down to the hop's speed (<see cref="LedgeHop.EaseSeconds"/>, 0.15 s; the row sits on the Movement tab).</summary>
    public float LedgeHopEase { get; init; } = LedgeHop.EaseSeconds;

    /// <summary>The fraction of the hop's horizontal speed a melee cancel keeps (<see cref="MeleeCancel.HopCarry"/>, 0.4).</summary>
    public float HopCancelCarry { get; init; } = MeleeCancel.HopCarry;

    internal void Write(BinaryWriter w)
    {
        w.Write(KickPushScale);
        w.Write(StompReleaseAt);
        w.Write(HopLockKeep);
        w.Write(HopLockFloor);
        w.Write(LedgeHopEase);
        w.Write(HopCancelCarry);
    }
}

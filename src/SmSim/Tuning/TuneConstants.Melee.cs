namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md, task M3a): the Melee &amp; actions constants that become tunable. Declared by the interface commit (M3-0); M3a converted the readers (they read
/// <see cref="SimConfig.Tunables"/>) and renamed the constants to <c>Default*</c>, which only these defaults and tests read. Hashed (in declaration order) only when not <see cref="Default"/>
/// (<see cref="TuneConstants.Write"/>).
/// </summary>
public sealed record TuneMeleeConstants
{
    /// <summary>Every value at today's constant.</summary>
    public static readonly TuneMeleeConstants Default = new();

    /// <summary>The factor on the kick's knockback distance (<see cref="KickTuning.DefaultPushScale"/>, 0.4). Read by <see cref="KickTuning.WithPush"/>.</summary>
    public float KickPushScale { get; init; } = KickTuning.DefaultPushScale;

    /// <summary>Seconds into the stomp's clip at which the player is released (<see cref="StompTuning.DefaultReleaseAt"/>, 1.2 s). Read by <see cref="StompTuning.Released"/>.</summary>
    public float StompReleaseAt { get; init; } = StompTuning.DefaultReleaseAt;

    /// <summary>The share of the melee wait still running that a hop leaves (<see cref="HopTuning.DefaultLockKeep"/>, 0.5). Read by <see cref="HopTuning.HopLock"/>.</summary>
    public float HopLockKeep { get; init; } = HopTuning.DefaultLockKeep;

    /// <summary>The least wait a hop leaves, s (<see cref="HopTuning.DefaultLockFloor"/>, 0.25 s). Read by <see cref="HopTuning.HopLock"/>.</summary>
    public float HopLockFloor { get; init; } = HopTuning.DefaultLockFloor;

    /// <summary>Time constant, s, of a ledge hop's carried speed easing down to the hop's speed (<see cref="LedgeHop.DefaultEaseSeconds"/>, 0.15 s; the row sits on the Movement tab). Read by <see cref="LedgeHop.Decay"/>.</summary>
    public float LedgeHopEase { get; init; } = LedgeHop.DefaultEaseSeconds;

    /// <summary>The fraction of the hop's horizontal speed a melee cancel keeps (<see cref="MeleeCancel.DefaultHopCarry"/>, 0.4). Read by <c>MeleeCancel.Apply</c>.</summary>
    public float HopCancelCarry { get; init; } = MeleeCancel.DefaultHopCarry;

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

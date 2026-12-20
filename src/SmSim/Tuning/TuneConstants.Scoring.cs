namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md, task M3d; narrowed by decision 2026-12-20 lead 63: the score values per kill, headshot and assist are not converted or offered): the Scoring &amp;
/// pickups and Rapid Deployment constants that become tunable. Declared by the interface commit (M3-0) with defaults that read today's constants, so nothing changes yet; M3d converts the
/// readers, renames the constants to <c>Default*</c> and owns this file. Hashed (in declaration order) only when not <see cref="Default"/> (<see cref="TuneConstants.Write"/>).
/// </summary>
public sealed record TuneScoringConstants
{
    /// <summary>Every value at today's constant.</summary>
    public static readonly TuneScoringConstants Default = new();

    /// <summary>Seconds a spawn at a control point adds (<see cref="SpawnTimes.PointExtraSeconds"/>, 5 s).</summary>
    public float PointExtraSeconds { get; init; } = SpawnTimes.PointExtraSeconds;

    /// <summary>Rapid Deployment's factor on the home spawn time (<see cref="SpawnTimes.RapidHomeFactor"/>, 0.6; the row sits on the Perks tab).</summary>
    public float RapidHomeFactor { get; init; } = SpawnTimes.RapidHomeFactor;

    /// <summary>Rapid Deployment's factor on the control-point spawn time (<see cref="SpawnTimes.RapidPointFactor"/>, 0.7; the row sits on the Perks tab).</summary>
    public float RapidPointFactor { get; init; } = SpawnTimes.RapidPointFactor;

    /// <summary>Rapid Deployment's respawn time under the old spawn-time rule, s (<see cref="Loadouts.RapidDeploymentSeconds"/>, 3 s; the row sits on the Perks tab).</summary>
    public float RapidDeploymentSeconds { get; init; } = Loadouts.RapidDeploymentSeconds;

    /// <summary>Seconds since the opponent last damaged a teammate within which a kill counts as a save (<see cref="ServerRewards.SaviorWindow"/>, 5 s).</summary>
    public float SaviorWindow { get; init; } = ServerRewards.SaviorWindow;

    /// <summary>The distance from which a kill counts as a long shot, m (<see cref="ServerRewards.LongShotDistance"/>, 75 m).</summary>
    public float LongShotDistance { get; init; } = ServerRewards.LongShotDistance;

    internal void Write(BinaryWriter w)
    {
        w.Write(PointExtraSeconds);
        w.Write(RapidHomeFactor);
        w.Write(RapidPointFactor);
        w.Write(RapidDeploymentSeconds);
        w.Write(SaviorWindow);
        w.Write(LongShotDistance);
    }
}

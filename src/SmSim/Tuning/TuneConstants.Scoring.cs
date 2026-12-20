namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md, task M3d; narrowed by decision 2026-12-20 lead 63: the score values per kill, headshot and assist are not converted or offered): the Scoring &amp;
/// pickups and Rapid Deployment constants made tunable. Declared by the interface commit (M3-0); M3d converted the readers (spawn times, Rapid Deployment's old rule, the savior and long-shot
/// rewards, the config hash's spawn-times block) to read these fields and renamed the constants to <c>Default*</c>, which are only these defaults. Hashed (in declaration order) only when not <see cref="Default"/> (<see cref="TuneConstants.Write"/>).
/// </summary>
public sealed record TuneScoringConstants
{
    /// <summary>Every value at today's constant.</summary>
    public static readonly TuneScoringConstants Default = new();

    /// <summary>Seconds a spawn at a control point adds (<see cref="SpawnTimes.DefaultPointExtraSeconds"/>, 5 s). Read by <see cref="SpawnTimes.PointTime"/> and the config hash.</summary>
    public float PointExtraSeconds { get; init; } = SpawnTimes.DefaultPointExtraSeconds;

    /// <summary>Rapid Deployment's factor on the home spawn time (<see cref="SpawnTimes.DefaultRapidHomeFactor"/>, 0.6; the row sits on the Perks tab).</summary>
    public float RapidHomeFactor { get; init; } = SpawnTimes.DefaultRapidHomeFactor;

    /// <summary>Rapid Deployment's factor on the control-point spawn time (<see cref="SpawnTimes.DefaultRapidPointFactor"/>, 0.7; the row sits on the Perks tab).</summary>
    public float RapidPointFactor { get; init; } = SpawnTimes.DefaultRapidPointFactor;

    /// <summary>Rapid Deployment's respawn time under the old spawn-time rule, s (<see cref="Loadouts.DefaultRapidDeploymentSeconds"/>, 3 s; the row sits on the Perks tab).</summary>
    public float RapidDeploymentSeconds { get; init; } = Loadouts.DefaultRapidDeploymentSeconds;

    /// <summary>Seconds since the opponent last damaged a teammate within which a kill counts as a save (<see cref="ServerRewards.DefaultSaviorWindow"/>, 5 s).</summary>
    public float SaviorWindow { get; init; } = ServerRewards.DefaultSaviorWindow;

    /// <summary>The distance from which a kill counts as a long shot, m (<see cref="ServerRewards.DefaultLongShotDistance"/>, 75 m).</summary>
    public float LongShotDistance { get; init; } = ServerRewards.DefaultLongShotDistance;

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

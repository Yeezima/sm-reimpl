namespace SmSim;

/// <summary>
/// tuning-panel (architect notes section 3.1, "config-backed constants"): gameplay numbers that are C# <c>const</c>s today and become tunable move here as fields whose defaults are the
/// old constants, and their readers read <see cref="SimConfig.Tunables"/> instead (a <c>const</c> is inlined into every assembly that reads it, so one left behind silently keeps the old
/// value: each move comes with a grep gate). Hashed only when not equal to <see cref="Default"/>, so every existing config hash is unchanged.
/// <para>M1 was the scaffold. M2 moves the lascannon's tap reload time (<see cref="LascannonTapReload"/>). M3 moves the constants of its tabs (kick push scale, stomp release, spawn-time factors,
/// ...), one record and one writer per family (<see cref="Melee"/>, <see cref="Movement"/>, <see cref="Scoring"/>).</para>
/// </summary>
public sealed record TuneConstants
{
    /// <summary>Every value at today's constant.</summary>
    public static readonly TuneConstants Default = new();

    /// <summary>
    /// tuning-panel M2: seconds one tap reload of the lascannon takes and the shot lock it carries (<see cref="SmSim.LascannonTapTuning"/>; owner 2026-11-15, 0.4 s, was the const
    /// <c>LascannonTapTuning.ReloadTime</c>).
    /// </summary>
    public float LascannonTapReload { get; init; } = LascannonTapTuning.DefaultReloadTime;

    /// <summary>tuning-panel M3: the Melee &amp; actions constants (<c>TuneConstants.Melee.cs</c>; owned by M3a).</summary>
    public TuneMeleeConstants Melee { get; init; } = TuneMeleeConstants.Default;

    /// <summary>tuning-panel M3: the Movement &amp; jump pack constants (<c>TuneConstants.Movement.cs</c>; owned by M3c).</summary>
    public TuneMovementConstants Movement { get; init; } = TuneMovementConstants.Default;

    /// <summary>tuning-panel M3: the Scoring &amp; pickups and Rapid Deployment constants (<c>TuneConstants.Scoring.cs</c>; owned by M3d).</summary>
    public TuneScoringConstants Scoring { get; init; } = TuneScoringConstants.Default;

    /// <summary>
    /// Writes the fields for the config hash (only called when the record differs from <see cref="Default"/>). The M2 field first, as before; then, for each family that differs from its
    /// default, its tag and its fields (a family at its default writes nothing, so a config that changes only the M2 field hashes as it did at M2).
    /// </summary>
    internal void Write(BinaryWriter w)
    {
        w.Write(1);   // the number of top-level fields (kept at M2's count: the families follow as tagged blocks)
        w.Write(LascannonTapReload);
        if (!Melee.Equals(TuneMeleeConstants.Default)) { w.Write("melee"); Melee.Write(w); }
        if (!Movement.Equals(TuneMovementConstants.Default)) { w.Write("movement"); Movement.Write(w); }
        if (!Scoring.Equals(TuneScoringConstants.Default)) { w.Write("scoring"); Scoring.Write(w); }
    }
}

public sealed partial record SimConfig
{
    /// <summary>
    /// tuning-panel: the promoted default this config was built with (<c>config/tuning-default.json</c> through <see cref="TuningApply.ApplyDefault"/>); empty (the default, and every build
    /// that ships the file empty) changes nothing. Hashed as <c>"tuning"</c>, the catalog version and the set's canonical bytes only when not empty, so every existing hash is unchanged.
    /// Live edits on a developer server are never recorded here: they do not touch the handshake hash (the server compares a Hello with its join config).
    /// </summary>
    public TuningSet TuningDefault { get; init; } = TuningSet.Empty;

    /// <summary>tuning-panel: the gameplay constants made tunable (<see cref="TuneConstants"/>); hashed only when not the defaults.</summary>
    public TuneConstants Tunables { get; init; } = TuneConstants.Default;

    /// <summary>The tuning part of the config hash: nothing at all while the default set is empty and the constants are the defaults (older hashes unchanged).</summary>
    void WriteTuningHash(BinaryWriter w)
    {
        if (!TuningDefault.IsEmpty) { w.Write("tuning"); w.Write(TuneCatalog.CoreVersion); w.Write(TuningDefault.CanonicalBytes()); }
        if (!Tunables.Equals(TuneConstants.Default)) { w.Write("tunables"); Tunables.Write(w); }
    }
}

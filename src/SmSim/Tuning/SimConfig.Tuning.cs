namespace SmSim;

/// <summary>
/// tuning-panel (architect notes section 3.1, "config-backed constants"): gameplay numbers that are C# <c>const</c>s today and become tunable move here as fields whose defaults are the
/// old constants, and their readers read <see cref="SimConfig.Tunables"/> instead (a <c>const</c> is inlined into every assembly that reads it, so one left behind silently keeps the old
/// value: each move comes with a grep gate). Hashed only when not equal to <see cref="Default"/>, so every existing config hash is unchanged.
/// <para>M1 is the scaffold: no field yet. M3 moves the constants of its tabs (kick push scale, stomp release, score per kill, spawn-time factors, ...), one writer per family.</para>
/// </summary>
public sealed record TuneConstants
{
    /// <summary>Every value at today's constant.</summary>
    public static readonly TuneConstants Default = new();

    /// <summary>Writes the fields for the config hash (only called when the record differs from <see cref="Default"/>). Each new field appends its value here.</summary>
    internal void Write(BinaryWriter w)
    {
        w.Write(0);   // the number of fields (none yet); a field added later writes its count and values after it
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

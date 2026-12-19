namespace SmSim;

/// <summary>
/// tuning-panel (architect notes section 3.3): the live layer on the server's world. The world keeps the config it started with (<see cref="JoinConfig"/>: the one the handshake hashes) and
/// plays <see cref="TuningApply.Apply"/> of it and the live set, swapped in between ticks (<see cref="DevSetTuning"/>). Every step reads <see cref="Config"/> afresh, so the next tick plays
/// the new values; per-instance caches (the hash, the class bodies' copies, the flight hit volumes) are rebuilt for the new instance on first use. The gate (loopback <c>--dev-tools</c>
/// server, loopback requester, never a bot or spectator) is the server's; Musou Mode and Warfront are refused here too (<see cref="TuningApply.Allowed"/>).
/// </summary>
public sealed partial class World
{
    SimConfig? _joinConfig;

    /// <summary>The config the world started with, before any live edit (the handshake compares a Hello with its hash, so edits never refuse a joiner).</summary>
    public SimConfig JoinConfig => _joinConfig ?? Config;

    /// <summary>The live edits in force (the applied entries only: refused and default-equal ones left out); empty until <see cref="DevSetTuning"/>.</summary>
    public TuningSet LiveTuning { get; private set; } = TuningSet.Empty;

    /// <summary>
    /// Plays <paramref name="set"/> from the next tick: <see cref="Config"/> becomes <see cref="TuningApply.Apply"/>(<see cref="JoinConfig"/>, set). An empty set (Reset all) gives the join
    /// config back by reference. Returns what was applied and what was refused; Musou Mode and Warfront refuse every entry and keep their config.
    /// </summary>
    public TuningResult DevSetTuning(TuningSet set, TuneCatalog? catalog = null)
    {
        var join = JoinConfig;
        var result = TuningApply.Resolve(join, set, catalog);
        _joinConfig = join;
        Config = result.Config;
        LiveTuning = result.Applied;
        return result;
    }
}

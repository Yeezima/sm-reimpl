using SmSim;

namespace SmNet;

/// <summary>
/// tuning-panel (protocol 101; brief tuning-panel v1, architect notes sections 3.3-3.4): the live tuning set on the client, kept the same as the server's. The client plays
/// <see cref="TuningApply.Apply"/>(its join config, the server's set): the join config is <c>RuleSet.Apply(base, the server's rules)</c> as the Challenge left it, so its Hello hash never moves;
/// the set arrives in <see cref="DevTuneSync"/> chunks from a loopback <c>--dev-tools</c> server only. A beacon whose hash differs from this client's set asks for the set again (at most once a
/// second), so a lost datagram, a late join or a bot settles within about a second. The networked view re-adopts <see cref="Config"/> by reference. A new Challenge starts with no set
/// (<see cref="ResetTuning"/>). Nothing here runs against a server that sends no tuning message.
/// </summary>
public sealed partial class GameClient
{
    readonly TuneSyncAssembler _tuneChunks = new();
    /// <summary>The config the live set is applied on (null: <see cref="_config"/> has no set applied, and is it).</summary>
    SimConfig? _tuneJoin;
    TimeSpan _tuneAsked = TimeSpan.FromHours(-1);
    uint _serverTuneHash;
    TimeSpan _serverTuneAt = TimeSpan.FromHours(-1);

    /// <summary>The live tuning set this client plays by (the entries applied; empty: none).</summary>
    public TuningSet LiveTuning { get; private set; } = TuningSet.Empty;

    /// <summary>The config the live set is applied on: the join config (base config with the server's host rules), never changed by an edit. The panel shows its values as "original".</summary>
    public SimConfig TuneJoinConfig => _tuneJoin ?? _config;

    /// <summary>How many times the server's set has replaced this client's (the panel redraws on a change).</summary>
    public int TuneSyncs { get; private set; }

    /// <summary>The server's set hash from its last beacon or sync (0 until one arrives).</summary>
    public uint ServerTuneHash => _serverTuneHash;

    /// <summary>Whether the server announced a tuning set recently (it is a loopback <c>--dev-tools</c> server of a mode that takes one).</summary>
    public bool TuneAnnounced => _serverTuneAt > TimeSpan.FromHours(-1) && (_clock.Now - _serverTuneAt).TotalSeconds <= DevStateLifetime;

    /// <summary>Whether this client plays by the server's set (its hash equals the one last announced, within the beacon's lifetime). False while no server hash arrived, so the panel can show "waiting".</summary>
    public bool TuneInSync => TuneAnnounced && _serverTuneHash == LiveTuning.Hash;

    void OnDevTuneSync(DevTuneSync s)
    {
        if (!TuningApply.Allowed(TuneJoinConfig)) return;   // Musou Mode and Warfront never take a set (their servers send none)
        _serverTuneHash = s.Hash; _serverTuneAt = _clock.Now;
        if (s.Chunks == 0)
        {
            // a beacon: ask for the set when ours differs (at most once a second)
            if (s.Hash != LiveTuning.Hash && (_clock.Now - _tuneAsked).TotalSeconds >= 1.0) { _tuneAsked = _clock.Now; SendDevCommand(DevCommandKind.TuneSync, 0, true); }
            return;
        }
        if (!_tuneChunks.Take(s, out var set)) return;
        PlayTuning(set);
    }

    /// <summary>Plays <paramref name="set"/> on the join config from the next tick (an empty set gives the join config back by reference).</summary>
    void PlayTuning(TuningSet set)
    {
        var join = TuneJoinConfig;
        var result = TuningApply.Resolve(join, set);
        _tuneJoin = result.Applied.IsEmpty ? null : join;
        _config = result.Config;
        LiveTuning = result.Applied;
        TuneSyncs++;
    }

    /// <summary>Back to no live set: the config is the join config again (a new Challenge; called by <see cref="TakeChallengeRules"/>).</summary>
    void ResetTuning()
    {
        _tuneJoin = null;
        LiveTuning = TuningSet.Empty;
        _tuneChunks.Clear();
        _serverTuneHash = 0; _serverTuneAt = TimeSpan.FromHours(-1);
    }

    /// <summary>
    /// Sends tuning edits (one datagram per <see cref="Protocol.MaxTuneEntries"/> entries; <see cref="DevTuneOp.ResetAll"/> sends none). False, and nothing sent, unless connected as a player
    /// (the panel is a player's, as the F8 cancel editor; a bot's client never edits either: the server refuses it).
    /// </summary>
    public bool SendTuneEdit(DevTuneOp op, IReadOnlyList<TuneEntry> entries)
    {
        if (Status != ClientStatus.Connected || _options.Observer) return false;
        foreach (var m in Protocol.TuneEditMessages(_session, op, entries)) _transport.Send(Protocol.Write(m));
        return true;
    }
}

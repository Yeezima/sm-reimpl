using SmNet;
using SmSim;

namespace SmServer;

public sealed partial record ServerOptions
{
    /// <summary>
    /// tuning-panel (protocol 101): the file the live tuning set is written to on every change (<c>--tuning-carry FILE</c>, set by the developer-tools supervisor, not typed), so the next match
    /// after a map pick or NEW MATCH starts with it (<c>--tuning FILE</c>). Null: not written. Only a loopback <c>--dev-tools</c> server writes it.
    /// </summary>
    public string? TuningCarryFile { get; init; }
}

/// <summary>
/// tuning-panel (protocol 101; brief tuning-panel v1, owner card 2026-12-19; ours, a test aid): the live tuning set, edited from the tuning panel, on the F8 cancel editor's terms. Same gate
/// (<see cref="DevToolsGate"/>: <c>--dev-tools</c>, a loopback bind, a loopback requester; never a bot or a spectator), its own rate (a burst for an import, then a steady rate). An edit swaps the
/// world's config for <see cref="TuningApply.Apply"/>(join config, set) between ticks (<see cref="World.DevSetTuning"/>), so the next tick plays it, and goes to every loopback player, bot and
/// spectator so their prediction (a spectator's view and TUNED badge) plays the same (M2, review N3: a spectator is sent the set but still never edits it); a once-a-second beacon of the set's hash lets a client that missed it (or joined later) ask again. The handshake checks a Hello against the join config, so an edit never
/// refuses a joiner. Musou Mode and Warfront refuse every edit and get no beacon. A server without the tools reads nothing and sends nothing here.
/// </summary>
public sealed partial class GameServer
{
    TimeSpan _nextTuneBeacon;
    /// <summary>Tuning edits taken per peer: a burst for an import (a whole file is a few datagrams), then a steady rate.</summary>
    internal const double TuneEditBurst = 60, TuneEditRate = 30;

    /// <summary>The live tuning set in force (empty: the match plays its join config).</summary>
    public TuningSet LiveTuning => World.LiveTuning;

    /// <summary>Whether this server's match may take a tuning set: the tools on and not Musou Mode or Warfront.</summary>
    bool TuningOn => DevToolsOn && TuningApply.Allowed(World.JoinConfig);

    /// <summary>
    /// Sets the live set (the loopback-only start-up option <c>--tuning FILE</c>, a carry-over, the tests); edits from clients come through <see cref="OnDevTuneEdit"/>. Returns what was applied and refused;
    /// Musou Mode and Warfront refuse everything.
    /// </summary>
    public TuningResult SetTuning(TuningSet set)
    {
        var result = World.DevSetTuning(set);
        TuningChanged();
        return result;
    }

    /// <summary>
    /// Starts with the set an export or carry-over file gives (<c>--tuning FILE</c>; only on a loopback <c>--dev-tools</c> server, Program.cs checks that): read against this match's join config,
    /// unknown keys and bad values dropped and listed in <paramref name="message"/>. False when the text is not a tuning file (nothing applied).
    /// </summary>
    public bool LoadTuningText(string text, string label, out string message)
    {
        TuningDoc doc;
        try { doc = TuningFile.Parse(text); }
        catch (FormatException e) { message = $"--tuning: {label}: {e.Message}"; return false; }
        var set = TuningFile.Resolve(doc, World.JoinConfig, out var problems);
        var result = SetTuning(set);
        var lines = new List<string> { $"tuning: {result.Applied.Count} value(s) changed from {label} (hash {result.Applied.Hash:x8}){(TuningApply.Allowed(World.JoinConfig) ? "" : "; IGNORED: Musou Mode and Warfront take no tuning set")}" };
        lines.AddRange(problems.Select(p => "tuning: dropped " + p));
        lines.AddRange(result.Refused.Select(r => $"tuning: refused {TuneCatalog.Default.KeyOf(r.Entry, World.JoinConfig) ?? "row " + r.Entry.Row}: {TuningFile.Words(r.Reason)}"));
        message = string.Join(Environment.NewLine, lines);
        return true;
    }

    void OnDevTuneEdit(int connection, Peer peer, DevTuneEdit edit)
    {
        peer.LastHeard = _clock.Now;
        if (!DevToolsOn) { NoteDevRefused("this server was not started with --dev-tools on a loopback address"); return; }
        var remote = _transport.EndPointOf(connection);
        if (!DevToolsGate.FromLoopback(remote)) { NoteDevRefused($"{remote?.Address} is not a loopback address"); return; }
        if (peer.Spectator || peer.Bot) { DevSpectatorRefusals += peer.Spectator ? 1 : 0; return; }   // a bot or a spectator never edits the set
        if (!TuningApply.Allowed(World.JoinConfig))
        {
            Log?.Invoke("dev tools: tuning edit refused: not in Musou Mode or Warfront");
            Answer(DevNote.NotInThisMode, "Tuning is Classic PvP only: Musou Mode and Warfront keep their own values.");
            SendDevStates();
            return;
        }
        if (!TakeTune(peer)) { Answer(DevNote.TooFast); SendDevStates(); return; }
        var live = LiveTuning;
        var wanted = edit.Op switch
        {
            DevTuneOp.ResetAll => TuningSet.Empty,
            DevTuneOp.ResetEntries => edit.Entries.Aggregate(live, (s, e) => s.Reset(e.Row, e.Target, e.Variant)),
            _ => edit.Entries.Aggregate(live, (s, e) => s.With(e)),
        };
        // review P3: a refused value never takes an earlier entry with it; every slot the edit did not get is named
        var slots = edit.Op == DevTuneOp.ResetAll ? live.Entries.Select(e => e.Slot).ToList() : edit.Entries.Select(e => e.Slot).Distinct().ToList();
        var resolved = TuningApply.ResolveEdit(World.JoinConfig, live, wanted, slots);
        var result = World.DevSetTuning(resolved.Result.Applied);
        var refused = resolved.Dropped.ToList();
        if (result.Applied != live)
            Log?.Invoke($"dev tools: tuning {edit.Op.ToString().ToLowerInvariant()}: {edit.Entries.Count} entr{(edit.Entries.Count == 1 ? "y" : "ies")}, now {result.Applied.Count} value(s) differ (hash {result.Applied.Hash:x8}; player {peer.PlayerId})");
        if (refused.Count > 0)
        {
            // M3-P (review N12): the answer fits the developer state's text (Protocol.MaxDevText): twins refused on one row fold into one part ("... x4"), "and N more" is always kept;
            // the log names every refused slot
            var join = World.JoinConfig;
            var parts = refused.Select(r =>
            {
                var row = TuneCatalog.Default.Row(r.Entry.Row);
                var names = row is { IsList: true } ? row.TargetNames!(join) : null;
                string? target = names is not null && r.Entry.Target < names.Count ? names[r.Entry.Target] : null;
                return new TuneRefusalPart(r.Entry.Row, r.Entry.Variant, target, TuneCatalog.Default.KeyOf(r.Entry, join) ?? "row " + r.Entry.Row, (float.IsNaN(r.Entry.Value) ? "reset " : "") + TuningFile.Words(r.Reason));
            }).ToList();
            Log?.Invoke($"dev tools: tuning: {refused.Count} entr{(refused.Count == 1 ? "y" : "ies")} refused ({string.Join("; ", parts.Select(p => p.Key + ": " + p.Words))})");
            int asked = Math.Max(slots.Count, 1);
            string prefix = refused.Count >= asked ? "Not applied: " : $"{asked - refused.Count} applied, {refused.Count} refused: ";
            Answer(DevNote.BadValue, TuneRefusalText.Build(prefix, parts, Protocol.MaxDevText));
        }
        else Answer(DevNote.Applied);
        TuningChanged();
        SendDevStates();
    }

    /// <summary>A client asks for the set (its hash differs from the beacon's). A bot and a spectator may ask (they play and show the set; M2, review N3). Rate-limited with the edits.</summary>
    void OnTuneSyncRequest(int connection, Peer peer)
    {
        peer.LastHeard = _clock.Now;
        if (!TuningOn || !DevToolsGate.FromLoopback(_transport.EndPointOf(connection))) return;
        if (!TakeTune(peer)) return;
        SendTuneSync(connection);
    }

    bool TakeTune(Peer peer)
    {
        var real = _options.DevTools?.Clock?.Real.Now ?? _clock.Now;   // real time: an edit works while the server is paused
        peer.TuneEdits ??= new TokenBucket(TuneEditRate, TuneEditBurst);
        return peer.TuneEdits.TryTake(real);
    }

    /// <summary>After any change of the set: the set to every loopback player, bot and spectator, and to the carry-over file.</summary>
    void TuningChanged()
    {
        _devDirty = true;
        if (!TuningOn) return;
        SendTuneSync(null);
        WriteTuningCarry();
    }

    /// <summary>Sends the set (in chunks) to one connection, or to every loopback player, bot and spectator (null; a spectator since M2, review N3: read-only, it never edits).</summary>
    void SendTuneSync(int? only)
    {
        if (!TuningOn) return;
        var chunks = Protocol.TuneSyncChunks(LiveTuning);
        if (chunks is null) { Log?.Invoke("dev tools: the tuning set has too many values to sync to clients"); return; }
        var packets = chunks.Select(Protocol.Write).ToList();
        foreach (var (connection, peer) in _peers)
        {
            if ((only is { } o && o != connection) || !DevToolsGate.FromLoopback(_transport.EndPointOf(connection))) continue;
            foreach (var p in packets) _transport.Send(connection, p);
        }
    }

    /// <summary>Once a second to every loopback player, bot and spectator: the set's hash, so a client with another one asks for it (<see cref="DevCommandKind.TuneSync"/>). Nothing in Musou Mode or Warfront.</summary>
    void TuneBeaconTick()
    {
        if (_clock.Now < _nextTuneBeacon || !TuningOn) return;
        _nextTuneBeacon = _clock.Now + TimeSpan.FromSeconds(1);
        var packet = Protocol.Write(new DevTuneSync(LiveTuning.Hash, 0, 0, []));
        foreach (var (connection, peer) in _peers)
            if (DevToolsGate.FromLoopback(_transport.EndPointOf(connection))) _transport.Send(connection, packet);
    }

    /// <summary>Writes the set to <see cref="ServerOptions.TuningCarryFile"/> (changes only, by key), so the supervisor's next match starts with it. A failure is logged and play goes on.</summary>
    void WriteTuningCarry()
    {
        if (_options.TuningCarryFile is not { } path) return;
        try
        {
            var join = World.JoinConfig;
            string text = TuningFile.Write(LiveTuning, join, "carried over", ContentProfiles.Name(join.Extras), "");
            if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            string temp = path + ".tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log?.Invoke($"dev tools: the tuning carry-over file could not be written ({e.GetType().Name}); the next match starts without the edits");
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmContent;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// dev-tools (owner, 2026-11-17): the developer panel (<see cref="DevToolsPanel"/>), F6. Built when the server first announces the tools (<see cref="GameClient.Dev"/>; a server without
/// <c>--dev-tools</c> never does, so nothing is built and nothing runs but a few comparisons a frame). The state also drives two things on every client of such a server, bots included:
/// the time scale (the client's clock and Godot's <c>Engine.TimeScale</c> run at the server's fraction, so prediction, interpolation, timers, animation and effects follow the scaled
/// server together; sound is not slowed) and, on a bot, the live accuracy and range the panel sets (the bot's own aim model is rebuilt). Test aids: <c>--dev-panel</c> opens the panel at
/// once, <c>--dev-script "inv:on,add:chaos,..."</c> presses the controls in turn (<c>--dev-script-step</c> seconds apart, default 2; the words are <see cref="DevToolsPanel.ControlWords"/>),
/// and every change of the server's state is logged as <c>devtools: ...</c>.
/// </summary>
public partial class NetworkView
{
    static readonly string[] DevArgs = OS.GetCmdlineUserArgs();
    DevToolsPanel? _devPanel;
    string[]? _devScript;
    int _devScriptAt;
    string _devLogged = "";
    ScalableClock? _devClock;
    double _devScaleApplied = 1.0;
    bool _devBotCaptured;
    float? _devOwnAccuracy, _devOwnRange;

    static string? DevArg(string name)
    {
        int i = Array.IndexOf(DevArgs, name);
        return i >= 0 && i + 1 < DevArgs.Length && !DevArgs[i + 1].StartsWith("--") ? DevArgs[i + 1] : null;
    }

    bool DevPanelOpen => _devPanel?.IsOpen == true;

    /// <summary>The F6 panel; a spectator's (observer mode) hides the tools that act on the own body (spectator-devtools-1214).</summary>
    DevToolsPanel NewDevPanel() => new(() => _client?.Dev, (kind, argument, value, extra) => _client?.SendDevCommand(kind, argument, value, extra) == true, DevTeleportTargets, DevMapChoices, () => _client?.MapName ?? "", DevCurrentMode, DevNewMatch, DevBotChoices)
        { Spectator = Observe };

    /// <summary>
    /// Protocol 97 (devtools-bot-controls): the KICK list: every bot the server lists (<see cref="DevState.Bots"/>, any origin), with the scoreboard's name and class ("P7" and no class until the
    /// scoreboard has it), newest player last.
    /// </summary>
    List<DevToolsPanel.BotChoice> DevBotChoices()
    {
        var list = new List<DevToolsPanel.BotChoice>();
        if (_client?.Dev is not { } state) return list;
        var rows = _client.Scoreboard?.Players;
        foreach (var bot in state.BotList)
        {
            var row = rows?.FirstOrDefault(p => p.PlayerId == bot.PlayerId);
            string name = row is { Name.Length: > 0 } r ? r.Name : "P" + bot.PlayerId;
            string cls = row is { } known ? " - " + ClassLabel(known.Class) : "";
            list.Add(new(bot.PlayerId, $"{name} - {(bot.Team == Team.Chaos ? "Chaos" : "Loyalist")}{cls}{(bot.Added ? "  (added here)" : "")}", bot.Team));
        }
        return list;
    }

    /// <summary>
    /// Host rules M2: the <c>newmatch:</c> script word (<see cref="DevNewMatchWords"/>): a part left out keeps what the server plays now (its mode, this map, the rules and profile of its Challenge).
    /// Null when sent, else why not.
    /// </summary>
    string? DevNewMatch(string arg)
    {
        if (_client is null || DevCurrentMode() is not { } mode) return "NEW MATCH is Classic PvP only (not Musou Mode or Warfront) and needs a connection.";
        if (!DevNewMatchWords.TryParse(arg, mode, _client.Rules, _client.ServerContent ?? _config!.Extras, out var request, out string error)) return error;
        if (!_client.SendDevNewMatch(request.Mode, request.Map, request.MapName, 0, 0, request.Content, request.Rules)) return "Not connected as a player.";
        GD.Print($"devtools: new match sent: {request.Mode}, {(request.Map == DevMatchMap.Classic ? request.MapName : "this map")}, rules {(request.Rules.IsDefault ? "original" : RuleShareCode.Encode(request.Rules))}, content {ContentProfiles.Name(request.Content)}");
        return null;
    }

    /// <summary>devtools-mode-pick (protocol 96): the Classic PvP mode being played, for the MODE row; null in Musou Mode and Warfront (the row is hidden there) or without a connection.</summary>
    GameMode? DevCurrentMode() => _client is null || _config is null || _config.Extras.HasFlag(ContentExtras.Musou) ? null : _client.Match.Mode;

    IReadOnlyList<MapEntry>? _devMapCatalog;
    GameMode? _devMapMode;
    List<DevToolsPanel.MapChoice> _devMaps = [];

    /// <summary>
    /// devtools-map-pick (protocol 86): the maps the picker lists, by display name, in the order the server counts them (<see cref="DevMapPicks"/>: the install's playable competitive maps that offer
    /// the server's mode, Manufactorum first). Empty in Musou Mode (its dev tools stay as they were) or when the install lists none.
    /// </summary>
    IReadOnlyList<DevToolsPanel.MapChoice> DevMapChoices()
    {
        if (_client is null || _config is null || _config.Extras.HasFlag(ContentExtras.Musou)) return [];
        var mode = _client.Match.Mode;
        if (_devMapCatalog is null)
        {
            try { _devMapCatalog = MapCatalog.Read(_gameDir); } catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or NotSupportedException) { _devMapCatalog = []; }
        }
        if (mode != _devMapMode)
        {
            _devMapMode = mode;
            _devMaps = DevMapPicks.For(_devMapCatalog, mode).Select(m => new DevToolsPanel.MapChoice(m.Name, m.DisplayName)).ToList();
            GD.Print($"devtools: map list for {mode}: {_devMaps.Count} maps{(_devMaps.Count > 0 ? $" ({string.Join(", ", _devMaps.Select(m => m.Name))})" : "")}");   // devtools-mode-pick: a mode pick's rejoin shows the new mode's list
        }
        return _devMaps;
    }

    /// <summary>The teleport list: both spawn rooms, the control points and the other players the scoreboard knows.</summary>
    List<DevToolsPanel.TeleportChoice> DevTeleportTargets()
    {
        var list = new List<DevToolsPanel.TeleportChoice>
        {
            new("Spawn room: Loyalists", DevTeleportKind.SpawnRoom, 0), new("Spawn room: Chaos", DevTeleportKind.SpawnRoom, 1),
        };
        if (_client is null) return list;
        for (int i = 0; i < _client.Points.Count; i++) list.Add(new($"Control point {(char)('A' + i)}", DevTeleportKind.ControlPoint, i));
        if (_client.Scoreboard is { } board)
            foreach (var p in board.Players.OrderBy(p => p.PlayerId))
                if (p.PlayerId != _client.PlayerId) list.Add(new($"Player {(p.Name.Length > 0 ? p.Name : "P" + p.PlayerId)} ({p.Team})", DevTeleportKind.Player, p.PlayerId));
        return list;
    }

    /// <summary>The server's time scale on this client (its clock and the engine's time scale), and on a bot the live aim values; nothing to do on a server without the tools.</summary>
    void DevTimeAndBots(DevState? state)
    {
        // (the state's own freshness is judged on real time, GameClient.UnscaledClock: a dead server's state expires even while the clock stands still)
        double scale = state is null ? 1.0 : DevTools.TimeScales[Math.Clamp(state.TimeScale, 0, DevTools.TimeScales.Length - 1)];
        if (scale != _devScaleApplied)
        {
            _devScaleApplied = scale;
            if (_devClock is not null) _devClock.Scale = scale;
            Engine.TimeScale = Math.Max(scale, 0.001);   // animation, effects and every delta-driven part follow (a pause is a near stop; Godot does not take 0)
            GD.Print($"devtools: time scale {scale:0.##} (client clock and engine)");
        }
        if (_bot && state is not null)
        {
            var brain = BotBrainOf(); brain.ReadAimFlags();   // T1: the aim flags are the bot brain's (src/SmBots)
            if (!_devBotCaptured) { _devBotCaptured = true; _devOwnAccuracy = brain.AccuracyFlag; _devOwnRange = brain.RangeFlag; }
            float? accuracy = state.BotAccuracy == Protocol.DevNoValue ? _devOwnAccuracy : state.BotAccuracy / 1000f;
            if (accuracy != brain.AccuracyFlag) { brain.AccuracyFlag = accuracy; GD.Print($"devtools: bot accuracy {(accuracy is { } a ? a.ToString("0.###") : "own")}"); }   // the aim model is rebuilt from it
            float? range = state.BotRange == 0 ? _devOwnRange : state.BotRange;
            if (range != brain.RangeFlag) { brain.RangeFlag = range; GD.Print($"devtools: bot range {(range is { } r ? r.ToString("0") + " m" : "own")}"); }
        }
    }

    /// <summary>Once a frame, after the network update: builds the panel when the tools are announced, runs the test script, keeps an open panel in step with the server.</summary>
    void DevToolsFrame()
    {
        if (_client is null) { if (_devScaleApplied != 1.0) DevTimeAndBots(null); return; }   // no connection: back to normal time at once
        if (_client.Status == ClientStatus.Rejected && !_devRefusalSeen) { _devRefusalSeen = true; ExtrasDevNextMap(""); }   // EXTRAS-HOOK: a refused join (a map hash the server did not accept) forgets a picked map file
        var state = _client.Status == ClientStatus.Connected ? _client.Dev : null;   // a dropped connection (a rotation rejoin included) is back to normal time too
        if (state is null && _devPanel is null && _devScaleApplied == 1.0) return;   // a normal server: nothing
        DevTimeAndBots(state);
        if (state is not null && state.NextMapFile != _devNextMapFile && DevServerLoopback)
        {
            _devNextMapFile = state.NextMapFile;
            ExtrasDevNextMap(_devNextMapFile);   // EXTRAS-HOOK: the map file the tools picked (protocol 95), empty when the pick was withdrawn: the rejoin loads exactly it (bots too)
        }
        if (_devPanel is null && !_bot && state is not null)
        {
            AddChild(_devPanel = NewDevPanel());
            if (DevArgs.Contains(DevToolsPanel.PanelArg)) _devPanel.SetOpen(true);
            if (DevArg(DevToolsPanel.ScriptArg) is { } script) { _devScript = DevToolsPanel.SplitScript(script); _devScriptNextReal = Time.GetTicksMsec() / 1000.0 + 2.0; }
        }
        if (state is not null)
        {
            string line = $"flags={(int)state.Flags} ({state.Flags}) loyalists={state.PlayersLoyalists} (tool bots {state.ToolBotsLoyalists}, queued {state.QueuedLoyalists}) chaos={state.PlayersChaos} (tool bots {state.ToolBotsChaos}, queued {state.QueuedChaos}) bots=[{string.Join(" ", state.BotList.Select(b => $"{b.PlayerId}:{(b.Team == Team.Chaos ? "C" : "L")}{(b.Added ? "+" : "")}"))}] note={state.Note}#{state.NoteSerial} scale={state.TimeScale} acc={state.BotAccuracy} dmg={state.BotDamage} range={state.BotRange} god={state.God} files={state.CanPickFiles}{(state.NextMapFile.Length > 0 ? $" next={state.NextMapFile}" : "")}{(state.Text.Length > 0 ? $" text=\"{state.Text}\"" : "")}";
            if (!_bot && line != _devLogged) { _devLogged = line; GD.Print("devtools: state " + line); }
        }
        if (_devPanel is null) return;
        if (_devPanel.IsOpen) _devPanel.Sync();
        if (_devScript is { } words && _devScriptAt < words.Length && state is not null && Time.GetTicksMsec() / 1000.0 >= _devScriptNextReal)
        {
            string word = words[_devScriptAt++];
            bool known = TuneScriptWord(word) ?? _devPanel.Press(word);   // tuning-panel M1-T3: tune:... words (NetworkView.TuningPanel.cs)
            GD.Print($"devtools: script pressed '{word}'{(known ? "" : " (unknown word)")}");
            double step = double.TryParse(DevArg(DevToolsPanel.ScriptStepArg), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s) && s > 0 ? s : 2.0;
            _devScriptNextReal = Time.GetTicksMsec() / 1000.0 + step;   // real seconds: the script goes on while the game is slowed or paused
        }
    }

    double _devScriptNextReal = double.PositiveInfinity;

    string _devNextMapFile = "";
    bool _devRefusalSeen;
    bool? _devServerLoopback;

    /// <summary>Whether this view's server is on a loopback address (only such a server's named map file is taken: the tools are loopback only, and its folder is this PC's).</summary>
    bool DevServerLoopback => _devServerLoopback ??= TryLoopback(_target);

    static bool TryLoopback(string target)
    {
        try { return System.Net.IPAddress.IsLoopback(ParseEndpoint(target).Address); }
        catch (Exception e) when (e is FormatException or ArgumentException or System.Net.Sockets.SocketException) { return false; }
    }

    /// <summary>
    /// devtools-god-custommap (protocol 95): the server named the map file the developer tools picked (a file name, never a path), or "" when it withdrew the pick or the join was refused; added content
    /// (the Mapmaker) remembers it for the rejoin, or forgets it.
    /// </summary>
    partial void ExtrasDevNextMap(string file);

    /// <summary>
    /// F6 shows or hides the panel (or, when the server has no developer tools, says so for a moment); Esc closes it. It does not open over the Esc menu, the customizer, the spawn choice, a Musou modal
    /// or the sound tuner (<see cref="PickerBusy"/>). While it is open every key and click that no control took is swallowed here, so a click beside the panel cannot recapture the mouse.
    /// </summary>
    bool DevToolsInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F6 })
        {
            if (_client?.Dev is null)
            {
                if (_devPanel is null && _client is not null) AddChild(_devPanel = NewDevPanel());
                _devPanel?.ShowOff();
                return true;
            }
            if (_devPanel is null) return true;   // announced a moment ago: the frame builds the panel
            if (!_devPanel.IsOpen && PickerBusy) return true;
            _devPanel.Toggle();
            return true;
        }
        if (!DevPanelOpen) return false;
        if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Escape }) _devPanel!.SetOpen(false);
        return e is InputEventKey or InputEventMouse or InputEventJoypadButton or InputEventJoypadMotion;
    }
}

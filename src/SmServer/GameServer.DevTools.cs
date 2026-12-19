using System.Net;
using SmContent;
using SmNet;
using SmSim;

namespace SmServer;

/// <summary>The developer tools' setup (protocol 80): the address the server listens on (the gate needs loopback), the launcher of the tools' bots (null: bots cannot be added) and the scalable clock the server runs on (null: the time scale is recorded and sent but changes nothing).</summary>
/// <param name="Maps">The maps the tools may switch to (<see cref="DevMapPicks.For"/>, in the panel's order), or null when this server cannot change map (it does not run under its supervisor, or Musou Mode): a map pick is then refused.</param>
/// <param name="Supervised">devtools-god-custommap: this server runs under a supervisor that starts the next map (a map pick can be obeyed even when the install's map list is unreadable); <see cref="Maps"/> given implies it.</param>
/// <param name="HomeMode">The mode the server was started in (its supervisor's <c>--mode</c>), when this match plays another one (a map that could not run it fell back to Annihilation); null: this match's own.</param>
/// <param name="HomeModeMaps">The names of <see cref="Maps"/> that offer <see cref="HomeMode"/> (null with no home mode): a pick of one plays in the home mode again, any other in Annihilation.</param>
/// <param name="GameDir">The game install the server reads (a picked map file's SM1 pieces come from it); null: none (graybox maps only).</param>
/// <param name="CurrentMapFile">The full path of the map file this server plays (<c>--custom-map</c>), else null.</param>
/// <param name="RestoreBots">Protocol 97 (devtools-bot-controls): the bots the match before a pick had (<c>--dev-restore-bots</c>), brought back through the queue at the start; null: none.</param>
/// <param name="ModeMaps">devtools-mode-pick (protocol 96): each Classic PvP mode's pickable maps (<see cref="DevMapPicks.For"/>, in the panel's order), for the mode pick; null when this server cannot change map (a mode pick is then refused).</param>
public sealed record DevToolsSetup(IPAddress Bind, IDevBotLauncher? Launcher, ScalableClock? Clock = null, IReadOnlyList<string>? Maps = null, bool Supervised = false,
    GameMode? HomeMode = null, IReadOnlyCollection<string>? HomeModeMaps = null, string? GameDir = null, string? CurrentMapFile = null,
    IReadOnlyDictionary<GameMode, IReadOnlyList<MapEntry>>? ModeMaps = null, DevBotRestore? RestoreBots = null)
{
    /// <summary>Whether a map pick can be obeyed at all: a supervisor starts the next map.</summary>
    public bool CanChangeMap => Supervised || Maps is { Count: > 0 };
}

public sealed partial record ServerOptions
{
    /// <summary>
    /// Protocol 80 (dev-tools; the owner's request of 2026-11-17): null (the default, and every public or dedicated server) keeps the tools off. Set from <c>--dev-tools</c>; the server
    /// still refuses them unless it listens on loopback alone (<see cref="DevToolsGate"/>).
    /// </summary>
    public DevToolsSetup? DevTools { get; init; }
}

/// <summary>
/// The rule that decides whether a developer-tools request is obeyed (docs/commands.md "Developer tools"): the server was started with <c>--dev-tools</c> AND listens on a loopback
/// address only (127.0.0.1 or ::1, never every interface), AND the request comes from a loopback address. A request from a connection the transport has no address for (an in-process
/// test link) counts as local: only the real UDP transport carries a network, and it always has one.
/// </summary>
public static class DevToolsGate
{
    /// <summary>The tools are on: the switch was given and the bind address is loopback.</summary>
    public static bool Enabled(DevToolsSetup? setup) => setup is not null && IPAddress.IsLoopback(setup.Bind);

    /// <summary>The request's address is loopback (or the transport has none).</summary>
    public static bool FromLoopback(IPEndPoint? remote) => remote is null || IPAddress.IsLoopback(remote.Address);

    /// <summary>Both rules.</summary>
    public static bool Allows(DevToolsSetup? setup, IPEndPoint? remote) => Enabled(setup) && FromLoopback(remote);
}

/// <summary>
/// Developer tools (protocol 80; owner's request, 2026-11-17; ours, test aids, never on a public server): invincibility, frozen bots, infinite ammunition, infinite jump-pack power and
/// adding or removing test bots, asked by the in-game panel (F6) and applied here, on the server, only when <see cref="DevToolsGate"/> says so. With <c>--dev-tools</c> off nothing here
/// runs: no state is sent, no request is read beyond a one-time log line, and the tick loop pays one null check.
/// </summary>
public sealed partial class GameServer
{
    sealed class ToolBot(IDevBotProcess process, Team team, uint token, TimeSpan startedAt)
    {
        /// <summary>The nonce this bot's Hello carries (its own, random): the player with it is this process, whatever its side.</summary>
        public uint Token { get; } = token;
        public TimeSpan StartedAt { get; } = startedAt;
        public IDevBotProcess Process { get; } = process;
        public Team Team { get; } = team;
        /// <summary>The connection of the player this process became (null while it is still joining).</summary>
        public int? Connection;
    }

    readonly List<ToolBot> _toolBots = new();
    readonly HashSet<string> _devRefusals = new();
    readonly Dictionary<Team, int> _toolBotsStarted = new();
    bool _devDirty;
    int _devTimeScale, _devAccuracy = Protocol.DevNoValue, _devDamage = -1, _devRange;
    bool _devDamageSet;
    DevToolsFlags _lastDevFlags;
    byte _devNoteSerial;
    DevNote _devNote;
    TimeSpan _nextDevState;
    (int Loyalists, int Chaos, int ToolLoyalists, int ToolChaos) _devCounts;

    /// <summary>Bots still joining that the tools may have waiting at once (each is a whole game client, 0.65 GB).</summary>
    public const int MaxStartingToolBots = 3;
    /// <summary>A tool bot that has not joined after this long is stopped and its slot freed.</summary>
    public static readonly TimeSpan ToolBotJoinTimeout = TimeSpan.FromSeconds(60);
    /// <summary>Developer-tools requests taken per peer per second.</summary>
    const double DevRequestRate = 6;

    /// <summary>Whether the tools are on for this server (the switch given and the bind address loopback).</summary>
    public bool DevToolsOn => DevToolsGate.Enabled(_options.DevTools);

    /// <summary>The bots the tools started and that are still running.</summary>
    public int ToolBotCount => _toolBots.Count(b => b.Process.Running);

    void NoteDevRefused(string why)
    {
        if (_devRefusals.Add(why)) Log?.Invoke($"dev tools request ignored: {why} (logged once)");
    }

    /// <summary>Test seam (spectator-devtools-1214): requests from a spectator refused because they need a body (god mode, kill me, teleport) or are the cancel editor's.</summary>
    public int DevSpectatorRefusals { get; private set; }

    void Answer(DevNote note, string text = "") { _devNote = note; _devNoteText = text; _devNoteSerial++; _devDirty = true; }

    string _devNoteText = "";

    /// <summary>
    /// The developer-tools gate every request passes (<see cref="DevToolsGate"/>; host rules M2: shared by <see cref="DevCommand"/> and <see cref="DevNewMatch"/>): the tools on, a loopback requester, never
    /// a bot, a spectator only for a request that needs no body (spectator-devtools-1214, <see cref="DevSpectatorRules"/>; <paramref name="kind"/> null: a NEW MATCH, which needs none) and, when
    /// <paramref name="limited"/>, the per-peer rate. False when the request is to be ignored (a too-fast one has been answered).
    /// </summary>
    bool DevRequestAllowed(int connection, Peer peer, bool limited, DevCommandKind? kind = null)
    {
        peer.LastHeard = _clock.Now;
        if (!DevToolsOn) { NoteDevRefused("this server was not started with --dev-tools on a loopback address"); return false; }
        var remote = _transport.EndPointOf(connection);
        if (!DevToolsGate.FromLoopback(remote)) { NoteDevRefused($"{remote?.Address} is not a loopback address"); return false; }
        if (peer.Bot) return false;   // a bot never commands the tools (a bot spectator neither)
        if (peer.Spectator && kind is { } k && !DevSpectatorRules.SpectatorMay(k))
        {
            // spectator-devtools-1214 (owner 2026-12-14): a spectator has no body, so god mode, kill me and teleport (and the cancel editor's sync) stay a player's
            DevSpectatorRefusals++;
            NoteDevRefused($"a spectator's {k} request (it acts on the requester's own body, or is the cancel editor's)");
            return false;
        }
        // The rate limit counts real time: the server's clock stands still when paused, and a bucket on it would never refill (a pause that locks itself in). Changing the time scale is never limited.
        var real = _options.DevTools?.Clock?.Real.Now ?? _clock.Now;
        peer.DevRequests ??= new TokenBucket(DevRequestRate, DevRequestRate);
        if (limited && !peer.DevRequests.TryTake(real)) { Answer(DevNote.TooFast); SendDevStates(); return false; }
        return true;
    }

    void OnDevCommand(int connection, Peer peer, DevCommand cmd)
    {
        if (cmd.Kind == DevCommandKind.TuneSync) { OnTuneSyncRequest(connection, peer); return; }   // tuning-panel: its own gate, which lets a bot ask (GameServer.DevTune.cs)
        if (cmd.Kind == DevCommandKind.CancelSync && peer.Bot && !peer.Spectator) { OnBotCancelSyncRequest(connection, peer); return; }   // tuning-panel M1 F8 fix: a bot plays by the table too (GameServer.DevCancel.cs)
        if (!DevRequestAllowed(connection, peer, limited: cmd.Kind != DevCommandKind.SetTimeScale, cmd.Kind)) return;
        switch (cmd.Kind)
        {
            case DevCommandKind.SetFlag: SetDevFlag(peer, (DevToolsFlags)cmd.Argument, cmd.Value); break;
            case DevCommandKind.AddBot when cmd.Argument <= DevSides.Chaos: AddToolBots(peer, cmd.Argument == DevSides.Chaos ? Team.Chaos : Team.SpaceMarines, DevBots.Count(cmd.Extra)); break;
            case DevCommandKind.RemoveBot when cmd.Argument <= DevSides.Chaos: RemoveBots(peer, cmd.Argument == DevSides.Chaos ? Team.Chaos : Team.SpaceMarines, DevBots.Count(cmd.Extra)); break;
            case DevCommandKind.KickBots when cmd.Argument <= DevSides.Both: KickBots(peer, cmd.Argument); break;   // protocol 97 (GameServer.DevBots.cs)
            case DevCommandKind.KickBot: KickBot(peer, cmd.Extra); break;
            case DevCommandKind.EndMatch:
                if (World.DevEndMatch()) { Log?.Invoke($"dev tools: end match now (player {peer.PlayerId}): {World.State}, winner {World.Winner}"); Answer(DevNote.Applied); }
                else Answer(DevNote.NotPlaying);
                break;
            case DevCommandKind.SkipMatch:
                if (World.DevSkipMatch(MatchFlowWire.RotationRejoinTicks)) { Log?.Invoke($"dev tools: skip to the next match{(World.Rules is { RotatesAfterMatch: true } ? " (the next map in the rotation)" : "")} (player {peer.PlayerId})"); Answer(DevNote.Applied); }
                else Answer(DevNote.NotPlaying);
                break;
            case DevCommandKind.RestartMatch:
                bool wasIndefinite = (World.DevFlags & DevToolsFlags.Indefinite) != 0;
                if (World.DevRestartMatch())
                {
                    Log?.Invoke($"dev tools: restart match, same map, fresh scores (player {peer.PlayerId}): {World.State}");
                    if (wasIndefinite) Log?.Invoke("dev tools: indefinite match OFF (the match was restarted: the new match is normal)");
                    Answer(DevNote.Applied);
                }
                else Answer(DevNote.NotPlaying);
                break;
            case DevCommandKind.PickMap: PickMap(peer, cmd.Argument); break;
            case DevCommandKind.PickMode: PickMode(peer, cmd.Argument); break;
            case DevCommandKind.SetGod: SetGod(peer, cmd.Value); break;
            case DevCommandKind.PickMapFile:
            {
                // devtools-god-custommap (protocol 95): a saved Mapmaker map is added content (Extras/GameServer.MapmakerDevPick.cs); a build or profile without it refuses here.
                bool handled = false;
                if (!_devFilePickBusy) _pendingNewMatch = null;   // a plain file pick: the mode, rules and profile stay as they are (review M1: never while a NEW MATCH's check runs; that pick is answered "still being checked")
                ExtrasDevPickFile(peer.PlayerId, cmd.Argument, cmd.Extra, ref handled);   // EXTRAS-HOOK
                if (!handled) { Log?.Invoke("dev tools: map file pick refused: this build or content profile has no custom maps"); Answer(DevNote.NotInThisMode, NoCustomMapsText); }
                break;
            }
            case DevCommandKind.KillMe:
                if (World.DevKill(peer.PlayerId)) { Log?.Invoke($"dev tools: kill me (player {peer.PlayerId})"); Answer(DevNote.Applied); }
                else Answer(DevNote.NotPlaying);
                break;
            case DevCommandKind.KillBots when cmd.Argument <= 2: KillBots(peer, cmd.Argument); break;
            case DevCommandKind.Teleport: TeleportRequester(peer, cmd); break;
            case DevCommandKind.SetTimeScale: SetTimeScale(peer, cmd.Argument); break;
            case DevCommandKind.CancelSync: SendCancelSync(connection); break;
            case DevCommandKind.SetBotAccuracy or DevCommandKind.SetBotDamage or DevCommandKind.SetBotRange: SetBotTuning(peer, cmd); break;
            default: Answer(DevNote.BadValue); break;
        }
        _devDirty = true;
        if (cmd.Kind is DevCommandKind.AddBot or DevCommandKind.RemoveBot or DevCommandKind.KickBots or DevCommandKind.KickBot)
        {
            if (!RotationDue) _lastBotSnapshot = DevBotRestoreNow();   // review polish (lead 49): a SKIP right after a bot control carries the counts as they are now, not those of the last tenth tick
            RefreshDevBotList();   // protocol 97: the answer carries the bot list as it is now
        }
        if (DevToolsOn) SendDevStates();   // at once, not at the next tick: a paused server runs no ticks
    }

    /// <summary>
    /// The map the tools picked (the match is ending; the server's supervisor starts it), else null: a Classic map's archive name, or (protocol 95, added content) the full path of a saved Mapmaker map file.
    /// </summary>
    public string? PickedMap => Picked?.Map;

    /// <summary>
    /// Host rules M2: the whole pick on its way to the supervisor (<see cref="RotationSupervisor.WritePick"/>): map, this match's mode override, and the mode, host rules and content profile that stay
    /// the server's from then on; null: none. A restart (or any leaving of the end screen) cancels a pick that has not left yet.
    /// </summary>
    public MatchPick? Picked
    {
        get { if (_picked is not null && World.State != MatchState.Ended) _picked = null; return _picked; }
    }
    MatchPick? _picked;

    /// <summary>
    /// devtools-mode-pick (protocol 96): the server's new mode after a mode pick (<c>"annihilation"</c> or <c>"seize"</c>, the words of <c>--mode</c>): the supervisor plays the picked map in it and keeps it as its
    /// own mode for every later match (map picks and rotations included); null: the mode stays as it is.
    /// </summary>
    public string? PickedHomeMode => Picked?.Home;

    /// <summary>Host rules M2: the host rules a NEW MATCH chose (they stay the server's from then on); null: unchanged.</summary>
    public RuleSet? PickedRules => Picked?.Rules;

    /// <summary>Host rules M2: the content profile a NEW MATCH chose (it stays the server's from then on); null: unchanged.</summary>
    public ContentExtras? PickedContent => Picked?.Content;

    /// <summary>
    /// devtools-god-custommap: the mode the picked map plays in when it is not the server's own (<c>"annihilation"</c>: the map cannot run the mode the server was started in); null: the server's own mode.
    /// The supervisor gives the next match <c>--mode</c> with it (RotationSupervisor.cs).
    /// </summary>
    public string? PickedModeOverride => Picked?.ModeOverride;

    /// <summary>
    /// Records a pick (map picks, mode picks, NEW MATCH and the added content's map-file pick, one path; host rules M2). Protocol 97 (devtools-bot-controls): the pick carries this match's bot counts
    /// (<see cref="DevBotRestoreNow"/>), which the next match brings back, and the queue of bot starts is dropped (no process is started for a match that is ending).
    /// </summary>
    void SetPick(MatchPick pick)
    {
        var bots = DevBotRestoreNow();
        _picked = pick with { Bots = bots.IsEmpty ? null : bots };
        if (_toolBotQueue.Count > 0) { Log?.Invoke($"dev tools: {_toolBotQueue.Count} queued bot start(s) dropped: the match ends for a pick; the next match brings the bots back"); _toolBotQueue.Clear(); _devDirty = true; }
        if (!bots.IsEmpty) Log?.Invoke($"dev tools: the next match brings back {bots.Loyalists} loyalist and {bots.Chaos} chaos bot(s) ({bots.OwnLoyalists} and {bots.OwnChaos} started by the tools)");
    }

    /// <summary>The mode the server was started in (its supervisor's), which a pick plays in when the map offers it.</summary>
    GameMode HomeMode => _options.DevTools?.HomeMode ?? World.Rules?.Mode ?? GameMode.Annihilation;

    /// <summary>
    /// Protocol 86: ends the match now and starts a new one on the chosen map. The server cannot swap its map in place (one process, one map), so it does what a rotation does: the match ends, the
    /// snapshots say NEXT MAP (clients rejoin at the same address once the end clock shows a second), the server stops answering joins and leaves with the rotation's exit code, and its supervisor
    /// starts the picked map (Program.cs, RotationSupervisor.cs). The map already being played is only restarted (fresh scores), as the restart button does.
    /// </summary>
    void PickMap(Peer peer, byte index)
    {
        if (World.Config.Extras.HasFlag(ContentExtras.Musou)) { Log?.Invoke("dev tools: map pick refused: not in Musou Mode"); Answer(DevNote.NotInThisMode); return; }
        if (_options.DevTools?.Maps is not { Count: > 0 } maps) { Log?.Invoke("dev tools: map pick refused: this server cannot change its map (it does not run under its supervisor)"); Answer(DevNote.NoMapChange); return; }
        if (_devFilePickBusy) { Answer(DevNote.MapLoading, "A map file is still being checked; wait a moment."); return; }
        if (index >= maps.Count) { Log?.Invoke($"dev tools: map pick refused: no map {index} of {maps.Count}"); Answer(DevNote.BadValue); return; }
        if (PickedMap is not null) { Answer(DevNote.Applied, PickOnItsWay); return; }   // a pick is already on its way: the second click changes nothing (devtools-mode-pick review: said in words)
        string map = maps[index];
        if (map.Equals(Map?.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (World.DevRestartMatch()) { Log?.Invoke($"dev tools: map pick {map} is the map being played: restart match, fresh scores (player {peer.PlayerId})"); Answer(DevNote.Applied); }
            else Answer(DevNote.NotPlaying);
            return;
        }
        // devtools-god-custommap: a match that fell back to Annihilation goes back to the server's own mode on a map that offers it (the list is this match's mode's, so a pick always runs here).
        bool fallback = _options.DevTools?.HomeModeMaps is { } home && !home.Contains(map);
        if (!World.DevPickEnd(MatchFlowWire.RotationRejoinTicks)) { Answer(DevNote.NotPlaying); return; }
        SetPick(new MatchPick(map, fallback ? ModeWords.Annihilation : null));
        Log?.Invoke($"dev tools: map pick {map}{(fallback ? $" in Annihilation (it does not offer {HomeMode})" : "")}: the match ends now and a new one starts on it (player {peer.PlayerId}); clients rejoin as after a rotation");
        if (fallback) Answer(DevNote.MapModeFallback, $"Starting {map} in Annihilation: it does not offer {ModeWords.Name(HomeMode)}.");
        else Answer(DevNote.Applied);
    }

    /// <summary>
    /// The map a pick in <paramref name="mode"/> keeps from this match: the map file being played (added content, through <see cref="ExtrasCurrentMapFileFor"/>: Annihilation always, Seize Ground when
    /// it has capture points), else the Classic map being played when <paramref name="list"/> (the mode's pickable maps) has it; null: this map does not offer the mode. <paramref name="isFile"/>: this
    /// match plays a map file (then no Classic map is kept).
    /// </summary>
    (string Map, string Label)? CurrentMapFor(GameMode mode, IReadOnlyList<MapEntry> list, out bool isFile)
    {
        string? map = null, label = null;
        isFile = false;
        ExtrasCurrentMapFileFor(mode, ref map, ref label, ref isFile);   // EXTRAS-HOOK: a Mapmaker map file being played (the file pick's own mode rule)
        if (isFile) return map is not null ? (map, label ?? map) : null;
        if (Map?.Name is { } name && list.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } here) return (here.Name, here.DisplayName);
        return null;
    }

    /// <summary>
    /// Host rules M2 (the mode-pick review: the Mapmaker map-file rule behind an Extras hook): the map file being played, when this match plays one (<paramref name="isFile"/>), and whether it offers
    /// <paramref name="mode"/> (<paramref name="map"/> its full path and <paramref name="label"/> its file name; left null when it does not). Unimplemented (a build without added content), no match plays a file.
    /// </summary>
    partial void ExtrasCurrentMapFileFor(GameMode mode, ref string? map, ref string? label, ref bool isFile);

    /// <summary>
    /// Protocol 96 (devtools-mode-pick; the owner 2026-12-01): ends the match now and starts a new one in the chosen Classic PvP mode, by the map pick's own path (<see cref="World.DevPickEnd"/>, the
    /// supervisor). The map being played is kept when it offers the mode (a map file: Annihilation always, Seize Ground when it has capture points), else the first map of that mode's list is played. The
    /// pick carries the new mode as the supervisor's home mode (<see cref="PickedHomeMode"/>), so it stays the server's mode. The mode being played (and the server's own) is only restarted, fresh scores.
    /// </summary>
    void PickMode(Peer peer, byte argument)
    {
        if (!MatchPickPossible("mode pick", "The mode pick is Classic PvP only; Musou Mode and Warfront keep their own mode.", out var modeMaps)) return;
        if (argument > (byte)GameMode.SeizeGround) { Log?.Invoke($"dev tools: mode pick refused: no mode {argument}"); Answer(DevNote.BadValue); return; }
        var mode = (GameMode)argument;
        var playing = World.Rules?.Mode ?? GameMode.Annihilation;
        if (mode == playing && mode == HomeMode)
        {
            if (World.DevRestartMatch()) { Log?.Invoke($"dev tools: mode pick {ModeWords.Name(mode)} is the mode being played: restart match, fresh scores (player {peer.PlayerId})"); Answer(DevNote.Applied, $"{ModeWords.Name(mode)} is being played: the match restarted with fresh scores."); }
            else Answer(DevNote.NotPlaying);
            return;
        }
        var list = modeMaps.TryGetValue(mode, out var maps) ? maps : [];
        bool kept = true;
        var chosen = CurrentMapFor(mode, list, out _);
        if (chosen is null && list.Count > 0) { chosen = (list[0].Name, list[0].DisplayName); kept = false; }
        if (chosen is not { } c) { Log?.Invoke($"dev tools: mode pick {ModeWords.Name(mode)} refused: no map of this install offers it"); Answer(DevNote.MapRefused, $"No map of this install offers {ModeWords.Name(mode)}; the match goes on."); return; }
        if (!World.DevPickEnd(MatchFlowWire.RotationRejoinTicks)) { Answer(DevNote.NotPlaying); return; }
        SetPick(new MatchPick(c.Map, Home: ModeWords.Word(mode)));
        Log?.Invoke($"dev tools: mode pick {ModeWords.Name(mode)} on {RotationSupervisor.MapLabel(c.Map)} ({(kept ? "the map being played" : $"the first {ModeWords.Name(mode)} map; {Map?.Name ?? "this map"} does not offer it")}): the match ends now and a new one starts in it (player {peer.PlayerId}); clients rejoin as after a rotation; {ModeWords.Name(mode)} stays the server's mode");
        Answer(DevNote.Applied, $"{ModeWords.Name(mode)} on {c.Label}{(kept ? " (this map)" : $" ({Map?.Name ?? "this map"} does not offer it)")}: everyone rejoins in a few seconds.");
    }

    /// <summary>
    /// The gates a mode pick and NEW MATCH share (host rules M2): Classic PvP (not Musou Mode or Warfront), a supervisor with the install's map lists, no map file being checked, no pick on its way. False
    /// once it has answered; else the mode lists.
    /// </summary>
    bool MatchPickPossible(string what, string musouText, out IReadOnlyDictionary<GameMode, IReadOnlyList<MapEntry>> modeMaps)
    {
        modeMaps = null!;
        if (World.Config.Extras.HasFlag(ContentExtras.Musou)) { Log?.Invoke($"dev tools: {what} refused: not in Musou Mode or Warfront"); Answer(DevNote.NotInThisMode, musouText); return false; }
        if (_options.DevTools?.ModeMaps is not { } lists)
        {
            // review: a supervised server has no lists only when the install's map list could not be read (Program.cs says so at start)
            if (_options.DevTools?.Supervised == true) { Log?.Invoke($"dev tools: {what} refused: the install's map list could not be read at start, so this server has no map lists"); Answer(DevNote.NoMapChange, $"The install's map list could not be read; the {what} is off on this server."); }
            else { Log?.Invoke($"dev tools: {what} refused: this server cannot change its map (it does not run under its supervisor)"); Answer(DevNote.NoMapChange); }
            return false;
        }
        if (_devFilePickBusy) { Answer(DevNote.MapLoading, "A map file is still being checked; wait a moment."); return false; }
        if (PickedMap is not null) { Answer(DevNote.Applied, PickOnItsWay); return false; }   // a pick is already on its way: the second click changes nothing
        modeMaps = lists;
        return true;
    }

    /// <summary>devtools-mode-pick (review): the answer to a map or mode pick while another is already on its way (it changes nothing).</summary>
    internal const string PickOnItsWay = "A map or mode change is already on its way.";

    /// <summary>Added content's map-file pick is under way (its file is being read and checked off the tick); a Classic pick waits for it.</summary>
    bool _devFilePickBusy;

    /// <summary>
    /// Protocol 95 (devtools-god-custommap): a map-file pick (<see cref="DevCommandKind.PickMapFile"/>), for the added content that has map files (the Mapmaker): <paramref name="index"/> into its list and the
    /// file name's 16-bit <paramref name="check"/>. Sets <paramref name="handled"/> when it answered. Unimplemented (a build without added content), the core refuses.
    /// </summary>
    partial void ExtrasDevPickFile(int player, byte index, int check, ref bool handled);

    /// <summary>Once every <see cref="Update"/> on a server with the tools on (a paused one too): added content finishes a map-file pick whose check ran off the tick.</summary>
    partial void ExtrasDevPoll();

    /// <summary>Whether this server takes map-file picks (<see cref="DevState.CanPickFiles"/>): added content says so for a match that can play its map files.</summary>
    partial void ExtrasDevCanPickFiles(ref bool can);

    /// <summary>
    /// Protocol 95: god mode for the requester alone (devtools-god-custommap, owner 2026-11-28). The world's <see cref="World.SetDevGod"/>: no damage to that player from anything that deals damage, as
    /// Invincible gives everyone; bots and other players are untouched, and the "all players and bots invincible" switch stays as it is.
    /// </summary>
    void SetGod(Peer peer, bool on)
    {
        if (World.SetDevGod(peer.PlayerId, on)) Log?.Invoke($"dev tools: god mode {(on ? "ON" : "OFF")} for player {peer.PlayerId} only");
        Answer(DevNote.Applied);
    }

    void KillBots(Peer peer, byte which)
    {
        int killed = 0;
        foreach (var p in _peers.Values)
        {
            if (!p.Bot || p.Spectator || !World.Players.TryGetValue(p.PlayerId, out var s)) continue;
            if (which == 0 && s.Team != Team.SpaceMarines || which == 1 && s.Team != Team.Chaos) continue;
            if (World.DevKill(p.PlayerId)) killed++;
        }
        Log?.Invoke($"dev tools: kill bots ({(which == 0 ? "loyalists" : which == 1 ? "chaos" : "both sides")}): {killed} killed (player {peer.PlayerId})");
        Answer(DevNote.Applied);
    }

    void TeleportRequester(Peer peer, DevCommand cmd)
    {
        if (cmd.Argument > (byte)DevTeleportKind.Player) { Answer(DevNote.BadValue); return; }
        var kind = (DevTeleportKind)cmd.Argument;
        string target = kind switch { DevTeleportKind.SpawnRoom => $"spawn room ({(cmd.Extra == 1 ? "chaos" : "loyalists")})", DevTeleportKind.ControlPoint => $"control point {cmd.Extra}", _ => $"player {cmd.Extra}" };
        if (World.DevTeleport(peer.PlayerId, kind, cmd.Extra, out string why) && World.Players.TryGetValue(peer.PlayerId, out var now))
        {
            Log?.Invoke($"dev tools: teleport player {peer.PlayerId} to {target}: {now.Position.X:0.#},{now.Position.Y:0.#},{now.Position.Z:0.##}");
            Answer(DevNote.Applied);
        }
        else { Log?.Invoke($"dev tools: teleport player {peer.PlayerId} to {target} refused: {why}"); Answer(DevNote.TeleportBlocked); }
    }

    void SetTimeScale(Peer peer, int index)
    {
        if (index < 0 || index >= DevTools.TimeScales.Length) { Answer(DevNote.BadValue); return; }
        _devTimeScale = index;
        float scale = DevTools.TimeScales[index];
        if (_options.DevTools?.Clock is { } clock) clock.Scale = scale;
        Log?.Invoke($"dev tools: time scale {(scale == 0f ? "0 (paused)" : scale.ToString("0.##"))} (player {peer.PlayerId})");
        Answer(DevNote.Applied);
    }

    void SetBotTuning(Peer peer, DevCommand cmd)
    {
        int v = cmd.Extra;
        switch (cmd.Kind)
        {
            case DevCommandKind.SetBotAccuracy:
                if (v != Protocol.DevNoValue && v > 1000) { Answer(DevNote.BadValue); return; }
                _devAccuracy = v;
                Log?.Invoke(v == Protocol.DevNoValue ? $"dev tools: bot accuracy back to each bot's own (player {peer.PlayerId})" : $"dev tools: bot accuracy {v / 1000f:0.###} (player {peer.PlayerId})");
                break;
            case DevCommandKind.SetBotDamage:
                if (v > 1000) { Answer(DevNote.BadValue); return; }
                _devDamage = v; _devDamageSet = true;
                ApplyBotDamage();
                Log?.Invoke($"dev tools: bot damage x {v / 1000f:0.###} (player {peer.PlayerId})");
                break;
            default:
                if (v != 0 && (v < 5 || v > 1000)) { Answer(DevNote.BadValue); return; }
                _devRange = v;
                Log?.Invoke(v == 0 ? $"dev tools: bot range back to each weapon's own (player {peer.PlayerId})" : $"dev tools: bot range {v} m (player {peer.PlayerId})");
                break;
        }
        Answer(DevNote.Applied);
    }

    /// <summary>The damage every bot deals, as the tools set it (the sim only ever lowers it: 1000 is full damage and removes the server's <c>--bot-damage-scale</c> too).</summary>
    void ApplyBotDamage()
    {
        if (!_devDamageSet) return;
        foreach (var p in _peers.Values)
            if (p.Bot && !p.Spectator) World.SetDamageScale(p.PlayerId, _devDamage / 1000f);
    }

    static string FlagName(DevToolsFlags flag) => flag switch
    {
        DevToolsFlags.Invincible => "invincible", DevToolsFlags.FreezeBots => "freeze bots", DevToolsFlags.InfiniteAmmo => "infinite ammunition", DevToolsFlags.InfiniteJump => "infinite jump pack", DevToolsFlags.Indefinite => "indefinite match", DevToolsFlags.InstantRespawn => "instant respawn", _ => flag.ToString(),
    };

    void SetDevFlag(Peer peer, DevToolsFlags flag, bool on)
    {
        if (!DevTools.IsSingleFlag(flag)) return;
        bool was = (World.DevFlags & flag) != 0;
        World.DevFlags = on ? World.DevFlags | flag : World.DevFlags & ~flag;
        _lastDevFlags = World.DevFlags;
        if (was != on) Log?.Invoke($"dev tools: {FlagName(flag)} {(on ? "ON" : "OFF")} (player {peer.PlayerId})");
        Answer(DevNote.Applied);
    }

    /// <summary>Forgets bots whose process ended and stops those whose player is gone (kicked or timed out): the tools keep no stray process.</summary>
    void PruneToolBots()
    {
        for (int i = _toolBots.Count - 1; i >= 0; i--)
        {
            var bot = _toolBots[i];
            bool ended = !bot.Process.Running;
            bool playerGone = bot.Connection is { } c && !_peers.ContainsKey(c);
            bool neverJoined = bot.Connection is null && _clock.Now - bot.StartedAt > ToolBotJoinTimeout;
            if (neverJoined) Log?.Invoke($"dev tools: bot pid {bot.Process.Id} did not join within {ToolBotJoinTimeout.TotalSeconds:0} s; stopped");
            if (!ended && !playerGone && !neverJoined) continue;
            if (!ended) StopOffTick(bot.Process);   // flaky-tests-1208: the wait for the exit runs off the tick
            _toolBots.RemoveAt(i);
            _devDirty = true;
        }
    }

    /// <summary>Ties each tool bot to the player whose Hello nonce is its token (so a bot from <c>bots.cmd</c> or one the balance moved to another side is never taken for it).</summary>
    void BindToolBots()
    {
        if (_toolBots.All(b => b.Connection is not null)) return;
        foreach (var (connection, peer) in _peers)
        {
            if (!peer.Bot || peer.Spectator || _toolBots.Any(b => b.Connection == connection)) continue;
            var owner = _toolBots.FirstOrDefault(b => b.Connection is null && b.Token == peer.Nonce);
            if (owner is not null) { owner.Connection = connection; _devDirty = true; }
        }
    }

    /// <summary>
    /// Stops every bot the tools started (the server's exit; safe to call twice): every process is told to end first, then all of them are waited for at once, within
    /// <see cref="ToolBotStopWait"/> in all (flaky-tests-1208: it was up to 3 s per bot, one after the other).
    /// </summary>
    public void StopToolBots()
    {
        var bots = _toolBots.ToList();
        _toolBots.Clear();
        foreach (var bot in bots) StopOffTick(bot.Process);
        WaitForToolBotStops(ToolBotStopWait);
    }

    /// <summary>Test seam: the state player <paramref name="playerId"/> on a loopback address is sent now (protocol 95: its own god mode in it).</summary>
    internal DevState DevStateNow(int playerId = 0)
    {
        bool files = false;
        ExtrasDevCanPickFiles(ref files);   // EXTRAS-HOOK: a match that can switch to a saved Mapmaker map says so (the panel shows its row)
        string next = PickedMap is { } picked && Path.IsPathRooted(picked) ? Path.GetFileName(picked) : "";   // a map-file pick: its name, so this PC's clients and bots load exactly it on the rejoin
        return new(World.DevFlags, _devCounts.ToolLoyalists, _devCounts.ToolChaos, _devCounts.Loyalists, _devCounts.Chaos, _devNote, _devNoteSerial,
            _devTimeScale, _devAccuracy, _devDamage >= 0 ? _devDamage : (int)Math.Round(Math.Clamp(_options.BotDamageScale, 0f, 1f) * 1000f), _devRange,
            playerId > 0 && World.IsDevGod(playerId), files, _devNoteText, next, QueuedOn(Team.SpaceMarines), QueuedOn(Team.Chaos), _devBotList);   // protocol 97: the queue and every bot
    }

    /// <summary>Once a tick (one null check with the tools off): the bookkeeping of the tools' bots and the state to the panels, once a second and on every change.</summary>
    void DevToolsTick()
    {
        if (_options.DevTools is null || !DevToolsOn) return;
        if (World.Tick % 10 == 0)
        {
            BindToolBots();
            PruneToolBots();
            DevBotsTick();   // protocol 97: the bots brought back after a pick, the queue of starts and the bot list (GameServer.DevBots.cs)
            int loyalists = 0, chaos = 0;
            foreach (var p in _peers.Values)
                if (!p.Spectator && World.Players.TryGetValue(p.PlayerId, out var s)) { if (s.Team == Team.Chaos) chaos++; else if (s.Team == Team.SpaceMarines) loyalists++; }
            var counts = (loyalists, chaos, _toolBots.Count(b => b.Team == Team.SpaceMarines), _toolBots.Count(b => b.Team == Team.Chaos));
            if (counts != _devCounts) { _devCounts = counts; _devDirty = true; }
            ApplyBotDamage();   // a bot that joined after the tools set the damage gets it
        }
        CancelBeaconTick();
        TuneBeaconTick();   // tuning-panel (protocol 101; GameServer.DevTune.cs)
        var flags = World.DevFlags;
        if (flags != _lastDevFlags)
        {
            // The world itself cleared a flag: the indefinite match ends with the match (the next one is not indefinite).
            if ((_lastDevFlags & DevToolsFlags.Indefinite) != 0 && (flags & DevToolsFlags.Indefinite) == 0)
                Log?.Invoke("dev tools: indefinite match OFF (the next match started)");
            _lastDevFlags = flags; _devDirty = true;
        }
        if (!_devDirty && _clock.Now < _nextDevState) return;
        SendDevStates();
    }

    TimeSpan _nextDevKeep;

    /// <summary>
    /// Called every <see cref="Update"/>, outside the tick loop (a paused server runs no ticks): while the time scale is not 1 the state goes out once a real second, so clients can tell a paused
    /// or slowed server from a dead one (their copy of the state expires after 3.5 real seconds and they return to normal time).
    /// </summary>
    void DevKeepAlive()
    {
        if (DevToolsOn) ExtrasDevPoll();   // EXTRAS-HOOK: a map-file pick checked off the tick is finished here (also while paused)
        if (_devTimeScale == 0 || !DevToolsOn) return;
        var real = _options.DevTools?.Clock?.Real.Now ?? _clock.Now;
        if (real < _nextDevKeep) return;
        _nextDevKeep = real + TimeSpan.FromSeconds(1);
        SendDevStates();
    }

    /// <summary>
    /// Sends the state to every player, bot and (spectator-devtools-1214) spectator on a loopback address (a bot takes the bot values and the time scale from it; a spectator's panel shows it); protocol 95:
    /// each its own, since god mode is per player.
    /// </summary>
    void SendDevStates()
    {
        _devDirty = false;
        _nextDevState = _clock.Now + TimeSpan.FromSeconds(1);
        _lastDevFlags = World.DevFlags;
        byte[]? shared = null;   // the packet of everyone not in god mode (most of them): built once
        foreach (var (connection, peer) in _peers)
        {
            if (!DevToolsGate.FromLoopback(_transport.EndPointOf(connection))) continue;
            byte[] packet = !peer.Spectator && World.IsDevGod(peer.PlayerId) ? Protocol.Write(DevStateNow(peer.PlayerId)) : shared ??= Protocol.Write(DevStateNow());
            _transport.Send(connection, packet);
        }
    }
}

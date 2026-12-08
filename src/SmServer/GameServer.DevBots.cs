using SmContent;
using SmNet;
using SmSim;

namespace SmServer;

/// <summary>
/// Protocol 97 (devtools-bot-controls; the owner 2026-12-07: "there should always be an option to select the exact number to add or remove to each team ... we should also be able to kick all bots,
/// kick all bots from a specific team, or kick a specific bot"; ours, developer tools only). The panel's bot controls on the server:
/// <list type="bullet">
/// <item>ADD n (<see cref="AddToolBots"/>): n bots on a side within the side's and the match's room; at most <see cref="MaxStartingToolBots"/> are starting at once and the rest wait in a queue
/// (<see cref="_toolBotQueue"/>) that starts one as each joins ("Queue, start 3 at a time").</item>
/// <item>REMOVE n (<see cref="RemoveBots"/>): n bots of a side, of any origin: queued starts first, then the tools' own bots (newest first), then any other bot.</item>
/// <item>KICK (<see cref="KickBots"/>, <see cref="KickBot"/>): every bot of the match, whatever started it ("there should never be a situation where a bot was added elsewhere and now cannot be
/// touched"). A bot the tools started is stopped by its process handle; any other bot client is sent <see cref="RejectReason.Kicked"/> and quits instead of reconnecting.</item>
/// <item>A map, mode or custom-map pick carries the bot counts to the next match (<see cref="DevBotRestoreNow"/>, <see cref="RotationSupervisor"/>), which starts the tools' share again through the
/// queue ("Yes, same counts again"); bots that rejoin by themselves count toward the side's total. Round 2 (lead, 2026-12-07): so does every other change of map of a supervised server, a
/// <c>--maps</c> rotation's next map and SKIP without a pick included (<see cref="DevBotsForNextMatch"/>); a restart or a same-map skip keeps the bots in this process.</item>
/// <item>A kicked client's nonce is refused for the rest of this server process (<see cref="_kickedNonces"/>, <see cref="KickedNonce"/>).</item>
/// </list>
/// A bot is a player whose Hello carried <see cref="Hello.BotFlag"/> (<see cref="IsBotPeer"/>): every launcher (the tools, bots.cmd, the Host panel, another PC's <c>--bot</c>) sets it, a human's client
/// never does, and a spectator never counts. Musou Mode and Warfront refuse every one of these controls, as they refused adding bots before.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>One bot start waiting for a free starting slot. <see cref="Restore"/>: brought back after a pick (started only while the side holds fewer bots than <see cref="_restoreTarget"/>).</summary>
    readonly record struct QueuedBotStart(Team Team, bool Restore);

    readonly List<QueuedBotStart> _toolBotQueue = new();
    /// <summary>After a pick: the bots each side had, which the restored starts never exceed (a bots.cmd bot that rejoined by itself takes its place).</summary>
    readonly Dictionary<Team, int> _restoreTarget = new();
    bool _restoreApplied;
    IReadOnlyList<DevBotEntry> _devBotList = [];
    /// <summary>Round 2: the bot counts last seen before the match's map change was due (every tenth tick), which a change of map without a pick hands to the next match.</summary>
    DevBotRestore _lastBotSnapshot = new(0, 0, 0, 0);
    /// <summary>Round 2: the Hello nonces of the clients the tools kicked; refused (<see cref="RejectReason.Kicked"/>) for the rest of this server process (the map's matches, restarts included).</summary>
    readonly HashSet<uint> _kickedNonces = new();
    string _devBotSignature = "";

    /// <summary>The bot starts still queued (test seam and the state).</summary>
    public int QueuedToolBots => _toolBotQueue.Count;

    int QueuedOn(Team team) => _toolBotQueue.Count(q => q.Team == team);

    /// <summary>A bot of the match: its Hello said so (<see cref="Hello.BotFlag"/>) and it plays (never a spectator). A human is never one.</summary>
    static bool IsBotPeer(Peer p) => p.Bot && !p.Spectator;

    Team TeamOf(Peer p) => World.Players.TryGetValue(p.PlayerId, out var s) ? s.Team : Team.None;

    static string SideName(Team team) => team == Team.Chaos ? "chaos" : "loyalists";
    static string SideTitle(Team team) => team == Team.Chaos ? "Chaos" : "Loyalist";

    /// <summary>The tool bot whose player is on <paramref name="connection"/>, else null.</summary>
    ToolBot? ToolBotOn(int connection) => _toolBots.FirstOrDefault(b => b.Connection == connection);

    /// <summary>The side a tool bot counts on: its player's side once it joined (the balance may have moved it), else the side it was started for.</summary>
    Team SideOf(ToolBot bot) => bot.Connection is { } c && _peers.TryGetValue(c, out var p) && TeamOf(p) is var t && t != Team.None ? t : bot.Team;

    /// <summary>Bots of a side now: joined bots plus the tools' bots still starting (queued starts not included).</summary>
    int BotsOn(Team team) => _peers.Values.Count(p => IsBotPeer(p) && TeamOf(p) == team) + _toolBots.Count(b => b.Connection is null && b.Team == team);

    int StartingToolBots => _toolBots.Count(b => b.Connection is null);

    /// <summary>
    /// How many more bots fit on <paramref name="team"/> now, counting the players, the bots still starting and the queued starts (<paramref name="ignoreQueued"/> of them not, for the start being
    /// taken off the queue), and why it is no more (the match's cap or the side's).
    /// </summary>
    (int Room, bool SideLimited, int Limit) BotRoom(Team team, int ignoreQueued = 0)
    {
        int starting = StartingToolBots, queued = _toolBotQueue.Count - ignoreQueued;
        int queuedSide = QueuedOn(team) - ignoreQueued;
        int total = _peers.Values.Count(p => !p.Spectator) + starting + queued;
        int onSide = _peers.Values.Count(p => !p.Spectator && TeamOf(p) == team) + _toolBots.Count(b => b.Connection is null && b.Team == team) + queuedSide;
        int matchRoom = PlayerCap - total;
        int sideRoom = World.Rules is { } rules ? rules.MaxPerSide - onSide : int.MaxValue;
        return sideRoom < matchRoom ? (Math.Max(0, sideRoom), true, World.Rules?.MaxPerSide ?? 0) : (Math.Max(0, matchRoom), false, PlayerCap);
    }

    /// <summary>Musou Mode and Warfront keep refusing the bot controls (A7); answered when refused.</summary>
    bool BotControlsRefused(string what)
    {
        if (!World.Config.Extras.HasFlag(ContentExtras.Musou)) return false;
        Log?.Invoke($"dev tools: {what} refused: not in Musou Mode or Warfront");
        Answer(DevNote.NotInThisMode, "The bot controls are Classic PvP only; Musou Mode and Warfront keep their own.");
        return true;
    }

    /// <summary>ADD n: queues <paramref name="count"/> bot starts on <paramref name="team"/> (as many as fit) and starts up to <see cref="MaxStartingToolBots"/> at once.</summary>
    void AddToolBots(Peer peer, Team team, int count)
    {
        string side = SideName(team);
        if (BotControlsRefused($"add {count} bot(s) ({side})")) return;
        if (_options.DevTools?.Launcher is null) { Log?.Invoke($"dev tools: add bot ({side}) refused: no Godot executable was found for the bots (--dev-bot-exe)"); Answer(DevNote.LauncherMissing); return; }
        if (PickedMap is not null || RotationDue) { Answer(DevNote.Applied, "A map or mode change is on its way; the bots come back with the next match."); return; }
        BindToolBots();   // bind first: a bot that joined just before the join timeout is kept
        PruneToolBots();
        var (room, sideLimited, limit) = BotRoom(team);
        int take = Math.Min(count, room);
        string why = sideLimited ? $"the {SideTitle(team)} side holds {limit}" : $"the match holds {limit} players";
        if (take == 0)
        {
            Log?.Invoke($"dev tools: add {count} bot(s) ({side}) refused: {why}");
            Answer(sideLimited ? DevNote.SideFull : DevNote.ServerFull, $"No {SideTitle(team)} bot added: {why}.");
            return;
        }
        for (int i = 0; i < take; i++) _toolBotQueue.Add(new QueuedBotStart(team, Restore: false));
        Log?.Invoke($"dev tools: add {count} bot(s) ({side}): {take} queued{(take < count ? $" ({why})" : "")} (player {peer.PlayerId} asked)");
        if (!PumpToolBotQueue()) return;   // a launch failed: answered
        int queued = QueuedOn(team);
        string text = take == 1 ? $"Adding 1 {SideTitle(team)} bot" : $"Adding {take} {SideTitle(team)} bots";
        if (take < count) text = $"Adding {take} of {count} {SideTitle(team)} bots ({why})";
        Answer(DevNote.BotStarting, text + (queued > 0 ? $"; {queued} queued, starting {MaxStartingToolBots} at a time." : "; they join in a few seconds."));
    }

    /// <summary>
    /// Starts queued bots while fewer than <see cref="MaxStartingToolBots"/> are starting. A start that no longer fits (players joined meanwhile) or, brought back after a pick, would take its side past the
    /// side's old total is dropped. False when a launch failed (the whole queue is dropped and the panel told).
    /// </summary>
    bool PumpToolBotQueue()
    {
        while (_toolBotQueue.Count > 0 && StartingToolBots < MaxStartingToolBots && !RotationDue)   // round 2: no process is started for a match whose map change is due (the queued starts go to the next match)
        {
            var next = _toolBotQueue[0];
            string side = SideName(next.Team);
            if (next.Restore && BotsOn(next.Team) >= _restoreTarget.GetValueOrDefault(next.Team))
            {
                _toolBotQueue.RemoveAt(0); _devDirty = true;
                Log?.Invoke($"dev tools: brought-back bot start ({side}) dropped: the side already holds its {_restoreTarget.GetValueOrDefault(next.Team)} bot(s) (bots that rejoined by themselves count)");
                continue;
            }
            if (BotRoom(next.Team, ignoreQueued: 1).Room <= 0)
            {
                _toolBotQueue.RemoveAt(0); _devDirty = true;
                Log?.Invoke($"dev tools: queued bot start ({side}) dropped: no room on that side or in the match any more");
                continue;
            }
            if (_options.DevTools?.Launcher is not { } launcher) { _toolBotQueue.Clear(); return false; }
            string botSide = next.Team == Team.Chaos ? HostBots.Chaos : HostBots.Marines;
            int index = _toolBotsStarted.GetValueOrDefault(next.Team);
            var slot = new BotSlot(botSide, HostBots.ClassFor(botSide, index));
            uint token = (uint)System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, int.MaxValue);
            var process = launcher.Start(slot, token, out string error);
            _toolBotQueue.RemoveAt(0); _devDirty = true;
            if (process is null)
            {
                int dropped = _toolBotQueue.Count;
                _toolBotQueue.Clear();
                Log?.Invoke($"dev tools: add bot ({side}) failed: {error}{(dropped > 0 ? $"; {dropped} queued start(s) dropped" : "")}");
                Answer(DevNote.LaunchFailed, $"The bot could not be started ({error}){(dropped > 0 ? $"; {dropped} queued start(s) dropped" : "")}.");
                return false;
            }
            _toolBotsStarted[next.Team] = index + 1;
            _toolBots.Add(new ToolBot(process, next.Team, token, _clock.Now));
            Log?.Invoke($"dev tools: add bot ({side}, class '{slot.Class}') started, pid {process.Id}{(next.Restore ? " (brought back after the pick)" : "")}; {StartingToolBots} starting, {_toolBotQueue.Count} queued");
        }
        return true;
    }

    /// <summary>REMOVE n: queued starts of the side first (newest first), then the tools' bots (newest first), then any other bot of the side (the newest player first).</summary>
    void RemoveBots(Peer peer, Team team, int count)
    {
        string side = SideName(team);
        if (BotControlsRefused($"remove {count} bot(s) ({side})")) return;
        BindToolBots();
        PruneToolBots();
        int queued = 0, own = 0, other = 0;
        var removedPlayers = new List<int>();
        while (queued + own + other < count)
        {
            int q = _toolBotQueue.FindLastIndex(x => x.Team == team);
            if (q >= 0) { _toolBotQueue.RemoveAt(q); queued++; continue; }
            var bot = _toolBots.LastOrDefault(b => SideOf(b) == team);
            if (bot is not null) { if (StopToolBot(bot, "dev tools: bot removed") is { } id) removedPlayers.Add(id); own++; continue; }
            var others = _peers.Where(kv => IsBotPeer(kv.Value) && TeamOf(kv.Value) == team).OrderByDescending(kv => kv.Value.PlayerId).ToList();
            if (others.Count == 0) break;
            removedPlayers.Add(others[0].Value.PlayerId);
            KickPeer(others[0].Key, others[0].Value, "dev tools: bot removed");
            other++;
        }
        _devDirty = true;
        int removed = queued + own + other;
        BotsLeftForNextMatch(team, queued + own, removed);
        Log?.Invoke($"dev tools: remove {count} bot(s) ({side}): {removed} removed ({queued} queued start(s), {own} started by the tools, {other} other){(removedPlayers.Count > 0 ? $", players {string.Join(", ", removedPlayers)}" : "")} (player {peer.PlayerId} asked)");
        if (removed == 0) { Answer(DevNote.NoBotToRemove, $"No {SideTitle(team)} bot to remove."); return; }
        string parts = string.Join(", ", new[] { queued > 0 ? $"{queued} queued" : null, own > 0 ? $"{own} added here" : null, other > 0 ? $"{other} from elsewhere" : null }.Where(x => x is not null));
        Answer(DevNote.BotRemoved, removed < count
            ? $"Removed {removed} of {count} {SideTitle(team)} bots ({parts}): no more on that side."
            : $"Removed {removed} {SideTitle(team)} bot{(removed == 1 ? "" : "s")} ({parts}).");
    }

    /// <summary>KICK ALL / KICK ALL LOYALIST / KICK ALL CHAOS: drops that side's queued starts and kicks every bot of it, whatever started it.</summary>
    void KickBots(Peer peer, byte which)
    {
        string what = which == DevSides.Both ? "all bots" : $"all {SideName(which == DevSides.Chaos ? Team.Chaos : Team.SpaceMarines)} bots";
        if (BotControlsRefused($"kick {what}")) return;
        BindToolBots();
        PruneToolBots();
        bool Covers(Team team) => which == DevSides.Both || team == (which == DevSides.Chaos ? Team.Chaos : Team.SpaceMarines);
        var ownGone = new Dictionary<Team, int>(); var allGone = new Dictionary<Team, int>();
        void Gone(Team t, bool own) { if (own) ownGone[t] = ownGone.GetValueOrDefault(t) + 1; allGone[t] = allGone.GetValueOrDefault(t) + 1; }
        foreach (var q in _toolBotQueue.Where(q => Covers(q.Team))) Gone(q.Team, true);
        int queued = _toolBotQueue.RemoveAll(q => Covers(q.Team));
        foreach (var team in new[] { Team.SpaceMarines, Team.Chaos }) if (Covers(team)) _restoreTarget.Remove(team);
        int kicked = 0;
        foreach (var bot in _toolBots.Where(b => Covers(SideOf(b)) || (which == DevSides.Both)).ToList()) { Gone(SideOf(bot), true); StopToolBot(bot, "dev tools: bot kicked"); kicked++; }
        foreach (var (connection, p) in _peers.Where(kv => IsBotPeer(kv.Value) && (which == DevSides.Both || Covers(TeamOf(kv.Value)))).ToList()) { Gone(TeamOf(p), false); KickPeer(connection, p, "dev tools: bot kicked"); kicked++; }
        foreach (var team in new[] { Team.SpaceMarines, Team.Chaos }) BotsLeftForNextMatch(team, ownGone.GetValueOrDefault(team), allGone.GetValueOrDefault(team));
        _devDirty = true;
        Log?.Invoke($"dev tools: kick {what}: {kicked} kicked, {queued} queued start(s) dropped (player {peer.PlayerId} asked)");
        Answer(DevNote.Applied, kicked + queued == 0 ? "No bot to kick." : $"Kicked {kicked} bot{(kicked == 1 ? "" : "s")}{(queued > 0 ? $" and dropped {queued} queued start{(queued == 1 ? "" : "s")}" : "")}.");
    }

    /// <summary>KICK one bot by its player id; a human (or a spectator, or nobody) is refused.</summary>
    void KickBot(Peer peer, int playerId)
    {
        if (BotControlsRefused($"kick player {playerId}")) return;
        BindToolBots();
        var target = _peers.FirstOrDefault(kv => kv.Value.PlayerId == playerId);
        if (target.Value is null || !IsBotPeer(target.Value))
        {
            Log?.Invoke($"dev tools: kick player {playerId} refused: {(target.Value is null ? "no such player" : "not a bot")} (player {peer.PlayerId} asked)");
            Answer(DevNote.BadValue, target.Value is null ? "That bot is no longer in the match." : "Only bots can be kicked.");
            return;
        }
        string name = target.Value.Name is { Length: > 0 } n ? n : $"player {playerId}";
        Team kickedTeam = TeamOf(target.Value);
        bool wasOwn = ToolBotOn(target.Key) is not null;
        if (ToolBotOn(target.Key) is { } own) StopToolBot(own, "dev tools: bot kicked");
        else KickPeer(target.Key, target.Value, "dev tools: bot kicked");
        BotsLeftForNextMatch(kickedTeam, wasOwn ? 1 : 0, 1);
        _devDirty = true;
        Log?.Invoke($"dev tools: kick {name} (player {playerId}) (player {peer.PlayerId} asked)");
        Answer(DevNote.Applied, $"Kicked {name}.");
    }

    /// <summary>
    /// Review polish (lead 49): a REMOVE or KICK also lowers the line-up the next match brings back once it is already fixed: a pick's counts (<see cref="SetPick"/>) and, while a map change
    /// without a pick is due, the frozen snapshot. Before that, the snapshot is refreshed after every bot control (<c>GameServer.DevTools.cs</c>), so a SKIP right after a control carries the new counts.
    /// <paramref name="own"/>: the tools' share that went (started here or queued); <paramref name="all"/>: every bot of the side that went, the tools' included.
    /// </summary>
    void BotsLeftForNextMatch(Team team, int own, int all)
    {
        if (all <= 0 || team is not (Team.SpaceMarines or Team.Chaos)) return;
        DevBotRestore Less(DevBotRestore b)
        {
            bool loyal = team == Team.SpaceMarines;
            int total = Math.Max(0, (loyal ? b.Loyalists : b.Chaos) - all), mine = Math.Max(0, (loyal ? b.OwnLoyalists : b.OwnChaos) - own);
            total = Math.Max(total, mine);
            return loyal ? b with { Loyalists = total, OwnLoyalists = mine } : b with { Chaos = total, OwnChaos = mine };
        }
        if (_picked is { Bots: { } carried } pick) _picked = pick with { Bots = Less(carried) is { IsEmpty: false } left ? left : null };
        if (RotationDue) _lastBotSnapshot = Less(_lastBotSnapshot);
    }

    /// <summary>Stops a tool bot by its process handle and removes its player (told it was kicked first); the removed player's id, else null (it had not joined).</summary>
    int? StopToolBot(ToolBot bot, string reason)
    {
        _toolBots.Remove(bot);
        int pid = bot.Process.Id;
        int? removed = null;
        if (bot.Connection is { } connection && _peers.TryGetValue(connection, out var botPeer)) { removed = botPeer.PlayerId; KickPeer(connection, botPeer, reason); }
        StopOffTick(bot.Process);
        Log?.Invoke($"dev tools: stopped bot pid {pid}{(removed is { } id ? $", player {id}" : " (it had not joined yet)")}");
        return removed;
    }

    /// <summary>The bounded waits for stopped tool bots to end, running off the tick thread (<see cref="StopOffTick"/>); locked on itself (the server's exit reads it from another thread).</summary>
    readonly List<Task> _toolBotStops = new();

    /// <summary>The whole wait for every stopped tool bot to end at the server's exit (<see cref="StopToolBots"/>): one bound for all of them, not one per bot.</summary>
    public static readonly TimeSpan ToolBotStopWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// flaky-tests-1208 (lead 50 brief item 4): stops a tool bot's process without holding the tick. The kill is sent at once (<see cref="IDevBotProcess.BeginStop"/>); the wait for the process to
    /// end (up to 3 s each) and the closing of its log run off the tick, so KICK ALL or REMOVE n of many bots no longer holds the server tick for n x 3 s.
    /// Lead 51 (2026-12-08): each wait runs on a thread of its own (LongRunning), not a pool thread: it blocks for up to 3 s, and on a starved pool a queued wait had not even started 30 s
    /// later (the full test run), so the exit's one bound ran out before the waits began. A dedicated thread starts at once and leaves the pool to the game.
    /// </summary>
    void StopOffTick(IDevBotProcess process)
    {
        process.BeginStop();
        var stop = Task.Factory.StartNew(process.Stop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        lock (_toolBotStops) { _toolBotStops.RemoveAll(t => t.IsCompleted); _toolBotStops.Add(stop); }
    }

    /// <summary>Waits up to <paramref name="bound"/> in all for the stopped tool bots' processes to end (exit and tests); true when every wait has finished.</summary>
    internal bool WaitForToolBotStops(TimeSpan bound)
    {
        Task[] pending;
        lock (_toolBotStops) pending = _toolBotStops.ToArray();
        try { return Task.WaitAll(pending, bound); }
        catch (AggregateException) { return true; }   // a stop that threw has ended too (the real one catches its own failures)
    }

    /// <summary>Kicked by the dev tools (protocol 97): <see cref="RejectReason.Kicked"/> to the client (a few copies: the transport may lose one), then the player leaves the match at once.</summary>
    void KickPeer(int connection, Peer peer, string reason)
    {
        _kickedNonces.Add(peer.Nonce);   // round 2: the same client is refused if it asks again in this process
        var packet = Protocol.Write(new Reject(RejectReason.Kicked, "kicked by the developer tools", peer.Nonce));
        for (int i = 0; i < 3; i++) _transport.Send(connection, packet);
        RemovePeer(connection, peer, reason: reason);
    }

    /// <summary>
    /// The bot counts a pick carries to the next match (protocol 97): per side every bot (joined, starting and queued, any origin) and the tools' share of them (started or queued here), whose
    /// processes end with this server child.
    /// </summary>
    internal DevBotRestore DevBotRestoreNow()
    {
        if (!DevToolsOn || World.Config.Extras.HasFlag(ContentExtras.Musou)) return new(0, 0, 0, 0);
        BindToolBots();
        int Own(Team t) => _toolBots.Count(b => SideOf(b) == t) + QueuedOn(t);
        int All(Team t) => _peers.Count(kv => IsBotPeer(kv.Value) && TeamOf(kv.Value) == t && ToolBotOn(kv.Key) is null) + Own(t);
        int ol = Math.Min(Own(Team.SpaceMarines), DevBotRestore.Max), oc = Math.Min(Own(Team.Chaos), DevBotRestore.Max);
        return new(Math.Clamp(All(Team.SpaceMarines), ol, DevBotRestore.Max), Math.Clamp(All(Team.Chaos), oc, DevBotRestore.Max), ol, oc);
    }

    /// <summary>Round 2: whether a Hello with this nonce comes from a client the tools kicked in this process (OnHello refuses it with <see cref="RejectReason.Kicked"/>).</summary>
    internal bool KickedNonce(uint nonce) => _kickedNonces.Contains(nonce);

    /// <summary>
    /// Round 2 (lead, 2026-12-07: the line-up survives every change of map of a supervised dev-tools server): the bot counts a change of map without a pick (a <c>--maps</c> rotation's next map, SKIP)
    /// hands to the next match: once the change is due, the counts last seen before it (the clients are leaving by then), else the counts now. Null: none (no bots, no tools, Musou Mode or Warfront).
    /// </summary>
    internal DevBotRestore? DevBotsForNextMatch()
    {
        var bots = RotationDue ? _lastBotSnapshot : DevBotRestoreNow();
        return bots.IsEmpty ? null : bots;
    }

    /// <summary>Every tenth tick: the bots brought back after a change of map (once), the queue, the snapshot for the next change of map, and the bot list the panels show.</summary>
    void DevBotsTick()
    {
        if (!_restoreApplied)
        {
            _restoreApplied = true;
            if (_options.DevTools?.RestoreBots is { IsEmpty: false } r)
            {
                if (World.Config.Extras.HasFlag(ContentExtras.Musou)) Log?.Invoke("dev tools: bots of the match before not brought back: Musou Mode and Warfront have no bot controls");
                else if (_options.DevTools.Launcher is null) Log?.Invoke($"dev tools: {r.OwnLoyalists + r.OwnChaos} bot(s) of the match before not brought back: no Godot executable was found for the bots");
                else
                {
                    _restoreTarget[Team.SpaceMarines] = r.Loyalists; _restoreTarget[Team.Chaos] = r.Chaos;
                    for (int i = 0; i < Math.Max(r.OwnLoyalists, r.OwnChaos); i++)   // interleaved, so both sides fill at once
                    {
                        if (i < r.OwnLoyalists) _toolBotQueue.Add(new QueuedBotStart(Team.SpaceMarines, Restore: true));
                        if (i < r.OwnChaos) _toolBotQueue.Add(new QueuedBotStart(Team.Chaos, Restore: true));
                    }
                    Log?.Invoke($"dev tools: bringing back the bots of the match before: {r.Loyalists} loyalist and {r.Chaos} chaos ({r.OwnLoyalists} and {r.OwnChaos} started here, the rest rejoin by themselves)");
                    _devDirty = true;
                }
            }
        }
        if (_toolBotQueue.Count > 0) PumpToolBotQueue();
        if (!RotationDue) _lastBotSnapshot = DevBotRestoreNow();   // round 2: frozen once the map change is due (its clients leave for the next map)
        RefreshDevBotList();
    }

    /// <summary>The bot list and queue counts the panels show (every tenth tick, and at once after a bot control so a kicked bot leaves the list in the same answer).</summary>
    void RefreshDevBotList()
    {
        var list = new List<DevBotEntry>();
        foreach (var (connection, p) in _peers.OrderBy(kv => kv.Value.PlayerId))
            if (IsBotPeer(p) && TeamOf(p) is var t && (t is Team.SpaceMarines or Team.Chaos) && list.Count < Protocol.MaxPlayers)
                list.Add(new DevBotEntry(p.PlayerId, t, ToolBotOn(connection) is not null));
        string signature = string.Join(";", list.Select(b => $"{b.PlayerId}:{(int)b.Team}:{(b.Added ? 1 : 0)}")) + $"|{QueuedOn(Team.SpaceMarines)}:{QueuedOn(Team.Chaos)}";
        if (signature != _devBotSignature) { _devBotSignature = signature; _devBotList = list; _devDirty = true; }
    }
}

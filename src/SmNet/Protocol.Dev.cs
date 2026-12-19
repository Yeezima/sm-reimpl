using SmSim;

namespace SmNet;

/// <summary>What a developer-tools request asks for (protocol 80).</summary>
public enum DevCommandKind : byte
{
    /// <summary>Sets one <see cref="DevToolsFlags"/> bit (the argument) on or off (the value).</summary>
    SetFlag = 1,
    /// <summary>
    /// Starts test bots (headless client processes of the server's machine) on a side: argument 0 the Loyalists (Space Marines), 1 Chaos. Protocol 97 (devtools-bot-controls): the extra is how many,
    /// 1 to <see cref="DevBots.MaxCount"/> (0 reads as 1); the server starts at most <c>GameServer.MaxStartingToolBots</c> at once and queues the rest.
    /// </summary>
    AddBot = 2,
    /// <summary>
    /// Removes bots from a side: argument 0 the Loyalists, 1 Chaos. Protocol 97: the extra is how many (1 to <see cref="DevBots.MaxCount"/>; 0 reads as 1), of any origin: queued starts first, then
    /// the bots the tools started (newest first), then any other bot of that side (bots.cmd, the Host panel, another launcher).
    /// </summary>
    RemoveBot = 3,
    /// <summary>Ends the current match now (the normal end screen, then the next match or map).</summary>
    EndMatch = 4,
    /// <summary>Restarts the match on the same map with fresh scores.</summary>
    RestartMatch = 5,
    /// <summary>Ends the match and hurries the end screen to the next match (the next map on a rotating server).</summary>
    SkipMatch = 6,
    /// <summary>Teleports the requester: argument <see cref="DevTeleportKind"/>, extra the side, point index or player id.</summary>
    Teleport = 7,
    /// <summary>Kills the requester (the Deploy's suicide).</summary>
    KillMe = 8,
    /// <summary>Kills every bot: argument 0 the Loyalists', 1 Chaos', 2 both sides'.</summary>
    KillBots = 9,
    /// <summary>Sets the time scale: argument an index into <see cref="DevTools.TimeScales"/>.</summary>
    SetTimeScale = 10,
    /// <summary>Sets every bot's accuracy: extra permille 0 to 1000, <see cref="Protocol.DevNoValue"/> back to each bot's own.</summary>
    SetBotAccuracy = 11,
    /// <summary>Sets the damage every bot deals: extra permille 0 to 1000 (1000 is normal).</summary>
    SetBotDamage = 12,
    /// <summary>Sets the distance in metres a bot opens fire from: extra 5 to 1000, 0 back to each weapon's own range.</summary>
    SetBotRange = 13,
    /// <summary>Asks the server to send the cancel table again (cancel-editor: the client's table hash differs from the server's).</summary>
    CancelSync = 14,
    /// <summary>Protocol 86: ends the current match at once and starts a new one on another map; argument an index into <c>DevMapPicks.For</c> (the maps of the server's mode, as the panel lists them). The server only changes map when it runs under its supervisor (a developer-tools server on loopback does); clients rejoin as they do after a rotation.</summary>
    PickMap = 15,
    /// <summary>Protocol 95 (devtools-god-custommap, owner 2026-11-28): god mode for the requester alone on (the value) or off; nobody else's protection changes (<see cref="DevToolsFlags.Invincible"/> stays everyone's).</summary>
    SetGod = 16,
    /// <summary>
    /// Protocol 95: ends the match and starts a new one on a saved Mapmaker map (added content; only a server whose <see cref="DevState.CanPickFiles"/> is set obeys it). The argument is the index into the
    /// map files the panel listed (the Mapmaker maps folder of this PC, by file name), the extra a 16-bit check of that file's name, so a folder that changed between the panel's listing and the server's
    /// is refused rather than another file played.
    /// </summary>
    PickMapFile = 17,
    /// <summary>
    /// Protocol 96 (devtools-mode-pick; the owner 2026-12-01): ends the current match at once and starts a new one in another Classic PvP mode; argument the <see cref="GameMode"/> (0 Annihilation, 1 Seize Ground).
    /// The current map is kept when it offers that mode, else the first map of that mode's <c>DevMapPicks.For</c> list is played. The picked mode becomes the server's mode (its supervisor's home mode) until the
    /// next mode pick or a restart of the server, so later map picks and rotations stay in it. The mode being played is only restarted (fresh scores). Like <see cref="PickMap"/>: Classic PvP only, and only under the supervisor.
    /// </summary>
    PickMode = 18,
    /// <summary>
    /// Protocol 97 (devtools-bot-controls; the owner 2026-12-07): kicks every bot of a side, whatever started it: argument 0 the Loyalists, 1 Chaos, 2 both. Queued starts of that side are dropped, a
    /// bot the tools started is stopped by its process handle, any other bot client is told it was kicked (<see cref="RejectReason.Kicked"/>) and quits instead of reconnecting.
    /// </summary>
    KickBots = 19,
    /// <summary>Protocol 97: kicks one bot, as <see cref="KickBots"/> does; the extra is its player id (one of <see cref="DevState.Bots"/>). A human is never kicked this way.</summary>
    KickBot = 20,
    /// <summary>tuning-panel (protocol 101): asks the server to send the live tuning set again (the client's set hash differs from the server's beacon). A bot may ask too (it plays by the set); a spectator is sent none.</summary>
    TuneSync = 21,
}

/// <summary>The server's answer to the last request, shown under the panel (protocol 80).</summary>
public enum DevNote : byte
{
    None = 0, Applied = 1, BotStarting = 2, BotRemoved = 3, NoBotToRemove = 4, SideFull = 5, ServerFull = 6, LauncherMissing = 7, LaunchFailed = 8, NotInThisMode = 9, TooManyStarting = 10, TooFast = 11,
    NotPlaying = 12, TeleportBlocked = 13, BadValue = 14,
    /// <summary>Protocol 86: this server cannot change its map (it does not run under its supervisor, or it has no map list).</summary>
    NoMapChange = 15,
    /// <summary>Protocol 95: the picked map file is being read and checked; the answer follows.</summary>
    MapLoading = 16,
    /// <summary>Protocol 95: the picked map could not be loaded; the match goes on, and <see cref="DevState.Text"/> says why.</summary>
    MapRefused = 17,
    /// <summary>Protocol 95: the pick is under way, in Annihilation, because the map cannot run the server's mode (<see cref="DevState.Text"/> says why).</summary>
    MapModeFallback = 18,
}

/// <summary>Side arguments of <see cref="DevCommandKind.AddBot"/>, <see cref="DevCommandKind.RemoveBot"/> and <see cref="DevCommandKind.KickBots"/> (which also takes <see cref="Both"/>).</summary>
public static class DevSides
{
    public const byte Loyalists = 0, Chaos = 1, Both = 2;
}

/// <summary>
/// spectator-devtools-1214 (owner 2026-12-14; ours): which developer-tools requests a spectator (protocol 46, no body in the world) may make on a <c>--dev-tools</c> server. The tools that need no
/// body (bots, the match buttons, map and mode picks, the toggles that act on everyone, the time scale, the bots' difficulty, a NEW MATCH, the weather) are a spectator's too; the ones that act on
/// the requester's own body (<see cref="DevCommandKind.SetGod"/>, <see cref="DevCommandKind.KillMe"/>, <see cref="DevCommandKind.Teleport"/>) are not, and neither is the cancel editor's
/// <see cref="DevCommandKind.CancelSync"/> (a spectator predicts nothing and is sent no table). The loopback gate and "a bot never commands the tools" are unchanged. The client's panel and
/// <c>GameClient.SendDevCommand</c> follow the same list; the server checks it again (<c>GameServer.DevRequestAllowed</c>).
/// </summary>
public static class DevSpectatorRules
{
    /// <summary>True for a request a spectator may make (an allow-list: a kind added later stays a player's until it is listed here).</summary>
    public static bool SpectatorMay(DevCommandKind kind) => kind is DevCommandKind.SetFlag or DevCommandKind.AddBot or DevCommandKind.RemoveBot or DevCommandKind.EndMatch
        or DevCommandKind.RestartMatch or DevCommandKind.SkipMatch or DevCommandKind.KillBots or DevCommandKind.SetTimeScale or DevCommandKind.SetBotAccuracy or DevCommandKind.SetBotDamage
        or DevCommandKind.SetBotRange or DevCommandKind.PickMap or DevCommandKind.PickMapFile or DevCommandKind.PickMode or DevCommandKind.KickBots or DevCommandKind.KickBot
        or DevCommandKind.TuneSync;   // tuning-panel M2 (review N3): a spectator asks for the tuning set it shows (read-only; the server never takes its edits)

    /// <summary>True for a request that acts on the requester's own body (god mode, kill me, teleport): never a spectator's.</summary>
    public static bool OwnBody(DevCommandKind kind) => kind is DevCommandKind.SetGod or DevCommandKind.KillMe or DevCommandKind.Teleport;
}

/// <summary>Protocol 97 (devtools-bot-controls): the panel's bot counts.</summary>
public static class DevBots
{
    /// <summary>The most bots one ADD or REMOVE asks for (the panel's number box: 1 to 8, a whole side).</summary>
    public const int MaxCount = 8;

    /// <summary>The count a request's extra carries: 0 (an older panel's single press) is 1, anything above <see cref="MaxCount"/> is <see cref="MaxCount"/>.</summary>
    public static int Count(int extra) => Math.Clamp(extra, 1, MaxCount);
}

/// <summary>
/// Protocol 97 (devtools-bot-controls): one bot in the match, as <see cref="DevState.Bots"/> lists it: its player id, its side (<see cref="Team.SpaceMarines"/> or <see cref="Team.Chaos"/>) and whether
/// these tools started it (<paramref name="Added"/>). A bot is a player whose Hello carried <see cref="Hello.BotFlag"/>; humans and spectators are never listed. Name and class come from the scoreboard.
/// </summary>
public readonly record struct DevBotEntry(int PlayerId, Team Team, bool Added);

/// <summary>
/// Client to server (protocol 80; ours): a developer-tools request from the panel. The server obeys it only when it was started with <c>--dev-tools</c>, listens on loopback alone and the
/// request comes from a loopback address (<c>GameServer.DevTools.cs</c>); otherwise it ignores it (and says so once in its log). Session u32, kind u8, argument u8, value u8, extra u16. 10 bytes.
/// </summary>
public sealed record DevCommand(uint Session, DevCommandKind Kind, byte Argument, bool Value, int Extra = 0) : Message;

/// <summary>
/// Server to client (protocol 80; ours): the developer tools' state, sent once a second and whenever it changes, only by a server that has them on and only to a player, bot or (spectator-devtools-1214) spectator on a loopback address (a server without <c>--dev-tools</c> sends nothing). The panel shows exactly this. Flags u8 (<see cref="DevToolsFlags"/>), the bots the tools started per side (u8, u8), the players per side (u8, u8),
/// the answer to the last request (<see cref="DevNote"/>) with a counter that rises with each answer, then the time scale (an index into <see cref="DevTools.TimeScales"/>), the bots' accuracy and damage in permille (accuracy <see cref="Protocol.DevNoValue"/>: each bot's own) and the bots' range in metres (0: each weapon's own). Bots get it too, since they take the bot values and the time scale from it.
/// Protocol 95 (devtools-god-custommap) adds, per recipient: a self byte (bit 0 <see cref="God"/>: the recipient's own god mode; bit 1 <see cref="CanPickFiles"/>: the server takes map-file picks),
/// then two short UTF-8 texts with a u8 length each: <see cref="Text"/> (the answer in words when a plain note cannot say it, at most <see cref="Protocol.MaxDevText"/> bytes) and <see cref="NextMapFile"/>
/// (while a map-file pick is on its way, that file's name without a folder, at most <see cref="Protocol.MaxDevFileName"/> bytes: the clients and bots of this PC load exactly that file when they rejoin).
/// 18 bytes with both texts empty.
/// Protocol 97 (devtools-bot-controls) adds the bot starts still queued per side (u8, u8; <see cref="QueuedLoyalists"/>, <see cref="QueuedChaos"/>) and every bot in the match (<see cref="Bots"/>: u8 count,
/// at most <see cref="Protocol.MaxPlayers"/>, then per bot its player id u16, side u8 (1 Space Marines, 2 Chaos) and flags u8 (bit 0: these tools started it)). 21 bytes with no bot and both texts empty.
/// </summary>
public sealed record DevState(DevToolsFlags Flags, int ToolBotsLoyalists, int ToolBotsChaos, int PlayersLoyalists, int PlayersChaos, DevNote Note, byte NoteSerial,
    int TimeScale = 0, int BotAccuracy = Protocol.DevNoValue, int BotDamage = 1000, int BotRange = 0, bool God = false, bool CanPickFiles = false, string Text = "", string NextMapFile = "",
    int QueuedLoyalists = 0, int QueuedChaos = 0, IReadOnlyList<DevBotEntry>? Bots = null) : Message
{
    /// <summary>Every bot in the match (never null).</summary>
    public IReadOnlyList<DevBotEntry> BotList => Bots ?? [];

    public bool Equals(DevState? other) => other is not null && Flags == other.Flags && ToolBotsLoyalists == other.ToolBotsLoyalists && ToolBotsChaos == other.ToolBotsChaos
        && PlayersLoyalists == other.PlayersLoyalists && PlayersChaos == other.PlayersChaos && Note == other.Note && NoteSerial == other.NoteSerial && TimeScale == other.TimeScale
        && BotAccuracy == other.BotAccuracy && BotDamage == other.BotDamage && BotRange == other.BotRange && God == other.God && CanPickFiles == other.CanPickFiles && Text == other.Text
        && NextMapFile == other.NextMapFile && QueuedLoyalists == other.QueuedLoyalists && QueuedChaos == other.QueuedChaos && BotList.SequenceEqual(other.BotList);

    public override int GetHashCode() => HashCode.Combine(HashCode.Combine(Flags, ToolBotsLoyalists, ToolBotsChaos, PlayersLoyalists, PlayersChaos, Note, NoteSerial),
        HashCode.Combine(TimeScale, BotAccuracy, BotDamage, BotRange, God, CanPickFiles, Text, NextMapFile), QueuedLoyalists, QueuedChaos, BotList.Count);
}

/// <summary>Where a <see cref="DevNewMatch"/>'s map comes from (host rules M2).</summary>
public enum DevMatchMap : byte
{
    /// <summary>The map being played (a Classic map, or added content's map file), when it offers the chosen mode.</summary>
    Current = 0,
    /// <summary>A Classic map by its archive name (<see cref="DevNewMatch.MapName"/>), one of the chosen mode's pickable maps (<c>DevMapPicks.For</c>).</summary>
    Classic = 1,
    /// <summary>A saved Mapmaker map (added content): <see cref="DevNewMatch.FileIndex"/> into the panel's file list and <see cref="DevNewMatch.FileCheck"/>, as <see cref="DevCommandKind.PickMapFile"/>.</summary>
    File = 2,
}

/// <summary>
/// Client to server (host rules M2; decision 2026-12-01-host-rules-match-chooser, the NEW MATCH window's GO; ours, developer tools only): ends the match and starts a new one through the supervisor with
/// the chosen Classic PvP <see cref="Mode"/>, map, host rules (<see cref="RulesBlob"/>, the <see cref="RuleSetCodec"/> bytes) and content profile (<see cref="Content"/>). The mode, rules and profile then
/// stay the server's until changed or until the server restarts. Obeyed through the developer-tools gate only, like <see cref="DevCommand"/>; the answer rides <see cref="DevState"/> (note and text).
/// Session u32, mode u8 (0 Annihilation, 1 Seize Ground), map kind u8 (<see cref="DevMatchMap"/>), then a Classic map's name (u8 length, at most <see cref="Protocol.MaxDevMapName"/> ASCII bytes) or a
/// map file's index u8 and check u16 (nothing for the current map), the content profile u32, the rules (u8 length + blob, 1 to <see cref="RuleSetCodec.MaxBytes"/> bytes). 14 bytes for the current map
/// and the original rules.
/// </summary>
public sealed record DevNewMatch(uint Session, GameMode Mode, DevMatchMap Map, string MapName, byte FileIndex, int FileCheck, ContentExtras Content, byte[] RulesBlob) : Message
{
    public bool Equals(DevNewMatch? other) => other is not null && Session == other.Session && Mode == other.Mode && Map == other.Map && MapName == other.MapName && FileIndex == other.FileIndex
        && FileCheck == other.FileCheck && Content == other.Content && RulesBlob.AsSpan().SequenceEqual(other.RulesBlob);
    public override int GetHashCode() => HashCode.Combine(Session, Mode, Map, MapName, FileIndex, FileCheck, Content, RulesBlob.Length);
}

public static partial class Protocol
{
    /// <summary>Longest Classic map name a <see cref="DevNewMatch"/> carries (the pick file's <c>mp_</c> + 40 characters).</summary>
    public const int MaxDevMapName = 43;

    static void WriteDevNewMatch(Writer w, DevNewMatch m)
    {
        if (m.RulesBlob.Length is < 1 or > RuleSetCodec.MaxBytes) throw new ArgumentException($"A DevNewMatch's rules blob is 1..{RuleSetCodec.MaxBytes} bytes.");
        w.U8((byte)Kind.DevNewMatch); w.U32(m.Session); w.U8((byte)m.Mode); w.U8((byte)m.Map);
        if (m.Map == DevMatchMap.Classic)
        {
            var name = System.Text.Encoding.ASCII.GetBytes(m.MapName ?? "");
            if (name.Length is 0 or > MaxDevMapName) throw new ArgumentException($"A DevNewMatch's map name is 1..{MaxDevMapName} ASCII bytes.");
            w.U8((byte)name.Length); w.Bytes(name);
        }
        else if (m.Map == DevMatchMap.File) { w.U8(m.FileIndex); w.U16((ushort)Math.Clamp(m.FileCheck, 0, ushort.MaxValue)); }
        w.U32((uint)m.Content); w.U8((byte)m.RulesBlob.Length); w.Bytes(m.RulesBlob);
    }

    static DevNewMatch? ReadDevNewMatch(ref Reader r)
    {
        uint session = r.U32();
        int mode = r.U8(), kind = r.U8();
        if (mode > (int)GameMode.SeizeGround || kind > (int)DevMatchMap.File) return null;
        string name = ""; byte index = 0; int check = 0;
        if (kind == (int)DevMatchMap.Classic)
        {
            int length = r.U8();
            if (length is 0 or > MaxDevMapName) return null;
            var bytes = r.Bytes(length);
            foreach (byte b in bytes) if (b is < 0x21 or > 0x7E) return null;   // printable ASCII only
            name = System.Text.Encoding.ASCII.GetString(bytes);
        }
        else if (kind == (int)DevMatchMap.File) { index = r.U8(); check = r.U16(); }
        uint content = r.U32();
        int rulesLength = r.U8();
        if (rulesLength is < 1 or > RuleSetCodec.MaxBytes) return null;
        var rules = r.Bytes(rulesLength).ToArray();
        return new DevNewMatch(session, (GameMode)mode, (DevMatchMap)kind, name, index, check, (ContentExtras)content, rules);
    }

    /// <summary>Bytes of a DevCommand.</summary>
    public const int DevCommandBytes = 1 + 4 + 1 + 1 + 1 + 2;
    /// <summary>A bot accuracy on the wire that means "not set by the tools".</summary>
    public const int DevNoValue = 0xFFFF;
    /// <summary>Bytes of a DevState with both texts empty and no bot (protocol 95 added the self byte and the two text lengths; protocol 97 the two queue counts and the bot count).</summary>
    public const int DevStateBytes = 1 + 1 + 2 + 2 + 1 + 1 + 1 + 2 + 2 + 2 + 1 + 1 + 1 + 2 + 1;
    /// <summary>Bytes of one <see cref="DevBotEntry"/> in a DevState (protocol 97).</summary>
    public const int DevBotEntryBytes = 2 + 1 + 1;
    /// <summary>Longest <see cref="DevState.Text"/> in UTF-8 bytes (protocol 95); a longer text is cut at a character boundary.</summary>
    public const int MaxDevText = 200;
    /// <summary>Longest <see cref="DevState.NextMapFile"/> in UTF-8 bytes (protocol 95); a longer name is not sent at all (the client then finds the map by its name).</summary>
    public const int MaxDevFileName = 120;

    /// <summary>The UTF-8 bytes of <paramref name="text"/>, cut at a character boundary to at most <paramref name="max"/> bytes.</summary>
    public static byte[] DevTextBytes(string? text, int max)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text ?? "");
        if (bytes.Length <= max) return bytes;
        int n = max;
        while (n > 0 && (bytes[n] & 0xC0) == 0x80) n--;   // never split a character
        return bytes[..n];
    }

    static void WriteDevCommand(Writer w, DevCommand c)
    {
        w.U8((byte)Kind.DevCommand); w.U32(c.Session); w.U8((byte)c.Kind); w.U8(c.Argument); w.U8(c.Value ? (byte)1 : (byte)0); w.U16((ushort)Math.Clamp(c.Extra, 0, ushort.MaxValue));
    }

    static DevCommand? ReadDevCommand(ref Reader r)
    {
        uint session = r.U32();
        int kind = r.U8(), argument = r.U8(), value = r.U8(), extra = r.U16();
        if (kind is < (int)DevCommandKind.SetFlag or > (int)DevCommandKind.TuneSync || value > 1) return null;
        return new DevCommand(session, (DevCommandKind)kind, (byte)argument, value == 1, extra);
    }

    static void WriteDevState(Writer w, DevState s)
    {
        w.U8((byte)Kind.DevState); w.U8((byte)(s.Flags & DevTools.All));
        w.U8((byte)Math.Clamp(s.ToolBotsLoyalists, 0, MaxPlayers)); w.U8((byte)Math.Clamp(s.ToolBotsChaos, 0, MaxPlayers));
        w.U8((byte)Math.Clamp(s.PlayersLoyalists, 0, MaxPlayers)); w.U8((byte)Math.Clamp(s.PlayersChaos, 0, MaxPlayers));
        w.U8((byte)s.Note); w.U8(s.NoteSerial);
        w.U8((byte)Math.Clamp(s.TimeScale, 0, DevTools.TimeScales.Length - 1));
        w.U16((ushort)Math.Clamp(s.BotAccuracy, 0, ushort.MaxValue)); w.U16((ushort)Math.Clamp(s.BotDamage, 0, 1000)); w.U16((ushort)Math.Clamp(s.BotRange, 0, ushort.MaxValue));
        w.U8((byte)((s.God ? 1 : 0) | (s.CanPickFiles ? 2 : 0)));
        var text = DevTextBytes(s.Text, MaxDevText);
        w.U8((byte)text.Length); w.Bytes(text);
        var file = System.Text.Encoding.UTF8.GetBytes(s.NextMapFile ?? "");
        if (file.Length > MaxDevFileName) file = [];
        w.U8((byte)file.Length); w.Bytes(file);
        w.U8((byte)Math.Clamp(s.QueuedLoyalists, 0, MaxPlayers)); w.U8((byte)Math.Clamp(s.QueuedChaos, 0, MaxPlayers));   // protocol 97
        var bots = s.BotList;
        if (bots.Count > MaxPlayers) throw new ArgumentException($"A DevState lists at most {MaxPlayers} bots.");
        w.U8((byte)bots.Count);
        foreach (var b in bots)
        {
            if (b.PlayerId is < 1 or > ushort.MaxValue || b.Team is not (Team.SpaceMarines or Team.Chaos)) throw new ArgumentException("A DevState's bot names a player 1..65535 on a side.");
            w.U16((ushort)b.PlayerId); w.U8((byte)b.Team); w.U8(b.Added ? (byte)1 : (byte)0);
        }
    }

    static DevState? ReadDevState(ref Reader r)
    {
        int flags = r.U8(), bl = r.U8(), bc = r.U8(), pl = r.U8(), pc = r.U8(), note = r.U8();
        byte serial = r.U8();
        int scale = r.U8(), accuracy = r.U16(), damage = r.U16(), range = r.U16();
        int self = r.U8();
        int textLength = r.U8();
        if (textLength > MaxDevText) return null;
        string text = System.Text.Encoding.UTF8.GetString(r.Bytes(textLength));
        int fileLength = r.U8();
        if (fileLength > MaxDevFileName) return null;
        string file = System.Text.Encoding.UTF8.GetString(r.Bytes(fileLength));
        int ql = r.U8(), qc = r.U8(), botCount = r.U8();   // protocol 97
        if (ql > MaxPlayers || qc > MaxPlayers || botCount > MaxPlayers) return null;
        var bots = new DevBotEntry[botCount];
        for (int i = 0; i < botCount; i++)
        {
            int id = r.U16(), team = r.U8(), botFlags = r.U8();
            if (id == 0 || team is not ((int)Team.SpaceMarines or (int)Team.Chaos) || (botFlags & ~1) != 0) return null;
            bots[i] = new DevBotEntry(id, (Team)team, (botFlags & 1) != 0);
        }
        if ((flags & ~(int)DevTools.All) != 0 || bl > MaxPlayers || bc > MaxPlayers || pl > MaxPlayers || pc > MaxPlayers || note > (int)DevNote.MapModeFallback
            || scale >= DevTools.TimeScales.Length || damage > 1000 || (accuracy > 1000 && accuracy != DevNoValue) || (self & ~3) != 0) return null;
        return new DevState((DevToolsFlags)flags, bl, bc, pl, pc, (DevNote)note, serial, scale, accuracy, damage, range, (self & 1) != 0, (self & 2) != 0, text, file, ql, qc, bots);
    }
}

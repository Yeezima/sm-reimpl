using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using SmNet;
using SmSim;

namespace SmServer;

/// <summary>Server tuning. Provisional prototype defaults (docs/architecture.md), not original values.</summary>
public sealed partial record ServerOptions
{
    /// <summary>
    /// Snapshots a second to every client (net/responsive, ours: 30, one every tick; 20 before, <c>--snapshot-rate 20</c>). The clients' adaptive interpolation delay
    /// follows it (two snapshot intervals: 67 ms at 30 Hz, the old 100 ms at 20 Hz).
    /// </summary>
    public int SnapshotRate { get; init; } = 30;
    /// <summary>
    /// The lowest snapshot rate (codebase fix 5, Codex review 2026-11-21): a detonation stays in <see cref="SmSim.World.RecentDetonations"/> for <see cref="SmSim.World.DetonationMemoryTicks"/> ticks,
    /// so at 30 ticks a second a snapshot at least every 3 ticks (10 a second) carries every one; below that some blasts would never be seen or heard (the damage is the server's either way).
    /// </summary>
    public const int MinSnapshotRate = 10;
    /// <summary>
    /// Test aid (<c>--bot-damage-scale</c>; owner, 2026-10-29): every hit dealt by a client whose Hello marks it a test bot (<see cref="Hello.Bot"/>,
    /// protocol 37) is scaled by this (<see cref="World.SetDamageScale"/>); 1 (default): off.
    /// </summary>
    public float BotDamageScale { get; init; } = 1f;
    public int MaxPlayers { get; init; } = Protocol.MaxMatchPlayers;   // protocol 94: the 16 a match admits (Protocol.MaxPlayers is the records a snapshot may carry)
    /// <summary>
    /// Protocol 46 (ours; observer tooling): spectators admitted besides the <see cref="MaxPlayers"/> players (0 admits none; <c>--max-spectators</c>), at most
    /// <see cref="Protocol.MaxSpectators"/> so the Scoreboard lists all of them. They never count toward <see cref="MaxPlayers"/>, teams, scores or balance.
    /// </summary>
    public int MaxSpectators { get; init; } = Protocol.MaxSpectators;
    /// <summary>Inputs further ahead than this many ticks are ignored (protects the buffer).</summary>
    public int MaxInputLead { get; init; } = 120;
    /// <summary>A player not heard from for this long is removed and its address forgotten.</summary>
    public TimeSpan PeerTimeout { get; init; } = TimeSpan.FromSeconds(5);
    /// <summary>
    /// A player silent this long gets a neutral input (no movement, same heading) instead of the repeated last input, so a
    /// departed or frozen client does not keep running until <see cref="PeerTimeout"/>. Shorter gaps (lost packets) repeat.
    /// </summary>
    public TimeSpan NeutralInputAfter { get; init; } = TimeSpan.FromMilliseconds(500);
    /// <summary>Packets handled per <see cref="GameServer.Update"/>; the rest wait, so a flood cannot stop the simulation.</summary>
    public int MaxPacketsPerUpdate { get; init; } = 1024;
    /// <summary>
    /// Largest client interpolation delay honoured by lag compensation: a shot may rewind targets to at most this far
    /// (plus 2 ticks of slack) behind the newest snapshot the shooter has acknowledged.
    /// </summary>
    public TimeSpan MaxInterpolationDelay { get; init; } = TimeSpan.FromMilliseconds(100);
    /// <summary>
    /// SEC-1 (S2 of the hardening review; ours): lag compensation also bounds a shot's rewind by the shooter's server-measured round trip
    /// (<see cref="GameServer.RewindAllowanceTicks"/>), so a client that stops or delays its snapshot acknowledgements cannot rewind further than its
    /// measured ping allows. False (<c>--old-rewind-bound</c>): the acknowledgement-only bound of protocol 37..97 (within <see cref="SmSim.SimConfig.MaxRewindTicks"/>).
    /// </summary>
    public bool RttRewindBound { get; init; } = true;
    /// <summary>
    /// Class (index into <see cref="SimConfig.Classes"/>) for a client that asks for the default or for a class that does
    /// not exist. Out of range itself: class 0.
    /// </summary>
    public int DefaultClass { get; init; }
    /// <summary>
    /// The match rules (protocol 10): null (the default) keeps the free-for-all of earlier milestones; the dedicated server
    /// runs Annihilation (<see cref="MatchRules"/>).
    /// </summary>
    public MatchRules? Match { get; init; }
    /// <summary>How often every client gets a <see cref="Scoreboard"/> (ours).</summary>
    public TimeSpan ScoreboardInterval { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>
    /// W4b (protocol 98; ours): the next-map vote's choices, 2 or 3 Classic map names, the rotation's own next map first (the supervisor's <c>--vote-maps</c>); null or fewer than 2: no vote.
    /// Only a rotating match holds the vote (<see cref="SmSim.MatchRules.RotatesAfterMatch"/>; GameServer.MapVote.cs).
    /// </summary>
    public IReadOnlyList<string>? MapVoteChoices { get; init; }
    /// <summary>W4b: the seed of the vote's tie draw (tests); null: random.</summary>
    public int? MapVoteSeed { get; init; }
    /// <summary>
    /// Weather W3 (<c>--weather</c>; added content, a profile with the weather flag): the Classic PvP match's weather, a preset key (<c>none</c>, <c>clear</c>, <c>low_fog</c>, <c>rain</c>, <c>thunderstorm</c>, <c>ash_squall</c>, <c>ember_wind</c>)
    /// or <c>random</c>; null is None. Plain text here so the core never names the catalog: <c>GameServer.WeatherCreated</c> (Extras/Weather) resolves it, and a build or profile without weather ignores it.
    /// </summary>
    public string? Weather { get; init; }
    /// <summary>Weather W3: the seed and the count of this map load that Random draws from (<c>--weather-seed</c>, <c>--weather-draw</c>; a rotation's supervisor passes them, so each map's draw is reproducible).</summary>
    public uint WeatherSeed { get; init; }
    public int WeatherDraw { get; init; }

    // ---- custom classes and appearances (protocol 22; docs/customizer-architecture.md section 4; limits ours) ----
    /// <summary>Which unlocks are allowed (<see cref="UnlockMode.All"/>, the only mode; <c>--unlocks all</c>).</summary>
    public UnlockMode Unlocks { get; init; } = UnlockMode.All;
    /// <summary>The appearance rules (the catalogue's ranges); null: the code's structure only (tests, no install).</summary>
    public IAppearanceRules? AppearanceRules { get; init; }
    /// <summary>Whether custom emblems are pulled, kept and served (<c>--no-custom-emblems</c>: never; everyone sees the fallback badge).</summary>
    public bool CustomEmblems { get; init; } = true;
    /// <summary>At most one new Setup per peer this often (a resend of the same sequence is answered at any time).</summary>
    public TimeSpan SetupInterval { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>At most one new emblem hash per peer this often.</summary>
    public TimeSpan NewEmblemInterval { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>Chunks served to one peer per second (token bucket, this burst).</summary>
    public int MaxServedChunksPerSecond { get; init; } = 64;
    /// <summary>Player ids answered per peer per second (token bucket, this burst).</summary>
    public int MaxQueriedIdsPerSecond { get; init; } = 32;
    /// <summary>Verified emblems kept (16,384 bytes each; in-use ones are pinned).</summary>
    public int MaxCachedEmblems { get; init; } = 32;
    /// <summary>Emblem uploads in progress at once (all peers).</summary>
    public int MaxEmblemUploads { get; init; } = 4;
    /// <summary>Retries of an upload that timed out before giving up (the chunks held are kept).</summary>
    public int EmblemUploadRetries { get; init; } = 2;
    /// <summary>How long a player (and its address) whose upload failed verification may not upload (the uploader is penalised, not the hash).</summary>
    public TimeSpan CorruptEmblemBlacklist { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>The longest an upload may take (a trickle of chunks must not hold a slot); then its peer backs off.</summary>
    public TimeSpan MaxUploadTime { get; init; } = TimeSpan.FromSeconds(5);
    /// <summary>A peer whose upload timed out or ran too long waits this long before the next try.</summary>
    public TimeSpan EmblemFailureBackoff { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>How often the server looks again for each peer's emblems it lacks (deferred or failed uploads are retried).</summary>
    public TimeSpan EmblemRetryInterval { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Authoritative server: refuses incompatible clients at the handshake, buffers each player's inputs by tick, runs the
/// shared <see cref="World"/> at a fixed tick, and sends snapshots at their own rate. A missing input repeats the last one.
/// A player is created only after the client echoes a stateless challenge cookie (so a spoofed source address cannot
/// create players), and every input must carry the player's session token. Silent players time out.
/// Hosted by the console app (UDP) or in-process (loopback) for local matches and tests.
/// </summary>
public sealed partial class GameServer
{
    readonly IServerTransport _transport;
    readonly IClock _clock;
    readonly ServerOptions _options;
    readonly ulong _contentFingerprint;
    readonly byte[] _cookieSecret = RandomNumberGenerator.GetBytes(32);
    readonly Dictionary<int, Peer> _peers = new();   // by connection id
    readonly Dictionary<int, Peer> _peersByPlayer = new();   // includes spectators
    TimeSpan? _nextTickAt, _nextSnapshotAt, _nextScoreboardAt;
    /// <summary>The world tick of the last snapshot send (codebase fix 5): a send is forced once <see cref="SmSim.World.DetonationMemoryTicks"/> ticks pass without one, so the clock's rounding drift can never skip a detonation.</summary>
    uint? _lastSnapshotTick;
    int _nextPlayerId = 1;

    public World World { get; }
    /// <summary>The ids of the connected players (not the spectators, protocol 46).</summary>
    public IReadOnlyCollection<int> Players => _peers.Values.Where(p => !p.Spectator).Select(p => p.PlayerId).ToList();
    /// <summary>The ids of the connected spectators (protocol 46).</summary>
    public IReadOnlyCollection<int> Spectators => _peers.Values.Where(p => p.Spectator).Select(p => p.PlayerId).ToList();
    public int Rejected { get; private set; }
    public int TimedOut { get; private set; }

    readonly record struct BufferedInput(PlayerInput Input, uint Ack, TimeSpan Arrival);

    sealed class Peer(int playerId, uint nonce, uint session)
    {
        public int PlayerId { get; } = playerId;
        public uint Nonce { get; } = nonce;
        public uint Session { get; } = session;
        /// <summary>
        /// Buffered inputs by tick. An identical later copy (the client's redundancy) keeps the acknowledgement and arrival time of the first copy; a later copy
        /// with any other content replaces it and is stamped with its own arrival and its batch's acknowledgement (SEC-1 re-review, <see cref="OnInputs"/>).
        /// </summary>
        public Dictionary<uint, BufferedInput> Inputs { get; } = new();
        /// <summary>Least input slack (ms) since the last snapshot (int.MaxValue: none).</summary>
        public int SlackMs = int.MaxValue;
        public PlayerInput LastApplied;
        public uint LastAppliedFromClient;
        public uint NewestReceived;
        /// <summary>Newest snapshot tick the client says it has received; only moves forward.</summary>
        public uint AckedSnapshot;
        /// <summary>Acknowledged snapshot that goes with <see cref="LastApplied"/>.</summary>
        public uint LastAppliedAck;
        /// <summary>SEC-1: the rewind (ticks back from the tick it runs in) the round trip allowed <see cref="LastApplied"/> when it arrived (<see cref="RewindAllowanceTicks"/>); -1 none.</summary>
        public int LastAppliedRewind = -1;
        /// <summary>SEC-1 second re-review: the credited wait (ms, capped) of <see cref="LastApplied"/>, so a repeated input's allowance can follow a falling <see cref="RewindRtt"/>.</summary>
        public double LastAppliedWaitMs;
        /// <summary>
        /// SEC-1 second re-review: when the last round-trip sample came (an acknowledgement that moved forward to a snapshot still in the send ring); a gap
        /// longer than <see cref="RewindStallTicks"/> decays <see cref="RewindRtt"/>. An acknowledgement that only creeps along snapshots too old to time gives none.
        /// </summary>
        public TimeSpan RewindSampleAt;
        public TimeSpan LastHeard;
        /// <summary>Newest kill-feed sequence the client has received (it acknowledged a snapshot carrying it); entries go out oldest first after it.</summary>
        public int AckedKill;
        /// <summary>For each snapshot sent: the newest kill sequence it carried.</summary>
        public Dictionary<uint, int> SentKills { get; } = new();
        /// <summary>Death screen M4: killer messages still owed after their kill entry was acknowledged, by sequence: copies left (<see cref="KillInfoTailStep"/>).</summary>
        public Dictionary<int, int> KillInfoTail { get; } = new();
        /// <summary>Running totals of this player's hits on others since it joined (protocol 12; <see cref="HitView"/>).</summary>
        public int HitCount, KillCount, LastVictim;
        public double ShieldDealt, HealthDealt;
        public HitFlags LastFlags;
        public float VictimHealth, VictimShield;
        public HitView Hits => new(HitCount & 0xFFFF, (int)((long)Math.Round(ShieldDealt * 10) & 0xFFFF), (int)((long)Math.Round(HealthDealt * 10) & 0xFFFF), KillCount & 0xFF,
            LastVictim, LastFlags, VictimHealth, VictimShield);
        /// <summary>Custom classes and appearances (protocol 22).</summary>
        public AppearanceState Appearance { get; } = new();
        /// <summary>The Hello marked a test bot (protocol 37).</summary>
        public bool Bot;
        /// <summary>Protocol 46: the Hello marked a spectator: no player in the world, no input, no score; it only receives.</summary>
        public bool Spectator;
        /// <summary>Protocol 46: a spectator's camera (game metres, clamped to the map), from its batches; null until one arrives.</summary>
        public Vector3? Camera;
        /// <summary>Display name (protocol 41, sanitised; "" none: "P&lt;id&gt;"); <see cref="NameRace"/> the race whose pool gave it (None: not a pool name).</summary>
        public string Name = "";
        public Race NameRace;
        /// <summary>
        /// Protocol 50 (net/scoreboard-ping; ours): when recent snapshots went to this peer, in a ring by tick (slot tick % <see cref="TimedTicks"/>; the slot's
        /// tick tells a live entry from a stale one), and the round-trip time measured from the first acknowledgement of each (<see cref="NoteSnapshotAck"/>).
        /// </summary>
        public readonly uint[] SentTick = new uint[TimedTicks];
        public readonly TimeSpan[] SentAt = new TimeSpan[TimedTicks];
        public RttEstimator Rtt { get; } = new();
        /// <summary>SEC-1 second re-review: the round trip lag compensation trusts, fed the same samples as <see cref="Rtt"/> but each clamped first (<see cref="RewindRttEstimator"/>).</summary>
        public RewindRttEstimator RewindRtt { get; } = new();
        /// <summary>Added content's commands (message kind 17): this peer's rate, made at its first command.</summary>
        public TokenBucket? Commands;
        /// <summary>Protocol 58: the rate of respawn choices taken from this peer (<see cref="OnSpawnRequest"/>).</summary>
        public TokenBucket? SpawnRequests;
        /// <summary>Protocol 89: the revision of the last respawn choice taken from this peer (null: none yet; a new join is a new peer, so it starts empty).</summary>
        public ushort? SpawnRevision;
        /// <summary>Death screen M3b review fix (M1): <see cref="World.SpawnChoiceForgets"/> when <see cref="SpawnRevision"/> was taken.</summary>
        public int SpawnRevisionForgets;
        /// <summary>Protocol 80: the rate of developer-tools requests taken from this peer (<see cref="OnDevCommand"/>).</summary>
        public TokenBucket? DevRequests;
        /// <summary>cancel-editor: the rate of cancel-table edits taken from this peer (<see cref="OnDevCancelEdit"/>).</summary>
        public TokenBucket? CancelEdits;
        /// <summary>tuning-panel (protocol 101): the rate of tuning edits and sync requests taken from this peer (<see cref="OnDevTuneEdit"/>).</summary>
        public TokenBucket? TuneEdits;
        /// <summary>Protocol 96 (GameServer.BotStatus.cs): the rate of bot statuses taken from this peer, and the revision of the last one (null: none yet).</summary>
        public TokenBucket? BotStatusRequests;
        /// <summary>W4b review (M2): the rate of next-map votes taken from this peer (<see cref="OnMapVote"/>; each one answered with an offer).</summary>
        public TokenBucket? MapVotes;
        public ushort? BotStatusRevision;
        /// <summary>Protocol 96: the bot's preset key its name comes from (null: none, a pool name), the side it was named for, a changed key waiting for the respawn and whether the player was seen dead since.</summary>
        public string? BotKey, BotKeyPending;
        public Team BotKeyTeam;
        public bool BotKeySawDead;
        /// <summary>Re-review polish 2: when an unworn first key is checked again (<see cref="ApplyPendingBotNames"/>).</summary>
        public TimeSpan BotKeyNextCheck;
        /// <summary>Protocol 96: the bot's skill step as it reported it (1..5; 0 none, every human), relayed in the scoreboard rows.</summary>
        public int SkillStep;
    }

    /// <summary>Ticks of snapshot send times kept per peer for the ping (protocol 50): 64 ticks, 2.1 s at 30 Hz; an acknowledgement of an older snapshot gives no sample.</summary>
    internal const int TimedTicks = 64;

    /// <summary>Protocol 50: notes that a snapshot of <paramref name="tick"/> goes to <paramref name="peer"/> now (a second one in the same tick keeps the first time).</summary>
    void NoteSnapshotSent(Peer peer, uint tick)
    {
        int slot = (int)(tick % TimedTicks);
        if (peer.SentTick[slot] == tick && tick != 0) return;
        peer.SentTick[slot] = tick; peer.SentAt[slot] = _clock.Now;
    }

    /// <summary>
    /// Protocol 50 (net/scoreboard-ping; ours): an input batch acknowledges <paramref name="acked"/>; the first acknowledgement of a snapshot sent to this peer
    /// gives a round-trip sample (now - its send time: the network both ways, the client's wait for its next input send, and the server's packet loop).
    /// A repeated or older acknowledgement gives none (the acknowledgement only moves forward), nor one of a snapshot whose slot a newer tick has taken.
    /// </summary>
    void NoteSnapshotAck(Peer peer, uint acked)
    {
        if (acked == 0 || acked <= peer.AckedSnapshot) return;
        int slot = (int)(acked % TimedTicks);
        if (peer.SentTick[slot] != acked) return;
        double sample = (_clock.Now - peer.SentAt[slot]).TotalMilliseconds;
        peer.Rtt.Add(sample);
        peer.RewindRtt.Add(sample, RewindSpikeTicks * 1000.0 / World.Config.TickRate);   // SEC-1 second re-review: the lag compensation's own, clamped estimate
        peer.RewindSampleAt = _clock.Now;
        peer.SentTick[slot] = 0;   // one sample per snapshot
    }

    /// <summary>Test seam: the round trip a player's lag compensation trusts (ms; 0 before the first sample).</summary>
    internal double RewindRttOfForTests(int id) => _peers.Values.Single(p => p.PlayerId == id).RewindRtt.Ms;

    /// <summary>Test seam: the rewind (ticks) the round trip allowed the input a player's last tick ran (-1 none).</summary>
    internal int RewindAllowanceOfForTests(int id) => _peers.Values.Single(p => p.PlayerId == id).LastAppliedRewind;

    /// <summary>Test seam: a player's smoothed ping (ms; -1 not measured yet).</summary>
    internal int PingOfForTests(int id) => _peers.Values.Single(p => p.PlayerId == id).Rtt.Ms;

    /// <summary>Test seam: how many ping samples a player has given.</summary>
    internal int PingSamplesOfForTests(int id) => _peers.Values.Single(p => p.PlayerId == id).Rtt.Samples;

    /// <summary>The map this server runs, or null for the flat placeholder ground.</summary>
    public GameMap? Map { get; }

    public GameServer(SimConfig config, ulong contentFingerprint, IServerTransport transport, IClock clock, ServerOptions? options = null, GameMap? map = null)
    {
        if (map is not null && !Protocol.IsMapName(map.Name)) throw new ArgumentException($"'{map.Name}' is not a map name (letters, digits, '_'; at most {Protocol.MaxMapName}).");
        Map = map;
        _options = options ?? new ServerOptions();
        if (_options.Match is { Mode: GameMode.SeizeGround } && (map?.ControlPoints?.Count ?? 0) == 0)
            throw new ArgumentException("Seize Ground needs a map with control points.");
        foreach (var p in map?.ControlPoints ?? [])
            if (!Protocol.IsMapName(p.Name)) throw new ArgumentException($"Control point name '{p.Name}' cannot travel (letters, digits, '_'; at most {Protocol.MaxMapName}).");
        World = WorldFor(config, map, _options);
        _emblems = new EmblemCache(Math.Max(1, _options.MaxCachedEmblems));
        _contentFingerprint = contentFingerprint; _transport = Counted(CoreCounted(transport)); _clock = clock;
        if (config.Extras != ContentExtras.None) ExtrasCreated();   // EXTRAS-HOOK: added content's set-up of this server's match (Musou: the nav graph, the mode)
    }

    /// <summary>
    /// The match world for <paramref name="map"/>, as the constructor makes it. Its initialisers check every record (at most <see cref="World.MaxControlPoints"/> control points, positive
    /// sizes) and throw <see cref="ArgumentException"/>; the custom-map hook builds one inside its refusal so a bad map file is refused instead of crashing the server.
    /// </summary>
    internal static World WorldFor(SimConfig config, GameMap? map, ServerOptions options) =>
        new(config, map?.Collision, map?.Spawns) { BoundBodies = true, SolidGuard = options.BodyGuard, Rules = options.Match, ControlPoints = map?.ControlPoints ?? [], StartAreas = map?.StartAreas ?? [], SpawnBlockers = map?.Blockers ?? map?.Collision?.Blockers ?? [] };

    /// <summary>
    /// Hook for added content (docs/added-content.md): at the end of the constructor, only when <see cref="SimConfig.Extras"/> is not None (<see cref="World"/>
    /// and <see cref="Map"/> are set; <c>Log</c> is not yet). Implemented in an <c>Extras/</c> folder; each feature returns at once unless its flag is set.
    /// </summary>
    partial void ExtrasCreated();

    /// <summary>
    /// The map added content generates in code instead of reading it from the install (the console server asks before it loads a map): null when <paramref name="name"/> is a map of
    /// the install. <paramref name="name"/> may be set when none was asked for (the profile's default map). <paramref name="error"/>: why the request is refused (exit code 2).
    /// </summary>
    public static GameMap? GeneratedMap(ContentExtras extras, string install, ref string? name, out string? error)
    {
        GameMap? map = null;
        error = null;
        ExtrasGeneratedMap(extras, install, ref name, ref map, ref error);   // EXTRAS-HOOK: a generated map (Musou Mode's tfw_war)
        return map;
    }

    /// <summary>
    /// The map of a Mapmaker file (<c>--custom-map</c>, docs/mapmaker.md "Playing a map"), compiled for play, or null with <paramref name="error"/> saying why not (a build without added content
    /// always answers that it has no custom maps). <paramref name="name"/> becomes the map's name on the wire.
    /// </summary>
    public static GameMap? CustomMap(string file, ref string? name, out string? error, string? install = null)
    {
        GameMap? map = null;
        error = null;
        ExtrasCustomMap(file, install, ref name, ref map, ref error);   // EXTRAS-HOOK: the Mapmaker's custom maps
        if (map is null && error is null) error = "this build has no custom maps (built without added content)";
        return map;
    }

    /// <summary>Hook for added content, called by <see cref="CustomMap"/>: sets <paramref name="map"/> and <paramref name="name"/> for the Mapmaker file, or <paramref name="error"/>. Implemented in an <c>Extras/</c> folder.</summary>
    static partial void ExtrasCustomMap(string file, string? install, ref string? name, ref GameMap? map, ref string? error);

    /// <summary>Hook for added content, called by <see cref="GeneratedMap"/>: sets <paramref name="map"/> (and <paramref name="name"/>) for a map it generates, or <paramref name="error"/>. Implemented in an <c>Extras/</c> folder.</summary>
    static partial void ExtrasGeneratedMap(ContentExtras extras, string install, ref string? name, ref GameMap? map, ref string? error);

    public void Update()
    {
        if (_options.DevTools is not null) DevKeepAlive();   // protocol 80: a slowed or paused server still tells its clients it is alive (GameServer.DevTools.cs)
        RefreshBans(_clock.Now);   // hardening (GameServer.Guard.cs): bans, per-address rules, idle kick, crash isolation
        for (int handled = 0; handled < _options.MaxPacketsPerUpdate && _transport.TryReceiveView(out int connection, out var packet); handled++)
        {
            if (IsBanned(connection)) continue;   // banned sources get no reply
            try { Dispatch(connection, packet); }
            catch (Exception e) when (Recoverable(e)) { OnPacketFault(connection, packet.Length, e); }
        }
        Guard("emblem uploads", StepUploads);

        var now = _clock.Now;
        foreach (var (connection, peer) in _peers.Where(kv => now - kv.Value.LastHeard > _options.PeerTimeout).ToList())
        {
            RemovePeer(connection, peer, reason: "timed out");
            TimedOut++;
        }
        KickIdle(now);

        var tickLength = TimeSpan.FromSeconds(World.Config.TickSeconds);
        var snapshotLength = TimeSpan.FromSeconds(1.0 / Math.Clamp(_options.SnapshotRate, ServerOptions.MinSnapshotRate, 30));   // codebase fix 5: never below the rate that carries every detonation
        _nextTickAt ??= now;
        _nextSnapshotAt ??= now;
        _nextScoreboardAt ??= now;
        int ran = 0;
        for (; now >= _nextTickAt; ran++)
        {
            if (_options.MaxCatchUpTicks > 0 && ran >= _options.MaxCatchUpTicks) { SkipLateTicks(now, tickLength); break; }
            long tickStarted = TickStatsBegin();   // test aid SM_TICK_STATS (GameServer.TickStats.cs)
            long section = SmSim.SimProfile.Begin();   // musou/perf-pass: SM_TICK_STATS's sections (nothing without it)
            GuardTick();   // a fault is logged; too many in a row stop the server for its supervisor (GameServer.Guard.cs)
            SmSim.SimProfile.End("world step", section);
            Guard("bot stats", BotStatsTick);   // test aid SM_BOT_STATS (GameServer.BotStats.cs)
            _nextTickAt += tickLength;
            section = SmSim.SimProfile.Begin();
            bool snapshotDue = _nextTickAt > _nextSnapshotAt;
            bool memoryRunsOut = _lastSnapshotTick is { } lastSent && World.Tick - lastSent >= SmSim.World.DetonationMemoryTicks;   // codebase fix 5: a blast is kept 3 ticks; never let that many pass unsent
            if (snapshotDue || memoryRunsOut) { Guard("snapshots", SendSnapshots); _lastSnapshotTick = World.Tick; if (snapshotDue) _nextSnapshotAt += snapshotLength; TickStatsSnapshot(); }
            if (_nextTickAt > _nextScoreboardAt) { Guard("scoreboards", SendScoreboards); Guard("map vote", MapVoteTick); _nextScoreboardAt += _options.ScoreboardInterval; }   // W4b: the next-map vote (GameServer.MapVote.cs)
            Guard("bars", SendBars);   // protocol 44: Tactical Readout / Signum Link (GameServer.Bars.cs)
            if (_options.DevTools is not null) Guard("dev tools", DevToolsTick);   // protocol 80: the developer tools' bots and state (GameServer.DevTools.cs); nothing without --dev-tools
            Guard("pickups", SendPickups);   // protocol 26: dropped pickups, outside the snapshots (GameServer.Pickups.cs)
            SmSim.SimProfile.End("send: core", section);
            section = SmSim.SimProfile.Begin();
            Guard("extras", SendExtrasDue);   // added content's envelope, never on a faithful server (GameServer.Envelope.cs)
            SmSim.SimProfile.End("send: extras", section);
            TickStatsEnd(tickStarted);
        }
        TickStatsUpdate(ran);
    }

    /// <summary>Handles one received packet; <see cref="Update"/> catches a throw and drops only that sender (hardening M3).</summary>
    void Dispatch(int connection, ReadOnlySpan<byte> packet)
    {
        var message = Protocol.Read(packet);
        var oldHello = message is null ? Protocol.PeekHello(packet) : null;
        PacketHookForTests?.Invoke(connection, message);
        switch (message)
        {
            case Hello h: OnHello(connection, h); break;
            case InputBatch b when _peers.TryGetValue(connection, out var peer) && b.Session == peer.Session: OnInputs(peer, b); NoteInputs(connection, b); break;
            case Leave l when _peers.TryGetValue(connection, out var leaving) && l.Session == leaving.Session: RemovePeer(connection, leaving); break;
            // Protocol 22: every client message needs the session; a chunk is taken only from the connection being pulled (protocol 98, SEC-1: with that connection's session too).
            case Setup s when _peers.TryGetValue(connection, out var setting) && s.Session == setting.Session: OnSetup(connection, setting, s); NoteActivity(connection); break;
            case AppearanceQuery q when _peers.TryGetValue(connection, out var asking) && q.Session == asking.Session: OnAppearanceQuery(connection, asking, q); break;
            case BlobRequest r when _peers.TryGetValue(connection, out var pulling) && r.Session == pulling.Session: OnBlobRequest(connection, pulling, r); break;
            case BlobChunk c when _peers.TryGetValue(connection, out var uploading) && c.Session == uploading.Session: OnBlobChunk(connection, c); NoteActivity(connection); break;
            case ExtrasCommandMessage x when _peers.TryGetValue(connection, out var commanding) && x.Session == commanding.Session: OnExtrasCommand(commanding, x); break;
            case SpawnRequest sr when _peers.TryGetValue(connection, out var spawning) && sr.Session == spawning.Session: OnSpawnRequest(spawning, sr); break;   // protocol 58
            case BotStatus bs when _peers.TryGetValue(connection, out var botPeer) && bs.Session == botPeer.Session: OnBotStatus(botPeer, bs); break;   // protocol 96 (GameServer.BotStatus.cs)
            case DevCancelEdit ce when _peers.TryGetValue(connection, out var cancelPeer) && ce.Session == cancelPeer.Session: OnDevCancelEdit(connection, cancelPeer, ce); break;   // cancel-editor (GameServer.DevCancel.cs)
            case DevTuneEdit te when _peers.TryGetValue(connection, out var tunePeer) && te.Session == tunePeer.Session: OnDevTuneEdit(connection, tunePeer, te); break;   // tuning-panel, protocol 101 (GameServer.DevTune.cs)
            case DevCommand dc when _peers.TryGetValue(connection, out var devPeer) && dc.Session == devPeer.Session: OnDevCommand(connection, devPeer, dc); break;   // protocol 80 (GameServer.DevTools.cs)
            case DevNewMatch nm when _peers.TryGetValue(connection, out var newMatchPeer) && nm.Session == newMatchPeer.Session: OnDevNewMatch(connection, newMatchPeer, nm); break;   // host rules M2 (GameServer.NewMatch.cs)
            case MapVote mv when _peers.TryGetValue(connection, out var votePeer) && mv.Session == votePeer.Session: OnMapVote(connection, votePeer, mv); break;   // W4b, protocol 98 (GameServer.MapVote.cs)
            case null when oldHello is { } hello: RefuseOldHello(connection, hello, packet.Length); break;
        }
    }

    /// <summary>classic-maps-all: the server follows an ended match with the next map of its rotation (--maps) and is about to exit: it answers no join any more (the clients ask again until the next map's server is up).</summary>
    public bool RotationDue => RotationDueFor(World, PickedMap is not null);

    /// <summary>The rule of <see cref="RotationDue"/> for a world: a rotating server's ended match whose restart clock shows at most <see cref="MatchFlowWire.RotationRejoinTicks"/> ticks.</summary>
    /// <param name="mapPicked">The developer tools picked another map (<see cref="PickedMap"/>): the ended match is followed by it, as by a rotation's next map.</param>
    public static bool RotationDueFor(World world, bool mapPicked = false) => world.Rules is { } rules && (rules.RotatesAfterMatch || mapPicked) && world.State == MatchState.Ended && world.TicksLeft <= MatchFlowWire.RotationRejoinTicks;

    void OnHello(int connection, Hello h)
    {
        if (RotationDue) return;   // classic-maps-all: the next map's server answers joins, not this one
        if (h.Cookie != Cookie(connection, h.Nonce) && h.ProtocolVersion != Protocol.Version)
        {
            // Host rules review F1: a Hello of another protocol (one whose layout still parses, e.g. 95) gets the small ProtocolMismatch refusal at once, as RefuseOldHello
            // answers an unreadable one: an older client cannot read this protocol's Challenge (content profile and rules blob) and would time out instead of saying "another version".
            var refusal = Protocol.Write(new Reject(RejectReason.ProtocolMismatch, $"server protocol {Protocol.Version}", h.Nonce));
            if (refusal.Length <= Protocol.HelloBytes) { Rejected++; _transport.Send(connection, refusal); }
            return;
        }
        if (h.Cookie != Cookie(connection, h.Nonce))
        {
            // First contact (or a stale cookie): no state, and nothing larger than the request goes back to an address
            // that has not proven it receives (not even a refusal).
            _transport.Send(connection, Protocol.Write(new Challenge(h.Nonce, Cookie(connection, h.Nonce), h.SentMs, Map?.Name ?? "", World.Config.Extras, ChallengeRules())));
            return;
        }
        RejectReason? reason =
            h.ProtocolVersion != Protocol.Version ? RejectReason.ProtocolMismatch :
            h.ContentFingerprint != _contentFingerprint ? RejectReason.ContentMismatch :
            h.ConfigHash != World.JoinConfig.Hash() ? RejectReason.ConfigMismatch :   // tuning-panel (protocol 101): the join config, so live edits never refuse a joiner
            h.MapHash != (Map?.Hash ?? 0) ? RejectReason.MapMismatch : null;
        if (reason is { } incompatible) { NoteRefusal(connection, incompatible, h); Refuse(connection, incompatible, h.Nonce); return; }
        if (KickedNonce(h.Nonce)) { Refuse(connection, RejectReason.Kicked, h.Nonce); return; }   // protocol 97 round 2: a client the developer tools kicked stays out for the rest of this process

        if (_peers.TryGetValue(connection, out var existing) && existing.Nonce == h.Nonce)
        {
            // Our Welcome was lost and the same client asks again: answer with the same player. Not play: LastHeard stays, so
            // repeated Hellos cannot hold a slot (hardening M2).
            _transport.Send(connection, Protocol.Write(new Welcome(existing.PlayerId, World.Tick, World.Config.TickRate, h.Nonce, h.SentMs, existing.Session)));
            return;
        }
        if (!AdmitJoin(connection, h.Nonce, existing)) return;   // per-address cap, held respawn, join rate (GameServer.Guard.cs)
        // A new client on a reused address (e.g. NAT port reuse after a restart): the old player is gone.
        if (existing is not null) RemovePeer(connection, existing, forgetAddress: false, reason: "replaced by a new client at the same address");
        if (h.Spectator)
        {
            if (Math.Min(_options.MaxSpectators, Protocol.MaxSpectators) <= _peers.Values.Count(p => p.Spectator)) { Refuse(connection, RejectReason.ServerFull, h.Nonce); return; }
        }
        else if (_peers.Values.Count(p => !p.Spectator) >= PlayerCap) { Refuse(connection, RejectReason.ServerFull, h.Nonce); return; }

        var peer = new Peer(NextPlayerId(), h.Nonce, BinaryPrimitives.ReadUInt32LittleEndian(RandomNumberGenerator.GetBytes(4)) | 1)
        {
            LastHeard = _clock.Now, AckedKill = World.LastKillSequence,   // the feed starts at the join
        };
        _peers[connection] = peer;
        _peersByPlayer.Add(peer.PlayerId, peer);
        _transport.Pin(connection);   // an authenticated player's address must never be evicted by a flood
        if (h.Spectator) { JoinSpectator(connection, peer, h); return; }
        // Class and loadout are kept across respawns until a Setup changes them (protocol 22); invalid choices get the class default.
        // With match rules the class may move to the other side to balance the teams (World.AssignClass); the choice indices, which a
        // client sends for the class it asked for, then carry over by position to the other side's class.
        // Ork O5: a class without a side (the Ork Boy) keeps its class and joins the side it asks for under the same balance rule
        // (World.AssignSide; no request: the smaller side); a class with a side gets that side back.
        int playerClass = World.AssignClass(ClassFor(h.RequestedClass), SideFor(h.RequestedSide));
        var team = World.AssignSide(playerClass, SideFor(h.RequestedSide));
        // Added content E2: a refused class (the Ork Boy without the Orks, or one the config does not have) takes none of its item choices along: the default class's defaults.
        bool classRefused = h.RequestedClass != Protocol.ServerDefaultClass && !ContentGate.ClassOffered(World.Config, h.RequestedClass);
        int Choice(byte requested) => classRefused ? -1 : ChoiceFor(requested);
        var spawned = World.Spawn(peer.PlayerId, playerClass, Choice(h.RequestedPrimary), Choice(h.RequestedPistol), Choice(h.RequestedMelee),
            Choice(h.RequestedEquipment), Choice(h.RequestedPerk1), Choice(h.RequestedPerk2), team: team, secondChoice: Choice(h.RequestedSecond));
        NotePistolDefault(peer.PlayerId, playerClass, Choice(h.RequestedPistol), spawned.Pistol);
        World.SetBotClient(peer.PlayerId, h.Bot);   // information for added content (Musou Mode: a bot client takes a tenth of every hit)
        if (h.Bot && _options.BotDamageScale != 1f)   // test aid (--bot-damage-scale)
        {
            World.SetDamageScale(peer.PlayerId, _options.BotDamageScale);
            Log?.Invoke($"player {peer.PlayerId} is a test bot: the damage it deals x {_options.BotDamageScale:0.###} (--bot-damage-scale)");
        }
        JoinAppearance(connection, peer, spawned, h);
        peer.Bot = h.Bot;
        if (h.Bot) NameBot(peer);   // names/bot-lore (protocol 41): a bot's name from its race's pool
        else NameHuman(peer, h.Nickname);   // batch 11 (protocol 99): a human's own nickname from the Hello
        _transport.Send(connection, Protocol.Write(new Welcome(peer.PlayerId, World.Tick, World.Config.TickRate, h.Nonce, h.SentMs, peer.Session)));
        NoteJoin(connection, peer.PlayerId);
        PlayerJoined?.Invoke(spawned);
    }

    /// <summary>Host rules M1 (protocol 96): the match's rules as the Challenge carries them (<see cref="RuleSetCodec"/>), encoded once per rule set.</summary>
    byte[] ChallengeRules()
    {
        var rules = World.Config.Rules;
        if (!ReferenceEquals(rules, _challengeRulesOf)) { _challengeRules = RuleSetCodec.Encode(rules); _challengeRulesOf = rules; }
        return _challengeRules!;
    }
    byte[]? _challengeRules;
    RuleSet? _challengeRulesOf;

    /// <summary>A spectator's claimed camera kept inside the map's bounds (plus a margin to fly past the walls); a non-finite one reads as the map's middle (the origin without a map).</summary>
    internal Vector3 ClampCamera(Vector3 at)
    {
        Vector3 lo = new(-2000f), hi = new(2000f);
        if (Map is { } map)
        {
            const float margin = 30f;
            lo = Vector3.Min(map.Collision.Weapons.Min, map.Collision.Character.Min) - new Vector3(margin);
            hi = Vector3.Max(map.Collision.Weapons.Max, map.Collision.Character.Max) + new Vector3(margin);
        }
        if (!float.IsFinite(at.X) || !float.IsFinite(at.Y) || !float.IsFinite(at.Z)) return (lo + hi) / 2f;
        return Vector3.Clamp(at, lo, hi);
    }

    /// <summary>Test seam: a spectator's clamped camera.</summary>
    internal Vector3? CameraOfForTests(int id) => _peers.Values.FirstOrDefault(p => p.PlayerId == id)?.Camera;

    /// <summary>
    /// Protocol 46 (ours; observer tooling): a spectator joins. It has an id and a session like a player but no world player: nothing is spawned, so it has no team, score, body
    /// or hit shape and nothing can target it; it is listed in the Scoreboard as a spectator and sent every snapshot (everyone, slim). It is not asked to be active (<see cref="KickIdle"/>).
    /// </summary>
    void JoinSpectator(int connection, Peer peer, Hello h)
    {
        peer.Spectator = true;
        peer.Bot = h.Bot;   // spectator-devtools-1214: a bot spectator stays a bot (it never commands the developer tools); every other use of the flag already skips spectators
        peer.Name = $"Spectator {peer.PlayerId}";
        var a = peer.Appearance;   // it may query the others' looks and pull their emblems like a player; it has no look of its own
        a.Chunks = new TokenBucket(_options.MaxServedChunksPerSecond, _options.MaxServedChunksPerSecond);
        a.Queries = new TokenBucket(_options.MaxQueriedIdsPerSecond, _options.MaxQueriedIdsPerSecond);
        a.Race = Race.None;
        _transport.Send(connection, Protocol.Write(new Welcome(peer.PlayerId, World.Tick, World.Config.TickRate, h.Nonce, h.SentMs, peer.Session)));
        NoteJoin(connection, peer.PlayerId, spectator: true);
    }

    /// <summary>Server notes (a pistol defaulted for lack of True Grit, an emblem refused); the console server prints them.</summary>
    public event Action<string>? Log;

    /// <summary>Logs a requested pistol-slot bolter that the True Grit rule replaced with the class default (<see cref="Loadouts.PistolPerkRule"/>).</summary>
    void NotePistolDefault(int playerId, int playerClass, int pistolChoice, int pistolGot)
    {
        var pistols = Loadouts.Choices(World.Config, playerClass, WeaponSlot.Pistol);
        if (pistolChoice < 0 || pistolChoice >= pistols.Count || pistols[pistolChoice] == pistolGot) return;
        var wanted = World.Config.Weapons[pistols[pistolChoice]];
        if (!Loadouts.IsPistolBolter(wanted)) return;
        string got = pistolGot >= 0 && pistolGot < World.Config.Weapons.Count ? World.Config.Weapons[pistolGot].Name : "none";
        Log?.Invoke($"player {playerId}: {wanted.Name} needs the {Loadouts.TrueGritPerk} perk (True Grit rule); pistol {got} instead");
    }

    /// <summary>
    /// A Hello of another protocol version that this one cannot read (an older client): refused with <see cref="RejectReason.ProtocolMismatch"/>
    /// instead of silence, when the refusal is not larger than the request (no amplification; <see cref="Protocol.PeekHello"/>).
    /// </summary>
    void RefuseOldHello(int connection, (ushort Version, uint Nonce) hello, int packetLength)
    {
        if (hello.Version == Protocol.Version) return;
        var reject = Protocol.Write(new Reject(RejectReason.ProtocolMismatch, $"server protocol {Protocol.Version}", hello.Nonce));
        if (reject.Length > packetLength) return;
        Rejected++;
        _transport.Send(connection, reject);
    }

    /// <summary>Raised when a player joins, with its spawned state (class and chosen loadout; <see cref="Loadouts.Describe"/>).</summary>
    public event Action<PlayerState>? PlayerJoined;

    /// <summary>A requested loadout choice as <see cref="World.Spawn"/> takes it: <see cref="Protocol.DefaultChoice"/> is -1 (the class default).</summary>
    public static int ChoiceFor(byte requested) => requested == Protocol.DefaultChoice ? -1 : requested;

    /// <summary>A requested side as <see cref="World.AssignClass"/> takes it: 1 Space Marines, 2 Chaos, anything else none (the class's side).</summary>
    public static Team SideFor(byte requested) => requested is (byte)Team.SpaceMarines or (byte)Team.Chaos ? (Team)requested : Team.None;

    /// <summary>
    /// Player ids run 1..65535 (the kill feed carries them in 16 bits) and wrap, skipping ids still in use; with at most
    /// <see cref="ServerOptions.MaxPlayers"/> players a free one always exists.
    /// </summary>
    /// <summary>Test seam: the id the next player tries first.</summary>
    internal int NextPlayerIdForTests { set => _nextPlayerId = value; }

    /// <summary>Test seam: the input last applied for <paramref name="id"/> (as stored: e.g. with added content's action key dropped when no extra reads it).</summary>
    internal PlayerInput LastAppliedForTests(int id) => _peers.Values.Single(p => p.PlayerId == id).LastApplied;

    /// <summary>
    /// Ids no joining player gets, on any profile: added content's players without a peer live here (Musou Mode's AI Marines; a test pins these to its contract, which the
    /// core cannot name). A plain range, not a hook: skipping 12 of 65535 ids changes nothing a faithful match can see (8 until Musou expansion S6 widened the range down; the allied pair of 2026-11-08 needs two).
    /// </summary>
    internal const int ReservedPlayerIdFirst = 65516, ReservedPlayerIdLast = 65527;
    /// <summary>Protocol 94 (Phase B T2b): Warfront's drop pod Marines' ids (TfwContracts.PodIdFirst..PodIdLast, pinned by a test), skipped by joiners as the range above.</summary>
    internal const int ReservedPodIdFirst = 65490, ReservedPodIdLast = 65509;

    int NextPlayerId()
    {
        var used = _peers.Values.Select(p => p.PlayerId).ToHashSet();
        used.UnionWith(World.Players.Keys);   // players without a peer (added content's AI Marines) hold their ids too
        while (used.Contains(_nextPlayerId) || _nextPlayerId is < 1 or > ushort.MaxValue or (>= ReservedPlayerIdFirst and <= ReservedPlayerIdLast) or (>= ReservedPodIdFirst and <= ReservedPodIdLast))
            _nextPlayerId = _nextPlayerId is < 1 or >= ushort.MaxValue ? 1 : _nextPlayerId + 1;
        int id = _nextPlayerId;
        _nextPlayerId = id >= ushort.MaxValue ? 1 : id + 1;
        return id;
    }

    /// <summary>The requested class when it exists, else the default (provisional: the original front end's class choice is not reimplemented).</summary>
    public int ClassFor(byte requested)
    {
        int count = World.Config.Classes.Count;
        // Added content E2: a class the profile does not have (the Ork Boy without the Orks) is not offered; the default class is played instead.
        if (requested != Protocol.ServerDefaultClass && requested < count && ContentGate.ClassOffered(World.Config, requested)) return requested;
        return _options.DefaultClass >= 0 && _options.DefaultClass < count && ContentGate.ClassOffered(World.Config, _options.DefaultClass) ? _options.DefaultClass : 0;
    }

    /// <summary>
    /// The refusal text for another config hash. The usual causes: another <c>--content</c> profile (added content, docs/added-content.md; the text
    /// names the server's profile and extras wire version) or <c>--ork-data</c> on one side only (Ork O5 review). Keep it within 200 characters:
    /// <c>Protocol.Write</c> cuts a <see cref="Reject"/>'s detail there (pinned for every known flag by <c>ContentProfileTests</c>).
    /// </summary>
    public static string ConfigMismatchDetail(ContentExtras serverExtras)
    {
        // Weather (W3) is not part of the join check (its bit is not hashed), so the text names the profile without it: a weather-only server says "faithful", extended says "extended" as before.
        var named = serverExtras & ~ContentExtras.Weather;
        if (named == (ContentExtras.All & ~ContentExtras.Weather)) named = ContentExtras.All;   // the extended set, with or without the weather bit, is "extended"
        string text = $"gameplay tuning differs from the server's (content profile {ContentProfiles.Describe(named)}): " +
               $"join with --content {ContentProfiles.Name(named)} (--ork-data if the server has it)";   // executions X1: "only" dropped so extended (now naming executions) fits 200 characters
        // executions X1: the longest flag lists no profile runs (Musou or Warfront bits with every extended flag) would pass 200 characters; they name the list once.
        return text.Length <= 200 ? text : $"gameplay tuning differs from the server's: join with --content {ContentProfiles.Name(named)} (extras wire {ContentExtras.WireVersion}; --ork-data if the server has it)";
    }

    void Refuse(int connection, RejectReason reason, uint nonce)
    {
        Rejected++;
        string detail = reason switch
        {
            RejectReason.ProtocolMismatch => $"server protocol {Protocol.Version}",
            RejectReason.ContentMismatch => ContentMismatchDetail(),
            RejectReason.ConfigMismatch => ConfigMismatchDetail(World.Config.Extras),
            RejectReason.MapMismatch => $"map '{Map?.Name}' could not be loaded or differs from the server's",
            RejectReason.Kicked => "kicked by the developer tools",
            _ => PlayerCap < _options.MaxPlayers ? $"this match takes {PlayerCap} players" : "",   // the client's line already says "The server is full" (ConnectFailure.RejectText): only what it adds
        };
        _transport.Send(connection, Protocol.Write(new Reject(reason, detail, nonce)));
    }

    /// Stateless: a keyed hash of the connection and nonce, so only a client that receives at its address can echo it.
    ulong Cookie(int connection, uint nonce)
    {
        Span<byte> input = stackalloc byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(input, connection);
        BinaryPrimitives.WriteUInt32LittleEndian(input[4..], nonce);
        return BinaryPrimitives.ReadUInt64LittleEndian(HMACSHA256.HashData(_cookieSecret, input)) | 1;
    }

    void RemovePeer(int connection, Peer peer, bool forgetAddress = true, string reason = "left")
    {
        NoteLeave(connection, peer, reason);
        _peers.Remove(connection);
        _peersByPlayer.Remove(peer.PlayerId);
        World.Remove(peer.PlayerId);
        if (forgetAddress) _transport.Disconnect(connection);
    }

    void OnInputs(Peer peer, InputBatch batch)
    {
        peer.LastHeard = _clock.Now;
        if (batch.SnapshotTick <= World.Tick)
        {
            NoteSnapshotAck(peer, batch.SnapshotTick);   // protocol 50: the ping, before the acknowledgement moves on
            peer.AckedSnapshot = Math.Max(peer.AckedSnapshot, batch.SnapshotTick);
            // That snapshot carried the kills after the ones acknowledged when it was sent, so everything up to its newest has arrived.
            if (peer.SentKills.TryGetValue(peer.AckedSnapshot, out int newest)) peer.AckedKill = Math.Max(peer.AckedKill, newest);
            // N2 F5: Dictionary.Remove during enumeration of its own keys is allowed since .NET Core 3.0 (Remove does not bump the version), so no copy.
            foreach (uint sent in peer.SentKills.Keys)
                if (sent <= peer.AckedSnapshot) peer.SentKills.Remove(sent);
        }
        if (peer.Spectator)
        {
            // Protocol 46: nothing a spectator sends acts on the world (and nothing piles up for it); its newest input carries its camera (MoveX, MoveY, Yaw = x, y, z).
            if (batch.Inputs.Length > 0 && batch.Inputs.MaxBy(i => i.Tick) is var cam) peer.Camera = ClampCamera(new Vector3(cam.MoveX, cam.MoveY, cam.Yaw));
            return;
        }
        foreach (var input in batch.Inputs)
        {
            // Only future ticks matter; anything older was already simulated (with the repeated input).
            if (input.Tick <= World.Tick || input.Tick > World.Tick + _options.MaxInputLead) continue;
            var clean = input.Sanitized();
            // Added content's action key (input bit 13) is kept only when the match runs added content that reads it (docs/added-content.md section 7).
            if ((World.Config.Extras & ContentExtras.ActionKeyUsers) == 0) clean = clean with { Buttons = clean.Buttons & ~InputButtons.ExtraAction };
            // sim/stab-key (protocol 81): Musou Mode's sword keeps its stomp and its T is the shout, so the bit is dropped there (Classic and Musou stay apart).
            if ((World.Config.Extras & ContentExtras.Musou) != 0) clean = clean with { Buttons = clean.Buttons & ~InputButtons.Stab };
            // executions X1: the Execute action (bit 6) reaches the world only in a match with the executions flag (Classic PvP Extended, Warfront); every other match drops it here.
            if ((World.Config.Extras & ContentExtras.Executions) == 0) clean = clean with { Buttons = clean.Buttons & ~InputButtons.Execute };
            // SEC-1 re-review (finding 1): an identical later copy (the client's redundancy resends its history unchanged) keeps the first copy's acknowledgement and
            // arrival, so the rewind it earned is not lost to a lost first copy; a copy whose content differs (view, buttons, anything) is a new input and is stamped
            // now, so a placeholder sent early cannot lend its wait (and its older acknowledgement) to a shot added later.
            if (peer.Inputs.TryGetValue(input.Tick, out var first) && first.Input == clean) continue;
            peer.Inputs[input.Tick] = new BufferedInput(clean, peer.AckedSnapshot, _clock.Now);
            peer.NewestReceived = Math.Max(peer.NewestReceived, input.Tick);
        }
    }

    void StepWorld()
    {
        ApplyPendingBotNames();   // protocol 96 (GameServer.BotStatus.cs): a bot's changed loadout renames it at its respawn
        uint tick = World.Tick + 1;
        World.Step(id =>
        {
            var peer = _peersByPlayer[id];
            // SEC-1 second re-review: no round-trip sample for longer than RewindStallTicks (an honest client gives one per snapshot it receives) decays the
            // round trip the rewind trusts toward 0, so a peer that stops acknowledging cannot keep a raised allowance.
            if (peer.RewindRtt.Samples > 0 && _clock.Now - peer.RewindSampleAt > TimeSpan.FromSeconds((double)RewindStallTicks / World.Config.TickRate)) peer.RewindRtt.Decay();
            if (peer.Inputs.Remove(tick, out var buffered))
            {
                peer.SlackMs = Math.Min(peer.SlackMs, (int)Math.Round((_clock.Now - buffered.Arrival).TotalMilliseconds));   // protocol 65
                peer.LastApplied = buffered.Input; peer.LastAppliedFromClient = tick;
                peer.LastAppliedAck = buffered.Ack;
                peer.LastAppliedWaitMs = CreditedWaitMs((_clock.Now - buffered.Arrival).TotalMilliseconds);
                peer.LastAppliedRewind = RewindAllowanceTicks(peer.RewindRtt, peer.LastAppliedWaitMs);
            }
            else if (_clock.Now - peer.LastHeard > _options.NeutralInputAfter)
                peer.LastApplied = new PlayerInput(tick, 0, 0, peer.LastApplied.Yaw, InputButtons.None);
            else
            {
                peer.SlackMs = Math.Min(peer.SlackMs, -(int)Math.Round(World.Config.TickSeconds * 1000));   // protocol 65: this tick ran without the input
                // A repeated input keeps its view relative to its own tick, so the rewind does not grow while packets are lost.
                var last = peer.LastApplied;
                peer.LastApplied = last with { Tick = tick, ViewTick = last.ViewTick == 0 ? 0 : last.ViewTick + (tick - last.Tick),
                    BodyTick = last.BodyTick == 0 ? 0 : last.BodyTick + (tick - last.Tick) };   // protocol 43: the bodies too
                // SEC-1: it keeps the allowance of the input it repeats (its view moves on with the tick); since the second re-review lowered when the round trip
                // the rewind trusts falls (a stall decays it), so repeating one input cannot hold a raised allowance either.
                if (peer.LastAppliedRewind >= 0) peer.LastAppliedRewind = Math.Min(peer.LastAppliedRewind, RewindAllowanceTicks(peer.RewindRtt, peer.LastAppliedWaitMs));
            }
            if (peer.Bot && (World.DevFlags & DevToolsFlags.FreezeBots) != 0) return new PlayerInput(tick, 0, 0, peer.LastApplied.Yaw, InputButtons.None);   // protocol 80: the developer tools' frozen bots (flags are set only on a loopback-only --dev-tools server)
            var applied = WithBoundedBody(WithBoundedView(peer.LastApplied, BoundedViewTick(peer, peer.LastApplied.ViewTick)), peer.LastAppliedAck, BodySlack);
            AppliedInputHookForTests?.Invoke(id, applied);
            return applied;
        });
        if (World.DevFlags != DevToolsFlags.None) World.ApplyDevTools();   // protocol 80: infinite ammunition and jump-pack power (DevTools.cs)
        SeizeOwnersAid();   // death screen M3b test aid SM_SEIZE_OWNERS (loopback only; GameServer.SeizeOwnersAid.cs)
        // N2 F5: removing the enumerated key from a Dictionary inside its own key loop is allowed since .NET Core 3.0 (Remove does not invalidate the enumerator); an Add here would not be.
        foreach (var peer in _peersByPlayer.Values)
            foreach (uint pending in peer.Inputs.Keys)
                if (pending <= World.Tick) peer.Inputs.Remove(pending);
        CountHits();
        PromoteAppearances();   // protocol 22: respawned players take their pending appearance
        // Ray and cone shots for the next snapshots' shot records (protocol 16); projectiles travel as projectile records.
        foreach (var shot in World.LastShots) if (shot.Projectile == 0) _pendingShots.Add(shot);
        if (_pendingShots.Count > MaxPendingShots) _pendingShots.RemoveRange(0, _pendingShots.Count - MaxPendingShots);
        NotePickups();   // fidelity gap 1 (GameServer.Pickups.cs)
        KeepThrownDetonationsTick();   // grenade-reliability-1214: thrown detonations stay on the wire longer (GameServer.GrenadeWire.cs)
        Stepped?.Invoke(World);
    }

    /// <summary>Shots fired since the last snapshots were sent (each goes out once; protocol 16).</summary>
    readonly List<ShotEvent> _pendingShots = new();
    /// <summary>A bound on <see cref="_pendingShots"/> (the oldest go first); far above what 16 players fire between snapshots.</summary>
    const int MaxPendingShots = 256;

    /// <summary>
    /// The shot records for one recipient (protocol 16): every ray or cone shot in <paramref name="shots"/> but the recipient's
    /// own (its client draws those from its own prediction), nearest first by the distance from <paramref name="viewer"/> to the
    /// shot's line (origin to end), then newest first (ours: the original's relevance rules are not known), at most
    /// <see cref="Protocol.MaxSnapshotShots"/>. The writer keeps as many of the first ones as fit the packet; the rest are not
    /// sent again (a lost snapshot loses its shots: they are only effects). A shot that went nowhere (end at its origin and
    /// no hit: a stage that fires nothing hit-scan) is left out.
    /// </summary>
    public static ShotView[] ShotsFor(IReadOnlyList<ShotEvent> shots, int recipient, Vector3 viewer, uint snapshotTick) =>
        shots.Count == 0 ? [] : shots.Where(s => s.Projectile == 0 && s.Shooter != recipient && (s.Hit != ShotHit.None || s.End != s.Origin))
            .OrderBy(s => DistanceToSegment(viewer, s.Origin, s.End)).ThenByDescending(s => s.Tick).ThenBy(s => s.Shooter)
            .Take(Protocol.MaxSnapshotShots)
            .Select(s => new ShotView(s.Shooter, s.Weapon, s.Stage, s.Hit, s.Surface, s.End, (int)Math.Min(snapshotTick - Math.Min(s.Tick, snapshotTick), (uint)Protocol.MaxShotAge), s.Armoured))
            .ToArray();

    static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        float lengthSquared = ab.LengthSquared();
        float t = lengthSquared > 1e-12f ? Math.Clamp(Vector3.Dot(p - a, ab) / lengthSquared, 0f, 1f) : 0f;
        float d = Vector3.Distance(p, a + ab * t);
        return float.IsFinite(d) ? d : float.MaxValue;
    }

    /// <summary>
    /// Adds this tick's hits (<see cref="World.LastHits"/>) to each shooter's running totals (protocol 12): self damage is not
    /// counted; the latest hit names the victim and its health and shield at the end of the tick.
    /// </summary>
    void CountHits()
    {
        foreach (var h in World.LastHits)
        {
            if (h.Shooter == h.Target || !_peersByPlayer.TryGetValue(h.Shooter, out var peer) || peer.Spectator) continue;
            peer.HitCount++;
            peer.ShieldDealt += h.ShieldDamage; peer.HealthDealt += h.HealthDamage;
            if (h.Killed) peer.KillCount++;
            peer.LastVictim = h.Target is >= 0 and <= ushort.MaxValue ? h.Target : 0;
            peer.LastFlags = (h.Zone == HitZone.Head ? HitFlags.Head : 0) | (h.Killed ? HitFlags.Killed : 0) | (h.Melee ? HitFlags.Melee : 0) | (h.Splash ? HitFlags.Splash : 0)
                | (h.Armoured ? HitFlags.Armoured : 0);
            var victim = World.Players.TryGetValue(h.Target, out var v) ? v : default;
            var body = Loadouts.Body(World.Config, victim);   // M43: the victim's perks (Iron Halo: a 150 shield is full)
            peer.VictimHealth = victim.Alive && body.HealthMax > 0f ? Math.Clamp(victim.Health / body.HealthMax, 0f, 1f) : 0f;
            peer.VictimShield = victim.Alive && body.ShieldMax > 0f ? Math.Clamp(victim.Shield / body.ShieldMax, 0f, 1f) : 0f;
        }
    }

    /// <summary>Raised after every world tick (its shots, hits and detonations are in <see cref="World.LastShots"/> and the like).</summary>
    public event Action<World>? Stepped;

    /// <summary>
    /// The projectile records for one recipient, at most <see cref="Protocol.MaxSnapshotProjectiles"/>: recent detonations
    /// first (newest first), then projectiles nearest to the recipient's player (ours: the original's relevance rules are
    /// not known). Ids travel modulo 65536 and a snapshot may list each once: a record whose 16-bit id is already listed
    /// is left out (a projectile that detonated travels only as its detonation).
    /// </summary>
    public static ProjectileView[] ProjectilesFor(World world, Vector3 viewer) => ProjectilesFor(world.Projectiles, world.RecentDetonations, viewer);

    /// <summary>As above from explicit lists (projectiles oldest first, detonations oldest first).</summary>
    public static ProjectileView[] ProjectilesFor(IReadOnlyList<ProjectileState> projectiles, IReadOnlyList<DetonationEvent> detonations, Vector3 viewer) =>
        ProjectilesFor(projectiles, detonations, viewer, 0, null);

    /// <summary>
    /// grenade-reliability-1214 (review R1): as above, but with a thrown detonation kept on the wire past the simulation's memory (<see cref="WireDetonations"/>) a kept one no longer pushes a nearby
    /// live grenade out of the record cap. The order: detonations of the last <see cref="World.DetonationMemoryTicks"/> ticks before <paramref name="tick"/> (newest first, as before); then live
    /// projectiles <paramref name="nearReach"/> names near (its reach in metres, 0: not), nearest first; then the older kept detonations (newest first); then every other projectile, nearest first.
    /// <paramref name="nearReach"/> null: the order of before (every detonation first).
    /// </summary>
    public static ProjectileView[] ProjectilesFor(IReadOnlyList<ProjectileState> projectiles, IReadOnlyList<DetonationEvent> detonations, Vector3 viewer, uint tick, Func<ProjectileState, float>? nearReach)
    {
        if (projectiles.Count == 0 && detonations.Count == 0) return [];
        var views = new List<ProjectileView>(Protocol.MaxSnapshotProjectiles);
        var listed = new HashSet<int>();
        bool Fresh(DetonationEvent d) => nearReach is null || tick - d.Tick < World.DetonationMemoryTicks;
        void AddDetonations(bool fresh)
        {
            for (int i = detonations.Count - 1; i >= 0 && views.Count < Protocol.MaxSnapshotProjectiles; i--)
            {
                var d = detonations[i];
                if (Fresh(d) != fresh || listed.Contains(d.Projectile & 0xFFFF)) continue;
                listed.Add(d.Projectile & 0xFFFF);
                views.Add(new ProjectileView(d.Projectile & 0xFFFF, d.Weapon, d.Stage, d.Position, ProjectileFlags.Detonated | (d.Thrown ? ProjectileFlags.Thrown : 0) | (d.Thrown && d.Upgraded ? ProjectileFlags.Upgraded : 0)));
            }
        }
        void AddProjectile(ProjectileState q)
        {
            if (views.Count >= Protocol.MaxSnapshotProjectiles || !listed.Add(q.Id & 0xFFFF)) return;
            var flags = q.Motion switch { ProjectileMotion.Stuck => ProjectileFlags.Stuck, ProjectileMotion.Attached => ProjectileFlags.Attached, _ => ProjectileFlags.None };
            views.Add(new ProjectileView(q.Id & 0xFFFF, q.Weapon, q.Stage, q.Position, flags | (q.Thrown ? ProjectileFlags.Thrown : 0) | (q.Thrown && q.Upgraded ? ProjectileFlags.Upgraded : 0)));
        }
        AddDetonations(fresh: true);
        if (views.Count == Protocol.MaxSnapshotProjectiles) return views.ToArray();
        var byDistance = projectiles.Count == 0 ? [] : projectiles.OrderBy(q => Vector3.DistanceSquared(q.Position, viewer)).ThenBy(q => q.Id).ToList();
        if (nearReach is not null)
            foreach (var q in byDistance)
            {
                float reach = nearReach(q);
                if (reach > 0f && Vector3.Distance(q.Position, viewer) <= reach) AddProjectile(q);
            }
        if (nearReach is not null) AddDetonations(fresh: false);
        foreach (var q in byDistance) AddProjectile(q);
        return views.ToArray();
    }

    /// <summary>
    /// Lag compensation trusts the client's view tick only as far back as the snapshot it had acknowledged when the
    /// input arrived allows: that snapshot minus the interpolation delay and 4 ticks. 0 (not set, or no snapshot yet)
    /// means no rewind.
    /// A client could fake lag by acknowledging late; <see cref="SimConfig.MaxRewindTicks"/> caps that, and since SEC-1 (protocol 98) the measured round trip
    /// bounds it too (<see cref="RewindAllowanceTicks"/>; <c>--old-rewind-bound</c> restores the acknowledgement-only bound). (Describes <see cref="BoundedViewTick"/>.)
    /// </summary>
    /// <summary>
    /// fix/hitboxes (protocol 37): an input with its view tick replaced by the bounded one; the fraction belongs to the tick the client named, so a moved
    /// view tick drops it (0).
    /// </summary>
    public static PlayerInput WithBoundedView(PlayerInput input, uint bounded) =>
        input with { ViewTick = bounded, ViewFraction = bounded == input.ViewTick ? input.ViewFraction : 0f };

    /// <summary>
    /// sim/player-collision (protocol 43): an input's body tick no older than the snapshot its batch acknowledged (<paramref name="ack"/>) less
    /// <paramref name="slack"/> ticks (raised to that bound when older; an honest client names the snapshot it acknowledges, a later copy of a lost
    /// input at most a few ticks newer), so a client cannot collide with an old world to walk into players. 0 (none) and an unknown ack stay.
    /// </summary>
    public static PlayerInput WithBoundedBody(PlayerInput input, uint ack, uint slack) =>
        input.BodyTick == 0 || ack == 0 || (long)input.BodyTick >= (long)ack - slack ? input : input with { BodyTick = (uint)Math.Max(1L, (long)ack - slack) };

    /// <summary>The body tick's slack behind the acknowledged snapshot: the view's (the longest interpolation delay and 4 ticks).</summary>
    uint BodySlack => (uint)Math.Ceiling(_options.MaxInterpolationDelay.TotalSeconds * World.Config.TickRate) + 4;

    uint BoundedViewTick(Peer peer, uint viewTick)
    {
        if (viewTick == 0 || peer.LastAppliedAck == 0) return World.Tick + 1;
        // 4 ticks of slack: 2 for timing, 2 for an input whose first copies were lost (a later copy carries a newer ack).
        long slack = (long)Math.Ceiling(_options.MaxInterpolationDelay.TotalSeconds * World.Config.TickRate) + 4;
        long floor = Math.Max(0L, (long)peer.LastAppliedAck - slack);
        // SEC-1 (S2): and no further back than the measured round trip allows, so a stalled acknowledgement cannot fake lag behind a low ping.
        if (_options.RttRewindBound && peer.LastAppliedRewind >= 0) floor = Math.Max(floor, (long)World.Tick + 1 - peer.LastAppliedRewind);
        return (uint)Math.Max(viewTick, floor);
    }

    /// <summary>SEC-1 (ours): ticks of rewind margin beyond the round trip, the input's wait and the interpolation delay: 1 for tick rounding, 1 for a batch that still acknowledges the snapshot before, 2 for jitter.</summary>
    internal const int RewindMarginTicks = 4;

    /// <summary>
    /// SEC-1 second re-review (ours): how far (ticks) one round-trip sample may lie above the rewind's estimate before it is smoothed (<see cref="RewindRttEstimator"/>):
    /// 2 ticks (66.7 ms at 30 Hz), so one sample moves the estimate by at most 8.3 ms and a late first one sets it to at most 66.7 ms.
    /// </summary>
    internal const int RewindSpikeTicks = 2;

    /// <summary>SEC-1 second re-review (ours): server ticks without a round-trip sample after which the rewind's estimate decays toward 0 by 1/8 a tick (15: 500 ms at 30 Hz; an honest client gives one per snapshot it receives, 10 to 30 a second).</summary>
    internal const int RewindStallTicks = 15;

    /// <summary>SEC-1 second re-review (ours): the most of an input's wait on the server (ticks) the allowance credits (8: 267 ms at 30 Hz; the honest client steers its wait to about 1.5 ticks on a clean link and up to about 8 with 10 % loss, see spec "Rewind wait credit").</summary>
    internal const int RewindWaitTicks = 8;

    /// <summary>The wait (ms) the allowance credits an input that waited <paramref name="waitMs"/>: 0..<see cref="RewindWaitTicks"/> ticks.</summary>
    double CreditedWaitMs(double waitMs) => double.IsFinite(waitMs) ? Math.Clamp(waitMs, 0.0, RewindWaitTicks * 1000.0 / World.Config.TickRate) : 0.0;

    /// <summary>
    /// SEC-1 (S2 of the hardening review; ours): the furthest a shot may rewind (ticks back from the tick its input runs in) given the round trip the rewind trusts
    /// (<paramref name="rtt"/>: each sample clamped and smoothed, decayed during a stall; 0 before the first) and how long the input waited on the server
    /// (<paramref name="waitMs"/>, credited up to <see cref="RewindWaitTicks"/>): an honest client's view at that tick is its newest snapshot (sent one round trip
    /// and the wait before) less its interpolation delay (at most <see cref="ServerOptions.MaxInterpolationDelay"/>), plus <see cref="RewindMarginTicks"/>.
    /// <see cref="SmSim.SimConfig.MaxRewindTicks"/> still caps the result in the world.
    /// </summary>
    internal int RewindAllowanceTicks(RewindRttEstimator rtt, double waitMs)
    {
        double ms = rtt.Ms + CreditedWaitMs(waitMs);
        int interpolation = (int)Math.Ceiling(_options.MaxInterpolationDelay.TotalSeconds * World.Config.TickRate);
        return (int)Math.Ceiling(ms * World.Config.TickRate / 1000.0) + interpolation + RewindMarginTicks;
    }

    void SendSnapshots()
    {
        // Hardening: a recipient whose snapshot fails is dropped alone (after the loop), and the shots always clear.
        List<(int Connection, Peer Peer, Exception Error)>? failed = null;
        try
        {
            if (_peers.Count == 0) return;
            var players = World.Players.Values.ToArray();
            // N2 F3: the shared encodings are only shortcuts; one that throws is logged and this tick's recipients each build their own (no recipient is dropped for it).
            var prepared = _peers.Count > 1 && players.Length is > 0 and <= Protocol.MaxMatchPlayers
                ? SharedOrNull("snapshot shared records", () => { PrepareHookForTests?.Invoke(); return Protocol.PrepareSnapshotPlayers(players); }) : null;
            // With at most one live projectile, distance cannot affect the ordering (unless kept grenade detonations are listed: then a near grenade ranks above them per recipient, review R1).
            var sharedProjectiles = World.Projectiles.Count <= 1 && _keptDetonations.Count == 0 ? SharedOrNull("snapshot shared projectiles", () => WireProjectilesFor(Vector3.Zero)) : null;
            var match = MatchOf(World, PickedMap is not null);
            var points = PointsOf(World);
            foreach (var (connection, peer) in _peers)
                try { SendSnapshotTo(connection, peer, players, prepared, sharedProjectiles, match, points); }
                catch (Exception e) when (Recoverable(e)) { (failed ??= []).Add((connection, peer, e)); }
        }
        finally { _pendingShots.Clear(); }
        foreach (var (connection, peer, error) in failed ?? []) OnRecipientFault(connection, peer, "snapshot", error);
    }

    /// <summary>N2 F3: a shared part of this tick's snapshots, or null (each recipient then builds its own) when making it threw (logged, throttled, as <see cref="Guard"/>).</summary>
    T? SharedOrNull<T>(string what, Func<T> make) where T : class
    {
        try { return make(); }
        catch (Exception e) when (Recoverable(e))
        {
            Faults++;
            if (ShouldNoteFault())
                Note($"tick {World.Tick}: {what} failed, each recipient builds its own: " + (Faults <= 5 ? e.ToString() : $"{e.GetType().Name}: {e.Message}") + Unreported());
            return null;
        }
    }

    void SendSnapshotTo(int connection, Peer peer, PlayerState[] players, Protocol.PreparedSnapshotPlayers? prepared,
        ProjectileView[]? sharedProjectiles, MatchView match, ControlPointView[] points)
    {
        SnapshotHookForTests?.Invoke(peer.PlayerId);
        // Per recipient: its own player in full, everyone else slim (no enemy health, ammunition or reload windows).
        int lead = peer.NewestReceived == 0 ? Protocol.NoLead : (int)((long)peer.NewestReceived - World.Tick);
        var viewer = World.Players.TryGetValue(peer.PlayerId, out var self) ? self.Position : peer.Camera ?? Vector3.Zero;   // protocol 46: a spectator's is its camera
        var kills = KillsFor(World, peer.AckedKill);
        if (kills.Length > 0) peer.SentKills[World.Tick] = kills[^1].Sequence;
        while (peer.SentKills.Count > 256) peer.SentKills.Remove(peer.SentKills.Keys.Min());
        NoteSnapshotSent(peer, World.Tick);   // protocol 50: the ping's send time
        int slack = peer.SlackMs == int.MaxValue ? Protocol.NoSlack : peer.SlackMs;   // protocol 65
        peer.SlackMs = int.MaxValue;
        var records = players;
        int lean = 0;
        ExtrasSnapshotRecords(peer.PlayerId, viewer, points.Length, ref records, ref lean);   // EXTRAS-HOOK (protocol 94): Warfront picks and orders its players for this recipient and sends its AI Marines lean
        var snapshot = new Snapshot(World.Tick, peer.LastAppliedFromClient, lead, records, Self: peer.PlayerId,
            Projectiles: sharedProjectiles ?? WireProjectilesFor(viewer), Match: match, Kills: kills, Points: points, Hits: peer.Spectator ? null : peer.Hits,
            Shots: ShotsFor(_pendingShots, peer.PlayerId, viewer, World.Tick), InputSlack: slack, Lean: lean);
        _transport.Send(connection, Protocol.WriteSnapshot(snapshot, prepared));
        if (kills.Length != 0 || peer.KillInfoTail.Count != 0) SendKillInfos(connection, peer);   // protocol 96: the victim's killer at the kill tick, with each snapshot carrying the entry and 3 more after its acknowledgement (GameServer.KillInfo.cs)
        if (World.RecentRewards.Count != 0) SendRewardsTo(connection, peer);   // W4b, protocol 98: the recipient's server rewards while recent (GameServer.Rewards.cs)
    }

    /// <summary>
    /// Hook for added content (protocol 94): may reorder <paramref name="records"/> (a new array; the one passed is every recipient's) for the recipient <paramref name="self"/> seeing from
    /// <paramref name="viewer"/> (the snapshot carries <paramref name="points"/> control points), leave some out, and send the last <paramref name="lean"/> of them as lean records
    /// (<see cref="Snapshot.Lean"/>). The snapshot writer still leaves out the last records past its budget. Implemented in an <c>Extras/</c> folder; returns at once unless its feature runs.
    /// </summary>
    partial void ExtrasSnapshotRecords(int self, Vector3 viewer, int points, ref PlayerState[] records, ref int lean);

    /// <summary>Hook for added content (protocol 94): the scoreboard rank of player <paramref name="id"/> (0, the default, first; rows sort by rank, then id, and the writer leaves out the last rows past one packet). Returns at once unless its feature runs.</summary>
    partial void ExtrasScoreRank(int id, ref int rank);

    int ScoreRank(int id)
    {
        int rank = 0;
        ExtrasScoreRank(id, ref rank);   // EXTRAS-HOOK (protocol 94): Warfront's drop pod Marines last
        return rank;
    }

    /// <summary>The match block every snapshot carries.</summary>
    public static MatchView MatchOf(World world, bool mapPicked = false) =>
        new(MatchFlowWire.ToWire(world.State), world.Winner, world.TicksLeft, world.ScoreOf(Team.SpaceMarines), world.ScoreOf(Team.Chaos), world.Rules?.Mode ?? GameMode.Annihilation, world.State == MatchState.Ended && world.Rules is { } rules && (rules.RotatesAfterMatch || mapPicked));

    /// <summary>Every control point's state (protocol 11): in Seize Ground only (Annihilation and free-for-all send none).</summary>
    public static ControlPointView[] PointsOf(World world) => world.Rules is { Mode: GameMode.SeizeGround }
        ? world.Points.Select((p, i) => new ControlPointView(p.Owner, p.Side, world.ProgressOf(i), p.Contested)).ToArray()
        : [];

    /// <summary>Seize Ground's rules and point layout for the scoreboard (null outside Seize Ground).</summary>
    public static SeizeGroundInfo? SeizeOf(World world) => world.Rules is { Mode: GameMode.SeizeGround } r
        ? new SeizeGroundInfo(r.CaptureTime, r.NeutraliseTime, r.PointScore, r.ScoreInterval,
            world.ControlPoints.Select(p => new ControlPointInfo(p.Name, p.Center, p.Radius, p.HalfHeight)).ToArray())
        : null;

    /// <summary>
    /// The kill feed for a snapshot to a client that has received every death up to <paramref name="acked"/>: the oldest
    /// later ones in <see cref="World.KillLog"/>, at most <see cref="Protocol.MaxSnapshotKills"/>, oldest first. They repeat
    /// until a snapshot carrying them is acknowledged, so no death is skipped however many happen at once (ours).
    /// </summary>
    public static KillView[] KillsFor(World world, int acked)
    {
        var log = world.KillLog;
        if (log.Count == 0) return [];
        int last = log[^1].Sequence;
        // Oldest first, except across a signed sequence wrap: the full comparison below still handles that window.
        if (last <= acked && log[0].Sequence <= last) return [];
        return log.Where(k => k.Sequence > acked).Take(Protocol.MaxSnapshotKills)
            .Select(k => new KillView(k.Sequence & 0xFFFF, k.Killer, k.Victim, k.Cause, k.Index, k.Direction, k.Headshot)).ToArray();   // protocol 64: the headshot
    }

    /// <summary>The scoreboard every client gets: the rules and each player's side, class, kills and deaths (by id), and its ping (protocol 50).</summary>
    public Scoreboard ScoreboardOf() => new(World.Tick, World.Rules is not null, World.Rules?.ScoreLimit ?? 0, World.Rules?.TimeLimit ?? 0f, World.Rules?.FriendlyFire ?? true,
        World.Players.Values.OrderBy(p => ScoreRank(p.PlayerId)).ThenBy(p => p.PlayerId).Select(p =>
        {
            var s = World.Scores.GetValueOrDefault(p.PlayerId);
            var peer = PeerOf(p.PlayerId);
            string name = peer?.Name ?? "";
            ExtrasPlayerName(p.PlayerId, ref name);   // EXTRAS-HOOK: the name of a player without a peer (Musou Mode's AI Marines)
            return new ScoreEntry(p.PlayerId, p.Team, p.Class, s.Kills, s.Deaths, peer is not null ? peer.Appearance.Version : PeerlessLook(p.PlayerId)?.Version ?? 0,
                Loadouts.EquipmentIndex(World.Config, p),   // protocol 40 (perks/inert-2)
                name,                                      // protocol 41 (names/bot-lore)
                peer?.Rtt.Ms ?? -1,                        // protocol 50 (net/scoreboard-ping): -1 not measured yet
                World.ClassicPvp && World.CarriesHomer(p.PlayerId),   // protocol 58 (fix/pvp-deploy-spawn): a classic PvP spawn choice for its allies
                s.Headshots, s.Assists,                    // protocol 64 (headshot medal, scoreboard)
                peer is { Bot: true } ? peer.SkillStep : 0,   // protocol 96: a bot's skill step (humans none)
                s.Captures, s.Uncaptures, s.Defends);      // protocol 98 (W4b): Seize Ground captures, uncaptures and defends (data only, no column yet)
        }).ToArray(), SeizeOf(World),
        Spectators: _peers.Values.Where(p => p.Spectator).OrderBy(p => p.PlayerId).Take(Protocol.MaxSpectators).Select(p => new SpectatorEntry(p.PlayerId, p.Name)).ToArray() is { Length: > 0 } listed ? listed : null);   // protocol 46

    /// <summary>
    /// The most players (spectators aside) this match admits: <see cref="ServerOptions.MaxPlayers"/>, which added content may lower (<see cref="ExtrasPlayerCap"/>; Musou Mode: 4, the owner's
    /// co-op of 2026-11-06). A faithful or Extended match keeps <see cref="ServerOptions.MaxPlayers"/>.
    /// </summary>
    /// <summary>Snapshots a second to every client (net/responsive: <see cref="ServerOptions.SnapshotRate"/>).</summary>
    public int SnapshotRate => Math.Clamp(_options.SnapshotRate, ServerOptions.MinSnapshotRate, 30);   // the rate the schedule uses (codebase fix 5)

    public int PlayerCap
    {
        get
        {
            int cap = _options.MaxPlayers;
            if (World.Rules is { MaxPerSide: < 8 } rules) cap = Math.Min(cap, 2 * rules.MaxPerSide);   // host rules M1: players per side (8v8 leaves the cap as it was)
            if (World.Config.Extras != ContentExtras.None) ExtrasPlayerCap(ref cap);   // EXTRAS-HOOK: added content's player cap (Musou Mode: 4)
            return cap;
        }
    }

    /// <summary>Hook for added content: may lower <paramref name="cap"/>, the players a match admits. Implemented in an <c>Extras/</c> folder; returns at once unless its feature runs.</summary>
    partial void ExtrasPlayerCap(ref int cap);

    /// <summary>Hook for added content: the scoreboard name of player <paramref name="id"/> ("" reads as P&lt;id&gt;). Implemented in an <c>Extras/</c> folder; returns at once unless its feature runs.</summary>
    partial void ExtrasPlayerName(int id, ref string name);

    void SendScoreboards()
    {
        if (_peers.Count == 0) return;
        RefreshBotNames();   // names/bot-lore: a bot whose race changed takes a name of its new race
        RefreshLoadoutBotNames();   // protocol 96: a loadout bot moved to the other side takes that side's name
        var board = ScoreboardOf();
        var packet = Protocol.Write(board);
        NoteSpectatorsLeftOff(board, packet);
        foreach (var connection in _peers.Keys) _transport.Send(connection, packet);
    }

    /// <summary>
    /// Batch 8 (W4b re-review): spectators the packet budget left off the scoreboard (<c>Protocol.ScoreboardLayout</c> lists the spectators that fit after a match's rows; nothing on the wire says
    /// "and N more"). No behaviour change: counted in <see cref="ScoreboardSpectatorsLeftOff"/> (each time a board leaves one off) and logged once per spectator while it stays connected.
    /// </summary>
    public int ScoreboardSpectatorsLeftOff { get; private set; }

    readonly HashSet<int> _spectatorsLeftOffLogged = new();

    internal void NoteSpectatorsLeftOff(Scoreboard board, byte[] packet)   // internal: the test feeds it the fullest board
    {
        if (board.Spectators is not { Length: > 0 } wanted) { _spectatorsLeftOffLogged.Clear(); return; }
        int listed = Protocol.Read(packet) is Scoreboard written ? written.Spectators?.Length ?? 0 : wanted.Length;
        _spectatorsLeftOffLogged.RemoveWhere(id => !Array.Exists(wanted, e => e.PlayerId == id));   // gone, or no longer a spectator: logged again if it comes back
        for (int k = listed; k < wanted.Length; k++)
        {
            ScoreboardSpectatorsLeftOff++;
            if (_spectatorsLeftOffLogged.Add(wanted[k].PlayerId))
                Log?.Invoke($"scoreboard: spectator {wanted[k].PlayerId} left off the board (the packet budget holds {listed} of {wanted.Length} spectators after the match's rows; logged once per spectator)");
        }
    }
}

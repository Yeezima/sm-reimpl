using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using SmSim;

namespace SmNet;

/// <summary>Why a join was refused. <see cref="RulesUnreadable"/> (host rules review F2) is the client's own: a server never sends it (the client refuses a Challenge whose rules it cannot read).
/// <see cref="Kicked"/> (protocol 97, devtools-bot-controls): the developer tools removed this player (a bot) from the match; a client takes it while connected too, and a bot quits instead of reconnecting.</summary>
public enum RejectReason : byte { ProtocolMismatch = 1, ContentMismatch = 2, ConfigMismatch = 3, ServerFull = 4, MapMismatch = 5, RulesUnreadable = 6, Kicked = 7 }

public abstract record Message;
/// <summary>
/// Client → server, resent until answered. Carries everything needed to refuse an incompatible client.
/// <paramref name="SentMs"/> is the client's clock when sent (echoed back for the round trip); <paramref name="Cookie"/> is
/// 0 at first and then the value from the server's <see cref="Challenge"/>, which proves the client receives at its address.
/// <paramref name="MapHash"/> is the collision hash of the map the Challenge named, loaded from the client's install (0 for none).
/// <paramref name="RequestedClass"/> is the class to play (index into <see cref="SimConfig.Classes"/>), or
/// <see cref="Protocol.ServerDefaultClass"/> for the server's default; the server replaces an invalid one with its default.
/// <paramref name="RequestedPrimary"/>, <paramref name="RequestedPistol"/> and <paramref name="RequestedMelee"/> index the
/// class's choice lists (<see cref="Loadouts.Choices"/>, <see cref="ClassLoadout.MeleeChoices"/>); <see cref="Protocol.DefaultChoice"/>
/// or an index out of range gets the class default. <paramref name="RequestedEquipment"/> (protocol 8) indexes the class's
/// <see cref="ClassLoadout.EquipmentChoices"/> the same way. <paramref name="RequestedSide"/> (protocol 10) asks for a side
/// (<see cref="Team"/>: 0 any, 1 Space Marines, 2 Chaos; anything else reads as any): the server moves the player to that
/// side's class of the same role, unless the side is fuller than the other (<see cref="World.AssignClass"/>); a class without a side (the
/// Ork Boy, protocol 28) keeps its class and joins that side under the same rule (<see cref="World.AssignSide"/>; no request: the smaller side).
/// Protocol 22 (custom classes): <paramref name="RequestedPerk1"/> and <paramref name="RequestedPerk2"/> index the class's
/// <see cref="ClassLoadout.PerkChoices"/> (<see cref="Protocol.DefaultChoice"/>: perk 1 the class default perk, perk 2 none), and the
/// player's two appearances (<paramref name="SpaceMarineAppearance"/>, <paramref name="ChaosAppearance"/>; the server uses the one of
/// the side it puts the player on). 175 bytes. Protocol 28 (Ork O5): <paramref name="OrkLook"/>, the look an Ork wears (0..4, <see cref="Races.OrkLooks"/>;
/// <see cref="Races.OrkLookAutomatic"/> or any other value: automatic, by player id), used while the player plays the Ork Boy; 176 bytes.
/// </summary>
public sealed record Hello(ushort ProtocolVersion, ulong ContentFingerprint, ulong ConfigHash, uint Nonce, uint SentMs = 0, ulong Cookie = 0, ulong MapHash = 0,
    byte RequestedClass = Protocol.ServerDefaultClass, byte RequestedPrimary = Protocol.DefaultChoice, byte RequestedPistol = Protocol.DefaultChoice,
    byte RequestedMelee = Protocol.DefaultChoice, byte RequestedEquipment = Protocol.DefaultChoice, byte RequestedSide = 0,
    byte RequestedPerk1 = Protocol.DefaultChoice, byte RequestedPerk2 = Protocol.DefaultChoice,
    AppearanceCode SpaceMarineAppearance = default, AppearanceCode ChaosAppearance = default, byte OrkLook = Races.OrkLookAutomatic, byte Flags = 0,
    byte RequestedSecond = Protocol.DefaultChoice, string Nickname = "") : Message
{
    /// <summary>Protocol 99 (batch 11, the nickname; ours): the name the player typed in Options, Interface (<see cref="PlayerNames.Sanitise"/>d on both sides; "" for none: the player shows as
    /// "P&lt;id&gt;"). It travels as a length byte and a fixed field of <see cref="PlayerNames.MaxLength"/> bytes (zero-padded), so every Hello has one size (<see cref="Protocol.HelloBytes"/>) and a
    /// Challenge never outgrows it. The server gives it to a human player at the join; a test bot (<see cref="BotFlag"/>) and a spectator keep the server's names.</summary>
    public string Nickname { get; init; } = PlayerNames.Sanitise(Nickname);

    /// <summary>Protocol 37 (test aid): the client is a test bot (<c>client.cmd --bot</c>); the server's <c>--bot-damage-scale</c> applies to it. Self-declared:
    /// it can only lower the damage its own sender deals.</summary>
    public const byte BotFlag = 1;
    /// <summary>Whether <see cref="Flags"/> marks a test bot.</summary>
    public bool Bot => (Flags & BotFlag) != 0;

    /// <summary>Protocol 46 (ours; observer tooling, docs/changes-from-original.md): the client joins as a spectator (<c>client.cmd --observe</c>): the server gives it no player,
    /// team, score or body, sends it the snapshots of everyone and lists it as a spectator. Self-declared and harmless: a spectator can neither act nor be acted on.</summary>
    public const byte SpectatorFlag = 2;
    /// <summary>Whether <see cref="Flags"/> marks a spectator (protocol 46).</summary>
    public bool Spectator => (Flags & SpectatorFlag) != 0;

    /// <summary>The requested class and choices as a <see cref="LoadoutChoice"/> (255 bytes as -1, the default).</summary>
    public LoadoutChoice Loadout => new(Protocol.FromChoice(RequestedClass), Protocol.FromChoice(RequestedPrimary), Protocol.FromChoice(RequestedPistol),
        Protocol.FromChoice(RequestedMelee), Protocol.FromChoice(RequestedEquipment), Protocol.FromChoice(RequestedPerk1), Protocol.FromChoice(RequestedPerk2), Protocol.FromChoice(RequestedSecond));

    /// <summary>The appearance for a side (<see cref="Team.Chaos"/>: the Chaos one; anything else the Space Marine one).</summary>
    public AppearanceCode AppearanceFor(Team side) => side == Team.Chaos ? ChaosAppearance : SpaceMarineAppearance;

    /// <summary>The appearance for a race (protocol 28): an Ork's is built from <see cref="OrkLook"/> (<see cref="Races.OrkCode"/>).</summary>
    public AppearanceCode AppearanceFor(Race race) => Protocol.CodeFor(race, SpaceMarineAppearance, ChaosAppearance, OrkLook);
}

/// <summary>
/// Client to server (protocol 22, 138 bytes; protocol 28: 139): change the loadout and appearances from the next respawn. Resent (every 250 ms)
/// with the same <paramref name="Sequence"/> until the matching <see cref="SetupAck"/>; the server treats a repeated sequence as the same
/// request (idempotent). <paramref name="Loadout"/>: indices as in the Hello (-1 default; class -1: keep the current class).
/// <paramref name="OrkLook"/> (protocol 28): as in the Hello. A class change to or from the Ork Boy changes the race at the next respawn.
/// </summary>
public sealed record Setup(uint Session, ushort Sequence, LoadoutChoice Loadout, AppearanceCode SpaceMarineAppearance, AppearanceCode ChaosAppearance,
    byte OrkLook = Races.OrkLookAutomatic, byte Flags = 0) : Message
{
    /// <summary>Protocol 58 (fix/pvp-deploy-spawn): the in-match customizer's DEPLOY: in classic PvP a living player dies at once and respawns with this loadout.</summary>
    public const byte DeployNow = 1;
    /// <summary>The flags this protocol knows.</summary>
    public const byte KnownFlags = DeployNow;
    public bool Deploy => (Flags & DeployNow) != 0;

    public AppearanceCode AppearanceFor(Team side) => side == Team.Chaos ? ChaosAppearance : SpaceMarineAppearance;
    /// <summary>The appearance for a race (protocol 28; as <see cref="Hello.AppearanceFor(Race)"/>).</summary>
    public AppearanceCode AppearanceFor(Race race) => Protocol.CodeFor(race, SpaceMarineAppearance, ChaosAppearance, OrkLook);
}

/// <summary>What a <see cref="SetupAck"/> says about the request (protocol 22).</summary>
[Flags]
public enum SetupFlags : byte
{
    None = 0,
    /// <summary>Accepted; applies at the next respawn.</summary>
    Pending = 1,
    /// <summary>The server is pulling the custom emblem from the client (the fallback badge shows until it is verified).</summary>
    EmblemUploading = 2,
    /// <summary>The emblem failed verification or the upload limits; the fallback badge shows.</summary>
    EmblemRejected = 4,
    /// <summary>At least one field was invalid and was set to its default (the resolved choices say which).</summary>
    Defaulted = 8,
    All = Pending | EmblemUploading | EmblemRejected | Defaulted,
}

/// <summary>
/// Server to client (protocol 22, 13 bytes): the answer to the <see cref="Setup"/> with <paramref name="Sequence"/>: the choices as
/// resolved (-1 default; the class mapped to the player's side), flags, and the appearance version the player will have
/// (<see cref="ScoreEntry.AppearanceVersion"/>).
/// </summary>
public sealed record SetupAck(ushort Sequence, LoadoutChoice Loadout, SetupFlags Flags, ushort AppearanceVersion) : Message;

/// <summary>
/// Client to server (protocol 22, 6 to 38 bytes): send me these players' current appearances (at most
/// <see cref="Protocol.MaxAppearanceQuery"/> ids, 1..65535, each once).
/// </summary>
public sealed record AppearanceQuery(uint Session, int[] PlayerIds) : Message;

/// <summary>
/// Server to client (protocol 22, 68 bytes): <paramref name="PlayerId"/>'s appearance <paramref name="Version"/> (a server-wide counter;
/// 0 is the default look) for its race (<see cref="SmSim.Race"/>: 1 Space Marines, 2 Chaos; protocol 28: 3 Orks, whose code names only a look,
/// <see cref="Races.OrkCode"/>). Any other race byte is refused.
/// </summary>
public sealed record Appearance(int PlayerId, ushort Version, Race Race, AppearanceCode Code) : Message;

/// <summary>
/// Either direction (protocol 22, 22 bytes): send me chunk <paramref name="Chunk"/> (0..15) of the blob with this hash
/// (<see cref="BlobTransfer"/>). <paramref name="Session"/> authenticates a client's request; the server sends 0.
/// </summary>
public sealed record BlobRequest(uint Session, EmblemHash Hash, int Chunk) : Message;

/// <summary>
/// Either direction (protocol 22, at most 1049 bytes since protocol 98): chunk <paramref name="Index"/> of <paramref name="Count"/> of the blob with this
/// hash, 1..<see cref="BlobTransfer.ChunkBytes"/> bytes of <paramref name="Data"/>. The receiver verifies the whole blob's hash.
/// <paramref name="Session"/> (protocol 98, SEC-1): authenticates a client's upload chunk as <see cref="BlobRequest.Session"/> does its request; the server sends 0.
/// </summary>
public sealed record BlobChunk(EmblemHash Hash, int Index, int Count, byte[] Data, uint Session = 0) : Message;
/// <summary>
/// Server → client: echo this cookie in the next Hello, and load <paramref name="Map"/> ("" for the flat placeholder ground).
/// The server keeps no state until it comes back. Never larger than a Hello (map names are at most <see cref="Protocol.MaxMapName"/> bytes, the rules blob at most
/// <see cref="RuleSetCodec.MaxBytes"/>). Protocol 96 (host rules M1): <paramref name="Content"/>, the server's content profile (<see cref="ContentExtras"/>; the client
/// names it in a refusal and, from M2, switches to it), and <paramref name="Rules"/>, the match's host rules (<see cref="RuleSetCodec"/>; null reads as
/// <see cref="RuleSet.Default"/>): the client plays by <c>RuleSet.Apply(its config, rules)</c> and hashes that for its Hello.
/// </summary>
public sealed record Challenge(uint Nonce, ulong Cookie, uint EchoSentMs, string Map = "", ContentExtras Content = ContentExtras.None, byte[]? Rules = null) : Message
{
    /// <summary>The rules blob as sent (a default set's 2 bytes when none was given).</summary>
    public byte[] RulesBlob => Rules ?? DefaultRules;
    static readonly byte[] DefaultRules = RuleSetCodec.Encode(RuleSet.Default);

    /// <summary>Equal by value, the rules blob by its bytes (null and the default set's 2 bytes are the same Challenge).</summary>
    public bool Equals(Challenge? other) => other is not null && Nonce == other.Nonce && Cookie == other.Cookie && EchoSentMs == other.EchoSentMs && Map == other.Map
        && Content == other.Content && RulesBlob.AsSpan().SequenceEqual(other.RulesBlob);
    public override int GetHashCode() => HashCode.Combine(Nonce, Cookie, EchoSentMs, Map, Content, RulesBlob.Length);
}
/// <summary>
/// The map a server runs: its name (sent to clients), collision, spawn points, and <paramref name="Hash"/>, which identifies
/// the map's source data (both sides must agree; see <see cref="LoadedMap"/>).
/// </summary>
/// Protocol 11: <paramref name="ControlPoints"/> and <paramref name="StartAreas"/> for Seize Ground (null: none).
/// M22: <paramref name="Blockers"/>, the spawn rooms' blockers (they set the spawn facing; null: <see cref="CollisionWorld.Blockers"/>).
/// Movement takes them from <paramref name="Collision"/> (solid for the other side's players), which the client loads from its
/// own install like the rest of the level; <paramref name="Hash"/> covers the layers they come from.
public sealed record GameMap(string Name, CollisionWorld Collision, IReadOnlyList<SpawnPoint> Spawns, ulong Hash,
    IReadOnlyList<ControlPoint>? ControlPoints = null, IReadOnlyList<StartArea>? StartAreas = null, IReadOnlyList<SpawnBlocker>? Blockers = null)
{
    /// <summary>What added content keeps with a map it composed (Musou Mode: the battlefield's places); null for every other map. Never sent, never hashed.</summary>
    public object? AddedContent { get; init; }
}
/// <summary>What a client's map loader returns: the collision to predict with and the hash the server checks.</summary>
public sealed record LoadedMap(CollisionWorld Collision, ulong Hash);

/// <summary>Polish pass P2: a map load in progress (<see cref="ClientOptions.BeginLoadMap"/>). <see cref="Poll"/> returns false while it runs; true with the map, or with the error, once it is done.</summary>
public interface IMapLoad
{
    bool Poll(out LoadedMap? loaded, out string? error);
}
/// <summary>
/// Server → client. <paramref name="EchoSentMs"/> echoes the Hello's send time, so the client measures the round trip of
/// the Hello actually answered. <paramref name="Session"/> must accompany every input batch.
/// </summary>
public sealed record Welcome(int PlayerId, uint ServerTick, int TickRate, uint Nonce, uint EchoSentMs = 0, uint Session = 0) : Message;
public sealed record Reject(RejectReason Reason, string Detail, uint Nonce) : Message;
/// <summary>Client → server, every tick: the newest inputs, newest first. Older ones repeat so a lost packet costs nothing.</summary>
/// <summary>Inputs plus <paramref name="SnapshotTick"/>, the newest snapshot the client has received (bounds lag compensation).</summary>
public sealed record InputBatch(PlayerInput[] Inputs, uint Session = 0, uint SnapshotTick = 0) : Message;
/// <summary>Client → server when quitting (best effort, sent a few times): remove my player now.</summary>
public sealed record Leave(uint Session) : Message;
/// <summary>
/// Server → client: the world after <paramref name="ServerTick"/>. <paramref name="LastInputTick"/> is the newest input
/// tick from this client the server has applied; <paramref name="InputLead"/> is how many ticks ahead of the server
/// that client's newest received input was (the client steers its lead time with it), or <see cref="Protocol.NoLead"/>
/// before any input has arrived. Snapshots are per recipient: the player whose id is <paramref name="Self"/> (the
/// recipient's own) travels in full; every other player travels slim (<see cref="Protocol.Slim"/>: what is needed to draw
/// and interpolate it, not its health, shield, ammunition or timers). 0: every player slim.
/// <paramref name="Projectiles"/> (protocol 7): projectiles in the world and recent detonations, at most
/// <see cref="Protocol.MaxSnapshotProjectiles"/> (the server picks which); null reads as none.
/// <paramref name="Match"/> (protocol 10): the match state, time and team scores (null is written as no match).
/// <paramref name="Kills"/> (protocol 10): recent deaths for the kill feed, at most <see cref="Protocol.MaxSnapshotKills"/>
/// (a death repeats in the snapshots of <see cref="World.KillMemoryTicks"/> ticks; drop repeats by <see cref="KillView.Sequence"/>).
/// </summary>
/// <paramref name="Points"/> (protocol 11): every control point's state (Seize Ground), at most <see cref="World.MaxControlPoints"/>, in the
/// order of the scoreboard's layout; null reads as none.
/// <paramref name="Hits"/> (protocol 12): the recipient's own hits on others (<see cref="HitView"/>; null is written as all zeros).
/// <paramref name="Shots"/> (protocol 16): other players' hit-scan and cone shots since the previous snapshot, for tracers and
/// impacts (<see cref="ShotView"/>), in priority order: the writer keeps the first ones that fit (at most
/// <see cref="Protocol.MaxSnapshotShots"/>, and only while the snapshot stays within <see cref="Protocol.SnapshotBudget"/>
/// bytes; at least <see cref="Protocol.MinSnapshotShots"/> always fit), and leaves out any whose shooter has no record in
/// <paramref name="Players"/>. Null reads as none.
/// <paramref name="InputSlack"/> (protocol 65, net/responsive): for the recipient's inputs of the ticks run since the previous snapshot, the least time in ms from an
/// input's first arrival to the run of its tick (negative: a tick ran without it, the server repeated the last one), or <see cref="Protocol.NoSlack"/>. Lead and slack
/// travel as 16-bit values (±32767, clamped).
public sealed record Snapshot(uint ServerTick, uint LastInputTick, int InputLead, PlayerState[] Players, int Self = 0, ProjectileView[]? Projectiles = null,
    MatchView? Match = null, KillView[]? Kills = null, ControlPointView[]? Points = null, HitView? Hits = null, ShotView[]? Shots = null, int InputSlack = Protocol.NoSlack, int Lean = 0) : Message;

/// <summary>
/// A shot for effects (protocol 16, 9 bytes): who fired (<paramref name="Shooter"/>, a player id that has a record in the same
/// snapshot), which weapon (index into <see cref="SimConfig.Weapons"/>) and stage (<see cref="Shots"/>: 0 basic, k charge
/// stage k − 1; 0..7), what it hit (<see cref="ShotHit"/>), the surface material id of a world hit (0..14; -1 unknown; always -1
/// for other hits), where it ended (<paramref name="End"/>: the hit point, or the point at the weapon's range when nothing was
/// hit) and how many ticks before the snapshot's tick it was fired (<paramref name="Age"/>, 0..3).
/// On the wire: byte 0 = the shooter's index among the snapshot's player records (bits 0..3) | hit (bits 4..5) | age (bits 6..7);
/// byte 1 = weapon; byte 2 = stage (bits 0..2) | surface (bits 3..6; 15 = unknown) | 0; then the end point relative to the
/// shooter's record position as three signed 16-bit integers in 1/32 m (±1024 m; a longer offset is shortened along its
/// direction). Use <see cref="Protocol.Quantize(ShotView, Vector3)"/> to compare with a received one.
/// <paramref name="Armoured"/> (protocol 22, hit feedback; bit 7 of byte 2): a player hit (Body, Head) struck a raised armour shield
/// (<see cref="ShotEvent.Armoured"/>); always false for other hits.
/// </summary>
public readonly record struct ShotView(int Shooter, int Weapon, int Stage, ShotHit Hit, int Surface, Vector3 End, int Age = 0, bool Armoured = false);

/// <summary>
/// What the recipient's last hit was (protocol 12): head zone, it killed, a melee hit, a blast (splash) hit; protocol 22: the victim's
/// armour shield was up when it landed (<see cref="HitEvent.Armoured"/>).
/// </summary>
[Flags]
public enum HitFlags : byte { None = 0, Head = 1, Killed = 2, Melee = 4, Splash = 8, Armoured = 16, All = Head | Killed | Melee | Splash | Armoured }

/// <summary>
/// The recipient's hits on other players (protocol 12, 12 bytes), as running totals since it joined so a lost snapshot loses
/// nothing: hits (mod 65536), shield and health damage dealt in tenths (mod 65536), kills (mod 256); then the latest hit:
/// victim id (0..65535; 0 none), <see cref="HitFlags"/>, and the victim's health and shield after that tick as fractions of its maximum
/// health and shield (<see cref="Loadouts.Body"/>: the config's values, or as its perks change them since M43) in 1/255 steps. Self damage is not counted.
/// The client turns the change between snapshots into a <see cref="HitReport"/> (<see cref="GameClient.TakeHits"/>).
/// </summary>
public readonly record struct HitView(int Hits, int ShieldTenths, int HealthTenths, int Kills, int LastVictim, HitFlags LastFlags, float VictimHealth, float VictimShield);

/// <summary>
/// The match as snapshots carry it (protocol 10, 9 bytes): state, the winner of an ended match (<see cref="Team.None"/>: a
/// draw), <paramref name="TicksLeft"/> (playing: until the time limit, <see cref="uint.MaxValue"/> for none; ended: until the
/// restart) and the two team scores (0..65535). Protocol 11: the mode in bit 4 of the state byte. Protocol 79: bit 5 = <paramref name="NextMap"/> (an ended match that the server follows with another map of its rotation: clients rejoin).
/// </summary>
public readonly record struct MatchView(MatchState State, Team Winner, uint TicksLeft, int MarineScore, int ChaosScore, GameMode Mode = GameMode.Annihilation, bool NextMap = false);

/// <summary>
/// A control point as snapshots carry it (protocol 11, 2 bytes): owner (None: neutral), the side whose progress counts,
/// whether both sides stand on it, and the progress as a fraction of its phase (owned: hold over the neutralise time;
/// neutral: capture over the capture time) in 1/255 steps.
/// </summary>
public readonly record struct ControlPointView(Team Owner, Team Side, float Progress, bool Contested);

/// <summary>A control point's layout (protocol 11, in the Scoreboard): marker name, centre, radius and half height (metres).</summary>
public readonly record struct ControlPointInfo(string Name, Vector3 Center, float Radius, float HalfHeight);

/// <summary>
/// Seize Ground rules and point layout (protocol 11, in the Scoreboard): capture and neutralise times (s), score per owned
/// point per interval, the interval (s), and the points in snapshot order.
/// </summary>
public sealed record SeizeGroundInfo(float CaptureTime, float NeutraliseTime, int PointScore, float ScoreInterval, ControlPointInfo[] Points);

/// <summary>
/// A kill-feed entry (protocol 10, 8 bytes): <paramref name="Sequence"/> modulo 65536, killer and victim player ids (0..65535;
/// killer 0: none, killer = victim: suicide), the cause and its index (<see cref="KillCause"/>; -1 none).
/// <paramref name="Direction"/> (protocol 15, one more byte): the killing hit's push for the victim's ragdoll
/// (<see cref="KillEvent.Direction"/>; unit, world space, zero: none), as yaw in 256 steps (the simulation's yaw: forward
/// (−sin, cos)) and pitch in 15 steps either side of level (6°), carried in the cause byte's top 5 bits (0: no direction).
/// Use <see cref="Protocol.Quantize(KillView)"/> to compare with a received entry.
/// <paramref name="Headshot"/> (protocol 64, headshot medal): a weapon kill whose killing hit was on the head (<see cref="KillEvent.Headshot"/>); on the wire the cause code
/// <see cref="Protocol.HeadshotCauseCode"/> (6) instead of <see cref="KillCause.Weapon"/> (1), so the entry keeps its 9 bytes. Only a weapon kill can carry it.
/// </summary>
public readonly record struct KillView(int Sequence, int Killer, int Victim, KillCause Cause, int Index, Vector3 Direction = default, bool Headshot = false)
{
    public bool HasDirection => Direction != Vector3.Zero;
}

/// <summary>
/// A scoreboard row: player, side, class, kills and deaths (0..65535); protocol 22: the player's appearance version (0 the default
/// look; a client queries versions it does not have with an <see cref="AppearanceQuery"/>); protocol 40 (perks/inert-2): the player's
/// equipment item (index into <see cref="SimConfig.Thrown"/>, as <see cref="Loadouts.EquipmentIndex(SimConfig, PlayerState)"/> resolves it;
/// -1 none or unknown), so clients know whether another player's use is a throw or combat stims (slim snapshot records carry no equipment).
/// Protocol 41 (names/bot-lore): the player's display name (<see cref="PlayerNames"/>; "" none: shown as "P&lt;id&gt;"), at most
/// <see cref="PlayerNames.MaxLength"/> characters (Latin-1 then; printable ASCII since protocol 99), sanitised on writing and reading (<see cref="PlayerNames.Sanitise"/>). The server names test bots today.
/// Protocol 50 (net/scoreboard-ping; ours): the player's round-trip time as the server measures it (<see cref="RttEstimator"/>), whole milliseconds
/// 0..<see cref="RttEstimator.MaxMs"/>, or -1 when not known yet (<see cref="Protocol.UnknownPing"/> on the wire).
/// </summary>
/// Protocol 64 (headshot medal, scoreboard): the player's headshot kills and assists this round (0..255 each, <see cref="PlayerScore"/>); the score follows from the counts
/// (<see cref="Score"/>, <see cref="ScoreRules.Of"/>).
/// Protocol 96 (the Classic bot overhaul M0): <paramref name="SkillStep"/>, a test bot's skill step (1..5, <see cref="SmSim.BotSkillSteps"/>; 0 none: every human), drawn as a pip by its name.
/// Protocol 98 (W4b fidelity close-out): the player's Seize Ground <paramref name="Captures"/>, <paramref name="Uncaptures"/> and <paramref name="Defends"/> this round (0..255 each,
/// <see cref="PlayerScore"/>; the defend is ours), 3 bytes after the assists only in a row where one is above 0 (row flag bit 4, <see cref="Protocol.RowCountersFlag"/>). Data only: no scoreboard column
/// shows them yet (a new column needs the owner's mockup first).
public readonly record struct ScoreEntry(int PlayerId, Team Team, int Class, int Kills, int Deaths, ushort AppearanceVersion = 0, int Equipment = -1, string Name = "",
    int PingMs = -1, bool Homer = false, int Headshots = 0, int Assists = 0, int SkillStep = 0, int Captures = 0, int Uncaptures = 0, int Defends = 0)
{
    /// <summary>The player's score: <see cref="ScoreRules.Of"/> of the server's counts.</summary>
    public int Score => ScoreRules.Of(Kills, Headshots);
}   // protocol 58: Homer, alive and carrying Teleport Homer (a classic PvP spawn choice for its allies)

/// <summary>A spectator listed in the scoreboard (protocol 46): its id and display name ("" none: shown as "Spectator &lt;id&gt;"); spectators have no team, class or score.</summary>
public readonly record struct SpectatorEntry(int PlayerId, string Name = "");

/// <summary>
/// Server → client about once a second (protocol 10): the match rules (<paramref name="Teams"/> false: no team match; time
/// limit in seconds, 0 none) and every player's score. Unreliable like snapshots; the next one replaces it.
/// <paramref name="Seize"/> (protocol 11): Seize Ground's rules and point layout; null in Annihilation and free-for-all.
/// </summary>
public sealed record Scoreboard(uint ServerTick, bool Teams, int ScoreLimit, float TimeLimit, bool FriendlyFire, ScoreEntry[] Players, SeizeGroundInfo? Seize = null,
    SpectatorEntry[]? Spectators = null) : Message
{
    public GameMode Mode => Seize is null ? GameMode.Annihilation : GameMode.SeizeGround;
}

/// <summary>What a snapshot says about a projectile.</summary>
[Flags]
public enum ProjectileFlags : byte
{
    None = 0,
    /// <summary>Resting where it struck the level.</summary>
    Stuck = 1,
    /// <summary>Stuck to a player.</summary>
    Attached = 2,
    /// <summary>It detonated at <see cref="ProjectileView.Position"/> in the last few ticks (<see cref="World.DetonationMemoryTicks"/>); draw the blast once per id.</summary>
    Detonated = 4,
    /// <summary>A thrown item (protocol 8): <see cref="ProjectileView.Weapon"/> indexes <see cref="SimConfig.Thrown"/> and the stage is 0.</summary>
    Thrown = 16,
    /// <summary>A thrown item launched with its owner's Master-Crafted Wargear blueprint (protocol 83; only with <see cref="Thrown"/>): draw the upgraded blast and trail.</summary>
    Upgraded = 32,
    All = Stuck | Attached | Detonated | Thrown | Upgraded,
}

/// <summary>
/// A projectile as snapshots carry it: <paramref name="Id"/> (the world's id modulo 65536), the weapon (index into
/// <see cref="SimConfig.Weapons"/>, or into <see cref="SimConfig.Thrown"/> with <see cref="ProjectileFlags.Thrown"/>) and shot
/// (<see cref="Shots"/>: 0 basic, k charge stage k − 1) that launched it, and its position quantized to 1/64 m
/// (<see cref="Protocol.Quantize"/>). 14 bytes on the wire.
/// </summary>
public readonly record struct ProjectileView(int Id, int Weapon, int Stage, Vector3 Position, ProjectileFlags Flags)
{
    /// <summary>A thrown item's record.</summary>
    public bool Thrown => (Flags & ProjectileFlags.Thrown) != 0;
    /// <summary>A thrown item of the Master-Crafted blueprint (protocol 83).</summary>
    public bool Upgraded => (Flags & ProjectileFlags.Upgraded) != 0;
}

/// <summary>Binary wire format: one type byte, then fixed little-endian fields. Malformed packets are rejected.</summary>
public static partial class Protocol
{
    // 2: combat fields, pitch, view tick, snapshot ack; 3: map name and map hash; 4: melee state;
    // 5: requested class, per-recipient snapshots (own player full, others slim), class, slot, second weapon, switch state;
    // 6: requested loadout, weapon heat, chosen weapons and melee (in-hand weapon and melee choice in slim records too);
    // 7: AltFire input, charge and pending-shot state, grenades out, a charging flag in slim records, projectiles;
    // 8: Grenade input, requested equipment, throw state and grenades in the own record, a throwing flag in slim records, thrown projectiles
    // 9: jump pack: Jump input used, jump state in the own record (9 bytes), jumping and pound flags in slim records
    // 10: teams and Annihilation: requested side in the Hello, the team in the class byte of every record, the match block
    //     and kill feed at the end of the snapshot, the Scoreboard message; 20 projectile records instead of 26
    // 11: Seize Ground: the mode in the match block, control point states at the end of the snapshot (count, 2 bytes each),
    //     the rules and point layout in the Scoreboard
    // 12: aim and convergence: 16-bit buttons (Aim), the shot direction offsets and the shot origin offset in inputs, an aiming flag (bit 7) in every player
    //     record, the recipient's hit totals (12 bytes) at the end of the snapshot
    // 13: evade roll: an evade byte in every player record (direction, ticks up to 63), the exact ticks and the spacing lock
    //     in the own record (2 bytes); 19 projectile records instead of 20
    // 14: weapon slot selection: SlotPistol and SlotPrimary input buttons (bits 9 and 10), their held flags (2 and 4) in the own
    //     record's grenade flag byte; diagonal evades: the evade direction's bit 2 in bit 1 of every record's slot byte; no size change
    // 15: death screen: the killing hit's direction in every kill-feed entry (a yaw byte, pitch in the cause byte's top 5 bits; 9 bytes each)
    // 16: shot events for effects (count, 9 bytes each) at the end of the snapshot, filled up to the packet budget; 16 projectile records instead of 19
    // 17 (M28): the MeleeHeavy input button (bit 11); every record's melee byte carries the
    //     heavy flag (bit 6) or a reaction (bit 7: kind and clip direction, its ticks in the melee time field); the own record
    //     4 more bytes (knockback yaw, distance, ticks; blindness ticks) and the heavy held and buffered flags (bits 6, 7 of its
    //     melee flag byte); 4 guaranteed shot records in the fullest snapshot instead of 5
    // 18 (M29): the charge (bull rush): its phase in every record's melee byte (bit 5; steps now 0..31), its ticks in the melee
    //     time field; the own record 1 more byte (the charge's spacing lock)
    // 19 (M27, hip fire): no layout change. The movement rule changed: while the trigger is held (or a charge or delayed charged shot
    //     runs) with a ranged weapon in hand the Sprint input bit is not applied, so a client and a server must agree on it (prediction)
    // 20 (M31, the owner's rules): the AltFire input bit (6) is gone (Fire charges every charge weapon: tap = basic shot, hold =
    //     charged shot) and so is its held flag in the own record; the weapon raise: "weapon up" in bit 2 of every record's slot byte,
    //     the own record 2 more bytes (ready ticks, raise ticks); the charge needs the sprint; spawn-room blockers reach above the level
    // 21 (M32, the owner's rules): the own record's ready ticks are a u16 (1 byte more: the 10 s hold is 300 ticks at 30 Hz); the
    //     charger's hyper armour (no stun in the rush's first half) changes the simulation
    // 22 (custom classes): the Hello carries two perk choices and two appearance codes (175 bytes); new messages Setup (9),
    //     SetupAck (10), AppearanceQuery (11), Appearance (12), BlobRequest (13), BlobChunk (14); a u16 appearance version in every
    //     Scoreboard row (12 bytes each); the config hash covers the perks. Snapshots unchanged (worst case 1198)
    // 23 (M43, perks): the own record's perk word (2 bytes: perk 1 and 2 in 7 bits each, a burst's rounds left in 2) so the
    //     prediction picks the server's perk variants; the perks' effects change the simulation (variants, player upgrades,
    //     bursts). Snapshot worst case 1200, exactly the budget
    // 24 (M44, the jump pack): the slot byte's bit 3 marks a jump-pack dash's landing part (PlayerState.EvadeLanded); the Assault /
    //     Raptor tap is a dash (an evade), two full jumps fit the pack, the pound stuns in its whole radius (config hash). Snapshot
    //     layout and sizes unchanged (worst case 1200)
    // 25 (match flow, ours): while the match-begins countdown runs (the match block says Warmup with ticks left above 0), the server drops the
    //     attack buttons of each input whose tick falls inside it, and the client's prediction drops the same ones by tick (a client that
    //     does not would predict shots the server never fires, or keep dropping them after play began); the client now sends its raw
    //     buttons. No layout change; the countdown rides in the existing match block (MatchFlowWire)
    // 26 (fidelity gap 1, dropped pickups): the Interact input button (bit 12); a new message PickupUpdate (15) with the pickups in the
    //     world and the recent collections and expiries, sent outside the snapshots (Protocol.Pickups.cs); the config hash covers the drops.
    //     Snapshots unchanged (worst case 1200)
    // 27 (M45, the middle jump; user's knowledge): letting go of Jump while a jump-pack jump rises cuts the rise (the simulation changes, so
    //     client and server must agree); the own record's jump byte carries the cut in bit 6 during the ascent (no size change; worst case 1200)
    // 28 (Ork O5): the Ork Boy plays (class 6 of the install's config, in the config hash; Parity balance unless both sides run --ork-data). The
    //     Hello (176 bytes) and the Setup (139) end with the Ork look byte; the Appearance message's race byte may be 3 (Orks); an appearance's race
    //     follows the class (a class change to or from the Ork applies at the next respawn). Snapshots, scoreboard, kill feed and shot records
    //     unchanged (worst case 1200)
    // 29 (fidelity gap 7, the heavy bolter brace and the plasma vent): every record's slot byte carries the brace phase in bits 4..5 (BracePhase) and the
    //     vent in bit 6; the own record's flag byte (Reload and Detonate held) carries a brace transition's ticks in bits 3..7 (low 5) and bit 0 (bit 5);
    //     braced fire, venting and the plasma cannon's overheat slow change the simulation. Snapshot layout and sizes unchanged (worst case 1200)
    // 30 (sim/jump-pack-and-falls): the walk-off drop (a body in the air outside a jump-pack flight falls straight down), a charge in the air keeps its
    //     speed until it lands, the Assault / Raptor dash attack and the jump pack's sword slash change the simulation. The melee byte's charge phase
    //     takes bits 0..2 (RushPhase 1..6: the dash attack's lunge, hit, run-out and wall stop); the slot byte's bit 7 marks a pound phase as the
    //     sword slash's (with the pounding flag). Snapshot layout and sizes unchanged (worst case 1200)
    // 31 (feel/jump-pack; the owner's requests of 2026-10-29): jump-pack air control (the stick steers the flight), the sword slash's own dive toward
    //     the aim, its landing lunge and 0.3 s recovery, a slash press buffered in the take-off (the slot byte's bit 7 in the take-off and on the lift-off tick;
    //     the reader accepts it with the jumping flag, refuses it in the own record's hang and fall), the capacity 300 (config hash). Snapshot layout and sizes
    //     unchanged (worst case 1200). (A parked branch, extras/e3-envelope, also claims 31: it will be renumbered.)
    // 32 (feel/melee-lock): every input ends with a u16 melee target (0 none; 38 bytes an input): the player the client locks its melee attack or
    //     charge onto (MeleeLock). Melee attacks follow their root motion and turn to the locked target in their alignment window, the bull rush steers
    //     to it (the simulation changes, so client and server must agree; the config hash covers each attack's reach data). Snapshots unchanged (worst case 1200)
    // 33 (feel/buffer-speed; the owner's requests of 2026-10-29): input buffering (a blocked press is
    //     kept for the first tick its action is allowed: InputBuffer) and the movement speeds × 0.9 (config hash). The own record carries the buffer: the
    //     thrown-equipment flag byte's bits 3..5 the action and 6..7 the low 2 bits of its ticks, the raise byte's bits 6..7 the high 2 (raise ticks now
    //     6 bits, at most 63). Snapshot layout and sizes unchanged (worst case 1200)
    // 34, 35: claimed by other open branches (the integrator renumbers).
    // 36 (feel/locks-sprint-stop; the owner's requests of 2026-10-29): the move, jump and evade gates of actions × SimConfig.ActionLockScale (0.7, an estimate
    //     for review), a Jump press from a melee attack's BRANCH_Evade ends it and evades, and the sprint stop (SprintStop: a slowdown when every movement key is
    //     let go after a sprint; config hash). Every record's melee byte carries the stop as 64 (the heavy flag) with step 0 and time 0, a value refused
    //     before. Snapshot layout and sizes unchanged (worst case 1200)
    // 37 (fix/hitboxes-grenades-bots, on top of 36; the owner's playtest of 2026-10-29): every input ends with a u8 view fraction (39 bytes an input: 38
    //     with the melee target, + 1): how far past its view tick toward the next the client drew the others; hit-scan shots and cones rewind targets to
    //     that point (World.SeenAt; melee, the melee lock and the charge stay on whole ticks, and a lock tick snapped to a held snapshot sends 0). Players in
    //     jump-pack flight are hit with volumes posed by the flight clip the client shows (SimConfig.FlightHitVolumes, config hash); thrown grenades bounce
    //     shorter (owner's change; config hash). The Hello ends with a flags byte (177 bytes; bit 0: a test bot, for the server's --bot-damage-scale).
    //     Snapshots unchanged (worst case 1200)
    // 38 (feel/jump-pack-2; the owner's requests of 2026-10-29): the jump pack's three jumps by the hold (tap = the dash, a medium hold = the small
    //     jump with one apex: its cut rides the M45 cut bit, a long hold = the full jump; JumpPackSpec.HoldTiers in the config hash, the M45 cut off),
    //     the dash attack's lunge stopped by walls from its first tick and up to 60 degrees off head-on (config hash); the jump-pack landings' and the dash attack's exits' locks × SimConfig.LockTime (config hash); the own record's buffered action 7
    //     (once refused) is the long Jump press (BufferedAction.JumpLong: replayed, a take-off committed to the small jump); a charge's contact on its wall-stop tick.
    //     Snapshot layout and sizes unchanged (worst case 1200)
    // 39 (feel/charge-directions; the owner's rules of 2026-10-29): the bull rush starts on F with W held (no sprint, no speed: Rush.CanStart), A or D
    //     with W turn its heading up to RushSpec.SideSteer (25 degrees, ours) unless it locks onto a target; the dash attack's lunge goes the stick's way
    //     of eight around the view (Rush.DashYaw). The config hash changes (SideSteer replaces SprintMargin). Snapshot layout and sizes unchanged (worst case 1200)
    // 40 (perks/inert-2): combat stims (config hash); each scoreboard row ends with the player's equipment item (13 bytes a row; 255 none), so a client
    //     draws and sounds another player's stim use as a stim and not as a throw. Snapshot layout and sizes unchanged (worst case 1200). Other open branches
    //     may claim 40 too: the integrator renumbers
    // 41 (names/bot-lore; the owner's request of 2026-10-29): each scoreboard row ends with the player's display name (a u8 length, 0..24, then that many
    //     Latin-1 bytes; 0: no name, shown as "P<id>"): the server names test bots from per-race pools (PlayerNames). 14 to 38 bytes a row (16 rows: at most
    //     608 bytes). Snapshots unchanged (worst case 1200)
    // 42 (feel/melee-charge-2; the owner's requests of 2026-10-29): a bull rush held in the
    //     air ends on a landing after a real fall (Rush.EndsOnLanding, RushSpec.LandEndDrop 0.5 m, ours; the dash attack held at its end on any landing): no
    //     resumed clip, normal movement from the next tick (speed kept, at most sprint speed), the landing tick's contact still counts; the knife's and
    //     chainsword's Y,Y chain (backhand, kick or shoulder → the stomp in BRANCH_Melee_Y_Combo; config hash); melee lunges × SimConfig.MeleeLungeScale (1.3,
    //     estimate) and the weapon switch × 0.8 (0.48 s, estimate; config hash); the melee lock's eased alignment and hysteresis (MeleeLockSpec.AlignEase,
    //     Hysteresis 15 degrees; config hash). Snapshot layout and sizes unchanged (worst case 1200)
    // 43 (sim/player-collision; the owner's request of 2026-10-29: "the models shouldn't get stuck inside each other"): living players' capsules block
    //     each other in the shared movement step (PlayerCollision: slide, push apart, slide off a head). Every input ends with a u8 body lag (40 bytes an
    //     input): how many ticks before its own the snapshot was that its client held when sampling it (PlayerInput.BodyTick; 0 none); server and
    //     prediction collide with the other players as that snapshot had them, moved on by their velocities (World.RecordBodies keeps the same floats).
    //     Snapshots unchanged (worst case 1200)
    // 44 (perks; the owner's decisions of 2026-10-30): Weapon Versatility's third weapon slot (Tactical only): the SlotSecond input button (bit 14), the requested second
    //     primary (one more byte in the Hello, the Setup and the SetupAck), and the own record's 14 more bytes (the third weapon's index, the real slot and flags, the
    //     third store's clip, reserve, heat and heat age; at most 15 projectile records instead of 16, so the worst case stays 1200). Rapid Deployment (3 s respawn) and
    //     Teleport Homer (allies respawn next to a living carrier) change the server's simulation only. Tactical Readout / Signum Link: a new message EnemyBars (18) with the
    //     living enemies' health and armour fractions, sent only to players whose perks show them (Protocol.Bars.cs).
    // 45 (sim/combat-pass; the owner's playtest notes of 2026-10-30): reloads run on while the weapon is not equipped (the own record's 8 more bytes: the first and
    //     second holstered weapons' reload times; at most 14 projectile records, so the worst case is 1194); W + F is always the charge (the spacing's press is lost,
    //     never a stun strike); directional melee (the stick's way of eight at the press sets the strike's facing: 3 bits in the own record's slot byte); the ledge charge's
    //     fall (client animation). Headshot values are the data's (unchanged)
    // 46 (observer/spectator; the owner's request of 2026-10-30; ours: tooling for promotional footage): the Hello's flags byte has a spectator bit (2); the server gives such a
    //     client an id and snapshots of everyone (slim records, no Self record) but no player; the Scoreboard has a flag (8) and a trailing list of the spectators (count,
    //     then id and name; at most MaxSpectators). Snapshots unchanged (worst case 1200)
    // 47 (sim/combat-2; the owner's playtest round 2, 2026-10-30): no wire change, the rules change the simulation: jump-pack air control twice as strong,
    //     W no longer ends the bull rush, light reactions (interrupt, stagger) hold nobody, the bolt pistol's trigger ends a swing at once, a melee lunge steps on the
    //     press tick, no stick or button input during the match-start countdown, a roll keeps its travel off a ledge. Snapshot layout and sizes unchanged (worst case 1194)
    // 48 (sim/no-fire-charging-all; the owner's playtest of 2026-10-31): no wire change. No class fires from the charge's start to the end of its clip (BR-02's Tactical-only
    //     rule for everyone; a fire press is dropped, never buffered), and Fire and Aim no longer end the charge (Aim spam ended it and flipped the aim camera). Worst case 1194
    // 49 (sim/stomp-in-place; the owner's playtest of 2026-10-31): no wire change. The Devastator's and the Havoc's stomp keeps the body exactly in place (no lunge or
    //     burst, no coasting), so the kick-to-stomp chain no longer slides the body forward twice; the stomp's hit time is unchanged (the data's DISPLACE_FootStomp tag).
    //     Snapshot layout and sizes unchanged
    // 49 (sim/charge-needs-sprint; the owner's rule of 2026-10-31): no wire change. The charge needs Sprint (Shift; the pad's L3 hold) as well as W at the F press; F without Sprint is a stun strike
    //     in the held stick's direction (W + F alone: forward), never a charge. The buffered press follows the same test (Rush.ChargeHeld).
    // 50 (net/scoreboard-ping; the owner's request of 2026-10-31: "add ping (ms) value in the scoreboard for each player"; ours): each scoreboard row carries the
    //     player's round-trip time as a u16 (ms, 0..999; 65535 not known yet) before its name: 16 to 40 bytes a row (16 rows: at most 640 bytes; the fullest
    //     scoreboard with the Seize Ground layout and four spectators 1145 bytes). The server measures it from snapshot acknowledgements (RttEstimator).
    //     Snapshots unchanged (worst case 1194)
    // 51 (sim/no-fire-while-sprinting; the owner 2026-11-01: "you should not be able to shoot while sprinting"): no wire change. While the sprint is applied on the ground
    //     (Sprint held, stick forward) the trigger does nothing for every weapon (no shot, charge or raise); the sprint cancels a held charge, a pending charged shot, a raise
    //     and a burst's later rounds, and the held trigger no longer ends the sprint (M27's rule). Also sim/stomp-uninterruptible (owner 2026-11-01): the heavy classes'
    //     stomp is ended by no shot or melee press, only by the hop. Snapshots unchanged (worst case 1194)
    // 51 (sim/movement-fixes; the owner's report of 2026-11-01; one number for that batch's unreleased rule changes): no wire change. The Devastator / Havoc hop goes
    //     down stairs and off ledges while it keeps going forward (gravity on top of its curve over a drop; the stick no longer ends it in mid-air); the Assault /
    //     Raptor Space tap is the dash at any moment while falling (off a ledge, at a jump's apex or in its fall); a charge off a ledge steers with A / D in the air. Snapshot layout and sizes unchanged (worst case 1194)
    // 51 (sim/evade-cooldowns; the owner 2026-11-01; part of the same unreleased batch): no wire change, no config hash change. The roll, the hop and the dash take the data's
    //     cooldown, min_time_between_activations 0.8 s (24 ticks; the 0.7 lock scale made it 0.56 s, 17 ticks), in the own record's existing EvadeLock; a Jump press in it ends nothing and starts no take-off.
    // 52 (sim/light-melee-flinch; the owner 2026-11-01: "combat knife should not stagger or stun an enemy, nor any light melee attack ... it should only 'throw off the aim'
    //     of a player attempting to shoot a ranged weapon"): the own record carries one more byte after the charge lock, the flinch's ticks left (PlayerState.FlinchTicks,
    //     0..255), placed right after the holstered reloads so the record's tail keeps its offsets from the end. A light melee hit (the normal combo, the sword slash;
    //     not the heavy strikes, the heavy classes' kick, the charge or the stomp's blast) starts no reaction or knockback and ends no action: it flinches the victim,
    //     whose shots scatter by up to MeleeFlinchDegrees more, falling over MeleeFlinchSeconds (ours). Full record 167 bytes; worst case 1195 (4 guaranteed shot
    //     records still fit, 5 under the budget). The spread rules version is 2 (the config hash changes).
    // 53 (feel/melee-cooldown; the owner 2026-11-02, classic PvP): the own record carries the melee lock, a float (PlayerState.MeleeLock: seconds until a melee attack may start again; an attack
    //     locks out the next one until its combo window opens, however it ended), right after the flinch byte. Full record 171 bytes; worst case 1199 (the budget is 1200).
    // 55 (musou/batch-2026-11-02; the owner 2026-11-02): no wire change. A hammer or maul in hand does not wait for the pound's smash_available_delay (Loadouts.WieldsHammer), so client and server must agree.
    // 54 (feel/melee-cancels; the owner 2026-11-02): no wire change. A melee press ends the pack classes' hop and the pack and Tactical classes' bull rush and swings at once, the next swing waiting
    //     (PlayerState.MeleeLock, now also in Musou Mode) for the cancelled clip's end; a pack class's Space press in the air while falling starts the take-off (the lift-off launches in the air).
    // 56 (sim/reload-keeps; the owner 2026-11-03: "reloads should not be cancelled by anything other than switching weapons"): no wire change. A melee attack, a throw,
    //     a ground pound, a reaction or a charge no longer ends the reload in hand; it runs on through them. A switch still stores it with its weapon.
    // 57 (fix/charge-player-collision; the owner's playtest of 2026-11-06: "players never pass directly through other players"): no wire change. The charge's contact is a sweep met
    //     at the first touch of its reach anywhere in front, and the charger stops at that point of its move (both predicted); the server stops bodies passing through each other as
    //     they really stand and lets a charge meet a body it really runs into (not predicted: a client whose picture was wrong is corrected).
    // 58 (fix/pvp-deploy-spawn, merged after 57; the owner 2026-11-06, classic PvP): a Setup ends with a flags byte (bit 0: DEPLOY now: the living player dies and respawns at once with the
    //     loadout); a new client message SpawnRequest (19: session, kind, target u16) sets the respawn choice (spawn room, a held control point, a living Teleport Homer
    //     carrier); each scoreboard row carries a flags byte before its name (bit 0: alive and carrying Teleport Homer). The automatic spawn next to a carrier is Musou only.
    //     Fullest scoreboard 1161 bytes (16 rows + 16); snapshots unchanged (worst case 1199)
    // 59 (sim/swing-step, sim/lock-reach, sim/air-jumps; the owner 2026-11-06): no wire change. Every melee weapon's swings step forward × 1.5 (the thunder hammer's and the daemon maul's
    //     × 0.7), a locked attack's lunge closes 70 % of the gap to the separation, and in Classic PvP a jump-pack class in the air only hops (the full air jump is Musou Mode's alone).
    // 60 (feel/charge-clash; the owner's recording of the original, 2026-11-06): no layout change. A bull rush that stuns locks charger and victim through the collision stop's forward
    //     shove (the data's 1.83 m in 0.2 s): the charger's step ignores the victim's body (predicted), the world carries the victim with it; a charger meets any body at the capsules' edge.
    // 61 (night batch 2026-11-06, classic bots and jump pack; owner): no layout change. Classic PvP's jump pack holds the data's max_power (100) again instead of the owner's 300 (Musou Mode keeps 300).
    // 62 (sim/jump-escape, sim/hop-cancel-momentum, sim/descent-recharge; the owner 2026-11-06): no layout change. The Assault / Raptor's Jump press ends any reaction, attack, throw, charge
    //     phase, landing lock or pound recovery at once (every mode); a hop cancelled by melee keeps no upward speed and carries 0.4 of its horizontal speed under the air swing (every mode);
    //     in Classic PvP the pack also recharges in a jump's hang and fall (two full jumps back to back from the data's 100).
    // 63 (sim/holstered-cooldown, stream B of the owner's batch of 2026-11-06 late: "there is a delay when you are able to shoot bolt pistol after swapping to bolt pistol from lascannon"):
    //     each weapon keeps its own shot cooldown (PlayerState.OtherCooldown / ThirdCooldown: 8 more bytes in the own record, right after the melee lock; at most 13 projectile
    //     records, worst case 1193); the hammer's and the maul's last light swing frees a new string at the data's BRANCH_Melee_String_Reset (MeleeStep.StringResetAt, config hash).
    //     Renumbered 62 -> 63 at integration (2026-11-07): stream A took 62.
    // 64 (headshot medal and scoreboard; the owner 2026-11-07: "add a +50 points to score as well as a headshot medal icon"): a kill-feed entry's cause code 6 is a weapon
    //     kill on the head (KillView.Headshot; the entry stays 9 bytes, snapshots unchanged); each scoreboard row carries the player's headshot kills and assists (u8 each, after
    //     the flags byte; fullest scoreboard 1161 -> 1193 bytes). The score (50 a kill, 50 more a headshot: ScoreRules) follows from the counts.
    // 65 (net/responsive; the owner 2026-11-09: "buffering as low as it can go while still playing well"): the snapshot's 4-byte input lead becomes a 2-byte lead and a
    //     2-byte input slack (Snapshot.InputSlack: ms between the arrival of the recipient's input for each tick and that tick's run, the least since the previous snapshot;
    //     negative: a tick ran without it), so the client steers its lead to a tick plus the measured jitter. Snapshot size unchanged.
    // 66 (charge-cancel, charge-ally-bump; the owner 2026-11-11): no layout change. S held back ends the bull rush from its stick branch and a Grenade press ends no charge phase
    //     (every mode); in Classic PvP a charge that meets an ally it cannot harm ends there with no collision stop. Restore switches (config hash): --old-charge-cancel, --old-ally-bump.
    // 67 (charge-ally-slide; the owner 2026-11-11: "when a charge hits an ally it should slide past"): no layout change. A charge passes an ally it cannot harm (no contact, no stop, no turn; replaces protocol 66's
    //     ally bump, Musou Mode included); the player collision still keeps the bodies apart. Restore switch --old-ally-bump (the protocol 65 collision stop on an ally) unchanged.
    // 68 (stims-classic; the owner 2026-11-12: "Classic too"): no layout change. A press of the use key with a stim equipped is kept 15 ticks (0.5 s) instead of 9 and a hit before the stim's release starts
    //     no reaction, in every mode (Musou Mode had it since its own pass). Restore switch (config hash): --old-stim-use.
    // 69 (charge-responsive; the owner 2026-11-12): no layout change. A charge (Shift + W + F) starts in the middle of a melee attack or combo once its hit has landed, and S (the stick held back) cancels the
    //     bull rush from its second tick, not from its stick branch, in every mode. Restore switches (config hash): --old-charge-after-melee, --old-charge-cancel-delay.
    // 70 (charge-melee-chain; the owner 2026-11-12): no layout change. A light melee press cancels a bull rush at once on any tick (any class, no wait after the swing) and any melee attack lifts the 1 s spacing between
    //     charges, so charge > melee > charge chains with no delay, in every mode; in Musou Mode light melee attacks have no cooldown or delay. Restore switches (config hash): --old-charge-melee-chain, --musou-melee-cooldown.
    // 71 (onhit-damage-mark; the owner 2026-11-13: "any sort of damage should trigger the sparks and glows"): every player's record gains one byte after the evade byte: a damage counter (bits 0..2, modulo 8, raised once per tick in which the player took any damage)
    //     and whether the damages of that tick took shield (bit 3) and health (bit 4), and (bit 5) that the player was already damaged this tick (so round trips are exact); bits 5..7 zero. Presentation only: the config hash does not change. Clients show the glow and sparks on a change.
    // 72 (sim/hop-rules; the owner 2026-11-14): no size change. The jump byte's bit 6 in phase None says the air jump is open (a Jump press ended a bull rush held in the air: a charge off a ledge; PlayerState.JumpAirOpen). Rules, every mode where the
    //     Assault Marine / Raptor play: a charge off a ledge can be jumped out of with a full jump (the long press lifts the pack in the air); a hop cuts the light-combo wait still running to half of what is left, not below 0.25 s;
    //     a Jump press ends the aerial tackle and hops at once. Restore switch (config hash): --old-hop-rules.
    // 73 (sim/pound-any-weapon; the owner 2026-11-14: swords could not pound in the ascent): no layout change. No melee weapon waits for the pound's smash_available_delay (Air-Cooled Thrusters' 2 s; the hammers already did, protocol 55):
    //     a melee press above the slash's height (8 m) pounds at once, in the ascent too. Every mode. Client prediction must agree, hence the bump.
    // 74 (sim/stomp-release; the owner 2026-11-14): no layout change. The Devastator's and Havoc's stomp (the in-place heavy evade melee) releases the player 1.2 s into its clip (after its 0.767 s blast): from then fire, aim, move,
    //     switch, reload, throw, melee and the hop start and end the stomp; before it only the hop cancels (protocol 51). Every mode. Client prediction must agree, hence the bump. Restore switch (config hash): --old-stomp-release.
    // 75 (sim/stim-regen-now; the owner's recollection 2026-11-14): bit 6 of the damage byte (every record) is the health-regen waiver. Using a combat stim ends the health regeneration delay at the stim's release (regeneration at the normal or Larraman's rate from the next tick). Every mode. Client prediction must agree, hence the bump.
    // 76 (sim/kick-push; the owner 2026-11-14): no layout change. The Devastator's and Havoc's kick (the heavy classes' light melee attack) knocks its target back 40 % as far (x0.4); the stomp and Musou's enemies unchanged. Every mode.
    //     Client prediction must agree, hence the bump (renumbered from 75 at integration, after sim/stim-regen-now). Restore switch (config hash): --old-kick-push.
    // 77 (sim/sprint-melee-charge and sim/ledge-charge-cancel; the owner's recollection 2026-11-15): no layout change. A light melee press (RMB) with Shift and W held on the ground is the charge, not a swing (Classic PvP; the swing needs Shift let go);
    //     a light press in a charge held in the air zeroes its momentum and the swing steps the stick's way or the view's (every mode). Client prediction must agree, hence the bump. Restore switches (config hash): --old-sprint-melee, --old-ledge-cancel.
    // 78 (sim/lascannon-tap-reload; the owner 2026-11-15, experimental): no layout change. Classic PvP's lascannon reloads one round per tap in 0.4 s (no shot meanwhile); Musou Mode and other weapons unchanged.
    //     Client prediction must agree, hence the bump (renumbered from 77 at integration after the charge rules). Restore switch (config hash): --old-lascannon-reload.
    // 79 (classic-maps-all; the owner 2026-11-15): bit 5 of the match block's state byte is MatchView.NextMap: set while a match has ended on a server that runs a map rotation (--maps); the client then rejoins the same address when the restart clock runs out and plays the next map (its Challenge names it). No other layout change. (renumbered from 78 at integration, after the lascannon.)
    // 80 (dev-tools; the owner 2026-11-17): two new messages, DevCommand (client to server, kind 20) and DevState (server to client, kind 21; Protocol.Dev.cs): the in-game developer tools' panel (F6). A server obeys a request only when started with --dev-tools,
    //     listening on loopback alone, from a loopback address; it sends DevState only then, so a normal server's traffic is unchanged. No other layout change, no simulation change with the tools off.
    // 81 (classic-stab-on-t; the owner 2026-11-17): input bit 15, InputButtons.Stab (T): from rest it starts the power sword's stab (the F + F finisher) on its own, no precursor move (MeleeStep.Stab, Combat.StabIndex).
    //     Classic PvP only (the server drops the bit in Musou Mode); a weapon without a stab ignores it. The T voice call (FOR THE EMPEROR) is off in Classic PvP: the client sends the shout bit in Musou Mode only. F + F and RMB + F still stab.
    // 83 (grenade-effects; the owner 2026-11-17; the plasma cannon branch took 84): ProjectileFlags.Upgraded (bit 5 of a projectile record's flag byte, a thrown item only): the grenade was launched with its owner's Master-Crafted Wargear
    //     blueprint, so every client draws and sounds the upgraded blast (effect scale 1.5 against 0.6, the bigger blast sound) and trail. No sim change; the config hash is unchanged. Restore switch (client): --old-grenade-fx.
    // 84 (sim/plasma-cannon-auto-release; the owner 2026-11-17; renumbered from 82 after the grenades): no layout change. The plasma cannon's charge fires by itself when it reaches the firing stage (3 s; 1.65 s with Improved Plasma Charge), button held or not (SimConfig.PlasmaCannonAutoRelease; Classic PvP and Musou Mode). Client prediction must agree, hence the bump.
    // 85 (sim/ledge-charge-hop; the owner 2026-11-17): no layout change. The hop out of a ledge charge (Assault Marine and Raptor; Classic PvP, Musou Mode and every mode sharing the simulation) keeps the charge's horizontal speed and eases it down to the hop's top speed
    //     (LedgeHop: the body no longer stops dead while the Jump press waits for its tap, and the hop's flight adds the carried excess over its clip's speed, decaying with a 0.15 s time constant). Client prediction must agree, hence the bump. Restore switch (config hash): --old-ledge-hop.
    // 86 (devtools-map-pick; the owner 2026-11-17): developer tools only: DevCommandKind.PickMap (15; argument an index into the server's pickable maps) and DevNote.NoMapChange (15). No sim change; the config hash is unchanged.
    // 87 (classic-maps-gameplay-fidelity; the owner 2026-11-18): no layout change. Classic PvP maps: the d_blockers MissionMovementBlocker boxes and cylinders (group 2) are solid invisible walls for every player, and the movable cover in Havok layer 3
    //     (crates, barrels, sandbag piles) is solid and pierceable like the M39 props, so a client's prediction must agree with the server's collision on every map but Manufactorum (MapContent.LoaderVersion 9: the map hash also changes on every map).
    // 88 (sim/stab-release; the owner 2026-11-20): no layout change. The power sword's stab (T, F + F, RMB + F; Classic PvP; Musou Mode's and Warfront's X,F thrust is released the same way, keeping its finisher chain, via the config hash) ends at its release, the later of its hit and its move-on branch (0.909 s of 1.818 s), instead of the end of its clip:
    //     move, fire, switch, grenade, melee and charge act from that tick (evade one tick later). Client prediction must agree, hence the bump. Restore switch (config hash): --old-stab-release.
    // 89 (fix 7, classic/spawn-choice-order; Codex review, owner 2026-11-22): SpawnRequest gains a u16 revision (10 bytes, was 8). The client numbers each new respawn choice and keeps the number on its resends; the server takes only a newer
    //     revision per player (wrapping comparison; equal = a resend, older = ignored), so a reordered stale request cannot override the last choice. No sim change; the config hash is unchanged.
    // 90 (sim/ledge-charge-air; the owner 2026-11-23, brief 2026-11-23-series-36-ledge-charge, answer 2): no layout change. Classic PvP only: a bull rush held in the air after running off a ledge falls under
    //     4 x gravity at its unchanged horizontal speed (LedgeChargeAir.GravityScale in Rush.Move; Rush.EndsOnLanding reads the fallen height), so its travel from the ledge to the first landing is halved; Musou Mode
    //     and Warfront unchanged. Client prediction must agree, hence the bump. Restore switch (config hash): --old-ledge-charge-air.
    // 91 (sim/stab-key-only; the owner 2026-11-23): no layout change. Classic PvP's power sword: F + F (and every chain into the Y,Y finisher) is the data's stomp again; the stab is a heavy strike of its own after
    //     the finishers that only the Sword Stab key (input bit 15) starts. The cancel matrix gains the Power Sword Stab row (melee_stab) and column (stab), appended last (DevCancel row/column ranges grow by one).
    //     Prediction must agree, hence the bump; the Classic config hash changes too.
    // 92 (sim/ledge-charge-air, charge fall; the owner 2026-11-24, decision 2026-11-24-series-37-playtest-fixes item 1: "2x (halve the gravity)"): no layout change. Classic PvP only: the bull rush held in the air
    //     falls under 2 x gravity (LedgeChargeAir.Gravity, since tuning-panel M3 DefaultGravity and the config; was 4 x at 90-91), so its air time and travel from a ledge are about 0.71 (1/√2) of protocol 89's rather than half; the horizontal speed, the hop, the
    //     landing rule and Musou Mode and Warfront are unchanged. Client prediction must agree, hence the bump. The constant is not in the config hash (only the restore switch is, when off): unchanged.
    // 93 (sim/hammer-180; the owner 2026-11-25, decision 2026-11-25-transitions-batches-2-4: "Add it for the hammer"): no layout change. Classic PvP only: the thunder hammer's and the daemon maul's Dir 180
    //     strikes and their follow-ups (light strikes 4 to 7: a light press with the stick more than 135 degrees from where the character faces starts or chains them; MeleeStep.Dir180, TurnsBack, TurnAt,
    //     BackNext, LightNext, BackStart, hashed only when set), struck along the turned facing with the clips' own backward root motion (no lunge scale, front-loading or early step). Prediction must agree,
    //     hence the bump; the Classic config hash changes (Musou Mode and Warfront read none: theirs does not). SM_OLD_HAMMER_180=1 restores the plain combo.
    // 94 (the series-37 integration, 2026-11-25; claude/drop-pod-limit-1125, Phase B T2b): Warfront drop pod Marines outside the player limit (owner 2026-11-24:
    //     "Drop pod marines don't count towards the limit"). MaxPlayers 16 -> 32 records a snapshot may carry (MaxMatchPlayers keeps the 16 players a match admits); the player count byte carries bit 7 when
    //     a block of lean records (Protocol.Lean.cs, 33 bytes: a Warfront run's AI Marines) follows the slim and full ones; the shot record's index gains a fifth bit (Protocol.Lean.cs); the writer keeps every
    //     snapshot and scoreboard within the 1200-byte budget by leaving out the last records. With at most 16 records and no lean block the bytes are protocol 91's (Classic and Musou unchanged).
    //     Executions (input bit 6 InputButtons.Execute, the Execution wire under the extended and Warfront hashes) and the Chaos Warfront sections (WarfrontRules) ride this number.
    // 95 (devtools-god-custommap; the owner 2026-11-28): developer tools only. DevCommandKind.SetGod (16: god mode for the requester alone) and PickMapFile (17: a saved Mapmaker map, argument an index
    //     into the panel's file list, extra a 16-bit check of the file name); DevNote.MapLoading, MapRefused and MapModeFallback (16 to 18); DevState gains a per-recipient self byte (bit 0 god mode,
    //     bit 1 map-file picks taken) and two u8-length UTF-8 texts (the answer in words, the picked map file's name while the pick is on its way): 18 bytes with both empty, was 15.
    //     No sim change; the config hash is unchanged.
    // 96 (devtools-mode-pick; the owner 2026-12-01): developer tools only. DevCommandKind.PickMode (18: argument the GameMode, 0 Annihilation, 1 Seize Ground): the match ends and the supervisor starts the
    //     current map (or the mode's first pickable map) in that mode, which stays the server's mode. No new DevNote and no DevState change (the answer's words ride DevState.Text).
    //     No sim change; the config hash is unchanged.
    //   Host rules M1 rides the same number (decision 2026-12-01-host-rules-match-chooser; lead 43: nothing ships on 96 before host rules merges): the Challenge gains the server's content profile
    //     (u32 ContentExtras) and the match's host rules (u8 length + RuleSetCodec blob, 2 bytes for the original rules, at most 96). The client applies them (RuleSet.Apply) before it hashes its config
    //     for the Hello; a non-default set is in the config hash ("rules"), so a client that ignores it is refused. Rapid Deployment scales the base respawn x0.6 (death screen M3b's SpawnTimes; owner 2026-12-03); min(base, 3 s) with --old-spawn-times.
    //     Also in 96 (death screen redesign M4, same unshipped bump; one protocol bump per ship; the owner 2026-12-01, round 4 "Use your picks"): a new server-to-client message KillInfo (24, Protocol.KillInfo.cs, 29 bytes with the kind byte), sent only to a
    //     death's victim when another player killed: the killer's health and armour points and their maxima at the end of the kill tick, perk 1, perk 2 and his equipment slot (255 none; the
    //     original card's three items; no level), the exact distance (m) and
    //     whether the killer still lived. Repeated with every snapshot that still carries the kill entry for the victim (until acknowledged) and the 3 snapshots after; no new acknowledgement. Points and distance clamp to 1e6. A narrow exception to
    //     "clients never learn other players' health" (docs/changes-from-original.md, Networking). Snapshots, kill entries and every other layout unchanged; no sim change; the config hash is unchanged.
    //   Also in 96: host rules M2 (claude/host-rules-m2-1203; developer tools and the supervisor): DevNewMatch (kind 26, client to server: mode, map (the current one, a Classic map by name or a
    //     map file by index and check), content profile u32, rules blob), obeyed through the developer-tools gate; the match ends and the supervisor starts the new one with the mode, rules and profile,
    //     which stay. The shuffled-rotation rule is applied (a --maps rotation's order). A client follows the content profile the Challenge names (a rejoin on that profile; never Musou Mode or Warfront).
    //     No DevNote or DevState change; no sim change; both pinned config hashes unchanged.
    // 96 (the Classic bot overhaul M0, claude/bot-loadouts-1201; the owner 2026-12-01: bots named after their loadouts, a skill-step pip on the scoreboard): a new client message BotStatus (25:
    //     session, revision u16, skill step u8, preset key u8-length ASCII; Protocol.BotStatus.cs), taken only from a Hello-marked test bot in a Classic PvP match; the server names the bot from the
    //     key (a changed key at its next respawn) and relays the step in the scoreboard row's flags byte (bits 1-3: 0 none, 1..5; bit 0 stays the Homer carrier). No sim change; the config hash is unchanged.
    // 97 (devtools-bot-controls, claude/devtools-bot-controls-1207; the owner 2026-12-07): developer tools only. DevCommand AddBot and RemoveBot carry a count in the extra (1..8; 0 reads as 1), the
    //     server queues starts beyond 3 at once; RemoveBot takes bots of any origin. New DevCommandKind KickBots (19: argument 0 Loyalists, 1 Chaos, 2 both) and KickBot (20: the extra a player id).
    //     DevState gains the queued starts per side (u8, u8) and the match's bot list (u8 count, then per bot player id u16, side u8, flags u8: bit 0 started by the tools). RejectReason.Kicked (7):
    //     sent to a kicked bot client while it is connected; the client takes a Reject with that reason when connected too, and a bot quits (exit code 6) instead of reconnecting.
    //     A map, mode or custom-map pick carries the bot counts to the next match (the pick file's bots= line; the child's --dev-restore-bots). No sim change; the config hash is unchanged.
    // 98 (SEC-1 crash-proofing, claude/sec1-crashproof-1208; agent-coordination specifications/2026-12-07-player-security-plan.md SEC-1): a BlobChunk carries the session (u32 right after the kind,
    //     as a BlobRequest does): the server takes an upload chunk only with the uploading player's session (the server's own chunks send 0); 1049 bytes at most, was 1045. The server's lag compensation
    //     bounds a shot's rewind by the measured round trip too (GameServer.BoundedViewTick; --old-rewind-bound restores the acknowledgement-only bound). No other layout change; no sim change; the config hash is unchanged.
    //   Also in 98 (W4b fidelity close-out, claude/w4b-protocol-1208; the owner's picks of 2026-12-08, items 9 to 11; same unshipped bump): RewardEvents (27, server to client: the recipient's server
    //     rewards, count u8 then sequence u16, player u16, kind u8 each; Protocol.Rewards.cs), MapVoteOffer (28, server to client) and MapVote (29, client to server; Protocol.MapVote.cs: a rotating
    //     server's next-map vote, ours). A scoreboard row gains the player's captures, uncaptures and defends (u8 each, after the assists) when one of them is above 0, said by bit 4 of the
    //     row's flags (so a row without them, every Annihilation row, keeps protocol 64's 19 bytes and a full Seize Ground board fits one packet: the writer keeps every one of a match's 16 rows and lists the spectators that fit after them, 2 of 4 long names on
    //     the fullest board (W4b review M1; Protocol.ScoreboardLayout)). The simulation
    //     counts them and decides the rewards (SmSim Rewards.cs); no movement, damage, timing or team score change; the config hash is unchanged.
    // 99 (batch 11, the nickname, claude/nickname-1209; owner cards 38 and 39, 2026-12-09: "add in a button to the interface options screen that allows a player to set a nickname to be used in warfront and classic pvp mode"):
    //     the Hello ends with the player's nickname: a length byte (0..24) and a fixed 24-byte field of printable ASCII, zero-padded (Hello 203 bytes, was 178; one size for every Hello, so a Challenge
    //     still never outgrows it). The server gives a human the sanitised nickname at the join (PlayerNames.Sanitise: printable ASCII, trimmed, 24 at most; no duplicate suffix, no word filter; empty: "P<id>");
    //     a test bot keeps its pool or loadout name and a spectator its "Spectator <id>". The sanitiser keeps printable ASCII instead of Latin-1 letters (every name a client reads goes through it).
    //     Scoreboard rows, snapshots and every other layout unchanged; no sim change; the config hash is unchanged.
    // 100 (sprint-ramp-1213; the owner 2026-12-13: "increase player sprint speed by 1.5x but make the speed ramp up over time"): the own record carries one more byte right after the flinch byte (so the tail keeps its offsets), the sprint ramp's counter
    //     (PlayerState.SprintRampTicks, 0..255; SmSim.SprintRamp): full record 181 bytes (was 180), worst-case snapshot 1196 (was 1195; the budget is 1200). The forward sprint speed climbs from
    //     SprintSpeed to 1.5 x over 2 s of unbroken sprinting (every profile but Musou Mode alone) and the client's prediction replays it from the record. Slim and lean records unchanged. The config
    //     hash moves with the rule ("sprint-ramp", only while active); --old-sprint-ramp / SM_OLD_SPRINT_RAMP=1 on both sides hashes as before (the counter then stays 0).
    // 101 (tuning-panel M1, claude/tuning-panel-m1-net; brief tuning-panel v1, owner card 2026-12-19): DevTuneEdit (30, client to server: session u32, op u8 Apply/ResetEntries/ResetAll, count u8,
    //     entries of 9 bytes: row u16, target u16, variant u8, value f32; at most 100) and DevTuneSync (31, server to client: hash u32, chunk u8, chunks u8, count u8, entries; chunks 0 is the
    //     once-a-second beacon) and DevCommandKind.TuneSync (21: the client asks for the set after a beacon whose hash differs from its own). Only a loopback --dev-tools server sends or obeys them;
    //     Musou Mode and Warfront refuse them. Live edits never change the handshake hash (the server checks a Hello against its join config); a promoted default (config/tuning-default.json,
    //     shipped empty) adds to it only when not empty, so every existing config hash is unchanged. No other layout change; no sim change without an edit.
    public const ushort Version = 101;
    /// <summary>The kill-feed cause code of a weapon kill on the head (protocol 64; <see cref="KillView.Headshot"/>).</summary>
    public const int HeadshotCauseCode = 6;
    /// <summary>Most spectators a server admits and a Scoreboard lists (protocol 46), so the Scoreboard stays within one packet.</summary>
    public const int MaxSpectators = 4;
    /// <summary>Bytes of a Hello (protocol 22: 49 + 2 perk choices + 2 appearance codes; protocol 28: + the Ork look; protocol 99: + the nickname's length byte and its fixed field).</summary>
    public const int HelloBytes = 54 + 2 * AppearanceCode.Size + HelloNicknameBytes;
    /// <summary>Protocol 99: the Hello's nickname block (a length byte 0..<see cref="PlayerNames.MaxLength"/>, then <see cref="PlayerNames.MaxLength"/> bytes of ASCII, zero-padded).</summary>
    public const int HelloNicknameBytes = 1 + PlayerNames.MaxLength;
    /// <summary>Bytes of a Setup message (protocol 28: + the Ork look).</summary>
    public const int SetupBytes = 1 + 4 + 2 + ChoiceBytes + 2 * AppearanceCode.Size + 1 + 1;   // protocol 58: + the flags
    /// <summary>Bytes of a SetupAck message.</summary>
    public const int SetupAckBytes = 1 + 2 + ChoiceBytes + 1 + 2;
    /// <summary>Bytes of an Appearance message.</summary>
    public const int AppearanceBytes = 1 + 2 + 2 + 1 + AppearanceCode.Size;
    /// <summary>Bytes of a BlobRequest message.</summary>
    public const int BlobRequestBytes = 1 + 4 + EmblemHash.Bytes + 1;
    /// <summary>Bytes of a BlobChunk message's header (the data follows).</summary>
    public const int BlobChunkHeaderBytes = 1 + 4 + EmblemHash.Bytes + 1 + 1 + 2;   // protocol 98: + the session
    /// <summary>The loadout choices on the wire: class, primary, pistol, melee, equipment, perk 1, perk 2 (one byte each, 255 default).</summary>
    public const int ChoiceBytes = 8;
    /// <summary>Most player ids in one <see cref="AppearanceQuery"/>.</summary>
    public const int MaxAppearanceQuery = 16;
    /// <summary>Bytes of a Scoreboard row without its name (protocol 22: 10 + the appearance version; protocol 40: + the equipment item; protocol 41: + the
    /// name's length byte; protocol 50: + the u16 ping; protocol 58: + the flags byte). The name's bytes follow (at most <see cref="PlayerNames.MaxLength"/>).</summary>
    public const int ScoreRowBytes = 19;   // protocol 64: + headshots and assists
    /// <summary>Protocol 98 (W4b): the bytes a scoreboard row adds when it carries counters (captures, uncaptures, defends; row flag bit 4, <see cref="RowCountersFlag"/>).</summary>
    public const int ScoreRowCounterBytes = 3;
    /// <summary>Protocol 98 (W4b): the row flag that says captures, uncaptures and defends follow the assists (only when one of them is above 0, so a row without them keeps protocol 64's bytes).</summary>
    public const int RowCountersFlag = 16;
    /// <summary>Whether a row carries the counters on the wire (protocol 98): any of them above 0 (clamped to a byte).</summary>
    public static bool HasRowCounters(ScoreEntry e) => e.Captures > 0 || e.Uncaptures > 0 || e.Defends > 0;
    /// <summary>A scoreboard row's ping on the wire when the server has no measurement yet (protocol 50).</summary>
    public const ushort UnknownPing = ushort.MaxValue;
    /// <summary>Shot offsets travel as signed 16-bit integers in 1/10000 rad (±3.2767 rad).</summary>
    public const float ShotOffsetScale = 10000f;
    /// <summary>Shot-origin offsets travel as signed 16-bit integers in centimetres (±327.67 m).</summary>
    public const float ShotOriginScale = 100f;
    /// <summary>Bytes per input in an input batch (protocol 12; 40 since protocol 43: the body lag).</summary>
    public const int InputBytes = 40;
    /// <summary>Bytes of the hit block at the end of every snapshot (protocol 12; <see cref="HitView"/>).</summary>
    public const int HitBlockBytes = 12;
    /// <summary>
    /// Input buttons this protocol knows (bits 0..11 since protocol 17, without bit 6 since protocol 20, bit 12 Interact since 26; bit 13
    /// <see cref="InputButtons.ExtraAction"/>, added content's action key, since extras wire 2: the faithful simulation never reads it); others are
    /// dropped when an input batch is read. Bit 6 is <see cref="InputButtons.Execute"/> again since executions X1 (no layout change: the faithful simulation never reads it and
    /// <c>GameServer</c> drops it unless the match runs <see cref="ContentExtras.Executions"/>).
    /// </summary>
    const ushort KnownButtons = 0xFFFF;   // protocol 44: bit 14 SlotSecond; protocol 81: bit 15 Stab; executions X1: bit 6 InputButtons.Execute (the server drops it without ContentExtras.Executions)
    /// <summary>Most control point records in one snapshot (every point travels).</summary>
    public const int MaxSnapshotPoints = World.MaxControlPoints;
    /// <summary>
    /// Most projectile records in one snapshot (26 in protocol 9, when the snapshot filled the 1200-byte packet exactly; 20 in
    /// protocols 10 to 12; 19 in 13 to 15, to make room for the evade byte; 16 since protocol 16, to make room for
    /// <see cref="MinSnapshotShots"/> shot records). With 16 players (15 slim records of <see cref="SlimRecordBytes"/> bytes and
    /// the recipient's full one of <see cref="FullRecordBytes"/>) a snapshot is at most
    /// 13 + 1 + 16 × 14 + 1 + 15 × 47 + 144 + 9 (match) + 1 + 4 × 9 (kill feed) + 1 + 8 × 2 (points) + 12 (hits) + 1 + 4 × 9 (shots) = <see cref="MaxSnapshotBytes"/> bytes (full record 138 in protocol 17, 139 in 18 and 19, 141 in 20, 142 in 21 and 22, 144 since protocol 23).
    /// </summary>
    public const int MaxSnapshotProjectiles = 12;   // protocol 71: 12 (the damage mark's byte in 16 records took one record's room); protocol 62: 13 (the holstered cooldowns' 8 bytes); protocol 45: 14
    /// <summary>The packet size snapshots must not exceed (bytes, the UDP payload budget).</summary>
    public const int SnapshotBudget = 1200;
    /// <summary>Bytes of a shot record (protocol 16; <see cref="ShotView"/>).</summary>
    public const int ShotBytes = 9;
    /// <summary>Most shot records in one snapshot (protocol 16; the writer also stops at <see cref="SnapshotBudget"/>).</summary>
    public const int MaxSnapshotShots = 24;
    /// <summary>
    /// Shot records that fit even in the largest snapshot: <see cref="MaxSnapshotBytes"/> is computed with these (protocol 16: 5;
    /// protocol 17: 4, the own record's 4 reaction bytes took the fifth's room).
    /// </summary>
    public const int MinSnapshotShots = 4;
    /// <summary>Shot end points travel as signed 16-bit offsets from the shooter in 1/32 m (±1024 m, 3 cm steps).</summary>
    public const float ShotEndScale = 32f;
    /// <summary>The surface field of a shot record meaning "unknown" (and every hit that is not a world hit).</summary>
    public const int UnknownSurface = 15;
    /// <summary>Most ticks a shot record can say it is older than its snapshot.</summary>
    public const int MaxShotAge = 3;
    /// <summary>Bytes of a kill-feed entry (protocol 10: 8; protocol 15: + the direction's yaw byte).</summary>
    public const int KillEntryBytes = 9;
    /// <summary>Bytes of a slim player record (protocol 13: 46 + the evade byte).</summary>
    public const int SlimRecordBytes = 48;   // protocol 71: + the damage mark byte (and one projectile record fewer)
    /// <summary>Bytes of the recipient's full record (protocol 13: the slim part, 85 more, and 2 evade bytes; protocol 17: 4 reaction bytes; 18: the charge lock; 20: ready and raise ticks; 21: ready ticks in 2 bytes; 23: the perk word).</summary>
    public const int FullRecordBytes = SlimRecordBytes + 97 + 14 + 8 + 1 + 4 + 8 + 1;   // protocol 100: + the sprint ramp's counter   // protocol 44: + the third weapon's 14 bytes (and one projectile record fewer); protocol 52: + the flinch byte; protocol 53: + the melee lock; protocol 62: + the holstered cooldowns
    /// <summary>Most kill-feed entries in one snapshot (protocol 10; the server sends the newest).</summary>
    public const int MaxSnapshotKills = 4;
    /// <summary>
    /// The largest snapshot with every other block full: 1200 bytes (protocol 11: 1175; protocol 12: + the 12-byte hit block =
    /// 1187; protocol 13: + 16 evade bytes in the player records + 2 in the own record − one 14-byte projectile record = 1191;
    /// protocol 15: + 4 kill-feed direction bytes = 1195; protocol 16: − three projectile records (42) + the shot count and
    /// five shot records (46) = 1199; protocol 17: + 4 reaction bytes in the own record − one guaranteed shot record (9) = 1194; protocol 18: + 1 charge-lock byte = 1195; protocol 20: + 2 raise bytes = 1197; protocol 21: ready ticks in 2 bytes = 1198; protocol 23: + the 2-byte perk word = 1200; protocol 44: + 14 bytes, - one projectile record = 1200; protocol 45: + 8 bytes, - one projectile record = 1194; protocol 52: + the flinch byte = 1195; protocol 53: + the melee lock's 4 bytes = 1199; protocol 62: + 8 bytes, - one projectile record = 1193; protocol 100: + the sprint ramp byte, 1196 with the 2 bytes the blocks gained since 62),
    /// at most the 1200-byte <see cref="SnapshotBudget"/> (4 bytes of headroom since protocol 100). A smaller snapshot
    /// carries more shot records, up to <see cref="MaxSnapshotShots"/>, but never more than the budget.
    /// </summary>
    public const int MaxSnapshotBytes = 13 + 1 + MaxSnapshotProjectiles * 14 + 1 + (MaxMatchPlayers - 1) * SlimRecordBytes + FullRecordBytes + 9 + 1 + MaxSnapshotKills * KillEntryBytes
        + 1 + MaxSnapshotPoints * 2 + HitBlockBytes + 1 + MinSnapshotShots * ShotBytes;
    /// <summary>Classes travel in the low 6 bits of the class byte, the team in the top 2 (protocol 10): class indices 0..63.</summary>
    public const int MaxClasses = SimConfig.MaxClasses;
    /// <summary>Projectile positions travel as three signed 24-bit integers in 1/64 m: ±131 km, 1.6 cm steps.</summary>
    public const float PositionScale = 64f;
    const int I24Max = (1 << 23) - 1;
    /// <summary>A <see cref="Hello.RequestedClass"/> asking for the server's default class.</summary>
    public const byte ServerDefaultClass = 255;
    /// <summary>A requested primary, pistol or melee asking for the class default.</summary>
    public const byte DefaultChoice = 255;
    /// <summary>A weapon index or melee choice of "none" on the wire (indices travel as one byte, so at most 255 weapons or choices).</summary>
    public const byte NoIndex = 255;
    /// <summary>Most player records a snapshot and rows a scoreboard may carry (protocol 94: 32, was 16; Warfront's drop pod Marines are World players besides the humans and their retainers). A match admits <see cref="MaxMatchPlayers"/>.</summary>
    public const int MaxPlayers = 32;
    /// <summary>Most players a match admits (Classic 8v8; the server's default <c>--max-players</c>). Until protocol 94 this was <see cref="MaxPlayers"/>.</summary>
    public const int MaxMatchPlayers = 16;
    /// <summary>Longest map name a Challenge carries, so a Challenge never outgrows the Hello it answers.</summary>
    public const int MaxMapName = 24;
    public const int MaxInputsPerBatch = 16;
    public const int NoLead = int.MinValue;
    /// <summary>A snapshot's input slack when no input of the recipient's was due since the previous snapshot (protocol 65).</summary>
    public const int NoSlack = int.MinValue;
    static short ToWire16(int value, int none) => value == none ? short.MinValue : (short)Math.Clamp(value, -short.MaxValue, short.MaxValue);
    static int FromWire16(short value, int none) => value == short.MinValue ? none : value;

    enum Kind : byte
    {
        Hello = 1, Welcome = 2, Reject = 3, InputBatch = 4, Snapshot = 5, Challenge = 6, Leave = 7, Scoreboard = 8,
        Setup = 9, SetupAck = 10, AppearanceQuery = 11, Appearance = 12, BlobRequest = 13, BlobChunk = 14,
        Pickups = 15,
        /// <summary>Protocol 44: the living enemies' health and armour for a player whose perks show them (Protocol.Bars.cs).</summary>
        EnemyBars = 18,
        /// <summary>Added content's envelope (Protocol.Envelope.cs): sent only by a server whose match runs added content; no protocol version of its own (ContentExtras.WireVersion 2).</summary>
        Extras = 16,
        /// <summary>Client to server, added content's commands (Protocol.Envelope.cs): sent only by a client whose match runs added content that reads them (ContentExtras.CommandUsers).</summary>
        ExtrasCommand = 17,
        /// <summary>Protocol 58: client to server, the classic PvP respawn choice (Protocol.Spawn.cs).</summary>
        SpawnRequest = 19,
        /// <summary>Protocol 80: client to server, a developer-tools request (Protocol.Dev.cs).</summary>
        DevCommand = 20,
        /// <summary>Protocol 80: server to client, the developer tools' state (Protocol.Dev.cs); only from a loopback-only --dev-tools server.</summary>
        DevState = 21,
        /// <summary>Protocol 80: client to server, an edit of the cancel table (Protocol.DevCancel.cs); obeyed only through the developer-tools gate.</summary>
        DevCancelEdit = 22,
        /// <summary>Protocol 80: server to client, the cancel table's hash and, when it is edited, its changes against the shipped default (Protocol.DevCancel.cs).</summary>
        DevCancelSync = 23,
        /// <summary>Protocol 96: server to client, the victim's killer at the kill tick (Protocol.KillInfo.cs; death screen redesign M4).</summary>
        KillInfo = 24,
        /// <summary>Protocol 96: client to server, a test bot's preset key and skill step (Protocol.BotStatus.cs).</summary>
        BotStatus = 25,
        /// <summary>Host rules M2 (protocol 96): client to server, the developer tools' NEW MATCH: mode, map, host rules and content profile (Protocol.Dev.cs).</summary>
        DevNewMatch = 26,   // host rules M2 (24 is the death screen M4's KillInfo, 25 bot M0's BotStatus)
        /// <summary>W4b (protocol 98): server to client, the recipient's server rewards (Protocol.Rewards.cs).</summary>
        RewardEvents = 27,
        /// <summary>W4b (protocol 98): server to client, a rotating server's next-map vote (Protocol.MapVote.cs).</summary>
        MapVoteOffer = 28,
        /// <summary>W4b (protocol 98): client to server, a player's next-map vote (Protocol.MapVote.cs).</summary>
        MapVote = 29,
        /// <summary>tuning-panel (protocol 101): client to server, an edit of the live tuning set (Protocol.DevTune.cs); obeyed only through the developer-tools gate.</summary>
        DevTuneEdit = 30,
        /// <summary>tuning-panel (protocol 101): server to client, the live tuning set's hash (a beacon) or the set itself in chunks (Protocol.DevTune.cs).</summary>
        DevTuneSync = 31,
    }

    /// <summary>Host rules review F1: the nonce of a packet of the Challenge kind (any protocol's layout: kind, nonce u32 first), or null for another kind or a shorter packet.</summary>
    public static uint? PeekChallengeNonce(ReadOnlySpan<byte> packet) =>
        packet.Length >= 5 && packet[0] == (byte)Kind.Challenge ? BinaryPrimitives.ReadUInt32LittleEndian(packet[1..]) : null;

    /// <summary>
    /// The version and nonce of a packet that starts like a Hello of any protocol since 3 (kind, version u16, fingerprint u64, config hash u64,
    /// nonce u32), whether or not this protocol can read the rest; null otherwise. Lets a server tell an old client why it is refused.
    /// </summary>
    public static (ushort Version, uint Nonce)? PeekHello(ReadOnlySpan<byte> packet) =>
        packet.Length >= 23 && packet[0] == (byte)Kind.Hello
            ? (BinaryPrimitives.ReadUInt16LittleEndian(packet[1..]), BinaryPrimitives.ReadUInt32LittleEndian(packet[19..]))
            : null;

    /// <summary>A loadout choice as one byte: 0..254, anything else (-1, the default, or too large) <see cref="DefaultChoice"/>.</summary>
    public static byte ToChoice(int choice) => choice is >= 0 and < DefaultChoice ? (byte)choice : DefaultChoice;
    /// <summary>A choice byte as an index: <see cref="DefaultChoice"/> is -1.</summary>
    public static int FromChoice(byte b) => b == DefaultChoice ? -1 : b;

    /// <summary>A loadout choice after a trip through the wire (fields outside 0..254 become -1).</summary>
    public static LoadoutChoice Quantize(LoadoutChoice c) => new(FromChoice(ToChoice(c.Class)), FromChoice(ToChoice(c.Primary)), FromChoice(ToChoice(c.Pistol)),
        FromChoice(ToChoice(c.Melee)), FromChoice(ToChoice(c.Equipment)), FromChoice(ToChoice(c.Perk1)), FromChoice(ToChoice(c.Perk2)), FromChoice(ToChoice(c.Second)));

    static void WriteChoice(Writer w, LoadoutChoice c)
    {
        w.U8(ToChoice(c.Class)); w.U8(ToChoice(c.Primary)); w.U8(ToChoice(c.Pistol)); w.U8(ToChoice(c.Melee)); w.U8(ToChoice(c.Equipment));
        w.U8(ToChoice(c.Perk1)); w.U8(ToChoice(c.Perk2)); w.U8(ToChoice(c.Second));
    }

    static LoadoutChoice ReadChoice(ref Reader r) => new(FromChoice(r.U8()), FromChoice(r.U8()), FromChoice(r.U8()), FromChoice(r.U8()), FromChoice(r.U8()),
        FromChoice(r.U8()), FromChoice(r.U8()), FromChoice(r.U8()));

    static void WriteCode(Writer w, AppearanceCode c) { Span<byte> b = stackalloc byte[AppearanceCode.Size]; c.WriteTo(b); w.Bytes(b); }
    static AppearanceCode ReadCode(ref Reader r) => AppearanceCode.FromBytes(r.Bytes(AppearanceCode.Size));
    static void WriteHash(Writer w, EmblemHash h) { Span<byte> b = stackalloc byte[EmblemHash.Bytes]; h.WriteTo(b); w.Bytes(b); }
    static EmblemHash ReadHash(ref Reader r) => EmblemHash.Read(r.Bytes(EmblemHash.Bytes));
    /// <summary>
    /// The code for <paramref name="race"/> out of a Hello's or Setup's three appearances (protocol 28): Chaos its own, Orks the look's
    /// (<see cref="Races.OrkCode"/>), anything else the Space Marine one.
    /// </summary>
    public static AppearanceCode CodeFor(Race race, AppearanceCode spaceMarine, AppearanceCode chaos, byte orkLook) => race switch
    {
        Race.Chaos => chaos,
        Race.Orks => Races.OrkCode(orkLook),
        _ => spaceMarine,
    };

    /// <summary>A player id a protocol-22 message carries: 1..65535.</summary>
    static bool PlayerId16(int id) => id is > 0 and <= ushort.MaxValue;

    public static byte[] Write(Message m) => m is InputBatch inputs ? WriteInputs(inputs) : Write(m, null);

    /// <summary>Writes a recipient's snapshot, optionally reusing slim records prepared from the same player array for this fanout.</summary>
    public static byte[] WriteSnapshot(Snapshot snapshot, PreparedSnapshotPlayers? prepared) => Write(snapshot, prepared);

    static byte[] Write(Message m, PreparedSnapshotPlayers? prepared)
    {
        using var w = new Writer();
        switch (m)
        {
            case Hello h: w.U8((byte)Kind.Hello); w.U16(h.ProtocolVersion); w.U64(h.ContentFingerprint); w.U64(h.ConfigHash); w.U32(h.Nonce); w.U32(h.SentMs); w.U64(h.Cookie); w.U64(h.MapHash); w.U8(h.RequestedClass);
                w.U8(h.RequestedPrimary); w.U8(h.RequestedPistol); w.U8(h.RequestedMelee); w.U8(h.RequestedEquipment); w.U8(h.RequestedSide);
                w.U8(h.RequestedPerk1); w.U8(h.RequestedPerk2); WriteCode(w, h.SpaceMarineAppearance); WriteCode(w, h.ChaosAppearance); w.U8(h.OrkLook); w.U8(h.Flags); w.U8(h.RequestedSecond); WriteNickname(w, h.Nickname); break;
            case Setup x: w.U8((byte)Kind.Setup); w.U32(x.Session); w.U16(x.Sequence); WriteChoice(w, x.Loadout); WriteCode(w, x.SpaceMarineAppearance); WriteCode(w, x.ChaosAppearance);
                w.U8(x.OrkLook); w.U8((byte)(x.Flags & Setup.KnownFlags)); break;
            case SetupAck a: w.U8((byte)Kind.SetupAck); w.U16(a.Sequence); WriteChoice(w, a.Loadout); w.U8((byte)(a.Flags & SetupFlags.All)); w.U16(a.AppearanceVersion); break;
            case AppearanceQuery q:
                if (q.PlayerIds.Length > MaxAppearanceQuery) throw new ArgumentException($"At most {MaxAppearanceQuery} ids in an appearance query.");
                if (!q.PlayerIds.All(PlayerId16) || q.PlayerIds.Distinct().Count() != q.PlayerIds.Length) throw new ArgumentException("Appearance query ids must be 1..65535, each once.");
                w.U8((byte)Kind.AppearanceQuery); w.U32(q.Session); w.U8((byte)q.PlayerIds.Length);
                foreach (int id in q.PlayerIds) w.U16((ushort)id);
                break;
            case Appearance a:
                if (!PlayerId16(a.PlayerId) || !Races.IsKnown(a.Race)) throw new ArgumentException("An appearance names a player 1..65535 and a race (1..3).");
                w.U8((byte)Kind.Appearance); w.U16((ushort)a.PlayerId); w.U16(a.Version); w.U8((byte)a.Race); WriteCode(w, a.Code); break;
            case BlobRequest q:
                if (q.Hash.IsNone || q.Chunk is < 0 or >= BlobTransfer.MaxChunks) throw new ArgumentException($"A blob request names a hash and a chunk 0..{BlobTransfer.MaxChunks - 1}.");
                w.U8((byte)Kind.BlobRequest); w.U32(q.Session); WriteHash(w, q.Hash); w.U8((byte)q.Chunk); break;
            case BlobChunk c:
                if (c.Hash.IsNone || c.Count is < 1 or > BlobTransfer.MaxChunks || c.Index < 0 || c.Index >= c.Count || c.Data is not { Length: >= 1 and <= BlobTransfer.ChunkBytes })
                    throw new ArgumentException($"A blob chunk names a hash, an index below a count of 1..{BlobTransfer.MaxChunks} and carries 1..{BlobTransfer.ChunkBytes} bytes.");
                w.U8((byte)Kind.BlobChunk); w.U32(c.Session); WriteHash(w, c.Hash); w.U8((byte)c.Index); w.U8((byte)c.Count); w.U16((ushort)c.Data.Length); w.Bytes(c.Data); break;
            case Leave l: w.U8((byte)Kind.Leave); w.U32(l.Session); break;
            case Challenge c:
            {
                if (!IsMapName(c.Map, allowEmpty: true)) throw new ArgumentException($"'{c.Map}' is not a map name (letters, digits, '_'; at most {MaxMapName}).");
                var map = Encoding.ASCII.GetBytes(c.Map);
                var rules = c.RulesBlob;
                if (rules.Length is < 1 or > RuleSetCodec.MaxBytes) throw new ArgumentException($"A Challenge's rules blob is 1..{RuleSetCodec.MaxBytes} bytes.");
                w.U8((byte)Kind.Challenge); w.U32(c.Nonce); w.U64(c.Cookie); w.U32(c.EchoSentMs); w.U8((byte)map.Length); w.Bytes(map);
                w.U32((uint)c.Content); w.U8((byte)rules.Length); w.Bytes(rules); break;   // protocol 96: the content profile and the host rules
            }
            case Welcome x: w.U8((byte)Kind.Welcome); w.I32(x.PlayerId); w.U32(x.ServerTick); w.I32(x.TickRate); w.U32(x.Nonce); w.U32(x.EchoSentMs); w.U32(x.Session); break;
            case Reject r:
                w.U8((byte)Kind.Reject); w.U8((byte)r.Reason); w.U32(r.Nonce);
                var detail = Encoding.UTF8.GetBytes(r.Detail.Length > 200 ? r.Detail[..200] : r.Detail);
                w.U16((ushort)detail.Length); w.Bytes(detail); break;
            case Snapshot s:
                w.U8((byte)Kind.Snapshot); w.U32(s.ServerTick); w.U32(s.LastInputTick); w.I16(ToWire16(s.InputLead, NoLead)); w.I16(ToWire16(s.InputSlack, NoSlack));   // protocol 65
                // Projectiles (14 bytes each): id u16, weapon u8, stage u8, flags u8, position 3 × i24 (1/64 m).
                var projectiles = s.Projectiles ?? [];
                int count = Math.Min(projectiles.Length, MaxSnapshotProjectiles);
                w.U8((byte)count);
                for (int k = 0; k < count; k++)
                {
                    var q = projectiles[k];
                    w.U16((ushort)q.Id); w.U8(Index(q.Weapon)); w.U8((byte)Math.Clamp(q.Stage, 0, byte.MaxValue)); w.U8((byte)(q.Flags & ProjectileFlags.All));
                    w.I24(Fixed(q.Position.X)); w.I24(Fixed(q.Position.Y)); w.I24(Fixed(q.Position.Z));
                }
                Span<int> records = stackalloc int[MaxPlayers];   // wire index to source player; shared across the player and shot blocks
                SnapshotRecords(s, records, out int slimRecords, out int leanRecords);
                bool reuseSlim = prepared is not null && ReferenceEquals(prepared.Source, s.Players) && s.Lean == 0;
                w.U8((byte)(slimRecords | (leanRecords > 0 ? LeanBlockFlag : 0)));
                for (int k = 0; k < slimRecords; k++)
                {
                    int source = records[k];
                    ref readonly var p = ref s.Players[source];
                    bool full = s.Self != 0 && p.PlayerId == s.Self;
                    var slim = w.Reserve(SlimRecordBytes);
                    if (reuseSlim)
                    {
                        prepared!.Slim.AsSpan(source * SlimRecordBytes, SlimRecordBytes).CopyTo(slim);
                        if (full) slim[PlayerFlagsOffset] |= 4;
                    }
                    else WriteSlimRecord(slim, p, full);
                    if (!full) continue;
                    int holstered = WeaponOf(p, Loadouts.Other(p.Slot)), third = WeaponOf(p, Loadouts.Third(p.Slot));
                    // The recipient's own player: everything its prediction replays from (97 more bytes). Protocol 23 (M43): first the
                    // perk word: perk 1 (bits 0..6), perk 2 (bits 7..13; 127 none) and a burst's rounds left (bits 14..15).
                    w.U16(PerkWord(p));
                    // Protocol 44 (14 bytes): the second holstered weapon's index, the real slot (bits 0..1) with its overheat (2) and the SlotSecond held flag (3), its clip,
                    // reserve, heat and heat age. Right after the perk word, so the fields at the record's end keep their offsets from the end.
                    w.U8(Index(third)); w.U8((byte)(((int)p.Slot & 3) | (p.ThirdOverheated ? 4 : 0) | (p.SlotSecondHeld ? 8 : 0) | (((int)WireMeleeDirection(p) & 7) << 4) | (p.BufferedCharge ? 128 : 0)));   // protocol 45: bits 4..6 the melee attack's direction
                    w.U16(Ammo(p.ThirdClip)); w.U16(Ammo(p.ThirdReserve)); w.F32(p.ThirdHeat); w.F32(p.ThirdSinceHeat);
                    w.F32(p.OtherReloadLeft); w.F32(p.ThirdReloadLeft);   // protocol 45: the holstered weapons' reloads (8 bytes)
                    w.U8((byte)Math.Clamp(p.FlinchTicks, 0, Spread.MaxFlinchTicks));   // protocol 52 (sim/light-melee-flinch): the flinch's ticks left; here so the tail keeps its offsets
                    w.U8((byte)Math.Clamp(p.SprintRampTicks, 0, SprintRamp.MaxWireTicks));   // protocol 100 (sprint-ramp-1213): the sprint ramp's counter; after the flinch byte so the tail keeps its offsets
                    w.F32(p.MeleeLock);   // protocol 53 (feel/melee-cooldown)
                    w.F32(p.OtherCooldown); w.F32(p.ThirdCooldown);   // protocol 62 (sim/holstered-cooldown): the holstered weapons' shot cooldowns (8 bytes)
                    w.F32(p.Health); w.F32(p.Shield);
                    w.U16(Ammo(p.Clip)); w.U16(Ammo(p.Reserve)); w.U16(Ammo(p.OtherClip)); w.U16(Ammo(p.OtherReserve));
                    w.F32(p.Cooldown); w.F32(p.ReloadLeft); w.F32(p.SinceDamage); w.F32(p.RespawnLeft); w.F32(p.SwitchLeft);
                    w.U8(Index(holstered));
                    w.F32(p.Heat); w.F32(p.SinceHeat); w.F32(p.OtherHeat); w.F32(p.OtherSinceHeat);
                    w.F32(p.ChargeTime); w.F32(p.PendingLeft);
                    w.U8((byte)Math.Clamp(p.PendingShot, 0, byte.MaxValue)); w.U8((byte)Math.Clamp(p.ProjectilesOut, 0, byte.MaxValue));
                    // Jump pack (protocol 9; 9 bytes): phase and flags (8: Jump held, 16: holding, 32: landed moving), ticks, mark, power.
                    // Protocol 24 (M44): while taking off, bits 5..7 carry the latched dash direction (landed-moving is false then); otherwise bit 5 is landed-moving.
                    // Protocol 27 (M45): in the ascent, bit 6 says the rise is cut (Jump let go; the mark is then the cut's tick).
                    w.U8((byte)(((int)p.Jump & 7) | (p.JumpHeld ? 8 : 0) | (p.JumpHolding ? 16 : 0)
                        | (p.Jump == JumpPhase.TakeOff ? ((int)p.JumpDashDirection & 7) << 5 : p.JumpLandMoving ? 32 : 0)
                        | (p.Jump == JumpPhase.Ascent && p.JumpCut ? 64 : 0) | (p.Jump == JumpPhase.Hang && p.JumpSmall ? 64 : 0) | (p.Jump == JumpPhase.None && p.JumpAirOpen ? 64 : 0)));   // protocol 72: in phase None, bit 6 says the air jump is open (sim/hop-rules)   // sim/jump-hang: in the hang, bit 6 says the small jump's longer hang
                    w.U16((ushort)Math.Clamp(p.JumpTicks, 0, JumpPack.MaxTicks)); w.U16((ushort)Math.Clamp(p.JumpMark, 0, JumpPack.MaxTicks)); w.F32(p.JumpPower);
                    // Evade (protocol 13; 2 bytes): the exact ticks and the spacing lock.
                    w.U8((byte)Math.Clamp(p.EvadeTicks, 0, Evade.MaxTicks)); w.U8((byte)Math.Clamp(p.EvadeLock, 0, Evade.MaxTicks));
                    // Thrown equipment (protocol 8; 11 bytes): count, item, cooldown, throw time, flags (1: Grenade held;
                    // protocol 14: 2 SlotPistol held, 4 SlotPrimary held).
                    w.U8((byte)Math.Clamp(p.Grenades, 0, byte.MaxValue)); w.U8(Index(p.Equipment));
                    w.F32(p.GrenadeCooldown); w.F32(p.ThrowTime);
                    // Protocol 33 (feel/buffer-speed): bits 3..5 the buffered action, bits 6..7 the low 2 bits of its ticks (the high 2 in the raise byte).
                    var (bufferedAction, bufferTicks) = BufferFields(p);
                    w.U8((byte)((p.GrenadeHeld ? 1 : 0) | (p.SlotPistolHeld ? 2 : 0) | (p.SlotPrimaryHeld ? 4 : 0) | ((int)bufferedAction << 3) | ((bufferTicks & 3) << 6)));
                    w.U8(ReloadByte(p));   // Reload and Detonate held; protocol 29: a brace transition's ticks in bits 3..7 and 0
                    w.U8((byte)((p.MeleeQueued ? 1 : 0) | (p.MeleeHeld ? 2 : 0) | (p.FireHeld ? 4 : 0) | (p.SwitchHeld ? 8 : 0)
                        | (p.Overheated ? 16 : 0) | (p.OtherOverheated ? 32 : 0) | (p.MeleeHeavyHeld ? 64 : 0) | (p.MeleeQueued && p.MeleeQueuedHeavy ? 128 : 0)));
                    // Reaction (protocol 17; 4 bytes): knockback yaw byte, distance (1/16 m), ticks; blindness ticks.
                    w.U8(Byte(p.PushYaw)); w.U8(Byte(p.PushDistance)); w.U8(Byte(p.PushTicks)); w.U8(Byte(p.BlindTicks));
                    w.U8(Byte(p.RushLock));   // protocol 18: the charge's spacing lock
                    // Protocol 20: the weapon raise (M31); 21: ready ticks as a u16 (M32: a 10 s hold is 300 ticks at 30 Hz).
                    // Protocol 33: the raise ticks in bits 0..5 (at most Combat.MaxRaiseTicks), the buffer ticks' high 2 bits in 6..7.
                    w.U16((ushort)Math.Clamp(p.ReadyTicks, 0, SimConfig.MaxReadyTicks)); w.U8((byte)(Math.Clamp(p.RaiseTicks, 0, Combat.MaxRaiseTicks) | ((bufferTicks >> 2) << 6)));
                }
                if (leanRecords > 0) WriteLeanBlock(w, s.Players, records.Slice(slimRecords, leanRecords));   // protocol 94 (Protocol.Lean.cs)
                // Match (protocol 10; 9 bytes): state | winner << 2, ticks left, team scores.
                var match = s.Match ?? default;
                if (match.State == MatchState.Countdown) throw new ArgumentException("MatchState.Countdown has no wire value: send it through MatchFlowWire.ToWire (Warmup with ticks left).");
                w.U8((byte)(((int)match.State & 3) | (((int)match.Winner & 3) << 2) | (((int)match.Mode & 1) << 4) | (match.NextMap ? 32 : 0))); w.U32(match.TicksLeft);
                w.U16(Count(match.MarineScore)); w.U16(Count(match.ChaosScore));
                // Kill feed (protocol 10; 9 bytes each since 15): sequence, killer, victim (u16 each), cause | pitch code << 3, index, yaw byte.
                var kills = s.Kills ?? [];
                int killCount = Math.Min(kills.Length, MaxSnapshotKills);
                w.U8((byte)killCount);
                for (int k = 0; k < killCount; k++)
                {
                    var e = kills[k];
                    var (yaw, pitch) = KillDirection(e.Direction);
                    w.U16((ushort)e.Sequence); w.U16(Id16(e.Killer)); w.U16(Id16(e.Victim)); w.U8((byte)(KillCauseCode(e) | (pitch << 3))); w.U8(Index(e.Index)); w.U8(yaw);
                }
                // Control points (protocol 11; 2 bytes each): owner | side << 2 | contested << 4, progress in 1/255.
                var points = s.Points ?? [];
                int pointCount = Math.Min(points.Length, MaxSnapshotPoints);
                w.U8((byte)pointCount);
                for (int k = 0; k < pointCount; k++)
                {
                    var (owner, side, progress) = Normalized(points[k]);
                    w.U8((byte)((int)owner | ((int)side << 2) | (points[k].Contested ? 16 : 0))); w.U8(progress);
                }
                // The recipient's hits (protocol 12; 12 bytes): running totals, then the latest hit.
                var hits = s.Hits ?? default;
                w.U16((ushort)hits.Hits); w.U16((ushort)hits.ShieldTenths); w.U16((ushort)hits.HealthTenths); w.U8((byte)hits.Kills);
                w.U16(Id16(hits.LastVictim)); w.U8((byte)(hits.LastFlags & HitFlags.All)); w.U8(Fraction(hits.VictimHealth)); w.U8(Fraction(hits.VictimShield));
                // Shots (protocol 16; 9 bytes each): as many of the first ones as fit the budget (see ShotView).
                int shotCountOffset = w.Length;
                w.U8(0);
                int shotLimit = Math.Min(MaxSnapshotShots, Math.Max(0, (SnapshotBudget - w.Length) / ShotBytes));
                int shotCount = 0;
                foreach (var shot in s.Shots ?? [])
                {
                    if (shotCount == shotLimit) break;
                    if (!Encodable(shot)) continue;
                    int index = FindShooter(s.Players, records[..(slimRecords + leanRecords)], shot.Shooter);
                    if (index < 0) continue;
                    var (x, y, z) = ShotOffset(shot.End - s.Players[records[index]].Position);
                    w.U8((byte)((index & 15) | ((int)shot.Hit << 4) | (Math.Clamp(shot.Age, 0, MaxShotAge) << 6)));
                    w.U8((byte)shot.Weapon);
                    w.U8(ShotInfoByte(shot, index));   // protocol 22: bit 7 armour hit; protocol 94: the index's fifth bit (Protocol.Lean.cs)
                    w.I16(x); w.I16(y); w.I16(z);
                    shotCount++;
                }
                w.SetU8(shotCountOffset, (byte)shotCount);
                break;
            case Scoreboard b:
            {
                // Scoreboard (protocol 10): tick, flags (1 teams, 2 friendly fire, 4 Seize Ground: protocol 11), score limit,
                // time limit, [Seize Ground block], rows of 12 bytes (protocol 22: + the appearance version; protocol 40: 13, + the equipment item;
                // protocol 41: + the display name, a length byte and 0..24 bytes (printable ASCII since protocol 99); protocol 50: the u16 ping before the name; protocol 58: a flags byte after the ping).
                w.U8((byte)Kind.Scoreboard); w.U32(b.ServerTick); int boardFlagsAt = w.Length; byte boardFlags = (byte)((b.Teams ? 1 : 0) | (b.FriendlyFire ? 2 : 0) | (b.Seize is null ? 0 : 4) | (b.Spectators is { Length: > 0 } ? 8 : 0)); w.U8(boardFlags);
                w.U16(Count(b.ScoreLimit)); w.F32(float.IsFinite(b.TimeLimit) ? Math.Max(0f, b.TimeLimit) : 0f);
                if (b.Seize is { } seize)
                {
                    // Seize Ground (protocol 11): capture time, neutralise time, score per point, interval, then the points
                    // (name length and ASCII name, centre, radius, half height).
                    if (seize.Points.Length > MaxSnapshotPoints) throw new ArgumentException($"At most {MaxSnapshotPoints} control points.");
                    if (!Positive(seize.CaptureTime) || !Positive(seize.NeutraliseTime) || !Positive(seize.ScoreInterval))
                        throw new ArgumentException("Seize Ground times must be finite and positive.");
                    w.F32(seize.CaptureTime); w.F32(seize.NeutraliseTime); w.U16(Count(seize.PointScore)); w.F32(seize.ScoreInterval);
                    w.U8((byte)seize.Points.Length);
                    foreach (var p in seize.Points)
                    {
                        if (!IsMapName(p.Name) || !float.IsFinite(p.Center.X) || !float.IsFinite(p.Center.Y) || !float.IsFinite(p.Center.Z) || !Positive(p.Radius) || !Positive(p.HalfHeight))
                            throw new ArgumentException($"Control point '{p.Name}': the name must be letters, digits or '_' (at most {MaxMapName}), the shape finite and positive.");
                        var name = Encoding.ASCII.GetBytes(p.Name);
                        w.U8((byte)name.Length); w.Bytes(name); w.V3(p.Center); w.F32(p.Radius); w.F32(p.HalfHeight);
                    }
                }
                var (rows, listedSpectators) = ScoreboardLayout(b, w.Length);   // protocol 94: within one packet; W4b review (M1): a match's 16 rows always, then the spectators that fit, then further rows (Protocol.Lean.cs)
                if (listedSpectators == 0 && b.Spectators is { Length: > 0 }) w.SetU8(boardFlagsAt, (byte)(boardFlags & ~8));   // no spectator fits (cannot happen within the protocol limits, FullestRowsBytes): no list, flag cleared
                w.U8((byte)rows);
                for (int k = 0; k < rows; k++)
                {
                    var e = b.Players[k];
                    w.I32(e.PlayerId); w.U8((byte)(e.Team is Team.SpaceMarines or Team.Chaos ? e.Team : Team.None)); w.U8((byte)Math.Clamp(e.Class, 0, MaxClasses - 1));
                    w.U16(Count(e.Kills)); w.U16(Count(e.Deaths)); w.U16(e.AppearanceVersion);
                    w.U8(e.Equipment is >= 0 and < 255 ? (byte)e.Equipment : (byte)255);   // protocol 40: the equipment item (255: none)
                    w.U16(e.PingMs < 0 ? UnknownPing : (ushort)Math.Min(e.PingMs, RttEstimator.MaxMs));   // protocol 50: the ping (ms; 65535 not known)
                    bool counters = HasRowCounters(e);
                    w.U8((byte)((e.Homer ? 1 : 0) | (Math.Clamp(e.SkillStep, 0, MaxSkillStep) << 1) | (counters ? RowCountersFlag : 0)));   // protocol 58: the row's flags (bit 0: a living Teleport Homer carrier); protocol 96: bits 1-3 the bot's skill step; protocol 98: bit 4 the counters follow
                    w.U8((byte)Math.Clamp(e.Headshots, 0, 255)); w.U8((byte)Math.Clamp(e.Assists, 0, 255));   // protocol 64: headshot kills and assists
                    if (counters) { w.U8((byte)Math.Clamp(e.Captures, 0, 255)); w.U8((byte)Math.Clamp(e.Uncaptures, 0, 255)); w.U8((byte)Math.Clamp(e.Defends, 0, 255)); }   // protocol 98 (W4b): captures, uncaptures, defends
                    var name = Encoding.ASCII.GetBytes(PlayerNames.Sanitise(e.Name));   // protocol 41: the display name (0..24 bytes; printable ASCII since protocol 99, the sanitiser's rule)
                    w.U8((byte)name.Length); w.Bytes(name);
                }
                if (b.Spectators is { Length: > 0 } spectators && listedSpectators > 0)
                {
                    // Protocol 46: the spectators, after the rows: count, then id and display name each (W4b review: those that fit after the rows).
                    int listed = listedSpectators;
                    w.U8((byte)listed);
                    for (int k = 0; k < listed; k++)
                    {
                        w.I32(spectators[k].PlayerId);
                        var name = Encoding.ASCII.GetBytes(PlayerNames.Sanitise(spectators[k].Name));
                        w.U8((byte)name.Length); w.Bytes(name);
                    }
                }
                break;
            }
            case EnemyBars eb: WriteBars(w, eb); break;   // protocol 44 (Protocol.Bars.cs)
            case KillInfo ki: WriteKillInfo(w, ki); break;   // protocol 96 (Protocol.KillInfo.cs)
            case SpawnRequest sr: WriteSpawnRequest(w, sr); break;   // protocol 58 (Protocol.Spawn.cs)
            case BotStatus bs: WriteBotStatus(w, bs); break;   // protocol 96 (Protocol.BotStatus.cs)
            case DevCommand dc: WriteDevCommand(w, dc); break;   // protocol 80 (Protocol.Dev.cs)
            case DevNewMatch nm: WriteDevNewMatch(w, nm); break;   // host rules M2 (Protocol.Dev.cs)
            case RewardEvents re: WriteRewards(w, re); break;   // W4b, protocol 98 (Protocol.Rewards.cs)
            case MapVoteOffer vo: WriteMapVoteOffer(w, vo); break;   // W4b, protocol 98 (Protocol.MapVote.cs)
            case MapVote mv: WriteMapVote(w, mv); break;
            case DevState ds: WriteDevState(w, ds); break;   // protocol 80 (Protocol.Dev.cs)
            case DevCancelEdit ce: WriteDevCancelEdit(w, ce); break;   // protocol 80 (Protocol.DevCancel.cs)
            case DevCancelSync cs: WriteDevCancelSync(w, cs); break;
            case DevTuneEdit te: WriteDevTuneEdit(w, te); break;   // tuning-panel, protocol 101 (Protocol.DevTune.cs)
            case DevTuneSync ts: WriteDevTuneSync(w, ts); break;
            case PickupUpdate p: WritePickups(w, p); break;   // protocol 26 (Protocol.Pickups.cs)
            case ExtrasUpdate x: WriteExtras(w, x); break;   // added content's envelope (Protocol.Envelope.cs; extras wire 2)
            case ExtrasCommandMessage c: WriteExtrasCommand(w, c); break;   // added content's commands, client to server (Protocol.Envelope.cs)
            default: throw new ArgumentException($"Unknown message {m.GetType().Name}.");
        }
        return w.ToArray();
    }

    static byte[] WriteInputs(InputBatch batch)
    {
        const int headerBytes = 10, recordBytes = 40;
        int count = Math.Min(batch.Inputs.Length, MaxInputsPerBatch);
        var packet = new byte[headerBytes + count * recordBytes];
        packet[0] = (byte)Kind.InputBatch;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(1), batch.Session);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(5), batch.SnapshotTick);
        packet[9] = (byte)count;
        for (int k = 0; k < count; k++)
        {
            ref readonly var input = ref batch.Inputs[k];
            var record = packet.AsSpan(headerBytes + k * recordBytes, recordBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(record, input.Tick);
            BinaryPrimitives.WriteSingleLittleEndian(record[4..], input.MoveX);
            BinaryPrimitives.WriteSingleLittleEndian(record[8..], input.MoveY);
            BinaryPrimitives.WriteSingleLittleEndian(record[12..], input.Yaw);
            BinaryPrimitives.WriteUInt16LittleEndian(record[16..], (ushort)input.Buttons);
            BinaryPrimitives.WriteSingleLittleEndian(record[18..], input.Pitch);
            BinaryPrimitives.WriteUInt32LittleEndian(record[22..], input.ViewTick);
            BinaryPrimitives.WriteInt16LittleEndian(record[26..], ShotOffset(input.ShotYawOffset));
            BinaryPrimitives.WriteInt16LittleEndian(record[28..], ShotOffset(input.ShotPitchOffset));
            BinaryPrimitives.WriteInt16LittleEndian(record[30..], OriginOffset(input.ShotOriginX));
            BinaryPrimitives.WriteInt16LittleEndian(record[32..], OriginOffset(input.ShotOriginY));
            BinaryPrimitives.WriteInt16LittleEndian(record[34..], OriginOffset(input.ShotOriginZ));
            BinaryPrimitives.WriteUInt16LittleEndian(record[36..], Id16(input.MeleeTarget));
            record[38] = ViewFractionByte(input.ViewFraction);
            record[39] = BodyLag(input);
        }
        return packet;
    }

    /// <summary>fix/dead-melee-direction: whether a packet says it is a snapshot (what a client counts when <see cref="Read"/> refuses one).</summary>
    public static bool IsSnapshot(ReadOnlySpan<byte> packet) => packet.Length > 0 && packet[0] == (byte)Kind.Snapshot;

    /// <summary>Parses a packet; returns null for anything malformed (wrong length, unknown type, bad counts).</summary>
    public static Message? Read(ReadOnlySpan<byte> packet)
    {
        var r = new Reader(packet);
        try
        {
            Message? m = (Kind)r.U8() switch
            {
                Kind.Hello => ReadHello(ref r),
                Kind.Setup => new Setup(r.U32(), r.U16(), ReadChoice(ref r), ReadCode(ref r), ReadCode(ref r), r.U8(), r.U8()) is { } setup && (setup.Flags & ~Setup.KnownFlags) == 0 ? setup : null,
                Kind.SpawnRequest => ReadSpawnRequest(ref r),   // protocol 58 (Protocol.Spawn.cs)
                Kind.BotStatus => ReadBotStatus(ref r),   // protocol 96 (Protocol.BotStatus.cs)
                Kind.DevCommand => ReadDevCommand(ref r),   // protocol 80 (Protocol.Dev.cs)
                Kind.DevNewMatch => ReadDevNewMatch(ref r),   // host rules M2 (Protocol.Dev.cs)
                Kind.DevState => ReadDevState(ref r),
                Kind.DevCancelEdit => ReadDevCancelEdit(ref r),   // protocol 80 (Protocol.DevCancel.cs)
                Kind.DevCancelSync => ReadDevCancelSync(ref r),
                Kind.DevTuneEdit => ReadDevTuneEdit(ref r),   // tuning-panel, protocol 101 (Protocol.DevTune.cs)
                Kind.DevTuneSync => ReadDevTuneSync(ref r),
                Kind.SetupAck => ReadSetupAck(ref r),
                Kind.AppearanceQuery => ReadAppearanceQuery(ref r),
                Kind.Appearance => ReadAppearance(ref r),
                Kind.BlobRequest => ReadBlobRequest(ref r),
                Kind.BlobChunk => ReadBlobChunk(ref r),
                Kind.Challenge => ReadChallenge(ref r),
                Kind.Leave => new Leave(r.U32()),
                Kind.Welcome => new Welcome(r.I32(), r.U32(), r.I32(), r.U32(), r.U32(), r.U32()),
                Kind.Reject => ReadReject(ref r),
                Kind.InputBatch => ReadInputs(ref r),
                Kind.Snapshot => ReadSnapshot(ref r),
                Kind.Scoreboard => ReadScoreboard(ref r),
                Kind.Pickups => ReadPickups(ref r),
                Kind.EnemyBars => ReadBars(ref r),
                Kind.KillInfo => ReadKillInfo(ref r),   // protocol 96 (Protocol.KillInfo.cs)
                Kind.RewardEvents => ReadRewards(ref r),   // W4b, protocol 98 (Protocol.Rewards.cs)
                Kind.MapVoteOffer => ReadMapVoteOffer(ref r),   // W4b, protocol 98 (Protocol.MapVote.cs)
                Kind.MapVote => ReadMapVote(ref r),
                Kind.Extras => packet.Length <= MaxExtrasMessageBytes ? ReadExtras(ref r) : null,   // added content's envelope: oversized is refused
                Kind.ExtrasCommand => ReadExtrasCommand(ref r),
                _ => null,
            };
            return m is not null && r.AtEnd ? m : null;
        }
        catch (IndexOutOfRangeException) { return null; }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    static SetupAck? ReadSetupAck(ref Reader r)
    {
        ushort sequence = r.U16(); var choice = ReadChoice(ref r); int flags = r.U8(); ushort version = r.U16();
        return (flags & ~(int)SetupFlags.All) != 0 ? null : new SetupAck(sequence, choice, (SetupFlags)flags, version);   // unknown flags
    }

    static AppearanceQuery? ReadAppearanceQuery(ref Reader r)
    {
        uint session = r.U32();
        int n = r.U8();
        if (n > MaxAppearanceQuery) return null;
        var ids = new int[n];
        for (int k = 0; k < n; k++)
        {
            ids[k] = r.U16();
            if (ids[k] == 0) return null;   // 0 is "none"
            for (int j = 0; j < k; j++) if (ids[j] == ids[k]) return null;   // each id once
        }
        return new AppearanceQuery(session, ids);
    }

    static Appearance? ReadAppearance(ref Reader r)
    {
        int id = r.U16(); ushort version = r.U16(); int race = r.U8();
        var code = ReadCode(ref r);
        return id == 0 || !Races.IsKnown((Race)race) ? null : new Appearance(id, version, (Race)race, code);
    }

    static BlobRequest? ReadBlobRequest(ref Reader r)
    {
        uint session = r.U32(); var hash = ReadHash(ref r); int chunk = r.U8();
        return hash.IsNone || chunk >= BlobTransfer.MaxChunks ? null : new BlobRequest(session, hash, chunk);
    }

    static BlobChunk? ReadBlobChunk(ref Reader r)
    {
        uint session = r.U32();   // protocol 98 (SEC-1)
        var hash = ReadHash(ref r); int index = r.U8(), count = r.U8(), length = r.U16();
        if (hash.IsNone || count is < 1 or > BlobTransfer.MaxChunks || index >= count || length is < 1 or > BlobTransfer.ChunkBytes) return null;
        return new BlobChunk(hash, index, count, r.Bytes(length).ToArray(), session);   // a length beyond the packet throws: malformed
    }

    /// <summary>A Hello (protocol 99: with the nickname block); null when the nickname's length byte says more than <see cref="PlayerNames.MaxLength"/>.</summary>
    static Hello? ReadHello(ref Reader r)
    {
        var h = new Hello(r.U16(), r.U64(), r.U64(), r.U32(), r.U32(), r.U64(), r.U64(), r.U8(), r.U8(), r.U8(), r.U8(), r.U8(), r.U8(),
            r.U8(), r.U8(), ReadCode(ref r), ReadCode(ref r), r.U8(), r.U8(), r.U8());
        int length = r.U8();
        var field = r.Bytes(PlayerNames.MaxLength);
        if (length > PlayerNames.MaxLength) return null;
        Span<char> text = stackalloc char[PlayerNames.MaxLength];
        for (int i = 0; i < length; i++) text[i] = (char)field[i];   // bytes above 0x7E and control bytes are dropped by the sanitiser
        return h with { Nickname = PlayerNames.Sanitise(new string(text[..length])) };
    }

    /// <summary>The Hello's nickname block (protocol 99): the sanitised name's length, then its ASCII bytes in a zero-padded field of <see cref="PlayerNames.MaxLength"/>.</summary>
    static void WriteNickname(Writer w, string nickname)
    {
        string clean = PlayerNames.Sanitise(nickname);
        Span<byte> field = stackalloc byte[PlayerNames.MaxLength];
        int n = System.Text.Encoding.ASCII.GetBytes(clean, field);
        w.U8((byte)n);
        w.Bytes(field);
    }

    static Challenge? ReadChallenge(ref Reader r)
    {
        uint nonce = r.U32(); ulong cookie = r.U64(); uint echo = r.U32();
        int length = r.U8();
        if (length > MaxMapName) return null;
        var name = Encoding.ASCII.GetString(r.Bytes(length));
        if (!IsMapName(name, allowEmpty: true)) return null;
        var content = (ContentExtras)r.U32();   // protocol 96: the server's content profile (unknown bits kept: the client only compares and names it)
        int rulesLength = r.U8();
        if (rulesLength is < 1 or > RuleSetCodec.MaxBytes) return null;
        return new Challenge(nonce, cookie, echo, name, content, r.Bytes(rulesLength).ToArray());   // the blob is decoded by the client (an unreadable one is a refusal there, not a dropped packet)
    }

    /// <summary>Map names travel in Challenges and become file names on the client: ASCII letters, digits and '_' only.</summary>
    public static bool IsMapName(string name, bool allowEmpty = false) =>
        (name.Length > 0 || allowEmpty) && name.Length <= MaxMapName && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    static Reject ReadReject(ref Reader r)
    {
        var reason = (RejectReason)r.U8(); uint nonce = r.U32();
        int length = r.U16();
        return new Reject(reason, Encoding.UTF8.GetString(r.Bytes(length)), nonce);
    }

    static InputBatch? ReadInputs(ref Reader r)
    {
        uint session = r.U32();
        uint snapshotTick = r.U32();
        int n = r.U8();
        if (n > MaxInputsPerBatch) return null;
        var inputs = new PlayerInput[n];
        for (int i = 0; i < n; i++)
        {
            var input = new Reader(r.Bytes(InputBytes));
            uint tick = input.U32();
            inputs[i] = new PlayerInput(tick, input.F32(), input.F32(), input.F32(), (InputButtons)(input.U16() & KnownButtons), input.F32(), input.U32(),
                input.I16() / ShotOffsetScale, input.I16() / ShotOffsetScale, input.I16() / ShotOriginScale, input.I16() / ShotOriginScale, input.I16() / ShotOriginScale,
                input.U16(), input.U8() / ViewFractionScale, BodyTickOf(tick, input.U8()));
        }
        return new InputBatch(inputs, session, snapshotTick);
    }

    static Snapshot? ReadSnapshot(ref Reader r)
    {
        uint tick = r.U32(), last = r.U32(); int lead = FromWire16(r.I16(), NoLead), slack = FromWire16(r.I16(), NoSlack);   // protocol 65
        int m = r.U8();
        if (m > MaxSnapshotProjectiles) return null;
        var projectiles = new ProjectileView[m];
        for (int k = 0; k < m; k++)
        {
            int id = r.U16(), weapon = r.U8(), stage = r.U8(), flags = r.U8();
            if (weapon == NoIndex || (flags & ~(int)ProjectileFlags.All) != 0) return null;   // no weapon, unknown flags
            if ((flags & (int)ProjectileFlags.Thrown) != 0 && stage != 0) return null;         // thrown items have no stages
            if ((flags & (int)ProjectileFlags.Upgraded) != 0 && (flags & (int)ProjectileFlags.Thrown) == 0) return null;   // protocol 83: the upgraded mark is a thrown item's
            var position = new Vector3(r.I24(), r.I24(), r.I24()) / PositionScale;
            for (int j = 0; j < k; j++) if (projectiles[j].Id == id) return null;   // one record per projectile
            projectiles[k] = new ProjectileView(id, weapon, stage, position, (ProjectileFlags)flags);
        }
        int countByte = r.U8(), n = countByte & ~LeanBlockFlag, leanCount = 0;   // protocol 94: bit 7, a lean block follows (Protocol.Lean.cs)
        if (n > MaxPlayers) return null;
        if ((countByte & LeanBlockFlag) != 0)
        {
            // The lean count follows the slim records and the recipient's optional full suffix.
            // Inspect their flags first so the decoded states go directly into their final array.
            var ahead = r;
            const int flagsOffset = sizeof(int) + 8 * sizeof(float);   // id, position, velocity, yaw, pitch
            for (int i = 0; i < n; i++)
                if ((ahead.Bytes(SlimRecordBytes)[flagsOffset] & 4) != 0) ahead.Bytes(FullRecordBytes - SlimRecordBytes);
            leanCount = ReadLeanCount(ref ahead, countByte, n);
            if (leanCount < 0) return null;
        }
        var players = new PlayerState[n + leanCount];
        Span<int> playerIds = stackalloc int[MaxPlayers];
        int self = 0;
        for (int i = 0; i < players.Length; i++)
        {
            if (i == n) r.U8();   // consume the lean count read above
            bool lean = i >= n;
            int id; Vector3 position, velocity; float yaw, pitch;
            if (lean) ReadLeanHead(ref r, out id, out position, out velocity, out yaw, out pitch);   // protocol 94
            else { id = r.I32(); position = r.V3(); velocity = r.V3(); yaw = r.F32(); pitch = r.F32(); }
            int flags = r.U8();
            if (lean && (flags & 4) != 0) return null;   // a lean record is never the recipient's full one
            if ((flags & 96) == 96) return null;   // jumping and pounding at once (bit 7, aiming, since protocol 12)
            int classAndTeam = r.U8(), inHand = FromIndex(r.U8()), meleeChoice = FromIndex(r.U8()), slotByte = r.U8();
            if (classAndTeam >> 6 > (int)Team.Chaos) return null;   // unknown team
            bool slash = (slotByte & 128) != 0;   // protocol 30: the pound phase is the sword slash's
            if (slash && (flags & 96) == 0) return null;   // only with the pounding flag (protocol 31: or the jumping one, a slash press buffered in the take-off)
            int slot = slotByte & 1, diagonal = (slotByte >> 1) & 1;   // protocol 14: the evade direction's bit 2
            bool up = (slotByte & 4) != 0;   // protocol 20: the weapon is up (ready or raising)
            bool landed = (slotByte & 8) != 0;   // protocol 24 (M44): a jump-pack dash's landing part
            var bracePhase = (BracePhase)((slotByte >> 4) & 3);   // protocol 29: the brace (fidelity gap 7)
            bool venting = (slotByte & 64) != 0;   // protocol 29: venting
            int playerClass = classAndTeam & (MaxClasses - 1);
            int meleeByte = r.U8(); float meleeTime = r.F32();
            if (FromMeleeField(meleeByte, meleeTime) is not { } melee) return null;   // unknown bits, kind 0, or ticks not a whole number 0..255
            int evade = r.U8(), evadeTicks = evade & Evade.MaxSlimTicks;
            if (evadeTicks == 0 && (evade != 0 || diagonal != 0 || landed)) return null;   // a direction or a landing without an evade
            int damageMark = r.U8();   // protocol 71 damage mark (bits 0..5) + protocol 75 health-regen waiver (bit 6)
            if ((damageMark & 0x80) != 0) return null;   // unknown bits
            var p = new PlayerState(id, position, velocity, yaw, (flags & 1) != 0)
            {
                Pitch = pitch, Alive = (flags & 2) != 0, Charging = (flags & 8) != 0, Throwing = (flags & 16) != 0, Aiming = (flags & 128) != 0,
                Jump = (flags & 32) != 0 ? JumpPhase.Ascent : (flags & 64) != 0 ? JumpPhase.Dive : JumpPhase.None, Class = playerClass, Slot = (WeaponSlot)slot,
                MeleeStep = melee.Step, MeleeTime = melee.Time, MeleeHeavy = melee.Heavy, Reaction = melee.Reaction, ReactionDirection = melee.Direction, ReactionTicks = melee.Ticks,
                Rush = melee.Rush, RushTicks = melee.RushTicks, SprintStop = melee.SprintStop,
                MeleeChoice = meleeChoice, Team = (Team)(classAndTeam >> 6),
                Primary = slot == (int)WeaponSlot.Ranged ? inHand : -1, Pistol = slot == (int)WeaponSlot.Pistol ? inHand : -1,
                EvadeTicks = evadeTicks, EvadeDirection = (EvadeDirection)((evade >> 6) | (diagonal << 2)), EvadeLanded = landed,
                DamageCount = (byte)(damageMark & 7), DamageShield = (damageMark & 8) != 0, DamageHealth = (damageMark & 16) != 0, DamageFresh = (damageMark & 32) != 0, HealthRegenWaived = (damageMark & 64) != 0,   // protocol 71 mark, protocol 75 waiver
                ReadyTicks = up ? 1 : 0,   // slim: a representative value (the own record below has the exact ticks)
                Brace = bracePhase, Venting = venting, JumpSlash = slash,
            };
            if ((flags & 4) != 0)
            {
                if (self != 0 || id == 0) return null;   // at most one full record, and never for id 0 ("none")
                self = id;
                if (!ReadFullPlayer(new Reader(r.Bytes(FullRecordBytes - SlimRecordBytes)), ref p, flags, inHand)) return null;
            }
            if (playerIds[..i].Contains(id)) return null;   // one record per player (a duplicate would break the client)
            playerIds[i] = id;
            players[i] = p;
        }
        n = players.Length;
        int state = r.U8();
        if (state > 63 || ((state >> 2) & 3) > (int)Team.Chaos) return null;   // unknown state bits or mode, or winner 3
        var match = new MatchView((MatchState)(state & 3), (Team)((state >> 2) & 3), r.U32(), r.U16(), r.U16(), (GameMode)((state >> 4) & 1), (state & 32) != 0);
        int killCount = r.U8();
        if (killCount > MaxSnapshotKills) return null;
        var kills = new KillView[killCount];
        for (int k = 0; k < killCount; k++)
        {
            int sequence = r.U16(), killer = r.U16(), victim = r.U16(), causeByte = r.U8(), index = FromIndex(r.U8()), yaw = r.U8();
            int cause = causeByte & 7, pitch = causeByte >> 3;
            bool headshot = cause == HeadshotCauseCode;   // protocol 64: a weapon kill on the head
            if (headshot) cause = (int)KillCause.Weapon;
            if (cause > (int)KillCause.Perk) return null;   // protocol 23: perk kills (5)
            if (pitch == 0 && yaw != 0) return null;   // no direction travels as zeros
            for (int j = 0; j < k; j++) if (kills[j].Sequence == sequence) return null;   // one entry per death
            kills[k] = new KillView(sequence, killer, victim, (KillCause)cause, index, KillDirection(yaw, pitch), headshot);
        }
        int pointCount = r.U8();
        if (pointCount > MaxSnapshotPoints) return null;
        var points = new ControlPointView[pointCount];
        for (int k = 0; k < pointCount; k++)
        {
            int flags = r.U8(), progress = r.U8();
            int owner = flags & 3, side = (flags >> 2) & 3;
            if (flags > 31 || owner > (int)Team.Chaos || side > (int)Team.Chaos) return null;   // unknown bits or sides
            if ((owner != 0 && side != owner) || (side == 0 && progress != 0)) return null;      // an owned point's progress is its owner's; no side, no progress
            points[k] = new ControlPointView((Team)owner, (Team)side, progress / 255f, (flags & 16) != 0);
        }
        int hitCount = r.U16(), shieldTenths = r.U16(), healthTenths = r.U16(), hitKills = r.U8(), lastVictim = r.U16(), hitFlags = r.U8(), victimHealth = r.U8(), victimShield = r.U8();
        if (hitFlags > (int)HitFlags.All) return null;   // unknown flags
        var hits = new HitView(hitCount, shieldTenths, healthTenths, hitKills, lastVictim, (HitFlags)hitFlags, victimHealth / 255f, victimShield / 255f);
        int shotCount = r.U8();
        if (shotCount > MaxSnapshotShots) return null;
        var shots = new ShotView[shotCount];
        for (int k = 0; k < shotCount; k++)
        {
            int head = r.U8(), weapon = r.U8(), info = r.U8();
            var offset = new Vector3(r.I16(), r.I16(), r.I16()) / ShotEndScale;
            int hit = (head >> 4) & 3, age = head >> 6, stage = info & 7;
            if (ShotInfoFields(head, info) is not { } fields) return null;   // protocol 94: the index's fifth bit (Protocol.Lean.cs)
            var (index, surface, armoured) = fields;
            if (index >= n || weapon == NoIndex) return null;                                       // no such player record, no weapon
            if ((ShotHit)hit != ShotHit.World && surface != UnknownSurface) return null;           // only world hits name a surface
            if (armoured && (ShotHit)hit is not (ShotHit.Body or ShotHit.Head)) return null;       // only player hits strike armour
            shots[k] = new ShotView(players[index].PlayerId, weapon, stage, (ShotHit)hit, surface == UnknownSurface ? -1 : surface, players[index].Position + offset, age, armoured);
        }
        return new Snapshot(tick, last, lead, players, self, projectiles, match, kills, points, hits, shots, slack, Lean: leanCount);
    }

    // The own record extends the slim state. Read and validate the whole suffix before updating this large struct once.
    static bool ReadFullPlayer(Reader r, ref PlayerState p, int flags, int inHand)
    {
        int perks = r.U16();   // protocol 23
        int thirdIndex = FromIndex(r.U8()), ext = r.U8();
        if ((ext & 3) == 3) return false;
        var meleeDirection = (EvadeDirection)((ext >> 4) & 7);
        if (meleeDirection != EvadeDirection.Forward && p.MeleeStep == 0) return false;
        var realSlot = (WeaponSlot)(ext & 3);
        if ((realSlot == WeaponSlot.Pistol) != (p.Slot == WeaponSlot.Pistol)) return false;
        int thirdClip = r.U16(), thirdReserve = r.U16();
        float thirdHeat = r.F32(), thirdSinceHeat = r.F32(), otherReload = r.F32(), thirdReload = r.F32();
        int flinch = r.U8();
        int sprintRamp = r.U8();   // protocol 100 (sprint-ramp-1213)
        float meleeLock = r.F32(), otherCooldown = r.F32(), thirdCooldown = r.F32();
        if (!(meleeLock >= 0f && meleeLock <= 10f)) return false;
        if (!(otherCooldown >= 0f && otherCooldown < 1e3f) || !(thirdCooldown >= 0f && thirdCooldown < 1e3f)) return false;
        float health = r.F32(), shield = r.F32();
        int clip = r.U16(), reserve = r.U16(), otherClip = r.U16(), otherReserve = r.U16();
        float cooldown = r.F32(), reload = r.F32(), sinceDamage = r.F32(), respawn = r.F32(), switchLeft = r.F32();
        int holstered = FromIndex(r.U8());
        float heat = r.F32(), sinceHeat = r.F32(), otherHeat = r.F32(), otherSinceHeat = r.F32();
        float chargeTime = r.F32(), pendingLeft = r.F32();
        int pendingShot = r.U8(), projectilesOut = r.U8();
        int jump = r.U8();
        var phase = (JumpPhase)(jump & 7);
        if (phase != JumpPhase.TakeOff && jump > (phase is JumpPhase.Ascent or JumpPhase.Hang or JumpPhase.None ? 127 : 63)) return false;   // unknown phase flags
        if (phase == JumpPhase.Ascent && (jump & 64) != 0 && (jump & 16) != 0) return false;   // a cut rise is not holding
        if (JumpPack.Jumping(phase) != ((flags & 32) != 0) || JumpPack.Pounding(phase) != ((flags & 64) != 0)) return false;
        if (p.JumpSlash && phase is JumpPhase.Hang or JumpPhase.Fall) return false;
        int jumpTicks = r.U16(), jumpMark = r.U16();
        float jumpPower = r.F32();
        int exactTicks = r.U8(), evadeLock = r.U8();
        if (Math.Min(exactTicks, Evade.MaxSlimTicks) != p.EvadeTicks) return false;
        int grenades = r.U8(), equipment = FromIndex(r.U8());
        float grenadeCooldown = r.F32(), throwTime = r.F32();
        int grenade = r.U8(), buffered = (grenade >> 3) & 7, bufferLow = grenade >> 6;
        if (buffered > (int)BufferedAction.JumpLong || (ext & 128) != 0 && buffered != (int)BufferedAction.MeleeHeavy) return false;
        int charge = r.U8(), braceTicks = ((charge >> 3) & 31) | ((charge & 1) << 5);
        if ((braceTicks > 0) != (p.Brace is BracePhase.Entering or BracePhase.Exiting)) return false;
        int more = r.U8();
        if ((more & 128) != 0 && (more & 1) == 0) return false;   // a heavy buffered press needs a buffered press
        int pushYaw = r.U8(), pushDistance = r.U8(), pushTicks = r.U8(), blind = r.U8();
        if ((pushDistance == 0) != (pushTicks == 0) || (pushDistance == 0 && pushYaw != 0)) return false;
        // Melee overhaul M1 g2 (LightPush): a living player may carry a push without a reaction (a light strike's, added content only); a dead one never.
        if (pushDistance != 0 && p.Reaction == ReactionKind.None && !p.Alive) return false;
        int rushLock = r.U8(), ready = r.U16(), raiseByte = r.U8(), raise = raiseByte & Combat.MaxRaiseTicks;
        int bufferTicks = bufferLow | ((raiseByte >> 6) << 2);
        if (((ready > 0 && ready != MoveFire.TriggerLockValue) || raise > 0) != (p.ReadyTicks > 0)) return false;
        if (buffered == 0 && bufferTicks != 0) return false;

        // Protocol 44: the real slot tells which stores hold the other two weapons.
        Span<int> bySlot = stackalloc int[3];
        bySlot[(int)realSlot] = inHand;
        bySlot[(int)Loadouts.Other(realSlot)] = holstered;
        bySlot[(int)Loadouts.Third(realSlot)] = thirdIndex;
        p = p with
        {
            Perk1 = FromPerk(perks & NoPerk), Perk2 = FromPerk((perks >> 7) & NoPerk), BurstLeft = perks >> 14,
            MeleeDirection = meleeDirection, ThirdOverheated = (ext & 4) != 0, SlotSecondHeld = (ext & 8) != 0,
            ThirdClip = thirdClip, ThirdReserve = thirdReserve, ThirdHeat = thirdHeat, ThirdSinceHeat = thirdSinceHeat,
            OtherReloadLeft = otherReload, ThirdReloadLeft = thirdReload, FlinchTicks = flinch, MeleeLock = meleeLock,
            OtherCooldown = otherCooldown, ThirdCooldown = thirdCooldown, Health = health, Shield = shield, Clip = clip, Reserve = reserve,
            OtherClip = otherClip, OtherReserve = otherReserve, Cooldown = cooldown, ReloadLeft = reload,
            SinceDamage = sinceDamage, RespawnLeft = respawn, SwitchLeft = switchLeft,
            Heat = heat, SinceHeat = sinceHeat, OtherHeat = otherHeat, OtherSinceHeat = otherSinceHeat, ChargeTime = chargeTime,
            PendingLeft = pendingLeft, PendingShot = pendingShot, ProjectilesOut = projectilesOut,
            Jump = phase, JumpHeld = (jump & 8) != 0, JumpHolding = (jump & 16) != 0,
            JumpLandMoving = phase != JumpPhase.TakeOff && (jump & 32) != 0, JumpDashDirection = phase == JumpPhase.TakeOff ? (EvadeDirection)(jump >> 5) : EvadeDirection.Forward,
            JumpCut = phase == JumpPhase.Ascent && (jump & 64) != 0, JumpSmall = phase == JumpPhase.Hang && (jump & 64) != 0, JumpAirOpen = phase == JumpPhase.None && (jump & 64) != 0,
            JumpTicks = jumpTicks, JumpMark = jumpMark, JumpPower = jumpPower, EvadeTicks = exactTicks, EvadeLock = evadeLock,
            Grenades = grenades, Equipment = equipment, GrenadeCooldown = grenadeCooldown, ThrowTime = throwTime,
            GrenadeHeld = (grenade & 1) != 0, SlotPistolHeld = (grenade & 2) != 0, SlotPrimaryHeld = (grenade & 4) != 0,
            Buffered = (BufferedAction)buffered, BufferedCharge = (ext & 128) != 0,
            ReloadHeld = (charge & 2) != 0, DetonateHeld = (charge & 4) != 0, BraceTicks = braceTicks,
            MeleeQueued = (more & 1) != 0, MeleeHeld = (more & 2) != 0, FireHeld = (more & 4) != 0, SwitchHeld = (more & 8) != 0,
            Overheated = (more & 16) != 0, OtherOverheated = (more & 32) != 0, MeleeHeavyHeld = (more & 64) != 0, MeleeQueuedHeavy = (more & 128) != 0,
            PushYaw = pushYaw, PushDistance = pushDistance, PushTicks = pushTicks, BlindTicks = blind, RushLock = rushLock,
            ReadyTicks = ready, RaiseTicks = raise, BufferTicks = bufferTicks, SprintRampTicks = sprintRamp,
            Slot = realSlot, Primary = bySlot[(int)WeaponSlot.Ranged], Pistol = bySlot[(int)WeaponSlot.Pistol], Second = bySlot[(int)WeaponSlot.Second],
        };
        return true;
    }

    /// <summary>Whether a shot can travel: a weapon index 0..254, a stage 0..7, a known hit kind and a finite end point.</summary>
    static bool Encodable(ShotView s) => s.Weapon is >= 0 and < NoIndex && s.Stage is >= 0 and <= 7 && s.Hit is >= ShotHit.None and <= ShotHit.Head
        && float.IsFinite(s.End.X) && float.IsFinite(s.End.Y) && float.IsFinite(s.End.Z);

    /// <summary>The armour bit of a shot record (protocol 22): set only for a player hit that struck a raised shield.</summary>
    static bool ArmouredHit(ShotView s) => s.Armoured && s.Hit is ShotHit.Body or ShotHit.Head;

    /// <summary>The surface field: a world hit's material 0..14, else (and for anything out of range) <see cref="UnknownSurface"/>.</summary>
    static int SurfaceCode(ShotView s) => s.Hit == ShotHit.World && s.Surface is >= 0 and < UnknownSurface ? s.Surface : UnknownSurface;

    /// <summary>An end-point offset in 1/32 m steps; one longer than the range is shortened along its direction (non-finite: zero).</summary>
    static (short X, short Y, short Z) ShotOffset(Vector3 d)
    {
        if (!float.IsFinite(d.X) || !float.IsFinite(d.Y) || !float.IsFinite(d.Z)) return (0, 0, 0);
        const float limit = short.MaxValue / ShotEndScale;
        float largest = MathF.Max(MathF.Abs(d.X), MathF.Max(MathF.Abs(d.Y), MathF.Abs(d.Z)));
        if (largest > limit) d *= limit / largest;
        static short Q(float v) => (short)Math.Clamp(MathF.Round(v * ShotEndScale), -short.MaxValue, short.MaxValue);
        return (Q(d.X), Q(d.Y), Q(d.Z));
    }

    /// <summary>
    /// A shot after a trip through a snapshot whose record for its shooter is at <paramref name="shooterPosition"/>: the end
    /// point snapped to 1/32 m from there (shortened beyond ±1024 m), age clamped to 0..3, the surface -1 unless a world hit
    /// names one of 0..14.
    /// </summary>
    public static ShotView Quantize(ShotView s, Vector3 shooterPosition)
    {
        var (x, y, z) = ShotOffset(s.End - shooterPosition);
        int surface = SurfaceCode(s);
        return s with { End = shooterPosition + new Vector3(x, y, z) / ShotEndScale, Age = Math.Clamp(s.Age, 0, MaxShotAge), Surface = surface == UnknownSurface ? -1 : surface,
            Armoured = ArmouredHit(s) };
    }

    /// <summary>
    /// A kill-feed entry after a trip through a snapshot: sequence modulo 65536, ids 16-bit, index -1..254, the direction
    /// snapped to 256 yaw steps and 31 pitch codes (zero stays zero).
    /// </summary>
    public static KillView Quantize(KillView k)
    {
        var (yaw, pitch) = KillDirection(k.Direction);
        var cause = (KillCause)((int)k.Cause & 7);
        return new KillView(k.Sequence & 0xFFFF, Id16(k.Killer), Id16(k.Victim), cause, FromIndex(Index(k.Index)), KillDirection(yaw, pitch), k.Headshot && cause == KillCause.Weapon);
    }

    /// <summary>A kill-feed entry's cause code (3 bits): the cause, or <see cref="HeadshotCauseCode"/> for a weapon kill on the head (protocol 64).</summary>
    static int KillCauseCode(KillView k) => k.Headshot && k.Cause == KillCause.Weapon ? HeadshotCauseCode : (int)k.Cause & 7;

    /// <summary>
    /// A kill direction on the wire: yaw byte (2π/256 steps, the simulation's yaw = atan2(−x, y)) and a pitch code 1..31
    /// (code − 16 steps of 6°, ±90°); (0, 0) when the vector is zero or not finite.
    /// Straight up or down (codes 31 and 1) travel with yaw 0 and decode exactly vertical, so re-quantizing a decoded entry is stable.
    /// </summary>
    static (byte Yaw, int Pitch) KillDirection(Vector3 d)
    {
        if (!float.IsFinite(d.X) || !float.IsFinite(d.Y) || !float.IsFinite(d.Z) || d.LengthSquared() < 1e-12f) return (0, 0);
        d = Vector3.Normalize(d);
        float yaw = MathF.Atan2(-d.X, d.Y), pitch = MathF.Asin(Math.Clamp(d.Z, -1f, 1f));
        int y = (int)MathF.Round(yaw / (2 * MathF.PI) * 256f) & 255;
        int p = 16 + Math.Clamp((int)MathF.Round(pitch / (MathF.PI / 2) * 15f), -15, 15);
        return (p is 1 or 31 ? (byte)0 : (byte)y, p);
    }

    /// <summary>The unit vector of a wire kill direction (zero for pitch code 0).</summary>
    static Vector3 KillDirection(int yaw, int pitch)
    {
        if (pitch == 0) return Vector3.Zero;
        if (pitch is 1 or 31) return pitch == 31 ? Vector3.UnitZ : -Vector3.UnitZ;   // vertical: no yaw (cos(±π/2) is not exactly 0 in floats)
        float y = yaw * (2 * MathF.PI / 256f), p = (pitch - 16) * (MathF.PI / 2 / 15f);
        float horizontal = MathF.Cos(p);
        return new Vector3(-MathF.Sin(y) * horizontal, MathF.Cos(y) * horizontal, MathF.Sin(p));
    }

    /// <summary>A hit block after a trip through a snapshot: totals modulo their widths, fractions clamped to 0..1 in 1/255 steps.</summary>
    public static HitView Quantize(HitView h) => new(h.Hits & 0xFFFF, h.ShieldTenths & 0xFFFF, h.HealthTenths & 0xFFFF, h.Kills & 0xFF, Id16(h.LastVictim),
        h.LastFlags & HitFlags.All, Fraction(h.VictimHealth) / 255f, Fraction(h.VictimShield) / 255f);

    static byte Fraction(float f) => float.IsNaN(f) ? (byte)0 : (byte)MathF.Round(Math.Clamp(f, 0f, 1f) * 255f);

    /// <summary>A shot offset as the wire carries it: 1/10000 rad, clamped to ±3.2767 rad (non-finite: 0).</summary>
    static short ShotOffset(float radians) => float.IsFinite(radians) ? (short)Math.Clamp(MathF.Round(radians * ShotOffsetScale), short.MinValue + 1, short.MaxValue) : (short)0;

    /// <summary>
    /// An input after a trip through an input batch: the shot direction offsets in 1/10000 rad steps, the origin offset in
    /// centimetres, unknown buttons dropped. The client predicts with this, so its prediction sees what the server will.
    /// </summary>
    public static PlayerInput Quantize(PlayerInput i) => i with
    {
        Buttons = (InputButtons)((ushort)i.Buttons & KnownButtons),
        ShotYawOffset = ShotOffset(i.ShotYawOffset) / ShotOffsetScale, ShotPitchOffset = ShotOffset(i.ShotPitchOffset) / ShotOffsetScale,
        ShotOriginX = OriginOffset(i.ShotOriginX) / ShotOriginScale, ShotOriginY = OriginOffset(i.ShotOriginY) / ShotOriginScale, ShotOriginZ = OriginOffset(i.ShotOriginZ) / ShotOriginScale,
        ViewFraction = ViewFractionByte(i.ViewFraction) / ViewFractionScale,
        BodyTick = BodyTickOf(i.Tick, BodyLag(i)),
    };

    /// <summary>Protocol 43: an input's body tick as the wire carries it, the ticks back from its own tick (1 to <see cref="PlayerCollision.MaxBodyLagTicks"/>; else 0, none).</summary>
    static byte BodyLag(PlayerInput i) => i.BodyTick > 0 && i.BodyTick < i.Tick && i.Tick - i.BodyTick <= PlayerCollision.MaxBodyLagTicks ? (byte)(i.Tick - i.BodyTick) : (byte)0;

    /// <summary>Protocol 43: the body tick of an input of tick <paramref name="tick"/> whose body lag is <paramref name="lag"/> (0 or out of range: none).</summary>
    static uint BodyTickOf(uint tick, byte lag) => lag is > 0 and <= PlayerCollision.MaxBodyLagTicks && lag < tick ? tick - lag : 0;

    /// <summary>Protocol 37: the view fraction travels as a byte in 1/256 steps (0..255/256).</summary>
    public const float ViewFractionScale = 256f;

    /// <summary>A view fraction as the wire carries it: 0..1 in 1/256 steps, truncated (anything not in [0, 1): 0).</summary>
    static byte ViewFractionByte(float f) => f is > 0f and < 1f ? (byte)Math.Clamp((int)(f * ViewFractionScale), 0, 255) : (byte)0;

    /// <summary>A shot-origin offset as the wire carries it: centimetres, clamped to ±327.67 m (non-finite: 0).</summary>
    static short OriginOffset(float metres) => float.IsFinite(metres) ? (short)Math.Clamp(MathF.Round(metres * ShotOriginScale), short.MinValue + 1, short.MaxValue) : (short)0;

    /// <summary>
    /// A control point as the wire carries it: owner and side outside None/SpaceMarines/Chaos read as None, an owned point's
    /// side is its owner, a point without a side has no progress; progress clamped to 0..1 (NaN: 0) in 1/255 steps.
    /// </summary>
    static (Team Owner, Team Side, byte Progress) Normalized(ControlPointView p)
    {
        var owner = p.Owner is Team.SpaceMarines or Team.Chaos ? p.Owner : Team.None;
        var side = owner != Team.None ? owner : p.Side is Team.SpaceMarines or Team.Chaos ? p.Side : Team.None;
        byte progress = side == Team.None || float.IsNaN(p.Progress) ? (byte)0 : (byte)MathF.Round(Math.Clamp(p.Progress, 0f, 1f) * 255f);
        return (owner, side, progress);
    }

    /// <summary>A control point after a trip through a snapshot.</summary>
    public static ControlPointView Quantize(ControlPointView p)
    {
        var (owner, side, progress) = Normalized(p);
        return new ControlPointView(owner, side, progress / 255f, p.Contested);
    }

    static bool Positive(float v) => float.IsFinite(v) && v > 0f;

    static Scoreboard? ReadScoreboard(ref Reader r)
    {
        uint tick = r.U32();
        int flags = r.U8();
        if (flags > 15) return null;   // unknown flags (protocol 46: bit 3, spectators)
        int limit = r.U16(); float time = r.F32();
        SeizeGroundInfo? seize = null;
        if ((flags & 4) != 0)
        {
            float capture = r.F32(), neutralise = r.F32(); int score = r.U16(); float interval = r.F32();
            int count = r.U8();
            if (count > MaxSnapshotPoints || !Positive(capture) || !Positive(neutralise) || !Positive(interval)) return null;
            var layout = new ControlPointInfo[count];
            for (int k = 0; k < count; k++)
            {
                int length = r.U8();
                if (length > MaxMapName) return null;
                var name = Encoding.ASCII.GetString(r.Bytes(length));
                var center = r.V3(); float radius = r.F32(), halfHeight = r.F32();
                if (!IsMapName(name) || !float.IsFinite(center.X) || !float.IsFinite(center.Y) || !float.IsFinite(center.Z) || !Positive(radius) || !Positive(halfHeight)) return null;
                layout[k] = new ControlPointInfo(name, center, radius, halfHeight);
            }
            seize = new SeizeGroundInfo(capture, neutralise, score, interval, layout);
        }
        int n = r.U8();
        if (n > MaxPlayers || !float.IsFinite(time) || time < 0f) return null;
        var rows = new ScoreEntry[n];
        for (int k = 0; k < n; k++)
        {
            int id = r.I32(), team = r.U8(), playerClass = r.U8(), kills = r.U16(), deaths = r.U16(); ushort appearance = r.U16();
            int equipment = r.U8();   // protocol 40
            int ping = r.U16();   // protocol 50: ms, or UnknownPing
            if (ping > RttEstimator.MaxMs && ping != UnknownPing) return null;
            int rowFlags = r.U8();   // protocol 58
            if ((rowFlags & ~(0x0F | RowCountersFlag)) != 0 || ((rowFlags >> 1) & 7) > MaxSkillStep) return null;   // protocol 96: bits 1-3 the skill step (0..5); protocol 98: bit 4 the counters
            int headshots = r.U8(), assists = r.U8();   // protocol 64
            int captures = 0, uncaptures = 0, defends = 0;
            if ((rowFlags & RowCountersFlag) != 0) { captures = r.U8(); uncaptures = r.U8(); defends = r.U8(); }   // protocol 98 (W4b): only when the row carries them
            int nameLength = r.U8();   // protocol 41: the display name
            if (nameLength > PlayerNames.MaxLength) return null;
            string name = PlayerNames.Sanitise(Encoding.Latin1.GetString(r.Bytes(nameLength)));   // each byte read as one character, so the sanitiser drops any byte outside printable ASCII (ASCII decoding would turn it into a kept '?')
            if (team > (int)Team.Chaos || playerClass >= MaxClasses) return null;
            for (int j = 0; j < k; j++) if (rows[j].PlayerId == id) return null;   // one row per player
            rows[k] = new ScoreEntry(id, (Team)team, playerClass, kills, deaths, appearance, equipment == 255 ? -1 : equipment, name, ping == UnknownPing ? -1 : ping, (rowFlags & 1) != 0, headshots, assists, (rowFlags >> 1) & 7, captures, uncaptures, defends);
        }
        SpectatorEntry[]? spectators = null;
        if ((flags & 8) != 0)
        {
            int listed = r.U8();
            if (listed is 0 or > MaxSpectators) return null;
            spectators = new SpectatorEntry[listed];
            for (int k = 0; k < listed; k++)
            {
                int id = r.I32(), nameLength = r.U8();
                if (nameLength > PlayerNames.MaxLength) return null;
                spectators[k] = new SpectatorEntry(id, PlayerNames.Sanitise(Encoding.Latin1.GetString(r.Bytes(nameLength))));
            }
        }
        return new Scoreboard(tick, (flags & 1) != 0, limit, time, (flags & 2) != 0, rows, seize, spectators);
    }

    /// <summary>A position as a snapshot carries a projectile's: each axis rounded to 1/64 m and clamped to ±131 km (NaN: 0).</summary>
    public static Vector3 Quantize(Vector3 v) => new Vector3(Fixed(v.X), Fixed(v.Y), Fixed(v.Z)) / PositionScale;

    static int Fixed(float v) => float.IsNaN(v) ? 0 : (int)Math.Clamp(MathF.Round(v * PositionScale), -I24Max, I24Max);

    /// <summary>
    /// A player as a slim snapshot record carries it: id, position, velocity, yaw, pitch, grounded, alive, class, slot,
    /// the weapon in that slot (<see cref="PlayerState.Primary"/> or <see cref="PlayerState.Pistol"/>; the other one is
    /// -1), the melee choice, melee step and time (class and melee step one byte each; indices 0..254, else -1), and
    /// whether it is charging (protocol 7) and whether it is throwing (protocol 8), and its jump as a representative phase (protocol 9: Ascent for any jumping phase, Dive for
    /// the dive and recovery, None otherwise), and its team (protocol 10; the class clamped to 0..63), its evade (protocol 13:
    /// <see cref="PlayerState.EvadeTicks"/> up to <see cref="Evade.MaxSlimTicks"/>, the direction; Forward when not evading), and
    /// (protocol 17) the melee step up to <see cref="MaxMeleeStep"/> with its heavy flag, or the reaction (kind, direction, or (protocol 18) the charge's phase and ticks;
    /// ticks up to 255; a reaction clears the step); every other field is default.
    /// </summary>
    /// <summary>A perk index on the wire (protocol 23): 7 bits, <see cref="NoPerk"/> for none (and for an index the field cannot hold).</summary>
    public const int NoPerk = SimConfig.MaxPerks;
    /// <summary>Most rounds left of a burst the own record carries (2 bits).</summary>
    public const int MaxBurstLeft = WeaponSpec.MaxBurstLength - 1;

    /// <summary>The own record's perk word (protocol 23): perk 1 | perk 2 &lt;&lt; 7 | burst rounds left &lt;&lt; 14.</summary>
    static ushort PerkWord(in PlayerState p)
    {
        static int Perk(int i) => i >= 0 && i < NoPerk ? i : NoPerk;
        return (ushort)(Perk(p.Perk1) | (Perk(p.Perk2) << 7) | (Math.Clamp(p.BurstLeft, 0, MaxBurstLeft) << 14));
    }

    static int FromPerk(int v) => v == NoPerk ? -1 : v;

    /// <summary>
    /// The own record's input buffer (protocol 33, feel/buffer-speed; <see cref="InputBuffer"/>): the action (3 bits) and its ticks (4 bits,
    /// at most <see cref="InputBuffer.MaxTicks"/>); none and 0 for an action out of range, and 0 ticks without an action.
    /// </summary>
    static (BufferedAction Action, int Ticks) BufferFields(in PlayerState p) =>
        p.Buffered is > BufferedAction.None and <= BufferedAction.JumpLong ?(p.Buffered, Math.Clamp(p.BufferTicks, 0, InputBuffer.MaxTicks)) : (BufferedAction.None, 0);

    public static PlayerState Slim(PlayerState p)
    {
        var (meleeByte, meleeTime) = MeleeField(p);
        var melee = FromMeleeField(meleeByte, meleeTime)!.Value;
        return new(p.PlayerId, p.Position, p.Velocity, p.Yaw, p.Grounded)
        {
            Pitch = p.Pitch, Alive = p.Alive, Charging = p.Charging, Throwing = p.Throwing, Aiming = p.Aiming,
            Jump = JumpPack.Jumping(p.Jump) ? JumpPhase.Ascent : JumpPack.Pounding(p.Jump) ? JumpPhase.Dive : JumpPhase.None,
            Class = Math.Clamp(p.Class, 0, MaxClasses - 1), Slot = p.Slot, Team = p.Team is Team.SpaceMarines or Team.Chaos ? p.Team : Team.None,
            MeleeStep = melee.Step, MeleeTime = melee.Time, MeleeHeavy = melee.Heavy,
            Reaction = melee.Reaction, ReactionDirection = melee.Direction, ReactionTicks = melee.Ticks, Rush = melee.Rush, RushTicks = melee.RushTicks,
            SprintStop = melee.SprintStop,   // protocol 36
            DamageCount = (byte)(p.DamageCount & 7), DamageShield = p.DamageShield, DamageHealth = p.DamageHealth, DamageFresh = p.DamageFresh, HealthRegenWaived = p.HealthRegenWaived,   // protocol 71 mark, protocol 75 waiver
            Primary = p.Slot == WeaponSlot.Ranged ? FromIndex(Index(p.Primary)) : -1,
            Pistol = p.Slot == WeaponSlot.Pistol ? FromIndex(Index(p.Pistol)) : -1,
            MeleeChoice = FromIndex(Index(p.MeleeChoice)),
            EvadeTicks = Math.Clamp(p.EvadeTicks, 0, Evade.MaxSlimTicks), EvadeDirection = (EvadeDirection)((EvadeByte(p) >> 6) | (((SlotByte(p) >> 1) & 1) << 2)),
            EvadeLanded = (SlotByte(p) & 8) != 0,
            ReadyTicks = MoveFire.ReadyUp(p) || p.RaiseTicks > 0 ? 1 : 0,   // protocol 20: "weapon up" only (batch 4: the evade's trigger lock is the weapon down)
            Brace = (BracePhase)((SlotByte(p) >> 4) & 3), Venting = p.Venting,   // protocol 29: the phase and the vent (not the transition's ticks)
            JumpSlash = (SlotByte(p) & 128) != 0,   // protocol 30
        };
    }

    /// <summary>Largest melee step a record carries (6 bits in protocol 17, 5 since protocol 18).</summary>
    public const int MaxMeleeStep = SimConfig.MaxMeleeSteps;

    /// <summary>The fields a record's melee byte and time carry (<see cref="MeleeField"/>).</summary>
    readonly record struct MeleeFields(int Step, float Time, bool Heavy, ReactionKind Reaction, ReactionDirection Direction, int Ticks, RushPhase Rush, int RushTicks,
        bool SprintStop = false);

    /// <summary>
    /// The melee byte and time of a player record: during a reaction (protocol 17), bit 7 set, the kind (1..3) in bits 2..3, the
    /// clip direction in bits 0..1 and the reaction ticks (0..255, a whole number) as the time; during a charge (protocol 18),
    /// bit 5 set and the phase in bits 0..1 (1..2; protocol 30: bits 0..2, 1..6 with the dash attack's phases), its ticks as the time; otherwise the melee step (0..31) in bits 0..4, the
    /// heavy flag in bit 6 (only with a step) and the attack time. A reaction ends an attack and a charge, and a charge never
    /// overlaps an attack, so at most one is under way (a reaction wins, then a charge). Protocol 36 (feel/locks-sprint-stop): with no step, reaction or
    /// charge, the sprint stop (<see cref="PlayerState.SprintStop"/>, which none of them overlaps) is bit 6 with step 0 and time 0.
    /// </summary>
    static (byte Byte, float Time) MeleeField(in PlayerState p)
    {
        if (p.Reaction is ReactionKind.Interrupt or ReactionKind.Stun or ReactionKind.Stagger)
            return ((byte)(128 | ((int)p.Reaction << 2) | ((int)p.ReactionDirection & 3)), Math.Clamp(p.ReactionTicks, 0, Reaction.MaxTicks));
        if (p.Rush is >= RushPhase.Rush and <= RushPhase.DashCollision)
            return ((byte)(32 | (int)p.Rush), Math.Clamp(p.RushTicks, 0, Rush.MaxTicks));   // protocol 30: the phase in bits 0..2
        int step = Math.Clamp(p.MeleeStep, 0, MaxMeleeStep);
        if (step == 0 && p.SprintStop) return (64, 0f);   // protocol 36: the sprint stop
        return ((byte)(step | (step > 0 && p.MeleeHeavy ? 64 : 0)), p.MeleeTime);
    }

    /// <summary>
    /// fix/dead-melee-direction: the melee direction an own record carries: the attack's while the melee field (<see cref="MeleeField"/>) carries an attack, else Forward. A reaction or a
    /// charge takes that field, and the reader refuses a direction without an attack, so a stale direction would cost every snapshot until it clears.
    /// </summary>
    static EvadeDirection WireMeleeDirection(in PlayerState p) => (MeleeField(p).Byte & (128 | 32 | 31)) is > 0 and <= 31 ? p.MeleeDirection : EvadeDirection.Forward;

    static bool WholeTicks(float time, int max) => time >= 0f && time <= max && time == MathF.Floor(time);

    /// <summary>The fields of a melee byte and time (<see cref="MeleeField"/>), or null when malformed.</summary>
    static MeleeFields? FromMeleeField(int b, float time)
    {
        if ((b & 128) != 0)
        {
            int kind = (b >> 2) & 3;
            if ((b & 0x70) != 0 || kind == 0 || !WholeTicks(time, Reaction.MaxTicks)) return null;
            return new MeleeFields(0, 0f, false, (ReactionKind)kind, (ReactionDirection)(b & 3), (int)time, RushPhase.None, 0);
        }
        if ((b & 32) != 0)
        {
            int phase = b & 7;   // protocol 30: bits 0..2 (1..6)
            if ((b & 0x58) != 0 || phase is 0 or > (int)RushPhase.DashCollision || !WholeTicks(time, Rush.MaxTicks)) return null;
            return new MeleeFields(0, 0f, false, ReactionKind.None, ReactionDirection.Front, 0, (RushPhase)phase, (int)time);
        }
        int step = b & 31;
        if ((b & 64) != 0 && step == 0)
            return time == 0f ? new MeleeFields(0, 0f, false, ReactionKind.None, ReactionDirection.Front, 0, RushPhase.None, 0, SprintStop: true) : null;   // protocol 36: the sprint stop (with time 0)
        return new MeleeFields(step, time, (b & 64) != 0, ReactionKind.None, ReactionDirection.Front, 0, RushPhase.None, 0);
    }

    /// <summary>A value as one byte, clamped to 0..255.</summary>
    static byte Byte(int v) => (byte)Math.Clamp(v, 0, byte.MaxValue);

    /// <summary>
    /// The slot byte of a player record: the slot in bit 0; since protocol 14 bit 1 is bit 2 of the evade direction (the
    /// diagonals, 4..7; 0 when not evading); since protocol 20 bit 2 says the weapon is up (M31: ready or raising); since protocol 24
    /// bit 3 says a jump-pack dash is in its landing part (M44: <see cref="PlayerState.EvadeLanded"/>; 0 when not evading); since protocol 29 bits 4..5
    /// the brace and bit 6 the vent; since protocol 30 bit 7 says a pound phase (dive, recovery) is the sword slash's (<see cref="PlayerState.JumpSlash"/>); since protocol 31
    /// also, in the take-off and on the lift-off tick, that a slash press is buffered (feel/jump-pack).
    /// </summary>
    static byte SlotByte(in PlayerState p) =>
        (byte)(((int)p.Slot & 1) | (Math.Clamp(p.EvadeTicks, 0, Evade.MaxSlimTicks) > 0 && ((int)p.EvadeDirection & 4) != 0 ? 2 : 0)
            | (MoveFire.ReadyUp(p) || p.RaiseTicks > 0 ? 4 : 0) | (Math.Clamp(p.EvadeTicks, 0, Evade.MaxSlimTicks) > 0 && p.EvadeLanded ? 8 : 0)
            | (BraceOnWire(p) << 4) | (p.Venting ? 64 : 0) | ((JumpPack.Pounding(p.Jump) || p.Jump is JumpPhase.TakeOff or JumpPhase.Ascent) && p.JumpSlash ? 128 : 0));

    /// <summary>
    /// The brace phase a record carries (protocol 29; slot byte bits 4..5): a transition (entering, exiting) only with its ticks (1..<see cref="Brace.MaxTicks"/>),
    /// else as braced when exiting and none when entering (a state the simulation never leaves a tick in; kept readable).
    /// </summary>
    static int BraceOnWire(in PlayerState p) => p.Brace switch
    {
        BracePhase.Braced => 2,
        BracePhase.Entering => p.BraceTicks > 0 ? 1 : 0,
        BracePhase.Exiting => p.BraceTicks > 0 ? 3 : 2,
        _ => 0,
    };

    /// <summary>
    /// The own record's Reload byte: Reload held (bit 1), Detonate held (bit 2); protocol 29: a brace transition's ticks (clamped to 1..<see cref="Brace.MaxTicks"/>)
    /// in bits 3..7 (low 5) and bit 0 (bit 5); 0 outside a transition.
    /// </summary>
    static byte ReloadByte(in PlayerState p)
    {
        int ticks = BraceOnWire(p) is 1 or 3 ? Math.Clamp(p.BraceTicks, 1, Brace.MaxTicks) : 0;
        return (byte)((p.ReloadHeld ? 2 : 0) | (p.DetonateHeld ? 4 : 0) | ((ticks & 31) << 3) | ((ticks >> 5) & 1));
    }

    /// <summary>The evade byte of a player record: direction bits 0..1 in bits 6..7, ticks clamped to 0..63 below; 0 when not evading.</summary>
    static byte EvadeByte(in PlayerState p)
    {
        int ticks = Math.Clamp(p.EvadeTicks, 0, Evade.MaxSlimTicks);
        return (byte)(ticks == 0 ? 0 : ticks | (((int)p.EvadeDirection & 3) << 6));
    }

    static ushort Ammo(int count) => (ushort)Math.Clamp(count, 0, ushort.MaxValue);
    static ushort Count(int count) => (ushort)Math.Clamp(count, 0, ushort.MaxValue);
    /// <summary>A player id in the kill feed: 0..65535 (the server allocates ids in that range); anything else is written as 0 (none).</summary>
    static ushort Id16(int id) => id is >= 0 and <= ushort.MaxValue ? (ushort)id : (ushort)0;
    /// <summary>The class (clamped to 0..63) in the low 6 bits, the team (<see cref="Team"/>; an unknown value is None) in the top 2.</summary>
    static byte ClassAndTeam(in PlayerState p) =>
        (byte)(Math.Clamp(p.Class, 0, MaxClasses - 1) | ((p.Team is Team.SpaceMarines or Team.Chaos ? (int)p.Team : 0) << 6));
    /// <summary>An index as one byte: 0..254; anything else (none, or too large to send) is <see cref="NoIndex"/>.</summary>
    static byte Index(int index) => index is >= 0 and < NoIndex ? (byte)index : NoIndex;
    static int FromIndex(byte b) => b == NoIndex ? -1 : b;

    sealed class Writer : IDisposable
    {
        byte[] _buffer = ArrayPool<byte>.Shared.Rent(SnapshotBudget);
        public int Length { get; private set; }

        public Span<byte> Reserve(int count)
        {
            int start = Length;
            int end = checked(start + count);
            if (end > _buffer.Length) Grow(end);
            Length = end;
            return _buffer.AsSpan(start, count);
        }

        void Grow(int capacity)
        {
            var larger = ArrayPool<byte>.Shared.Rent(capacity);
            _buffer.AsSpan(0, Length).CopyTo(larger);
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = larger;
        }

        public void SetU8(int index, byte value) => _buffer[index] = value;
        public void U8(byte v) => Reserve(1)[0] = v;
        public void U16(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Reserve(2), v);
        public void I16(short v) => U16((ushort)v);
        public void U32(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Reserve(4), v);
        public void I32(int v) => U32((uint)v);
        public void U64(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Reserve(8), v);
        public void F32(float v) => U32(BitConverter.SingleToUInt32Bits(v));
        public void V3(Vector3 v) { F32(v.X); F32(v.Y); F32(v.Z); }
        public void I24(int v)
        {
            var bytes = Reserve(3);
            bytes[0] = (byte)v;
            bytes[1] = (byte)(v >> 8);
            bytes[2] = (byte)(v >> 16);
        }
        public void Bytes(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Reserve(bytes.Length));
        public byte[] ToArray() => _buffer.AsSpan(0, Length).ToArray();
        public void Dispose() => ArrayPool<byte>.Shared.Return(_buffer);
    }

    ref struct Reader(ReadOnlySpan<byte> data)
    {
        readonly ReadOnlySpan<byte> _d = data;
        int _p;
        public bool AtEnd => _p == _d.Length;
        public byte U8() => _d[_p++];
        public ushort U16() { var v = BinaryPrimitives.ReadUInt16LittleEndian(_d.Slice(_p, 2)); _p += 2; return v; }
        public short I16() => (short)U16();
        public uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(_d.Slice(_p, 4)); _p += 4; return v; }
        public int I32() => (int)U32();
        public ulong U64() { var v = BinaryPrimitives.ReadUInt64LittleEndian(_d.Slice(_p, 8)); _p += 8; return v; }
        public float F32() => BitConverter.UInt32BitsToSingle(U32());
        public Vector3 V3() => new(F32(), F32(), F32());
        public int I24() { int v = _d[_p] | (_d[_p + 1] << 8) | (_d[_p + 2] << 16); _p += 3; return (v << 8) >> 8; }
        public ReadOnlySpan<byte> Bytes(int n) { var s = _d.Slice(_p, n); _p += n; return s; }
    }
}

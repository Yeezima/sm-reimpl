using System.Numerics;
using SmSim;

namespace SmNet;

/// <summary>
/// The client's connection. <see cref="NoAnswer"/> (fix/connect-timeout): nothing parseable came back to the Hellos for <see cref="ClientOptions.ConnectTimeout"/>
/// (no server there, or one of another version that drops the Hello unread); the client stops and says so (<see cref="ConnectFailure"/>).
/// </summary>
public enum ClientStatus { Connecting, Connected, Rejected, Disconnected, NoAnswer }

/// <summary>
/// The local player's hits on others over some snapshots (protocol 12; <see cref="GameClient.TakeHits"/>): how many, the
/// shield and health damage dealt (to 0.1), kills, and the latest hit: victim id, head zone, whether it killed, melee, blast;
/// the victim's health and shield after it (to 1/255 of the maximum).
/// </summary>
/// <param name="LastArmoured">Protocol 22: the latest hit struck the victim's raised armour shield (else flesh; hit feedback).</param>
public sealed record HitReport(int Hits, float ShieldDamage, float HealthDamage, int Kills, int LastVictim, bool LastHead, bool LastKilled, bool LastMelee, bool LastSplash,
    float VictimHealth, float VictimShield, bool LastArmoured = false);

/// <summary>Client tuning. All values are provisional prototype defaults (docs/architecture.md), not original values.</summary>
public sealed record ClientOptions
{
    /// <summary>
    /// The remote players' interpolation delay: fixed with <see cref="AdaptiveInterpolation"/> off (the old 100 ms), else the start value until the adaptive estimate has
    /// enough snapshots.
    /// </summary>
    public TimeSpan InterpolationDelay { get; init; } = TimeSpan.FromMilliseconds(100);
    /// <summary>Ticks the newest input should reach the server ahead of the tick that applies it (absorbs jitter).</summary>
    public int TargetInputLead { get; init; } = 2;

    // ---- net/responsive (ours; GameClient.Responsive.cs) ----
    /// <summary>The input lead kept by a smooth clock slew in a tight band (false: the old whole-tick steps; Godot <c>--old-input-lead</c>).</summary>
    public bool SmoothInputLead { get; init; } = true;
    /// <summary>The slew acts when the filtered lead is this many ticks off the target (ours: 0.75, a steady report one tick off).</summary>
    public double LeadBand { get; init; } = 0.75;
    /// <summary>How much slower or faster the client's ticks run while the lead is steered (ours: 4 %, a tick of lead in about 0.8 s).</summary>
    public double LeadSlew { get; init; } = 0.04;
    /// <summary>Protocol 65: the lead steered on the server's input slack to a tick plus the measured jitter (false: the integer lead at <see cref="TargetInputLead"/>; Godot <c>--lead-ticks</c>).</summary>
    public bool PreciseLead { get; init; } = true;
    /// <summary>Ticks of slack kept for lost packets in the precise steering (ours: 1, one lost input batch survived; inputs repeat in every batch).</summary>
    public double LeadLossTicks { get; init; } = 1;
    /// <summary>ms added to the precise steering's target (ours).</summary>
    public double LeadMarginMs { get; init; } = 5;
    /// <summary>The own marine drawn from the newest predicted tick toward a speculative next one (false: between the previous tick and the newest; Godot <c>--old-own-draw</c>).</summary>
    public bool DrawOwnAhead { get; init; } = true;
    /// <summary>feel/flight-camera (ours): the own draw and the client's tick schedule read one steady clock per frame (<see cref="FrameClock"/>, given the frame delta in
    /// <see cref="GameClient.Update(Func{uint, PlayerInput}, bool, double)"/>), with a bounded run-on past a due tick (<see cref="ViewSmoothing.RunOnTicks"/>); false: the wall clock
    /// at each read and the clamp at fraction 1 (Godot <c>--old-draw-clock</c>).</summary>
    public bool SteadyDrawClock { get; init; } = true;
    /// <summary>feel/flight-camera (ours): a tick's step in the drawn own position is taken up by a critically damped spring that carries its state across ticks
    /// (<see cref="GameClient.DrawBlendRate"/>); false: the linear blend over <see cref="GameClient.DrawBlendTicks"/> re-seeded every tick (Godot <c>--old-draw-blend</c>).</summary>
    public bool SmoothDrawBlend { get; init; } = true;
    /// <summary>feel/flight-camera (ours): with the spring blend, at a stop (the new draw pair moves less than half as fast as the old: a landing, a wall) the tick's step is
    /// taken from the way the drawn marine went, so it does not overshoot and spring back; false: the step from the old pair's line carried on (Godot <c>--old-landing-step</c>).</summary>
    public bool StopStep { get; init; } = true;
    /// <summary>perf-batch1-1209 L4 (ours, latency): an update that ran one tick starting the own movement (the move stick or keys from rest to moving, <see cref="GameClient.MoveStart"/>)
    /// with a step of at most one tick's travel at run speed (<see cref="GameClient.StartDrawnAtOnce"/>) shows the new draw pair at once instead of blending its step out, so the start is drawn
    /// on the frame that sampled it (it showed a frame later); other ticks, several ticks in one update and larger start steps blend as before.
    /// Presentation only: the prediction, the inputs sent and the server are unchanged. False: the step blended as before (Godot <c>--old-move-edge</c>).</summary>
    public bool MoveEdgeAtOnce { get; init; } = true;
    /// <summary>feel/flight-camera (ours): a reconciliation correction is faded up to <see cref="ViewSmoothing.CorrectionFadeLimit"/> (speed and replay length); false: the fixed
    /// <see cref="ViewSmoothing.TeleportDistance"/> (Godot <c>--old-correction-fade</c>).</summary>
    public bool SpeedAwareFade { get; init; } = true;
    /// <summary>The interpolation delay follows the snapshots (<see cref="InterpolationDelayEstimator"/>; false: <see cref="InterpolationDelay"/> fixed; Godot <c>--interp-delay</c>).</summary>
    public bool AdaptiveInterpolation { get; init; } = true;
    /// <summary>The adaptive delay's floor (ours: 1.5 30 Hz ticks, 50 ms; the owner 2026-11-09: as low as it plays well).</summary>
    public TimeSpan MinInterpolationDelay { get; init; } = TimeSpan.FromSeconds(1.5 / 30.0);
    /// <summary>
    /// net/responsive: how far past the newest snapshot remote players are carried on (ticks, along their last two snapshots' motion) when the render tick outruns it (a late
    /// snapshot); 0: they wait at the newest, as before (Godot <c>--no-extrapolation</c>). Ours: 1 tick.
    /// </summary>
    public double MaxExtrapolationTicks { get; init; } = 1;
    /// <summary>The adaptive delay's ceiling: the server's lag-compensation bound (<c>ServerOptions.MaxInterpolationDelay</c>, 100 ms).</summary>
    public TimeSpan MaxInterpolationDelay { get; init; } = TimeSpan.FromMilliseconds(100);
    /// <summary>Inputs repeated in every packet, so a few lost packets lose no input.</summary>
    public int InputRedundancy { get; init; } = 8;
    public TimeSpan HelloInterval { get; init; } = TimeSpan.FromMilliseconds(250);
    /// <summary>No snapshot for this long while connected means the server is gone.</summary>
    public TimeSpan ServerTimeout { get; init; } = TimeSpan.FromSeconds(5);
    /// <summary>
    /// fix/connect-timeout (ours): while connecting, no answer to the Hellos for this long (no Challenge, Welcome or Reject; counted from the first Hello, again
    /// from the end of the map load a Challenge started) gives up with <see cref="ClientStatus.NoAnswer"/> instead of waiting forever.
    /// </summary>
    public TimeSpan ConnectTimeout { get; init; } = ConnectFailure.DefaultTimeout;
    /// <summary>Unacknowledged inputs kept for replay; older ones are dropped (the server ignores them anyway).</summary>
    public int MaxHistory { get; init; } = 240;
    /// <summary>Correction errors kept for diagnostics (oldest dropped first).</summary>
    public int MaxCorrectionSamples { get; init; } = 100_000;
    /// <summary>Loads the map a server names (from this machine's install). Null: flat ground only.</summary>
    public Func<string, LoadedMap?>? LoadMap { get; init; }
    /// <summary>
    /// Polish pass P2 (ours): starts the map load off the caller's thread and returns the job the client polls each update (<see cref="IMapLoad"/>); the Hello with the map
    /// hash goes out once the job is complete, and the connect timeout waits meanwhile, as it did for the synchronous load. Null, or a null return: <see cref="LoadMap"/> as before.
    /// </summary>
    public Func<string, IMapLoad?>? BeginLoadMap { get; init; }
    /// <summary>
    /// Bot loadouts (2026-11-07, ours): called once the Challenge has named the map and it is loaded, before the Hello that joins; returns the options to join with
    /// (the request fields of the Hello). Lets a test bot choose its Classic PvP loadout only on a Classic map. Null: the options stay. No wire change.
    /// </summary>
    public Func<string, ClientOptions, ClientOptions>? ReviseOnMap { get; init; }
    /// <summary>The class to play (index into <see cref="SimConfig.Classes"/>), or <see cref="Protocol.ServerDefaultClass"/>.</summary>
    public byte RequestedClass { get; init; } = Protocol.ServerDefaultClass;
    /// <summary>The primary to play: index into the class's primary choices (<see cref="Loadouts.Choices"/>), or <see cref="Protocol.DefaultChoice"/>.</summary>
    public byte RequestedPrimary { get; init; } = Protocol.DefaultChoice;
    /// <summary>The pistol to play: index into the class's pistol choices, or <see cref="Protocol.DefaultChoice"/>.</summary>
    public byte RequestedPistol { get; init; } = Protocol.DefaultChoice;
    /// <summary>The melee weapon to play: index into the class's <see cref="ClassLoadout.MeleeChoices"/>, or <see cref="Protocol.DefaultChoice"/>.</summary>
    public byte RequestedMelee { get; init; } = Protocol.DefaultChoice;
    /// <summary>The thrown item to carry: index into the class's <see cref="ClassLoadout.EquipmentChoices"/>, or <see cref="Protocol.DefaultChoice"/> (protocol 8).</summary>
    public byte RequestedEquipment { get; init; } = Protocol.DefaultChoice;
    /// <summary>The side to play (protocol 10; <see cref="Team.None"/>: the class's side). The server may move the player to balance the sides.</summary>
    public Team RequestedSide { get; init; }
    /// <summary>Protocol 99 (batch 11; ours): the player's nickname from Options, Interface (or <c>--nickname</c>), sent in the Hello; "" for none (the player shows as "P&lt;id&gt;"). A change
    /// applies at the next join. The server ignores it for a test bot and a spectator.</summary>
    public string Nickname { get; init; } = "";

    // ---- custom classes and appearances (protocol 22) ----
    /// <summary>Perk slot 1: index into the class's <see cref="ClassLoadout.PerkChoices"/>, or <see cref="Protocol.DefaultChoice"/> (the class default perk).</summary>
    public byte RequestedPerk1 { get; init; } = Protocol.DefaultChoice;
    /// <summary>Perk slot 2: index into the class's perk choices, or <see cref="Protocol.DefaultChoice"/> (none).</summary>
    public byte RequestedPerk2 { get; init; } = Protocol.DefaultChoice;
    /// <summary>Protocol 44 (Weapon Versatility, Tactical only): the second primary, an index into the class's primary choices, or <see cref="Protocol.DefaultChoice"/> (none).</summary>
    public byte RequestedSecond { get; init; } = Protocol.DefaultChoice;
    /// <summary>The appearance for each race (the server uses the one of the side it puts the player on); default: the original look.</summary>
    public AppearanceCode SpaceMarineAppearance { get; init; }
    public AppearanceCode ChaosAppearance { get; init; }
    /// <summary>Protocol 28: the look worn while playing the Ork Boy (0..4, <see cref="Races.OrkLooks"/>), or <see cref="Races.OrkLookAutomatic"/> (by player id).</summary>
    public byte OrkLook { get; init; } = Races.OrkLookAutomatic;
    /// <summary>The bytes of an own emblem by hash (from the profile's emblem files), or null; the server pulls the ones the setup names. Null: none served.</summary>
    public Func<EmblemHash, byte[]?>? EmblemSource { get; init; }
    /// <summary>Whether others' custom emblems are pulled and shown (<c>--no-custom-emblems</c> / the settings toggle: the fallback badge instead).</summary>
    public bool CustomEmblems { get; init; } = true;
    /// <summary>The catalogue's limits per race, to re-sanitize codes the server sends (null: the structure only).</summary>
    public AppearanceLimits? SpaceMarineLimits { get; init; }
    public AppearanceLimits? ChaosLimits { get; init; }
    /// <summary>How often an unacknowledged Setup is sent again.</summary>
    public TimeSpan SetupResendInterval { get; init; } = TimeSpan.FromMilliseconds(250);
    /// <summary>The same player id is queried at most this often.</summary>
    public TimeSpan AppearanceQueryInterval { get; init; } = TimeSpan.FromMilliseconds(500);
    /// <summary>Emblem pulls at once, retries after a timeout (after <see cref="EmblemRetryDelay"/>), and how long a failed hash is left alone.</summary>
    public int MaxEmblemPulls { get; init; } = 4;
    public int EmblemPullRetries { get; init; } = 2;
    public TimeSpan EmblemRetryDelay { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan EmblemFailureBackoff { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Others' emblems kept in memory (never written to disk); the ones a known appearance shows are never evicted.</summary>
    public int MaxCachedEmblems { get; init; } = 32;
    /// <summary>How often missing emblems of known appearances are wanted again (a skipped or failed pull is retried).</summary>
    public TimeSpan EmblemRecheckInterval { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>M40 T2: remote players are drawn at a smoothed render clock (<see cref="RenderClock"/>); false: re-anchored to every snapshot as before (test aid for before/after numbers).</summary>
    public bool SmoothRenderClock { get; init; } = true;
    /// <summary>feel/melee-lock: the client picks melee locks (<see cref="MeleeLock.Choose"/>); false sends none (test aid <c>--no-melee-lock</c>, before/after numbers).</summary>
    public bool MeleeLock { get; init; } = true;
    /// <summary>Protocol 37 (test aid): this client is a test bot (<c>--bot</c>); the Hello says so, and a server with <c>--bot-damage-scale</c> scales the damage it deals.</summary>
    public bool Bot { get; init; }
    /// <summary>Protocol 46 (ours; observer tooling): join as a spectator (<c>client.cmd --observe</c>). The client has no player: it predicts and sends no input (only the
    /// acknowledgements that keep the connection alive) and receives everyone's snapshots; <see cref="GameClient.Predicted"/> stays empty.</summary>
    public bool Observer { get; init; }

    // ---- fix/stall-keepalive (ours; GameClient.KeepAlive.cs) ----
    /// <summary>
    /// A background thread keeps the server from timing this player out while the main thread is blocked (a first draw that compiles shaders for 13 s, a driver stall): off by
    /// default so the engine-free tests stay single-threaded; the Godot client turns it on (test aid <c>--no-stall-keepalive</c> turns it off). It only runs on a transport
    /// that allows a second sending thread (<see cref="IClientTransport.ThreadSafeSend"/>).
    /// </summary>
    public bool StallKeepAlive { get; init; }
    /// <summary>No <see cref="GameClient.Update"/> for this long counts as a stall, and the keep-alive starts.</summary>
    public TimeSpan KeepAliveAfter { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>While stalled, one keep-alive this often.</summary>
    public TimeSpan KeepAliveInterval { get; init; } = TimeSpan.FromSeconds(0.5);
    /// <summary>A stall longer than this gets no more keep-alives, so a client that is truly hung still times out on the server.</summary>
    public TimeSpan KeepAliveBound { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Host rules M2 (owner 2026-12-01: "Players automatically swap to the server they joins active profile, and follow it if it changes later"): a Challenge naming another Classic PvP content
    /// profile stops this join before its Hello with <see cref="GameClient.SwitchProfileTo"/> set, so the owner of the client joins again on that profile (<see cref="ProfileFollow"/>). Off by
    /// default (engine-free tests and tools keep the refusal); the Godot client turns it on (restore switch <c>--no-profile-follow</c>).
    /// </summary>
    public bool FollowServerProfile { get; init; }

    /// <summary>Host rules M2: the profile switches already made in a row for this join (the Godot client counts them across its views); at <see cref="ProfileFollow.MaxSwitches"/> the join is
    /// refused instead of switching again (<see cref="ProfileFollow.Decide"/>).</summary>
    public int ProfileSwitchesSoFar { get; init; }

    // ---- net/responsive (ours; GameClient.Latency.cs) ----
    /// <summary>The latency readout (<see cref="NetLatencyReadout"/>): seconds between two <c>NETLAT</c> lines; 0 (default): off unless <c>SM_NET_LATENCY</c> is set.</summary>
    public double LatencyReadout { get; init; }
    /// <summary>Where the readout's lines go (null: the console).</summary>
    public Action<string>? LatencyLog { get; init; }
}

/// <summary>
/// Engine-free client side of the protocol: handshake, per-tick input sampling, prediction of the local player with the
/// shared <see cref="Movement"/> step, reconciliation against authoritative snapshots (replaying unacknowledged inputs),
/// and interpolation of remote players. The Godot client and tests drive it by calling <see cref="Update"/>.
/// </summary>
public sealed partial class GameClient
{
    /// <summary>The config this client plays by: the constructor's base until the Challenge, then <c>RuleSet.Apply(base, the server's rules)</c> (host rules M1, protocol 96).</summary>
    SimConfig _config;
    /// <summary>Host rules M1: the config given to the constructor, before any host rules.</summary>
    readonly SimConfig _baseConfig;
    readonly ulong _contentFingerprint;
    readonly IClientTransport _transport;
    readonly IClock _clock;
    ClientOptions _options;   // changed only by ReviseOnMap while connecting
    readonly uint _nonce;
    readonly SortedList<uint, (PlayerInput Input, PlayerState State)> _history = new();
    const int SnapshotHistoryLength = 64;
    readonly List<(uint Tick, Dictionary<int, PlayerState> Players, Dictionary<int, ProjectileView> Projectiles)> _snapshots = new(SnapshotHistoryLength);
    static readonly Dictionary<int, ProjectileView> NoProjectiles = new();
    /// <summary>Protocol 94: the lean records held through the snapshots they are missing from (<see cref="LeanHold"/>).</summary>
    readonly LeanHold _leanHold = new();
    /// <summary>Protocol 94: the held lean records put back into the newest snapshot (diagnostics and tests; 0 outside a crowded Warfront snapshot).</summary>
    public int LeanHeldIn { get; private set; }
    /// <summary>Protocol 94: whether any snapshot of this connection carried lean records (a crowded Warfront snapshot; never in Classic or Musou Mode).</summary>
    public bool LeanSeen { get; private set; }
    /// <summary>Detonations received and not yet handed out by <see cref="TakeDetonations"/>, with the server tick they arrived at.</summary>
    readonly List<(uint Tick, ProjectileView Blast)> _pendingDetonations = new();
    /// <summary>Projectile ids whose detonation was already queued (a detonation stays in a few snapshots), oldest first.</summary>
    readonly Queue<int> _seenDetonationOrder = new();
    readonly HashSet<int> _seenDetonations = new();
    readonly List<float> _corrections = new();
    TimeSpan _helloSentAt = TimeSpan.MinValue, _nextTickAt, _leadHoldUntil;
    /// <summary>fix/connect-timeout: when the wait for an answer began (the first Hello, or the end of the map load a Challenge started); MinValue before the first Hello.</summary>
    TimeSpan _waitingSince = TimeSpan.MinValue;
    ulong _cookie;
    uint _session;
    uint _latestSnapshotTick;
    /// <summary>The server tick of the newest snapshot received (0 before the first).</summary>
    public uint LatestSnapshotTick => _latestSnapshotTick;
    /// <summary>The current Classic stim release confirmed by the own full record, retained for late presentation frames.</summary>
    public ClassicStimActivation? ConfirmedClassicStim { get; private set; }
    /// <summary>Copies the player IDs in the newest received snapshot, before render interpolation.</summary>
    public void CopyLatestSnapshotPlayerIds(List<int> into)
    {
        into.Clear();
        if (_snapshots.Count != 0) into.AddRange(_snapshots[^1].Players.Keys);
    }
    /// <summary>
    /// The prediction offered to <see cref="Stims.Carry"/> for <paramref name="record"/>. A stim that ends within its item's cooldown keeps what Classic always did (the spread's, only when it was carried or
    /// disagreed): the record's cooldown alone gives its time. A stim that outlasts the cooldown (Musou's x3 stims; stims-1213: Classic Extended's 10 s / 12 s against 6 s, and the faithful Master-Crafted 7 s)
    /// has a tail only the prediction knows, so there the prediction is also found by tick or taken as the newest when none exists (a client stall: before, a NoHistory reconcile dropped the rest of an
    /// Extended stim, up to 4 s / 6 s), but never after a round respawn (the server reset the stim). Mismatch (life, class or weapon differ): Musou offers none, as before; Classic the spread's state, as before
    /// (<see cref="Stims.Carry"/> checks life, class, item, count and cooldown itself).
    /// </summary>
    PlayerState? StimPrediction(PlayerState record, bool respawned, SpreadReconcile.Outcome outcome, uint tick, PlayerState? spreadState)
    {
        if (_config is not { } c) return null;
        bool musou = c.StimBoost.Lifetime > 1f;
        bool outlasts = musou || (Loadouts.Equipment(c, record) is { Stim: { } stim } item && Stims.LifetimeOf(c, stim) > item.Cooldown);
        if (!outlasts) return outcome is SpreadReconcile.Outcome.Carried or SpreadReconcile.Outcome.Mismatch ? spreadState : null;
        if (respawned || outcome is SpreadReconcile.Outcome.RoundRespawn) return null;
        if (outcome is SpreadReconcile.Outcome.Mismatch) return musou ? null : spreadState;
        return _history.TryGetValue(tick, out var h) ? h.State : Predicted;
    }

    bool _hasAuthoritativeState;
    TimeSpan _latestSnapshotAt;

    /// <summary>
    /// Protocol 46 (observer): where the spectator's camera is, in game space (metres). Sent in every batch as its one input (<c>MoveX, MoveY, Yaw</c> = x, y, z; the server
    /// clamps it to the map) so the server picks the projectiles and shots of the snapshots nearest the camera. Null: none sent.
    /// </summary>
    public System.Numerics.Vector3? ObserverCamera { get; set; }

    /// <summary>Protocol 46: this client joined as a spectator (<see cref="ClientOptions.Observer"/>).</summary>
    public bool Observer => _options.Observer;

    public ClientStatus Status { get; private set; } = ClientStatus.Connecting;
    public RejectReason? RejectedBecause { get; private set; }
    public string? RejectDetail { get; private set; }
    public int PlayerId { get; private set; } = -1;
    /// <summary>The client's current tick: the tick of the newest input it has sampled and predicted.</summary>
    public uint Tick { get; private set; }
    public PlayerState Predicted { get; private set; }
    /// <summary>
    /// The predicted state one tick before <see cref="Predicted"/> (after a reconciliation: the replay's last-but-one state). A renderer draws
    /// the own player between ticks with <see cref="DrawPair"/> (M36, feel/controls; not this with <see cref="TickFraction"/>: after an early tick
    /// the drawn pair is the one before; client presentation only: the simulation, collision and shots use <see cref="Predicted"/>).
    /// </summary>
    public PlayerState PreviousPredicted { get; private set; }
    /// <summary>feel/bullets: the predicted state after the input of <paramref name="tick"/> (kept until the server acknowledges the tick), so a shot of a catch-up frame is drawn from its own tick, not the frame's last one.</summary>
    public bool TryPredictedAfter(uint tick, out PlayerState state)
    {
        if (_history.TryGetValue(tick, out var entry)) { state = entry.State; return true; }
        state = default; return false;
    }
    /// <summary>
    /// Move fire (item 1b, review MIN-3): the own state before the input of <paramref name="tick"/> was applied, the state a converged shot of that tick leaves from
    /// (<see cref="SmSim.MoveFire.AimedFrom"/>): the prediction after the tick before while it is kept; the server's state of the tick before when that tick was the last acknowledged
    /// (its prediction is dropped at the acknowledgement: a frame that runs several ticks right after it, R-1); <see cref="PreviousPredicted"/> for the newest tick; else none.
    /// </summary>
    public bool TryPredictedBefore(uint tick, out PlayerState state) =>
        PredictedBefore.Select(tick, t => _history.TryGetValue(t, out var h) ? h.State : null, _acknowledgedTick, _acknowledgedState, Tick, PreviousPredicted, out state);
    /// <summary>The server tick of the newest own full record reconciled from and the authoritative state it gave (<see cref="TryPredictedBefore"/>); 0 none yet.</summary>
    uint _acknowledgedTick;
    PlayerState _acknowledgedState;
    /// <summary>feel/controls: the predicted state one tick before <see cref="PreviousPredicted"/> (drawn while the newest tick ran early, <see cref="DrawPair"/>).</summary>
    PlayerState _prePrevious;
    /// <summary>
    /// How far through the current tick the client is (0 just after a tick ran, 1 when the next is due), see <see cref="ViewSmoothing.TickFraction"/>;
    /// the fraction of <see cref="DrawPair"/> (while the newest tick ran early: through the tick before it, on the schedule). Pair it only with
    /// <see cref="DrawPair"/>'s states, never with <see cref="PreviousPredicted"/> and <see cref="Predicted"/> (after an early tick those are one
    /// tick ahead of it); clip times use <see cref="ClipFraction"/>.
    /// </summary>
    public float TickFraction => DrawFraction();
    /// <summary>feel/controls: the newest tick ran early (<see cref="Update(Func{uint, PlayerInput}, bool, double)"/>) and no scheduled tick has run since; the time it ran.</summary>
    TimeSpan? _earlyRanAt;
    /// <summary>feel/controls: ticks run early on an input edge since the client started (diagnostics, test aids).</summary>
    public int EarlyTicks { get; private set; }

    /// <summary>
    /// The two predicted states to draw the own player between and the fraction (M36; feel/controls). Normally <see cref="PreviousPredicted"/> and
    /// <see cref="Predicted"/> by <see cref="ViewSmoothing.TickFraction"/>. After an early tick, until that tick's scheduled time, the pair before it
    /// on the schedule (<see cref="EarlyTick.DrawsBehind"/>): the drawn position and camera follow the same timeline as without the early tick
    /// (no step, no stall); the early tick's state is drawn from its scheduled time on. Its events, velocity and clips show at once.
    /// </summary>
    public (PlayerState From, PlayerState To, float Fraction) DrawPair()
    {
        double now = DrawNow.TotalSeconds, next = _nextTickAt.TotalSeconds, tick = ScheduledTickSeconds;
        bool behind = EarlyTick.DrawsBehind(_earlyRanAt is not null, now, next, tick);
        // net/responsive: a tick later on the same timeline: the newest tick toward the speculative next (after an early tick, the tick before it toward it).
        if (_options.DrawOwnAhead)
            return behind
                ? (PreviousPredicted, Predicted, ViewSmoothing.TickFraction(now, next - tick, tick))
                : (Predicted, Ahead(), ViewSmoothing.TickFraction(now, next, tick));
        return behind
            ? (_prePrevious, PreviousPredicted, ViewSmoothing.TickFraction(now, next - tick, tick))
            : (PreviousPredicted, Predicted, ViewSmoothing.TickFraction(now, next, tick));
    }

    /// <summary>
    /// The fraction to draw the own player's clips at (a tick back plus this fraction of a tick; feel/controls, <see cref="OwnClipClock"/>): the
    /// <see cref="TickFraction"/>, but after an early tick the time since it ran over the time until the next scheduled tick
    /// (<see cref="EarlyTick.ClipFraction"/>), so a clip it started begins at once and runs on without a stop.
    /// </summary>
    /// <remarks>net/responsive: with <see cref="ClientOptions.DrawOwnAhead"/> the clips follow the drawn position's own fraction (<see cref="DrawPair"/>), with
    /// <see cref="ClipLead"/> one tick ahead outside the early tick's wait.</remarks>
    public float ClipFraction => _options.DrawOwnAhead ? DrawFraction()
        : _earlyRanAt is { } ran
        ? EarlyTick.ClipFraction(DrawNow.TotalSeconds, ran.TotalSeconds, _nextTickAt.TotalSeconds)
        : ViewSmoothing.TickFraction(DrawNow.TotalSeconds, _nextTickAt.TotalSeconds, _config.TickSeconds);

    /// <summary><see cref="DrawPair"/>'s fraction without its states.</summary>
    float DrawFraction() => DrawFraction(0f);

    /// <summary><see cref="DrawFraction()"/> allowed <paramref name="runOn"/> of a tick past 1 (feel/flight-camera: the own drawn position in steady mode).</summary>
    float DrawFraction(float runOn)
    {
        double now = DrawNow.TotalSeconds, next = _nextTickAt.TotalSeconds, tick = ScheduledTickSeconds;
        return EarlyTick.DrawsBehind(_earlyRanAt is not null, now, next, tick) ? ViewSmoothing.TickFraction(now, next - tick, tick, runOn) : ViewSmoothing.TickFraction(now, next, tick, runOn);
    }

    // ---- feel/flight-camera: the steady frame clock (FrameClock) ----
    readonly FrameClock _frameClock = new();
    TimeSpan _frameNow;
    bool _frameSteady;
    /// <summary>The clock the own draw and the tick schedule read (feel/flight-camera): this frame's steady value while <see cref="ClientOptions.SteadyDrawClock"/> and a frame
    /// delta were given to the last <see cref="Update(Func{uint, PlayerInput}, bool, double)"/>, else the live clock.</summary>
    TimeSpan DrawNow => _frameSteady ? _frameNow : _clock.Now;
    /// <summary>Whether the last update ran on the steady frame clock (diagnostics, tests).</summary>
    public bool FrameClockSteady => _frameSteady;
    /// <summary>The clock the own draw reads now (seconds; the steady frame clock's value, or the live clock in the old mode; diagnostics, the flight trace).</summary>
    public double FrameClockValue => DrawNow.TotalSeconds;
    /// <summary>The steady frame clock's error after the last update: real minus value (seconds; 0 in the old mode; diagnostics, the flight trace).</summary>
    public double FrameClockError => _frameSteady ? _frameClock.Error : 0;
    /// <summary>Counts reconciliations that replaced the prediction; <see cref="LastCorrection"/> is the last one's move of the predicted position (new minus old).</summary>
    public int CorrectionSerial { get; private set; }
    public Vector3 LastCorrection { get; private set; }
    /// <summary>feel/flight-camera: the fade limit for <see cref="LastCorrection"/> (metres; <see cref="ViewSmoothing.CorrectionFadeLimit"/> with <see cref="ClientOptions.SpeedAwareFade"/>,
    /// else <see cref="ViewSmoothing.TeleportDistance"/>): the renderer's <see cref="CorrectionOffset.Add"/> snaps a longer one.</summary>
    public float LastCorrectionLimit { get; private set; } = ViewSmoothing.TeleportDistance;
    /// <summary>Round trip measured during the handshake.</summary>
    public TimeSpan HandshakeRoundTrip { get; private set; }
    /// <summary>For each snapshot: distance between what the client had predicted for that server tick and the server's state.</summary>
    public IReadOnlyList<float> CorrectionErrors => _corrections;

    public GameClient(SimConfig config, ulong contentFingerprint, IClientTransport transport, IClock clock, ClientOptions? options = null, uint nonce = 1)
    {
        _config = _baseConfig = config; _contentFingerprint = contentFingerprint; _transport = transport; _clock = clock;
        _options = options ?? new ClientOptions(); _nonce = nonce;
        RememberOwnEmblems(_options.SpaceMarineAppearance, _options.ChaosAppearance, replace: true);
        StartLatency();   // net/responsive: the readout, when asked for
    }

    /// <summary>
    /// Processes received packets, then runs every client tick that is due, sampling one input per tick. With <paramref name="tickNow"/>
    /// (feel/controls: a game button was pressed or let go since the last sample) the next tick also runs now when no scheduled tick ran in this
    /// update and the client is not already a tick ahead of its schedule (<see cref="EarlyTick.Allowed"/>): the input keeps its tick number and the
    /// schedule is kept. Early ticks can follow one another (one per scheduled tick); the client is never more than one tick ahead.
    /// </summary>
    /// <param name="frameDelta">feel/flight-camera: the frame's delta (seconds). Given (finite, not negative) with <see cref="ClientOptions.SteadyDrawClock"/>, the tick schedule and
    /// the own draw run on the steady <see cref="FrameClock"/>; NaN (the default: a replayed demo, tests): the live clock, as before.</param>
    public void Update(Func<uint, PlayerInput> sampleInput, bool tickNow = false, double frameDelta = double.NaN)
    {
        MarkUpdated();   // fix/stall-keepalive: the main thread is alive
        var real = _clock.Now;
        if (_options.SteadyDrawClock && double.IsFinite(frameDelta) && frameDelta >= 0)
        {
            _frameNow = TimeSpan.FromSeconds(_frameClock.Step(real.TotalSeconds, frameDelta));   // feel/flight-camera
            _frameSteady = true;
        }
        else { _frameSteady = false; _frameClock.Reset(); }
        NoteUpdateGap(real);   // net/responsive: a stall of this client is not the link's jitter
        // net/responsive: the drawn own position's course before this update's snapshots and ticks (ahead drawing; GameClient.Responsive.cs).
        var drawnBefore = Status == ClientStatus.Connected ? DrawnOnCourse(DrawNow) : null;
        uint tickBefore = Tick;
        bool? movingBefore = MovingAt(Tick);   // perf-batch1-1209 L4
        int correctionBefore = CorrectionSerial;
        var scheduleBefore = _nextTickAt;   // a lead jump moves it (net/responsive)
        while (_transport.TryReceiveView(out var packet))
        {
            var message = Protocol.Read(packet);
            if (message is null && Protocol.IsSnapshot(packet)) RefuseSnapshot();
            if (message is null) RefuseUnreadableChallenge(packet);   // host rules review F1: another protocol's Challenge (GameClient.Rules.cs)
            switch (message)
            {
                case Challenge c when c.Nonce == _nonce && Status == ClientStatus.Connecting:
                    if (!TakeChallengeRules(c)) break;   // host rules M1: an unreadable rules blob is a refusal (GameClient.Rules.cs)
                    _cookie = c.Cookie;
                    _helloSentAt = TimeSpan.MinValue;   // answer the challenge right away
                    // One load per connection attempt: a later Challenge naming another map (a confused or hostile
                    // sender) cannot make the client load again and again.
                    if (!_mapAttempted)
                    {
                        _mapAttempted = true;
                        if (!BeginMapLoad(c.Map)) LoadMap(c.Map);   // polish pass P2: off the main thread when the client offers it
                        // Loading (and the host drawing the map for the first time) can stall; answer on the next update
                        // so the stall does not count as round-trip time.
                        _deferHello = true;
                    }
                    break;
                case Welcome w when w.Nonce == _nonce && Status == ClientStatus.Connecting: OnWelcome(w); break;
                case Reject r when r.Nonce == _nonce && (Status == ClientStatus.Connecting || (Status == ClientStatus.Connected && r.Reason == RejectReason.Kicked)):   // protocol 97: a kick arrives while connected
                    Status = ClientStatus.Rejected; RejectedBecause = r.Reason; RejectDetail = r.Detail; break;
                case Snapshot s when Status == ClientStatus.Connected: OnSnapshot(s); break;
                case Scoreboard b when Status == ClientStatus.Connected && (Scoreboard is null || b.ServerTick > Scoreboard.ServerTick): Scoreboard = b; OnScoreboardAppearances(b); NoteNames(b); break;
                case Message m and (SetupAck or Appearance or BlobRequest or BlobChunk) when Status == ClientStatus.Connected: OnAppearanceMessage(m); break;
                case EnemyBars eb when Status == ClientStatus.Connected: OnBars(eb); break;   // protocol 44 (GameClient.Bars.cs)
                case KillInfo ki when Status == ClientStatus.Connected: OnKillInfo(ki); break;   // protocol 96 (GameClient.KillInfo.cs)
                case RewardEvents re when Status == ClientStatus.Connected: OnRewards(re); break;   // W4b, protocol 98 (GameClient.Rewards.cs)
                case MapVoteOffer vo when Status == ClientStatus.Connected: OnMapVoteOffer(vo); break;   // W4b, protocol 98 (GameClient.MapVote.cs)
                case DevCancelSync sync when Status == ClientStatus.Connected: OnDevCancelSync(sync); break;   // cancel-editor (GameClient.Dev.cs)
                case DevTuneSync tune when Status == ClientStatus.Connected: OnDevTuneSync(tune); break;   // tuning-panel, protocol 101 (GameClient.Tune.cs)
                case DevState dev when Status == ClientStatus.Connected: OnDevState(dev); break;   // protocol 80 (GameClient.Dev.cs)
                case PickupUpdate p when Status == ClientStatus.Connected: OnPickups(p); break;   // protocol 26 (GameClient.Pickups.cs)
                case ExtrasUpdate x when Status == ClientStatus.Connected: OnExtras(x); break;   // added content's envelope (GameClient.Envelope.cs)
            }
        }

        var now = _clock.Now;
        if (Status == ClientStatus.Connecting)
        {
            // polish pass P2: a map load running off the main thread: no Hello and no timeout until it is complete (as the synchronous load blocked both).
            if (_mapLoad is not null) { _waitingSince = now; if (!PollMapLoad()) return; }
            // The map load and the host's first draw of it can stall for seconds: the wait for the Welcome starts again after them.
            if (_deferHello) { _deferHello = false; _waitingSince = now; return; }
            if (_waitingSince == TimeSpan.MinValue) _waitingSince = now;
            else if (ConnectFailure.TimedOut(now, _waitingSince, _options.ConnectTimeout)) { Status = ClientStatus.NoAnswer; return; }
            if (_helloSentAt == TimeSpan.MinValue || now - _helloSentAt >= _options.HelloInterval)
            {
                _transport.Send(Protocol.Write(new Hello(Protocol.Version, _contentFingerprint, _config.Hash(), _nonce, Milliseconds(now), _cookie, _mapHash, _options.RequestedClass,
                    _options.RequestedPrimary, _options.RequestedPistol, _options.RequestedMelee, _options.RequestedEquipment, (byte)_options.RequestedSide,
                    _options.RequestedPerk1, _options.RequestedPerk2, _options.SpaceMarineAppearance, _options.ChaosAppearance, _options.OrkLook, (byte)((_options.Bot ? Hello.BotFlag : 0) | (_options.Observer ? Hello.SpectatorFlag : 0)), _options.RequestedSecond, _options.Nickname)));
                _helloSentAt = now;
            }
            return;
        }
        if (Status != ClientStatus.Connected) return;
        if (now - _latestSnapshotAt > _options.ServerTimeout) { Status = ClientStatus.Disconnected; return; }
        StepAppearance();
        StepRenderClock(now);
        StepLatency(now, tickNow);   // net/responsive: the readout (nothing without it)

        var tickLength = TimeSpan.FromSeconds(CurrentTickSeconds);   // net/responsive: stretched or shortened while the lead is slewed
        var sched = _frameSteady ? _frameNow : now;   // feel/flight-camera: the ticks run on the clock the own draw reads, so a due tick always runs before the draw
        bool ticked = false;
        while (sched >= _nextTickAt)
        {
            _earlyRanAt = null;
            StepTick(sampleInput);
            _nextTickAt += tickLength; _scheduledTick = tickLength;
            ticked = true;
        }
        // feel/controls: an input edge runs the next tick now (EarlyTick). Its number, its one tick of simulation and the schedule are unchanged.
        // A scheduled tick that ran in this update already sampled the edge: no second tick (it would only use up the one-tick allowance).
        if (tickNow && !ticked && EarlyTick.Allowed(sched.TotalSeconds, _nextTickAt.TotalSeconds, CurrentTickSeconds))
        {
            StepTick(sampleInput);
            _nextTickAt += tickLength; _scheduledTick = tickLength;
            _earlyRanAt = sched;
            EarlyTicks++;
        }
        // perf-batch1-1209 L4: a movement start is shown at once (the step left in, MoveEdgeAtOnce) when this update ran one tick and the step is at most a tick's travel at run speed;
        // every other tick, lead jump, several ticks in one update or larger start step is blended (net/responsive: no jump in the drawn own position).
        bool atOnce = false;
        if (Tick != tickBefore && MoveStart(movingBefore, MovingAt(Tick)))
        {
            MoveStarts++;
            float? step = PendingDrawStep(drawnBefore, correctionBefore);
            LastMoveStartStep = step ?? float.NaN;
            atOnce = _options.MoveEdgeAtOnce && StartDrawnAtOnce(true, Tick - tickBefore, step, _config.RunSpeed * (float)_config.TickSeconds);
            if (atOnce) MoveStartsAtOnce++;
        }
        if ((Tick != tickBefore || _nextTickAt != scheduleBefore + tickLength * (Tick - tickBefore)) && !atOnce) BlendDrawnStep(drawnBefore, sched, correctionBefore);
        NoteDrawnFrame();   // feel/flight-camera
    }

    /// <summary>Samples, predicts and sends the next tick's input.</summary>
    void StepTick(Func<uint, PlayerInput> sampleInput)
    {
        Tick++;
        if (_options.Observer)
        {
            // Protocol 46: a spectator has no player to drive: an empty batch (the session and the newest snapshot acknowledged) keeps it connected and lets the server
            // drop what it kept for it. One a tick, as a player's batches go.
            PlayerInput[] camera = ObserverCamera is { } at ? [new PlayerInput(Tick, at.X, at.Y, at.Z, InputButtons.None)] : [];
            var observed = new InputBatch(camera, _session, _latestSnapshotTick);
            _lastBatch = observed;
            _transport.Send(Protocol.Write(observed));
            return;
        }
        // The view tick tells the server which past world this input was aimed at (lag compensation).
        // Quantized as the wire will carry it, so the prediction steps exactly the input the server applies.
        // fix/hitboxes (protocol 37): the view tick is the tick at or before the render tick, the fraction how far toward the next one (the server rewinds there).
        var (viewTick, viewFraction) = ViewOf(RenderTick());
        // sim/player-collision (protocol 43): the newest snapshot held is the one the movement collides with (GameClient.Bodies.cs).
        var input = Protocol.Quantize(sampleInput(Tick).Sanitized() with { Tick = Tick, ViewTick = viewTick, ViewFraction = viewFraction, BodyTick = BodyTickFor(Tick) });
        // feel/melee-lock (protocol 32): the melee lock is picked from the others as this client shows them at the input's view tick (the server checks
        // it in its rewound world at the same tick), and the prediction steps with that view.
        // Only on ticks that may lock (MeleeLock.Wants): their view tick is moved to the nearest snapshot this client holds, so its view of the others is
        // exactly the server's rewound world at that tick and every lock decision (cone, leash, height, line of sight) agrees (a tick at most: lag compensation
        // of a shot in such a tick moves by as much). Other ticks build no view.
        IReadOnlyDictionary<int, PlayerState>? view = null, lockView = null;   // musou/boss-collision: the lock's view adds added content's targets (the charge's contact keeps the players')
        // feel/buffer-speed: a buffered melee press replayed this tick counts as a press (InputBuffer.Replayed), so it picks or keeps its lock like a fresh one.
        var (lockState, lockInput) = InputBuffer.Replayed(Predicted, Match.Predicted(_latestSnapshotTick, input), _config);
        if (_options.MeleeLock && MeleeLock.Wants(lockState, lockInput) && HeldSnapshotTick(RenderTick()) is uint held)
        {
            input = input with { ViewTick = held, ViewFraction = 0f };   // fix/hitboxes: exactly the held snapshot
            view = ViewAt(held);
            lockView = ExtrasSolids is null ? view : LockViewAt(held, Predicted);
            // feel/melee-charge-2: the lock held last tick, else the one remembered from the last attack or charge (MeleeLock.LockMemory), so a quick follow-up keeps its target.
            int previous = MeleeLockTarget > 0 ? MeleeLockTarget : RecentMeleeLock(Tick);
            input = input with { MeleeTarget = MeleeLock.Choose(lockState, lockInput with { ViewTick = held }, lockView, _config, Collision, previous) };
        }
        MeleeLockTarget = input.MeleeTarget;
        if (input.MeleeTarget > 0) (_recentLock, _recentLockTick) = (input.MeleeTarget, Tick);
        _prePrevious = PreviousPredicted;
        PreviousPredicted = Predicted;
        // The raw input is stored and sent (the server drops the attack buttons of a countdown tick itself); only the prediction drops them, by tick (protocol 25).
        SelfEvents events;
        LastBodies = BodiesFor(input);
        var predictedInput = Match.Predicted(_latestSnapshotTick, input);
        if (ExtrasPredictInput is { } executionInput) predictedInput = executionInput(predictedInput, Tick);   // EXTRAS-HOOK: executions: a locked executor steps with no stick and no buttons
        using (PlayerCollision.Use(ClashBodies(Predicted, input, LastBodies)))   // feel/charge-clash: the shove ignores its victim, as on the server
            Predicted = Combat.StepPlayer(Predicted, predictedInput, _config, out events, Collision, lockView);
        // anim/melee-interaction: the charge's contact, stop and turn, as the server resolves them with the same view and bodies (ChargeLock.Predict).
        Predicted = PredictChargeContact(PreviousPredicted, Predicted, input, view, LastBodies);
        Predicted = DevTopUp(Predicted);   // protocol 80: the developer tools' top-up as the server applies it (nothing unless the server announced them)
        if (ExtrasPin is { } executionPin) Predicted = executionPin(Predicted, Tick);   // EXTRAS-HOOK: executions: a locked executor pinned as the server pins it
        if (events != default)
        {
            _ownEvents.Add((Tick, events));
            if (_ownEvents.Count > 256) _ownEvents.RemoveAt(0);
        }
        _history[Tick] = (input, Predicted);
        while (_history.Count > _options.MaxHistory) _history.RemoveAt(0);
        int count = Math.Clamp(_options.InputRedundancy, 0, _history.Count);
        var recent = count == 0 ? [] : new PlayerInput[count];
        for (int i = 0; i < count; i++) recent[i] = _history.GetValueAtIndex(_history.Count - 1 - i).Input;
        var batch = new InputBatch(recent, _session, _latestSnapshotTick);
        _lastBatch = batch;   // fix/stall-keepalive: what the keep-alive repeats
        _transport.Send(Protocol.Write(batch));
        NoteSent(Tick, events.Fired);   // net/responsive: the echo round trip and the readout's shots
    }

    /// <summary>The map the server named in its Challenge ("" for flat ground) and its collision, loaded from this install.</summary>
    public string MapName { get; private set; } = "";
    bool _deferHello, _mapAttempted;
    ulong _mapHash;
    public CollisionWorld? Collision { get; private set; }
    /// <summary>Why the named map could not be loaded (the server will then refuse the map hash), or null.</summary>
    public string? MapError { get; private set; }
    /// <summary>
    /// bots-custom-map-1209: the local reason behind a <see cref="RejectReason.MapMismatch"/> refusal when the map the server named failed to load on this client (its Hello then carried
    /// map hash 0, so the server's refusal reads like a different map): <see cref="MapError"/>; null for any other status or refusal, or when the map loaded.
    /// </summary>
    public string? MapLoadFailure => Status == ClientStatus.Rejected && RejectedBecause == RejectReason.MapMismatch && MapName.Length > 0 ? MapError : null;

    IMapLoad? _mapLoad;

    /// <summary>A map load running off the main thread (polish pass P2); the Hello waits for it.</summary>
    public bool MapLoading => _mapLoad is not null;

    /// <summary>Starts the asynchronous load when the options offer one; false when the synchronous <see cref="LoadMap"/> is to run instead.</summary>
    bool BeginMapLoad(string map)
    {
        if (_options.BeginLoadMap is null || map.Length == 0) return false;
        MapName = map; Collision = null; MapError = null; _mapHash = 0;
        try { _mapLoad = _options.BeginLoadMap(map); }
        catch (Exception e) when (e is not (StackOverflowException or AccessViolationException)) { MapError = $"{e.GetType().Name}: {e.Message}"; return true; }
        return _mapLoad is not null;
    }

    /// <summary>Polls the asynchronous load; true once it is complete (the map taken, or the error kept), false while it runs.</summary>
    bool PollMapLoad()
    {
        if (_mapLoad is null) return true;
        LoadedMap? loaded; string? error;
        try { if (!_mapLoad.Poll(out loaded, out error)) return false; }
        catch (Exception e) when (e is not (StackOverflowException or AccessViolationException)) { loaded = null; error = $"{e.GetType().Name}: {e.Message}"; }
        _mapLoad = null;
        if (error is not null) { MapError = error; return true; }
        if (loaded is null) { MapError = $"map '{MapName}' is not installed"; return true; }
        Collision = loaded.Collision; _mapHash = loaded.Hash;
        if (_options.ReviseOnMap is { } revise) _options = revise(MapName, _options) ?? _options;
        return true;
    }

    void LoadMap(string map)
    {
        MapName = map; Collision = null; MapError = null; _mapHash = 0;
        if (map.Length == 0) return;
        if (_options.LoadMap is null) { MapError = "this client cannot load maps"; return; }
        try
        {
            var loaded = _options.LoadMap(map);
            if (loaded is null) { MapError = $"map '{map}' is not installed"; return; }
            Collision = loaded.Collision; _mapHash = loaded.Hash;
            if (_options.ReviseOnMap is { } revise) _options = revise(map, _options) ?? _options;
        }
        catch (Exception e) when (e is not (StackOverflowException or AccessViolationException))
        {
            // Any failure (corrupt data, out of memory, a reader bug) leaves the client without the map; the server
            // then refuses the map hash, and the reason is kept for the user.
            MapError = $"{e.GetType().Name}: {e.Message}";
        }
    }

    /// <summary>Tells the server this player is leaving (sent three times; UDP is best effort). The client stops here.</summary>
    public void Leave()
    {
        StopKeepAlive();   // fix/stall-keepalive: before the Leaves, so no keep-alive follows them
        if (Status == ClientStatus.Connected)
            for (int i = 0; i < 3; i++) _transport.Send(Protocol.Write(new Leave(_session)));
        Status = ClientStatus.Disconnected;
        _dev = null;   // an announcement belongs to the server that sent it
    }

    void OnWelcome(Welcome w)
    {
        _dev = null;
        var now = _clock.Now;
        // The Welcome echoes the send time of the Hello it answers, so resent Hellos do not shorten the measurement.
        HandshakeRoundTrip = TimeSpan.FromMilliseconds((uint)(Milliseconds(now) - w.EchoSentMs));
        PlayerId = w.PlayerId;
        _session = w.Session;
        _latestSnapshotAt = now;
        Status = ClientStatus.Connected;
        // The server was at w.ServerTick half a round trip ago; inputs need another half to arrive. Aim to be ahead by
        // the whole round trip plus a margin, so each input reaches the server before the tick that applies it.
        double rttTicks = HandshakeRoundTrip.TotalSeconds * _config.TickRate;
        Tick = w.ServerTick + (uint)Math.Ceiling(rttTicks) + (uint)_options.TargetInputLead;
        _nextTickAt = _frameSteady ? _frameNow : now;   // feel/flight-camera: the schedule's clock
        Predicted = default;
        PreviousPredicted = default;
        _prePrevious = default;
        _acknowledgedTick = 0; _acknowledgedState = default;
        ConfirmedClassicStim = null;
        _earlyRanAt = null;
        _drawnLastFrame = null;   // feel/flight-camera
        _tickStretch = 0; _leadFiltered = double.NaN; _slackFiltered = double.NaN; _slackWindow.Clear(); _lossWindow.Clear(); LossTicks = 1; MeasuredLoss = 0; _interpolation.Reset(); JitterGuard = 0; _firstInputTick = Tick + 1;   // net/responsive
        StartKeepAlive();   // fix/stall-keepalive
    }

    /// <summary>
    /// States a server could plausibly send: positions and velocities finite, inside ±100 km and ±1 km/s; finite timers;
    /// a class this config has; weapons this config has (or -1) and a melee choice of that class (or -1); finite heat
    /// values; evade ticks and lock within a byte and a known direction (fields a slim record does not carry are 0 or -1 and pass).
    /// </summary>
    bool Plausible(in PlayerState p) =>
        float.IsFinite(p.Position.X) && float.IsFinite(p.Position.Y) && float.IsFinite(p.Position.Z) && p.Position.Length() < 1e5f
        && float.IsFinite(p.Velocity.X) && float.IsFinite(p.Velocity.Y) && float.IsFinite(p.Velocity.Z) && p.Velocity.Length() < 1e3f
        && float.IsFinite(p.Yaw) && float.IsFinite(p.Pitch) && float.IsFinite(p.Health) && float.IsFinite(p.Shield)
        && float.IsFinite(p.Cooldown) && float.IsFinite(p.OtherCooldown) && float.IsFinite(p.ThirdCooldown) && float.IsFinite(p.ReloadLeft) && float.IsFinite(p.OtherReloadLeft) && float.IsFinite(p.ThirdReloadLeft) && float.IsFinite(p.SinceDamage) && float.IsFinite(p.RespawnLeft)
        && p.MeleeTime is >= 0f and < 1e3f && p.SwitchLeft is >= 0f and < 1e3f
        && p.Class >= 0 && p.Class < _config.Classes.Count
        && p.Primary >= -1 && p.Primary < _config.Weapons.Count && p.Pistol >= -1 && p.Pistol < _config.Weapons.Count
        && p.MeleeChoice >= -1 && p.MeleeChoice < _config.Classes[p.Class].MeleeChoices.Count
        && p.Heat is >= 0f and < 1e6f && p.OtherHeat is >= 0f and < 1e6f && float.IsFinite(p.SinceHeat) && float.IsFinite(p.OtherSinceHeat)
        && p.ChargeTime is >= 0f and < 1e6f && p.PendingLeft is >= 0f and < 1e3f && p.PendingShot >= 0 && p.ProjectilesOut >= 0
        && p.Equipment >= -1 && p.Equipment < _config.Thrown.Count && p.Grenades >= 0
        && p.GrenadeCooldown is >= 0f and < 1e3f && p.ThrowTime is >= 0f and < 1e3f
        && p.EvadeTicks is >= 0 and <= Evade.MaxTicks && p.EvadeLock is >= 0 and <= Evade.MaxTicks && Enum.IsDefined(p.EvadeDirection);

    /// <summary>
    /// A projectile this config can have launched: a weapon it has and a shot of that weapon that launches a projectile, or
    /// (<see cref="ProjectileFlags.Thrown"/>) a thrown item it has.
    /// </summary>
    bool Plausible(ProjectileView q) => Shots.ProjectileOf(_config, q.Weapon, q.Stage, q.Thrown) is not null;

    void OnSnapshot(Snapshot s)
    {
        if (s.ServerTick <= _latestSnapshotTick && _snapshots.Count > 0) return;   // late or duplicate
        foreach (ref readonly var p in s.Players.AsSpan())
            if (!Plausible(p)) { RefuseSnapshot(); return; }   // a broken or hostile server: replaying from it could stall prediction
        var projectiles = s.Projectiles ?? [];
        foreach (var projectile in projectiles)
            if (!Plausible(projectile)) { RefuseSnapshot(); return; }
        RefusedSinceSnapshot = 0;
        NoteSnapshotLatency(s);   // net/responsive: before the arrival is stored (the gap to the previous)
        _latestSnapshotTick = s.ServerTick;
        _latestSnapshotAt = _clock.Now;
        NoteInterpolation(s.ServerTick, _latestSnapshotAt);   // net/responsive: the adaptive interpolation delay
        NoteSnapshotLoss(s.ServerTick, _latestSnapshotAt);   // net/responsive: the lead's loss term
        // The player map stays private; public views copy the selected states. Refill the oldest map once it leaves the window.
        Dictionary<int, PlayerState> players;
        if (_snapshots.Count == SnapshotHistoryLength)
        {
            players = _snapshots[0].Players;
            _snapshots.RemoveAt(0);
            players.Clear();
            players.EnsureCapacity(s.Players.Length);
        }
        else players = new Dictionary<int, PlayerState>(s.Players.Length);
        foreach (ref readonly var p in s.Players.AsSpan()) players.Add(p.PlayerId, p);
        LeanSeen |= s.Lean > 0;
        LeanHeldIn = _leanHold.Apply(s.ServerTick, s.Players, s.Lean, players, _config.TickRate);   // protocol 94: a Warfront AI Marine missing from this snapshot keeps its last record a while (LeanHold); Classic sends no lean records, so nothing
        _snapshots.Add((s.ServerTick, players, projectiles.Length == 0 ? NoProjectiles : projectiles.ToDictionary(q => q.Id)));
        var matchBefore = Match;
        Match = s.Match ?? default;
        // weapons/spread: a round that began since the previous snapshot respawned everyone in place (the server rested every bloom).
        _roundRespawnPending |= _snapshots.Count > 1 && s.Match is { } m && SpreadReconcile.RoundRespawned(matchBefore.Effective(), m.Effective(), m.Mode);   // the countdown travels as Warmup with ticks left (MatchFlowWire)
        Points = s.Points ?? [];
        foreach (var k in s.Kills ?? [])
        {
            if (!_seenKills.Add(k.Sequence)) continue;   // a death repeats in a few snapshots
            _seenKillOrder.Enqueue(k.Sequence);
            while (_seenKillOrder.Count > 256) _seenKills.Remove(_seenKillOrder.Dequeue());
            _pendingKills.Add(k);
            if (_pendingKills.Count > 64) _pendingKills.RemoveAt(0);
        }
        foreach (var q in projectiles)
        {
            if ((q.Flags & ProjectileFlags.Detonated) == 0 || !_seenDetonations.Add(q.Id)) continue;
            _seenDetonationOrder.Enqueue(q.Id);
            while (_seenDetonationOrder.Count > 256) _seenDetonations.Remove(_seenDetonationOrder.Dequeue());
            _pendingDetonations.Add((s.ServerTick, q));
            if (_pendingDetonations.Count > 256) _pendingDetonations.RemoveAt(0);
        }
        foreach (var shot in s.Shots ?? [])
        {
            // Our own shots are drawn from our prediction; a weapon this client does not know is dropped (only an effect is lost).
            if (shot.Shooter == PlayerId || shot.Weapon >= _config.Weapons.Count) continue;
            _pendingShots.Add((s.ServerTick - (uint)Math.Min(shot.Age, (int)s.ServerTick), shot));
            if (_pendingShots.Count > 256) _pendingShots.RemoveAt(0);
        }

        // Only the full record of this client's own player can be replayed from (a slim one lacks ammunition and timers).
        if (s.Self != PlayerId) return;
        if (s.Hits is { } hits) OnHits(hits, s.ServerTick);
        var mine = s.Players.FirstOrDefault(p => p.PlayerId == PlayerId);
        if (mine.PlayerId != PlayerId) return;

        // Until the first authoritative state arrives, predictions start from nothing; do not count them as errors.
        if (_hasAuthoritativeState && _history.TryGetValue(s.ServerTick, out var predictedAtTick))
        {
            _corrections.Add(Vector3.Distance(predictedAtTick.State.Position, mine.Position));
            if (_corrections.Count > _options.MaxCorrectionSamples) _corrections.RemoveRange(0, _corrections.Count - _options.MaxCorrectionSamples);
        }
        _hasAuthoritativeState = true;

        // weapons/spread: the snapshot does not carry the scatter's bloom; keep the prediction's value for that tick (the same inputs
        // gave the server the same one; Spread.Carry rests it when the two disagree on weapon or life). Without a prediction for that tick
        // (before the first prediction, after a stall) the record's rest values stand: the newest prediction is ahead of the snapshot, and its
        // bloom would count the shots in between twice in the replay (review, weapons/spread: a lossy-link test found it).
        // A round respawn in between rests it too (a living player's record matches its prediction on every compared field). After a stall the
        // client restarts from rest while the server may still be warm: only the own tracer and impact picture can differ until the bloom settles.
        mine = SpreadReconcile.Choose(mine, _history.TryGetValue(s.ServerTick, out var predictedSpread) ? predictedSpread.State : null, _roundRespawnPending, out var spreadOutcome);
        bool respawned = _roundRespawnPending;   // the server reset the stim with the round respawn: no prediction carries it
        _roundRespawnPending = false;
        SpreadOutcomes[(int)spreadOutcome]++;
        // perks/inert-2: the combat stims' time left is not on the wire either: derived from the record's item cooldown, past it the prediction's (Stims.Carry).
        // Past the item's cooldown the prediction's time is the only one there is, so it is offered whatever the spread did with it (Stims.Carry checks class, item, count and cooldown itself); before, a spread outcome that rested the bloom dropped the Dreadnought's 30 s power-up to 0 once its cooldown ended (his lifetime outlasts the cooldown; so do Classic Extended's 10 s stims, stims-1213).
        mine = Stims.Carry(_config, mine, StimPrediction(mine, respawned, spreadOutcome, s.ServerTick, predictedSpread.State));   // no entry for that tick: the newest prediction (never 0 for lack of one)
        ConfirmedClassicStim = ClassicStimActivation.Observe(_config, mine, s.ServerTick, respawned ? null : ConfirmedClassicStim);
        if (ExtrasCarry is { } carry) mine = carry(mine, s.ServerTick);   // EXTRAS-HOOK: added content's own timers not on the wire (Musou: the Rapid Fire powerup's PlayerState.FireBoostLeft)

        // Reconcile: take the authoritative state and replay every input the server has not applied yet.
        int acknowledged = 0;
        while (acknowledged < _history.Count && _history.GetKeyAtIndex(acknowledged) <= s.ServerTick) acknowledged++;
        if (acknowledged == _history.Count) _history.Clear();
        else for (int i = acknowledged - 1; i >= 0; i--) _history.RemoveAt(i);
        (_acknowledgedTick, _acknowledgedState) = (s.ServerTick, mine);   // move fire: the state before the tick after it (TryPredictedBefore)
        // After a client stall the snapshot can be ahead of the client's own tick: inputs for the ticks it already
        // contains can never be applied, so resume sampling after it instead of replaying them on top of it (overshoot).
        if (s.ServerTick > Tick)
        {
            // net/responsive: the skipped ticks are spent, so the schedule moves past them too (at most to now); before, the loop then ran them all on top and every stall of
            // the client (a hitch, a load) added its length to the lead.
            if (_options.SmoothInputLead)
            {
                var skipped = _nextTickAt + TimeSpan.FromSeconds(_config.TickSeconds) * (s.ServerTick - Tick);
                var scheduleNow = DrawNow;   // feel/flight-camera: the schedule's clock
                _nextTickAt = skipped < scheduleNow ? skipped : scheduleNow;
                StallSkips++;
            }
            Tick = s.ServerTick;
        }
        var state = mine;
        var beforeLast = mine;
        var twoBefore = mine;   // feel/controls: the state before beforeLast (DrawPair after an early tick)
        // Hooks may re-enter the client. Replay the keys present at the start, independent of later history changes.
        Span<uint> replayTicks = _history.Count <= 64 ? stackalloc uint[_history.Count] : new uint[_history.Count];
        for (int i = 0; i < replayTicks.Length; i++) replayTicks[i] = _history.GetKeyAtIndex(i);
        foreach (uint tick in replayTicks)
        {
            var input = _history[tick].Input;
            twoBefore = beforeLast;
            beforeLast = state;
            var replayBodies = BodiesFor(input);
            var replayInput = Match.Predicted(s.ServerTick, input);
            if (ExtrasPredictInput is { } replayExecutionInput) replayInput = replayExecutionInput(replayInput, tick);   // EXTRAS-HOOK: executions: the replay locks as the first prediction did
            using (PlayerCollision.Use(ClashBodies(state, input, replayBodies)))   // sim/player-collision: the same bodies as when it was first predicted; feel/charge-clash: less the victim
                state = Combat.StepSelf(state, replayInput, _config, out _, out _, Collision,
                    input.MeleeTarget > 0 ? LockViewAt(input.ViewTick, state) : null);   // the stored input is raw: the lock follows the newest snapshot (protocol 25); feel/melee-lock: the view at its view tick, only with a lock
            state = PredictChargeContact(beforeLast, state, input, null, replayBodies);   // anim/melee-interaction
            state = DevTopUp(state);   // protocol 80
            if (ExtrasPin is { } replayPin) state = replayPin(state, tick);   // EXTRAS-HOOK: executions: the replay pinned as the first prediction was
            _history[tick] = (input, state);
        }
        LastCorrection = state.Position - Predicted.Position;
        // feel/flight-camera: what a misprediction could cost over the replayed ticks at this speed; a respawn (the old prediction dead) or a new life snaps at the fixed limit.
        // A round respawn (World.StartRound) also moves a LIVING player to a spawn in one tick: that snaps too (re-review L2).
        LastCorrectionLimit = _options.SpeedAwareFade && Predicted.Alive && state.Alive && !respawned
            ? ViewSmoothing.CorrectionFadeLimit(MathF.Max(Predicted.Velocity.Length(), MathF.Max(state.Velocity.Length(), mine.Velocity.Length())), _history.Count, _config.TickSeconds)
            : ViewSmoothing.TeleportDistance;
        CorrectionSerial++;
        _prePrevious = twoBefore;
        PreviousPredicted = beforeLast;
        Predicted = state;

        // Steer the lead without skipping tick numbers (net/responsive: a smooth slew in a tight band; GameClient.Responsive.cs). There is no feedback until
        // the server has received an input.
        SteerLead(s, _clock.Now);
    }

    HitView _hitTotals;   // the server's totals start at zero when the player joins
    HitReport? _pendingHits;

    /// <summary>The change in the server's running hit totals since the previous snapshot, added to the pending report.</summary>
    void OnHits(HitView h, uint serverTick)
    {
        int count = (h.Hits - _hitTotals.Hits) & 0xFFFF;
        // More than half the counter's range at once can only be totals going backwards (a server that restarted them):
        // take them as the new baseline without reporting anything.
        if (count > 0 && count < 0x8000)
        {
            float shield = ((h.ShieldTenths - _hitTotals.ShieldTenths) & 0xFFFF) / 10f, health = ((h.HealthTenths - _hitTotals.HealthTenths) & 0xFFFF) / 10f;
            int kills = (h.Kills - _hitTotals.Kills) & 0xFF;
            var p = _pendingHits;
            var body = VictimBody(h.LastVictim);   // Ork O5: the victim's own maxima (the Ork Boy's body; equal to the marine's in Parity)
            _pendingHits = new HitReport((p?.Hits ?? 0) + count, (p?.ShieldDamage ?? 0f) + shield, (p?.HealthDamage ?? 0f) + health, (p?.Kills ?? 0) + kills,
                h.LastVictim, (h.LastFlags & HitFlags.Head) != 0, (h.LastFlags & HitFlags.Killed) != 0, (h.LastFlags & HitFlags.Melee) != 0, (h.LastFlags & HitFlags.Splash) != 0,
                h.VictimHealth * body.HealthMax, h.VictimShield * body.ShieldMax, (h.LastFlags & HitFlags.Armoured) != 0);
            NoteHitsLatency(serverTick, (h.LastFlags & (HitFlags.Melee | HitFlags.Splash)) == 0);   // net/responsive: the readout's shot-hit
        }
        _hitTotals = h;
    }

    /// <summary>
    /// The body a hit's victim fills its health and shield fractions from (Ork O5): its class's own (<see cref="SimConfig.For"/>, as
    /// <see cref="Loadouts.Body"/> starts from) as the newest snapshot knows the victim; the config's own when the victim is not in it.
    /// Others' perks are not on the wire, so a perk's maxima (Iron Halo) are not applied (as before).
    /// </summary>
    SimConfig VictimBody(int victim) =>
        HitBars.BodyOf(_config, _snapshots.Count > 0 && _snapshots[^1].Players.TryGetValue(victim, out var v) ? v.Class : null);

    /// <summary>
    /// This player's hits on others since the last call (protocol 12), summed, with the latest hit's victim and the victim's
    /// health and shield after it; null when there were none. For a hit marker and the target's name and health bar.
    /// A lost snapshot loses nothing (the server sends running totals).
    /// </summary>
    public HitReport? TakeHits()
    {
        var report = _pendingHits;
        _pendingHits = null;
        return report;
    }

    readonly List<KillView> _pendingKills = new();
    readonly Queue<int> _seenKillOrder = new();
    readonly HashSet<int> _seenKills = new();

    /// <summary>The match as of the newest snapshot (protocol 10): state, winner, ticks left and team scores.</summary>
    public MatchView Match { get; private set; }

    bool _roundRespawnPending;
    /// <summary>weapons/spread: how many reconciles ended in each <see cref="SpreadReconcile.Outcome"/> (diagnostics and tests).</summary>
    public int[] SpreadOutcomes { get; } = new int[Enum.GetValues<SpreadReconcile.Outcome>().Length];
    /// <summary>The control points as of the newest snapshot (protocol 11; Seize Ground), in the scoreboard layout's order.</summary>
    public IReadOnlyList<ControlPointView> Points { get; private set; } = [];
    /// <summary>The newest scoreboard (rules and every player's kills and deaths), or null before the first.</summary>
    public Scoreboard? Scoreboard { get; private set; }

    readonly Dictionary<int, string> _names = new();
    /// <summary>The ids in <see cref="_names"/>, oldest name first (for the cap).</summary>
    readonly Queue<int> _nameOrder = new();
    /// <summary>Most names kept (players who left included); beyond it the oldest names of players not on the newest scoreboard go (ours).</summary>
    public const int MaxKeptNames = 256;

    /// <summary>
    /// names/bot-lore (protocol 41): the name to show for a player: the newest scoreboard's name, else the last one any scoreboard gave it this session
    /// (a player who left stays named in the kill feed and the summary; ids are not reused while the server runs), else "P&lt;id&gt;".
    /// </summary>
    public string NameOf(int playerId) => PlayerNames.Display(playerId, _names.GetValueOrDefault(playerId));

    /// <summary>Whether the scoreboard has given this player a name (a bot today).</summary>
    public bool HasName(int playerId) => _names.ContainsKey(playerId);

    void NoteNames(Scoreboard b)
    {
        foreach (var e in b.Players)
        {
            string name = PlayerNames.Sanitise(e.Name);
            if (name.Length > 0)
            {
                if (_names.TryAdd(e.PlayerId, name)) _nameOrder.Enqueue(e.PlayerId);
                else _names[e.PlayerId] = name;
            }
            else _names.Remove(e.PlayerId);
        }
        // The cap: drop the oldest names of players the board no longer lists (and ids already removed); listed players keep theirs.
        int guard = _nameOrder.Count;
        while ((_names.Count > MaxKeptNames || _nameOrder.Count > 2 * MaxKeptNames) && guard-- > 0)
        {
            int id = _nameOrder.Dequeue();
            if (!_names.ContainsKey(id)) continue;
            if (Array.Exists(b.Players, e => e.PlayerId == id)) { _nameOrder.Enqueue(id); continue; }
            _names.Remove(id);
        }
    }

    /// <summary>How many names this client keeps (tests: the cap).</summary>
    public int KeptNames => _names.Count;

    /// <summary>
    /// perks/inert-2 (protocol 40): another player's equipment item as the newest scoreboard names it (index into <see cref="SimConfig.Thrown"/>),
    /// or -1 when unknown (no scoreboard yet, no row, none). Slim snapshot records carry no equipment.
    /// </summary>
    public int EquipmentOf(int playerId)
    {
        if (Scoreboard is not { } b) return -1;
        foreach (var e in b.Players) if (e.PlayerId == playerId) return e.Equipment;
        return -1;
    }

    /// <summary>Kill-feed entries received since the last call, each once (oldest first; at most 64 kept).</summary>
    public IReadOnlyList<KillView> TakeKills()
    {
        var kills = _pendingKills.ToList();
        _pendingKills.Clear();
        return kills;
    }

    readonly RenderClock _renderClock = new();
    TimeSpan _renderClockAt;

    /// <summary>Snapshots that found this client behind the server after a stall (its tick moved up, the schedule with it; net/responsive; diagnostics).</summary>
    public int StallSkips { get; private set; }

    /// <summary>The remote players' interpolation delay in use now.</summary>
    public TimeSpan CurrentInterpolationDelay =>
        _options.AdaptiveInterpolation && double.IsFinite(_interpolation.DelaySeconds) ? TimeSpan.FromSeconds(_interpolation.DelaySeconds) : _options.InterpolationDelay;

    /// <summary>The raw estimate of the server tick to show: the newest snapshot's tick plus the time since it was processed, minus the interpolation delay.</summary>
    double RawRenderTick()
    {
        double serverTickNow = _latestSnapshotTick + (_clock.Now - _latestSnapshotAt).TotalSeconds * _config.TickRate;
        return serverTickNow - CurrentInterpolationDelay.TotalSeconds * _config.TickRate;
    }

    /// <summary>Once per update: advances the smoothed render clock by the time since the last update toward <see cref="RawRenderTick"/> (M40 T2).</summary>
    void StepRenderClock(TimeSpan now)
    {
        double dt = (now - _renderClockAt).TotalSeconds;
        _renderClockAt = now;
        if (!_options.SmoothRenderClock || _snapshots.Count == 0) return;
        _renderClock.Update(RawRenderTick(), dt, _config.TickRate);
    }

    /// <summary>
    /// fix/hitboxes (protocol 37): an input's view of a render tick: the whole tick at or before it and the fraction toward the next, quantized as the wire
    /// carries it (1/256; a fraction that would round to the next tick stays just below it). Before the first tick (or not finite): (0, 0).
    /// </summary>
    public static (uint Tick, float Fraction) ViewOf(double renderTick)
    {
        if (!double.IsFinite(renderTick) || renderTick <= 0) return (0, 0f);
        double whole = Math.Floor(renderTick);
        float fraction = (float)(renderTick - whole);
        return ((uint)Math.Min(whole, uint.MaxValue), Math.Clamp(MathF.Floor(fraction * Protocol.ViewFractionScale), 0f, Protocol.ViewFractionScale - 1f) / Protocol.ViewFractionScale);
    }

    /// <summary>The (fractional) server tick remote players are currently shown at (smoothed: <see cref="RenderClock"/>; fixed within one update).</summary>
    double RenderTick()
    {
        if (_snapshots.Count == 0) return 0;
        return _options.SmoothRenderClock && _renderClock.Started ? _renderClock.Value : RawRenderTick();
    }

    /// <summary>
    /// Remote players interpolated <see cref="ClientOptions.InterpolationDelay"/> behind the newest server time.
    /// Returns the server tick shown (fractional) and the states. These are slim (<see cref="Protocol.Slim"/>): health,
    /// shield, ammunition and timers of other players are not sent and read as 0.
    /// </summary>
    public (double Tick, IReadOnlyList<PlayerState> Players) RemotePlayers()
    {
        if (_snapshots.Count == 0) return (0, []);
        double renderTick = RenderTick();
        int after = FirstSnapshotAtOrAfter(renderTick);
        if (after < 0 && _options.MaxExtrapolationTicks > 0 && _snapshots.Count >= 2) return (renderTick, Extrapolated(renderTick));
        if (after <= 0)
        {
            var players = _snapshots[after < 0 ? ^1 : 0].Players;
            var held = new List<PlayerState>(players.Count);
            foreach (var p in players.Values) if (p.PlayerId != PlayerId) held.Add(p);
            return (renderTick, held);
        }
        var (t0, p0, _) = _snapshots[after - 1];
        var (t1, p1, _) = _snapshots[after];
        float alpha = (float)((renderTick - t0) / (t1 - t0));
        ExtrapolatedTicks = 0;
        var result = new List<PlayerState>(p0.Count);
        foreach (var (id, a) in p0)
        {
            if (id == PlayerId) continue;
            if (!p1.TryGetValue(id, out var b)) { result.Add(a); continue; }
            // A respawn (the countdown's, a round's, a death's) is a jump, not a run: shown at the old place until the pair ends, not streaked across the map.
            if (Vector3.Distance(a.Position, b.Position) > ViewSmoothing.TeleportDistance * Math.Max(1.0, t1 - t0)) { result.Add(a); continue; }
            // sim/hammer-180 review: across a strike change into or out of a Dir 180 strike the yaw stays the older snapshot's, as its strike is (Hammer180Draw.HoldsYaw).
            float yaw = Hammer180Draw.HoldsYaw(_config, a, b) ? a.Yaw : LerpAngle(a.Yaw, b.Yaw, alpha);
            result.Add(a with { Position = Vector3.Lerp(a.Position, b.Position, alpha), Velocity = Vector3.Lerp(a.Velocity, b.Velocity, alpha), Yaw = yaw });
        }
        return (renderTick, result);
    }

    /// <summary>Ticks remote players were last carried past the newest snapshot (net/responsive; 0 when interpolated; diagnostics and the readout).</summary>
    public double ExtrapolatedTicks { get; private set; }

    /// <summary>
    /// net/responsive: the render tick is past the newest snapshot (it is late): every other player carried on along its motion between the last two snapshots for at most
    /// <see cref="ClientOptions.MaxExtrapolationTicks"/> past the newest, then held; a teleport (a respawn) or a player missing from the one before stays where the newest has it.
    /// </summary>
    List<PlayerState> Extrapolated(double renderTick)
    {
        var (t0, p0, _) = _snapshots[^2];
        var (t1, p1, _) = _snapshots[^1];
        double ahead = Math.Clamp(renderTick - t1, 0, _options.MaxExtrapolationTicks);
        ExtrapolatedTicks = ahead;
        float k = t1 > t0 ? (float)(ahead / (t1 - t0)) : 0f;
        var result = new List<PlayerState>(p1.Count);
        foreach (var (id, b) in p1)
        {
            if (id == PlayerId) continue;
            if (!b.Alive || !p0.TryGetValue(id, out var a) || !a.Alive || Vector3.Distance(a.Position, b.Position) > ViewSmoothing.TeleportDistance * Math.Max(1.0, t1 - t0)) { result.Add(b); continue; }
            result.Add(b with { Position = b.Position + (b.Position - a.Position) * k });
        }
        return result;
    }

    /// <summary>feel/melee-lock: the melee lock sent with the newest input (a player id; 0 none). Presentation (camera nudge, distance clips) reads it.</summary>
    public int MeleeLockTarget { get; private set; }

    int _recentLock;
    uint _recentLockTick;

    /// <summary>
    /// feel/melee-charge-2 (ours): the last lock sent while it is at most <see cref="MeleeLock.LockMemory"/> old at tick <paramref name="tick"/>, else 0. Offered to
    /// <see cref="MeleeLock.Choose"/> as its previous lock; the server accepts it only where <see cref="MeleeLock.Target"/> does, as any other.
    /// </summary>
    int RecentMeleeLock(uint tick) =>
        _recentLock > 0 && tick >= _recentLockTick && (tick - _recentLockTick) * (double)_config.TickSeconds <= MeleeLock.LockMemory + 1e-6 ? _recentLock : 0;

    /// <summary>
    /// feel/melee-lock: the other players as this client shows them at server tick <paramref name="tick"/> (an input's view tick): interpolated
    /// between the snapshots around it as <see cref="RemotePlayers"/> does, the newest snapshot past them, the oldest before them; null before the first.
    /// The own player is left out. The server checks the lock in its world as it was at the same tick (<c>World.SeenBy</c>).
    /// </summary>
    public IReadOnlyDictionary<int, PlayerState>? ViewAt(uint tick)
    {
        if (_snapshots.Count == 0) return null;
        int after = FirstSnapshotAtOrAfter(tick);
        if (after <= 0 || _snapshots[after].Tick == tick)
        {
            var (t, players, _) = _snapshots[after < 0 ? ^1 : after];
            return Between(t, players, t, players, tick, PlayerId);
        }
        var (t0, p0, _) = _snapshots[after - 1];
        var (t1, p1, _) = _snapshots[after];
        return Between(t0, p0, t1, p1, tick, PlayerId);
    }

    /// <summary>
    /// feel/melee-lock: the players other than <paramref name="self"/> at <paramref name="tick"/> between two snapshots (as <see cref="RemotePlayers"/> draws
    /// them): positions, velocities and yaws interpolated; a player who moved farther than a teleport (<see cref="ViewSmoothing.TeleportDistance"/> a tick: a
    /// respawn) or is missing from the second stays where the first had it. At either snapshot's tick, that snapshot exactly.
    /// </summary>
    public static Dictionary<int, PlayerState> Between(uint t0, IReadOnlyDictionary<int, PlayerState> p0, uint t1, IReadOnlyDictionary<int, PlayerState> p1, uint tick, int self)
    {
        bool atSecond = tick == t1 && t1 != t0;
        var view = new Dictionary<int, PlayerState>(atSecond ? p1.Count : p0.Count);
        if (atSecond) { foreach (var (id, b) in p1) if (id != self) view[id] = b; return view; }
        float alpha = t1 > t0 ? (float)Math.Clamp((double)((long)tick - t0) / (t1 - t0), 0.0, 1.0) : 0f;
        foreach (var (id, a) in p0)
        {
            if (id == self) continue;
            if (alpha <= 0f || !p1.TryGetValue(id, out var b) || Vector3.Distance(a.Position, b.Position) > ViewSmoothing.TeleportDistance * Math.Max(1.0, t1 - t0)) { view[id] = a; continue; }
            view[id] = a with { Position = Vector3.Lerp(a.Position, b.Position, alpha), Velocity = Vector3.Lerp(a.Velocity, b.Velocity, alpha), Yaw = LerpAngle(a.Yaw, b.Yaw, alpha) };
        }
        return view;
    }

    // Render and prediction queries usually name one of the newest few snapshots.
    int FirstSnapshotAtOrAfter(double tick)
    {
        int i = _snapshots.Count - 1;
        if (i < 0 || !(_snapshots[i].Tick >= tick)) return -1;
        while (i > 0 && _snapshots[i - 1].Tick >= tick) i--;
        return i;
    }

    /// <summary>feel/melee-lock: the tick of the held snapshot nearest <paramref name="renderTick"/> (the older one on a tie), or null before the first.</summary>
    uint? HeldSnapshotTick(double renderTick)
    {
        uint? best = null; double bestGap = double.MaxValue;
        foreach (var (t, _, _) in _snapshots)
        {
            double gap = Math.Abs(t - renderTick);
            if (gap < bestGap) { best = t; bestGap = gap; }
        }
        return best;
    }

    /// <summary>
    /// The newest snapshot's projectiles in flight, not interpolated (night/weapon-fx: the own plasma shots are shown from here, so a released charge is
    /// not drawn <see cref="ClientOptions.InterpolationDelay"/> late). Empty before the first snapshot.
    /// </summary>
    public IEnumerable<ProjectileView> NewestProjectiles() =>
        _snapshots.Count == 0 ? [] : _snapshots[^1].Projectiles.Values.Where(q => (q.Flags & ProjectileFlags.Detonated) == 0);

    /// <summary>
    /// Projectiles in flight or at rest, interpolated like remote players (<see cref="ClientOptions.InterpolationDelay"/>
    /// behind the newest server time; clients do not predict projectiles). Detonated ones are left out (see
    /// <see cref="TakeDetonations"/>). Positions are quantized to 1/64 m by the protocol.
    /// </summary>
    public IReadOnlyList<ProjectileView> Projectiles()
    {
        if (_snapshots.Count == 0) return [];
        double renderTick = RenderTick();
        int after = FirstSnapshotAtOrAfter(renderTick);
        if (after <= 0) return Live(_snapshots[after < 0 ? ^1 : 0].Projectiles).ToList();
        var (t0, _, q0) = _snapshots[after - 1];
        var (t1, _, q1) = _snapshots[after];
        float alpha = (float)((renderTick - t0) / (t1 - t0));
        var result = new List<ProjectileView>();
        foreach (var a in Live(q0))
            result.Add(q1.TryGetValue(a.Id, out var b) && b.Weapon == a.Weapon && b.Stage == a.Stage && b.Thrown == a.Thrown
                ? a with { Position = Vector3.Lerp(a.Position, b.Position, alpha) }
                : a);
        return result;

        static IEnumerable<ProjectileView> Live(Dictionary<int, ProjectileView> all) => all.Values.Where(q => (q.Flags & ProjectileFlags.Detonated) == 0);
    }

    /// <summary>
    /// Detonations to draw now, each once: those received whose snapshot tick the interpolated view has reached (so a
    /// blast shows when the drawn projectile gets there). Weapon, stage and the Thrown flag name the projectile (its blasts are
    /// <see cref="ProjectileSpec.AllSplashes"/> of <see cref="Shots.ProjectileOf(SimConfig, int, int, bool)"/>; a lingering one
    /// lasts its Lifetime). A detonation in snapshots that were all lost is not seen.

    /// </summary>
    public IReadOnlyList<ProjectileView> TakeDetonations() => TakeDetonations(null);

    /// <summary>
    /// fx/tracers-impact: as <see cref="TakeDetonations()"/>, but a detonation of a projectile <paramref name="drawnAhead"/> names (the client draws the own charged
    /// plasma ball from the newest snapshot, not the interpolated view) is due as soon as it arrives, so that its blast shows the frame its ball is gone, not 100 ms later.
    /// </summary>
    public IReadOnlyList<ProjectileView> TakeDetonations(Func<int, bool>? drawnAhead)
    {
        if (_pendingDetonations.Count == 0) return [];
        double renderTick = RenderTick();
        bool Due((uint Tick, ProjectileView Blast) d) => d.Tick <= renderTick || drawnAhead?.Invoke(d.Blast.Id) == true;
        var due = _pendingDetonations.Where(Due).Select(d => d.Blast).ToList();
        _pendingDetonations.RemoveAll(Due);
        return due;
    }

    readonly List<(uint Tick, ShotView Shot)> _pendingShots = new();
    readonly List<(uint Tick, SelfEvents Events)> _ownEvents = new();

    /// <summary>
    /// The own player's predicted events (M26b, for sounds): each tick's <see cref="SelfEvents"/> (a shot left, its stage, a
    /// melee hit step, a throw, a jump-pack event) as the prediction stepped it, each once, oldest first. Replays after a
    /// correction do not add any; a predicted event the server then overrules is not taken back.
    /// </summary>
    public IReadOnlyList<(uint Tick, SelfEvents Events)> TakeOwnEvents()
    {
        if (_ownEvents.Count == 0) return [];
        var list = _ownEvents.ToList();
        _ownEvents.Clear();
        return list;
    }

    /// <summary>
    /// Other players' ray and cone shots to draw now (protocol 16), each once, oldest first: those received whose firing tick
    /// (the snapshot's tick minus <see cref="ShotView.Age"/>) the interpolated view has reached, so a tracer leaves the
    /// shooter where it is drawn. The end point is absolute (world space, 1/32 m steps); the start is the shooter's muzzle as
    /// drawn. Shots in lost snapshots, and any the server could not fit, are not seen. Own shots never arrive.
    /// </summary>
    public IReadOnlyList<ShotView> TakeShots()
    {
        if (_pendingShots.Count == 0) return [];
        double renderTick = RenderTick();
        var due = _pendingShots.Where(d => d.Tick <= renderTick).Select(d => d.Shot).ToList();
        _pendingShots.RemoveAll(d => d.Tick <= renderTick);
        return due;
    }

    static uint Milliseconds(TimeSpan t) => (uint)(long)t.TotalMilliseconds;

    static float LerpAngle(float a, float b, float t)
    {
        float d = (b - a) % (2 * MathF.PI);
        if (d > MathF.PI) d -= 2 * MathF.PI; else if (d < -MathF.PI) d += 2 * MathF.PI;
        return a + d * t;
    }
}

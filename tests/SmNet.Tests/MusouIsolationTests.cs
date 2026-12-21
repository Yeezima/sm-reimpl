using System.Numerics;
using System.Security.Cryptography;
using SmNet;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// Added content "Musou" (MU0, the switch; design section A): Musou must not change the existing modes at all. Golden values captured on main
/// 35deb39 (protocol 49) BEFORE any Musou hook landed, and pinned here: the config hash of a synthetic config and of the default config in the
/// faithful and the extended profile, and a scripted 900-tick World replay (4 players, 2 a side, on the flat placeholder ground: hit-scan fire,
/// grenades, melee combos and charges) as SHA-256 over every tick's <see cref="Protocol.Write(Message)"/> of the snapshot (once per player as its
/// own full record), the match's state and scores, and the kill log. Core folder (not <c>Extras/</c>), so it also runs in <c>faithful-build.cmd</c>.
/// Synthetic fixtures defined here only (do not change them: the goldens depend on every value).
/// </summary>
public class MusouIsolationTests(ITestOutputHelper output)
{
    // ---------------------------------------------------------------- the fixture (do not change: pinned)

    static readonly WeaponSpec Rifle = new("iso_rifle", WeaponSlot.Ranged, TriggerKind.FullAuto, 9f, 0.12f, 30, 270, 1.2f, 250f, 45f, 70f, 0.8f, 2.5f, 1f, 0.5f, 0.5f);
    static readonly WeaponSpec Pistol = new("iso_pistol", WeaponSlot.Pistol, TriggerKind.SemiAuto, 20f, 0.3f, 8, 64, 1.2f, 120f, 30f, 60f, 0.5f, 3f, 1f, 0.6f, 0.6f);
    static readonly MeleeStep Light = new(1f, 0.2f, 0.4f, 0.6f, 0.5f, 0.7f, 25f, 10f, 3.5f);
    static readonly MeleeStep Heavy = new(1.2f, 0.3f, 0f, 0f, 0.8f, 0.9f, 45f, 10f, 3.5f) { PrimaryReaction = new(0f, ReactionKind.Stun) };

    static Vector2[] Line(float metres, int samples) => [.. Enumerable.Range(0, samples + 1).Select(k => new Vector2(0f, metres * k / samples))];
    static readonly RushMove RushClip = new("iso_rush", Line(12f, 12), 1.2f, 1.0f, 0.6f, 0.5f, 1.0f);
    static readonly RushMove StopClip = new("iso_rush_stop", Line(0.5f, 10), 1.0f, 0.9f, 0.9f, 0.6f, 0.3f);
    static readonly DamageSpec Plain = new(0f, 0f, 1f, 1f, 1f, 1f, false);
    static readonly RushSpec Charge = new("iso_bullrush", RushClip, StopClip, Plain with { Damage = 75f, ShieldDamage = 25f }, new ReactionEntry(0f, ReactionKind.Stun),
        Plain with { Damage = 30f }, new ReactionEntry(0f, ReactionKind.Interrupt), 4f, 1f) { ContactUntil = 0.6f, WallFrom = 0.3f, HyperArmourUntil = 0.3f };

    static readonly RigidSpec Rigid = new(65f, 0.3f, 0.4f, 0.05f, 0.05f, [new(0f, 1f), new(90f, 0.2f)], [new(0f, 1f), new(90f, 0.2f)], 0.1f, 0.1f);
    static readonly DistancePoint[] FragFallOff = [new(0f, 1f), new(2.5f, 1f), new(2.6f, 0.5f), new(5f, 0.5f), new(5.1f, 0.3f), new(7f, 0.3f), new(10f, 0.05f)];
    static readonly ProjectileSpec FragBall = new("ebps\\iso\\frag", 20f, 30f, "rigidbody", 0f, [new(5f, 0f), new(10f, 1f)], false, true, false, 1, 1f, 1.5f, 0, null,
        new SplashSpec(6f, new DamageSpec(120f, 0f, 1f, 1f, 1f, 1f, false), FragFallOff, true, false, "target_all")) { Rigid = Rigid, StopAtMaxBounce = true };
    static readonly ThrownSpec Frag = new("iso_frag", 3, 3, 1f, 10f, FragBall);

    static ClassLoadout Class(string name, Team side) =>
        new(name, 0, 1, [Light, Light, Light]) { PrimaryChoices = [0], PistolChoices = [1], EquipmentChoices = [0], MeleeHeavy = [Heavy], MeleeRush = Charge, Side = side, Role = "tactical" };

    static readonly SimConfig Fixture = new()
    {
        Weapons = [Rifle, Pistol],
        Thrown = [Frag],
        Classes = [Class("sm - tactical", Team.SpaceMarines), Class("csm - tactical", Team.Chaos)],
        HitVolumes = [HitVolume.Sphere("Head", HitZone.Head, new(0f, 0f, 1.9f), 0.2f), HitVolume.Capsule("Spine", HitZone.Body, new(0f, 0f, 0.4f), new(0f, 0f, 1.5f), 0.35f)],
        RunSpeed = 6.5f, StrafeSpeed = 6f, BackSpeed = 4.5f, SprintSpeed = 10f, GroundTimeToMaxSpeed = 0.2f, MaxAcceleration = 100f,
        HealthMax = 150f, ShieldMax = 50f, RespawnTime = 2f,
    };

    static readonly SimConfig Faithful = Fixture;
    static readonly SimConfig Extended = Fixture with { Extras = ContentExtras.All };

    // ---------------------------------------------------------------- the goldens (captured on main 35deb39, before MU0's hooks)

    const ulong FixtureFaithfulHash = 0xA4C6FC566FD48751UL, FixtureExtendedHash = 0xFBC8BD0CBF868243UL, DefaultFaithfulHash = 0x08270266E990517BUL, DefaultExtendedHash = 0x3223121D2CF06FAEUL;   // melee-1221 M1: the MeleeOverhaul flag (was 0x0C3B1E4A703A80A2);  melee-1221 M1: the MeleeOverhaul flag (was 0x9162B9EEB4423AA4);  fog-glow-1218 T6: the 5.85 m smoke cloud (equipment v6), previously 0x77897472C278D9B9, 0xBCBDBE5F767A2349. Smoke v2, 9 m cloud (equipment v5), previously 0x6487F29E3E346913, 0xA4CE6C4F47AB77E3. stims-1213 T5: the overshield (added-equipment block v4) (was 0xDA759FD51AFDB2A5UL, 0x892F4A649E807090UL); stims-1213 T4: the stealth field's rules (block v3; T3's value before); stims-1213 T3: the smoke grenade's sight rules in the added equipment's hash block (v2; was 0xEE4282E206EB2C8EUL, 0x845183046103D420UL); stims-1213 T2: the added equipment's hash block moves the extended pair (was 0x316068DE27CFE9B7UL, 0x009B1D5C9042C41EUL; faithful unchanged); plasma-vent-1206: the vent-anywhere-1206 line moves the extended pair (was 0x4F41A7B875733B36UL, 0x83CD3088C14AC06CUL; faithful unchanged); move fire (player feel item 1b, 2026-12-01) on top of death screen M3b, recaptured on test/merge-batch-1203: the extended pair moves with FirstShot.Version 2 (was 0xCF068D4EEB12E87DUL, 0xE04C2E8BCC56FC47UL; faithful unchanged); death screen M3b (2026-12-01): the Classic profiles move with the spawn-list timers (fixture faithful 0x47117A94D7F3520AUL, extended 0x790595D354F3661CUL, default faithful 0x6F2F6B2B1A7A41F0UL, extended 0x064CA4A3C79D0A1CUL before); Musou unchanged. first shot (player feel item 1, 2026-11-30): the extended pair moves with the FirstShot flag and its hash block (was 0xB60802ED1076591BUL, 0x141DC5B87E297792UL; faithful unchanged); 2026-11-27 execution cues: the crossover rows (0x88D6DA272221FB79UL / 0xDDE054AF69FDCB76UL before);   // executions X4b (2026-11-26): ExecutionRules.Version 4 and ExecutionChoice.RulesVersion 3 in the executions block (was 0x20D60C2119EB5BBCUL, 0x2D6F77197B9D1D0EUL; faithful unchanged); executions X3 (2026-11-25): ExecutionRules.Version 2, ExecutionChoice.RulesVersion 2, the Classic slide cap and the rows' wire order in the executions block (was 0xF4FB8EBA77907969UL, 0x3B6DD00CD4831F41UL; faithful unchanged); executions X1 (2026-11-25): the extended pair moves with the Executions flag and its hash block (was 0xCED31C296DC91C2FUL, 0xD3D3D5F4E244F644UL; faithful unchanged, the extended replay unchanged); sim/stab-key-only (2026-11-23): the Classic cancel table gains the stab section (was 0x451E456104EABD05UL, 0x8BF68C1C12D33936UL, 0xAA40C2EE9AE0EE1DUL, 0x060CA7F5E6F22ADAUL); unchanged by weather W3: the weather bit is left out of the hash; barrel-shots-1213 recapture (was 0x204E87BE4E1A3A1E, 0x1EAED81BA03ADF43, 0x9C1DE4799DE0357C); barrel-shots-1213 recapture (was 0xC14A20B49CD0129E); barrel-shots-1213 measured-table recapture (was 0x0804930E0864262E, 0xD8406585E8797285, 0x49ABD9FD79B783BD); barrel-shots-1213 measured-table recapture (was 0xABCAB13E5DB97F13)
    // Recaptured with the owner's cancel default (2026-11-19; again 2026-11-23, the 11-23 export) (the shipped cancel table's hash joins every Classic config hash; Musou's does not); before: 0x2235C9DFF926583F, 0xA3A5F813DCFC7B6B, 0xA57B097C29D78EAB, 0xC14C777D6C269AB0. Musou's own hash and the replays below are untouched (the replays run by the baseline table).
    // claude/autocannon-pass (2026-11-11): Classic PvP's autocannon joined the extended profile (ContentExtras.Autocannon in ContentExtras.All), so both extended pins moved with the flags
    // (0x54B88195AFC434B4 and 0x0CA292E1A0338C00 before); a Classic change, not a Musou one: the faithful pins are as they were.
    // sim/light-melee-flinch (protocol 52): the classic baseline changed (the script's 49 light melee hits now flinch instead of interrupting), so both goldens moved together
    // (05F93BCF… before); faithful and extended still replay to the same hash. feel/melee-cooldown and feel/charge-no-cancel (protocol 53, 2026-11-02): the melee lock and the stick no longer ending a charge moved both again.
    // sim/reload-keeps (protocol 56, 2026-11-03) leaves both as they were: the script never reloads into a throw, a melee attack or a charge.
    // fix/charge-player-collision (protocol 57, 2026-11-06): the charge's swept contact and its stop at the contact point moved both together (0B11EC11… before; the script's 15 charges).
    // feel/charge-clash (protocol 59, 2026-11-06): the clash's shove carrying the stunned victim and the 0.9 m charge guard moved both together (B63061B6… before; 17 charges).
    // sim/holstered-cooldown and sim/string-reset (protocol 62, stream B, 2026-11-07): each weapon keeping its own shot cooldown (the replay's states carry the holstered ones) moved both together (F6EC1813… before).
    // charge-melee-chain (protocol 70, 2026-11-12): a light press ends a charge at once and a melee start lifts the spacing; the script's melee and charges moved both together (7F4A657B... before; faithful and extended still equal).
    // sprint-ramp-1213 (protocol 100): the own record's sprint ramp byte (always 0 here: the fixtures have no ramp) moved both together; with that byte left out of the writer the replay still gave 8A5833FD... (checked 2026-12-13), so no state changed.
    // melee-1221 M1 g2: the extended replay's light hits push during the flinch without a reaction (the victim's action runs on): extended moved (4973A5E1... before, the M1 g1 value); faithful unchanged.
    const string FaithfulReplay = "1D31ED52C53B2851EEC934255C9FEC4DAF0979103A588045D533D76BB9E4ABD3", ExtendedReplay = "90FEBF020679D4C226360382D995ADCB91181BBB05E34C9E68198DF54A52B8A2";
    // melee-1221 M1 (2026-12-21): the melee overhaul (MeleeOverhaul, in extended: the 1.5x melee clock and a push on every melee hit) moved the extended replay alone (it was the faithful one, 1D31ED52...); the faithful replay is unchanged.

    [Fact]
    public void The_faithful_and_extended_config_hashes_are_unchanged()
    {
        output.WriteLine($"fixture faithful 0x{Faithful.Hash():X16}UL, extended 0x{Extended.Hash():X16}UL; default faithful 0x{new SimConfig().Hash():X16}UL, extended 0x{(new SimConfig() with { Extras = ContentExtras.All }).Hash():X16}UL");
        Assert.Equal(FixtureFaithfulHash, Faithful.Hash());
        Assert.Equal(FixtureExtendedHash, Extended.Hash());
        Assert.Equal(DefaultFaithfulHash, new SimConfig().Hash());
        Assert.Equal(DefaultExtendedHash, (new SimConfig() with { Extras = ContentExtras.All }).Hash());
    }

    [Fact]
    public void The_faithful_replay_is_unchanged() => AssertReplay(Faithful, FaithfulReplay);

    [Fact]
    public void The_extended_replay_is_unchanged() => AssertReplay(Extended, ExtendedReplay);

    void AssertReplay(SimConfig config, string golden)
    {
        var (hash, stats) = Replay(config with { Cancel = CancelLive.Of(CancelData.Baseline) });   // the golden predates the cancel default (2026-11-19): replayed by the code's own table, it still holds
        output.WriteLine($"replay {hash}: {stats}");
        // The script exercises every system it is meant to pin (a retuned fixture that stops shooting, throwing, striking or charging fails here).
        Assert.True(stats.Shots > 0 && stats.Throws > 0 && stats.MeleeHits > 0 && stats.Rushes > 0 && stats.Kills > 0 && stats.Detonations > 0, stats.ToString());
        Assert.Equal(golden, hash);
    }

    // ---------------------------------------------------------------- the wire (added with MU0's hooks)

    /// <summary>Musou's envelope tags (entities, events, director; <c>MusouWire</c>, named here as numbers: this core test runs in the faithful build too).</summary>
    static readonly byte[] MusouTags = [3, 4, 5, 6];

    [Fact]
    public void Musou_changes_neither_the_protocol_version_nor_the_extended_profile()
    {
        Assert.Equal(101u, (uint)Protocol.Version);   // 96: the Classic bot overhaul M0 (BotStatus message, the scoreboard skill step; Classic PvP only, no sim change; Musou takes no bot status), devtools-mode-pick (the developer tools only: the mode pick; no sim change) and death screen M4 (KillInfo, message 24, to the victim only; no sim change); 95: devtools-god-custommap (the developer tools only: god mode, the map-file pick, DevState per recipient; no sim change); 94: the series-37 integration (2026-11-25): Phase B T2b's Warfront drop pod Marines outside the player limit (lean records, MaxPlayers 32 records, MaxMatchPlayers 16), with executions (bit 6 Execute) and the Chaos Warfront sections riding the same number; 93: sim/hammer-180 (Classic PvP thunder hammer and daemon maul: the Dir 180 strikes; Musou and Warfront read none); 92: sim/ledge-charge-air's charge fall at 2 x gravity (Classic PvP only: about 0.71 of the protocol 89 air travel; Musou and Warfront unchanged); 91: sim/stab-key-only (Classic PvP power sword: stomp on F + F, the stab only on its key; cancel matrix stab section); 90: sim/ledge-charge-air (Classic PvP only: the ledge charge's air travel halved; Musou and Warfront unchanged); 89: spawn-choice order (no sim change); 88: sim/stab-release (Classic PvP stab; Musou and Warfront's X,F thrust too, by their config hash; no layout change); 86: devtools-map-pick (the developer tools only: DevCommandKind.PickMap and DevNote.NoMapChange); 81: classic-stab-on-t (input bit 15, Classic PvP only; the server drops it in Musou Mode); 80: dev-tools (messages 20 and 21, only with --dev-tools on loopback); 78: sim/lascannon-tap-reload (Classic PvP only); 77: sim/sprint-melee-charge (Classic only) and sim/ledge-charge-cancel (every mode); 76: sim/kick-push (every mode: the heavy kick pushes 40 %); 75: sim/stim-regen-now (every mode: a stim ends the health regen delay); 74: sim/stomp-release (every mode: the heavy stomp releases at 1.2 s); 73: sim/pound-any-weapon (every mode: no weapon waits for the pound delay); 72: sim/hop-rules (every mode: the ledge jump after a charge, the hop cutting the melee wait, the hop out of the aerial tackle); 71: onhit-damage-mark (every mode: a damage counter in every record); 70: charge-melee-chain (every mode; Musou melee spam on top); 69: charge-responsive (every mode: a charge after a swing, S cancels at once); 68: stims-classic (every mode: the reliable stim use; Musou had it already); 67: charge-ally-slide (every mode, Musou too: a charge passes an ally it cannot harm); 66: charge-cancel (every mode: S ends the bull rush, a grenade no charge phase) and charge-ally-bump (Classic only; replaced by the slide); 65: net/responsive input slack in the snapshot header (every mode; no gameplay change); 64: headshot kill flag, scoreboard headshots and assists (every mode; no gameplay change); 63: stream B (holstered cooldowns, every mode; the hammer string reset); 62: sim/jump-escape, sim/hop-cancel-momentum (every mode) and sim/descent-recharge (Classic only); 61: night batch classic jump-pack capacity (Classic only, Musou keeps 300); 60: feel/charge-clash (classic PvP charges); 59: sim/swing-step, sim/lock-reach (every mode) and sim/air-jumps (Classic loses the air jump, Musou keeps it); 58: fix/pvp-deploy-spawn (classic PvP only); 57: fix/charge-player-collision; 56: sim/reload-keeps; 55: the hammer needs no pound delay; 54: feel/melee-cancels; 53: feel/melee-cooldown (the melee lock); 52: sim/light-melee-flinch (the flinch byte); 51: sim/no-fire-while-sprinting and sim/movement-fixes (50: the scoreboard's ping), not Musou
        Assert.Equal(2u, ContentExtras.WireVersion);
        Assert.False(ContentExtras.All.HasFlag(ContentExtras.Musou));
        Assert.Equal(ContentExtras.Orks | ContentExtras.Gore | ContentExtras.LoyalistBarks | ContentExtras.Autocannon | ContentExtras.Weather | ContentExtras.Executions | ContentExtras.FirstShot | ContentExtras.MeleeOverhaul, ContentExtras.All);   // melee-1221 M1 (2026-12-21): + MeleeOverhaul; executions X1 (2026-11-25, a Classic Extended and Warfront addition, not Musou's)   // weather W3 (2026-11-21)   // Classic PvP's autocannon joined extended on 2026-11-11 (a Classic change, not Musou's)
        if (ContentExtras.Compiled)
        {
            Assert.True(ContentProfiles.TryParse(ContentProfiles.Extended, out var extended, out _));
            Assert.False(extended.HasFlag(ContentExtras.Musou));
        }
        // Musou hashes apart from both (a Musou client is refused by every other server and the other way round).
        ulong musou = (Fixture with { Extras = ContentExtras.Musou }).Hash();
        Assert.NotEqual(Faithful.Hash(), musou);
        Assert.NotEqual(Extended.Hash(), musou);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_faithful_or_extended_server_never_sends_a_musou_section(bool extended)
    {
        var config = extended ? Extended : Faithful;
        IServerTransport? recorder = null;
        var sent = new List<byte[]>();
        var h = new Harness(LinkConditions.Perfect, 7, 2, config, wrapServer: inner => recorder = new Recording(inner, sent));
        // The loyalist barks' key (input bit 13) every half second for everyone, so an extended server does send envelopes (the check is live).
        h.Run(TimeSpan.FromSeconds(4), (i, t) => Harness.Scripted(i, t) with { Buttons = Harness.Scripted(i, t).Buttons | (t % 15 < 4 ? InputButtons.ExtraAction : InputButtons.None) });
        Assert.NotNull(recorder);
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));
        var envelopes = sent.Select(p => Protocol.Read(p)).OfType<ExtrasUpdate>().ToList();
        output.WriteLine($"{(extended ? "extended" : "faithful")}: {sent.Count} packets, {envelopes.Count} envelopes, tags {string.Join(",", envelopes.SelectMany(e => e.Sections).Select(s => s.Tag).Distinct())}");
        if (extended && ContentExtras.Compiled) Assert.NotEmpty(envelopes);   // the barks' shouts (a faithful build has no Extras/ code to send them)
        else Assert.Empty(envelopes);
        Assert.DoesNotContain(envelopes.SelectMany(e => e.Sections), s => MusouTags.Contains(s.Tag));
    }

    sealed class Recording(IServerTransport inner, List<byte[]> sent) : IServerTransport
    {
        public void Send(int connection, byte[] packet) { sent.Add(packet); inner.Send(connection, packet); }
        public bool TryReceive(out int connection, out byte[] packet) => inner.TryReceive(out connection, out packet);
        public void Disconnect(int connection) => inner.Disconnect(connection);
        public void Pin(int connection) => inner.Pin(connection);
    }

    internal readonly record struct ReplayStats(int Shots, int Throws, int Detonations, int MeleeHits, int Rushes, int Kills, MatchState End);

    /// <summary>
    /// The scripted 900-tick match: players 1 and 2 Space Marines, 3 and 4 Chaos, 6 m apart across the middle. Each faces its nearest living enemy
    /// and loops (120 ticks, offset per player): fire while strafing, a grenade, a sprint into a charge, then a light combo and a heavy strike.
    /// </summary>
    internal static (string Hash, ReplayStats Stats) Replay(SimConfig config)
    {
        SpawnPoint[] spawns = [new(new(-2f, -3f, 0f), 0f), new(new(2f, -3f, 0f), 0f), new(new(-2f, 3f, 0f), MathF.PI), new(new(2f, 3f, 0f), MathF.PI)];
        var w = new World(config, null, spawns) { Rules = new MatchRules { CountdownTime = 1f, TimeLimit = 0f } };
        w.Spawn(1, 0); w.Spawn(2, 0); w.Spawn(3, 1); w.Spawn(4, 1);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int shots = 0, throws = 0, detonations = 0, meleeHits = 0, rushes = 0, kills = 0, lastKill = 0;
        var tail = new byte[4 + 4 + 4 + 4];
        for (int k = 0; k < 900; k++)
        {
            uint view = Math.Max(1u, w.Tick), body = w.Tick > 1 ? w.Tick - 1 : 0;
            var now = w.Players;
            w.Step(id => Script(k, id, now) with { ViewTick = view, BodyTick = body });
            var players = w.Players.Values.OrderBy(p => p.PlayerId).ToArray();
            foreach (var p in players) sha.AppendData(Protocol.Write(new Snapshot(w.Tick, 0, 0, players, Self: p.PlayerId, InputSlack: 0)));   // protocol 65: lead 0 and slack 0 are the old 4-byte lead 0, so the golden hashes stand
            BitConverter.TryWriteBytes(tail.AsSpan(0), (int)w.State);
            BitConverter.TryWriteBytes(tail.AsSpan(4), w.TicksLeft);
            BitConverter.TryWriteBytes(tail.AsSpan(8), w.ScoreOf(Team.SpaceMarines));
            BitConverter.TryWriteBytes(tail.AsSpan(12), w.ScoreOf(Team.Chaos));
            sha.AppendData(tail);
            foreach (var e in w.KillLog)
            {
                if (e.Sequence <= lastKill) continue;
                lastKill = e.Sequence;
                var b = new byte[6 * 4 + 3 * 4];
                BitConverter.TryWriteBytes(b.AsSpan(0), e.Sequence); BitConverter.TryWriteBytes(b.AsSpan(4), e.Tick);
                BitConverter.TryWriteBytes(b.AsSpan(8), e.Killer); BitConverter.TryWriteBytes(b.AsSpan(12), e.Victim);
                BitConverter.TryWriteBytes(b.AsSpan(16), (int)e.Cause); BitConverter.TryWriteBytes(b.AsSpan(20), e.Index);
                BitConverter.TryWriteBytes(b.AsSpan(24), e.Direction.X); BitConverter.TryWriteBytes(b.AsSpan(28), e.Direction.Y); BitConverter.TryWriteBytes(b.AsSpan(32), e.Direction.Z);
                sha.AppendData(b);
            }
            shots += w.LastShots.Count;
            throws += w.LastThrows.Count;
            detonations += w.LastDetonations.Count;
            meleeHits += w.LastHits.Count(h => h.Melee);
            rushes += w.LastRushes.Count;
            kills += w.LastKills.Count;
        }
        return (Convert.ToHexString(sha.GetHashAndReset()), new ReplayStats(shots, throws, detonations, meleeHits, rushes, kills, w.State));
    }

    static PlayerInput Script(int k, int id, IReadOnlyDictionary<int, PlayerState> players)
    {
        if (!players.TryGetValue(id, out var me)) return default;
        // Face the nearest living enemy (forward is (-sin yaw, cos yaw)).
        float yaw = me.Yaw, best = float.MaxValue;
        foreach (var (other, p) in players)
        {
            if (other == id || !p.Alive || p.Team == me.Team) continue;
            var d = p.Position - me.Position;
            float distance = d.LengthSquared();
            if (distance < best) { best = distance; yaw = MathF.Atan2(-d.X, d.Y); }
        }
        int t = (k + id * 17) % 120;
        float side = id % 2 == 0 ? 1f : -1f;
        return t switch
        {
            < 36 => new PlayerInput(0, side * (t < 18 ? 1f : -1f), 0f, yaw, InputButtons.Fire),
            36 or 37 => new PlayerInput(0, 0f, 0f, yaw, InputButtons.Grenade),
            < 50 => new PlayerInput(0, 0f, -0.5f, yaw, InputButtons.None),
            < 66 => new PlayerInput(0, 0f, 1f, yaw, InputButtons.Sprint),
            66 or 67 => new PlayerInput(0, 0f, 1f, yaw, InputButtons.Sprint | InputButtons.MeleeHeavy),
            < 84 => new PlayerInput(0, 0f, 0.3f, yaw, InputButtons.None),
            < 104 => new PlayerInput(0, 0f, 0.5f, yaw, t % 6 == 0 ? InputButtons.Melee : InputButtons.None),
            108 => new PlayerInput(0, 0f, 0f, yaw, InputButtons.MeleeHeavy),
            _ => new PlayerInput(0, 0f, 0f, yaw, InputButtons.None),
        };
    }
}

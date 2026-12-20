using System.Numerics;
using SmContent;
using SmNet;
using SmServer;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// Host rules M1 (decision 2026-12-01-host-rules-match-chooser; protocol 96): the rule catalog, the canonical codec, the config hash, the Challenge transport, prediction under
/// custom rules, the share code, the preset store, Rapid Deployment under a custom base (death screen M3b's base times 0.6; min(base, 3 s) with --old-spawn-times) and the server's --rules flag (Classic PvP only; ffa and Musou/Warfront guards). Synthetic data only.
/// </summary>
public sealed class HostRulesTests(ITestOutputHelper output)
{
    /// <summary>A rule set with every rule changed to another value it takes (the largest blob the catalog can make).</summary>
    static RuleSet EveryRuleChanged()
    {
        var rules = RuleSet.Default;
        foreach (var e in RuleCatalog.All) rules = rules.With(e.Id, e.Default == e.Max ? e.Max - Math.Max(1, e.Step) : e.Max);
        return rules;
    }

    /// <summary>Values to try per rule: its min, its max, a step off its default (each one it takes and that differs from the default).</summary>
    static IEnumerable<int> OtherValues(RuleEntry e) =>
        new[] { e.Min, e.Max, e.Default + Math.Max(1, e.Step), e.Default - Math.Max(1, e.Step) }.Where(v => v != e.Default && e.Accepts(v)).Distinct();

    // ---------------------------------------------------------------- catalog and hash

    [Fact]
    public void The_catalog_holds_every_decided_rule_once_and_only_the_wired_ones_are_effective()
    {
        Assert.Equal(Enum.GetValues<RuleId>().Length, RuleCatalog.Count);
        Assert.Equal(RuleCatalog.All.Count, RuleCatalog.All.Select(e => e.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain(RuleCatalog.All, e => e.Key.Contains("sprint", StringComparison.OrdinalIgnoreCase) || e.Label.Contains("Lethal", StringComparison.OrdinalIgnoreCase));   // no sprint-off rule; Lethal is a preset
        RuleId[] effective = [RuleId.ScoreLimit, RuleId.SeizeScoreLimit, RuleId.TimeLimit, RuleId.PlayersPerSide, RuleId.Countdown, RuleId.RespawnTime, RuleId.FriendlyFire,
            RuleId.ArmourMax, RuleId.ArmourRegen, RuleId.Perks, RuleId.Decorators, RuleId.CaptureTime, RuleId.NeutraliseTime, RuleId.ShuffledRotation];   // host rules M2: shuffled rotation wired
        Assert.Equal(effective.Order(), RuleCatalog.Effective.Select(e => e.Id).Order());
        Assert.Equal(RuleTier.Core, RuleCatalog.Of(RuleId.ShuffledRotation).Tier);   // mockup round 1: beside map and rotation
        Assert.Equal((20, 10, 50), (RuleCatalog.Of(RuleId.CaptureTime).Default, RuleCatalog.Of(RuleId.NeutraliseTime).Default, RuleCatalog.Of(RuleId.SeizePointSpawnExtra).Default));
        Assert.Equal((41, 1000), (RuleCatalog.Of(RuleId.ScoreLimit).Default, RuleCatalog.Of(RuleId.SeizeScoreLimit).Default));
        // Health scale / armour max and health regen / armour regen are separate rules (mockup round 1).
        Assert.NotEqual(RuleCatalog.Of(RuleId.HealthScale).Key, RuleCatalog.Of(RuleId.ArmourMax).Key);
        Assert.NotEqual(RuleCatalog.Of(RuleId.HealthRegen).Key, RuleCatalog.Of(RuleId.ArmourRegen).Key);
        // Validate refuses a rule that is not yet wired, and only those; variants are not refused for the profile.
        Assert.True(RuleSet.Default.With(RuleId.RespawnTime, 20).With(RuleId.Perks, 0).Validate(out _));
        Assert.False(RuleSet.Default.With(RuleId.Gravity, 50).Validate(out string why));
        Assert.Contains("Gravity", why);
        Assert.False(RulePresets.Lethal.Validate(out _));   // its damage scale and health regeneration are M4/M5
        // Friendly fire is one rule, Off / On / Reflect (lead ruling 2026-12-02); Reflect waits for M4.
        Assert.Equal(["off", "on", "reflect"], RuleCatalog.Of(RuleId.FriendlyFire).Choices);
        Assert.True(RuleSet.Default.With(RuleId.FriendlyFire, 1).Validate(out _));
        Assert.False(RuleSet.Default.With(RuleId.FriendlyFire, 2).Validate(out string reflect));
        Assert.Contains("reflect", reflect);
        Assert.False(RuleSet.Default.With(RuleId.FriendlyFire, 2).FriendlyFire);   // Reflect never harms the ally
        // Perks, max armour and armour regeneration are original host options: core (lead ruling 2026-12-02); spawn protection stays a variant.
        Assert.All(new[] { RuleId.Perks, RuleId.ArmourMax, RuleId.ArmourRegen, RuleId.FriendlyFire }, id => Assert.Equal(RuleTier.Core, RuleCatalog.Of(id).Tier));
        Assert.Equal(RuleTier.Variant, RuleCatalog.Of(RuleId.SpawnProtection).Tier);
    }

    [Fact]
    public void The_default_set_leaves_the_pinned_hashes_and_every_catalog_value_changes_the_hash()
    {
        var plain = new SimConfig();
        Assert.Equal(0x08270266E990517BUL, plain.Hash());   // death screen M3b's spawn-times line moved the pins (0x6F2F6B2B1A7A41F0 before); barrel-shots-1213 recapture (was 0x204E87BE4E1A3A1E); barrel-shots-1213 measured-table recapture (was 0x0804930E0864262E)
        Assert.Equal(0x08270266E990517BUL, RuleSet.Apply(plain, RuleSet.Default).Hash());   // barrel-shots-1213 recapture (was 0x204E87BE4E1A3A1E); barrel-shots-1213 measured-table recapture (was 0x0804930E0864262E)
        Assert.Same(plain, RuleSet.Apply(plain, RuleSet.Default));
        Assert.Equal(0x7F662F7254C77AA1UL, RuleSet.Apply(plain with { Extras = ContentExtras.All }, RuleSet.Default).Hash());   // melee-1221 M1: the MeleeOverhaul flag (was 0x9162B9EEB4423AA4);  fog-glow-1218 T6: the 5.85 m smoke cloud (equipment v6), previously 0x77897472C278D9B9. Smoke v2, 9 m cloud (equipment v5), previously 0xA4CE6C4F47AB77E3. stims-1213 T5: the overshield (added-equipment block v4) (was 0xDA759FD51AFDB2A5UL); stims-1213 T4: the stealth field's rules (block v3; T3's value before); stims-1213 T3: the smoke grenade's sight rules in the added equipment's hash block (v2; was 0xEE4282E206EB2C8EUL); stims-1213 T2: the added equipment's hash block (0x009B1D5C9042C41EUL before); plasma-vent-1206: the vent-anywhere-1206 line (0x83CD3088C14AC06CUL before); move fire on top of M3b (test/merge-batch-1203; 0xE04C2E8BCC56FC47 with M3b alone, 0x064CA4A3C79D0A1C before M3b); barrel-shots-1213 recapture (was 0x1EAED81BA03ADF43); barrel-shots-1213 measured-table recapture (was 0xD8406585E8797285)
        var seen = new HashSet<ulong> { plain.Hash() };
        foreach (var e in RuleCatalog.All)
        {
            var values = OtherValues(e).ToList();
            Assert.NotEmpty(values);
            foreach (int v in values)
            {
                ulong hash = (plain with { Rules = RuleSet.Default.With(e.Id, v) }).Hash();
                Assert.True(seen.Add(hash), $"{e.Key} = {v}: hash {hash:X16} not unique");
            }
        }
        output.WriteLine($"{seen.Count - 1} single-rule values, every hash distinct and none the default's");
    }

    // ---------------------------------------------------------------- codec

    [Fact]
    public void The_codec_round_trips_min_max_and_default_and_a_default_set_is_two_bytes()
    {
        Assert.Equal(new byte[] { RuleSetCodec.Version, 0 }, RuleSetCodec.Encode(RuleSet.Default));
        Assert.Equal(RuleSet.Default, RuleSetCodec.Decode(RuleSetCodec.Encode(RuleSet.Default)));
        foreach (var e in RuleCatalog.All)
            foreach (int v in new[] { e.Min, e.Max, e.Default })
            {
                var rules = RuleSet.Default.With(e.Id, v);
                var blob = RuleSetCodec.Encode(rules);
                Assert.Equal(rules, RuleSetCodec.Decode(blob));
                Assert.Equal(v == e.Default ? 2 : 2 + (int)e.Id / 7 + e.Bytes, blob.Length);
            }
        var all = EveryRuleChanged();
        var full = RuleSetCodec.Encode(all);
        Assert.Equal(all, RuleSetCodec.Decode(full));
        Assert.True(full.Length <= RuleSetCodec.MaxBytes, $"{full.Length} bytes");
        output.WriteLine($"encoded sizes: default 2 B; one 1-byte rule {RuleSetCodec.Encode(RuleSet.Default.With(RuleId.Perks, 0)).Length} B; the live-check set {RuleSetCodec.Encode(LiveCheckRules).Length} B; every rule changed {full.Length} B (cap {RuleSetCodec.MaxBytes})");
    }

    [Fact]
    public void The_codec_refuses_another_version_a_truncated_blob_and_non_canonical_bytes()
    {
        var blob = RuleSetCodec.Encode(RuleSet.Default.With(RuleId.RespawnTime, 20).With(RuleId.TimeLimit, 300));
        Assert.True(RuleSetCodec.TryDecode(blob, out _, out _));
        var otherVersion = (byte[])blob.Clone(); otherVersion[0] = 2;
        Assert.False(RuleSetCodec.TryDecode(otherVersion, out _, out string e1)); Assert.Contains("version", e1);
        for (int n = 0; n < blob.Length; n++) Assert.False(RuleSetCodec.TryDecode(blob.AsSpan(0, n), out _, out _), $"truncated to {n}");
        Assert.False(RuleSetCodec.TryDecode([.. blob, 0], out _, out _));                                      // a byte too many
        Assert.False(RuleSetCodec.TryDecode([RuleSetCodec.Version, 0x80, 0x00], out _, out _));                // trailing zero mask byte
        Assert.False(RuleSetCodec.TryDecode([RuleSetCodec.Version, 0x80, 0x80, 0x80, 0x80, 0x80, 0x00], out _, out _));   // an endless mask
        Assert.False(RuleSetCodec.TryDecode([RuleSetCodec.Version, 0x80, 0x80, 0x80, 0x80, 0x01], out _, out _));   // a fifth mask byte: rule 28 and up do not exist
        Assert.False(RuleSetCodec.TryDecode([RuleSetCodec.Version, 1 << 3, 8], out _, out _));                // players per side 8 = the default: not canonical
        Assert.False(RuleSetCodec.TryDecode([RuleSetCodec.Version, 1 << 3, 9], out _, out _));                // players per side 9: out of range
        Assert.True(RuleSetCodec.TryDecode([RuleSetCodec.Version, 0x80, 0x01, 50], out var half, out _));      // max armour (rule 7: mask byte 1, bit 0) 50 %
        Assert.Equal(50, half[RuleId.ArmourMax]);
        Assert.False(RuleSetCodec.TryDecode([RuleSetCodec.Version, 0x80, 0x01, 52], out _, out string offStep));   // 52 %: off its 5 % step
        Assert.Contains("armour-max", offStep);
        Assert.False(RuleSetCodec.TryDecode([RuleSetCodec.Version, 1 << 6, 3], out _, out _));                 // friendly fire choice 3: out of range
        Assert.False(RuleSetCodec.TryDecode(new byte[RuleSetCodec.MaxBytes + 1], out _, out _));
        Assert.False(RuleSetCodec.TryDecode([], out _, out _));
    }

    // ---------------------------------------------------------------- Challenge

    [Fact]
    public void A_full_Challenge_stays_smaller_than_a_Hello_and_round_trips_the_profile_and_rules()
    {
        var hello = Protocol.Write(new Hello(Protocol.Version, 1, 2, 3));
        var full = new Challenge(uint.MaxValue, ulong.MaxValue, uint.MaxValue, new string('m', Protocol.MaxMapName), ContentExtras.All, RuleSetCodec.Encode(EveryRuleChanged()));
        var bytes = Protocol.Write(full);
        Assert.True(bytes.Length < hello.Length, $"challenge {bytes.Length} bytes, hello {hello.Length}");
        var capped = Protocol.Write(full with { Rules = new byte[RuleSetCodec.MaxBytes] });   // even a blob at the cap
        Assert.True(capped.Length < hello.Length, $"capped challenge {capped.Length} bytes, hello {hello.Length}");
        Assert.Equal(full, Protocol.Read(bytes));
        Assert.Equal(new Challenge(1, 2, 3, "m"), Protocol.Read(Protocol.Write(new Challenge(1, 2, 3, "m"))));
        Assert.Throws<ArgumentException>(() => Protocol.Write(full with { Rules = new byte[RuleSetCodec.MaxBytes + 1] }));
        // The rules blob's length: 0 and 97 are refused by the reader, as is a packet cut inside the blob.
        var good = Protocol.Write(new Challenge(1, 2, 3, "m", ContentExtras.None, RuleSetCodec.Encode(LiveCheckRules)));
        int lengthAt = 1 + 4 + 8 + 4 + 1 + 1 + 4;
        Assert.Equal(RuleSetCodec.Encode(LiveCheckRules).Length, good[lengthAt]);
        var zero = good[..(lengthAt + 1)]; zero[lengthAt] = 0;
        Assert.Null(Protocol.Read(zero));
        var big = (byte[])good.Clone(); big[lengthAt] = RuleSetCodec.MaxBytes + 1;
        Assert.Null(Protocol.Read([.. big, .. new byte[RuleSetCodec.MaxBytes + 1]]));
        Assert.Null(Protocol.Read(good[..^1]));
        Assert.Null(Protocol.Read([.. good, 0]));   // a trailing byte after the blob: refused, as every message with bytes left over
        // Unknown content bits (a newer server's profile) round-trip: the client only compares and names the profile.
        var unknown = new Challenge(1, 2, 3, "m", ContentExtras.All | (ContentExtras)0x8000_0000u, RuleSetCodec.Encode(LiveCheckRules));
        Assert.Equal(unknown, Protocol.Read(Protocol.Write(unknown)));
        output.WriteLine($"challenge: original rules {Protocol.Write(new Challenge(1, 2, 3, new string('m', Protocol.MaxMapName))).Length} B, every rule changed {bytes.Length} B, blob at the cap {capped.Length} B; hello {hello.Length} B");
    }

    static readonly RuleSet LiveCheckRules = RuleSet.Default.With(RuleId.RespawnTime, 20).With(RuleId.Perks, 0).With(RuleId.ScoreLimit, 10);

    /// <summary>Two classes on two sides whose default perk is Rapid Deployment (so perks off shows in the state), armour 100.</summary>
    static readonly SimConfig PerkConfig = new()
    {
        Classes =
        [
            new ClassLoadout("sm - tactical", 0, -1, SimConfig.PlaceholderMeleeSteps) { Side = Team.SpaceMarines, Role = "tactical", PerkChoices = [0], DefaultPerk = 0 },
            new ClassLoadout("csm - tactical", 0, -1, SimConfig.PlaceholderMeleeSteps) { Side = Team.Chaos, Role = "tactical", PerkChoices = [0], DefaultPerk = 0 },
        ],
        Perks = [new PerkSpec(Loadouts.RapidDeploymentPerk, null, PerkKind.Class, 1)],
        ShieldMax = 100f, RespawnTime = 5f,
    };

    [Fact]
    public void Prediction_under_custom_rules_has_no_correction_and_the_client_hashes_the_servers_config()
    {
        var rules = RuleSet.Default.With(RuleId.RespawnTime, 20).With(RuleId.ArmourRegen, 0).With(RuleId.Perks, 0).With(RuleId.ArmourMax, 50)
            .With(RuleId.Countdown, 0).With(RuleId.TimeLimit, 0);
        var serverConfig = RuleSet.Apply(PerkConfig, rules);
        var match = RuleSet.ApplyMatch(new MatchRules(), rules);
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(4), 0), 7, 0, serverConfig,
            new ServerOptions { Match = match, PeerTimeout = TimeSpan.FromMinutes(5) });
        h.AddClient(PerkConfig, nonce: 101, options: new ClientOptions { RequestedClass = 0 });   // each client starts from its own base config: the rules come in the Challenge
        h.AddClient(PerkConfig, nonce: 102, options: new ClientOptions { RequestedClass = 1 });
        var truth = new SortedDictionary<uint, Dictionary<int, PlayerState>>();
        var predicted = h.Clients.Select(_ => new Dictionary<uint, PlayerState>()).ToArray();
        h.Run(TimeSpan.FromSeconds(12), Harness.Scripted, () =>
        {
            truth[h.Server.World.Tick] = new Dictionary<int, PlayerState>(h.Server.World.Players);
            for (int i = 0; i < h.Clients.Count; i++)
                if (h.Clients[i].Status == ClientStatus.Connected) predicted[i][h.Clients[i].Tick] = h.Clients[i].Predicted;
        });
        for (int i = 0; i < h.Clients.Count; i++)
        {
            var c = h.Clients[i];
            Assert.Equal(ClientStatus.Connected, c.Status);
            Assert.True(c.RulesReceived);
            Assert.Equal(rules, c.Rules);
            Assert.Equal(serverConfig.Hash(), c.Config.Hash());
            Assert.NotEqual(PerkConfig.Hash(), c.Config.Hash());
            var server = h.Server.World.Players[c.PlayerId];
            Assert.Equal((50f, -1, -1), (server.Shield, server.Perk1, server.Perk2));   // armour 50 %, no perk (not even the class default)
            int compared = 0;
            var mismatches = new List<string>();
            uint from = truth.Keys.First() + 90;
            foreach (var (tick, pred) in predicted[i])
            {
                if (tick < from || !truth.TryGetValue(tick, out var world) || !world.TryGetValue(c.PlayerId, out var real)) continue;
                compared++;
                if (pred != real) mismatches.Add($"tick {tick}: predicted {pred}; server {real}");
            }
            output.WriteLine($"client {i}: {compared} ticks compared, {mismatches.Count} mismatches, {c.CorrectionErrors.Count(e => e > 1e-4f)} corrections");
            foreach (var m in mismatches.Take(2)) output.WriteLine("  " + m);
            Assert.True(compared > 200, $"client {i}: only {compared} ticks compared");
            Assert.Empty(mismatches);
            Assert.Equal(0, c.CorrectionErrors.Count(e => e > 1e-4f));
        }
        // The rules' respawn, armour and perks act in the simulation both sides run.
        var dead = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0 }, serverConfig);
        Assert.Equal(2f, Loadouts.RespawnTime(serverConfig, dead));   // perks off: no Rapid Deployment even as the class default
        var body = Loadouts.Body(serverConfig, dead);
        Assert.Equal((50f, 0f), (body.ShieldMax, body.ShieldRegenRate));
    }

    [Fact]
    public void A_client_that_ignores_the_rules_blob_is_refused()
    {
        var rules = RuleSet.Default.With(RuleId.RespawnTime, 20);
        var h = new Harness(LinkConditions.Perfect, 3, 0, RuleSet.Apply(new SimConfig(), rules));
        var raw = h.Net.Connect();
        raw.Send(Protocol.Write(new Hello(Protocol.Version, Harness.Fingerprint, new SimConfig().Hash(), 55)));
        Challenge? challenge = null;
        for (int i = 0; i < 20 && challenge is null; i++)
        {
            h.Clock.Advance(TimeSpan.FromMilliseconds(1)); h.Server.Update();
            while (raw.TryReceive(out var p)) challenge ??= Protocol.Read(p) as Challenge;
        }
        Assert.NotNull(challenge);
        Assert.Equal(rules, RuleSetCodec.Decode(challenge.RulesBlob));
        // It answers with its own config's hash, as if the rules were not there.
        raw.Send(Protocol.Write(new Hello(Protocol.Version, Harness.Fingerprint, new SimConfig().Hash(), 55, Cookie: challenge.Cookie)));
        Reject? reject = null;
        for (int i = 0; i < 20 && reject is null; i++)
        {
            h.Clock.Advance(TimeSpan.FromMilliseconds(1)); h.Server.Update();
            while (raw.TryReceive(out var p)) reject ??= Protocol.Read(p) as Reject;
        }
        Assert.NotNull(reject);
        Assert.Equal(RejectReason.ConfigMismatch, reject.Reason);
        // A GameClient that takes the rules joins the same server.
        var client = h.AddClient(new SimConfig(), nonce: 77);
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(ClientStatus.Connected, client.Status);
    }

    [Fact]
    public void An_unreadable_rules_blob_is_a_refusal_and_a_profile_mismatch_names_both_profiles()
    {
        var clock = new ManualClock();
        var net = new LoopbackNetwork(clock, LinkConditions.Perfect);
        var client = new GameClient(new SimConfig(), 1, net.Connect(), clock, nonce: 9);
        client.Update(t => new PlayerInput(t, 0, 0, 0, InputButtons.None));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(net.Server.TryReceive(out int connection, out _));
        net.Server.Send(connection, Protocol.Write(new Challenge(9, 77, 0, "", ContentExtras.All, [2, 0])));   // a rules version this build does not read
        clock.Advance(TimeSpan.FromMilliseconds(1));
        client.Update(t => new PlayerInput(t, 0, 0, 0, InputButtons.None));
        Assert.Equal(ClientStatus.Rejected, client.Status);
        Assert.Equal(RejectReason.RulesUnreadable, client.RejectedBecause);   // review F2: its own reason, never a config mismatch
        Assert.Contains("version", client.RejectDetail);
        Assert.Equal(ContentExtras.All, client.ServerContent);
        Assert.True(client.ProfileDiffers);
        // The line the view shows (NetworkView: RejectText with the Challenge's profile), and the Musou join retry never acts on it.
        Assert.Equal("The server's host rules cannot be read by this version.", ConnectFailure.RejectText(client.RejectedBecause, client.RejectDetail, client.ServerContent, client.OwnContent));
        Assert.NotEqual(JoinRetryDecision.StopMusouAndRetry, MusouJoinRetry.Decide(client.RejectedBecause, true, true, true, false, false, false, false));
        // Review F4: a readable blob holding a rule this build does not apply yet is refused the same way.
        var c2 = Challenged(RuleSetCodec.Encode(RuleSet.Default.With(RuleId.Gravity, 50)));
        Assert.Equal((ClientStatus.Rejected, RejectReason.RulesUnreadable), (c2.Status, c2.RejectedBecause));
        Assert.Contains("Gravity", c2.RejectDetail);
        var c3 = Challenged(RuleSetCodec.Encode(RuleSet.Default.With(RuleId.FriendlyFire, 2)));
        Assert.Equal(RejectReason.RulesUnreadable, c3.RejectedBecause);
        var ok = Challenged(RuleSetCodec.Encode(LiveCheckRules));
        Assert.Equal(ClientStatus.Connecting, ok.Status);
        Assert.Equal(LiveCheckRules, ok.Rules);
        // Q2 (lead ruling 2026-12-02): the lobby's choice only for Faithful and Extended; another profile is named; an extras-off build plays Faithful only; no --content in the line.
        string toFaithful = ConnectFailure.RejectText(RejectReason.ConfigMismatch, "x", ContentExtras.None, ContentExtras.All);
        Assert.Equal("The server plays the Faithful content profile and you run Extended: choose FAITHFUL in the lobby before reconnecting.", toFaithful);
        Assert.Equal("The server plays the Extended content profile and you run Faithful: choose EXTENDED in the lobby before reconnecting.",
            ConnectFailure.RejectText(RejectReason.ConfigMismatch, "x", ContentExtras.All & ~ContentExtras.Weather, ContentExtras.None));
        Assert.Equal("This server runs another content profile (musou).", ConnectFailure.RejectText(RejectReason.ConfigMismatch, "x", ContentExtras.Musou, ContentExtras.All));
        Assert.Equal("This build plays Faithful only.", ConnectFailure.RejectText(RejectReason.ConfigMismatch, "x", ContentExtras.All, ContentExtras.None, extrasCompiled: false));
        Assert.DoesNotContain("--content", toFaithful);
        Assert.Equal(ConnectFailure.SettingsDifferText, ConnectFailure.RejectText(RejectReason.ConfigMismatch, "x", ContentExtras.None, ContentExtras.Weather));   // weather is not part of the join check; host rules M2: the same profile names no lobby choice
        Assert.Equal(ConnectFailure.RejectText(RejectReason.ServerFull, "full"), ConnectFailure.RejectText(RejectReason.ServerFull, "full", ContentExtras.All, ContentExtras.None));
    }

    /// <summary>A fresh client that sent its first Hello and got a Challenge with <paramref name="rules"/>.</summary>
    static GameClient Challenged(byte[] rules)
    {
        var clock = new ManualClock();
        var net = new LoopbackNetwork(clock, LinkConditions.Perfect);
        var client = new GameClient(new SimConfig(), 1, net.Connect(), clock, nonce: 9);
        client.Update(t => new PlayerInput(t, 0, 0, 0, InputButtons.None));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(net.Server.TryReceive(out int connection, out _));
        net.Server.Send(connection, Protocol.Write(new Challenge(9, 77, 0, "", ContentExtras.None, rules)));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        client.Update(t => new PlayerInput(t, 0, 0, 0, InputButtons.None));
        return client;
    }

    [Fact]
    public void Another_protocol_is_told_at_once_on_both_sides()
    {
        // Review F1, server side: a Hello of protocol 95 (its layout still parses) gets the small ProtocolMismatch refusal at once, not a Challenge it could not read.
        var h = new Harness(LinkConditions.Perfect, 3, 0);
        var raw = h.Net.Connect();
        var hello = Protocol.Write(new Hello(95, Harness.Fingerprint, h.Config.Hash(), 55));
        raw.Send(hello);
        Message? reply = null;
        for (int i = 0; i < 20 && reply is null; i++)
        {
            h.Clock.Advance(TimeSpan.FromMilliseconds(1)); h.Server.Update();
            if (raw.TryReceive(out var p)) { reply = Protocol.Read(p); Assert.True(p.Length <= hello.Length); }
        }
        var reject = Assert.IsType<Reject>(reply);
        Assert.Equal((RejectReason.ProtocolMismatch, 55u), (reject.Reason, reject.Nonce));
        Assert.Contains("another version", ConnectFailure.RejectText(reject.Reason, reject.Detail));
        // Client side: a protocol-95 Challenge (map name last, no profile or rules) does not parse here; with this client's nonce it reads as another protocol, not a timeout.
        var clock = new ManualClock();
        var net = new LoopbackNetwork(clock, LinkConditions.Perfect);
        var client = new GameClient(new SimConfig(), 1, net.Connect(), clock, nonce: 9);
        client.Update(t => new PlayerInput(t, 0, 0, 0, InputButtons.None));
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(net.Server.TryReceive(out int connection, out _));
        var old95 = new List<byte> { 6 };                     // kind 6 (Challenge)
        old95.AddRange(BitConverter.GetBytes(9u));            // nonce
        old95.AddRange(BitConverter.GetBytes(77UL));          // cookie
        old95.AddRange(BitConverter.GetBytes(0u));            // echo
        old95.Add(4); old95.AddRange("mp_a"u8.ToArray());     // the map name, last in protocol 95
        Assert.Null(Protocol.Read(old95.ToArray()));
        var otherNonce = old95.ToArray(); otherNonce[1] = 8;
        net.Server.Send(connection, otherNonce);             // another nonce: ignored
        clock.Advance(TimeSpan.FromMilliseconds(1));
        client.Update(t => new PlayerInput(t, 0, 0, 0, InputButtons.None));
        Assert.Equal(ClientStatus.Connecting, client.Status);
        net.Server.Send(connection, old95.ToArray());
        clock.Advance(TimeSpan.FromMilliseconds(1));
        client.Update(t => new PlayerInput(t, 0, 0, 0, InputButtons.None));
        Assert.Equal((ClientStatus.Rejected, RejectReason.ProtocolMismatch), (client.Status, client.RejectedBecause));
    }

    // ---------------------------------------------------------------- match rules, perks, armour

    [Fact]
    public void Match_rules_follow_the_set_and_each_mode_keeps_its_own_score_limit()
    {
        var rules = RuleSet.Default.With(RuleId.ScoreLimit, 25).With(RuleId.SeizeScoreLimit, 500).With(RuleId.TimeLimit, 90).With(RuleId.PlayersPerSide, 4)
            .With(RuleId.Countdown, 25).With(RuleId.FriendlyFire, 1).With(RuleId.CaptureTime, 30).With(RuleId.NeutraliseTime, 5);
        var a = RuleSet.ApplyMatch(new MatchRules(), rules);
        Assert.Equal((25, 90f, 4, 2.5f, true, 30f, 5f), (a.ScoreLimit, a.TimeLimit, a.MaxPerSide, a.CountdownTime, a.FriendlyFire, a.CaptureTime, a.NeutraliseTime));
        Assert.Equal(500, RuleSet.ApplyMatch(new MatchRules { Mode = GameMode.SeizeGround }, rules).ScoreLimit);
        var d = RuleSet.ApplyMatch(new MatchRules(), RuleSet.Default);   // the original: what the server ran before host rules
        Assert.Equal((41, 600f, 8, MatchRules.DefaultCountdown, false, 20f, 10f), (d.ScoreLimit, d.TimeLimit, d.MaxPerSide, d.CountdownTime, d.FriendlyFire, d.CaptureTime, d.NeutraliseTime));
        Assert.Equal(MatchRules.SeizeGroundScoreLimit, RuleSet.ApplyMatch(new MatchRules { Mode = GameMode.SeizeGround }, RuleSet.Default).ScoreLimit);
        // Four per side caps the server at eight players.
        var h = new Harness(LinkConditions.Perfect, 1, 0, new SimConfig(), new ServerOptions { Match = a });
        Assert.Equal(8, h.Server.PlayerCap);
        Assert.Equal(new ServerOptions().MaxPlayers, new Harness(LinkConditions.Perfect, 1, 0, new SimConfig(), new ServerOptions { Match = d }).Server.PlayerCap);
    }

    // ---------------------------------------------------------------- Rapid Deployment

    [Fact]
    public void Rapid_Deployment_follows_SpawnTimes_under_a_custom_respawn()
    {
        // Lead ruling 2026-12-02: the death screen M3b's SpawnTimes owns Rapid Deployment; host rules only set the base respawn (RuleSet.RespawnSeconds). Since M3b: the base times 0.6 in Classic;
        // --old-spawn-times (ClassicSpawnTimes false) keeps the rule from before M3b, min(base, 3 s).
        var s = new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0, Perk1 = 0 };
        Assert.Equal(3f, Loadouts.RespawnTime(PerkConfig, s), 4);
        var ten = RuleSet.Apply(PerkConfig, RuleSet.Default.With(RuleId.RespawnTime, 100));
        Assert.Equal((10f, 10f), (ten.RespawnTime, ten.Rules.RespawnSeconds));
        Assert.Equal(6f, Loadouts.RespawnTime(ten, s), 4);   // M3b: base times 0.6
        var two = RuleSet.Apply(PerkConfig, RuleSet.Default.With(RuleId.RespawnTime, 20));
        Assert.Equal(1.2f, Loadouts.RespawnTime(two, s), 4);
        var old = PerkConfig with { ClassicSpawnTimes = false };
        Assert.Equal(3f, Loadouts.RespawnTime(RuleSet.Apply(old, RuleSet.Default.With(RuleId.RespawnTime, 100)), s));   // --old-spawn-times: min(base, 3 s)
        Assert.Equal(2f, Loadouts.RespawnTime(RuleSet.Apply(old, RuleSet.Default.With(RuleId.RespawnTime, 20)), s));
    }

    // ---------------------------------------------------------------- perks off, armour

    static WeaponSpec Gun(string name, WeaponSlot slot) => new(name, slot, TriggerKind.SemiAuto, 20f, 0.2f, 30, 90, 1f, 250f, 250f, 250f, 1f, 1f, 1f, 1f, 1f);

    /// <summary>Tacticals with the five server-rule perks and True Grit; a pistol-slot bolter on the pistol list.</summary>
    static readonly SimConfig PerksConfig = new()
    {
        Weapons = [Gun("test_rifle", WeaponSlot.Ranged), Gun("test_sidearm", WeaponSlot.Pistol), Gun("test_rifle_b", WeaponSlot.Ranged), Gun("sm_mp_pistol_bolter", WeaponSlot.Pistol)],
        Classes =
        [
            new ClassLoadout("sm - tactical", 0, 1, SimConfig.PlaceholderMeleeSteps) { PrimaryChoices = [0, 2], PistolChoices = [1, 3], Side = Team.SpaceMarines, Role = "tactical", PerkChoices = [0, 1, 2, 3, 4], DefaultPerk = 0 },
            new ClassLoadout("csm - tactical", 0, 1, SimConfig.PlaceholderMeleeSteps) { PrimaryChoices = [0, 2], PistolChoices = [1, 3], Side = Team.Chaos, Role = "tactical", PerkChoices = [0, 1, 2, 3, 4], DefaultPerk = 0 },
        ],
        Perks =
        [
            new PerkSpec("mp_perk_plain", null, PerkKind.Class, 1), new PerkSpec(Loadouts.TeleportHomerPerk, null, PerkKind.Class, 1), new PerkSpec(Loadouts.TacticalReadoutPerk, null, PerkKind.Class, 1),
            new PerkSpec(Loadouts.SecondWeaponPerk, null, PerkKind.Class, 1), new PerkSpec(Loadouts.TrueGritPerk, null, PerkKind.Class, 1),
        ],
        ShieldMax = 100f,
    };

    [Fact]
    public void Perks_off_removes_every_perks_consequence_and_armour_zero_spawns_without_armour()
    {
        foreach (bool perks in new[] { true, false })
        {
            var config = RuleSet.Apply(PerksConfig, perks ? RuleSet.Default : RuleSet.Default.With(RuleId.Perks, 0));
            var w = new World(config, null, [new(new Vector3(0, 0, 0), 0f), new(new Vector3(3, 0, 0), 0f), new(new Vector3(60, 0, 0), 0f)]) { Rules = new MatchRules { TimeLimit = 0f, CountdownTime = 0f } };
            w.Spawn(1, 0, perk1Choice: 1);                                        // Teleport Homer carrier
            w.Spawn(2, 0, pistolChoice: 1, perk1Choice: 4, perk2Choice: 3, secondChoice: 1);   // True Grit with the pistol bolter, Weapon Versatility with a second primary
            w.Spawn(3, 1, perk1Choice: 2);                                        // Tactical Readout
            var ally = w.Players[2];
            Assert.Equal(perks, w.SpawnOptions(2).Any(o => o.Kind == SpawnChoiceKind.Homer));
            Assert.Equal(perks, w.CarriesHomer(1));                               // the scoreboard's flag
            Assert.Equal(perks, Loadouts.ShowsEnemyBars(config, w.Players[3]));
            Assert.Equal(perks ? 2 : -1, ally.Second);                            // the Weapon Versatility slot
            Assert.Equal(perks ? 3 : 1, ally.Pistol);                             // True Grit's pistol bolter, else the class pistol
            Assert.Equal(perks ? (4, 3) : (-1, -1), (ally.Perk1, ally.Perk2));
        }
        // Max armour 0 %: no armour at spawn, none comes back.
        var bare = RuleSet.Apply(PerksConfig, RuleSet.Default.With(RuleId.ArmourMax, 0));
        var spawned = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0 }, bare);
        Assert.Equal((0f, 100f), (spawned.Shield, spawned.Health));
        Assert.Equal(0f, Loadouts.Body(bare, spawned).ShieldMax);
        Assert.Equal(200f, Loadouts.Body(RuleSet.Apply(PerksConfig, RuleSet.Default.With(RuleId.ArmourMax, 200)), spawned).ShieldMax);
    }

    [Fact]
    public void A_kill_across_the_wire_runs_the_custom_respawn_without_armour_regeneration_or_perks()
    {
        var rules = RuleSet.Default.With(RuleId.RespawnTime, 20).With(RuleId.ArmourRegen, 0).With(RuleId.Perks, 0).With(RuleId.ArmourMax, 50)
            .With(RuleId.Countdown, 0).With(RuleId.TimeLimit, 0);
        var serverConfig = RuleSet.Apply(PerkConfig, rules);
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(20), TimeSpan.Zero, 0), 11, 0, serverConfig,
            new ServerOptions { Match = RuleSet.ApplyMatch(new MatchRules(), rules), PeerTimeout = TimeSpan.FromMinutes(5) });
        var victim = h.AddClient(PerkConfig, nonce: 201, options: new ClientOptions { RequestedClass = 0 });
        var shooter = h.AddClient(PerkConfig, nonce: 202, options: new ClientOptions { RequestedClass = 1 });
        bool killed = false;
        PlayerInput Input(int index, uint tick)
        {
            if (index == 0 || killed || victim.PlayerId < 0 || shooter.PlayerId < 0) return new PlayerInput(tick, 0, 0, 0, InputButtons.None);
            var world = h.Server.World.Players;
            if (!world.TryGetValue(victim.PlayerId, out var v) || !world.TryGetValue(shooter.PlayerId, out var s)) return new PlayerInput(tick, 0, 0, 0, InputButtons.None);
            var d = v.Position - s.Position;
            return new PlayerInput(tick, 0, 0, MathF.Atan2(-d.X, d.Y), tick % 2 == 0 ? InputButtons.Fire : InputButtons.None);
        }
        var history = new List<PlayerState>();
        float firstDeathRespawn = -1f, shieldAfterDamage = -1f;
        bool shieldRose = false, sawClientDeath = false;
        PlayerState? respawned = null;
        h.Run(TimeSpan.FromSeconds(10), Input, () =>
        {
            if (victim.PlayerId < 0 || !h.Server.World.Players.TryGetValue(victim.PlayerId, out var v)) return;
            var last = history.Count > 0 ? history[^1] : (PlayerState?)null;
            if (last is { } l && l.Alive && v.Alive && v.Shield > l.Shield + 1e-4f) shieldRose = true;   // armour regeneration off: never rises while alive
            if (last is { } l2 && l2.Alive && v.Alive && v.Shield < l2.Shield) shieldAfterDamage = v.Shield;
            if (last is { Alive: true } && !v.Alive && firstDeathRespawn < 0f) { firstDeathRespawn = v.RespawnLeft; killed = true; }
            if (last is { Alive: false } && v.Alive && respawned is null) respawned = v;
            if (victim.Status == ClientStatus.Connected && !victim.Predicted.Alive) sawClientDeath = true;
            history.Add(v);
        });
        output.WriteLine($"shield after the first damage {shieldAfterDamage}, respawn left at death {firstDeathRespawn:F3} s, respawned {respawned}");
        Assert.True(shieldAfterDamage is >= 0f and < 50f, $"no damage seen ({shieldAfterDamage})");
        Assert.False(shieldRose);
        Assert.InRange(firstDeathRespawn, 2f - 2f * serverConfig.TickSeconds, 2f);   // the custom 2 s, not the placeholder 5 s or Rapid Deployment's 3 s (perks off)
        Assert.True(sawClientDeath, "the victim's client never saw its death");
        var back = Assert.IsType<PlayerState>(respawned);
        Assert.Equal((50f, -1, -1), (back.Shield, back.Perk1, back.Perk2));
        int deadTicks = history.Count(p => !p.Alive);
        Assert.True(deadTicks * 1e-3 is > 1.9 and < 2.2, $"dead for {deadTicks} ms");   // the harness steps 1 ms; the server ticks at 30 Hz
        // After the respawn the victim's prediction agrees with the server again (its config is the server's).
        h.Run(TimeSpan.FromSeconds(2));
        Assert.Equal(serverConfig.Hash(), victim.Config.Hash());
        Assert.Equal(h.Server.World.Players[victim.PlayerId].Position, victim.Predicted.Position);
        Assert.Equal(h.Server.World.Players[victim.PlayerId].Shield, victim.Predicted.Shield);
    }

    [Fact]
    public void Under_max_armour_200_the_hit_reports_victim_shield_is_the_servers()
    {
        // Item 5 review L2 (2026-12-03): GameClient.VictimBody scales the snapshot's shield fraction by HitBars.BodyOf, which applies the host rules' body; with the class
        // body alone the report would read half the victim's shield. Armour regeneration off, so the shield only falls and the last report matches the server's end state.
        var rules = RuleSet.Default.With(RuleId.ArmourMax, 200).With(RuleId.ArmourRegen, 0).With(RuleId.Countdown, 0).With(RuleId.TimeLimit, 0);
        var serverConfig = RuleSet.Apply(PerkConfig, rules);
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(20), TimeSpan.Zero, 0), 11, 0, serverConfig,
            new ServerOptions { Match = RuleSet.ApplyMatch(new MatchRules(), rules), PeerTimeout = TimeSpan.FromMinutes(5) });
        var victim = h.AddClient(PerkConfig, nonce: 211, options: new ClientOptions { RequestedClass = 0 });
        var shooter = h.AddClient(PerkConfig, nonce: 212, options: new ClientOptions { RequestedClass = 1 });
        HitReport? last = null;
        bool stop = false;
        PlayerInput Input(int index, uint tick)
        {
            if (index == 0 || stop || victim.PlayerId < 0 || shooter.PlayerId < 0) return new PlayerInput(tick, 0, 0, 0, InputButtons.None);
            var world = h.Server.World.Players;
            if (!world.TryGetValue(victim.PlayerId, out var v) || !world.TryGetValue(shooter.PlayerId, out var s)) return new PlayerInput(tick, 0, 0, 0, InputButtons.None);
            var d = v.Position - s.Position;
            return new PlayerInput(tick, 0, 0, MathF.Atan2(-d.X, d.Y), tick % 2 == 0 ? InputButtons.Fire : InputButtons.None);
        }
        h.Run(TimeSpan.FromSeconds(6), Input, () =>
        {
            if (shooter.TakeHits() is { } r && r.LastVictim == victim.PlayerId) { last = r; stop = true; }   // one report is enough: stop firing
        });
        h.Run(TimeSpan.FromSeconds(1), Input, () => { if (shooter.TakeHits() is { } r && r.LastVictim == victim.PlayerId) last = r; });
        var report = Assert.IsType<HitReport>(last);
        var server = h.Server.World.Players[victim.PlayerId];
        output.WriteLine($"report victim shield {report.VictimShield}, server shield {server.Shield} (max {Loadouts.Body(serverConfig, server).ShieldMax})");
        Assert.True(server.Alive && server.Shield >= 10f, $"the victim's shield {server.Shield}");
        Assert.InRange(report.VictimShield, server.Shield - 1f, server.Shield + 1f);   // snapshot quantisation of a 200-point maximum
    }

    [Fact]
    public void Bot_and_spectator_clients_take_the_Challenge_rules_like_any_client()
    {
        // client.cmd --bot, bots.cmd and the developer tools' bots all run the Godot client's one GameClient (NetworkView); the bot and observer options change nothing in the handshake.
        var rules = LiveCheckRules.With(RuleId.Countdown, 0);
        var h = new Harness(LinkConditions.Perfect, 5, 0, RuleSet.Apply(new SimConfig(), rules), new ServerOptions { Match = RuleSet.ApplyMatch(new MatchRules(), rules) });
        var bot = h.AddClient(new SimConfig(), nonce: 301, options: new ClientOptions { Bot = true });
        var spectator = h.AddClient(new SimConfig(), nonce: 302, options: new ClientOptions { Observer = true });
        h.Run(TimeSpan.FromSeconds(1));
        foreach (var c in new[] { bot, spectator })
        {
            Assert.Equal(ClientStatus.Connected, c.Status);
            Assert.Equal(rules, c.Rules);
            Assert.Equal(h.Server.World.Config.Hash(), c.Config.Hash());
        }
    }

    // ---------------------------------------------------------------- share code and presets

    [Fact]
    public void The_share_code_round_trips_and_refuses_a_bad_check()
    {
        foreach (var rules in new[] { RuleSet.Default, LiveCheckRules, EveryRuleChanged(), RulePresets.Lethal })
        {
            string code = RuleShareCode.Encode(rules);
            Assert.StartsWith(RuleShareCode.Prefix, code);
            Assert.True(RuleShareCode.TryDecode(code, out var back, out string error), error);
            Assert.Equal(rules, back);
            Assert.True(RuleShareCode.TryDecode(code.ToLowerInvariant().Replace("-", " "), out back, out _));   // case and separators do not matter
            Assert.Equal(rules, back);
            output.WriteLine($"{rules.Describe()}: {code}");
        }
        string live = RuleShareCode.Encode(LiveCheckRules);
        int last = live.Length - 1;
        char wrong = live[last] == '0' ? '1' : '0';
        Assert.False(RuleShareCode.TryDecode(live[..last] + wrong, out _, out string bad));
        Assert.True(bad.Contains("check") || bad.Contains("incomplete"), bad);
        int mid = RuleShareCode.Prefix.Length + 2;
        var flipped = live.ToCharArray(); flipped[mid] = flipped[mid] == 'A' ? 'B' : 'A';
        Assert.False(RuleShareCode.TryDecode(new string(flipped), out _, out _));
        Assert.False(RuleShareCode.TryDecode("SMR2-" + live[RuleShareCode.Prefix.Length..], out _, out _));
        Assert.False(RuleShareCode.TryDecode(live + "U", out _, out _));   // U is not in the alphabet
        Assert.False(RuleShareCode.TryDecode("", out _, out _));
    }

    [Fact]
    public void The_preset_store_saves_loads_and_keeps_the_built_ins()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sm-hostrules-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new RulePresetStore(dir);
            Assert.Equal(["Original", "Lethal"], store.List().Select(p => p.Name));
            Assert.Equal(RulePresets.Lethal, store.Find("lethal")!.Rules);
            Assert.True(store.Save("Fast respawn", LiveCheckRules, out string e1), e1);
            Assert.True(store.Save("Armourless", RuleSet.Default.With(RuleId.ArmourMax, 0), out string e2), e2);
            Assert.True(store.Save("fast RESPAWN ", RuleSet.Default.With(RuleId.RespawnTime, 30), out string e3), e3);   // same name: replaced in place
            var again = new RulePresetStore(dir).List();
            Assert.Equal(["Original", "Lethal", "fast RESPAWN", "Armourless"], again.Select(p => p.Name));
            Assert.Equal(30, again[2].Rules[RuleId.RespawnTime]);
            Assert.Equal(0, again[3].Rules[RuleId.ArmourMax]);
            Assert.False(store.Save("Lethal", RuleSet.Default, out _));
            Assert.False(store.Delete("original", out _));
            Assert.False(store.Save("", RuleSet.Default, out _));
            Assert.False(store.Save(new string('x', RulePresetStore.MaxNameLength + 1), RuleSet.Default, out _));
            Assert.True(store.Delete("Armourless", out _));
            Assert.False(store.Delete("Armourless", out _));
            Assert.Equal(["Original", "Lethal", "fast RESPAWN"], store.List().Select(p => p.Name));
            File.WriteAllText(store.FilePath, "{ not json");
            Assert.Equal(["Original", "Lethal"], store.List().Select(p => p.Name));   // a bad file reads as no saved presets
            foreach (string shape in new[] { "[]", "5", "{\"presets\":[1]}", "{\"presets\":{}}", "{\"presets\":[{\"name\":5,\"code\":[]}]}", "null" })
            {
                File.WriteAllText(store.FilePath, shape);   // review F3: any other JSON shape never throws
                Assert.Equal(["Original", "Lethal"], store.List().Select(p => p.Name));
            }
            Assert.True(store.Save("After a bad file", LiveCheckRules, out string e4), e4);   // and saving over it works
            Assert.Equal(3, store.List().Count);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    // ---------------------------------------------------------------- server flag

    [Fact]
    public void The_rules_flag_parses_overlays_the_older_flags_and_rides_the_rotation_children()
    {
        string code = RuleShareCode.Encode(LiveCheckRules);
        Assert.True(ServerCommandLine.TryParse(["--bind", "127.0.0.1", "--rules", code], out var cli, out string error), error);
        Assert.Equal(LiveCheckRules, cli.Rules);
        Assert.Equal(LiveCheckRules, ServerCommandLine.HostRules(cli));
        // The older flags overlay it: --score-limit sets the current mode's limit.
        Assert.True(ServerCommandLine.TryParse(["--rules", code, "--score-limit", "30", "--time-limit", "2.5", "--friendly-fire", "on", "--countdown", "1.25"], out cli, out error), error);
        var overlaid = ServerCommandLine.HostRules(cli);
        Assert.Equal((30, 150, 1, 13, 20, 0), (overlaid[RuleId.ScoreLimit], overlaid[RuleId.TimeLimit], overlaid[RuleId.FriendlyFire], overlaid[RuleId.Countdown], overlaid[RuleId.RespawnTime], overlaid[RuleId.Perks]));
        Assert.True(ServerCommandLine.TryParse(["--mode", "seize", "--score-limit", "300"], out cli, out error), error);
        Assert.Equal((41, 300), (ServerCommandLine.HostRules(cli)[RuleId.ScoreLimit], ServerCommandLine.HostRules(cli)[RuleId.SeizeScoreLimit]));
        Assert.Equal(RuleSet.Default, ServerCommandLine.HostRules(new ServerArguments()));
        // Refusals: a bad code, a rule not yet wired, Musou.
        Assert.False(ServerCommandLine.TryParse(["--rules", "SMR1-ZZZZ"], out _, out error)); Assert.StartsWith("--rules", error);
        Assert.False(ServerCommandLine.TryParse(["--rules", RuleShareCode.Encode(RuleSet.Default.With(RuleId.Gravity, 50))], out _, out error)); Assert.Contains("not yet available", error);
        Assert.False(ServerCommandLine.TryParse(["--content", "musou", "--rules", code], out _, out error)); Assert.Contains("Classic PvP only", error);
        Assert.False(ServerCommandLine.TryParse(["--content", "warfront", "--rules", code], out _, out error)); Assert.Contains("Classic PvP only", error);
        Assert.False(ServerCommandLine.TryParse(["--warfront-dedicated", "--rules", code], out _, out error)); Assert.Contains("Classic PvP only", error);
        // Rotation and developer-tools children carry it.
        string[] args = ["--bind", "127.0.0.1", "--maps", "mp_tdm_09,mp_tdm_11", "--rules", code];
        var child = RotationSupervisor.ChildArguments(args, "mp_tdm_11");
        Assert.Equal(code, child[child.IndexOf("--rules") + 1]);
        Assert.True(ServerCommandLine.TryParse(child, out var parsed, out error), error);
        Assert.Equal(LiveCheckRules, parsed.Rules);
        var dev = RotationSupervisor.DevChildArguments(["--bind", "127.0.0.1", "--dev-tools", "--rules", code], "mp_tdm_17");
        Assert.True(ServerCommandLine.TryParse(dev, out parsed, out error), error);
        Assert.Equal(LiveCheckRules, parsed.Rules);
    }

    [Fact]
    public void Musou_and_Warfront_keep_the_original_rules_and_ffa_refuses_a_match_flow_rule()
    {
        // A code of the original rules is no change, so Musou takes it.
        Assert.True(ServerCommandLine.TryParse(["--content", "musou", "--rules", RuleShareCode.Encode(RuleSet.Default)], out var cli, out string error), error);
        Assert.True(cli.Rules!.IsDefault);
        Assert.Equal(RuleSet.Default, ServerCommandLine.HostRules(cli));
        // The older flags under Musou and Warfront: the config keeps the original rules; the flags reach the match rules alone, exactly as before host rules.
        foreach (string content in new[] { "musou", "warfront" })
        {
            Assert.True(ServerCommandLine.TryParse(["--content", content, "--score-limit", "7", "--time-limit", "3", "--friendly-fire", "on", "--countdown", "2"], out cli, out error), error);
            var host = ServerCommandLine.HostRules(cli);
            Assert.Same(RuleSet.Default, host);
            var baseConfig = new SimConfig();
            Assert.Same(baseConfig, RuleSet.Apply(baseConfig, host));
            Assert.Equal(new SimConfig().Hash(), RuleSet.Apply(baseConfig, host).Hash());
            var match = ServerCommandLine.MatchRulesFor(cli, host);
            Assert.Equal((7, 180f, true, 2f, GameMode.Annihilation), (match.ScoreLimit, match.TimeLimit, match.FriendlyFire, match.CountdownTime, match.Mode));
            Assert.Equal(new MatchRules().MaxPerSide, match.MaxPerSide);
        }
        // Without flags, Musou's and Warfront's match rules are main's.
        Assert.True(ServerCommandLine.TryParse(["--content", "warfront"], out cli, out error), error);
        var plain = ServerCommandLine.MatchRulesFor(cli, ServerCommandLine.HostRules(cli));
        Assert.Equal(new MatchRules { CountdownTime = MatchRules.DefaultCountdown, Mode = GameMode.Annihilation, ScoreLimit = MatchRules.For(GameMode.Annihilation).ScoreLimit }, plain);
        // ffa has no match flow: a code that changes a match-flow rule is refused by name; a simulation-only rule is fine.
        foreach (var (id, value, label) in new[] { (RuleId.ScoreLimit, 10, "Score limit"), (RuleId.TimeLimit, 0, "Time limit"), (RuleId.PlayersPerSide, 4, "Players per side"), (RuleId.Countdown, 0, "Countdown"), (RuleId.FriendlyFire, 1, "Friendly fire") })
        {
            string flow = RuleShareCode.Encode(RuleSet.Default.With(id, value));
            Assert.False(ServerCommandLine.TryParse(["--mode", "ffa", "--rules", flow], out _, out error), label);
            Assert.Contains("--mode ffa", error);
            Assert.Contains(RuleCatalog.Of(id).Label, error);
        }
        Assert.True(ServerCommandLine.TryParse(["--mode", "ffa", "--rules", RuleShareCode.Encode(RuleSet.Default.With(RuleId.RespawnTime, 20).With(RuleId.Perks, 0))], out cli, out error), error);
        Assert.False(cli.Teams);
        output.WriteLine($"ffa refusal: {(ServerCommandLine.TryParse(["--mode", "ffa", "--rules", RuleShareCode.Encode(LiveCheckRules)], out _, out error) ? "accepted" : error)}");
    }

    [Fact]
    public void Joins_past_twice_the_players_per_side_are_refused_as_a_full_server()
    {
        var rules = RuleSet.Default.With(RuleId.PlayersPerSide, 2).With(RuleId.Countdown, 0);
        var baseConfig = new SimConfig();
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(20), TimeSpan.Zero, 0), 5, 0, RuleSet.Apply(baseConfig, rules),
            new ServerOptions { Match = RuleSet.ApplyMatch(new MatchRules(), rules), PeerTimeout = TimeSpan.FromMinutes(5) });
        Assert.Equal(4, h.Server.PlayerCap);
        var joined = Enumerable.Range(0, 4).Select(i => h.AddClient(baseConfig, nonce: (uint)(300 + i))).ToList();
        h.Run(TimeSpan.FromSeconds(2));
        Assert.All(joined, c => Assert.Equal(ClientStatus.Connected, c.Status));
        var extra = h.AddClient(baseConfig, nonce: 399);
        h.Run(TimeSpan.FromSeconds(2));
        Assert.Equal(ClientStatus.Rejected, extra.Status);
        Assert.Equal(RejectReason.ServerFull, extra.RejectedBecause);
        Assert.Equal(4, h.Server.Players.Count);
        Assert.Equal(4, h.Server.World.Players.Count);
        Assert.Equal("The server is full (this match takes 4 players).", ConnectFailure.RejectText(extra.RejectedBecause, extra.RejectDetail));   // said once, not "full (server is full (...))"
        output.WriteLine($"players per side 2: cap {h.Server.PlayerCap}, fifth join {extra.RejectedBecause} \"{ConnectFailure.RejectText(extra.RejectedBecause, extra.RejectDetail ?? "")}\"");
    }

    // ---- the Host page's rules (W4b fidelity close-out of 2026-12-08, restored by classic-ui-1210 M1 with the approved GAME SETTINGS and MATCH RULES screens)

    [Fact]
    public void HostPanelStepsHoldEveryDefaultAndOnlyValuesThisBuildApplies()
    {
        foreach (var e in RuleCatalog.Effective)
        {
            var steps = HostRuleSteps.Of(e);
            Assert.Contains(e.Default, steps);
            Assert.All(steps, v => { Assert.True(e.Accepts(v), $"{e.Key} {v}"); Assert.True(e.AppliesValue(v), $"{e.Key} {v}"); });
            Assert.Equal(steps.OrderBy(v => v), steps);
            Assert.All(steps, v => Assert.True(RuleSet.Default.With(e.Id, v).Validate(out _), $"{e.Key} {v} refused"));
        }
        Assert.DoesNotContain(2, HostRuleSteps.Of(RuleCatalog.Of(RuleId.FriendlyFire)));   // reflect is not wired yet (EffectiveMax 1)
        Assert.Equal(0, HostRuleSteps.Of(RuleCatalog.Of(RuleId.TimeLimit))[0]);              // "none"
        var score = HostRuleSteps.Of(RuleCatalog.Of(RuleId.ScoreLimit));
        Assert.Equal(score.ToList().IndexOf(500), HostRuleSteps.Nearest(score, 777));      // an off-list value shows on the nearest step
    }

    [Fact]
    public void HostedRulesReachTheServerAsOneShareCode()
    {
        var rules = RuleSet.Default.With(RuleId.ScoreLimit, 60).With(RuleId.FriendlyFire, 1);
        string code = RuleShareCode.Encode(rules);
        var args = ServerLaunch.Arguments(new HostOptions(ServerLaunch.ModeAnnihilation, 27160, true, "", Rules: code));
        int at = args.IndexOf("--rules");
        Assert.True(at >= 0 && at + 1 < args.Count);
        Assert.True(RuleShareCode.TryDecode(args[at + 1], out var back, out _));
        Assert.Equal(rules, back);
        Assert.DoesNotContain("--rules", ServerLaunch.Arguments(new HostOptions(ServerLaunch.ModeAnnihilation, 27160, true, "")));   // the original rules: no flag
    }
}

using System.Numerics;
using SmContent;
using SmNet;
using SmServer;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// Host rules M1 (decision 2026-12-01-host-rules-match-chooser; protocol 97): the rule catalog, the canonical codec, the config hash, the Challenge transport, prediction under
/// custom rules, the share code, the preset store, Rapid Deployment's x0.6 and the server's --rules flag. Synthetic data only.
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
            RuleId.ArmourMax, RuleId.ArmourRegen, RuleId.Perks, RuleId.Decorators, RuleId.CaptureTime, RuleId.NeutraliseTime];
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
    }

    [Fact]
    public void The_default_set_leaves_the_pinned_hashes_and_every_catalog_value_changes_the_hash()
    {
        var plain = new SimConfig();
        Assert.Equal(0x6F2F6B2B1A7A41F0UL, plain.Hash());
        Assert.Equal(0x6F2F6B2B1A7A41F0UL, RuleSet.Apply(plain, RuleSet.Default).Hash());
        Assert.Same(plain, RuleSet.Apply(plain, RuleSet.Default));
        Assert.Equal(0x064CA4A3C79D0A1CUL, RuleSet.Apply(plain with { Extras = ContentExtras.All }, RuleSet.Default).Hash());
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
        Assert.False(RuleSetCodec.TryDecode([RuleSetCodec.Version, 0x80, 0x80, 0x80, 0x80, 0x02], out _, out _));   // rule 29: unknown
        Assert.False(RuleSetCodec.TryDecode([RuleSetCodec.Version, 1 << 3, 8], out _, out _));                // players per side 8 = the default: not canonical
        Assert.False(RuleSetCodec.TryDecode([RuleSetCodec.Version, 1 << 3, 9], out _, out _));                // players per side 9: out of range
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
        Assert.Contains("host rules", client.RejectDetail);
        Assert.Equal(ContentExtras.All, client.ServerContent);
        Assert.True(client.ProfileDiffers);
        string line = ConnectFailure.RejectText(RejectReason.ConfigMismatch, "x", ContentExtras.All, ContentExtras.None);
        Assert.Contains("extended", line); Assert.Contains("faithful", line);
        Assert.Equal(ConnectFailure.RejectText(RejectReason.ConfigMismatch, "x"), ConnectFailure.RejectText(RejectReason.ConfigMismatch, "x", ContentExtras.None, ContentExtras.Weather));   // weather is not part of the join check
        Assert.Equal(ConnectFailure.RejectText(RejectReason.ServerFull, "full"), ConnectFailure.RejectText(RejectReason.ServerFull, "full", ContentExtras.All, ContentExtras.None));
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
    public void Rapid_Deployment_is_six_tenths_of_the_configured_respawn()
    {
        var s = new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0, Perk1 = 0 };
        Assert.Equal(3f, Loadouts.RespawnTime(PerkConfig, s));   // the default 5 s: exactly 3 s, as before
        var ten = RuleSet.Apply(PerkConfig, RuleSet.Default.With(RuleId.RespawnTime, 100));
        Assert.Equal(6f, Loadouts.RespawnTime(ten, s));
        var two = RuleSet.Apply(PerkConfig, RuleSet.Default.With(RuleId.RespawnTime, 20));
        Assert.Equal(1.2f, Loadouts.RespawnTime(two, s), 5);
        var noPerk = PerkConfig with { Classes = [PerkConfig.Classes[0] with { DefaultPerk = -1 }, PerkConfig.Classes[1]] };
        Assert.Equal(10f, Loadouts.RespawnTime(RuleSet.Apply(noPerk, RuleSet.Default.With(RuleId.RespawnTime, 100)), s with { Perk1 = -1 }));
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
}

using System.Net;
using System.Numerics;
using SmClient;
using SmContent;
using SmNet;
using SmServer;
using SmSim;
using Xunit;

namespace SmNet.Tests;

/// <summary>
/// Host rules M2 (decision 2026-12-01-host-rules-match-chooser; lead 44's brief): the supervisor's one <see cref="MatchPick"/> (key=value pick file, sticky mode, host rules and content profile,
/// the shuffled rotation), the developer tools' NEW MATCH (<see cref="DevNewMatch"/>) through the map and mode picks' own path, and the client following the server's content profile
/// (<see cref="ProfileFollow"/>). Synthetic data only; every server is in process.
/// </summary>
public sealed class HostRulesM2Tests
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);
    static readonly MatchRules Rules = new() { TimeLimit = 0f, ScoreLimit = 1000, CountdownTime = 0f, RestartDelay = 5f };

    static readonly MapEntry Manufactorum = new("mp_tdm_09", "Manufactorum", ["teamdeathmatch", "domination"], true);
    static readonly MapEntry Aquila = new("mp_tdm_01", "Aquila", ["teamdeathmatch"], true);
    static readonly MapEntry Bridge = new("mp_tdm_17", "Shattered Bridge", ["teamdeathmatch", "domination"], true);
    static readonly MapEntry SeizeOnly = new("mp_dom_02", "Seize Only", ["domination"], true);
    static readonly MapEntry[] Catalog = [Bridge, Manufactorum, Aquila, SeizeOnly];

    /// <summary>A rule set the server's build runs: score limit 25, respawn 2 s, perks off.</summary>
    static readonly RuleSet Custom = RuleSet.Default.With(RuleId.ScoreLimit, 25).With(RuleId.RespawnTime, 20).With(RuleId.Perks, 0);

    // ---------------------------------------------------------------- the one mode-word converter

    [Fact]
    public void One_converter_reads_and_writes_every_mode_word()
    {
        Assert.True(ModeWords.TryParse("ffa", out var mode, out bool teams));
        Assert.Equal((GameMode.Annihilation, false), (mode, teams));
        Assert.True(ModeWords.TryParse("seize", out mode, out teams));
        Assert.Equal((GameMode.SeizeGround, true), (mode, teams));
        Assert.False(ModeWords.TryParse("Seize", out _, out _));   // the command line's words are lower case
        Assert.Equal(GameMode.Annihilation, ModeWords.Mode("ffa"));   // a fallen-back home of an ffa server plays Annihilation's rules
        Assert.Null(ModeWords.PickMode("ffa"));                       // but a pick always names a team mode
        Assert.Equal(("seize", "annihilation"), (ModeWords.Word(GameMode.SeizeGround), ModeWords.Word(GameMode.Annihilation)));
        Assert.True(ServerCommandLine.TryParse(["--mode", "ffa"], out var cli, out _));
        Assert.False(cli.Teams);
    }

    // ---------------------------------------------------------------- the pick file and the sticky settings

    [Fact]
    public void A_pick_file_carries_rules_and_profile_as_key_value_and_refuses_what_a_pick_never_gives()
    {
        var pick = new MatchPick("mp_tdm_17", null, "seize", Custom, ContentExtras.None);
        string text = RotationSupervisor.PickText(pick);
        Assert.Equal($"map=mp_tdm_17\nhome=seize\nrules={RuleShareCode.Encode(Custom)}\ncontent=faithful", text);
        Assert.Equal(pick, RotationSupervisor.ParsePick(text.Split('\n')));
        Assert.Equal(new MatchPick("mp_tdm_09", Content: ContentExtras.All), RotationSupervisor.ParsePick(["map=mp_tdm_09", "content=extended"]));
        Assert.Null(RotationSupervisor.ParsePick(["map=mp_tdm_09", "content=musou"]));      // never Musou Mode
        Assert.Null(RotationSupervisor.ParsePick(["map=mp_tdm_09", "content=warfront"]));   // nor Warfront
        Assert.Null(RotationSupervisor.ParsePick(["map=mp_tdm_09", $"rules={RuleShareCode.Encode(RuleSet.Default.With(RuleId.Gravity, 50))}"]));   // a rule this build does not run yet
        Assert.Null(RotationSupervisor.ParsePick(["map=mp_tdm_09", "rules=SMR1-XXXX"]));
        Assert.Null(RotationSupervisor.ParsePick(["map=mp_tdm_09", "weather=rain"]));        // an unknown key
        Assert.Null(RotationSupervisor.ParsePick(["map=mp_tdm_09", "map=mp_tdm_17"]));       // two maps
        Assert.Null(RotationSupervisor.ParsePick(["home=seize"]));                          // no map
    }

    [Fact]
    public void A_picked_mode_folds_the_older_flags_into_rules_so_a_score_limit_keeps_to_its_own_mode()
    {
        // the mode-pick review: --score-limit 50 was given for Annihilation; a pick to Seize Ground must not make it Seize Ground's limit
        string[] args = ["--bind", "127.0.0.1", "--dev-tools", "--mode", "annihilation", "--score-limit", "50", "--countdown", "3", "--content", "extended"];
        var child = RotationSupervisor.WithMatch(args, new MatchSettings("seize"));
        Assert.DoesNotContain("--score-limit", child);
        Assert.DoesNotContain("--countdown", child);
        Assert.True(ServerCommandLine.TryParse(child, out var cli, out var error), error);
        var rules = ServerCommandLine.HostRules(cli);
        Assert.Equal((GameMode.SeizeGround, 50, 1000, 30), (cli.Mode, rules[RuleId.ScoreLimit], rules[RuleId.SeizeScoreLimit], rules[RuleId.Countdown]));
        Assert.Equal(1000, ServerCommandLine.MatchRulesFor(cli, rules).ScoreLimit);   // Seize Ground plays its own (original) limit
        Assert.Equal(ContentExtras.All, cli.Content);
    }

    [Fact]
    public void Picked_rules_replace_the_older_flags_and_a_picked_profile_replaces_content()
    {
        string[] args = ["--dev-tools", "--mode", "annihilation", "--time-limit", "5", "--friendly-fire", "on", "--rules", RuleShareCode.Encode(RuleSet.Default.With(RuleId.Perks, 0)), "--content", "extended"];
        var child = RotationSupervisor.WithMatch(args, new MatchSettings("annihilation", Custom, ContentExtras.None));
        Assert.True(ServerCommandLine.TryParse(child, out var cli, out var error), error);
        Assert.Equal(Custom, ServerCommandLine.HostRules(cli));   // the pick's whole set: no time limit or friendly fire left over
        Assert.Equal(ContentExtras.None, cli.Content);
        Assert.Single(child, a => a == "--rules");
        var original = RotationSupervisor.WithMatch(args, new MatchSettings(Rules: RuleSet.Default));
        Assert.DoesNotContain("--rules", original);   // the original rules need no code
        Assert.True(ServerCommandLine.TryParse(original, out cli, out _));
        Assert.Equal(RuleSet.Default, ServerCommandLine.HostRules(cli));
    }

    [Fact]
    public void The_dev_supervisor_keeps_mode_rules_and_profile_through_map_picks_and_match_ends_and_falls_back_with_them()
    {
        var plan = new RotationSupervisor.DevPlan();
        Assert.True(plan.Next(ServerCommandLine.RotationExit, new MatchPick("mp_tdm_09", null, "seize", Custom, ContentExtras.None), started: true));   // NEW MATCH
        var sticky = new MatchSettings("seize", Custom, ContentExtras.None);
        Assert.Equal(sticky, plan.Settings);
        Assert.True(plan.Next(ServerCommandLine.RotationExit, new MatchPick("mp_tdm_17"), started: true));   // a later map pick
        Assert.Equal(sticky, plan.Settings);
        Assert.True(plan.Next(ServerCommandLine.RotationExit, null, started: true));   // a match end
        Assert.Equal(sticky, plan.Settings);
        Assert.True(plan.Next(ServerCommandLine.RotationExit, new MatchPick("mp_tdm_17", null, "annihilation", RuleSet.Default, ContentExtras.All), started: true));
        Assert.True(plan.Next(1, null, started: false));   // that match could not start: back to the map and everything before it
        Assert.Equal(("mp_tdm_17", sticky), (plan.Map, plan.Settings));
        string[] args = ["--bind", "127.0.0.1", "--dev-tools", "--map", "mp_tdm_09"];
        Assert.True(ServerCommandLine.TryParse(RotationSupervisor.DevChildArguments(RotationSupervisor.WithMatch(args, plan.Settings), plan.Map, 2, plan.Mode), out var cli, out var error), error);
        Assert.Equal((GameMode.SeizeGround, "mp_tdm_17", ContentExtras.None, true), (cli.Mode, cli.Map, cli.Content, cli.DevSupervised));
        Assert.Equal(Custom, ServerCommandLine.HostRules(cli));
    }

    // ---------------------------------------------------------------- the --maps rotation

    [Fact]
    public void A_rotation_keeps_picked_rules_mode_and_profile_through_every_later_turn()
    {
        var annihilation = new List<string> { "mp_tdm_09", "mp_tdm_01", "mp_tdm_17" };
        var turns = new RotationSupervisor.RotationTurns(annihilation, _ => annihilation);
        Assert.Null(turns.Next(new MatchPick("mp_tdm_17", null, null, Custom, ContentExtras.None)));   // NEW MATCH in the same mode
        Assert.Equal(("mp_tdm_17", true), (turns.Map, turns.Forced));
        for (int i = 0; i < 5; i++)
        {
            turns.Next(null);
            Assert.Equal(new MatchSettings(null, Custom, ContentExtras.None), turns.Settings);
            var child = RotationSupervisor.ChildArguments(RotationSupervisor.WithMatch(["--maps", "all", "--content", "extended"], turns.Settings), turns.Map, i);
            Assert.True(ServerCommandLine.TryParse(child, out var cli, out var error), error);
            Assert.Equal((Custom, ContentExtras.None, true), (ServerCommandLine.HostRules(cli), cli.Content, cli.RotationChild));
        }
    }

    [Fact]
    public void A_picked_map_with_a_mode_override_never_stands_for_the_new_lists_turn()
    {
        // the mode-pick review: RotationTurns.Next dropped the pick's override when the picked map was in the new list
        var annihilation = new List<string> { "mp_tdm_09", "mp_tdm_01" };
        var seize = new List<string> { "mp_tdm_09", "mp_dom_02" };
        var turns = new RotationSupervisor.RotationTurns(annihilation, _ => seize);
        turns.Next(new MatchPick("mp_tdm_09", "annihilation", "seize"));
        Assert.Equal(("mp_tdm_09", true, (string?)"annihilation"), (turns.Map, turns.Forced, turns.ForcedMode));
        turns.Next(null);
        Assert.Equal(("mp_tdm_09", (string?)null), (turns.Map, turns.ForcedMode));   // the new list from its start
    }

    [Fact]
    public void A_shuffled_rotation_plays_each_round_in_a_drawn_order_never_repeating_across_a_rounds_edge()
    {
        var maps = new List<string> { "mp_a", "mp_b", "mp_c", "mp_d" };
        var turns = new RotationSupervisor.RotationTurns(maps, shuffle: true, seed: 1234);
        var played = new List<string>();
        for (int i = 0; i < 40; i++) { played.Add(turns.Map); turns.Next(null); }
        for (int round = 0; round < 10; round++) Assert.Equal(maps.Order(), played.Skip(round * 4).Take(4).Order());   // each round plays every map once
        for (int i = 1; i < played.Count; i++) Assert.NotEqual(played[i - 1], played[i]);   // never twice in a row, a round's edge included
        Assert.NotEqual(maps.Concat(maps).Concat(maps), played.Take(12));   // not the list's own order every round
        var again = new RotationSupervisor.RotationTurns(maps, shuffle: true, seed: 1234);
        var replay = new List<string>();
        for (int i = 0; i < 40; i++) { replay.Add(again.Map); again.Next(null); }
        Assert.Equal(played, replay);   // the seed repeats a run
        var fixedOrder = new RotationSupervisor.RotationTurns(maps);
        Assert.Equal("mp_a", fixedOrder.Map);
        fixedOrder.Next(new MatchPick("mp_c", Rules: RuleSet.Default.With(RuleId.ShuffledRotation, 1)));   // a pick's rules turn the shuffle on
        Assert.True(fixedOrder.Shuffled);
        fixedOrder.Next(null);
        Assert.Contains(fixedOrder.Map, maps);
    }

    [Fact]
    public void A_shuffled_rounds_seed_is_a_fixed_mix_and_a_pick_in_the_mode_being_played_keeps_the_list_and_its_order()
    {
        Assert.Equal(-1396744911, RotationSupervisor.RotationTurns.RoundSeed(1234, 2));   // review nit: the same in every process, so the logged seed repeats a run
        var maps = new List<string> { "mp_a", "mp_b", "mp_c", "mp_d" };
        var shuffle = RuleSet.Default.With(RuleId.ShuffledRotation, 1);
        int replans = 0;
        var turns = new RotationSupervisor.RotationTurns(maps, _ => { replans++; return maps; }, shuffle: true, seed: 77, argsMode: "annihilation");
        var order = turns.Order(0).ToList();
        turns.Next(null);
        Assert.Equal(order[1], turns.Map);
        Assert.Null(turns.Next(new MatchPick(order[1], null, "annihilation", shuffle)));   // review L4: NEW MATCH in the mode being played (the arguments' own)
        Assert.Equal(0, replans);
        Assert.Equal(order, turns.Order(0));   // the shuffled order stays
        turns.Next(null);
        Assert.Equal(order[2], turns.Map);   // and the rotation goes on after the picked map's turn
        var ffa = new RotationSupervisor.RotationTurns(maps, _ => { replans++; return maps; }, argsMode: "ffa");
        Assert.NotNull(ffa.Next(new MatchPick("mp_a", null, "annihilation")));   // ffa is another mode: team Annihilation plans its list
        Assert.Equal(1, replans);
    }

    [Fact]
    public void The_shuffled_rotation_rule_is_core_and_effective_and_a_server_takes_it()
    {
        var shuffled = RuleSet.Default.With(RuleId.ShuffledRotation, 1);
        Assert.True(shuffled.Validate(out string error), error);
        Assert.True(shuffled.ShuffledRotation);
        Assert.True(ServerCommandLine.TryParse(["--maps", "all", "--rules", RuleShareCode.Encode(shuffled)], out var cli, out error), error);
        Assert.True(ServerCommandLine.HostRules(cli).ShuffledRotation);
    }

    // ---------------------------------------------------------------- the DevNewMatch message

    [Fact]
    public void DevNewMatch_round_trips_every_map_kind_and_refuses_damaged_packets()
    {
        var blob = RuleSetCodec.Encode(Custom);
        DevNewMatch[] all =
        [
            new(7, GameMode.SeizeGround, DevMatchMap.Current, "", 0, 0, ContentExtras.None, RuleSetCodec.Encode(RuleSet.Default)),
            new(7, GameMode.Annihilation, DevMatchMap.Classic, "mp_tdm_17", 0, 0, ContentExtras.All, blob),
            new(7, GameMode.SeizeGround, DevMatchMap.File, "", 3, 0xBEEF, ContentExtras.All, blob),
        ];
        foreach (var m in all) Assert.Equal(m, Protocol.Read(Protocol.Write(m)));
        Assert.Equal(14, Protocol.Write(all[0]).Length);
        Assert.Equal(26, Protocol.Write(all[0])[0]);   // the message kind (24 KillInfo and 25 BotStatus are taken on other branches)
        var bytes = Protocol.Write(all[1]);
        var badMode = (byte[])bytes.Clone(); badMode[5] = 2;
        Assert.Null(Protocol.Read(badMode));
        var badKind = (byte[])bytes.Clone(); badKind[6] = 3;
        Assert.Null(Protocol.Read(badKind));
        Assert.Null(Protocol.Read(bytes.AsSpan(0, bytes.Length - 1)));   // truncated
        Assert.Null(Protocol.Read([.. bytes, 0]));                        // a trailing byte
        Assert.Throws<ArgumentException>(() => Protocol.Write(all[1] with { MapName = new string('m', Protocol.MaxDevMapName + 1) }));
    }

    [Fact]
    public void The_newmatch_script_word_keeps_what_it_does_not_name()
    {
        Assert.True(DevNewMatchWords.TryParse("mode=seize;map=mp_tdm_17", GameMode.Annihilation, Custom, ContentExtras.All, out var r, out _));
        Assert.Equal((GameMode.SeizeGround, DevMatchMap.Classic, "mp_tdm_17", ContentExtras.All, Custom), (r.Mode, r.Map, r.MapName, r.Content, r.Rules));
        Assert.True(DevNewMatchWords.TryParse($"rules={RuleShareCode.Encode(Custom)}; content=faithful", GameMode.Annihilation, RuleSet.Default, ContentExtras.All, out r, out _));
        Assert.Equal((GameMode.Annihilation, DevMatchMap.Current, ContentExtras.None, Custom), (r.Mode, r.Map, r.Content, r.Rules));
        Assert.True(DevNewMatchWords.TryParse("rules=original", GameMode.SeizeGround, Custom, ContentExtras.None, out r, out _));
        Assert.Equal(RuleSet.Default, r.Rules);
        Assert.False(DevNewMatchWords.TryParse("mode=ffa", GameMode.Annihilation, Custom, ContentExtras.None, out _, out string error));
        Assert.Contains("mode=ffa", error);
        Assert.False(DevNewMatchWords.TryParse("map=../evil", GameMode.Annihilation, Custom, ContentExtras.None, out _, out _));
    }

    // ---------------------------------------------------------------- the server's NEW MATCH

    static DevToolsSetup Setup() =>
        new(IPAddress.Loopback, null, null, DevMapPicks.For(Catalog, GameMode.Annihilation).Select(m => m.Name).ToList(), Supervised: true,
            ModeMaps: new Dictionary<GameMode, IReadOnlyList<MapEntry>> { [GameMode.Annihilation] = DevMapPicks.For(Catalog, GameMode.Annihilation), [GameMode.SeizeGround] = DevMapPicks.For(Catalog, GameMode.SeizeGround) });

    static (Harness H, List<string> Log) Make(DevToolsSetup? setup, string mapName = "mp_tdm_09", SimConfig? config = null)
    {
        var options = new ServerOptions { DevTools = setup, Match = Rules };
        var v = new[] { new Vector3(-2000, -2000, 0), new Vector3(2000, -2000, 0), new Vector3(2000, 2000, 0), new Vector3(-2000, 2000, 0) };
        var mesh = new StaticMesh(v, [0, 1, 2, 0, 2, 3]);
        var collision = new CollisionWorld(mesh, mesh);
        var map = new GameMap(mapName, collision, [new SpawnPoint(new Vector3(-20, 0, 0), 0f), new SpawnPoint(new Vector3(20, 0, 0), 0f)], 96);
        var client = new ClientOptions { LoadMap = _ => new LoadedMap(collision, 96) };
        var h = new Harness(Link, seed: 5, 0, config, serverOptions: options, map: map, clientOptions: client);
        var log = new List<string>();
        h.Server.Log += log.Add;
        h.AddClient(nonce: 12, options: client with { RequestedSide = Team.Chaos });
        h.Run(TimeSpan.FromSeconds(3));
        return (h, log);
    }

    static void Send(Harness h, GameMode mode, RuleSet rules, ContentExtras content, string? map = null, double seconds = 0.5)
    {
        Assert.True(h.Clients[0].SendDevNewMatch(mode, map is null ? DevMatchMap.Current : DevMatchMap.Classic, map ?? "", 0, 0, content, rules));
        h.Run(TimeSpan.FromSeconds(seconds));
    }

    [Fact]
    public void NEW_MATCH_switches_mode_rules_and_profile_through_the_supervisor_path()
    {
        var (h, log) = Make(Setup());
        Assert.Equal(ClientStatus.Connected, h.Clients[0].Status);
        Send(h, GameMode.SeizeGround, Custom, ContentExtras.None);
        Assert.Equal(new MatchPick("mp_tdm_09", null, "seize", Custom, ContentExtras.None), h.Server.Picked);
        Assert.Equal(MatchState.Ended, h.Server.World.State);
        Assert.Equal(DevNote.Applied, h.Clients[0].Dev?.Note);
        Assert.Contains("Seize Ground on Manufactorum, 3 rules changed, Faithful", h.Clients[0].Dev?.Text);
        Assert.Contains(log, l => l.Contains("dev tools: new match Seize Ground on Manufactorum"));
        Assert.Equal("map=mp_tdm_09\nhome=seize\nrules=" + RuleShareCode.Encode(Custom) + "\ncontent=faithful", RotationSupervisor.PickText(h.Server.Picked!));
        // a second request while the pick is on its way changes nothing
        Send(h, GameMode.Annihilation, RuleSet.Default, ContentExtras.All, "mp_tdm_01");
        Assert.Equal("mp_tdm_09", h.Server.PickedMap);
        Assert.Equal(GameServer.PickOnItsWay, h.Clients[0].Dev?.Text);
    }

    [Fact]
    public void NEW_MATCH_on_a_named_map_and_a_no_change_request_only_restarts()
    {
        var (h, _) = Make(Setup());
        Send(h, GameMode.Annihilation, RuleSet.Default, h.Server.World.Config.Extras);   // nothing changes
        Assert.Null(h.Server.Picked);
        Assert.Contains("restarted", h.Clients[0].Dev?.Text);
        var (h2, _) = Make(Setup());
        Send(h2, GameMode.SeizeGround, RuleSet.Default, ContentExtras.None, "mp_dom_02");
        Assert.Equal(new MatchPick("mp_dom_02", null, "seize", RuleSet.Default, ContentExtras.None), h2.Server.Picked);
    }

    [Fact]
    public void NEW_MATCH_refusals_say_why_and_leave_the_match_running()
    {
        var (h, log) = Make(Setup(), mapName: "mp_tdm_01");   // Aquila offers Annihilation only
        Send(h, GameMode.SeizeGround, RuleSet.Default, ContentExtras.None);
        Assert.Equal(DevNote.MapRefused, h.Clients[0].Dev?.Note);
        Assert.Null(h.Server.Picked);
        Send(h, GameMode.SeizeGround, RuleSet.Default, ContentExtras.None, "mp_tdm_01");
        Assert.Equal(DevNote.MapRefused, h.Clients[0].Dev?.Note);
        Send(h, GameMode.Annihilation, RuleSet.Default, ContentExtras.Musou);
        Assert.Equal(DevNote.NotInThisMode, h.Clients[0].Dev?.Note);
        Assert.Contains("Musou Mode and Warfront", h.Clients[0].Dev?.Text);
        Send(h, GameMode.Annihilation, RuleSet.Default, ContentProfiles.WarfrontProfile);
        Assert.Equal(DevNote.NotInThisMode, h.Clients[0].Dev?.Note);
        // a rule this build does not run yet
        h.Clients[0].SendDevNewMatch(GameMode.Annihilation, DevMatchMap.Current, "", 0, 0, ContentExtras.None, RuleSet.Default.With(RuleId.Gravity, 50));
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Equal(DevNote.BadValue, h.Clients[0].Dev?.Note);
        Assert.Contains("Gravity", h.Clients[0].Dev?.Text);
        Assert.NotEqual(MatchState.Ended, h.Server.World.State);
        Assert.Null(h.Server.Picked);
        Assert.Null(GameServer.ContentRefusal(ContentExtras.All));   // this build has added content (an extras-off build answers "This build plays Faithful only.")
        Assert.NotNull(GameServer.ContentRefusal(ContentExtras.All | (ContentExtras)0x8000_0000u));
        // without the supervisor
        var (alone, _) = Make(new DevToolsSetup(IPAddress.Loopback, null));
        Send(alone, GameMode.SeizeGround, RuleSet.Default, ContentExtras.None);
        Assert.Equal(DevNote.NoMapChange, alone.Clients[0].Dev?.Note);
        // and a server without the tools ignores it
        var (off, offLog) = Make(null);
        Assert.True(off.Clients[0].SendDevNewMatch(GameMode.SeizeGround, DevMatchMap.Current, "", 0, 0, ContentExtras.None, RuleSet.Default));
        off.Run(TimeSpan.FromSeconds(0.3));
        Assert.Null(off.Server.Picked);
        Assert.Contains(offLog, l => l.Contains("dev tools request ignored"));
    }

    [Fact]
    public void NEW_MATCH_in_Musou_Mode_is_refused()
    {
        var (h, _) = Make(Setup(), config: new SimConfig { Extras = ContentExtras.Musou });
        Send(h, GameMode.SeizeGround, RuleSet.Default, ContentExtras.None);
        Assert.Equal(DevNote.NotInThisMode, h.Clients[0].Dev?.Note);
        Assert.Null(h.Server.Picked);
    }

    // ---------------------------------------------------------------- the content profile auto-switch

    [Fact]
    public void The_follow_decision_switches_Classic_profiles_only_and_never_loops()
    {
        Assert.Equal(ProfileFollowDecision.Switch, ProfileFollow.Decide(ContentExtras.All, ContentExtras.None, extrasCompiled: true));
        Assert.Equal(ProfileFollowDecision.Switch, ProfileFollow.Decide(ContentExtras.None, ContentExtras.All, extrasCompiled: true));
        Assert.Equal(ProfileFollowDecision.Join, ProfileFollow.Decide(ContentExtras.All, ContentExtras.All & ~ContentExtras.Weather, extrasCompiled: true));   // weather aside
        Assert.Equal(ProfileFollowDecision.Join, ProfileFollow.Decide(ContentExtras.Musou, ContentExtras.All, extrasCompiled: true));                      // never Musou Mode
        Assert.Equal(ProfileFollowDecision.Join, ProfileFollow.Decide(ContentProfiles.WarfrontProfile, ContentExtras.None, extrasCompiled: true));         // nor Warfront
        Assert.Equal(ProfileFollowDecision.Join, ProfileFollow.Decide(ContentExtras.All, ContentExtras.Musou, extrasCompiled: true));                      // review L3: a Musou client never follows to Classic PvP
        Assert.Equal(ProfileFollowDecision.Join, ProfileFollow.Decide(ContentExtras.None, ContentProfiles.WarfrontProfile, extrasCompiled: true));         // nor a Warfront client
        Assert.Equal(ProfileFollowDecision.Refuse, ProfileFollow.Decide(ContentExtras.All, ContentExtras.None, extrasCompiled: false));                    // an extras-off build
        Assert.Equal(ProfileFollowDecision.Join, ProfileFollow.Decide(ContentExtras.None, ContentExtras.Weather, extrasCompiled: false));   // a Faithful server joins as it is
        Assert.Equal(ProfileFollowDecision.Refuse, ProfileFollow.Decide(ContentExtras.All | (ContentExtras)0x8000_0000u, ContentExtras.None, extrasCompiled: true));   // an unknown flag
        Assert.Equal(ProfileFollowDecision.Refuse, ProfileFollow.Decide(ContentExtras.All, ContentExtras.None, extrasCompiled: true, switchesSoFar: ProfileFollow.MaxSwitches));
        Assert.Equal("This build plays Faithful only.", ConnectFailure.RejectText(RejectReason.ConfigMismatch, null, ContentExtras.All, ContentExtras.None, extrasCompiled: false));
    }

    static readonly SimConfig Extended = new() { Extras = ContentExtras.All };

    [Fact]
    public void A_Faithful_client_stops_at_the_Challenge_of_an_Extended_server_and_joins_on_Extended()
    {
        var h = new Harness(Link, seed: 3, 0, Extended);
        var faithful = h.AddClient(new SimConfig(), nonce: 21, options: new ClientOptions { FollowServerProfile = true });
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Equal((ClientStatus.Rejected, (ContentExtras?)ContentExtras.All), (faithful.Status, faithful.SwitchProfileTo));
        Assert.Empty(h.Server.World.Players);   // no Hello reached the server's join check
        var rejoin = h.AddClient(new SimConfig { Extras = faithful.SwitchProfileTo!.Value }, nonce: 22, options: new ClientOptions { FollowServerProfile = true });
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(ClientStatus.Connected, rejoin.Status);
        Assert.Null(rejoin.SwitchProfileTo);
    }

    [Fact]
    public void The_switch_count_in_the_client_options_is_the_cap_the_join_runs()
    {
        // review M2: the Godot client hands the switches made in a row to each new join (ClientOptions.ProfileSwitchesSoFar), so ProfileFollow.Decide's cap is the one that runs
        var h = new Harness(Link, seed: 9, 0, Extended);
        var last = h.AddClient(new SimConfig(), nonce: 61, options: new ClientOptions { FollowServerProfile = true, ProfileSwitchesSoFar = ProfileFollow.MaxSwitches - 1 });
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Equal((ClientStatus.Rejected, (ContentExtras?)ContentExtras.All), (last.Status, last.SwitchProfileTo));   // one switch left: it switches
        var spent = h.AddClient(new SimConfig(), nonce: 62, options: new ClientOptions { FollowServerProfile = true, ProfileSwitchesSoFar = ProfileFollow.MaxSwitches });
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Equal((ClientStatus.Rejected, RejectReason.ConfigMismatch, (ContentExtras?)null), (spent.Status, spent.RejectedBecause, spent.SwitchProfileTo));   // the refusal, no fourth switch
        Assert.Equal("the server plays the extended profile; 3 switches in a row did not reach the match", spent.RejectDetail);
        Assert.Empty(h.Server.World.Players);
    }

    [Fact]
    public void A_Musou_or_Warfront_client_never_follows_a_Classic_server()
    {
        var h = new Harness(Link, seed: 10, 0, Extended);
        var musou = h.AddClient(new SimConfig { Extras = ContentExtras.Musou }, nonce: 71, options: new ClientOptions { FollowServerProfile = true });
        var warfront = h.AddClient(new SimConfig { Extras = ContentProfiles.WarfrontProfile }, nonce: 72, options: new ClientOptions { FollowServerProfile = true });
        h.Run(TimeSpan.FromSeconds(1));
        foreach (var c in new[] { musou, warfront })
            Assert.Equal((ClientStatus.Rejected, RejectReason.ConfigMismatch, (ContentExtras?)null), (c.Status, c.RejectedBecause, c.SwitchProfileTo));   // the server's own refusal
    }

    [Fact]
    public void A_client_follows_a_profile_the_server_changed_at_a_match_boundary()
    {
        // the supervisor's next child plays Faithful after a NEW MATCH: the rejoin (an Extended client) reads the new profile in its Challenge and joins again on it
        var next = new Harness(Link, seed: 4, 0, new SimConfig());
        var rotated = next.AddClient(Extended, nonce: 31, options: new ClientOptions { FollowServerProfile = true });
        next.Run(TimeSpan.FromSeconds(1));
        Assert.Equal((ContentExtras?)ContentExtras.None, rotated.SwitchProfileTo);
        var followed = next.AddClient(new SimConfig { Extras = rotated.SwitchProfileTo!.Value }, nonce: 32, options: new ClientOptions { FollowServerProfile = true });
        next.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(ClientStatus.Connected, followed.Status);
    }

    [Fact]
    public void Musou_and_Warfront_are_never_followed_and_a_client_without_following_keeps_the_refusal()
    {
        var musou = new Harness(Link, seed: 6, 0, new SimConfig { Extras = ContentExtras.Musou });
        var classic = musou.AddClient(Extended, nonce: 41, options: new ClientOptions { FollowServerProfile = true });
        musou.Run(TimeSpan.FromSeconds(1));
        Assert.Equal((ClientStatus.Rejected, RejectReason.ConfigMismatch, (ContentExtras?)null), (classic.Status, classic.RejectedBecause, classic.SwitchProfileTo));   // the server's own refusal
        Assert.Equal("This server runs another content profile (musou).", ConnectFailure.RejectText(classic.RejectedBecause, classic.RejectDetail, classic.ServerContent, classic.OwnContent));
        var h = new Harness(Link, seed: 7, 0, Extended);
        var plain = h.AddClient(new SimConfig(), nonce: 42);   // FollowServerProfile off (tools, tests, --no-profile-follow)
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Equal((ClientStatus.Rejected, RejectReason.ConfigMismatch, (ContentExtras?)null), (plain.Status, plain.RejectedBecause, plain.SwitchProfileTo));
        Assert.StartsWith("The server plays the Extended content profile", ConnectFailure.RejectText(plain.RejectedBecause, plain.RejectDetail, plain.ServerContent, plain.OwnContent));
    }

    [Fact]
    public void A_config_mismatch_within_one_profile_names_no_lobby_choice()
    {
        var h = new Harness(Link, seed: 8, 0, Extended);
        var other = h.AddClient(Extended with { RespawnTime = 9f }, nonce: 51, options: new ClientOptions { FollowServerProfile = true });   // a restore switch on one side
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Equal((ClientStatus.Rejected, RejectReason.ConfigMismatch, (ContentExtras?)null), (other.Status, other.RejectedBecause, other.SwitchProfileTo));
        Assert.Equal(ConnectFailure.SettingsDifferText, ConnectFailure.RejectText(other.RejectedBecause, other.RejectDetail, other.ServerContent, other.OwnContent));
    }
}

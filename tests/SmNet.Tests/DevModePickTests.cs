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
/// devtools-mode-pick (protocol 96; the owner 2026-12-01): the developer tools' mode pick. It ends the match and hands the supervisor a map and the new mode by the map pick's own path: the current map
/// when it offers the mode, else the mode's first pickable map; the mode becomes the supervisor's own (its home mode), so later map picks and rotations stay in it. The mode being played only restarts;
/// a pick on its way makes a second one a no-op; it is refused without the supervisor and in Musou Mode. Synthetic data only.
/// </summary>
public sealed class DevModePickTests
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);
    static readonly MatchRules Rules = new() { TimeLimit = 0f, ScoreLimit = 1000, CountdownTime = 0f, RestartDelay = 5f };

    static readonly MapEntry Manufactorum = new("mp_tdm_09", "Manufactorum", ["teamdeathmatch", "domination"], true);
    static readonly MapEntry Aquila = new("mp_tdm_01", "Aquila", ["teamdeathmatch"], true);
    static readonly MapEntry Bridge = new("mp_tdm_17", "Shattered Bridge", ["teamdeathmatch", "domination"], true);
    static readonly MapEntry SeizeOnly = new("mp_dom_02", "Seize Only", ["domination"], true);
    static readonly MapEntry[] Catalog = [Bridge, Manufactorum, Aquila, SeizeOnly];

    static Dictionary<GameMode, IReadOnlyList<MapEntry>> ModeMaps() => new()
    {
        [GameMode.Annihilation] = DevMapPicks.For(Catalog, GameMode.Annihilation),   // Manufactorum, Aquila, Shattered Bridge
        [GameMode.SeizeGround] = DevMapPicks.For(Catalog, GameMode.SeizeGround),     // Manufactorum, Seize Only, Shattered Bridge
    };

    static DevToolsSetup Setup(Dictionary<GameMode, IReadOnlyList<MapEntry>>? modeMaps = null) =>
        new(IPAddress.Loopback, null, null, DevMapPicks.For(Catalog, GameMode.Annihilation).Select(m => m.Name).ToList(), Supervised: true, ModeMaps: modeMaps ?? ModeMaps());

    static (Harness H, List<string> Log) Make(DevToolsSetup? setup, string? mapName = null, SimConfig? config = null)
    {
        var options = new ServerOptions { DevTools = setup, Match = Rules };
        GameMap? map = null;
        ClientOptions? client = null;
        if (mapName is not null)
        {
            var v = new[] { new Vector3(-2000, -2000, 0), new Vector3(2000, -2000, 0), new Vector3(2000, 2000, 0), new Vector3(-2000, 2000, 0) };
            var mesh = new StaticMesh(v, [0, 1, 2, 0, 2, 3]);
            var collision = new CollisionWorld(mesh, mesh);
            map = new GameMap(mapName, collision, [new SpawnPoint(new Vector3(-20, 0, 0), 0f), new SpawnPoint(new Vector3(20, 0, 0), 0f)], 96);
            client = new ClientOptions { LoadMap = _ => new LoadedMap(collision, 96) };
        }
        var h = new Harness(Link, seed: 5, 1, config, serverOptions: options, map: map, clientOptions: client);
        var log = new List<string>();
        h.Server.Log += log.Add;
        h.AddClient(nonce: 12, options: (client ?? new ClientOptions()) with { RequestedSide = Team.Chaos });
        h.Run(TimeSpan.FromSeconds(3));
        return (h, log);
    }

    static void Pick(Harness h, GameMode mode, double seconds = 0.5)
    {
        h.Clients[0].SendDevCommand(DevCommandKind.PickMode, (byte)mode, true);
        h.Run(TimeSpan.FromSeconds(seconds));
    }

    [Fact]
    public void A_mode_pick_keeps_the_map_being_played_when_it_offers_the_mode()
    {
        var (h, log) = Make(Setup(), "mp_tdm_09");
        Assert.Equal(MatchState.Playing, h.Server.World.State);
        Pick(h, GameMode.SeizeGround);
        Assert.Equal(("mp_tdm_09", (string?)null, (string?)"seize"), (h.Server.PickedMap, h.Server.PickedModeOverride, h.Server.PickedHomeMode));
        Assert.Equal(MatchState.Ended, h.Server.World.State);
        Assert.True(h.Server.RotationDue, "the match ends as for a map pick: the supervisor starts the next match");
        Assert.True(h.Clients[0].Match.NextMap, "clients are told to rejoin, as after a rotation");
        Assert.Equal(DevNote.Applied, h.Clients[0].Dev!.Note);
        Assert.Equal("Seize Ground on Manufactorum (this map): everyone rejoins in a few seconds.", h.Clients[0].Dev!.Text);
        Assert.Contains(log, l => l.StartsWith("dev tools: mode pick Seize Ground on mp_tdm_09 (the map being played)"));
    }

    [Fact]
    public void A_mode_pick_plays_the_modes_first_map_when_the_map_being_played_does_not_offer_it()
    {
        var (h, log) = Make(Setup(), "mp_tdm_01");   // Aquila: Annihilation only
        Pick(h, GameMode.SeizeGround);
        Assert.Equal(("mp_tdm_09", (string?)"seize"), (h.Server.PickedMap, h.Server.PickedHomeMode));   // the first map of the Seize Ground list
        Assert.Equal("Seize Ground on Manufactorum (mp_tdm_01 does not offer it): everyone rejoins in a few seconds.", h.Clients[0].Dev!.Text);
        Assert.Contains(log, l => l.Contains("the first Seize Ground map; mp_tdm_01 does not offer it"));

        // a list whose first map is another one: that map is taken, not the current one
        var other = ModeMaps(); other[GameMode.SeizeGround] = [SeizeOnly, Bridge];
        var (h2, _) = Make(Setup(other), "mp_tdm_09");
        Pick(h2, GameMode.SeizeGround);
        Assert.Equal(("mp_dom_02", (string?)"seize"), (h2.Server.PickedMap, h2.Server.PickedHomeMode));

        // no map loaded at all (a graybox server): the first map too
        var (h3, _) = Make(Setup());
        Pick(h3, GameMode.SeizeGround);
        Assert.Equal("mp_tdm_09", h3.Server.PickedMap);
    }

    [Fact]
    public void Picking_the_mode_being_played_restarts_the_match_with_fresh_scores()   // (the restart itself is World.DevRestartMatch, pinned by the developer tools' restart tests)
    {
        var (h, log) = Make(Setup(), "mp_tdm_09");
        Assert.Equal(GameMode.Annihilation, h.Server.World.Rules!.Mode);
        Pick(h, GameMode.Annihilation);
        Assert.Null(h.Server.PickedMap);
        Assert.Null(h.Server.PickedHomeMode);
        Assert.False(h.Server.RotationDue);
        Assert.NotEqual(MatchState.Ended, h.Server.World.State);
        Assert.Equal(DevNote.Applied, h.Clients[0].Dev!.Note);
        Assert.Equal("Annihilation is being played: the match restarted with fresh scores.", h.Clients[0].Dev!.Text);
        Assert.Contains(log, l => l.StartsWith("dev tools: mode pick Annihilation is the mode being played: restart match, fresh scores"));
    }

    [Fact]
    public void A_fallen_back_match_picking_its_own_mode_makes_it_the_servers_mode_on_this_map()
    {
        // this match plays Annihilation because its map could not run Seize Ground, the server's mode; picking Annihilation makes Annihilation the server's mode (a pick, not a restart)
        var (h, _) = Make(Setup() with { HomeMode = GameMode.SeizeGround, HomeModeMaps = new HashSet<string> { "mp_tdm_09" } }, "mp_tdm_01");
        Pick(h, GameMode.Annihilation);
        Assert.Equal(("mp_tdm_01", (string?)null, (string?)"annihilation"), (h.Server.PickedMap, h.Server.PickedModeOverride, h.Server.PickedHomeMode));
        Assert.Equal(MatchState.Ended, h.Server.World.State);
    }

    [Fact]
    public void A_second_pick_while_one_is_on_its_way_changes_nothing()
    {
        var (h, _) = Make(Setup(), "mp_tdm_09");
        Pick(h, GameMode.SeizeGround, 0.3);
        Pick(h, GameMode.Annihilation, 0.3);
        Assert.Equal(("mp_tdm_09", (string?)"seize"), (h.Server.PickedMap, h.Server.PickedHomeMode));
        Assert.Equal((DevNote.Applied, "A map or mode change is already on its way."), (h.Clients[0].Dev!.Note, h.Clients[0].Dev!.Text));   // review: said in words, not "Done."
        h.Clients[0].SendDevCommand(DevCommandKind.PickMap, 2, true);   // a map pick after it: nothing either
        h.Run(TimeSpan.FromSeconds(0.3));
        Assert.Equal(("mp_tdm_09", (string?)"seize"), (h.Server.PickedMap, h.Server.PickedHomeMode));

        // and a mode pick after a map pick on its way changes nothing
        var (h2, _) = Make(Setup(), "mp_tdm_09");
        h2.Clients[0].SendDevCommand(DevCommandKind.PickMap, 1, true);
        h2.Run(TimeSpan.FromSeconds(0.3));
        Pick(h2, GameMode.SeizeGround, 0.3);
        Assert.Equal(("mp_tdm_01", (string?)null), (h2.Server.PickedMap, h2.Server.PickedHomeMode));
        Assert.Equal("A map or mode change is already on its way.", h2.Clients[0].Dev!.Text);
        h2.Clients[0].SendDevCommand(DevCommandKind.PickMap, 2, true);   // and a second map pick says the same
        h2.Run(TimeSpan.FromSeconds(0.3));
        Assert.Equal(("mp_tdm_01", "A map or mode change is already on its way."), (h2.Server.PickedMap, h2.Clients[0].Dev!.Text));
    }

    [Fact]
    public void A_restart_after_a_mode_pick_cancels_it_and_its_mode()
    {
        var (h, _) = Make(Setup(), "mp_tdm_09");
        Pick(h, GameMode.SeizeGround, 0.3);
        h.Clients[0].SendDevCommand(DevCommandKind.RestartMatch, 0, true);
        h.Run(TimeSpan.FromSeconds(0.3));
        Assert.Null(h.Server.PickedMap);
        Assert.Null(h.Server.PickedHomeMode);
    }

    [Fact]
    public void Without_the_supervisor_a_mode_pick_is_refused_and_the_match_goes_on()
    {
        var (h, log) = Make(new DevToolsSetup(IPAddress.Loopback, null), "mp_tdm_09");
        Pick(h, GameMode.SeizeGround);
        Assert.Null(h.Server.PickedMap);
        Assert.Equal(MatchState.Playing, h.Server.World.State);
        Assert.Equal(DevNote.NoMapChange, h.Clients[0].Dev!.Note);
        Assert.Contains(log, l => l.StartsWith("dev tools: mode pick refused: this server cannot change its map"));

        var (off, offLog) = Make(null, "mp_tdm_09");   // no developer tools at all
        Pick(off, GameMode.SeizeGround);
        Assert.Null(off.Server.PickedMap);
        Assert.Contains(offLog, l => l.StartsWith("dev tools request ignored"));
    }

    [Fact]
    public void A_supervised_server_whose_map_list_was_unreadable_refuses_and_says_why()
    {
        // review: Supervised with no ModeMaps happens only when the install's map list could not be read at start (Program.cs)
        var (h, log) = Make(new DevToolsSetup(IPAddress.Loopback, null, Supervised: true), "mp_tdm_09");
        Pick(h, GameMode.SeizeGround);
        Assert.Null(h.Server.PickedMap);
        Assert.Equal(MatchState.Playing, h.Server.World.State);
        Assert.Equal((DevNote.NoMapChange, "The install's map list could not be read; the mode pick is off on this server."), (h.Clients[0].Dev!.Note, h.Clients[0].Dev!.Text));
        Assert.Contains(log, l => l == "dev tools: mode pick refused: the install's map list could not be read at start, so this server has no map lists");
    }

    [Fact]
    public void A_mode_pick_is_refused_in_Musou_Mode()
    {
        if (!ContentExtras.Compiled) return;   // a build without added content has no Musou Mode
        var (h, log) = Make(Setup(), config: new SimConfig { Extras = ContentExtras.Musou });
        Pick(h, GameMode.SeizeGround);
        Assert.Null(h.Server.PickedMap);
        Assert.NotEqual(MatchState.Ended, h.Server.World.State);
        Assert.Equal(DevNote.NotInThisMode, h.Clients[0].Dev!.Note);
        Assert.Contains(log, l => l.StartsWith("dev tools: mode pick refused: not in Musou Mode"));
    }

    [Fact]
    public void An_unknown_mode_or_a_mode_no_map_offers_is_refused()
    {
        var (h, _) = Make(Setup(), "mp_tdm_09");
        h.Clients[0].SendDevCommand(DevCommandKind.PickMode, 2, true);
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Null(h.Server.PickedMap);
        Assert.Equal(DevNote.BadValue, h.Clients[0].Dev!.Note);

        var none = ModeMaps(); none[GameMode.SeizeGround] = [];
        var (h2, _) = Make(Setup(none), "mp_tdm_01");
        Pick(h2, GameMode.SeizeGround);
        Assert.Null(h2.Server.PickedMap);
        Assert.Equal(MatchState.Playing, h2.Server.World.State);
        Assert.Equal(DevNote.MapRefused, h2.Clients[0].Dev!.Note);
        Assert.Equal("No map of this install offers Seize Ground; the match goes on.", h2.Clients[0].Dev!.Text);
    }

    [Fact]
    public void A_mode_pick_never_comes_from_a_bot()
    {
        var (h, _) = Make(Setup());
        var bot = h.AddClient(nonce: 77, options: new ClientOptions { Bot = true });
        h.Run(TimeSpan.FromSeconds(1));
        Assert.True(bot.SendDevCommand(DevCommandKind.PickMode, (byte)GameMode.SeizeGround, true), "the bot's request went out (the server ignores it)");
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Null(h.Server.PickedMap);
    }

    // ---- the wire and the panel ----

    [Fact]
    public void The_mode_pick_crosses_the_wire_and_the_next_kind_is_refused()
    {
        Assert.Equal(101u, (uint)Protocol.Version);
        Assert.Equal(18, (int)DevCommandKind.PickMode);
        foreach (var mode in new[] { GameMode.Annihilation, GameMode.SeizeGround })
        {
            var cmd = new DevCommand(9u, DevCommandKind.PickMode, (byte)mode, true);
            var bytes = Protocol.Write(cmd);
            Assert.Equal(Protocol.DevCommandBytes, bytes.Length);
            Assert.Equal(cmd, Protocol.Read(bytes));
        }
        var next = Protocol.Write(new DevCommand(9u, DevCommandKind.PickMode, 0, true)); next[5] = (byte)DevCommandKind.TuneSync + 1;   // protocol 97 added 19 and 20 (devtools-bot-controls), protocol 101 21 (tuning-panel)
        Assert.Null(Protocol.Read(next));
    }

    [Fact]
    public void The_panels_mode_word_and_row_choices()
    {
        Assert.True(DevModeWords.TryCommand("mode", "seize", out var kind, out byte argument));
        Assert.Equal((DevCommandKind.PickMode, (byte)GameMode.SeizeGround), (kind, argument));
        Assert.True(DevModeWords.TryCommand("mode", "annihilation", out kind, out argument));
        Assert.Equal((DevCommandKind.PickMode, (byte)GameMode.Annihilation), (kind, argument));
        Assert.True(DevModeWords.TryCommand("mode", "SEIZE", out _, out argument));
        Assert.Equal((byte)GameMode.SeizeGround, argument);
        Assert.False(DevModeWords.TryCommand("mode", "ffa", out _, out _));
        Assert.False(DevModeWords.TryCommand("mode", "", out _, out _));
        Assert.False(DevModeWords.TryCommand("map", "seize", out _, out _));
        Assert.Equal([(GameMode.Annihilation, "ANNIHILATION"), (GameMode.SeizeGround, "SEIZE GROUND")], DevModeWords.Choices);
    }

    // ---- the supervisors ----

    [Fact]
    public void The_pick_file_carries_the_new_mode_as_key_value_lines()
    {
        string file = Path.Combine(Path.GetTempPath(), $"sm-pick-test-{Guid.NewGuid():N}.txt");
        try
        {
            Assert.Equal("map=mp_tdm_09\nhome=seize", RotationSupervisor.PickText(new MatchPick("mp_tdm_09", null, "seize")));   // host rules M2: key=value throughout
            File.WriteAllText(file, RotationSupervisor.PickText(new MatchPick("mp_tdm_09", null, "seize")));
            Assert.Equal(new MatchPick("mp_tdm_09", null, "seize"), RotationSupervisor.TakePick(file));
            File.WriteAllText(file, RotationSupervisor.PickText(new MatchPick("mp_tdm_17", "annihilation", "annihilation")));
            Assert.Equal(new MatchPick("mp_tdm_17", "annihilation", "annihilation"), RotationSupervisor.TakePick(file));
            File.WriteAllText(file, "map=mp_tdm_17\nfallback=annihilation");   // a map pick's file
            Assert.Equal(new MatchPick("mp_tdm_17", "annihilation"), RotationSupervisor.TakePick(file));
            File.WriteAllText(file, "map=mp_tdm_17\nhome=ffa");   // not a mode a pick gives: the whole pick is refused
            Assert.Null(RotationSupervisor.TakePick(file));
            File.WriteAllText(file, "mp_tdm_17\nhome=seize");   // the old positional layout is not read
            Assert.Null(RotationSupervisor.TakePick(file));
            File.WriteAllText(file, "map=../../evil\nhome=seize");   // no map: nothing
            Assert.Null(RotationSupervisor.TakePick(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void The_dev_supervisor_keeps_a_picked_mode_through_later_map_picks_and_rotations()
    {
        var args = new[] { "--bind", "127.0.0.1", "--port", "27401", "--dev-tools", "--mode", "annihilation", "--map", "mp_tdm_09" };
        var plan = new RotationSupervisor.DevPlan();
        Assert.True(plan.Next(ServerCommandLine.RotationExit, new MatchPick("mp_tdm_09", null, "seize"), started: true));   // the mode pick
        Assert.Equal(("mp_tdm_09", (string?)null, (string?)"seize"), (plan.Map, plan.Mode, plan.Home));
        var child = RotationSupervisor.DevChildArguments(RotationSupervisor.WithMatch(args, plan.Settings), plan.Map, 1, plan.Mode);
        Assert.True(ServerCommandLine.TryParse(child, out var cli, out var error), error);
        Assert.Equal((GameMode.SeizeGround, "mp_tdm_09"), (cli.Mode, cli.Map));
        Assert.Single(child, a => a == "--mode");

        Assert.True(plan.Next(ServerCommandLine.RotationExit, new MatchPick("mp_tdm_17", null), started: true));   // a later map pick: the mode stays
        Assert.Equal(("mp_tdm_17", (string?)"seize"), (plan.Map, plan.Home));
        Assert.True(plan.Next(ServerCommandLine.RotationExit, null, started: true));   // a match end with no pick: the mode stays
        Assert.Equal("seize", plan.Home);
        child = RotationSupervisor.DevChildArguments(RotationSupervisor.WithMatch(args, plan.Settings), plan.Map, 3, plan.Mode);
        Assert.True(ServerCommandLine.TryParse(child, out cli, out error), error);
        Assert.Equal((GameMode.SeizeGround, "mp_tdm_17"), (cli.Mode, cli.Map));

        Assert.True(plan.Next(ServerCommandLine.RotationExit, new MatchPick("mp_tdm_17", null, "annihilation"), started: true));   // back to Annihilation
        Assert.Equal("annihilation", plan.Home);
        Assert.True(plan.Next(1, null, started: false));   // that match could not start: back to the map and the mode before it
        Assert.Equal(("mp_tdm_17", (string?)"seize"), (plan.Map, plan.Home));
    }

    [Fact]
    public void WithMatch_replaces_or_adds_the_mode_and_no_settings_leave_the_arguments_alone()
    {
        string[] withMode = ["--port", "1", "--mode", "annihilation", "--dev-tools"];
        Assert.Equal(["--port", "1", "--dev-tools", "--mode", "seize"], RotationSupervisor.WithMatch(withMode, new MatchSettings("seize")));
        Assert.Equal(["--dev-tools", "--mode", "seize"], RotationSupervisor.WithMatch(["--dev-tools"], new MatchSettings("seize")));
        Assert.Equal(["--dev-tools", "--mode", "seize"], RotationSupervisor.WithMatch(["--mode", "ffa", "--dev-tools"], new MatchSettings("seize")));   // a pick always names a team mode
        Assert.Same(withMode, RotationSupervisor.WithMatch(withMode, MatchSettings.None));
    }

    [Fact]
    public void The_rotation_replans_for_a_picked_mode_and_stays_in_it_through_map_picks_and_turns()
    {
        var annihilation = new List<string> { "mp_tdm_09", "mp_tdm_01", "mp_tdm_17" };
        var seize = new List<string> { "mp_tdm_09", "mp_dom_02", "mp_tdm_17" };
        var asked = new List<GameMode>();
        var turns = new RotationSupervisor.RotationTurns(annihilation, m => { asked.Add(m); return m == GameMode.SeizeGround ? seize : annihilation; });
        Assert.Equal("mp_tdm_09", turns.Map);
        Assert.Null(turns.Next(null));
        Assert.Equal("mp_tdm_01", turns.Map);   // the rotation's own turn

        Assert.Equal(seize, turns.Next(new MatchPick("mp_dom_02", null, "seize")));   // the mode pick: the new mode's list, the picked map is its own turn
        Assert.Equal([GameMode.SeizeGround], asked);
        Assert.Equal(("mp_dom_02", false, (string?)"seize"), (turns.Map, turns.Forced, turns.Home));
        Assert.Null(turns.Next(null));
        Assert.Equal("mp_tdm_17", turns.Map);   // the rotation goes on after the picked map, in Seize Ground

        Assert.Null(turns.Next(new MatchPick("mp_dom_02", null, null)));   // a later map pick: the mode stays
        Assert.Equal(("mp_dom_02", true, (string?)"seize"), (turns.Map, turns.Forced, turns.Home));
        Assert.Null(turns.Next(null));
        Assert.Equal(("mp_tdm_09", (string?)"seize"), (turns.Map, turns.Home));   // the list's next turn, still the Seize Ground list
        Assert.Equal(seize, turns.Maps);
        Assert.Single(asked);

        // a picked map that is not in the new list plays first, then the new list from its start
        var other = new RotationSupervisor.RotationTurns(annihilation, m => seize);
        Assert.Equal(seize, other.Next(new MatchPick("mp_tdm_01", null, "seize")));
        Assert.Equal(("mp_tdm_01", true), (other.Map, other.Forced));
        other.Next(null);
        Assert.Equal("mp_tdm_09", other.Map);
    }

    [Fact]
    public void A_failed_rotation_replan_plays_the_picked_map_alone_never_the_old_modes_list()
    {
        // review: an unreadable install (replan null) or a plan with no maps must not leave the Annihilation list running in Seize Ground
        var annihilation = new List<string> { "mp_tdm_09", "mp_tdm_01", "mp_tdm_17" };
        foreach (Func<GameMode, List<string>?>? replan in new Func<GameMode, List<string>?>?[] { _ => null, _ => [], null })
        {
            var turns = new RotationSupervisor.RotationTurns(annihilation, replan);
            Assert.Null(turns.Next(null));   // mp_tdm_01
            Assert.Equal(["mp_tdm_09"], turns.Next(new MatchPick("mp_tdm_09", null, "seize")));
            Assert.Equal(("mp_tdm_09", false, (string?)"seize"), (turns.Map, turns.Forced, turns.Home));
            Assert.Equal(["mp_tdm_09"], turns.Maps);
            turns.Next(null);
            Assert.Equal("mp_tdm_09", turns.Map);   // the picked map again, in the picked mode, until another pick
            Assert.DoesNotContain("mp_tdm_01", turns.Maps);
        }
        // a picked map file (added content) alone too; the supervisor's log names it by its file name only
        string file = Path.Combine(Path.GetTempPath(), "private", "open.smmap");   // rooted on any platform
        var files = new RotationSupervisor.RotationTurns(annihilation, _ => null);
        Assert.Equal([file], files.Next(new MatchPick(file, null, "seize")));
        Assert.Equal((file, (string?)"seize"), (files.Map, files.Home));
        Assert.Equal(["open.smmap"], files.Maps.Select(RotationSupervisor.MapLabel));
    }

    [Fact]
    public void A_rotation_list_for_another_mode_keeps_its_maps_that_offer_it_or_takes_the_modes_picks()
    {
        Assert.True(ServerCommandLine.TryParse(["--maps", "all"], out var all, out _));
        Assert.Equal(["mp_tdm_17", "mp_tdm_09", "mp_dom_02"], RotationSupervisor.PlanForMode(Catalog, all, GameMode.SeizeGround));
        Assert.True(ServerCommandLine.TryParse(["--maps", "mp_tdm_01,mp_tdm_17,mp_tdm_09"], out var named, out _));
        Assert.Equal(["mp_tdm_17", "mp_tdm_09"], RotationSupervisor.PlanForMode(Catalog, named, GameMode.SeizeGround));
        Assert.True(ServerCommandLine.TryParse(["--maps", "mp_tdm_01"], out var aquila, out _));
        Assert.Equal(["mp_tdm_09", "mp_dom_02", "mp_tdm_17"], RotationSupervisor.PlanForMode(Catalog, aquila, GameMode.SeizeGround));   // none offers it: the mode's pickable maps
        Assert.Null(RotationSupervisor.PlanForMode([Aquila], aquila, GameMode.SeizeGround));
    }
}

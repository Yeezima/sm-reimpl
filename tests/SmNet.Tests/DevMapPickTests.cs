using System.Net;
using SmContent;
using SmNet;
using SmServer;
using SmSim;
using Xunit;

namespace SmNet.Tests;

/// <summary>
/// devtools-map-pick (protocol 86; the owner 2026-11-17): the developer tools' map picker. A pick from loopback on a <c>--dev-tools</c> server that can change its map ends the match at once and
/// leaves the server to its supervisor with the picked map (clients are told NEXT MAP and rejoin, as after a rotation); it is refused without the tools, from a non-loopback address and where the
/// server cannot change map. Synthetic data only.
/// </summary>
public sealed class DevMapPickTests
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);
    static readonly MatchRules Rules = new() { TimeLimit = 0f, ScoreLimit = 1000, CountdownTime = 0f, RestartDelay = 5f };
    static readonly string[] Maps = ["mp_tdm_09", "mp_tdm_17", "mp_tdm_01"];

    sealed class AddressedTransport(IServerTransport inner, IPEndPoint remote) : IServerTransport
    {
        public void Send(int connection, byte[] packet) => inner.Send(connection, packet);
        public bool TryReceive(out int connection, out byte[] packet) => inner.TryReceive(out connection, out packet);
        public void Disconnect(int connection) => inner.Disconnect(connection);
        public void Pin(int connection) => inner.Pin(connection);
        public IPEndPoint? EndPointOf(int connection) => remote;
    }

    static (Harness H, List<string> Log) Make(DevToolsSetup? setup, bool twoSides = true, IPEndPoint? remote = null)
    {
        var options = new ServerOptions { DevTools = setup, Match = Rules };
        var h = new Harness(Link, seed: 5, 1, serverOptions: options, wrapServer: remote is null ? null : t => new AddressedTransport(t, remote));
        var log = new List<string>();
        h.Server.Log += log.Add;
        if (twoSides) h.AddClient(nonce: 12, options: new ClientOptions { RequestedSide = Team.Chaos });
        h.Run(TimeSpan.FromSeconds(3));
        return (h, log);
    }

    static DevToolsSetup Setup(IReadOnlyList<string>? maps = null) => new(IPAddress.Loopback, null, null, maps ?? Maps);

    [Fact]
    public void A_pick_from_loopback_ends_the_match_and_hands_the_chosen_map_to_the_supervisor()
    {
        var (h, log) = Make(Setup());
        var me = h.Clients[0];
        Assert.True(me.DevActive);
        Assert.Equal(MatchState.Playing, h.Server.World.State);
        Assert.Null(h.Server.PickedMap);
        Assert.False(h.Server.RotationDue);

        me.SendDevCommand(DevCommandKind.PickMap, 1, true);
        h.Run(TimeSpan.FromSeconds(0.5));

        Assert.Equal("mp_tdm_17", h.Server.PickedMap);
        Assert.Equal(MatchState.Ended, h.Server.World.State);
        Assert.True(h.Server.RotationDue, "the end clock was hurried to the rotation's last second, so the server is due to leave");
        Assert.True(me.Match.NextMap, "the snapshots tell clients to rejoin, as for a rotation");
        Assert.Equal(DevNote.Applied, me.Dev!.Note);
        Assert.Contains(log, l => l.StartsWith("dev tools: map pick mp_tdm_17:"));
        Assert.Null(h.Server.PickedModeOverride);
    }

    [Fact]
    public void A_match_that_fell_back_to_Annihilation_returns_to_the_servers_mode_where_the_picked_map_offers_it()
    {
        // devtools-god-custommap: this child plays Annihilation (its map file had no capture points); the server was started in Seize Ground, which mp_tdm_09 offers and mp_tdm_17 does not
        var setup = Setup() with { HomeMode = GameMode.SeizeGround, HomeModeMaps = new HashSet<string> { "mp_tdm_09" } };
        var (h, _) = Make(setup);
        h.Clients[0].SendDevCommand(DevCommandKind.PickMap, 1, true);
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Equal(("mp_tdm_17", "annihilation"), (h.Server.PickedMap, h.Server.PickedModeOverride));
        Assert.Equal(DevNote.MapModeFallback, h.Clients[0].Dev!.Note);
        Assert.Equal("Starting mp_tdm_17 in Annihilation: it does not offer Seize Ground.", h.Clients[0].Dev!.Text);

        var (h2, _) = Make(setup);
        h2.Clients[0].SendDevCommand(DevCommandKind.PickMap, 0, true);
        h2.Run(TimeSpan.FromSeconds(0.5));
        Assert.Equal(("mp_tdm_09", (string?)null), (h2.Server.PickedMap, h2.Server.PickedModeOverride));
        Assert.Equal(DevNote.Applied, h2.Clients[0].Dev!.Note);
    }

    [Fact]
    public void A_pick_ends_a_match_that_is_only_waiting_for_players_too()
    {
        var (h, _) = Make(Setup(), twoSides: false);
        Assert.Equal(MatchState.Warmup, h.Server.World.State);
        h.Clients[0].SendDevCommand(DevCommandKind.PickMap, 2, true);
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Equal("mp_tdm_01", h.Server.PickedMap);
        Assert.Equal(MatchState.Ended, h.Server.World.State);
        Assert.True(h.Server.RotationDue);
    }

    [Fact]
    public void A_second_pick_while_one_is_on_its_way_changes_nothing()
    {
        var (h, _) = Make(Setup());
        h.Clients[0].SendDevCommand(DevCommandKind.PickMap, 1, true);
        h.Run(TimeSpan.FromSeconds(0.3));
        h.Clients[0].SendDevCommand(DevCommandKind.PickMap, 2, true);
        h.Run(TimeSpan.FromSeconds(0.3));
        Assert.Equal("mp_tdm_17", h.Server.PickedMap);
        Assert.Equal((DevNote.Applied, "A map or mode change is already on its way."), (h.Clients[0].Dev!.Note, h.Clients[0].Dev!.Text));   // devtools-mode-pick review: said in words, not "Done."
    }

    [Fact]
    public void A_restart_after_a_pick_cancels_it()
    {
        var (h, _) = Make(Setup());
        h.Clients[0].SendDevCommand(DevCommandKind.PickMap, 1, true);
        h.Run(TimeSpan.FromSeconds(0.3));
        Assert.Equal("mp_tdm_17", h.Server.PickedMap);
        h.Clients[0].SendDevCommand(DevCommandKind.RestartMatch, 0, true);
        h.Run(TimeSpan.FromSeconds(0.3));
        Assert.Null(h.Server.PickedMap);
        Assert.False(h.Server.RotationDue);
        h.Server.World.DevEndMatch();   // a later normal end does not switch maps
        Assert.Null(h.Server.PickedMap);
    }

    [Fact]
    public void A_pick_never_comes_from_a_bot_and_does_not_use_up_a_rotation_turn()
    {
        var (h, _) = Make(Setup());
        var bot = h.AddClient(nonce: 77, options: new ClientOptions { Bot = true });
        h.Run(TimeSpan.FromSeconds(1));
        bot.SendDevCommand(DevCommandKind.PickMap, 1, true);
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Null(h.Server.PickedMap);
    }

    static ServerArguments Cli(params string[] args)
    {
        Assert.True(ServerCommandLine.TryParse(args, out var cli, out var error), error);
        return cli;
    }

    [Fact]
    public void Which_starts_run_under_the_dev_supervisor()
    {
        // devtools-god-custommap: a --custom-map dev server is supervised too, with added content and outside the faithful profile
        Assert.True(ServerCommandLine.DevSupervises(Cli("--bind", "127.0.0.1", "--dev-tools"), extrasCompiled: false));
        Assert.True(ServerCommandLine.DevSupervises(Cli("--bind", "127.0.0.1", "--dev-tools", "--custom-map", "x.smmap", "--content", "extended"), extrasCompiled: true));
        Assert.False(ServerCommandLine.DevSupervises(Cli("--bind", "127.0.0.1", "--dev-tools", "--custom-map", "x.smmap", "--content", "extended"), extrasCompiled: false));
        Assert.False(ServerCommandLine.DevSupervises(Cli("--bind", "127.0.0.1", "--dev-tools", "--custom-map", "x.smmap", "--content", "faithful"), extrasCompiled: true));
        Assert.True(ServerCommandLine.DevSupervises(Cli("--bind", "127.0.0.1", "--dev-tools", "--content", "faithful"), extrasCompiled: true));   // a Classic faithful dev server, as before
        Assert.False(ServerCommandLine.DevSupervises(Cli("--bind", "127.0.0.1", "--dev-tools", "--content", "musou"), extrasCompiled: true));
        Assert.False(ServerCommandLine.DevSupervises(Cli("--bind", "127.0.0.1", "--dev-tools", "--map", "mp_tdm_09", "--rotation-child"), extrasCompiled: true));
        Assert.False(ServerCommandLine.DevSupervises(Cli("--bind", "127.0.0.1", "--dev-tools", "--dev-supervised"), extrasCompiled: true));
        Assert.False(ServerCommandLine.DevSupervises(Cli("--bind", "192.168.1.20", "--dev-tools", "--custom-map", "x.smmap", "--content", "extended"), extrasCompiled: true));
        Assert.False(ServerCommandLine.DevSupervises(Cli("--bind", "127.0.0.1"), extrasCompiled: true));   // no --dev-tools
    }

    [Fact]
    public void A_child_that_fails_right_after_a_pick_falls_back_once_to_the_map_before_it()
    {
        var plan = new RotationSupervisor.DevPlan();
        Assert.True(plan.Next(ServerCommandLine.RotationExit, new MatchPick("mp_tdm_17", null), started: true));
        Assert.Equal(("mp_tdm_17", (string?)null), (plan.Map, plan.Mode));
        Assert.True(plan.Next(ServerCommandLine.RotationExit, new MatchPick("c:\\maps\\open.smmap", "annihilation"), started: true));
        Assert.True(plan.Next(1, null, started: false));   // the map file could not start: back to the map before it, in its mode
        Assert.Equal(("mp_tdm_17", (string?)null), (plan.Map, plan.Mode));
        Assert.False(plan.Next(1, null, started: false));   // the fallback failing too ends the server
        var first = new RotationSupervisor.DevPlan();
        Assert.False(first.Next(4, null, started: false));   // a failure with no pick before it ends the server, as before
        var quit = new RotationSupervisor.DevPlan();
        Assert.True(quit.Next(ServerCommandLine.RotationExit, new MatchPick("mp_tdm_17", null), started: true));
        Assert.False(quit.Next(0, null, started: true));   // a clean exit after a pick is not a failure
        var back = new RotationSupervisor.DevPlan();
        Assert.True(back.Next(ServerCommandLine.RotationExit, new MatchPick("mp_tdm_17", null), started: true));
        Assert.True(back.Next(2, null, started: false));
        Assert.Null(back.Map);   // the server's own first map again
    }

    [Fact]
    public void A_picked_maps_match_that_was_up_and_then_fails_ends_the_server_without_a_fallback()
    {
        // review: a play test's Stop (taskkill /T) kills the child before the supervisor; that exit code 1 after the match was up is no "picked map could not start"
        var plan = new RotationSupervisor.DevPlan();
        Assert.True(plan.Next(ServerCommandLine.RotationExit, new MatchPick("c:\\maps\\open.smmap", "annihilation"), started: true));
        Assert.False(plan.Next(1, null, started: true));
        Assert.Equal(("c:\\maps\\open.smmap", (string?)"annihilation"), (plan.Map, plan.Mode));   // nothing else was planned
        // and the early failure still falls back
        var early = new RotationSupervisor.DevPlan();
        Assert.True(early.Next(ServerCommandLine.RotationExit, new MatchPick("c:\\maps\\open.smmap", "annihilation"), started: true));
        Assert.True(early.Next(1, null, started: false));
        Assert.Null(early.Map);
    }

    [Fact]
    public void The_supervisors_log_names_a_picked_map_file_by_its_file_name_only()
    {
        string file = Path.Combine(Path.GetTempPath(), "private", "open.smmap");   // rooted on any platform
        Assert.Equal("open.smmap", RotationSupervisor.MapLabel(file));
        Assert.Equal("mp_tdm_17", RotationSupervisor.MapLabel("mp_tdm_17"));
        Assert.Null(RotationSupervisor.MapLabel(null));
    }

    [Fact]
    public void A_child_tells_its_supervisor_it_listens_only_when_the_supervisor_named_a_file()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"sm-started-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "started.txt");
            RotationSupervisor.WriteStarted(file);   // no process-wide variable involved
            Assert.True(File.Exists(file));
            File.Delete(file);
            RotationSupervisor.WriteStarted(null);
            RotationSupervisor.WriteStarted("");
            Assert.Empty(Directory.GetFiles(dir));   // nothing named, nothing written
        }
        finally { Directory.Delete(dir, true); }
    }

    static string MarkerName(int owner) => $"sm-started-{owner}-{Guid.NewGuid():N}.txt";

    [Fact]
    public void The_sweep_removes_markers_of_dead_supervisors_and_never_a_live_ones()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"sm-sweep-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string dead = Path.Combine(dir, MarkerName(40001)), live = Path.Combine(dir, MarkerName(40002));
            string other = Path.Combine(dir, "sm-started-notes.txt"), pick = Path.Combine(dir, $"sm-pick-40001-{Guid.NewGuid():N}.txt"), livePick = Path.Combine(dir, $"sm-pick-40002-{Guid.NewGuid():N}.txt"), odd = Path.Combine(dir, "sm-started-40001-x.txt");
            foreach (var f in new[] { dead, live, other, pick, livePick, odd }) File.WriteAllText(f, "listening");
            int removed = RotationSupervisor.SweepStaleStartedFiles(dir, id => id == 40002);
            Assert.Equal(2, removed);
            Assert.False(File.Exists(dead));
            Assert.True(File.Exists(live));    // a live supervisor's marker is never touched
            Assert.True(File.Exists(other));   // not of the marker shape: left alone
            Assert.True(File.Exists(odd));
            Assert.False(File.Exists(pick));   // a dead supervisor's pick file goes too
            Assert.True(File.Exists(livePick));
            Assert.Equal(0, RotationSupervisor.SweepStaleStartedFiles(Path.Combine(dir, "missing"), _ => false));   // no folder: nothing, no throw
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_marker_of_a_process_this_user_cannot_open_is_kept_and_the_sweep_never_throws()
    {
        if (!OperatingSystem.IsWindows()) return;
        string dir = Path.Combine(Path.GetTempPath(), $"sm-sweep-denied-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string system = Path.Combine(dir, MarkerName(4));   // the System process: HasExited is access denied for a normal user
            File.WriteAllText(system, "listening");
            Assert.Equal(0, RotationSupervisor.SweepStaleStartedFiles(dir));
            Assert.True(File.Exists(system));
            Assert.False(RotationSupervisor.SupervisorGone("4"));   // not known to be gone either
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_sweep_with_the_real_process_check_keeps_this_processs_marker()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"sm-sweep-real-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string mine = Path.Combine(dir, MarkerName(Environment.ProcessId));
            File.WriteAllText(mine, "listening");
            RotationSupervisor.SweepStaleStartedFiles(dir);
            Assert.True(File.Exists(mine));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Only_the_dev_supervisor_names_a_started_marker_for_its_child()
    {
        var plain = new System.Diagnostics.ProcessStartInfo("x");
        plain.Environment[RotationSupervisor.StartedFileVariable] = "inherited.txt";   // an inherited one is dropped too
        RotationSupervisor.ApplyChildEnvironment(plain, "pick.txt", "started.txt", null, watchStarted: false);
        Assert.False(plain.Environment.ContainsKey(RotationSupervisor.StartedFileVariable));
        Assert.Equal("pick.txt", plain.Environment[RotationSupervisor.PickFileVariable]);
        var dev = new System.Diagnostics.ProcessStartInfo("x");
        RotationSupervisor.ApplyChildEnvironment(dev, "pick.txt", "started.txt", "seize", watchStarted: true);
        Assert.Equal("started.txt", dev.Environment[RotationSupervisor.StartedFileVariable]);
        Assert.Equal("seize", dev.Environment[RotationSupervisor.HomeModeVariable]);
        Assert.Equal(Environment.ProcessId.ToString(), dev.Environment[RotationSupervisor.SupervisorPidVariable]);
    }

    [Fact]
    public void A_child_whose_supervisor_is_gone_is_told_so_before_it_loads_a_map()
    {
        Assert.False(RotationSupervisor.SupervisorGone((string?)null));                                   // no supervisor to lose
        Assert.False(RotationSupervisor.SupervisorGone("not a number"));
        Assert.False(RotationSupervisor.SupervisorGone(Environment.ProcessId.ToString()));               // a live one
        if (!OperatingSystem.IsWindows()) return;
        using var gone = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c exit 0") { UseShellExecute = false, CreateNoWindow = true })!;
        gone.WaitForExit();
        Assert.True(RotationSupervisor.SupervisorGone(gone.Id.ToString()));                               // one that ended
    }

    [Fact]
    public void Without_the_tools_a_pick_does_nothing()
    {
        var (h, log) = Make(null);
        h.Clients[0].SendDevCommand(DevCommandKind.PickMap, 1, true);
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Null(h.Server.PickedMap);
        Assert.Equal(MatchState.Playing, h.Server.World.State);
        Assert.False(h.Server.RotationDue);
        Assert.Contains(log, l => l.StartsWith("dev tools request ignored"));
    }

    [Fact]
    public void A_pick_from_a_non_loopback_address_is_ignored()
    {
        var (h, log) = Make(Setup(), twoSides: false, remote: new IPEndPoint(IPAddress.Parse("203.0.113.9"), 40000));   // (one address: one player)
        Assert.Equal(MatchState.Warmup, h.Server.World.State);
        h.Clients[0].SendDevCommand(DevCommandKind.PickMap, 1, true);
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Null(h.Server.PickedMap);
        Assert.Equal(MatchState.Warmup, h.Server.World.State);   // a granted pick would have ended it
        Assert.Contains(log, l => l.Contains("not a loopback address"));
    }

    [Fact]
    public void A_server_that_cannot_change_map_or_a_bad_index_is_refused_and_the_match_goes_on()
    {
        var noMaps = Make(new DevToolsSetup(IPAddress.Loopback, null));
        noMaps.H.Clients[0].SendDevCommand(DevCommandKind.PickMap, 0, true);
        noMaps.H.Run(TimeSpan.FromSeconds(0.5));
        Assert.Null(noMaps.H.Server.PickedMap);
        Assert.Equal(MatchState.Playing, noMaps.H.Server.World.State);
        Assert.Equal(DevNote.NoMapChange, noMaps.H.Clients[0].Dev!.Note);

        var (h, _) = Make(Setup());
        h.Clients[0].SendDevCommand(DevCommandKind.PickMap, 9, true);
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Null(h.Server.PickedMap);
        Assert.Equal(MatchState.Playing, h.Server.World.State);
        Assert.Equal(DevNote.BadValue, h.Clients[0].Dev!.Note);
    }

    [Fact]
    public void The_picker_lists_the_maps_of_the_rotation_default_first_then_by_display_name()
    {
        var catalog = new List<MapEntry>
        {
            new("mp_tdm_17", "Shattered Bridge", ["teamdeathmatch", "domination"], true),
            new("mp_tdm_09", "Manufactorum", ["teamdeathmatch", "domination"], true),
            new("mp_tdm_01", "Aquila", ["teamdeathmatch"], true),
            new("mp_tdm_20", "Unplayable", ["teamdeathmatch", "domination"], false),
            new("mp_dom_02", "Seize Only", ["domination"], true),
        };
        Assert.Equal(["mp_tdm_09", "mp_tdm_01", "mp_tdm_17"], DevMapPicks.For(catalog, GameMode.Annihilation).Select(m => m.Name));
        Assert.Equal(["mp_tdm_09", "mp_dom_02", "mp_tdm_17"], DevMapPicks.For(catalog, GameMode.SeizeGround).Select(m => m.Name));
        // the same set `--maps all` plays
        Assert.True(ServerCommandLine.TryParse(["--maps", "all"], out var cli, out _));
        Assert.True(RotationSupervisor.TryPlan(catalog, cli, out var plan, out _));
        Assert.Equal(plan.OrderBy(n => n), DevMapPicks.For(catalog, GameMode.Annihilation).Select(m => m.Name).OrderBy(n => n));
    }

    [Fact]
    public void The_supervisor_restarts_on_the_picked_map_and_reads_it_from_the_childs_file()
    {
        var args = new[] { "--bind", "127.0.0.1", "--port", "27401", "--dev-tools", "--map", "mp_tdm_01" };
        Assert.Equal(["--bind", "127.0.0.1", "--port", "27401", "--dev-tools", "--map", "mp_tdm_01", "--dev-supervised"], RotationSupervisor.DevChildArguments(args, null));
        Assert.Equal(["--bind", "127.0.0.1", "--port", "27401", "--dev-tools", "--map", "mp_tdm_17", "--dev-supervised"], RotationSupervisor.DevChildArguments(args, "mp_tdm_17"));
        Assert.True(ServerCommandLine.TryParse(RotationSupervisor.DevChildArguments(args, "mp_tdm_17"), out var child, out var error), error);
        Assert.True(child.DevSupervised);
        Assert.Equal("mp_tdm_17", child.Map);

        string file = Path.Combine(Path.GetTempPath(), $"sm-pick-test-{Guid.NewGuid():N}.txt");
        try
        {
            Assert.Null(RotationSupervisor.TakePick(file));
            File.WriteAllText(file, "map=mp_tdm_17\n");
            Assert.Equal("mp_tdm_17", RotationSupervisor.TakePick(file)?.Map);
            Assert.False(File.Exists(file));
            File.WriteAllText(file, "map=../../evil");
            Assert.Null(RotationSupervisor.TakePick(file));
        }
        finally { File.Delete(file); }
    }
}

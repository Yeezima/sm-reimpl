using System.Net;
using System.Numerics;
using SmContent;
using SmNet;
using SmServer;
using SmSim;
using Xunit;

namespace SmNet.Tests;

/// <summary>
/// devtools-bot-controls (protocol 97; the owner 2026-12-07): the F6 panel's bot controls. ADD n and REMOVE n per side, at most three bots starting at once and the rest queued, KICK ALL / KICK ALL of a
/// side / KICK one bot (any origin; the tools' own stopped by their handle, every other bot client told it was kicked), REMOVE order (queued, the tools' own newest first, then the rest), the bot counts a
/// pick carries to the next match, and a human never listed, counted or kicked as a bot. Fake launcher and synthetic bot peers only; no game data.
/// </summary>
public sealed class DevBotControlsTests
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);
    static MatchRules Teams => new() { HonorSideRequests = true, TimeLimit = 0f };

    sealed class FakeBot(int id) : IDevBotProcess
    {
        public int Id { get; } = id;
        public bool Stopped;
        public bool Running => !Stopped;
        public void Stop() => Stopped = true;
    }

    sealed class FakeLauncher : IDevBotLauncher
    {
        public readonly List<BotSlot> Started = new();
        public readonly List<uint> Tokens = new();
        public readonly List<FakeBot> Bots = new();
        public bool Fail;
        public IDevBotProcess? Start(BotSlot slot, uint token, out string error)
        {
            error = Fail ? "no executable" : "";
            if (Fail) return null;
            Started.Add(slot); Tokens.Add(token);
            var bot = new FakeBot(1000 + Bots.Count);
            Bots.Add(bot);
            return bot;
        }
    }

    static (Harness H, List<string> Log, FakeLauncher Launcher) Make(MatchRules? match = null, DevBotRestore? restore = null, int maxPlayers = Protocol.MaxMatchPlayers, SimConfig? config = null, bool teams = true)
    {
        var launcher = new FakeLauncher();
        var options = new ServerOptions { DevTools = new DevToolsSetup(IPAddress.Loopback, launcher, RestoreBots: restore), Match = teams ? match ?? Teams : null, MaxPlayers = maxPlayers };
        var h = new Harness(Link, seed: 5, 0, config, serverOptions: options);
        var log = new List<string>();
        h.Server.Log += log.Add;
        h.AddClient(nonce: 12, options: new ClientOptions { RequestedSide = Team.SpaceMarines });   // the human with the panel
        h.Run(TimeSpan.FromSeconds(2.5));
        return (h, log, launcher);
    }

    static void Settle(Harness h, double seconds = 0.5) => h.Run(TimeSpan.FromSeconds(seconds));

    static GameClient Human(Harness h) => h.Clients[0];

    /// <summary>The process the tools started as token <paramref name="i"/> joins as a bot (its Hello nonce is its token).</summary>
    static GameClient Join(Harness h, FakeLauncher launcher, int i, Team side) => h.AddClient(nonce: launcher.Tokens[i], options: new ClientOptions { Bot = true, RequestedSide = side });

    /// <summary>A bot from elsewhere (bots.cmd, the Host panel, another PC's --bot).</summary>
    static GameClient Foreign(Harness h, uint nonce, Team side) => h.AddClient(nonce: nonce, options: new ClientOptions { Bot = true, RequestedSide = side });

    static void Send(Harness h, DevCommandKind kind, byte argument, int extra = 0, double seconds = 0.5)
    {
        Human(h).SendDevCommand(kind, argument, true, extra);
        Settle(h, seconds);
    }

    // ---- the wire ----

    [Fact]
    public void The_new_commands_the_bot_list_and_the_kick_round_trip_and_nonsense_is_refused()
    {
        Assert.Equal(101, Protocol.Version);
        foreach (var kind in new[] { DevCommandKind.KickBots, DevCommandKind.KickBot })
        {
            var c = Assert.IsType<DevCommand>(Protocol.Read(Protocol.Write(new DevCommand(5u, kind, 2, true, 300))));
            Assert.Equal((kind, (byte)2, 300), (c.Kind, c.Argument, c.Extra));
        }
        var bad = Protocol.Write(new DevCommand(5u, DevCommandKind.KickBot, 0, true, 1)); bad[5] = (byte)DevCommandKind.TuneSync + 1;   // protocol 101 added 21 (tuning-panel)
        Assert.Null(Protocol.Read(bad));
        var state = new DevState(DevToolsFlags.None, 1, 2, 3, 4, DevNote.BotStarting, 7, QueuedLoyalists: 2, QueuedChaos: 5,
            Bots: [new DevBotEntry(3, Team.SpaceMarines, true), new DevBotEntry(700, Team.Chaos, false)]);
        var back = Assert.IsType<DevState>(Protocol.Read(Protocol.Write(state)));
        Assert.Equal(state, back);
        Assert.Equal((2, 5, 2), (back.QueuedLoyalists, back.QueuedChaos, back.BotList.Count));
        Assert.Equal(Protocol.DevStateBytes + 2 * Protocol.DevBotEntryBytes, Protocol.Write(state).Length);
        var wrongTeam = Protocol.Write(state); wrongTeam[^2] = 0;   // the second bot's side byte: no side
        Assert.Null(Protocol.Read(wrongTeam));
        var tooMany = Protocol.Write(new DevState(DevToolsFlags.None, 0, 0, 0, 0, DevNote.None, 0)); tooMany[^1] = Protocol.MaxPlayers + 1;
        Assert.Null(Protocol.Read(tooMany));
        Assert.Equal((1, 1, 5, 8), (DevBots.Count(0), DevBots.Count(1), DevBots.Count(5), DevBots.Count(99)));
        var kick = Assert.IsType<Reject>(Protocol.Read(Protocol.Write(new Reject(RejectReason.Kicked, "kicked by the developer tools", 9u))));
        Assert.Equal(RejectReason.Kicked, kick.Reason);
        Assert.Contains("developer tools", ConnectFailure.RejectText(RejectReason.Kicked, null));
    }

    // ---- A1, A2: ADD n, the queue ----

    [Fact]
    public void Add_n_starts_three_at_once_queues_the_rest_and_starts_one_as_each_joins()
    {
        var (h, log, launcher) = Make();
        Send(h, DevCommandKind.AddBot, DevSides.Chaos, 5);
        Assert.Equal(3, launcher.Started.Count);
        Assert.All(launcher.Started, s => Assert.Equal(HostBots.Chaos, s.Side));
        Assert.Equal(2, h.Server.QueuedToolBots);
        var dev = Human(h).Dev!;
        Assert.Equal((DevNote.BotStarting, 2, 3), (dev.Note, dev.QueuedChaos, dev.ToolBotsChaos));
        Assert.Contains("Adding 5 Chaos bots; 2 queued", dev.Text);
        Join(h, launcher, 0, Team.Chaos);
        Settle(h, 1.5);
        Assert.Equal(4, launcher.Started.Count);   // the joined one freed a starting slot
        Assert.Equal(1, Human(h).Dev!.QueuedChaos);
        Join(h, launcher, 1, Team.Chaos);
        Settle(h, 1.5);
        Assert.Equal(5, launcher.Started.Count);
        Assert.Equal(0, h.Server.QueuedToolBots);
        Assert.Contains(log, l => l.StartsWith("dev tools: add 5 bot(s) (chaos): 5 queued"));
    }

    [Fact]
    public void Add_n_stops_at_the_side_and_the_match_cap_and_says_how_many_and_why()
    {
        var (h, _, launcher) = Make(Teams with { MaxPerSide = 4 });
        Send(h, DevCommandKind.AddBot, DevSides.Loyalists, 8);   // the human is a Loyalist: 3 more fit
        Assert.Equal(3, launcher.Started.Count);
        Assert.Equal("Adding 3 of 8 Loyalist bots (the Loyalist side holds 4); they join in a few seconds.", Human(h).Dev!.Text);
        Send(h, DevCommandKind.AddBot, DevSides.Loyalists, 1);
        Assert.Equal((DevNote.SideFull, 3), (Human(h).Dev!.Note, launcher.Started.Count));

        var (m, _, small) = Make(maxPlayers: 3);
        Send(m, DevCommandKind.AddBot, DevSides.Chaos, 6);
        Assert.Equal(2, small.Started.Count);
        Assert.Contains("the match holds 3 players", Human(m).Dev!.Text);
    }

    [Fact]
    public void A_failed_launch_drops_the_queue_and_says_so()
    {
        var (h, log, launcher) = Make();
        launcher.Fail = true;
        Send(h, DevCommandKind.AddBot, DevSides.Chaos, 4);
        Assert.Equal(DevNote.LaunchFailed, Human(h).Dev!.Note);
        Assert.Equal(0, h.Server.QueuedToolBots);
        Assert.Contains(log, l => l.Contains("failed: no executable; 3 queued start(s) dropped"));
    }

    // ---- A4: REMOVE n ----

    [Fact]
    public void Remove_n_takes_queued_starts_first_then_the_tools_bots_newest_first_then_any_other_bot()
    {
        var (h, _, launcher) = Make();
        var foreign = Foreign(h, 77, Team.Chaos);
        Settle(h, 1.5);
        Send(h, DevCommandKind.AddBot, DevSides.Chaos, 5);   // 3 starting, 2 queued
        var b0 = Join(h, launcher, 0, Team.Chaos);
        var b1 = Join(h, launcher, 1, Team.Chaos);
        var b2 = Join(h, launcher, 2, Team.Chaos);
        Settle(h, 1.5);   // two more start from the queue
        Assert.Equal(5, launcher.Started.Count);
        Assert.Equal(0, h.Server.QueuedToolBots);
        Send(h, DevCommandKind.AddBot, DevSides.Chaos, 3);   // the side holds 8 (1 foreign + 3 joined + 2 starting): 2 fit, 1 starts (3 starting then), 1 queued
        Assert.Equal(6, launcher.Started.Count);
        Assert.Equal(1, h.Server.QueuedToolBots);
        Assert.Contains("Adding 2 of 3 Chaos bots (the Chaos side holds 8); 1 queued", Human(h).Dev!.Text);

        Send(h, DevCommandKind.RemoveBot, DevSides.Chaos, 3);   // the queued start, then the newest tool bots (5 and 4, still starting)
        Assert.Equal(0, h.Server.QueuedToolBots);
        Assert.True(launcher.Bots[5].Stopped);
        Assert.True(launcher.Bots[4].Stopped);
        Assert.False(launcher.Bots[3].Stopped);
        Assert.Contains("Removed 3 Chaos bots (1 queued, 2 added here)", Human(h).Dev!.Text);

        Send(h, DevCommandKind.RemoveBot, DevSides.Chaos, 8);   // every tool bot left (3, 2, 1, 0), then the foreign one; then none left
        Assert.All(launcher.Bots, b => Assert.True(b.Stopped));
        Assert.DoesNotContain(foreign.PlayerId, h.Server.Players);
        Assert.Equal(ClientStatus.Rejected, foreign.Status);
        Assert.Equal(RejectReason.Kicked, foreign.RejectedBecause);
        Assert.Contains("Removed 5 of 8 Chaos bots (4 added here, 1 from elsewhere): no more on that side.", Human(h).Dev!.Text);
        Assert.Contains(Human(h).PlayerId, h.Server.Players);   // the human stays
        Send(h, DevCommandKind.RemoveBot, DevSides.Chaos, 1);
        Assert.Equal(DevNote.NoBotToRemove, Human(h).Dev!.Note);
        GC.KeepAlive((b0, b1, b2));
    }

    // ---- A3: KICK ----

    [Fact]
    public void Kick_all_of_a_side_covers_every_origin_drops_its_queue_and_leaves_the_other_side_and_the_human()
    {
        var (h, log, launcher) = Make();
        var foreignChaos = Foreign(h, 77, Team.Chaos);
        var foreignLoyal = Foreign(h, 78, Team.SpaceMarines);
        Settle(h, 1.5);
        Send(h, DevCommandKind.AddBot, DevSides.Chaos, 4);   // 3 starting, 1 queued
        Join(h, launcher, 0, Team.Chaos);
        Settle(h, 1.5);
        Assert.Equal(4, launcher.Started.Count);

        Send(h, DevCommandKind.KickBots, DevSides.Chaos);
        Assert.All(launcher.Bots, b => Assert.True(b.Stopped));   // joined and still starting alike, by their handles
        Assert.Equal(0, h.Server.QueuedToolBots);
        Assert.Equal((ClientStatus.Rejected, RejectReason.Kicked), (foreignChaos.Status, foreignChaos.RejectedBecause));
        Assert.Contains(foreignLoyal.PlayerId, h.Server.Players);
        Assert.Contains(Human(h).PlayerId, h.Server.Players);
        Assert.Equal(ClientStatus.Connected, Human(h).Status);
        Assert.Contains(log, l => l.StartsWith("dev tools: kick all chaos bots: 5 kicked"));
        Settle(h, 7);   // a kicked bot does not come back by itself
        Assert.DoesNotContain(h.Server.World.Players.Values, p => p.Team == Team.Chaos);
        Assert.Equal(ClientStatus.Rejected, foreignChaos.Status);
    }

    [Fact]
    public void Kick_all_bots_takes_both_sides_and_a_single_kick_takes_one_bot_but_never_a_human()
    {
        var (h, _, launcher) = Make();
        var a = Foreign(h, 77, Team.Chaos);
        var b = Foreign(h, 78, Team.SpaceMarines);
        var c = Foreign(h, 79, Team.Chaos);
        var spectator = h.AddClient(nonce: 80, options: new ClientOptions { Bot = true, Observer = true });
        Settle(h, 2);
        var listed = Human(h).Dev!.BotList;
        Assert.Equal(new[] { a.PlayerId, b.PlayerId, c.PlayerId }.Order(), listed.Select(x => x.PlayerId).Order());   // never the human or the spectator
        Assert.DoesNotContain(listed, x => x.PlayerId == Human(h).PlayerId);

        Send(h, DevCommandKind.KickBot, 0, Human(h).PlayerId);   // a human: refused
        Assert.Equal(DevNote.BadValue, Human(h).Dev!.Note);
        Assert.Equal(ClientStatus.Connected, Human(h).Status);
        Send(h, DevCommandKind.KickBot, 0, 999);   // nobody
        Assert.Equal(DevNote.BadValue, Human(h).Dev!.Note);

        Send(h, DevCommandKind.KickBot, 0, c.PlayerId);
        Assert.Equal(RejectReason.Kicked, c.RejectedBecause);
        Assert.Contains(a.PlayerId, h.Server.Players);
        Settle(h, 1);
        Assert.Equal(2, Human(h).Dev!.BotList.Count);

        Send(h, DevCommandKind.AddBot, DevSides.Chaos, 2);
        Join(h, launcher, 0, Team.Chaos);
        Settle(h, 1.5);
        Send(h, DevCommandKind.KickBots, DevSides.Both);
        Assert.All(launcher.Bots, x => Assert.True(x.Stopped));
        Assert.Equal((RejectReason.Kicked, RejectReason.Kicked), (a.RejectedBecause, b.RejectedBecause));
        Assert.Equal(ClientStatus.Connected, Human(h).Status);
        Settle(h, 1);
        Assert.Empty(Human(h).Dev!.BotList);
        GC.KeepAlive(spectator);
    }

    [Fact]
    public void A_kicked_tool_bot_is_stopped_by_its_handle_and_its_list_entry_says_it_was_added_here()
    {
        var (h, _, launcher) = Make();
        Send(h, DevCommandKind.AddBot, DevSides.Loyalists, 1);
        var bot = Join(h, launcher, 0, Team.SpaceMarines);
        Settle(h, 1.5);
        var entry = Assert.Single(Human(h).Dev!.BotList);
        Assert.Equal((bot.PlayerId, Team.SpaceMarines, true), (entry.PlayerId, entry.Team, entry.Added));
        Send(h, DevCommandKind.KickBot, 0, bot.PlayerId);
        Assert.True(launcher.Bots[0].Stopped);
        Assert.DoesNotContain(bot.PlayerId, h.Server.Players);
        Assert.Equal(0, h.Server.ToolBotCount);
    }

    // ---- A5: the counts a pick carries ----

    [Fact]
    public void The_restore_text_the_pick_file_and_the_child_arguments_carry_the_bot_counts()
    {
        var r = new DevBotRestore(4, 3, 2, 3);
        Assert.Equal("4,3,2,3", r.Text);
        Assert.True(DevBotRestore.TryParse("4,3,2,3", out var back));
        Assert.Equal(r, back);
        foreach (var bad in new[] { "", "1,2,3", "1,2,2,0", "17,0,0,0", "-1,0,0,0", "a,b,c,d", "1,1,1,1,1" }) Assert.False(DevBotRestore.TryParse(bad, out _), bad);
        var pick = new MatchPick("mp_tdm_09", Home: "seize", Bots: r);
        Assert.Contains("bots=4,3,2,3", RotationSupervisor.PickText(pick));
        Assert.Equal(pick, RotationSupervisor.ParsePick(RotationSupervisor.PickText(pick).Split('\n')));
        Assert.Null(RotationSupervisor.ParsePick(["map=mp_tdm_09", "bots=9,9,10,0"]));   // a broken count refuses the whole pick
        var args = RotationSupervisor.WithDevBots(["--dev-tools", "--dev-restore-bots", "1,1,1,1"], r);
        Assert.Equal(["--dev-tools", "--dev-restore-bots", "4,3,2,3"], args);
        Assert.Equal(["--dev-tools"], RotationSupervisor.WithDevBots(["--dev-tools", "--dev-restore-bots", "1,1,1,1"], null));
        Assert.True(ServerCommandLine.TryParse(["--dev-tools", "--bind", "127.0.0.1", "--dev-restore-bots", "4,3,2,3"], out var cli, out string error), error);
        Assert.Equal(r, cli.DevRestoreBots);
        Assert.False(ServerCommandLine.TryParse(["--dev-restore-bots", "4,3,5,3"], out _, out _));

        var plan = new RotationSupervisor.DevPlan();
        Assert.True(plan.Next(ServerCommandLine.RotationExit, pick, started: true));
        Assert.Equal(r, plan.Bots);
        Assert.True(plan.Next(2, null, started: false));   // the picked map could not start: the fallback child brings the same bots
        Assert.Equal(r, plan.Bots);
        Assert.True(plan.Next(ServerCommandLine.RotationExit, null, started: true));   // a change of map without a pick that handed over no bots: none
        Assert.Null(plan.Bots);
        var carried = new DevBotRestore(3, 0, 1, 0);
        Assert.True(plan.Next(ServerCommandLine.RotationExit, null, started: true, carried));   // round 2: the rotation's next map / SKIP without a pick hands its bots over too
        Assert.Equal(carried, plan.Bots);
    }

    // ---- round 2: every change of map, not only picks ----

    [Fact]
    public void A_bots_only_pick_file_hands_the_counts_over_without_a_pick()
    {
        var r = new DevBotRestore(4, 3, 2, 3);
        Assert.Equal("bots=4,3,2,3", RotationSupervisor.BotsText(r));
        Assert.Equal(((MatchPick?)null, (DevBotRestore?)r), RotationSupervisor.ParseHandover([RotationSupervisor.BotsText(r)]));
        Assert.Equal(((MatchPick?)null, (DevBotRestore?)null), RotationSupervisor.ParseHandover(["bots=9,9,10,0"]));   // broken: nothing
        Assert.Equal(((MatchPick?)null, (DevBotRestore?)null), RotationSupervisor.ParseHandover(["bots=0,0,0,0"]));   // empty: nothing
        Assert.Equal(((MatchPick?)null, (DevBotRestore?)null), RotationSupervisor.ParseHandover(["bots=1,1,1,1", "bots=1,1,1,1"]));   // no map and two lines: not a pick
        var pick = new MatchPick("mp_tdm_09", Bots: r);
        Assert.Equal(((MatchPick?)pick, (DevBotRestore?)r), RotationSupervisor.ParseHandover(RotationSupervisor.PickText(pick).Split('\n')));
        string file = Path.Combine(Path.GetTempPath(), $"sm-test-handover-{Guid.NewGuid():N}.txt");
        File.WriteAllText(file, RotationSupervisor.BotsText(r));
        Assert.Equal(((MatchPick?)null, (DevBotRestore?)r), RotationSupervisor.TakeHandover(file));
        Assert.False(File.Exists(file));   // taken
        Assert.Null(RotationSupervisor.TakePick(file));
    }

    [Fact]
    public void A_rotation_childs_skip_without_a_pick_hands_its_bots_to_the_next_match_and_starts_no_more()
    {
        var (h, log, launcher) = Make(match: Teams with { RotatesAfterMatch = true });
        var foreign = Foreign(h, 77, Team.Chaos);
        Send(h, DevCommandKind.AddBot, DevSides.Loyalists, 4);   // 3 starting + 1 queued
        Join(h, launcher, 0, Team.SpaceMarines);
        Settle(h, 1.5);   // the queued one started
        Assert.Equal(4, launcher.Started.Count);
        Assert.Equal(new DevBotRestore(4, 1, 4, 0), h.Server.DevBotsForNextMatch());   // before the change is due: the counts now
        Send(h, DevCommandKind.SkipMatch, 0, seconds: 0.2);
        Assert.True(h.Server.RotationDue);
        Assert.Null(h.Server.PickedMap);   // no pick: the rotation's own next map
        Assert.Equal(new DevBotRestore(4, 1, 4, 0), h.Server.DevBotsForNextMatch());   // the counts last seen before the change was due
        Send(h, DevCommandKind.AddBot, DevSides.Chaos, 2, seconds: 0.2);   // the match is changing map: nothing is started
        Assert.Equal(4, launcher.Started.Count);
        var plan = new RotationSupervisor.DevPlan();
        Assert.True(plan.Next(ServerCommandLine.RotationExit, null, started: true, h.Server.DevBotsForNextMatch()));
        Assert.Equal(new DevBotRestore(4, 1, 4, 0), plan.Bots);
        Assert.Equal(["--dev-restore-bots", "4,1,4,0"], RotationSupervisor.WithDevBots([], plan.Bots));
        GC.KeepAlive(foreign);
    }

    [Fact]
    public void A_skip_right_after_a_bot_control_carries_the_counts_as_they_are_then_and_a_kick_while_due_lowers_them()
    {
        // Review polish (lead 49): the snapshot used to refresh only every tenth tick, so KICK ALL and SKIP within a third of a second brought the kicked bots back.
        var (h, log, launcher) = Make(match: Teams with { RotatesAfterMatch = true });
        var chaos = Foreign(h, 78, Team.Chaos);   // keeps the match playing after the kick
        Send(h, DevCommandKind.AddBot, DevSides.Loyalists, 2);
        Join(h, launcher, 0, Team.SpaceMarines);
        Join(h, launcher, 1, Team.SpaceMarines);
        Settle(h, 1.0);
        Assert.Equal(new DevBotRestore(2, 1, 2, 0), h.Server.DevBotsForNextMatch());
        Send(h, DevCommandKind.KickBots, DevSides.Loyalists, seconds: 0.01);
        Send(h, DevCommandKind.SkipMatch, 0, seconds: 0.2);
        Assert.True(h.Server.RotationDue);
        Assert.Equal(new DevBotRestore(0, 1, 0, 0), h.Server.DevBotsForNextMatch());   // the kicked Loyalists do not come back
        GC.KeepAlive(chaos);
        // A kick while the change is due lowers the frozen counts too.
        var (h2, _, launcher2) = Make(match: Teams with { RotatesAfterMatch = true });
        var foreign = Foreign(h2, 77, Team.Chaos);
        Send(h2, DevCommandKind.AddBot, DevSides.Loyalists, 1);
        Join(h2, launcher2, 0, Team.SpaceMarines);
        Settle(h2, 1.0);
        Send(h2, DevCommandKind.SkipMatch, 0, seconds: 0.2);
        Assert.Equal(new DevBotRestore(1, 1, 1, 0), h2.Server.DevBotsForNextMatch());
        Send(h2, DevCommandKind.KickBots, DevSides.Chaos, seconds: 0.2);
        Assert.Equal(new DevBotRestore(1, 0, 1, 0), h2.Server.DevBotsForNextMatch());
        Send(h2, DevCommandKind.RemoveBot, DevSides.Loyalists, 1, seconds: 0.2);
        Assert.Null(h2.Server.DevBotsForNextMatch());
        GC.KeepAlive(foreign);
    }

    [Fact]
    public void Without_bots_or_without_the_tools_nothing_is_handed_over()
    {
        var (h, _, _) = Make(match: Teams with { RotatesAfterMatch = true });
        Assert.Null(h.Server.DevBotsForNextMatch());
        var plain = new Harness(Link, seed: 5, 0, null, serverOptions: new ServerOptions { Match = Teams with { RotatesAfterMatch = true } });
        plain.AddClient(nonce: 77, options: new ClientOptions { Bot = true, RequestedSide = Team.Chaos });
        plain.Run(TimeSpan.FromSeconds(2.5));
        Assert.Null(plain.Server.DevBotsForNextMatch());   // a rotation without --dev-tools hands nothing over (its bots rejoin by themselves, as before)
    }

    [Fact]
    public void A_kicked_client_is_refused_if_it_asks_again_in_the_same_process_and_others_are_not()
    {
        var (h, log, _) = Make();
        var a = Foreign(h, 77, Team.Chaos);
        Settle(h, 1.5);
        Send(h, DevCommandKind.KickBot, 0, a.PlayerId);
        Assert.Equal(RejectReason.Kicked, a.RejectedBecause);
        var again = Foreign(h, 77, Team.Chaos);   // the same client (its nonce) asks again
        var other = Foreign(h, 78, Team.Chaos);
        Settle(h, 2);
        Assert.Equal(RejectReason.Kicked, again.RejectedBecause);
        Assert.NotEqual(ClientStatus.Connected, again.Status);
        Assert.Equal(ClientStatus.Connected, other.Status);
        Assert.Single(Human(h).Dev!.BotList);
    }

    [Fact]
    public void A_pick_records_every_bot_and_the_tools_share_and_drops_the_queue()
    {
        var catalog = new[] { new MapEntry("mp_tdm_09", "Manufactorum", ["teamdeathmatch", "domination"], true), new MapEntry("mp_tdm_01", "Aquila", ["teamdeathmatch"], true) };
        var launcher = new FakeLauncher();
        var setup = new DevToolsSetup(IPAddress.Loopback, launcher, null, DevMapPicks.For(catalog, GameMode.Annihilation).Select(m => m.Name).ToList(), Supervised: true);
        var v = new[] { new Vector3(-2000, -2000, 0), new Vector3(2000, -2000, 0), new Vector3(2000, 2000, 0), new Vector3(-2000, 2000, 0) };
        var mesh = new StaticMesh(v, [0, 1, 2, 0, 2, 3]);
        var collision = new CollisionWorld(mesh, mesh);
        var map = new GameMap("mp_tdm_09", collision, [new SpawnPoint(new Vector3(-20, 0, 0), 0f), new SpawnPoint(new Vector3(20, 0, 0), 0f)], 96);
        var client = new ClientOptions { LoadMap = _ => new LoadedMap(collision, 96) };
        var h = new Harness(Link, seed: 5, 0, null, serverOptions: new ServerOptions { DevTools = setup, Match = Teams with { CountdownTime = 0f, RestartDelay = 5f, ScoreLimit = 1000 } }, map: map, clientOptions: client);
        var human = h.AddClient(nonce: 12, options: client with { RequestedSide = Team.SpaceMarines });
        var foreign = h.AddClient(nonce: 77, options: client with { Bot = true, RequestedSide = Team.Chaos });
        h.Run(TimeSpan.FromSeconds(3));
        human.SendDevCommand(DevCommandKind.AddBot, DevSides.Loyalists, true, 4);   // 3 starting + 1 queued
        h.Run(TimeSpan.FromSeconds(0.5));
        h.AddClient(nonce: launcher.Tokens[0], options: client with { Bot = true, RequestedSide = Team.SpaceMarines });
        h.Run(TimeSpan.FromSeconds(1.5));   // one joined, the queued one started
        Assert.Equal(4, launcher.Started.Count);
        human.SendDevCommand(DevCommandKind.AddBot, DevSides.Loyalists, true, 2);   // 3 starting: both queued
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Equal(2, h.Server.QueuedToolBots);
        human.SendDevCommand(DevCommandKind.PickMap, 1, true);   // Aquila
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Equal("mp_tdm_01", h.Server.PickedMap);
        Assert.Equal(new DevBotRestore(6, 1, 6, 0), h.Server.Picked!.Bots);   // 4 started + 2 queued Loyalists (all the tools'); the foreign Chaos bot rejoins by itself
        Assert.Equal(0, h.Server.QueuedToolBots);   // no process is started for a match that is ending
        Assert.Contains("bots=6,1,6,0", RotationSupervisor.PickText(h.Server.Picked));
        human.SendDevCommand(DevCommandKind.KickBot, 0, true, foreign.PlayerId);   // review polish: a kick after the pick lowers what the next match brings back
        h.Run(TimeSpan.FromSeconds(0.2));
        Assert.Equal(new DevBotRestore(6, 0, 6, 0), h.Server.Picked!.Bots);
        GC.KeepAlive(foreign);
    }

    [Fact]
    public void The_next_match_brings_back_the_tools_share_through_the_queue_and_counts_bots_that_rejoined_by_themselves()
    {
        // The match before the pick: 2 Loyalist bots (both the tools'), 3 Chaos (2 the tools', 1 from bots.cmd).
        var (h, log, launcher) = Make(restore: new DevBotRestore(2, 3, 2, 2));
        Assert.Contains(log, l => l.StartsWith("dev tools: bringing back the bots of the match before: 2 loyalist and 3 chaos"));
        Assert.Equal(3, launcher.Started.Count);   // interleaved: L, C, L start; C queued
        Assert.Equal(1, h.Server.QueuedToolBots);
        // The bots.cmd bot and one more from elsewhere rejoin by themselves before the queued start's turn.
        Foreign(h, 77, Team.Chaos);
        Foreign(h, 78, Team.Chaos);
        Settle(h, 1.5);
        Join(h, launcher, 0, Team.SpaceMarines);   // frees a starting slot
        Settle(h, 1.5);
        Assert.Equal(3, launcher.Started.Count);   // Chaos holds 2 joined + 1 starting = its 3: the queued start is dropped, not doubled
        Assert.Equal(0, h.Server.QueuedToolBots);
        Assert.Contains(log, l => l.Contains("brought-back bot start (chaos) dropped"));
    }

    [Fact]
    public void A_restart_keeps_the_bots_in_the_same_process()
    {
        var (h, _, launcher) = Make();
        Send(h, DevCommandKind.AddBot, DevSides.Chaos, 2);
        Join(h, launcher, 0, Team.Chaos); Join(h, launcher, 1, Team.Chaos);
        Settle(h, 1.5);
        Send(h, DevCommandKind.RestartMatch, 0);
        Settle(h, 2);
        Assert.Equal(2, launcher.Started.Count);
        Assert.All(launcher.Bots, b => Assert.False(b.Stopped));
        Assert.Equal(2, Human(h).Dev!.BotList.Count);
    }

    // ---- A7 ----

    [Fact]
    public void Musou_Mode_refuses_every_bot_control()
    {
        if (!ContentExtras.Compiled) return;   // a build without added content has no Musou Mode
        var (h, _, launcher) = Make(config: new SimConfig { Extras = ContentExtras.Musou }, restore: new DevBotRestore(1, 1, 1, 1), teams: false);
        foreach (var (kind, arg, extra) in new[] { (DevCommandKind.AddBot, DevSides.Chaos, 3), (DevCommandKind.RemoveBot, DevSides.Chaos, 1), (DevCommandKind.KickBots, DevSides.Both, 0), (DevCommandKind.KickBot, (byte)0, 1) })
        {
            Send(h, kind, arg, extra);
            Assert.Equal(DevNote.NotInThisMode, Human(h).Dev!.Note);
        }
        Assert.Empty(launcher.Started);
    }
}

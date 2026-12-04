using SmServer;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// Protocol 96 (the Classic bot overhaul M0): the <see cref="BotStatus"/> message and the scoreboard row's skill step on the wire; the server's rules: only a Hello-marked bot in a Classic PvP
/// match, only a key of a preset the match offers; names after the loadout per side with capital Roman numerals for duplicates; a changed key renames at the next respawn; humans never
/// renamed and never shown a pip.
/// </summary>
public class BotStatusTests
{
    [Fact]
    public void The_message_and_the_scoreboard_step_round_trip_and_bad_ones_are_refused()
    {
        var m = new BotStatus(0xDEADBEEF, 65535, 5, "tankhunter");
        Assert.Equal(m, Protocol.Read(Protocol.Write(m)));
        Assert.Equal(10 + "tankhunter".Length, Protocol.Write(m).Length);
        var look = new BotStatus(2, 3, 5, "duelist", BotStatus.LookNow);
        Assert.Equal(look, Protocol.Read(Protocol.Write(look)));
        Assert.Throws<ArgumentException>(() => Protocol.Write(new BotStatus(1, 1, 1, "sniper", 2)));
        Assert.Equal(new BotStatus(1, 0, 0, ""), Protocol.Read(Protocol.Write(new BotStatus(1, 0, 0, ""))));
        Assert.Throws<ArgumentException>(() => Protocol.Write(new BotStatus(1, 1, 6, "sniper")));
        Assert.Throws<ArgumentException>(() => Protocol.Write(new BotStatus(1, 1, 1, "Daemon Eye")));   // a key, never a name or free text
        var packet = Protocol.Write(new BotStatus(1, 1, 1, "sniper"));
        packet[7] = 6;   // the step byte out of range
        Assert.Null(Protocol.Read(packet));
        packet = Protocol.Write(new BotStatus(1, 1, 1, "sniper"));
        packet[10] = (byte)'S';   // an upper-case key byte
        Assert.Null(Protocol.Read(packet));
        packet = Protocol.Write(new BotStatus(1, 1, 1, "sniper"));
        packet[8] = 4;   // an unknown flag
        Assert.Null(Protocol.Read(packet));

        // The scoreboard row: the step rides the flags byte beside the Homer bit; 0 for humans.
        var rows = new[]
        {
            new ScoreEntry(3, Team.SpaceMarines, 0, 1, 2, Name: "Breacher II", Homer: true, SkillStep: 4),
            new ScoreEntry(4, Team.Chaos, 3, 0, 0, Name: "Daemon Eye", SkillStep: 5),
            new ScoreEntry(5, Team.Chaos, 3, 0, 0),
        };
        var board = (Scoreboard)Protocol.Read(Protocol.Write(new Scoreboard(9, true, 50, 0f, false, rows)))!;
        Assert.Equal(rows, board.Players);
        Assert.Equal(Protocol.Write(new Scoreboard(9, true, 50, 0f, false, [rows[2]])).Length, Protocol.Write(new Scoreboard(9, true, 50, 0f, false, [rows[2] with { SkillStep = 3 }])).Length);   // no extra byte
    }

    [Fact]
    public void Roman_numerals_number_duplicate_names_from_two()
    {
        Assert.Equal(["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XIV", "XVI"], new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 14, 16 }.Select(PlayerNames.Roman));
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = Enumerable.Range(0, 5).Select(_ => { var n = PlayerNames.Numbered("Breacher", taken.Contains); taken.Add(n); return n; }).ToList();
        Assert.Equal(["Breacher", "Breacher II", "Breacher III", "Breacher IV", "Breacher V"], names);
        taken.Remove("Breacher II");   // the lowest free numeral is reused
        Assert.Equal("Breacher II", PlayerNames.Numbered("Breacher", taken.Contains));
        Assert.Equal("Daemon Eye II", PlayerNames.Numbered("Daemon Eye", n => string.Equals(n, "daemon eye", StringComparison.OrdinalIgnoreCase)));   // compared without case, the space kept
        // Fable review nit: a stem too long for the numeral is trimmed, the numeral kept (24 characters at most).
        string longStem = new string('X', PlayerNames.MaxLength);
        string second = PlayerNames.Numbered(longStem, n => n.Length == PlayerNames.MaxLength && !n.Contains(' '));
        Assert.EndsWith(" II", second);
        Assert.True(second.Length <= PlayerNames.MaxLength);
    }

    internal static readonly ServerOptions Options = CustomFixture.Options with
    {
        Match = CustomFixture.Options.Match! with { HonorSideRequests = true },
        MaxPlayersPerAddress = 0, JoinInterval = TimeSpan.Zero,
    };

    internal static (Harness H, List<string> Log) Match(SimConfig? config = null, ServerOptions? options = null)
    {
        var h = new Harness(LinkConditions.Perfect, 5, clients: 0, config ?? BotLoadoutsTests.Make(), options ?? Options);
        var log = new List<string>();
        h.Server.Log += log.Add;
        return (h, log);
    }

    /// <summary>A client joining with class <paramref name="playerClass"/> and, with <paramref name="wear"/>, that preset's loadout in its Hello (as the bot's <c>BotPresetOnMap</c> asks).</summary>
    internal static GameClient Join(Harness h, uint nonce, Team side, int playerClass, bool bot = true, string? wear = null)
    {
        var options = new ClientOptions { Bot = bot, RequestedSide = side, RequestedClass = (byte)playerClass };
        if (wear is not null)
        {
            var pick = Pick(h, playerClass, wear);
            static byte B(int i) => i < 0 ? Protocol.DefaultChoice : (byte)i;
            options = options with
            {
                RequestedPrimary = B(pick.Primary), RequestedSecond = B(pick.Second), RequestedPistol = B(pick.Pistol), RequestedMelee = B(pick.Melee),
                RequestedEquipment = B(pick.Equipment), RequestedPerk1 = B(pick.Perk1), RequestedPerk2 = B(pick.Perk2),
            };
        }
        return h.AddClient(nonce: nonce, options: options);
    }

    static BotLoadoutPick Pick(Harness h, int playerClass, string key) => BotLoadouts.Resolve(h.Server.World.Config, playerClass, BotLoadouts.FindAny(h.Server.World.Config, key)!);

    /// <summary>The keep rule's Setup: preset <paramref name="key"/>'s loadout from the next respawn (the bot sends it with its new key).</summary>
    static void Wear(Harness h, GameClient c, int playerClass, string key) => c.ChangeSetup(Pick(h, playerClass, key).Choice(-1), AppearanceCode.Default, AppearanceCode.Default);

    internal static void Report(Harness h, GameClient c, string key, int step, int ms = 300)
    {
        c.SendBotStatus(key, step);
        h.Run(TimeSpan.FromMilliseconds(ms));
    }

    [Fact]
    public void Bots_are_named_after_their_loadout_per_side_with_roman_numerals_and_humans_are_not()
    {
        var (h, log) = Match();
        var a = Join(h, 100, Team.SpaceMarines, 0, wear: "breacher");
        var b = Join(h, 101, Team.SpaceMarines, 0, wear: "breacher");
        var c = Join(h, 102, Team.SpaceMarines, 0, wear: "breacher");
        var d = Join(h, 103, Team.Chaos, 3, wear: "marksman");
        var e = Join(h, 104, Team.Chaos, 3, wear: "marksman");
        var human = Join(h, 105, Team.Chaos, 3, bot: false);
        h.Run(TimeSpan.FromSeconds(2));
        Assert.All(h.Clients, x => Assert.Equal(ClientStatus.Connected, x.Status));
        foreach (var x in new[] { a, b, c }) Report(h, x, "breacher", 1);
        Report(h, d, "marksman", 2);
        Report(h, e, "marksman", 3);
        string? NameOf(GameClient x) => h.Server.DisplayNameOf(x.PlayerId);
        Assert.Equal(["Breacher", "Breacher II", "Breacher III"], new[] { NameOf(a), NameOf(b), NameOf(c) });
        Assert.Equal(["Daemon Eye", "Daemon Eye II"], new[] { NameOf(d), NameOf(e) });   // the Chaos twin, a name with a space
        Assert.Contains(log, l => l.Contains($"bot loadout breacher (first report): named \"Breacher II\""));

        // A human cannot rename itself (self-declared bot flag aside) and shows no pip; the server counts the refusal.
        int refused = h.Server.BotStatusRefused;
        Assert.False(human.SendBotStatus("tankhunter", 5));   // the client does not even send it without --bot
        h.Run(TimeSpan.FromSeconds(1.5));
        Assert.Null(NameOf(human));
        var board = human.Scoreboard!;
        Assert.Equal(0, board.Players.Single(r => r.PlayerId == human.PlayerId).SkillStep);
        Assert.Equal(3, board.Players.Single(r => r.PlayerId == e.PlayerId).SkillStep);
        Assert.Equal("Daemon Eye II", human.NameOf(e.PlayerId));
        Assert.Equal(refused, h.Server.BotStatusRefused);

        // A raw datagram from the human's session is refused by the server too.
        var raw = new BotStatus(SessionOf(h, human), 1, 4, "tankhunter");
        InjectFrom(h, human, raw);
        Assert.Equal(refused + 1, h.Server.BotStatusRefused);
        Assert.Null(NameOf(human));

        // Stable numbering: the first Breacher leaves; the others keep their numerals, and the next Breacher takes the free plain name.
        a.Leave();
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(["Breacher II", "Breacher III"], new[] { NameOf(b), NameOf(c) });
        var f = Join(h, 106, Team.SpaceMarines, 0, wear: "breacher");
        h.Run(TimeSpan.FromSeconds(1));
        Report(h, f, "breacher", 1);
        Assert.Equal("Breacher", NameOf(f));
    }

    [Fact]
    public void An_unknown_key_or_a_faithful_outrider_is_refused_and_a_changed_key_renames_at_the_respawn()
    {
        var (h, log) = Match();
        var bot = Join(h, 100, Team.SpaceMarines, 2, wear: "lancer");
        h.Run(TimeSpan.FromSeconds(2));
        int refused = h.Server.BotStatusRefused;
        Report(h, bot, "outrider", 2);   // Faithful config: the match offers no Outrider
        Assert.Equal(refused + 1, h.Server.BotStatusRefused);
        Report(h, bot, "nosuchpreset", 2);
        Assert.Equal(refused + 2, h.Server.BotStatusRefused);
        Assert.DoesNotContain(PlayerNames.Sanitise(h.Server.DisplayNameOf(bot.PlayerId)), new[] { "Outrider", "Nosuchpreset" });

        Report(h, bot, "lancer", 1);
        Assert.Equal("Lancer", h.Server.DisplayNameOf(bot.PlayerId));
        Wear(h, bot, 2, "tankhunter");
        Report(h, bot, "tankhunter", 1);   // the keep rule's change: waits for the respawn
        Assert.Equal("Lancer", h.Server.DisplayNameOf(bot.PlayerId));
        Assert.Contains(log, l => l.Contains("bot loadout lancer -> tankhunter: renamed at its next respawn"));
        Assert.True(h.Server.World.DevKill(bot.PlayerId));
        Assert.True(AppearanceTestsRun(h, () => h.Server.World.Players[bot.PlayerId].Alive is false));
        Assert.Equal("Lancer", h.Server.DisplayNameOf(bot.PlayerId));   // dead: not yet
        Assert.True(AppearanceTestsRun(h, () => h.Server.World.Players[bot.PlayerId].Alive, TimeSpan.FromSeconds(30)));
        h.Run(TimeSpan.FromMilliseconds(100));
        Assert.Equal("Tankhunter", h.Server.DisplayNameOf(bot.PlayerId));
        // The scoreboard and the kill feed read names from the scoreboard rows: every client sees the new one.
        h.Run(TimeSpan.FromSeconds(1.5));
        Assert.Equal("Tankhunter", bot.NameOf(bot.PlayerId));
    }

    [Fact]
    public void A_repeated_report_of_the_pending_key_keeps_the_seen_death_and_logs_once()
    {
        // M0 live check (Seize Ground, 2026-12-03): a bot's step change resent its pending key with a newer revision, which reset
        // the death the server had seen and logged the change again, so the rename waited one more life.
        var (h, log) = Match();
        var bot = Join(h, 100, Team.SpaceMarines, 2, wear: "lancer");
        h.Run(TimeSpan.FromSeconds(2));
        Report(h, bot, "lancer", 1);
        Wear(h, bot, 2, "tankhunter");
        Report(h, bot, "tankhunter", 1);
        Report(h, bot, "tankhunter", 2);   // a kill raised the step: same key, newer revision
        Assert.True(h.Server.World.DevKill(bot.PlayerId));
        Assert.True(AppearanceTestsRun(h, () => h.Server.World.Players[bot.PlayerId].Alive is false));
        Report(h, bot, "tankhunter", 1);   // the death reset the step: same key again
        Assert.Single(log, l => l.Contains("bot loadout lancer -> tankhunter: renamed at its next respawn"));
        Assert.True(AppearanceTestsRun(h, () => h.Server.World.Players[bot.PlayerId].Alive, TimeSpan.FromSeconds(30)));
        Report(h, bot, "tankhunter", 1);   // a resend just after the respawn changes nothing either
        Assert.Equal("Tankhunter", h.Server.DisplayNameOf(bot.PlayerId));
    }

    [Fact]
    public void A_status_after_the_respawn_that_applied_its_setup_renames_at_once()
    {
        // Re-review polish 1: the keep rule's Setup reached the server before the respawn, its status only after it: the new loadout is already worn, so the new name now.
        var (h, log) = Match();
        var bot = Join(h, 100, Team.SpaceMarines, 2, wear: "lancer");
        h.Run(TimeSpan.FromSeconds(2));
        Report(h, bot, "lancer", 1);
        Assert.Equal("Lancer", h.Server.DisplayNameOf(bot.PlayerId));
        Wear(h, bot, 2, "tankhunter");
        h.Run(TimeSpan.FromMilliseconds(300));
        Assert.True(h.Server.World.DevKill(bot.PlayerId));
        Assert.True(AppearanceTestsRun(h, () => h.Server.World.Players[bot.PlayerId].Alive is false));
        Assert.True(AppearanceTestsRun(h, () => h.Server.World.Players[bot.PlayerId].Alive, TimeSpan.FromSeconds(30)));
        h.Run(TimeSpan.FromMilliseconds(100));
        Assert.Equal("Lancer", h.Server.DisplayNameOf(bot.PlayerId));   // no status yet
        Report(h, bot, "tankhunter", 1);
        Assert.Equal("Tankhunter", h.Server.DisplayNameOf(bot.PlayerId));
        Assert.Contains(log, l => l.Contains("bot loadout tankhunter (change, already worn): named \"Tankhunter\""));
        Assert.DoesNotContain(log, l => l.Contains("renamed at its next respawn"));
    }

    [Fact]
    public void A_name_never_claims_a_loadout_the_bot_does_not_wear()
    {
        // Fable review L6: a refused or defaulted Hello or Setup leaves the old loadout on, so the name follows only what the server gave.
        var (h, log) = Match();
        var bot = Join(h, 100, Team.SpaceMarines, 2);   // joined with the class defaults, not the Lancer's lascannon
        h.Run(TimeSpan.FromSeconds(2));
        string? pool = h.Server.DisplayNameOf(bot.PlayerId);
        Report(h, bot, "lancer", 1);
        Assert.Equal(pool, h.Server.DisplayNameOf(bot.PlayerId));   // not worn: the pool name stays
        Report(h, bot, "lancer", 2);
        h.Run(TimeSpan.FromSeconds(2.5));   // checked once a second, logged once (re-review polish 2)
        Assert.Equal(pool, h.Server.DisplayNameOf(bot.PlayerId));
        Assert.Single(log, l => l.Contains("bot loadout lancer (first report): not worn yet"));
        Wear(h, bot, 2, "lancer");
        Assert.True(h.Server.World.DevKill(bot.PlayerId));
        Assert.True(AppearanceTestsRun(h, () => h.Server.World.Players[bot.PlayerId].Alive is false));
        Assert.True(AppearanceTestsRun(h, () => h.Server.World.Players[bot.PlayerId].Alive, TimeSpan.FromSeconds(30)));
        h.Run(TimeSpan.FromMilliseconds(100));
        Assert.Equal("Lancer", h.Server.DisplayNameOf(bot.PlayerId));   // worn from the respawn: named then
        Assert.Contains(log, l => l.Contains("bot loadout lancer (first report, now worn): named \"Lancer\""));

        // A change whose Setup never came: the respawn keeps the Lancer's loadout, so the Lancer's name.
        Report(h, bot, "tankhunter", 1);
        Assert.True(h.Server.World.DevKill(bot.PlayerId));
        Assert.True(AppearanceTestsRun(h, () => h.Server.World.Players[bot.PlayerId].Alive is false));
        Assert.True(AppearanceTestsRun(h, () => h.Server.World.Players[bot.PlayerId].Alive, TimeSpan.FromSeconds(30)));
        h.Run(TimeSpan.FromMilliseconds(100));
        Assert.Equal("Lancer", h.Server.DisplayNameOf(bot.PlayerId));
        Assert.Contains(log, l => l.Contains("bot loadout lancer -> tankhunter: not renamed at the respawn"));
    }

    [Fact]
    public void Extended_takes_the_outrider_and_a_musou_or_warfront_match_takes_no_status()
    {
        if (ContentExtras.Compiled)   // Fable review L8: the Outrider exists only in a build with the Extras folders
        {
            var (h, _) = Match(BotLoadoutsTests.Make(autocannon: true));
            var havoc = Join(h, 100, Team.Chaos, 5, wear: "outrider");
            h.Run(TimeSpan.FromSeconds(2));
            Report(h, havoc, "outrider", 1);
            Assert.Equal("Hellfire", h.Server.DisplayNameOf(havoc.PlayerId));
        }

        var (n, _) = Match(options: Options with { Match = null });   // no team rules: not Classic PvP
        var lone = Join(n, 100, Team.SpaceMarines, 0);
        n.Run(TimeSpan.FromSeconds(2));
        string? before = n.Server.DisplayNameOf(lone.PlayerId);
        Report(n, lone, "sniper", 3);
        Assert.Equal(before, n.Server.DisplayNameOf(lone.PlayerId));
        Assert.True(n.Server.BotStatusRefused >= 1);
    }

    [Fact]
    public void A_bot_look_waits_for_the_respawn_unless_the_look_now_flag_shows_it_and_humans_cannot_use_it()
    {
        var (h, log) = Match();
        var bot = Join(h, 100, Team.SpaceMarines, 0, wear: "gunner");
        var human = Join(h, 101, Team.Chaos, 3, bot: false);
        h.Run(TimeSpan.FromSeconds(2));
        Report(h, bot, "gunner", 1);
        ushort VersionOf(GameClient c) { h.Run(TimeSpan.FromSeconds(1.2)); return human.Scoreboard!.Players.Single(r => r.PlayerId == c.PlayerId).AppearanceVersion; }
        Assert.Equal(0, VersionOf(bot));

        // A Setup with a new look (the keep rule's): pending until the respawn.
        bot.ChangeSetup(new LoadoutChoice(-1), CustomFixture.Look(1), AppearanceCode.Default);
        h.Run(TimeSpan.FromMilliseconds(500));
        Assert.Equal(0, VersionOf(bot));
        // The look-now flag (Legion of the Damned at skill step 5): shown at once while the bot lives.
        Report(h, bot, "gunner", 5);
        Assert.Equal(0, VersionOf(bot));
        bot.SendBotStatus("gunner", 5, lookNow: true);
        h.Run(TimeSpan.FromMilliseconds(300));
        Assert.NotEqual(0, VersionOf(bot));
        Assert.Contains(log, l => l.Contains("bot look shown now"));

        // A human's Setup never shows early: the client sends no status without --bot, and a raw one is refused.
        human.ChangeSetup(new LoadoutChoice(-1), AppearanceCode.Default, CustomFixture.Look(2));
        h.Run(TimeSpan.FromMilliseconds(500));
        int refused = h.Server.BotStatusRefused;
        Assert.False(human.SendBotStatus("", 0, lookNow: true));
        InjectFrom(h, human, new BotStatus(SessionOf(h, human), 9, 0, "", BotStatus.LookNow));
        Assert.Equal(refused + 1, h.Server.BotStatusRefused);
        Assert.Equal(0, VersionOf(human));
    }

    internal static bool AppearanceTestsRun(Harness h, Func<bool> done, TimeSpan? limit = null) => CustomFixture.RunUntil(h, done, limit ?? TimeSpan.FromSeconds(5));

    static uint SessionOf(Harness h, GameClient c) => (uint)typeof(GameClient).GetField("_session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(c)!;

    /// <summary>Sends <paramref name="message"/> through <paramref name="from"/>'s own transport (its address), as a modified client would.</summary>
    static void InjectFrom(Harness h, GameClient from, Message message)
    {
        var transport = (IClientTransport)typeof(GameClient).GetField("_transport", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(from)!;
        transport.Send(Protocol.Write(message));
        h.Run(TimeSpan.FromMilliseconds(100));
    }
}

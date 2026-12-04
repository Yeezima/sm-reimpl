using SmSim;

namespace SmNet.Tests.Extras.Warfront.Isolation;

/// <summary>
/// Fable review L5 (the Classic bot overhaul M0): the bot status (protocol 96: loadout names, the skill pip) is Classic PvP only. A Warfront match and a match without team rules (Musou Mode's
/// kind) refuse it: no rename, no pip, the refusal counted; Warfront's retainers keep drawing from the original eight presets (<see cref="BotLoadouts.Original"/>, pinned by RetainerPresetSplitTests).
/// </summary>
public class BotStatusIsolationTests
{
    [Fact]
    public void A_warfront_match_takes_no_bot_status()
    {
        var (h, log) = BotStatusTests.Match(BotLoadoutsTests.Make() with { Extras = ContentExtras.Warfront });
        var bot = BotStatusTests.Join(h, 100, Team.SpaceMarines, 0, wear: "sniper");
        h.Run(TimeSpan.FromSeconds(2));
        string? before = h.Server.DisplayNameOf(bot.PlayerId);
        int refused = h.Server.BotStatusRefused;
        BotStatusTests.Report(h, bot, "sniper", 4);
        Assert.Equal(before, h.Server.DisplayNameOf(bot.PlayerId));
        Assert.True(h.Server.BotStatusRefused > refused);
        Assert.Equal(0, h.Server.BotStatusAccepted);
        Assert.DoesNotContain(log, l => l.Contains("bot loadout"));
        h.Run(TimeSpan.FromSeconds(1.5));
        Assert.Equal(0, bot.Scoreboard!.Players.Single(r => r.PlayerId == bot.PlayerId).SkillStep);
    }

    [Fact]
    public void A_match_without_team_rules_takes_no_bot_status()
    {
        var (h, log) = BotStatusTests.Match(options: BotStatusTests.Options with { Match = null });   // Musou Mode's kind: no Classic PvP team rules
        var bot = BotStatusTests.Join(h, 100, Team.SpaceMarines, 0, wear: "sniper");
        h.Run(TimeSpan.FromSeconds(2));
        string? before = h.Server.DisplayNameOf(bot.PlayerId);
        BotStatusTests.Report(h, bot, "sniper", 4);
        Assert.Equal(before, h.Server.DisplayNameOf(bot.PlayerId));
        Assert.Equal(0, h.Server.BotStatusAccepted);
        Assert.DoesNotContain(log, l => l.Contains("bot loadout"));
    }
}

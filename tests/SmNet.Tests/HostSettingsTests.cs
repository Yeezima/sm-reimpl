using SmContent;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// classic-ui-1210 M1: the approved host screens' model (agent-coordination specifications/2026-12-08-classic-online/host-review): GAME SETTINGS and MATCH RULES edit one draft of the host's mode, map and
/// rules; Accept commits it once, Cancel discards it, MATCH RULES' Back keeps it; the score limit row follows the mode and each mode keeps its own value; the rows show the ramp's words. Synthetic data only.
/// </summary>
public sealed class HostSettingsTests(ITestOutputHelper output)
{
    [Fact]
    public void AcceptCommitsTheDraftOnceAndCancelDiscardsIt()
    {
        var s = new HostSettingsSession(ServerLaunch.ModeAnnihilation, HostMapChoices.DefaultMap, RuleSet.Default);
        s.Open();
        s.SetMode(ServerLaunch.ModeSeize);
        Assert.True(s.TrySet(RuleId.RespawnTime, 70, out _));
        Assert.Equal(ServerLaunch.ModeAnnihilation, s.Mode);           // nothing is committed while editing
        Assert.True(s.Rules.IsDefault);
        s.Cancel();
        Assert.Equal(ServerLaunch.ModeAnnihilation, s.DraftMode);      // Cancel: the draft is the committed configuration again
        Assert.True(s.DraftRules.IsDefault);

        s.Open();
        s.SetMode(ServerLaunch.ModeSeize); s.SetMap("mp_tdm_17");
        Assert.True(s.TrySet(RuleId.ArmourMax, 125, out _));
        // MATCH RULES' Back returns to GAME SETTINGS on the same draft: nothing reopens it, so the draft is intact.
        Assert.Equal(125, s.DraftRules[RuleId.ArmourMax]);
        Assert.True(s.Accept());
        Assert.Equal(ServerLaunch.ModeSeize, s.Mode); Assert.Equal("mp_tdm_17", s.Map); Assert.Equal(125, s.Rules[RuleId.ArmourMax]);
        Assert.False(s.IsOpen);
        s.Open();
        Assert.False(s.Accept());                                        // accepting an untouched draft changes nothing
    }

    [Fact]
    public void TheScoreLimitRowFollowsTheModeAndEachModeKeepsItsValue()
    {
        var s = new HostSettingsSession(ServerLaunch.ModeAnnihilation, HostMapChoices.DefaultMap, RuleSet.Default);
        var row = HostSettingsRows.GameSettings.Single(r => r.Key == "score-limit");
        s.Open();
        Assert.Equal(RuleId.ScoreLimit, s.RuleOf(row));
        Assert.True(s.TrySet(s.RuleOf(row), 60, out _));
        s.SetMode(ServerLaunch.ModeSeize);
        Assert.Equal(RuleId.SeizeScoreLimit, s.RuleOf(row));
        Assert.True(s.TrySet(s.RuleOf(row), 1500, out _));
        s.SetMode(ServerLaunch.ModeAnnihilation);
        Assert.Equal(60, s.DraftRules[s.RuleOf(row)]);                  // the Annihilation value survived the switch
        Assert.Equal(1500, s.DraftRules[RuleId.SeizeScoreLimit]);
    }

    [Fact]
    public void RefusedValuesAndPresetsLeaveTheDraftAlone()
    {
        var s = new HostSettingsSession(ServerLaunch.ModeAnnihilation, HostMapChoices.DefaultMap, RuleSet.Default);
        s.Open();
        Assert.False(s.TrySet(RuleId.FriendlyFire, 2, out string why));   // Reflect is a variant value this build does not apply
        Assert.NotEmpty(why);
        Assert.False(s.TrySetRules(RulePresets.Lethal, out _));            // the Lethal built-in needs variant rules: unavailable in this build
        Assert.True(s.DraftRules.IsDefault);
    }

    [Fact]
    public void TheScreensShowEveryEffectiveRuleOnceInTheBoardsOrder()
    {
        Assert.Equal(["Game Type", "Change Map", "Respawn Time", "Time Limit", "Score Limit", "Max Armour", "Armour Regeneration", "Friendly Fire", "Allow Perks", "Player Decorators"],
            HostSettingsRows.GameSettings.Select(r => r.Label));
        var shown = HostSettingsRows.MatchRulesRules.ToHashSet();
        Assert.Equal(RuleCatalog.Effective.Select(e => e.Id).ToHashSet(), shown);   // every rule this build applies, no variant
        Assert.DoesNotContain(HostSettingsRows.GameSettings.Concat(HostSettingsRows.Limits).Concat(HostSettingsRows.ArmourAndLoadout).Concat(HostSettingsRows.CaptureTimings), r => r.Label.Contains("Armor"));   // "Armour" everywhere (owner)
    }

    [Fact]
    public void ValuesReadInTheRampsWords()
    {
        string W(RuleId id, int v) => HostRuleWords.Format(RuleCatalog.Of(id), v);
        Assert.Equal("1,000 pts", W(RuleId.SeizeScoreLimit, 1000));
        Assert.Equal("41 pts", W(RuleId.ScoreLimit, 41));
        Assert.Equal("10 minutes", W(RuleId.TimeLimit, 600));
        Assert.Equal("1 minute", W(RuleId.TimeLimit, 60));
        Assert.Equal("No limit", W(RuleId.TimeLimit, 0));
        Assert.Equal("5 seconds", W(RuleId.RespawnTime, 50));
        Assert.Equal("7.5 seconds", W(RuleId.RespawnTime, 75));
        Assert.Equal("1 second", W(RuleId.RespawnTime, 10));
        Assert.Equal("20 seconds", W(RuleId.CaptureTime, 20));
        Assert.Equal("Normal", W(RuleId.ArmourMax, 100));
        Assert.Equal("125%", W(RuleId.ArmourMax, 125));
        Assert.Equal("On", W(RuleId.Perks, 1));
        Assert.Equal("Off", W(RuleId.FriendlyFire, 0));
        Assert.Equal("8", W(RuleId.PlayersPerSide, 8));
        Assert.Equal("Original", HostRuleWords.ChangedText(RuleSet.Default));
        Assert.Equal("2 rules changed", HostRuleWords.ChangedText(RuleSet.Default.With(RuleId.RespawnTime, 70).With(RuleId.ArmourMax, 125)));
        // The fixture the capture aid shows (the approved board's two edits on Seize Ground): logged so the capture script can pass it with --host-rules.
        output.WriteLine("board fixture code: " + RuleShareCode.Encode(RuleSet.Default.With(RuleId.RespawnTime, 70).With(RuleId.ArmourMax, 125)));
    }
    [Fact]
    public void AnOffListValueShowsAsItIsUntilItsRowIsStepped()
    {
        // M1 review repairs: a share code's value that is not one of the row's steps (say 101 on the score limit, whose steps go 1..100 then by tens) shows as 777, not as the nearest step.
        var e = RuleCatalog.Of(RuleId.ScoreLimit);
        var steps = HostRuleSteps.Of(e);
        int off = steps.First(v => !steps.Contains(v + 1) && e.Accepts(v + 1)) + 1;   // the first accepted value between two steps
        var shown = HostRuleSteps.Shown(steps, off, out int at);
        Assert.Equal(off, shown[at]);
        Assert.Equal(steps.Length + 1, shown.Length);
        Assert.True(shown[at - 1] < off && shown[at + 1] > off);                         // in its place: one step left or right reaches the neighbouring steps
        Assert.Same(steps, HostRuleSteps.Shown(steps, e.Default, out int d));          // a value on the list: the list itself
        Assert.Equal(e.Default, steps[d]);
        output.WriteLine($"off-list {off} shown between {shown[at - 1]} and {shown[at + 1]}: {HostRuleWords.Format(e, off)}");
    }
}

using SmClient.ImpactRules;
using SmContent;

namespace SmNet.Tests;

/// <summary>
/// hit-signatures 4.4, one contact cue per hit (rules only): the own body impacts sounded at the prediction are matched by the reports (a <see cref="PredictedHitLedger"/>), and only a ranged
/// hit no impact sounded gets one late body impact (<see cref="LateImpactRules"/>); melee keeps the swing ledger.
/// </summary>
public class OneContactCueTests
{
    static int LateImpacts(PredictedHitLedger impacts, int hits, int victim, double now, bool melee = false, bool splash = false)
    {
        if (melee || splash) return 0;   // the client asks the ledger only for a ranged, non-splash report
        var f = impacts.Confirm(hits, victim, false, false, false, false, now);
        return LateImpactRules.Plays(f.Sound, melee, splash, victimKnown: true) ? 1 : 0;
    }

    [Fact]
    public void A_predicted_hit_confirmed_by_the_server_plays_no_late_impact()
    {
        var impacts = new PredictedHitLedger();
        impacts.Predict(7, false, 1.0);
        Assert.Equal(0, LateImpacts(impacts, 1, 7, 1.15));
    }

    [Fact]
    public void An_unpredicted_report_plays_exactly_one()
    {
        var impacts = new PredictedHitLedger();
        Assert.Equal(1, LateImpacts(impacts, 1, 7, 1.0));
        Assert.Equal(1, LateImpacts(impacts, 3, 7, 1.1));   // a report of three hits none sounded: still one cue
    }

    [Fact]
    public void Melee_and_splash_reports_play_none()
    {
        var impacts = new PredictedHitLedger();
        Assert.Equal(0, LateImpacts(impacts, 1, 7, 1.0, melee: true));
        Assert.Equal(0, LateImpacts(impacts, 1, 7, 1.0, splash: true));
    }

    [Fact]
    public void Two_reports_for_one_prediction_give_a_late_impact_for_the_second_only()
    {
        var impacts = new PredictedHitLedger();
        impacts.Predict(7, false, 1.0);
        Assert.Equal(0, LateImpacts(impacts, 1, 7, 1.1));
        Assert.Equal(1, LateImpacts(impacts, 1, 7, 1.2));
    }

    [Fact]
    public void A_report_later_than_the_window_counts_as_unpredicted()
    {
        var impacts = new PredictedHitLedger();
        impacts.Predict(7, false, 1.0);
        Assert.Equal(1, LateImpacts(impacts, 1, 7, 1.0 + PredictedHitLedger.Window + 0.01));   // the limit stated in the spec (above a 750 ms round trip)
    }

    [Fact]
    public void The_own_strike_silences_its_report_for_the_victim_it_sounded()
    {
        var swings = new OwnSwingLedger();
        swings.Strike(1.0, heavy: false, step: 1, sounded: true, victim: 7);
        Assert.False(swings.Report(1.2, 7, false, 1).Sound);
    }
}

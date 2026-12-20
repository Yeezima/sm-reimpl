using Xunit;
using SmNet;
using SmSim;

namespace SmNet.Tests;

/// <summary>capture-feedback-1220: the capture bar above the Seize Ground score box (what it says, its fill and colour side), as a pure rule.</summary>
public class CaptureBarRulesTests
{
    const Team M = Team.SpaceMarines, C = Team.Chaos, N = Team.None;

    static ControlPointView P(Team owner, Team side, float progress, bool contested = false) => new(owner, side, progress, contested);

    [Fact]
    public void Off_the_point_or_dead_or_without_a_side_it_is_hidden()
    {
        Assert.Equal(CaptureBarState.Hidden, CaptureBarRules.Of(P(N, M, 0.5f), M, onPoint: false, moving: true));
        Assert.Equal(CaptureBarState.Hidden, CaptureBarRules.Of(P(N, M, 0.5f, true), M, onPoint: false, moving: true));
        Assert.Equal(CaptureBarState.Hidden, CaptureBarRules.Of(P(N, M, 0.5f), N, onPoint: true, moving: true));
    }

    [Fact]
    public void Capturing_a_neutral_point_fills_with_the_progress_in_the_own_colour()
    {
        var s = CaptureBarRules.Of(P(N, M, 0.3f), M, onPoint: true, moving: true);
        Assert.Equal(new CaptureBarState(CaptureBarPhase.Capturing, 0.3f, M), s);
        Assert.Equal("CAPTURING", s.Word);
    }

    [Fact]
    public void Neutralising_an_enemy_point_drains_its_hold_toward_neutral()
    {
        // Owner answer 2026-12-20 "Enemy hold draining": the enemy's remaining hold in the enemy's held colour, shrinking.
        var a = CaptureBarRules.Of(P(C, C, 0.8f), M, onPoint: true, moving: true);
        var b = CaptureBarRules.Of(P(C, C, 0.4f), M, onPoint: true, moving: true);
        Assert.Equal(new CaptureBarState(CaptureBarPhase.Neutralising, 0.8f, C, FillHeld: true), a);
        Assert.Equal("NEUTRALISING", a.Word);
        Assert.True(b.Fill < a.Fill);
        // A neutral point's enemy partial capture draining is neutralising too (the enemy's capture colour).
        Assert.Equal(new CaptureBarState(CaptureBarPhase.Neutralising, 0.2f, C), CaptureBarRules.Of(P(N, C, 0.2f), M, onPoint: true, moving: true));
    }

    [Fact]
    public void Refilling_the_own_eroded_hold_is_capturing_and_a_full_own_point_is_idle()
    {
        Assert.Equal(new CaptureBarState(CaptureBarPhase.Capturing, 0.6f, C), CaptureBarRules.Of(P(C, C, 0.6f), C, onPoint: true, moving: true));
        Assert.Equal(CaptureBarState.Hidden, CaptureBarRules.Of(P(C, C, 1f), C, onPoint: true, moving: true));
    }

    [Fact]
    public void A_point_that_stopped_moving_is_idle_but_a_contested_one_shows_at_once()
    {
        Assert.Equal(CaptureBarState.Hidden, CaptureBarRules.Of(P(N, M, 0.3f), M, onPoint: true, moving: false));
        var c = CaptureBarRules.Of(P(N, M, 0.3f, contested: true), C, onPoint: true, moving: false);
        Assert.Equal(new CaptureBarState(CaptureBarPhase.Contested, 0.3f, M), c);   // the fill as it stands, in the capture colour of the side taking it first
        Assert.Equal("CONTESTED", c.Word);
        // An owned point contested: its hold in the holder's held colour (PointHudRules.Look's contested rule).
        Assert.Equal(new CaptureBarState(CaptureBarPhase.Contested, 0.7f, C, FillHeld: true), CaptureBarRules.Of(P(C, C, 0.7f, true), C, onPoint: true, moving: false));
        // An untouched neutral point contested: the word over an empty bar.
        Assert.Equal(new CaptureBarState(CaptureBarPhase.Contested, 0f, N), CaptureBarRules.Of(P(N, N, 0f, true), M, onPoint: true, moving: false));
    }

    [Fact]
    public void An_untouched_neutral_point_and_bad_progress_are_safe()
    {
        Assert.Equal(CaptureBarState.Hidden, CaptureBarRules.Of(P(N, N, 0f), M, onPoint: true, moving: true));
        Assert.Equal(CaptureBarState.Hidden, CaptureBarRules.Of(P(N, M, float.NaN), M, onPoint: true, moving: true));
        Assert.Equal(1f, CaptureBarRules.Of(P(N, M, 7f), M, onPoint: true, moving: true).Fill);
    }

    [Fact]
    public void The_screenshot_aid_parses_the_phase_and_fill()
    {
        Assert.Equal(new CaptureBarState(CaptureBarPhase.Capturing, 0.4f, M), CaptureBarRules.Demo("capturing,0.4", M));
        Assert.Equal(new CaptureBarState(CaptureBarPhase.Neutralising, 0.6f, C, FillHeld: true), CaptureBarRules.Demo("neutralising,0.6", M));
        Assert.Equal(new CaptureBarState(CaptureBarPhase.Contested, 0.4f, C), CaptureBarRules.Demo("contested", C));
        Assert.Equal(1f, CaptureBarRules.Demo("capturing,9", M)!.Value.Fill);
        Assert.Null(CaptureBarRules.Demo("bogus,0.4", M));
        Assert.Null(CaptureBarRules.Demo("capturing", N));
    }
    [Fact]
    public void The_contested_pulse_keeps_every_share_of_the_group_at_or_above_the_floor()
    {
        // capture-feedback-1220 review-1 F4: at the pulse's low no piece falls under 35 % (the point markers' ShareFloored rule); steady states keep their shares.
        float floor = SmClient.Customizer.Model.PointHudRules.ContestPulseFloor;
        foreach (var share in new[] { CaptureBarRules.PlateFillShare, CaptureBarRules.PlateRimShare, CaptureBarRules.TrackShare, CaptureBarRules.RimShare })
        {
            Assert.True(share * floor < floor);   // the old product fell under the floor
            Assert.True(SmClient.Customizer.Model.PointHudRules.ShareFloored(share, floor) >= floor - 1e-6f, $"share {share}");
            Assert.Equal(share, SmClient.Customizer.Model.PointHudRules.ShareFloored(share, 1f), 5);
            for (float pulse = floor; pulse <= 1f; pulse += 0.05f) Assert.InRange(SmClient.Customizer.Model.PointHudRules.ShareFloored(share, pulse), floor - 1e-6f, 1f);
        }
    }
}

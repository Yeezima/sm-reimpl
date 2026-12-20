using SmClient.Customizer.Model;
using Xunit;

namespace SmNet.Tests;

/// <summary>capture-feedback-1220 QA defect 1: the capture group keeps clear of the other HUD parts wherever the HUD editor puts the score box; at the default layout its place is unchanged.</summary>
public class CaptureBarPlaceTests
{
    // The group's geometry at scale 1 (Hud.CaptureBar.cs): bar 10 high, word gap 5, word 16; plate 24; 266 wide; 6 clear; 12 from the screen's edge. The score frame of the default layout:
    // top 887 (the bar's centre 75 over it, y 812 at 1080), bottom 975, centre x 367 (QA log: the bar at x 264, 236 wide, after the 30-unit plate and gap).
    const float Up = 5f + 5f + 16f, Down = 12f, Half = 133f, Gap = 6f, Edge = 12f, Over = 75f, Under = 40f;
    const float FrameTop = 887f, FrameBottom = 975f, FrameX = 367f, Vw = 1920f, Vh = 1080f;
    static readonly HudPart[] Others = [HudPart.Vitals, HudPart.ScoreBox, HudPart.WeaponBox, HudPart.Prompts, HudPart.KillFeed];

    static HudRect[] Boxes(HudSettings s) => Others.Select(p => HudLayout.Place(p, s.Part(p), s.PartScale(p), Vw, Vh, s.FeedLines).Box).ToArray();

    /// <summary>The bar centre for a layout, in the virtual space, and the group's box there.</summary>
    static (float Cy, HudRect Group, float Above) Place(HudSettings s)
    {
        var pl = HudLayout.Place(HudPart.MatchBar, s.Part(HudPart.MatchBar), s.PartScale(HudPart.MatchBar), Vw, Vh, s.FeedLines);
        float k = pl.Scale;
        float above = pl.MapY(FrameTop - Over), below = pl.MapY(FrameBottom + Under), cx = pl.MapX(FrameX);
        float cy = CaptureBarPlace.CentreY(above, below, cx, Half * k, Up * k, Down * k, Gap * k, Edge * k, Vh, Boxes(s));
        return (cy, new HudRect(cx - Half * k, cy - Up * k, 2 * Half * k, (Up + Down) * k), above);
    }

    static bool Overlap(HudRect a, HudRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    [Fact]
    public void At_the_default_layout_the_group_stays_over_the_score_frame()
    {
        var (cy, group, above) = Place(HudSettings.Default);
        Assert.Equal(812f, above, 3);
        Assert.Equal(above, cy);
        Assert.DoesNotContain(Boxes(HudSettings.Default), b => Overlap(group, b));
    }

    [Fact]
    public void With_the_moved_layout_demo_the_group_keeps_clear_of_every_part()
    {
        // HudOptions' --hud-layout-demo: the match bar centred at the bottom, the vitals lower and larger over it (QA defect 1: the bar was drawn on the vitals).
        var s = HudSettings.Default
            .WithPart(HudPart.WeaponBox, new HudPartLayout(0.9f, true, 0f, 0f, 24f, 24f))
            .WithPart(HudPart.KillFeed, new HudPartLayout(1.1f, true, 1f, 1f, -30f, -40f))
            .WithPart(HudPart.Vitals, new HudPartLayout(1.2f, true, 0.5f, 1f, 0f, -150f))
            .WithPart(HudPart.MatchBar, new HudPartLayout(1f, true, 0.5f, 1f, 0f, -24f))
            .WithPart(HudPart.ScoreBox, new HudPartLayout(1.15f, true, 1f, 0f, -40f, 90f))
            .WithPart(HudPart.Prompts, new HudPartLayout(0.9f, true, 0.5f, 0.5f, 0f, 170f));
        foreach (float scale in new[] { 1f, 1.25f, 0.75f })
        {
            var t = s with { Scale = scale };
            var (cy, group, above) = Place(t);
            var k = t.PartScale(HudPart.MatchBar);
            var oldGroup = new HudRect(group.X, above - Up * k, group.W, group.H);
            Assert.Contains(Boxes(t), b => Overlap(oldGroup, b));                 // the approved place is covered here
            Assert.DoesNotContain(Boxes(t), b => Overlap(group, b));               // the new place is clear
            Assert.InRange(group.Y, 0f, Vh - group.H);                             // and on the screen
        }
    }

    [Fact]
    public void At_the_top_edge_it_flips_under_the_frame_and_with_no_clear_place_keeps_the_old_rule()
    {
        Assert.Equal(60f, CaptureBarPlace.CentreY(10f, 60f, 500f, 133f, Up, Down, Gap, Edge, Vh, []));   // over the frame would leave the screen
        var wall = new HudRect(0f, 0f, Vw, Vh);                                                           // everything covered
        Assert.Equal(500f, CaptureBarPlace.CentreY(500f, 600f, 500f, 133f, Up, Down, Gap, Edge, Vh, [wall]));
        Assert.Equal(60f, CaptureBarPlace.CentreY(10f, 60f, 500f, 133f, Up, Down, Gap, Edge, Vh, [wall]));
        // Side by side (touching) is clear: the score box right of the group does not move it.
        Assert.Equal(500f, CaptureBarPlace.CentreY(500f, 600f, 500f, 133f, Up, Down, Gap, Edge, Vh, [new HudRect(633f, 480f, 140f, 120f)]));
    }
}

using SmClient.Customizer.Model;
using Xunit;

namespace SmNet.Tests;

/// <summary>
/// trust-first-1220 G2 (class check for capture-feedback-1220 QA defect 1 and review-2 R2-1): wherever the HUD editor puts the parts and at every HUD scale from 50 % to 150 % in 5 % steps, the capture
/// group is drawn clear of every other HUD part and on the screen whenever any clear place exists in its column. The oracle is a brute-force scan of every bar height (a quarter unit apart), so the
/// check does not depend on how <see cref="CaptureBarPlace"/> steps: a stepping rule that stops early (R2-1, the float re-test) or a placement that ignores the parts (QA defect 1) fails it.
/// The geometry is the HUD's (Hud.CaptureBar.cs), as in <see cref="CaptureBarPlaceTests"/>.
/// </summary>
public class CaptureBarPlaceClassTests
{
    const float Up = 5f + 5f + 16f, Down = 12f, Half = 133f, Gap = 6f, Edge = 12f, Over = 75f, Under = 40f;
    const float FrameTop = 887f, FrameBottom = 975f, FrameX = 367f, Vh = 1080f;
    static readonly HudPart[] Others = [HudPart.Vitals, HudPart.ScoreBox, HudPart.WeaponBox, HudPart.Prompts, HudPart.KillFeed];

    /// <summary>The score box's own scale (it moves the match bar's with it, as the HUD options do) from 50 % to 150 % in 5 % steps (21 scales).</summary>
    public static IEnumerable<object[]> Scales() => Enumerable.Range(0, 21).Select(i => new object[] { (50 + 5 * i) / 100f });

    /// <summary>
    /// The layouts at one own scale, under each global HUD scale (75, 100, 125 %): the default and the HUD options' moved-layout demo on 16:9, 4:3, 5:4 and 21:9 screens, and a deterministic family that
    /// drops each other part, at three sizes, with its centre on the group's approved place (over the frame and under it), with the match bar at its default corner, centred at the bottom, and at the
    /// top edge (where the group flips under the frame).
    /// </summary>
    static IEnumerable<(string Name, HudSettings S, float Vw)> Layouts(float own)
    {
        float[] widths = [1920f, 1440f, 1350f, 2520f];
        foreach (float global in new[] { 0.75f, 1f, 1.25f })
        {
            var d = (HudSettings.Default with { Scale = global }).WithPartScale(HudPart.ScoreBox, own).WithPartScale(HudPart.MatchBar, own);
            foreach (float vw in widths) yield return ($"global {global} default {vw}", d, vw);
            var demo = d
                .WithPart(HudPart.WeaponBox, new HudPartLayout(0.9f, true, 0f, 0f, 24f, 24f))
                .WithPart(HudPart.KillFeed, new HudPartLayout(1.1f, true, 1f, 1f, -30f, -40f))
                .WithPart(HudPart.Vitals, new HudPartLayout(1.2f, true, 0.5f, 1f, 0f, -150f))
                .WithPart(HudPart.MatchBar, new HudPartLayout(own, true, 0.5f, 1f, 0f, -24f))
                .WithPart(HudPart.ScoreBox, new HudPartLayout(own, true, 1f, 0f, -40f, 90f))
                .WithPart(HudPart.Prompts, new HudPartLayout(0.9f, true, 0.5f, 0.5f, 0f, 170f));
            foreach (float vw in widths) yield return ($"global {global} demo {vw}", demo, vw);

            HudPartLayout[] bars =
            [
                d.Part(HudPart.MatchBar),
                new HudPartLayout(own, true, 0.5f, 1f, 0f, -24f),
                new HudPartLayout(own, true, 0.5f, 0f, 0f, 8f),
            ];
            foreach (var bar in bars)
                foreach (var part in Others)
                    foreach (float size in new[] { 0.8f, 1f, 1.3f })
                        foreach (bool under in new[] { false, true })
                        {
                            var s = d.WithPart(HudPart.MatchBar, bar);
                            var (cy, cx) = Approved(s, 1920f, under);
                            // anchored at the screen's top left the box's corner is its offset; centre the part on the approved place
                            var box = HudLayout.Place(part, new HudPartLayout(size, true), global * size, 1920f, Vh, s.FeedLines).Box;
                            var moved = new HudPartLayout(size, true, 0f, 0f, cx - box.W / 2f, cy - box.H / 2f);
                            yield return ($"global {global} bar {bar.Moved}/{bar.Ay} {part} x{size} on the place {(under ? "under" : "over")} the frame", s.WithPart(part, moved), 1920f);
                        }
        }
    }

    static HudRect[] Boxes(HudSettings s, float vw) => Others.Select(p => HudLayout.Place(p, s.Part(p), s.PartScale(p), vw, Vh, s.FeedLines).Box).ToArray();

    /// <summary>The approved bar centre over (or under) the score frame and the group's centre x, in the virtual space.</summary>
    static (float Cy, float Cx) Approved(HudSettings s, float vw, bool under)
    {
        var pl = HudLayout.Place(HudPart.MatchBar, s.Part(HudPart.MatchBar), s.PartScale(HudPart.MatchBar), vw, Vh, s.FeedLines);
        return (under ? pl.MapY(FrameBottom + Under) : pl.MapY(FrameTop - Over), pl.MapX(FrameX));
    }

    static bool Overlap(HudRect a, HudRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    /// <summary>Whether a bar centre puts the group on the screen (with its edge margin) and clear of every part by the gap (side by side, touching is clear: the rule's own test).</summary>
    static bool ClearAt(float cy, float cx, float k, float vh, HudRect[] parts)
    {
        float top = cy - Up * k, bottom = cy + Down * k;
        if (top - Edge * k < 0f || bottom + Edge * k > vh) return false;
        var padded = new HudRect(cx - Half * k, top - Gap * k, 2 * Half * k, bottom - top + 2 * Gap * k);
        return !parts.Any(p => p.W > 0f && p.H > 0f && Overlap(padded, p));
    }

    [Theory]
    [Trait("Category", "Guard")]
    [MemberData(nameof(Scales))]
    public void At_every_HUD_scale_and_layout_the_group_is_clear_of_every_part_when_a_clear_place_exists(float scale)
    {
        var failures = new List<string>();
        int checkedLayouts = 0, withClearPlace = 0;
        foreach (var (name, s, vw) in Layouts(scale))
        {
            var pl = HudLayout.Place(HudPart.MatchBar, s.Part(HudPart.MatchBar), s.PartScale(HudPart.MatchBar), vw, Vh, s.FeedLines);
            float k = pl.Scale;
            var (above, cx) = Approved(s, vw, false);
            var (below, _) = Approved(s, vw, true);
            var parts = Boxes(s, vw);
            float cy = CaptureBarPlace.CentreY(above, below, cx, Half * k, Up * k, Down * k, Gap * k, Edge * k, Vh, parts);
            checkedLayouts++;

            // the oracle: is there any clear bar height in the group's column?
            bool anyClear = false;
            for (float y = 0f; y <= Vh && !anyClear; y += 0.25f) anyClear = ClearAt(y, cx, k, Vh, parts);
            if (!anyClear) continue;
            withClearPlace++;
            // a strict re-test of the rule's own answer, with a tolerance of a thousandth of a unit for the float sums (what a player could never see)
            float slack = 0.001f;
            var group = new HudRect(cx - Half * k, cy - Up * k + slack, 2 * Half * k, (Up + Down) * k - 2 * slack);
            if (parts.FirstOrDefault(p => p.W > 0f && p.H > 0f && Overlap(group, p)) is { W: > 0f } hit)
                failures.Add($"{name}: bar centre {cy:0.###} puts the group ({group.Y:0.##}..{group.Bottom:0.##}) on a part ({hit.Y:0.##}..{hit.Bottom:0.##}) although a clear place exists (over {above:0.##}, under {below:0.##}, x {cx:0.##}, scale {k:0.####})");
            else if (group.Y < 0f || group.Bottom > Vh)
                failures.Add($"{name}: bar centre {cy:0.###} leaves the screen although a clear place exists");
        }
        Assert.True(checkedLayouts >= 250, $"only {checkedLayouts} layouts");
        Assert.True(withClearPlace >= 120, $"only {withClearPlace} layouts have a clear place: the family no longer exercises the rule");
        Assert.True(failures.Count == 0, $"own scale {scale * 100f:0} %: {failures.Count} of {withClearPlace} layouts\n" + string.Join("\n", failures.Take(12)));
    }
}

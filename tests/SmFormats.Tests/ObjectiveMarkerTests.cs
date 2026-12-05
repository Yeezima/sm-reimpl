using System.Numerics;
using SmContent;
using Xunit;

namespace SmFormats.Tests;

/// <summary>
/// point-markers-1201 (owner 2026-12-01): the Seize Ground point markers' placement. A point in view draws no world marker; an off-screen or behind one is pinned to the edge, none overlapping;
/// the score row holds up to five, centred on the movie's four slots; <c>--old-point-markers</c> keeps the rule before. Engine-free, no install bytes.
/// </summary>
public class ObjectiveMarkerTests
{
    /// <summary>The HUD's virtual space is 1080 high; its width follows the window's shape. 1280x720, 1920x1080 and 2560x1440 are one 16:9 space; 4:3, 16:10 and 21:9 besides.</summary>
    public static TheoryData<int, int> Screens => new() { { 1280, 720 }, { 1920, 1080 }, { 2560, 1440 }, { 1024, 768 }, { 1600, 1200 }, { 1680, 1050 }, { 3440, 1440 } };

    static Vector2 Virtual(int w, int h) => new(w * 1080f / h, 1080f);

    static List<PointMarkerPlacement> Place(Vector2 vs, params (Vector2, bool)[] points)
    {
        var result = new List<PointMarkerPlacement>();
        ObjectiveMarkerRules.Place(points, vs, result);
        return result;
    }

    static List<PointMarkerPlacement> PlaceOld(Vector2 vs, params (Vector2, bool)[] points)
    {
        var result = new List<PointMarkerPlacement>();
        ObjectiveMarkerRules.PlaceOld(points, vs, result);
        return result;
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void A_point_in_view_draws_no_marker(int w, int h)
    {
        var vs = Virtual(w, h);
        var places = Place(vs, (vs / 2f, false), (new Vector2(200f, 300f), false), (new Vector2(vs.X - 200f, vs.Y - 400f), false));
        Assert.All(places, p => Assert.False(p.Drawn));
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void A_point_off_screen_or_behind_is_pinned_to_the_margins(int w, int h)
    {
        var vs = Virtual(w, h);
        var c = vs / 2f;
        var places = Place(vs,
            (new Vector2(-500f, c.Y), false),          // left of the screen: the left edge
            (new Vector2(vs.X + 300f, c.Y + 10f), false),   // right of it
            (new Vector2(c.X, -200f), false),           // above
            (new Vector2(c.X + 1f, c.Y + 1f), true),   // behind, almost at the middle: the opposite direction (up-left)
            (new Vector2(c.X, 100f), false));          // on screen but in the top margin (over the corner panels' band): pinned too
        Assert.All(places, p => Assert.True(p.Drawn && p.Pinned));
        Assert.Equal(ObjectiveMarkerRules.MarginX, places[0].Position.X, 0.01f);
        Assert.Equal(vs.X - ObjectiveMarkerRules.MarginX, places[1].Position.X, 0.01f);
        Assert.Equal(ObjectiveMarkerRules.MarginTop, places[2].Position.Y, 0.01f);
        Assert.True(places[3].Position.Y < c.Y && places[3].Position.X < c.X, $"behind: {places[3].Position}");
        Assert.All(places, p => Assert.True(ObjectiveMarkerRules.InMargins(p.Position, vs), $"{p.Position} inside the margins of {vs}"));
        // A behind point straight ahead in screen terms flips to the bottom edge.
        var flipped = Place(vs, (new Vector2(c.X, c.Y - 100f), true))[0];
        Assert.Equal(vs.Y - ObjectiveMarkerRules.MarginBottom, flipped.Position.Y, 0.01f);
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void Pinned_markers_never_overlap_and_stay_inside_the_margins(int w, int h)
    {
        var vs = Virtual(w, h);
        var c = vs / 2f;
        var rng = new Random(1201 + w + h);
        for (int run = 0; run < 2000; run++)
        {
            int n = 1 + run % 5;
            var points = new (Vector2, bool)[n];
            // Clustered (same direction, a few degrees apart: the hard case) or spread anywhere, in front or behind, on or off screen.
            float baseAngle = (float)(rng.NextDouble() * Math.PI * 2);
            bool cluster = run % 3 != 0;
            for (int i = 0; i < n; i++)
            {
                float a = cluster ? baseAngle + (float)(rng.NextDouble() - 0.5) * 0.15f : (float)(rng.NextDouble() * Math.PI * 2);
                float r = 400f + (float)rng.NextDouble() * 3000f;
                points[i] = (c + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r, rng.Next(4) == 0);
            }
            var places = Place(vs, points);
            Assert.Equal(n, places.Count);
            var drawn = places.Where(p => p.Drawn).ToList();
            foreach (var p in drawn) Assert.True(p.Pinned && ObjectiveMarkerRules.InMargins(p.Position, vs), $"run {run}: {p.Position} in {vs}");
            for (int i = 0; i < drawn.Count; i++)
                for (int j = i + 1; j < drawn.Count; j++)
                    Assert.False(ObjectiveMarkerRules.Overlap(drawn[i].Position, drawn[j].Position), $"run {run} ({w}x{h}): {drawn[i].Position} and {drawn[j].Position} overlap");
        }
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void Five_points_behind_in_one_direction_spread_along_the_edge(int w, int h)
    {
        var vs = Virtual(w, h);
        var c = vs / 2f;
        foreach (var dir in new[] { new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f), new Vector2(1f, 1f), new Vector2(-1f, -0.6f) })
        {
            var points = Enumerable.Range(0, 5).Select(_ => (c + dir * 50f, true)).ToArray();
            var places = Place(vs, points);
            Assert.All(places, p => Assert.True(p.Drawn && p.Pinned));
            for (int i = 0; i < 5; i++)
                for (int j = i + 1; j < 5; j++)
                    Assert.False(ObjectiveMarkerRules.Overlap(places[i].Position, places[j].Position), $"{dir}: {places[i].Position} {places[j].Position}");
        }
    }

    [Fact]
    public void A_marker_in_view_does_not_push_a_pinned_one()
    {
        var vs = Virtual(1920, 1080);
        // The in-view point would sit right where the pinned one goes; it draws nothing, so the pinned one keeps its edge place.
        var places = Place(vs, (new Vector2(90f, 540f), false), (new Vector2(-400f, 540f), false));
        Assert.False(places[0].Drawn);
        Assert.Equal(new Vector2(ObjectiveMarkerRules.MarginX, 540f), places[1].Position);
    }

    [Fact]
    public void The_pinned_marker_is_85_percent_and_its_footprint_holds_the_emblem_and_the_bar_only()
    {
        // Step 4 (owner 2026-12-03): 85 % of the in-game original's size, the letter emblem and the capture bar; no word above, no distance below.
        const float k = ObjectiveMarkerRules.MarkerScale;
        Assert.Equal(0.85f, k);
        // The movie's widest point frame (44 stage units across) at in-game scale (1.5 virtual units per stage unit), and the 62-unit capture bar with its 2-unit backing.
        Assert.True(44f * 1.5f * k / 2f <= ObjectiveMarkerRules.FootprintHalfWidth);
        Assert.True(62f * k / 2f + 2f <= ObjectiveMarkerRules.FootprintHalfWidth);
        // The owned emblem (46 units at full size) above the centre; the bar's backing (centre 41, half height 4.5, 2 more) below it.
        Assert.True(46f * k / 2f <= ObjectiveMarkerRules.FootprintTop);
        Assert.True(41f * k + 4.5f * k + 2f <= ObjectiveMarkerRules.FootprintBottom);
        // No room is kept for the word (52 over the centre before) or the distance (68 under it before).
        Assert.True(ObjectiveMarkerRules.FootprintTop < 52f * k && ObjectiveMarkerRules.FootprintBottom < 68f * k);
        // So five markers behind to the right stand 68 units apart down the right edge (22 + 42 + the 4-unit gap).
        var vs = Virtual(1920, 1080);
        var places = Place(vs, Enumerable.Range(0, 5).Select(_ => (vs / 2f + new Vector2(-50f, 0f), true)).ToArray());
        var ys = places.Select(p => p.Position.Y).OrderBy(y => y).ToArray();
        Assert.All(places, p => Assert.Equal(vs.X - ObjectiveMarkerRules.MarginX, p.Position.X, 0.01f));
        for (int i = 1; i < ys.Length; i++) Assert.Equal(68f, ys[i] - ys[i - 1], 0.01f);
    }

    [Fact]
    public void The_old_rule_draws_every_point_in_view_at_its_place_and_shifts_right()
    {
        var vs = Virtual(1920, 1080);
        var places = PlaceOld(vs, (new Vector2(900f, 500f), false), (new Vector2(910f, 510f), false), (new Vector2(-300f, 540f), false), (new Vector2(-300f, 545f), false));
        Assert.All(places, p => Assert.True(p.Drawn));
        Assert.Equal(new Vector2(900f, 500f), places[0].Position);
        Assert.False(places[0].Pinned);
        Assert.Equal(new Vector2(974f, 510f), places[1].Position);   // within 60 x 70 of the first: 64 to the right
        Assert.Equal(new Vector2(80f, 540f), places[2].Position);
        Assert.True(places[2].Pinned);
        Assert.Equal(144f, places[3].Position.X, 0.01f);           // the old spread moves pinned markers right as well
        // Up to four shifts, then it stays where the fourth put it (the old rule could overlap).
        var stack = PlaceOld(vs, Enumerable.Range(0, 6).Select(_ => (new Vector2(900f, 500f), false)).ToArray());
        Assert.Equal([900f, 964f, 1028f, 1092f, 1156f, 1156f], stack.Select(p => p.Position.X));
    }

    // ---------------------------------------------------------------- the score row

    // The movie's slots (HudText.gfx mp_score_mc objective_marker1..4 at x 125, 170, 215, 260), the time's field left edge (315.45), the art's middle and widest half (measured).
    const float First = 125f, Spacing = 45f, Right = 315.45f, ArtCentre = 22.5f, ArtHalf = 29.5f;
    const int Slots = 4;

    static (float[] Xs, float Scale) Row(int n) => ObjectiveMarkerRules.ScoreRow(n, First, Spacing, Slots, ArtCentre, ArtHalf, Right);

    [Fact]
    public void Four_points_stand_in_the_movies_own_slots()
    {
        var (xs, scale) = Row(4);
        Assert.Equal([125f, 170f, 215f, 260f], xs);
        Assert.Equal(1f, scale);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Every_row_is_centred_on_the_movies_slots_and_ends_left_of_the_time(int n)
    {
        var (xs, scale) = Row(n);
        Assert.Equal(n, xs.Length);
        float middle = First + Spacing * (Slots - 1) / 2f;   // 192.5
        Assert.Equal(middle, (xs[0] + xs[^1]) / 2f, 0.01f);
        for (int i = 1; i < n; i++) Assert.Equal(Spacing * scale, xs[i] - xs[i - 1], 0.01f);   // even steps
        Assert.True(xs[^1] + ArtCentre + scale * ArtHalf <= Right + 0.01f, $"{n}: ends at {xs[^1] + ArtCentre + scale * ArtHalf}");
        if (n <= 4) Assert.Equal(1f, scale);
    }

    [Fact]
    public void Three_points_are_centred_not_left_aligned()
    {
        var (xs, _) = Row(3);
        Assert.Equal([147.5f, 192.5f, 237.5f], xs);
    }

    [Fact]
    public void Five_points_shrink_as_a_row_to_fit_left_of_the_time()
    {
        var (xs, scale) = Row(5);
        Assert.InRange(scale, 0.83f, 0.85f);
        Assert.Equal(Right, xs[^1] + ArtCentre + scale * ArtHalf, 0.01f);
        // No two markers' art boxes (at the same scale as the movie's own row) come closer than the movie's four slots do.
        Assert.Equal(Spacing * scale, xs[1] - xs[0], 0.01f);
    }

    [Fact]
    public void The_row_holds_at_most_five_and_none_for_no_points()
    {
        Assert.Equal(ObjectiveMarkerRules.ScoreRowMax, Row(8).Xs.Length);
        Assert.Equal(Row(5).Xs, Row(8).Xs);
        Assert.Empty(Row(0).Xs);
        Assert.Equal(4, ObjectiveMarkerRules.OldScoreRowSlots);
    }
}

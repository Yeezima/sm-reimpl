using System.Numerics;
using SmClient.Customizer.Model;
using SmContent;

namespace SmFormats.Tests;

/// <summary>seize-point-hud-1208: the Seize Ground point HUD's state to colour, tint and bar rules (plate 2), the POINT ICONS setting and the HUD editor's defaults (plate 3).</summary>
public class PointHudTests
{
    const PointRel N = PointRel.None, F = PointRel.Friendly, E = PointRel.Enemy;
    static readonly (uint Ally, uint Enemy) Original = (TeamColours.OriginalGold, 0xE6122CFF);

    [Fact]
    public void Neutral_point_at_rest_is_silver_white_capture_no_bar()
    {
        var l = PointHudRules.Look(N, N, 0f, false, false);
        Assert.Equal(("CAPTURE", PointSlot.Neutral, PointSlot.None, false, N, N, 0f), (l.Word, l.WordColour, l.Rim, l.Blink, l.Cloth, l.Keeper, l.BarFill));
    }

    [Fact]
    public void Our_point_is_gold_defend_and_enemy_held_is_red_capture()
    {
        var ours = PointHudRules.Look(F, F, 1f, false, false);
        Assert.Equal(("DEFEND", PointSlot.HeldOurs, F, 0f), (ours.Word, ours.WordColour, ours.Cloth, ours.BarFill));
        var theirs = PointHudRules.Look(E, E, 1f, false, false);
        Assert.Equal(("CAPTURE", PointSlot.Neutral, E, 0f, PointSlot.None), (theirs.Word, theirs.WordColour, theirs.Cloth, theirs.BarFill, theirs.Rim));
    }

    [Fact]
    public void We_are_capturing_blinks_in_our_colour_with_our_tab_and_bar()
    {
        var l = PointHudRules.Look(N, F, 0.6f, false, true);
        Assert.True(l.Blink);
        Assert.Equal((PointSlot.CaptureOurs, PointSlot.CaptureOurs, N, F, PointSlot.CaptureOurs), (l.WordColour, l.Rim, l.Cloth, l.Keeper, l.Bar));
        Assert.Equal(0.6f, l.BarFill, 4);
    }

    [Fact]
    public void Enemy_capturing_blinks_in_the_enemy_colour_option_a()
    {
        var l = PointHudRules.Look(N, E, 0.4f, false, true);
        Assert.True(l.Blink);
        Assert.Equal((PointSlot.CaptureEnemy, PointSlot.CaptureEnemy, E, PointSlot.CaptureEnemy), (l.WordColour, l.Rim, l.Keeper, l.Bar));
    }

    [Fact]
    public void A_held_point_being_taken_keeps_its_owner_until_it_flips_with_the_opposing_tab_and_lost_fraction()
    {
        // Ours at 65 % hold: gold cloth, DEFEND, enemy tab, 35 % enemy bar, blinking enemy / white.
        var l = PointHudRules.Look(F, F, 0.65f, false, true);
        Assert.Equal(("DEFEND", F, E, PointSlot.CaptureEnemy, true), (l.Word, l.Cloth, l.Keeper, l.Bar, l.Blink));
        Assert.Equal(0.35f, l.BarFill, 4);
        // The inverse.
        var r = PointHudRules.Look(E, E, 0.65f, false, true);
        Assert.Equal((E, F, PointSlot.CaptureOurs), (r.Cloth, r.Keeper, r.Bar));
    }

    [Theory]
    [InlineData(0, 1, 0.6f, PointSlot.CaptureOurs)]     // we were taking it, enemy arrives: yellow
    [InlineData(1, 1, 1f, PointSlot.HeldOurs)]          // ours, enemy arrives: yellow
    [InlineData(0, 2, 0.4f, PointSlot.CaptureEnemy)]    // enemy was taking it, we arrive: red
    [InlineData(2, 2, 1f, PointSlot.HeldEnemy)]         // enemy held, we arrive: red
    public void Contested_keeps_the_colour_of_whoever_held_or_was_taking_it_first(int owner, int side, float progress, PointSlot expected)
    {
        var l = PointHudRules.Look((PointRel)owner, (PointRel)side, progress, true, true);
        Assert.False(l.Blink);
        Assert.Equal(expected, l.WordColour);
        Assert.Equal(expected, l.Rim);
    }

    [Fact]
    public void Contested_from_nothing_stays_white_without_a_rim()
    {
        var l = PointHudRules.Look(N, N, 0f, true, false);
        Assert.Equal((PointSlot.Neutral, PointSlot.None), (l.WordColour, l.Rim));
    }

    [Theory]
    [InlineData(0, 1, 0.003f, 0f)] [InlineData(0, 1, 0.5f, 0.5f)] [InlineData(1, 1, 1f, 0f)] [InlineData(1, 1, 0.997f, 0f)] [InlineData(1, 1, 0.2f, 0.8f)] [InlineData(0, 0, 0.5f, 0f)]
    public void The_bar_shows_progress_or_lost_hold_and_hides_at_four_thousandths(int owner, int side, float progress, float fill)
        => Assert.Equal(fill, PointHudRules.Bar((PointRel)owner, (PointRel)side, progress).Fill, 4);

    [Fact]
    public void A_paused_partial_capture_keeps_tab_and_bar_without_blinking()
    {
        var l = PointHudRules.Look(N, F, 0.6f, false, false);
        Assert.Equal((false, F, PointSlot.Neutral), (l.Blink, l.Keeper, l.WordColour));
        Assert.Equal(0.6f, l.BarFill, 4);
    }

    [Fact]
    public void Layers_follow_the_draw_order_json()
    {
        Assert.Equal(["neutral-fixed", "iron-fixed", "id-B"], PointHudRules.Layers(N, N, "B").Select(x => x.Layer));
        Assert.Equal(["friendly-base-fixed", "friendly-cloth-mask", "friendly-trim-mask", "friendly-fold-fixed", "iron-fixed", "enemy-keeper-fixed", "enemy-keeper-mask", "id-B"],
            PointHudRules.Layers(F, E, "B").Select(x => x.Layer));
        // Tints: masks only, cloth by the owner, keeper by the worker.
        Assert.Equal([N, F, F, N, N, N, E, N], PointHudRules.Layers(F, E, "B").Select(x => x.Tint));
        Assert.Equal([N, E, E, N, N, N, F, N], PointHudRules.Layers(E, F, "C").Select(x => x.Tint));
        // F to H have no letter layer (the font letter is drawn).
        Assert.DoesNotContain(PointHudRules.Layers(N, N, "F"), x => x.Layer.StartsWith("id-", StringComparison.Ordinal));
        Assert.All(PointHudRules.Layers(E, F, "E"), x => Assert.Contains(x.Layer, PointHudRules.AllLayers));
    }

    [Fact]
    public void Colours_come_from_the_team_pair_and_every_preset_and_custom_work()
    {
        var s = PointHudSettings.Default;
        foreach (var set in Enum.GetValues<TeamColourSet>())
        {
            var h = HudSettings.Default with { Colours = set, CustomAlly = 0x38D99A00, CustomEnemy = 0xAA22CCFF };
            var pair = h.TeamPair;
            Assert.Equal(pair.Ally | 0xFF, s.Resolve(PointSlot.HeldOurs, pair));
            Assert.Equal(pair.Ally | 0xFF, s.Resolve(PointSlot.CaptureOurs, pair));
            Assert.Equal(pair.Enemy | 0xFF, s.Resolve(PointSlot.HeldEnemy, pair));
            Assert.Equal(pair.Enemy | 0xFF, s.Resolve(PointSlot.CaptureEnemy, pair));
            Assert.Equal(0xFFFFFFFFu, s.Resolve(PointSlot.Flash, pair));
        }
        // A custom swatch with alpha 0 tints as if opaque (README).
        Assert.Equal(0x38D99AFFu, s.Resolve(PointSlot.HeldOurs, (0x38D99A00, 0)));
        // An editor override wins over the team colour, only for its slot.
        var o = s.WithOverride(PointSlot.HeldEnemy, 0x4499FFFF);
        Assert.Equal(0x4499FFFFu, o.Resolve(PointSlot.HeldEnemy, Original));
        Assert.Equal(Original.Enemy | 0xFF, o.Resolve(PointSlot.CaptureEnemy, Original));
    }

    [Fact]
    public void The_wear_mutes_the_tint_by_eighteen_percent_at_full()
    {
        var (r, g, b) = PointHudRules.Muted((1.0, 0.0, 0.0), 1f);
        double y = 0.2126;
        Assert.Equal(1.0 + (y - 1.0) * 0.18, r, 6); Assert.Equal(y * 0.18, g, 6); Assert.Equal(y * 0.18, b, 6);
        Assert.Equal((1.0, 0.0, 0.0), PointHudRules.Muted((1.0, 0.0, 0.0), 0f));
    }

    [Theory]
    [InlineData(0f, 1f, 1f)] [InlineData(25f, 1f, 1f)] [InlineData(70f, 0.6f, 0.7f)] [InlineData(500f, 0.6f, 0.7f)] [InlineData(47.5f, 0.8f, 0.85f)]
    public void Near_is_solid_and_far_is_lighter_and_smaller(float distance, float alpha, float scale)
    {
        var (a, s) = PointHudRules.DistanceFade(distance);
        Assert.Equal(alpha, a, 3); Assert.Equal(scale, s, 3);
    }

    [Fact]
    public void Point_icons_default_new_and_original_under_faithful()
    {
        Assert.Equal(PointIconMode.Auto, HudSettings.Default.PointIcons);
        Assert.True(PointHudRules.UseNew(PointIconMode.Auto, faithful: false));
        Assert.False(PointHudRules.UseNew(PointIconMode.Auto, faithful: true));
        Assert.True(PointHudRules.UseNew(PointIconMode.New, faithful: true));
        Assert.False(PointHudRules.UseNew(PointIconMode.Original, faithful: false));
    }

    [Fact]
    public void Point_icons_and_point_settings_persist_through_the_store_and_profiles()
    {
        var points = PointHudSettings.Default with { StandardScale = 1.2f, BeamIntensity = 0.5f, EdgeInset = 10f, RowVisible = false, RowX = 30f, Wear = 0.4f, BlinkSpeed = 1.5f, HeldEnemy = 0x4499FFFF };
        var s = HudSettings.Default with { PointIcons = PointIconMode.Original, Points = points };
        var store = new HudStore(s, Array.Empty<HudProfile>()).SaveProfile("mine")!;
        var back = HudStore.FromJson(store.ToJson());
        Assert.Equal(s, back.Current);
        Assert.Equal(PointIconMode.Original, back.Current.PointIcons);
        Assert.Equal(points, back.Current.Points);
        Assert.Equal(points, back.Find("MINE")!.Settings.Points);
        // The defaults write nothing extra (a fresh install keeps no file).
        Assert.True(new HudStore(HudSettings.Default, Array.Empty<HudProfile>()).IsDefault);
        Assert.Null(HudSettings.Default.Write()["pointIcons"]);
        Assert.Null(HudSettings.Default.Write()["points"]);
        // Damaged values are clamped.
        var bad = HudSettings.Read(System.Text.Json.Nodes.JsonNode.Parse("""{"pointIcons":"Banana","points":{"standardScale":9,"beamIntensity":-1,"blinkSpeed":0.01,"rowX":99999}}"""));
        Assert.Equal(PointIconMode.Auto, bad.PointIcons);
        Assert.Equal((1.5f, 0f, 0.5f, PointHudSettings.MaxRowOffset), (bad.Points.StandardScale, bad.Points.BeamIntensity, bad.Points.BlinkSpeed, bad.Points.RowX));
    }

    [Fact]
    public void Editor_defaults_are_the_approved_mockup()
    {
        var d = PointHudSettings.Default;
        Assert.Equal((1f, -12f), (d.StandardScale, d.LabelOffset));
        Assert.Equal((1f, 1f, 0.8f), (d.BeamHeight, d.BeamWidth, d.BeamIntensity));
        Assert.Equal((1f, 0f), (d.EdgeScale, d.EdgeInset));
        Assert.Equal((1f, 8f), (d.BarScale, d.BarOffset));
        Assert.Equal((0f, 0f, 1f, true), (d.RowX, d.RowY, d.RowScale, d.RowVisible));
        Assert.Equal((1f, 1f), (d.Wear, d.BlinkSpeed));
        Assert.All(PointHudSettings.ColourSlots, slot => Assert.Equal(0u, d.Override(slot)));
        Assert.Equal(d, d.Clamped());
        Assert.Equal((0.75f, 0.8f), (PointHudRules.WorldMarkerAlpha, PointHudRules.WorldWordAlpha));
    }

    [Theory]
    [InlineData(1920, 1080)] [InlineData(1280, 720)] [InlineData(2560, 1080)] [InlineData(1440, 1080)]
    public void Banner_pins_with_their_word_never_overlap_and_the_inset_moves_them_in(int w, int h)
    {
        var vs = new Vector2(w * 1080f / h, 1080f);
        var f = new PinFootprint(30f, 46f, 38f);
        var pts = Enumerable.Range(0, 5).Select(i => (new Vector2(-50f, 300f + i * 5f), false)).ToList();
        var r = new List<PointMarkerPlacement>();
        ObjectiveMarkerRules.Place(pts, vs, r, f, 24f);
        for (int i = 0; i < r.Count; i++)
        {
            Assert.True(r[i].Pinned);
            Assert.True(ObjectiveMarkerRules.InMargins(r[i].Position, vs, 24f));
            for (int j = 0; j < i; j++) Assert.False(ObjectiveMarkerRules.Overlap(r[i].Position, r[j].Position, f));
        }
        Assert.True(r[0].Position.X >= ObjectiveMarkerRules.MarginX + 24f - 0.01f);
        // The default footprint and inset are the step-4 rule exactly.
        var a = new List<PointMarkerPlacement>(); var b = new List<PointMarkerPlacement>();
        ObjectiveMarkerRules.Place(pts, vs, a); ObjectiveMarkerRules.Place(pts, vs, b, ObjectiveMarkerRules.Footprint, 0f);
        Assert.Equal(a, b);
    }
}

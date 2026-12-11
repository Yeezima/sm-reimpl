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
        Assert.Equal(("CAPTURE", PointSlot.Neutral, false, false, N, N, 0f), (l.Word, l.WordColour, l.Pulse, l.Blink, l.Cloth, l.Keeper, l.BarFill));
    }

    [Fact]
    public void Our_point_is_gold_defend_and_enemy_held_is_red_capture()
    {
        var ours = PointHudRules.Look(F, F, 1f, false, false);
        Assert.Equal(("DEFEND", PointSlot.HeldOurs, F, 0f), (ours.Word, ours.WordColour, ours.Cloth, ours.BarFill));
        var theirs = PointHudRules.Look(E, E, 1f, false, false);
        Assert.Equal(("CAPTURE", PointSlot.Neutral, E, 0f, false), (theirs.Word, theirs.WordColour, theirs.Cloth, theirs.BarFill, theirs.Pulse));
    }

    [Fact]
    public void We_are_capturing_pulses_in_our_colour_with_our_tab_and_bar()
    {
        // b8b round 4 (owner 2026-12-09, lead 52 item 23): no frame and no word blink; the whole marker pulses.
        var l = PointHudRules.Look(N, F, 0.6f, false, true);
        Assert.Equal((true, false), (l.Pulse, l.Blink));
        Assert.Equal((PointSlot.CaptureOurs, N, F, PointSlot.CaptureOurs), (l.WordColour, l.Cloth, l.Keeper, l.Bar));
        Assert.Equal(0.6f, l.BarFill, 4);
    }

    [Fact]
    public void Enemy_capturing_pulses_in_the_enemy_colour_option_a()
    {
        var l = PointHudRules.Look(N, E, 0.4f, false, true);
        Assert.Equal((true, false), (l.Pulse, l.Blink));
        Assert.Equal((PointSlot.CaptureEnemy, E, PointSlot.CaptureEnemy), (l.WordColour, l.Keeper, l.Bar));
    }

    [Fact]
    public void A_held_point_being_taken_keeps_its_owner_until_it_flips_with_the_opposing_tab_and_lost_fraction()
    {
        // Ours at 65 % hold: gold cloth, DEFEND, enemy tab, 35 % enemy bar, the whole marker pulsing (round 4).
        var l = PointHudRules.Look(F, F, 0.65f, false, true);
        Assert.Equal(("DEFEND", F, E, PointSlot.CaptureEnemy, true), (l.Word, l.Cloth, l.Keeper, l.Bar, l.Pulse));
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
        Assert.True(l.Pulse);   // b8b round 3 (owner 2026-12-08): no box while contested; the whole marker pulses instead
    }

    /// <summary>
    /// b8b round 3 (owner 2026-12-08, lead 52 items 20-22): the contested pulse has the capture flash loop's period (1 s) and never goes below 35 %; round 4 (owner 2026-12-09, item 23): a point
    /// one side is taking pulses the same way and no state draws a frame (the client has no frame draw left); every part of a NEW marker (art, word, bar) takes the pulse, the corner row does not;
    /// round 5 (lead 52 answer, item 23 for both icon sets): the ORIGINAL triangle pulses the same way while contested or taken, in the world and on the edge pins.
    /// </summary>
    [Fact]
    public void Contested_markers_pulse_without_a_box()
    {
        Assert.Equal(1f, PointHudRules.ContestPulsePeriod);
        Assert.Equal(1f, PointHudRules.ContestPulse(0), 4);
        Assert.Equal(PointHudRules.ContestPulseFloor, PointHudRules.ContestPulse(0.5), 4);
        Assert.Equal(1f, PointHudRules.ContestPulse(1.0), 4);
        Assert.Equal(0.35f, PointHudRules.ContestPulseFloor);
        for (int i = 0; i < 100; i++) Assert.InRange(PointHudRules.ContestPulse(i * 0.0137), 0.35f - 1e-4f, 1f + 1e-4f);
        var taking = PointHudRules.Look(N, F, 0.5f, false, true);
        Assert.Equal((true, false), (taking.Pulse, taking.Blink));
        Assert.Null(typeof(PointHudLook).GetProperty("Rim"));   // round 4: no frame in any state
        Assert.False(PointHudRules.Look(F, N, 1f, false, false).Pulse);
        var point = File.ReadAllText(Path.Combine(Root(), "client", "Hud", "Hud.PointHud.cs"));
        Assert.Contains("float flash = PointHudRules.MarkerOpacity(LookOf(p).Pulse, ContestPulseNow, PointBlink(p));", point);
        Assert.Contains("float blink = flash * alpha;", point);
        Assert.Contains("float pulse = look.Pulse ? ContestPulseNow : 1f, alpha = 1f, k;", point);   // classic-ui-1210 M5 re-review: the pulse goes through PulseShown (never under 35 % shown)
        Assert.Contains("PointHudRules.PulseShown(pulse, ", point);
        Assert.DoesNotContain("void Rim(", point);
        Assert.Contains("alpha *= a; k = pts.StandardScale * fade;", point);
        string row = point[point.IndexOf("if (_rowDraws.Count > 0 && neu)", StringComparison.Ordinal)..];
        Assert.DoesNotContain("ContestPulse", row[..row.IndexOf("/// <summary>b8b round 3: the contested (round 4: and capturing) pulse now", StringComparison.Ordinal)]);   // the corner row unchanged
    }

    /// <summary>
    /// b8b round 5 (owner 2026-12-09, lead 52 item 23, applied to ORIGINAL by the lead): an ORIGINAL point one side is taking pulses its whole element (1 s, 35 % floor) instead of the movie's
    /// capture flash, in the world and on the edge pins, exactly like NEW; a steady point keeps the movie's opacity. The world and pin markers share one draw (<c>DrawOriginalMarker</c>), and the
    /// word and bar of the second pass take the same look's pulse.
    /// </summary>
    [Theory]
    [InlineData(0, 1, 0.5f, false)]   // we are taking a neutral point
    [InlineData(0, 2, 0.3f, false)]   // the enemy is taking a neutral point
    [InlineData(1, 1, 0.6f, false)]   // the enemy is taking ours
    [InlineData(2, 2, 0.6f, false)]   // we are taking theirs
    [InlineData(1, 1, 1f, true)]      // contested
    public void Original_markers_pulse_while_taken_or_contested_like_new(int owner, int side, float progress, bool contested)
    {
        var look = PointHudRules.Look((PointRel)owner, (PointRel)side, progress, contested, true);
        Assert.True(look.Pulse);
        const float movieFlash = 0.8f;
        for (int i = 0; i <= 20; i++)
        {
            float pulse = PointHudRules.ContestPulse(i * 0.05);
            Assert.Equal(pulse, PointHudRules.MarkerOpacity(look.Pulse, pulse, movieFlash));
        }
        Assert.Equal(PointHudRules.ContestPulseFloor, PointHudRules.MarkerOpacity(look.Pulse, PointHudRules.ContestPulse(0.5), movieFlash), 4);
        // Steady (held, not moving): the movie's own opacity, unchanged.
        var steady = PointHudRules.Look((PointRel)owner, (PointRel)side, progress, false, false);
        Assert.False(steady.Pulse);
        Assert.Equal(movieFlash, PointHudRules.MarkerOpacity(steady.Pulse, PointHudRules.ContestPulse(0.5), movieFlash));
        // One draw for both places: the world (distance alpha) and the edge pin (1).
        var point = File.ReadAllText(Path.Combine(Root(), "client", "Hud", "Hud.PointHud.cs"));
        Assert.Contains("DrawOriginalMarker(p, pos, pts.StandardScale * fade, alpha);", point);
        Assert.Contains("else DrawOriginalMarker(p, pos, ObjectiveMarkerRules.MarkerScale * pts.EdgeScale, 1f);", point);
        Assert.Contains("PointEmblem(p, pos, 46f * k, blink);", point);
    }

    [Fact]
    public void Contested_from_nothing_stays_white_and_pulses()
    {
        var l = PointHudRules.Look(N, N, 0f, true, false);
        Assert.Equal((PointSlot.Neutral, true), (l.WordColour, l.Pulse));
    }

    [Theory]
    [InlineData(0, 1, 0.003f, 0f)] [InlineData(0, 1, 0.5f, 0.5f)] [InlineData(1, 1, 1f, 0f)] [InlineData(1, 1, 0.997f, 0f)] [InlineData(1, 1, 0.2f, 0.8f)] [InlineData(0, 0, 0.5f, 0f)]
    public void The_bar_shows_progress_or_lost_hold_and_hides_at_four_thousandths(int owner, int side, float progress, float fill)
        => Assert.Equal(fill, PointHudRules.Bar((PointRel)owner, (PointRel)side, progress).Fill, 4);

    [Fact]
    public void A_paused_partial_capture_keeps_tab_and_bar_without_blinking()
    {
        var l = PointHudRules.Look(N, F, 0.6f, false, false);
        Assert.Equal((false, false, F, PointSlot.Neutral), (l.Blink, l.Pulse, l.Keeper, l.WordColour));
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
    public void The_wear_mutes_the_tint_by_six_percent_at_full()
    {
        var (r, g, b) = PointHudRules.Muted((1.0, 0.0, 0.0), 1f);
        double y = 0.2126;
        Assert.Equal(1.0 + (y - 1.0) * 0.06, r, 6); Assert.Equal(y * 0.06, g, 6); Assert.Equal(y * 0.06, b, 6);
        Assert.Equal((1.0, 0.0, 0.0), PointHudRules.Muted((1.0, 0.0, 0.0), 0f));
    }

    /// <summary>Bug batch 10 (owner 2026-12-09, "Always show through cover"): far points keep their opacity (only their size falls), so a point beyond cover reads at any distance.</summary>
    [Theory]
    [InlineData(0f, 1f)] [InlineData(25f, 1f)] [InlineData(70f, 0.7f)] [InlineData(500f, 0.7f)] [InlineData(47.5f, 0.85f)] [InlineData(1000f, 0.7f)] [InlineData(float.PositiveInfinity, 1f)]
    public void Near_is_full_size_and_far_is_smaller_at_full_opacity(float distance, float scale)
    {
        var (a, s) = PointHudRules.DistanceFade(distance);
        Assert.Equal(1f, a, 3); Assert.Equal(scale, s, 3);
    }

    /// <summary><c>--old-point-fade</c>: plate 2's far opacity as before bug batch 10 (60 % from 70 m, linear from 25 m).</summary>
    [Theory]
    [InlineData(0f, 1f, 1f)] [InlineData(25f, 1f, 1f)] [InlineData(70f, 0.6f, 0.7f)] [InlineData(500f, 0.6f, 0.7f)] [InlineData(47.5f, 0.8f, 0.85f)]
    public void The_old_fade_is_lighter_far_away(float distance, float alpha, float scale)
    {
        var (a, s) = PointHudRules.DistanceFade(distance, oldFade: true);
        Assert.Equal(alpha, a, 3); Assert.Equal(scale, s, 3);
    }

    /// <summary>
    /// Bug batch 10: nothing in the point HUD's world pass drops a point by line of sight or distance: the in-world place is skipped only behind the camera or far off the screen, every
    /// DistanceFade call passes the restore switch, and the fade's opacity is the only distance factor (source pins).
    /// </summary>
    [Fact]
    public void The_world_markers_have_no_cover_or_distance_cut()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root)!;
        string hud = File.ReadAllText(Path.Combine(root, "client", "Hud", "Hud.PointHud.cs"));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(hud, @"PointHudRules\.DistanceFade\(p\.ViewDistance > 0f \? p\.ViewDistance : p\.Distance, OldPointFade\)").Count);
        Assert.Contains("if (inWorld && (p.Behind || !float.IsFinite(p.Screen.X))) continue;", hud);
        foreach (var word in new[] { "IntersectRay", "RayQuery", "Occlu", "LineOfSight", "PickupMarkRules" }) Assert.DoesNotContain(word, hud);
    }

    [Fact]
    public void Point_icons_default_new_and_original_under_faithful()
    {
        Assert.Equal(PointIconMode.Auto, HudSettings.Default.PointIcons);
        Assert.True(PointHudRules.UseNew(PointIconMode.Auto, faithful: false));
        Assert.False(PointHudRules.UseNew(PointIconMode.Auto, faithful: true));
        Assert.False(PointHudRules.UseNew(PointIconMode.New, faithful: true));   // lead decision M2: faithful is always ORIGINAL
        Assert.True(PointHudRules.UseNew(PointIconMode.New, faithful: false));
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
        Assert.Equal((1f, 24f), (d.EdgeScale, d.EdgeInset));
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

    [Fact]
    public void Faithful_gate_reads_the_content_profile()
    {
        Assert.True(PointHudRules.Faithful(SmSim.ContentExtras.None));
        Assert.False(PointHudRules.Faithful(SmSim.ContentExtras.Orks));
        foreach (var mode in new[] { PointIconMode.Auto, PointIconMode.New, PointIconMode.Original })
            Assert.False(PointHudRules.UseNew(mode, PointHudRules.Faithful(SmSim.ContentExtras.None)));
    }

    /// <summary>
    /// Review M1: every place that decides the point icons passes the run's or match's content profile, never the build's default (which is extended on the usual build, so a faithful run showed NEW).
    /// The Options row, the HUD editor's sample, the edit view's two openers and the match HUD are read as source (the client's Godot code cannot be loaded in a test).
    /// </summary>
    [Fact]
    public void Point_icon_gate_is_wired_to_the_run_content_not_the_build_default()
    {
        string Read(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));
        var options = Read("client/FrontEnd/OptionsView.cs");
        int row = options.IndexOf("\"Point icons\"", StringComparison.Ordinal);
        Assert.True(row > 0);
        var around = options.Substring(Math.Max(0, row - 900), 1500);
        Assert.Contains("PointHudRules.Faithful(_services.Content)", around);
        Assert.DoesNotContain("ContentProfiles.Default", around);
        Assert.Contains("SetDisabled(true)", around);   // M2: the row is locked under faithful
        var edit = Read("client/FrontEnd/HudEditView.cs");
        Assert.Contains("PointsFaithful = PointHudRules.Faithful(content)", edit);
        Assert.DoesNotContain("Content = ContentProfiles.Default", edit);
        Assert.Contains("_services.Content);", Read("client/FrontEnd/OptionsView.Hud.cs"));
        Assert.Contains("PointsFaithful ?? PointHudRules.Faithful(Content)", Read("client/Hud/Hud.PointHud.cs"));
    }

    /// <summary>
    /// B8-HUD1 (review L5 follow-up): the ORIGINAL corner row's triangles take the HUD editor's held-colour overrides: the gold "Held: ours", the red "Held: enemy", each alone or both; with both at
    /// TEAM no recolour at all (the movie's own colours, as before). Wiring: the score panel records the row instead of drawing it, the row is drawn in its own segment SegRow (after the panels, before
    /// the markers), and that segment's material comes from <see cref="PointHudRules.RowRecolour"/> or is cleared.
    /// </summary>
    [Fact]
    public void Original_corner_row_follows_the_held_colour_overrides()
    {
        var s = PointHudSettings.Default;
        Assert.Null(PointHudRules.RowRecolour(s));
        const uint blue = 0x2E7DFFFF;
        var enemyBlue = PointHudRules.RowRecolour(s.WithOverride(PointSlot.HeldEnemy, blue));
        Assert.Equal(new HeldRecolour(false, 0, true, blue), enemyBlue);
        var oursCyan = PointHudRules.RowRecolour(s.WithOverride(PointSlot.HeldOurs, 0x00FFFFFF));
        Assert.Equal(new HeldRecolour(true, 0x00FFFFFF, false, 0), oursCyan);
        var both = PointHudRules.RowRecolour(s.WithOverride(PointSlot.HeldOurs, 0x00FFFFFF).WithOverride(PointSlot.HeldEnemy, blue));
        Assert.Equal(new HeldRecolour(true, 0x00FFFFFF, true, blue), both);
        // Other slots (capture, flash) do not touch the row: the triangles show held states only.
        Assert.Null(PointHudRules.RowRecolour(s.WithOverride(PointSlot.CaptureOurs, blue)));

        string Read(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));
        var fidelity = Read("client/Hud/Hud.Fidelity.cs");
        int rowAt = fidelity.IndexOf("bool banners = PointIconsNew && OldPointRow;", StringComparison.Ordinal);
        Assert.True(rowAt > 0);
        var rowCode = fidelity.Substring(rowAt, fidelity.IndexOf("_lastScorePanel = probe with", rowAt, StringComparison.Ordinal) - rowAt);
        Assert.Contains("_rowOriginal.Add(", rowCode);
        Assert.DoesNotContain("DrawWalk(", rowCode);   // no longer drawn in the panels' segment
        var hud = Read("client/Hud.cs");
        int seg = hud.IndexOf("Seg(SegRow);", StringComparison.Ordinal);
        Assert.True(seg > hud.IndexOf("Seg(SegPanels);", StringComparison.Ordinal) && seg < hud.IndexOf("Seg(SegMarkers);", StringComparison.Ordinal));
        Assert.Contains("DrawOriginalRow();", hud.Substring(seg, 120));
        var options = Read("client/Hud/Hud.Options.cs");
        Assert.Contains("if (RowColours(o) is { } row)", options);   // classic-ui-1210 M5 re-review R1: RowColours = these overrides under ORIGINAL icons; under NEW the team set too
        Assert.Contains("var held = PointHudRules.RowRecolour(o.Points);", options);
        Assert.Contains("_segNodes[SegRow].Material = _rowRecolour;", options);
        Assert.Contains("else _segNodes[SegRow].Material = null;", options);
        // b8b (the stills of aa72f76ac showed the override missing): the row's glow is added art drawn in the add layer, so the replay marks its added pieces (vertex alpha 0.25) and the
        // add layer's shader recolours those with the row's override colours; the add layer leaves its plain material only when the set is ORIGINAL and no override is set.
        var point = File.ReadAllText(Path.Combine(Root(), "client", "Hud", "Hud.PointHud.cs"));
        string replay = point[point.IndexOf("void DrawOriginalRow()", StringComparison.Ordinal)..];
        replay = replay[..replay.IndexOf("EndPart();", StringComparison.Ordinal)];
        Assert.Contains("_rowMarkDraw = _segNodes is not null && RowColours(_opt) is not null;", replay);   // round 2 (review L1): never on --old-hud-redraw
        Assert.True(replay.IndexOf("_rowMarkDraw = _segNodes", StringComparison.Ordinal) < replay.IndexOf("DrawWalk(", StringComparison.Ordinal));
        Assert.Contains("_rowMarkDraw = false;", replay[replay.IndexOf("DrawWalk(", StringComparison.Ordinal)..]);
        var movie = File.ReadAllText(Path.Combine(Root(), "client", "Hud", "Hud.Movie.cs"));
        Assert.Contains("if (_rowMarkDraw) addMod.A = 0.25f;", movie);
        Assert.Contains("if (original && rowAdd is null) _addLayer.Material = _addPlain;", options);
        Assert.Contains("_addRecolour.SetShaderParameter(\"row_enemy_on\", rowAdd is { EnemyOn: true });", options);
        Assert.Contains("marked = COLOR.a < 0.1875 ? 3.0 : COLOR.a < 0.375 ? 2.0 : COLOR.a < 0.75 ? 1.0 : 0.0;", options);
        // b8b round 2 (review F1): the point markers' added pieces (the ORIGINAL eagle and star) take the markers' colours while an override is set: their own mark (0.125) in the markers'
        // block, the marker_* uniforms copied from the markers' segment material; the team mark and the row mark keep their meanings; none of it on the --old-hud-redraw path.
        Assert.Contains("else if (_markerMarkDraw) addMod.A = 0.125f;", movie);
        Assert.True(movie.IndexOf("if (_rowMarkDraw) addMod.A = 0.25f;", StringComparison.Ordinal) < movie.IndexOf("else if (_markerMarkDraw)", StringComparison.Ordinal)
            && movie.IndexOf("else if (_markerMarkDraw)", StringComparison.Ordinal) < movie.IndexOf("else if (_recolourDraw) addMod.A = 0.5f;", StringComparison.Ordinal));
        Assert.Contains("_markerMarkDraw = _segNodes is not null && PointHudRules.RowRecolour(_opt.Points) is not null;", options);
        Assert.Contains("_recolourDraw = _segNodes is not null && _opt.Colours != TeamColourSet.Original;", options);
        Assert.Contains("void EndRecolour() { _recolourDraw = false; _markerMarkDraw = false; }", options);
        Assert.Contains("BeginMarkerRecolour(); DrawObjectives(vs); EndRecolour();", hud);
        foreach (var name in new[] { "ally_on", "enemy_on", "enemy_rotate", "ally", "enemy" })
            Assert.Contains($"_addRecolour.SetShaderParameter(\"marker_{name}\", mr.GetShaderParameter(\"{name}\"));", options);
    }

    /// <summary>
    /// B8-HUD2 (lead 51 review L4, low risk B): the NEW banners' worker task can no longer be inside Godot's image code while the engine shuts down. Code-path proof (the client's Godot code cannot
    /// run in a test): the HUD's <c>_ExitTree</c> calls <c>PointBanners.Settle</c>, which asks the build to stop and waits for it with a time limit; the worker checks the stop request before every
    /// layer's SVG parse and every layer's wear pass, and a stopped build is neither a failure nor kept (the next draw starts a new one).
    /// </summary>
    [Fact]
    public void Banner_build_is_stopped_and_awaited_when_a_hud_leaves_the_tree()
    {
        string Read(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));
        var movie = Read("client/Hud/Hud.Movie.cs");
        int exit = movie.IndexOf("public override void _ExitTree()", StringComparison.Ordinal);
        Assert.True(exit > 0);
        Assert.Contains("PointBanners.Settle();", movie.Substring(exit, 300));
        var banners = Read("client/Hud/PointBanners.cs");
        Assert.Contains("static volatile bool _cancel;", banners);
        int settle = banners.IndexOf("public static bool Settle()", StringComparison.Ordinal);
        var settleBody = banners.Substring(settle, banners.IndexOf("public static Dictionary<string, Texture2D>? Textures", settle, StringComparison.Ordinal) - settle);
        Assert.Contains("_cancel = true;", settleBody);
        Assert.Contains("task.Wait(SettleTimeoutMs)", settleBody);
        Assert.DoesNotContain("_pending = null", settleBody);   // b8b (review L2): a build that had already finished is kept for Textures
        int textures = banners.IndexOf("public static Dictionary<string, Texture2D>? Textures", StringComparison.Ordinal);
        var texturesBody = banners[textures..banners.IndexOf("static (int Step, Dictionary<string, Image> Images)? Build(int step)", StringComparison.Ordinal)];
        int clear = texturesBody.IndexOf("_cancel = false;", StringComparison.Ordinal);
        Assert.True(clear > 0 && clear < texturesBody.IndexOf("Task.Run(", StringComparison.Ordinal), "a stop request left by a timed-out Settle is cleared before a new build starts (b8b, review L1)");
        int build = banners.IndexOf("static (int Step, Dictionary<string, Image> Images)? Build(int step)", StringComparison.Ordinal);
        int load = banners.IndexOf("static bool Load()", StringComparison.Ordinal);
        int lift = banners.IndexOf("public static void LiftMask", StringComparison.Ordinal);
        var buildBody = banners[build..load];
        var loadBody = banners[load..lift];
        Assert.Contains("if (_cancel) return null;", buildBody);
        Assert.Contains("if (_cancel) return false;", loadBody);
        Assert.True(loadBody.IndexOf("if (_cancel) return false;", StringComparison.Ordinal) < loadBody.IndexOf("LoadSvgFromString", StringComparison.Ordinal), "the stop is checked before each SVG parse");
        Assert.Contains("public const int SettleTimeoutMs = 3000;", banners);
    }

    [Fact]
    public void Vivid_lifts_team_colours_toward_the_original_triangles()
    {
        static (double R, double G, double B) Rgb(uint c) => (((c >> 24) & 0xFF) / 255.0, ((c >> 16) & 0xFF) / 255.0, ((c >> 8) & 0xFF) / 255.0);
        static (double S, double V) Sv((double R, double G, double B) c) { double mx = Math.Max(c.R, Math.Max(c.G, c.B)), mn = Math.Min(c.R, Math.Min(c.G, c.B)); return (mx <= 0 ? 0 : (mx - mn) / mx, mx); }
        foreach (TeamColourSet set in Enum.GetValues<TeamColourSet>())
        {
            if (set == TeamColourSet.Custom) continue;
            var pair = TeamColours.Of(set);
            foreach (var c in new[] { pair.Ally, pair.Enemy })
            {
                var before = Sv(Rgb(c));
                var after = Sv(PointHudRules.Vivid(Rgb(c)));
                Assert.True(after.V >= Math.Min(1.0, before.V) - 1e-9 && after.V >= PointHudRules.VividValue - 1e-9, $"{set}: value {after.V:F3}");
                Assert.True(after.S >= before.S - 1e-9, $"{set}: saturation {after.S:F3} < {before.S:F3}");
            }
        }
        // The hue stays: pure red stays red.
        var red = PointHudRules.Vivid((0.8, 0.0, 0.0));
        Assert.Equal((0.95, 0.0, 0.0), (Math.Round(red.R, 3), red.G, red.B));
        // Grey only brightens.
        var grey = PointHudRules.Vivid((0.5, 0.5, 0.5));
        Assert.Equal(grey.R, grey.G, 6); Assert.Equal(grey.G, grey.B, 6);
    }

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx");
    }
}

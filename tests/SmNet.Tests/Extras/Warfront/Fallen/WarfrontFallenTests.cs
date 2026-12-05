using SmClient.Extras.Warfront.Fallen;
using SmClient.Looks;
using SmSim.Extras.Warfront;
using SmSim.Extras.Warfront.Campaign;

namespace SmNet.Tests.Extras.Warfront.Fallen;

/// <summary>
/// Death screen redesign M5 (lead 43; owner-approved 2026-12-01): Warfront's fallen screen. The six rows per phase and battle kind, the footer, the layout inside the Classic frame at the plan's sizes with no overlaps,
/// the fade rule (before the landing-zone return; none for a revive in place) and the source boundary (the core never names Warfront; the hook lines are marked).
/// </summary>
public class WarfrontFallenTests
{
    static float Estimate(string text, int level) => DeathScreenLayoutTests.Estimate(text, level);

    static WarfrontFallenInputs Sample(WarfrontDownPhase phase, WarfrontFallenBattle? battle = null) => new()
    {
        Phase = phase,
        SecondsLeft = phase == WarfrontDownPhase.Downed ? 17.4f : 46.2f,
        Aid = new WarfrontFallenAid("Brother Castor", 13.6f),
        SquadStanding = 3, SquadDown = 1,
        Brothers = [new("Varro", true), new("Tiberon", false)],
        Battle = battle ?? new WarfrontFallenBattle(WarfrontTargetKind.Node, 1, 3, true, 0, 0),
        WatchName = "Brother Castor",
    };

    static string Value(WarfrontFallenRow row) => string.Join("  ", row.Segments.Select(s => s.Text));

    [Fact]
    public void The_six_rows_come_in_the_approved_order_with_their_values()
    {
        var rows = WarfrontFallenModel.Rows(Sample(WarfrontDownPhase.Downed));
        Assert.Equal(["NEAREST AID", "SQUAD", "BROTHERS", "BATTLE", "IF ALL FALL", "KEPT"], rows.Select(r => r.Caption));
        Assert.Equal("BROTHER CASTOR  14 M", Value(rows[0]));
        Assert.Equal("3 STAND  1 DOWN", Value(rows[1]));
        Assert.Equal("VARRO STANDING  TIBERON FALLEN", Value(rows[2]));
        Assert.Equal("LANE B  NODE 3", Value(rows[3]));
        Assert.Equal("THE FRONT FALLS BACK", Value(rows[4]));
        Assert.Equal(WarfrontFallenTone.Warn, rows[4].Segments.Single().Tone);
        Assert.Equal("XP AND RETAINERS ARE KEPT", Value(rows[5]));
        Assert.Equal(WarfrontFallenTone.Gold, rows[5].Segments.Single().Tone);
        // The same rows while spectating (the owner approved one panel for both phases).
        Assert.Equal(rows.Select(Value), WarfrontFallenModel.Rows(Sample(WarfrontDownPhase.Spectator)).Select(Value));
    }

    [Theory]
    [InlineData(WarfrontTargetKind.Node, 0, 2, true, 0, 0, "LANE A  NODE 2", "THE FRONT FALLS BACK")]
    [InlineData(WarfrontTargetKind.Node, 2, 1, true, 0, 0, "LANE C  NODE 1", "THE FRONT FALLS BACK")]   // advanced before: a loss at node 1 is a breakthrough, the front falls back
    [InlineData(WarfrontTargetKind.Node, 2, 1, false, 0, 0, "LANE C  NODE 1", "BACK TO THE THUNDERHAWK")]   // the floor: never advanced, a loss cannot push it below node 1
    [InlineData(WarfrontTargetKind.Hq, -1, 0, false, 3, 5, "HQ DEFENSE  WAVE 3/5", "THE CAMPAIGN ENDS")]
    [InlineData(WarfrontTargetKind.Hq, -1, 0, false, 0, 0, "HQ DEFENSE", "THE CAMPAIGN ENDS")]
    [InlineData(WarfrontTargetKind.Fortress, 1, 4, true, 0, 0, "LANE B  ORK FORTRESS", "THE LANE FALLS BACK")]
    public void The_battle_and_the_cost_of_a_wipe_follow_the_battle_kind(WarfrontTargetKind kind, int lane, int front, bool advanced, int wave, int waves, string battle, string cost)
    {
        var rows = WarfrontFallenModel.Rows(Sample(WarfrontDownPhase.Downed, new WarfrontFallenBattle(kind, lane, front, advanced, wave, waves)));
        Assert.Equal(battle, Value(rows[3]));
        Assert.Equal(cost, Value(rows[4]));
    }

    [Fact]
    public void A_chaos_run_names_its_stronghold_and_an_unknown_battle_says_in_battle()
    {
        var chaos = WarfrontFallenModel.Battle(new WarfrontFallenBattle(WarfrontTargetKind.Fortress, 0, 4, true, 0, 0, "CHAOS STRONGHOLD"));
        Assert.Equal(["LANE A", "CHAOS STRONGHOLD"], chaos.Select(s => s.Text));
        Assert.Equal(["IN BATTLE"], WarfrontFallenModel.Battle(null).Select(s => s.Text));
        Assert.Equal(WarfrontFallenModel.FrontFallsBack, WarfrontFallenModel.WipeCost(null));
    }

    [Fact]
    public void The_squad_and_brothers_rows_say_none_plainly()
    {
        var alone = Sample(WarfrontDownPhase.Downed) with { Aid = null, SquadStanding = 0, SquadDown = 0, SquadOut = 0, Brothers = [] };
        var rows = WarfrontFallenModel.Rows(alone);
        Assert.Equal("NOBODY STANDS", Value(rows[0]));
        Assert.Equal("NO RETAINERS", Value(rows[1]));
        Assert.Equal("NONE", Value(rows[2]));
        Assert.Equal("0 STAND  2 DOWN  1 OUT", Value(WarfrontFallenModel.Rows(alone with { SquadDown = 2, SquadOut = 1 })[1]));
        Assert.Equal("2 STAND  3 OUT", Value(WarfrontFallenModel.Rows(alone with { SquadStanding = 2, SquadOut = 3 })[1]));
    }

    [Fact]
    public void The_nearest_aid_is_the_nearest_standing_helper_in_flat_metres()
    {
        var aid = WarfrontFallenModel.NearestAid(0f, 0f, [("A", 3f, 4f, false), ("B", 6f, 8f, true), ("C", 0f, 12f, true)]);
        Assert.Equal("B", aid!.Value.Name);
        Assert.Equal(10f, aid.Value.Metres, 3);
        Assert.Null(WarfrontFallenModel.NearestAid(0f, 0f, [("A", 1f, 1f, false)]));
        Assert.Equal("1 M", WarfrontFallenModel.Metres(0.2f));
    }

    [Fact]
    public void The_centre_and_the_footer_change_with_the_phase()
    {
        Assert.Equal("REVIVE WINDOW 0:18", WarfrontFallenModel.Countdown(WarfrontDownPhase.Downed, 17.4f));
        Assert.Equal("BACK IN THE FIGHT IN 0:47", WarfrontFallenModel.Countdown(WarfrontDownPhase.Spectator, 46.2f));
        Assert.Equal("BACK IN THE FIGHT IN 1:00", WarfrontFallenModel.Countdown(WarfrontDownPhase.Spectator, 60f));
        Assert.Equal("", WarfrontFallenModel.Countdown(WarfrontDownPhase.None, 3f));
        Assert.Equal("FALLEN", WarfrontFallenModel.Title);

        var downed = WarfrontFallenModel.Hints(Sample(WarfrontDownPhase.Downed));
        Assert.Equal([new DeathHint("", "A BROTHER CAN REVIVE YOU")], downed);
        var watching = WarfrontFallenModel.Hints(Sample(WarfrontDownPhase.Spectator));
        Assert.Equal([new DeathHint("", "WATCHING", "BROTHER CASTOR"), new DeathHint("F", "NEXT VIEW")], watching);
        Assert.Equal("THE SQUAD", WarfrontFallenModel.Hints(Sample(WarfrontDownPhase.Spectator) with { WatchName = "" })[0].Value);
        Assert.Empty(WarfrontFallenModel.Hints(Sample(WarfrontDownPhase.None)));
        Assert.False(WarfrontFallenModel.Shows(WarfrontDownPhase.None));
    }

    // ---- the layout ----

    static readonly (int W, int H)[] Sizes = [(1280, 720), (1920, 1080), (2560, 1440), (2560, 1080), (3440, 1440), (1920, 1200), (1440, 1080)];

    static IEnumerable<(string Name, WarfrontFallenInputs Input)> LayoutCases()
    {
        const string longName = "XxGRIMDARK WARMASTER OF THE EYExX";
        string wide = new('W', 32);
        foreach (var phase in new[] { WarfrontDownPhase.Downed, WarfrontDownPhase.Spectator })
        {
            yield return ($"{phase}/sample", Sample(phase));
            yield return ($"{phase}/alone", Sample(phase) with { Aid = null, SquadStanding = 0, SquadDown = 0, Brothers = [] });
            yield return ($"{phase}/hq", Sample(phase, new WarfrontFallenBattle(WarfrontTargetKind.Hq, -1, 0, false, 4, 5)));
            yield return ($"{phase}/fortress", Sample(phase, new WarfrontFallenBattle(WarfrontTargetKind.Fortress, 2, 4, true, 0, 0, "CHAOS STRONGHOLD")));
            yield return ($"{phase}/long", Sample(phase) with
            {
                Aid = new WarfrontFallenAid(longName, 148f), SquadStanding = 12, SquadDown = 4, SquadOut = 8,
                Brothers = [new(longName, true), new(longName, false), new(longName, true)], WatchName = longName,
            });
            yield return ($"{phase}/wide", Sample(phase) with
            {
                Aid = new WarfrontFallenAid(wide, 148f), Brothers = [new(wide, true), new(wide, false), new(wide, true)], WatchName = wide,
            });
        }
    }

    static DeathScreenLayoutResult Frame(float vw, float vh, WarfrontFallenInputs input, out List<WarfrontFallenItem> items)
    {
        var rows = WarfrontFallenModel.Rows(input);
        var (laid, height) = WarfrontFallenLayout.Compute(rows, DeathScreenLayout.PanelWidth - 2f * DeathScreenLayout.SidePad, Estimate);
        var r = DeathScreenLayout.Compute(vw, vh, new DeathScreenInputs
        {
            Title = WarfrontFallenModel.Title, Countdown = WarfrontFallenModel.Countdown(input.Phase, input.SecondsLeft), Hints = WarfrontFallenModel.Hints(input), CustomBodyHeight = height,
        }, Estimate);
        var body = r.Of(DeathItemKind.CustomBody).Single().Box;
        items = laid.Select(i => i with { Box = new DeathBox(body.X0 + i.Box.X0, body.Y0 + i.Box.Y0, body.X0 + i.Box.X1, body.Y0 + i.Box.Y1) }).ToList();
        return r;
    }

    [Fact]
    public void Nothing_overlaps_inside_the_classic_frame_at_the_plans_sizes()
    {
        var failures = new List<string>();
        int layouts = 0;
        foreach (var (w, h) in Sizes)
        {
            var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
            float textScale = DeathScreenLayout.TextScale(w, h);
            foreach (var (name, input) in LayoutCases())
            {
                layouts++;
                string tag = $"{w}x{h} {name}";
                void Fail(string what) { if (failures.Count < 40) failures.Add($"{tag}: {what}"); }
                var r = Frame(vw, vh, input, out var rows);
                var body = r.Of(DeathItemKind.CustomBody).Single().Box;
                // The rows: inside the custom body, a table size not under 12 window pixels, no two sharing area; every caption present once.
                foreach (var i in rows)
                {
                    if (!i.Box.Inside(body)) Fail($"row piece '{i.Text}' {i.Box} outside the body {body}");
                    if (!DeathScreenLayout.Levels.Contains(i.Level) || i.Level * textScale < 12f - 1e-3f) Fail($"row piece '{i.Text}' level {i.Level}");
                }
                for (int a = 0; a < rows.Count; a++)
                    for (int b = a + 1; b < rows.Count; b++)
                        if (rows[a].Box.Near(rows[b].Box)) Fail($"'{rows[a].Text}' {rows[a].Box} overlaps '{rows[b].Text}' {rows[b].Box}");
                if (rows.Count(i => i.Caption) != 6) Fail($"{rows.Count(i => i.Caption)} captions");
                // The footer and the frame's other pieces against the rows and each other.
                var panelItems = r.Items.Where(i => i.Kind is not (DeathItemKind.Title or DeathItemKind.Countdown or DeathItemKind.CustomBody)).ToList();
                foreach (var p in panelItems)
                {
                    if (!p.Box.Inside(r.PanelInterior)) Fail($"{p.Kind} '{p.Text}' outside the interior");
                    if (p.Box.Near(body)) Fail($"{p.Kind} '{p.Text}' {p.Box} reaches into the body {body}");
                }
                for (int a = 0; a < panelItems.Count; a++)
                    for (int b = a + 1; b < panelItems.Count; b++)
                        if (panelItems[a].Box.Near(panelItems[b].Box)) Fail($"{panelItems[a].Kind} overlaps {panelItems[b].Kind}");
                // The zones: the panel, the title and the countdown clear of each other and of the HUD's bar, feed and score box; the panel at least 100 above the score box at 16:9 (24 at any size).
                var zones = new List<(string, DeathBox)> { ("vitals bar", r.VitalsBar), ("feed", r.Feed), ("score box", r.ScoreBox), ("panel", r.Panel) };
                zones.AddRange(r.Items.Where(i => i.Kind is DeathItemKind.Title or DeathItemKind.Countdown).Select(i => (i.Kind.ToString(), i.Box)));
                for (int a = 0; a < zones.Count; a++)
                {
                    if (!zones[a].Item2.Inside(r.Virtual)) Fail($"{zones[a].Item1} outside the window");
                    for (int b = Math.Max(a + 1, 3); b < zones.Count; b++)
                        if (zones[a].Item2.Near(zones[b].Item2, 8f - 1e-3f)) Fail($"{zones[a].Item1} {zones[a].Item2} within 8 of {zones[b].Item1} {zones[b].Item2}");
                }
                float gap = r.ScoreBox.Y0 - r.Panel.Y1;
                if (gap < (vw / vh >= 16f / 9f - 0.01f ? 100f : 24f)) Fail($"panel bottom {r.Panel.Y1:F0} only {gap:F0} above the score box");
                if (r.Panel.Near(r.CentreBox)) Fail("the panel reaches the centre box");
                if (Math.Abs(r.Panel.W - DeathScreenLayout.PanelWidth) > 0.01f || Math.Abs(r.Panel.Y0 - DeathScreenLayout.PanelTop) > 0.01f) Fail($"panel {r.Panel} not the Classic frame's place and width");
            }
        }
        Assert.True(layouts > 0);
        Assert.True(failures.Count == 0, $"{failures.Count} problems in {layouts} layouts:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void The_sample_panel_is_about_408_by_420_at_1080()
    {
        var r = Frame(1920f, 1080f, Sample(WarfrontDownPhase.Spectator), out var rows);
        Assert.Equal(new DeathBox(96f, 200f, 504f, r.Panel.Y1), r.Panel);
        Assert.InRange(r.Panel.H, 400f, 440f);
        Assert.Equal(6, rows.Count(i => i.Caption));
        Assert.All(rows, i => Assert.Equal(DeathScreenLayout.Small, i.Level));
        // The same title and countdown places as Classic's SLAIN.
        Assert.Equal(new DeathBox(760f, 205f, 1160f, 250f), r.Of(DeathItemKind.Title).Single().Box);
        Assert.Equal("BACK IN THE FIGHT IN 0:47", r.Of(DeathItemKind.Countdown).Single().Text);
        Assert.Equal("F", r.Of(DeathItemKind.KeyCap).Single().Text);
        Assert.Equal("BROTHER CASTOR", r.Of(DeathItemKind.HintValue).Single().Text);
        // Downed: one hint, no key cap, a shorter panel.
        var d = Frame(1920f, 1080f, Sample(WarfrontDownPhase.Downed), out _);
        Assert.Empty(d.Of(DeathItemKind.KeyCap));
        Assert.True(d.Panel.H < r.Panel.H);
    }

    [Fact]
    public void Three_long_brothers_take_a_line_each_and_nothing_is_cut()
    {
        const string longName = "XxGRIMDARK WARMASTER OF THE EYExX";
        var input = Sample(WarfrontDownPhase.Downed) with { Brothers = [new(longName, true), new(longName, false), new(longName, true)] };
        var (items, _) = WarfrontFallenLayout.Compute(WarfrontFallenModel.Rows(input), 348f, Estimate);
        var brothers = items.Where(i => i.Row == 2 && !i.Caption).ToList();
        Assert.Equal(3, brothers.Count);
        Assert.Equal(3, brothers.Select(b => b.Box.Y0).Distinct().Count());
        Assert.All(brothers, b => Assert.StartsWith(longName.ToUpperInvariant(), b.Text));
    }

    // ---- the fade: before the landing-zone return, none for a revive in place ----

    /// <summary>Runs <see cref="DeathFadeRules"/> fed by <see cref="WarfrontFallenModel.FadeStep"/> through a timeline at 60 frames a second; returns (time, alpha) per frame.</summary>
    static List<(float T, float Alpha, WarfrontDownPhase Phase, bool Alive)> Run(bool on, params (WarfrontDownPhase Phase, float Seconds, bool Alive)[] spans)
    {
        var rules = new DeathFadeRules();
        var trace = new List<(float, float, WarfrontDownPhase, bool)>();
        const float dt = 1f / 60f;
        float t = 0f;
        foreach (var (phase, seconds, alive) in spans)
            for (float s = 0f; s < seconds - 1e-4f; s += dt, t += dt)
            {
                float left = phase == WarfrontDownPhase.None ? 0f : MathF.Max(0f, seconds - s - dt);   // the phase's seconds left, as DownSecondsAt runs them on
                var (enabled, dead, l) = WarfrontFallenModel.FadeStep(on, alive, phase, left);
                trace.Add((t, rules.Step(enabled, dead, l, dt), phase, alive));
            }
        return trace;
    }

    [Fact]
    public void A_revive_in_place_never_fades()
    {
        var trace = Run(true, (WarfrontDownPhase.Downed, 9f, false), (WarfrontDownPhase.None, 3f, true));
        Assert.All(trace, f => Assert.Equal(0f, f.Alpha));
        // Revived in the window's last moment, too.
        Assert.All(Run(true, (WarfrontDownPhase.Downed, 25f, false), (WarfrontDownPhase.None, 2f, true)), f => Assert.Equal(0f, f.Alpha));
    }

    [Fact]
    public void The_return_at_the_landing_zone_fades_out_over_2_s_is_black_at_the_return_and_fades_in_over_1_s()
    {
        var trace = Run(true, (WarfrontDownPhase.Downed, 25f, false), (WarfrontDownPhase.Spectator, 60f, false), (WarfrontDownPhase.None, 2f, true));
        float returnAt = trace.First(f => f.Alive && f.Phase == WarfrontDownPhase.None).T;
        Assert.All(trace.Where(f => f.Phase == WarfrontDownPhase.Downed), f => Assert.Equal(0f, f.Alpha));
        Assert.All(trace.Where(f => f.T < returnAt - 2.1f), f => Assert.Equal(0f, f.Alpha));
        var mid = trace.First(f => f.T >= returnAt - 1f);
        Assert.InRange(mid.Alpha, 0.4f, 0.6f);
        var lastDead = trace.Last(f => !f.Alive);
        Assert.True(lastDead.Alpha >= 0.999f, $"black at the return: {lastDead.Alpha}");
        Assert.InRange(trace.First(f => f.T >= returnAt + 0.5f).Alpha, 0.4f, 0.6f);
        Assert.All(trace.Where(f => f.T > returnAt + 1.02f), f => Assert.Equal(0f, f.Alpha));
    }

    [Fact]
    public void The_fade_stays_off_when_switched_off()
    {
        var trace = Run(false, (WarfrontDownPhase.Downed, 25f, false), (WarfrontDownPhase.Spectator, 10f, false), (WarfrontDownPhase.None, 2f, true));
        Assert.All(trace, f => Assert.Equal(0f, f.Alpha));
    }

    // ---- the boundary ----

    static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx not found above the test assembly");
    }

    [Fact]
    public void The_core_death_screen_never_names_warfront()
    {
        string root = RepoRoot();
        var files = new List<string> { Path.Combine(root, "client", "NetworkView.DeathScreen.cs") };
        files.AddRange(Directory.EnumerateFiles(Path.Combine(root, "client", "DeathScreen"), "*.cs"));
        files.AddRange(Directory.EnumerateFiles(Path.Combine(root, "client", "Looks"), "Death*.cs"));
        Assert.True(files.Count >= 5);
        // Code only: the comments may say which modes claim the hook; no code line names Warfront (a type, a namespace, a switch or a flag).
        foreach (string f in files)
            foreach (string line in File.ReadAllLines(f))
            {
                string code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal)) continue;
                int comment = code.IndexOf("//", StringComparison.Ordinal);
                if (comment >= 0) code = code[..comment];
                Assert.False(code.Contains("Warfront", StringComparison.OrdinalIgnoreCase), $"{Path.GetFileName(f)}: {line.Trim()}");
            }
    }

    [Theory]
    [InlineData("client/Extras/NetworkView.Extras.cs", "WarfrontDeathScreen(me, ref handled);   // WARFRONT-HOOK")]
    [InlineData("client/Extras/NetworkView.Extras.cs", "if (!handled && MusouActive) handled = true;")]
    [InlineData("client/Extras/Warfront/Fallen/NetworkView.WarfrontFallen.cs", "partial void WarfrontDeathScreen(PlayerState me, ref bool handled)   // WARFRONT-HOOK")]
    [InlineData("client/Extras/Warfront/Fallen/NetworkView.WarfrontFallen.cs", "DeathArgs.Contains(\"--warfront-old-fallen\")")]
    [InlineData("client/Extras/Warfront/Stage/NetworkView.WarfrontStage.cs", "WarfrontFallenFrame(me, dt);")]
    [InlineData("docs/commands.md", "--warfront-old-fallen")]
    public void The_hook_lines_and_the_switch_are_pinned(string file, string text)
    {
        string path = Path.Combine(RepoRoot(), file.Replace('/', Path.DirectorySeparatorChar));
        Assert.Contains(text, File.ReadAllText(path), StringComparison.Ordinal);
    }

    /// <summary>
    /// Batch 4 review S3: the fade before the landing-zone return keeps no Hide HUD gate (the owner's card for the Classic fade: it stays under Hide HUD; Warfront's follows it): its enable
    /// expressions pinned word for word.
    /// </summary>
    [Fact]
    public void The_fallen_fade_is_not_gated_by_Hide_HUD()
    {
        string warfront = File.ReadAllText(Path.Combine(RepoRoot(), "client", "Extras", "Warfront", "Fallen", "NetworkView.WarfrontFallen.cs"));
        Assert.Contains("bool on = !WarfrontOldFallen && Spectate is null && !Observe;", warfront);
        Assert.Contains("if (on && !NoDeathFade && !ended)", warfront);
        Assert.Contains("var (enabled, dead, left) = WarfrontFallenModel.FadeStep(true, me.Alive, fadePhase, fadeSeconds);", warfront);
        Assert.Contains("_wfFade.Step(enabled, dead, left, (float)dt);", warfront);
        int at = warfront.IndexOf("if (on && !NoDeathFade && !ended)", StringComparison.Ordinal), end = at < 0 ? -1 : warfront.IndexOf("_wfFade?.Step(false", at, StringComparison.Ordinal);
        Assert.True(at > 0 && end > at);
        foreach (var gate in new[] { "HudShown", "HudSession" })
        {
            Assert.DoesNotContain(gate, System.Text.RegularExpressions.Regex.Match(warfront, @"bool on = [^;]*;").Value);
            Assert.DoesNotContain(gate, warfront[at..end]);
        }
    }

    /// <summary>
    /// Batch 4 review N5: a gap of more than 2 s in the Down sections (a stall) no longer reads as "not down" for the fade: the newest section's phase holds and its seconds run on, so the fade does
    /// not jump to black at once; the server's last None ends it.
    /// </summary>
    [Fact]
    public void A_gap_in_the_down_sections_does_not_rush_the_fade()
    {
        var m = new SmClient.Extras.Warfront.Stage.WarfrontStageModel(77, "Alpha");
        Assert.Equal((WarfrontDownPhase.None, 0f), m.DownRunOn(0));
        Assert.True(m.ApplyDown(SmNet.Extras.Warfront.WarfrontWire.Encode(new SmNet.Extras.Warfront.WarfrontDownWire(WarfrontDownPhase.Spectator, 30f)), 10));
        Assert.Equal("", m.DownLine(12.5));   // the screen's line is stale after 2 s (as before)
        var (phase, seconds) = m.DownRunOn(12.5);
        Assert.Equal(WarfrontDownPhase.Spectator, phase);
        Assert.Equal(27.5f, seconds, 0.01f);
        var stalled = WarfrontFallenModel.FadeStep(true, false, phase, seconds);
        Assert.Equal(27.5f, stalled.Left, 0.01f);   // not 0 (the old rush to black)
        Assert.Equal(0f, m.DownRunOn(100).Seconds);
        Assert.True(m.ApplyDown(SmNet.Extras.Warfront.WarfrontWire.Encode(new SmNet.Extras.Warfront.WarfrontDownWire(WarfrontDownPhase.None, 0f)), 41));
        Assert.Equal((WarfrontDownPhase.None, 0f), m.DownRunOn(41.5));
    }
}

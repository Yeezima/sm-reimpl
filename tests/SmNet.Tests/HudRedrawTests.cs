using System.Text.RegularExpressions;
using SmClient;

namespace SmNet.Tests;

/// <summary>
/// perf-variants-1130, variant 1 (the HUD redrawn only where its draw calls changed): the engine-free dirty check (<see cref="HudDrawList"/>, <see cref="HudSegmentLists"/>) and
/// source checks that every CanvasItem draw method the HUD calls goes through the recording wrappers of client/HudRedraw.cs.
/// </summary>
[Trait("Category", "Guard")]   // the fast guard set: guards.cmd (dotnet test --filter Category=Guard)
public class HudRedrawTests
{
    static HudDrawList List(params object[] items)
    {
        var l = new HudDrawList();
        foreach (var o in items)
            switch (o)
            {
                case ("op", int code): l.Op(code); break;
                case float f: l.F(f); break;
                case int i: l.I(i); break;
                case bool b: l.B(b); break;
                default: l.Ref(o); break;
            }
        return l;
    }

    [Fact]
    public void Equal_calls_with_equal_arguments_compare_equal()
    {
        var font = new object();
        var a = List(("op", 13), font, 1.5f, 2f, "Kill P3", 0, 28, true);
        var b = List(("op", 13), font, 1.5f, 2f, new string("Kill P3".ToCharArray()), 0, 28, true);   // text compares by value
        Assert.True(a.SameAs(b));
        Assert.True(b.SameAs(a));
        Assert.True(new HudDrawList().SameAs(new HudDrawList()));
    }

    [Fact]
    public void Any_changed_argument_makes_the_lists_differ()
    {
        var font = new object();
        var a = List(("op", 13), font, 1.5f, "Kill P3", 28);
        Assert.False(a.SameAs(List(("op", 13), font, 1.5000001f, "Kill P3", 28)));   // the smallest float change
        Assert.False(a.SameAs(List(("op", 13), font, 1.5f, "Kill P4", 28)));
        Assert.False(a.SameAs(List(("op", 13), font, 1.5f, "Kill P3", 29)));
        Assert.False(a.SameAs(List(("op", 14), font, 1.5f, "Kill P3", 28)));
        Assert.False(a.SameAs(List(("op", 13), new object(), 1.5f, "Kill P3", 28)));   // another resource: compared by reference
        Assert.False(a.SameAs(List(("op", 13), font, 1.5f, "Kill P3", 28, ("op", 1))));   // one call more
        Assert.False(a.SameAs(List(("op", 13), font, 1.5f, "Kill P3")));
    }

    [Fact]
    public void Floats_compare_by_their_bits()
    {
        Assert.False(List(0f).SameAs(List(-0f)));   // a sign change is a change
        Assert.True(List(float.NaN).SameAs(List(float.NaN)));   // the same NaN is no change (it would redraw for ever otherwise)
        Assert.True(List(float.PositiveInfinity).SameAs(List(float.PositiveInfinity)));
    }

    [Fact]
    public void A_poisoned_list_never_compares_equal()
    {
        var a = List(("op", 12), 1f); a.Poison();
        var b = List(("op", 12), 1f);
        Assert.False(a.SameAs(b));
        Assert.False(b.SameAs(a));
        Assert.False(a.SameAs(a));
        a.Clear();
        Assert.False(a.Poisoned);
        Assert.True(a.SameAs(new HudDrawList()));
    }

    [Fact]
    public void The_reader_returns_what_was_written_in_order()
    {
        var tex = new object();
        var l = new HudDrawList();
        l.Op(7); l.Ref(tex); l.F(-0f); l.F(3.25f); l.I(-1); l.B(true); l.Ref(null); l.Op(2); l.F(float.NaN);
        var r = l.Read();
        Assert.Equal(7, r.Op());
        Assert.Same(tex, r.Ref<object>());
        Assert.Equal(BitConverter.SingleToInt32Bits(-0f), BitConverter.SingleToInt32Bits(r.F()));
        Assert.Equal(3.25f, r.F());
        Assert.Equal(-1, r.I());
        Assert.True(r.B());
        Assert.Null(r.Ref<object>());
        Assert.Equal(2, r.Op());
        Assert.True(float.IsNaN(r.F()));
        Assert.False(r.More);
        Assert.Equal(2, l.Ops);
    }

    [Fact]
    public void Segments_redraw_on_first_show_then_only_when_their_calls_change()
    {
        var s = new HudSegmentLists(3);
        void Frame(float world, float centre, string clock)
        {
            s.BeginFrame();
            s.Recording(0).Op(1); s.Recording(0).Ref(clock);
            s.Recording(1).Op(2); s.Recording(1).F(world);
            s.Recording(2).Op(3); s.Recording(2).F(centre);
        }
        Frame(1f, 0f, "9:59");
        Assert.Equal(0b111, s.Commit());   // nothing shown yet: every segment is drawn
        Frame(1f, 0f, "9:59");
        Assert.Equal(0, s.Commit());   // the same calls: nothing is drawn again
        Frame(2f, 0f, "9:59");
        Assert.Equal(0b010, s.Commit());   // a world marker moved: only its segment
        Frame(2f, 0.5f, "9:58");
        Assert.Equal(0b101, s.Commit());
        Assert.Equal(4, s.Frames);
        Assert.Equal(new long[] { 2, 2, 2 }, new[] { s.Redraws(0), s.Redraws(1), s.Redraws(2) });
        // What a segment shows is always the latest recording that differed: the replay draws it.
        var r = s.Shown(2).Read();
        Assert.Equal(3, r.Op());
        Assert.Equal(0.5f, r.F());
    }

    [Fact]
    public void An_empty_segment_that_was_never_drawn_is_drawn_once()
    {
        var s = new HudSegmentLists(2);
        s.BeginFrame();
        s.Recording(1).Op(1);
        Assert.Equal(0b11, s.Commit());   // segment 0 empty: shown once (clearing whatever its item held)
        s.BeginFrame();
        s.Recording(1).Op(1);
        Assert.Equal(0, s.Commit());
        s.BeginFrame();   // the HUD drew nothing this frame (no font yet, an empty frame): every non-empty segment is cleared
        Assert.Equal(0b10, s.Commit());
    }

    [Fact]
    public void A_segment_with_a_poisoned_recording_redraws_every_frame()
    {
        var s = new HudSegmentLists(1);
        for (int i = 0; i < 3; i++)
        {
            s.BeginFrame();
            s.Recording(0).Op(12); s.Recording(0).Poison();
            Assert.Equal(1, s.Commit());
        }
    }

    // ---------------------------------------------------------------- the HUD's draw calls all go through the recording

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SmReimpl.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    /// <summary>Every client source file that declares a part of the HUD class (its draw calls bind to the hiding wrappers only inside the class).</summary>
    static List<string> HudPartFiles()
    {
        var client = Path.Combine(RepoRoot(), "client");
        return Directory.EnumerateFiles(client, "*.cs", SearchOption.AllDirectories)
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\bpartial\s+class\s+Hud\b")).ToList();
    }

    /// <summary>CanvasItem's draw methods (Godot 4.7), the names the HUD could call.</summary>
    static readonly string[] CanvasItemDrawMethods =
    [
        "DrawAnimationSlice", "DrawArc", "DrawChar", "DrawCharOutline", "DrawCircle", "DrawColoredPolygon", "DrawDashedLine", "DrawEllipse", "DrawEllipseArc", "DrawEndAnimation",
        "DrawLcdTextureRectRegion", "DrawLine", "DrawMesh", "DrawMsdfTextureRectRegion", "DrawMultiline", "DrawMultilineColors", "DrawMultilineString", "DrawMultilineStringOutline",
        "DrawMultimesh", "DrawPolygon", "DrawPolyline", "DrawPolylineColors", "DrawPrimitive", "DrawRect", "DrawSetTransform", "DrawSetTransformMatrix", "DrawString", "DrawStringOutline",
        "DrawStyleBox", "DrawTexture", "DrawTextureRect", "DrawTextureRectRegion",
    ];

    [Fact]
    public void Every_canvas_draw_method_the_hud_calls_has_a_recording_wrapper()
    {
        var files = HudPartFiles();
        Assert.Contains(files, f => f.EndsWith(Path.Combine("client", "Hud.cs"), StringComparison.OrdinalIgnoreCase));
        string wrappers = File.ReadAllText(Path.Combine(RepoRoot(), "client", "HudRedraw.cs"));
        var missing = new List<string>();
        foreach (var file in files)
        {
            if (file.EndsWith("HudRedraw.cs", StringComparison.OrdinalIgnoreCase)) continue;
            string text = File.ReadAllText(file);
            foreach (var name in CanvasItemDrawMethods)
                if (Regex.IsMatch(text, $@"(?<![\w.]){name}\s*\(") && !Regex.IsMatch(wrappers, $@"\bnew\s+void\s+{name}\s*\("))
                    missing.Add($"{Path.GetFileName(file)}: {name}");
        }
        Assert.True(missing.Count == 0, "draw calls without a recording wrapper in client/HudRedraw.cs (they would bypass the dirty check): " + string.Join(", ", missing));
    }

    [Fact]
    public void The_hud_never_draws_through_another_object_or_base_inside_its_parts()
    {
        // A call like base.DrawRect(...) or someNode.DrawRect(...) inside the HUD would skip the recording; only HudRedraw.cs itself (the wrappers and the replay) may do that.
        var offenders = new List<string>();
        foreach (var file in HudPartFiles())
        {
            if (file.EndsWith("HudRedraw.cs", StringComparison.OrdinalIgnoreCase)) continue;
            string text = File.ReadAllText(file);
            foreach (var name in CanvasItemDrawMethods)
                foreach (Match m in Regex.Matches(text, $@"\b(\w+)\s*\.\s*{name}\s*\("))
                    offenders.Add($"{Path.GetFileName(file)}: {m.Value}");
        }
        Assert.True(offenders.Count == 0, string.Join(", ", offenders));
    }

    [Fact]
    public void The_segments_are_entered_in_drawing_order()
    {
        string redraw = File.ReadAllText(Path.Combine(RepoRoot(), "client", "HudRedraw.cs"));
        var order = Regex.Matches(Regex.Match(redraw, @"const int (SegStatus = 0[^;]*);").Groups[1].Value, @"(Seg\w+) = (\d+)").ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value));
        Assert.Equal(13, order.Count);   // twelve segments and the count (HUD options added SegTags and SegCross, the Seize point HUD SegPoints, batch 8 SegRow)
        string hud = File.ReadAllText(Path.Combine(RepoRoot(), "client", "Hud.cs"));
        string body = hud[hud.IndexOf("void DrawHud()", StringComparison.Ordinal)..];
        body = body[..body.IndexOf("void DrawStatus(", StringComparison.Ordinal)];
        // The in-game path (after the not-in-game early return) moves through the segments strictly upwards; SegCentre is entered inside DrawCentre, called between SegCross and SegTop.
        string inGame = body[(body.IndexOf("return; }", StringComparison.Ordinal) + 1)..];
        var seen = Regex.Matches(inGame, @"\bSeg\((Seg\w+)\)|\bDrawCentre\(").Select(m => m.Groups[1].Success ? order[m.Groups[1].Value] : order["SegCentre"]).ToList();
        Assert.Equal(Enumerable.Range(1, 11).ToList(), seen);
        // DrawCentre: the crosshair in SegCross at full strength (_crossDraw), then exactly one segment change, to SegCentre, after _crossDraw is off and before the switch cards.
        string centre = hud[hud.IndexOf("void DrawCentre(", StringComparison.Ordinal)..];
        centre = centre[..centre.IndexOf("EndPart();", centre.IndexOf("DrawSwitchCards(", StringComparison.Ordinal), StringComparison.Ordinal)];   // the whole method (it ends with the switch cards and EndPart)
        var segs = Regex.Matches(centre, @"\bSeg\((\w+)\)").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(new[] { "SegCentre" }, segs);
        int crossOn = centre.IndexOf("_crossDraw = true", StringComparison.Ordinal), crossOff = centre.IndexOf("_crossDraw = false", StringComparison.Ordinal);
        int segCentre = centre.IndexOf("Seg(SegCentre)", StringComparison.Ordinal);
        Assert.True(crossOn >= 0 && crossOff > crossOn && segCentre > crossOff, $"_crossDraw on {crossOn}, off {crossOff}, Seg(SegCentre) {segCentre}");
        Assert.True(centre.IndexOf("DrawCrosshair(", StringComparison.Ordinal) is int draw && draw > crossOn && draw < crossOff, "the crosshair draws between _crossDraw on and off");
    }

    /// <summary>
    /// Batch 4 (owner cards 2026-12-04): the Classic death screen follows Hide HUD and <c>--no-hud</c> as the rest of the HUD (its layer is a presentation layer, made with Show HUD's state and
    /// shown only while <c>HudShown</c>, which is false under either; the grey world is the death vignette's pass, <c>DeathVignette</c>, hidden the same way), and the respawn fade stays under both (owner: "keep it visible"; a transition, not HUD): it is no presentation or full-screen
    /// layer, and its own code never reads Show HUD or <c>--no-hud</c>.
    /// </summary>
    [Fact]
    public void The_death_screen_hides_with_the_HUD_and_the_respawn_fade_stays()
    {
        string client = Path.Combine(RepoRoot(), "client");
        string options = File.ReadAllText(Path.Combine(client, "NetworkView.HudOptions.cs"));
        string Set(string name) => Regex.Match(options, name + @" = new\(StringComparer\.Ordinal\) \{([^}]*)\}").Groups[1].Value;
        Assert.Contains("\"DeathScreen\"", Set("HideLayers"));
        Assert.Contains("\"DeathVignette\"", Set("HideLayers"));
        Assert.DoesNotContain("DeathFade", Set("HideLayers"));
        Assert.DoesNotContain("DeathFade", Set("FullScreenLayers"));
        Assert.Contains("bool HudShown => HudSession.Shown && !NoHud;", options);
        Assert.Contains("foreach (var l in _hideLayers) l.Visible = shown;", options);
        string wiring = File.ReadAllText(Path.Combine(client, "NetworkView.DeathScreen.cs"));
        Assert.Contains("new CanvasLayer { Name = \"DeathScreen\", Layer = DeathFadeLayers.DeathScreen, Visible = HudShown }", wiring);   // bug batch 10: over the respawn fade (DeathFadeLayersTests)
        string fade = File.ReadAllText(Path.Combine(client, "DeathScreen", "DeathFade.cs"));
        Assert.Contains("Name = \"DeathFade\"", fade);
        Assert.DoesNotContain("HudShown", fade);
        Assert.DoesNotContain("HudSession", fade);
        // Batch 4 review S3: the fade's enable expression, pinned word for word, so it cannot gain a Hide HUD gate unnoticed (the owner's card: the fade stays under Hide HUD; Warfront's: WarfrontFallenTests).
        Assert.Contains("_deathFade?.Step(newScreen && !NoDeathFade && DsHuman && Spectate is null && !Observe && !ended && !DeathDemoActive, dead, _spawnList?.PickedLeft ?? me.RespawnLeft, (float)delta, me.RespawnLeft);", wiring);
        foreach (var gate in new[] { "HudShown", "HudSession" }) Assert.DoesNotContain(gate, Regex.Match(wiring, @"_deathFade\?\.Step\([^;]*;").Value);
    }

    /// <summary>
    /// Batch 4 re-review: the HUD applies the death screen's reward-line shift and cap while dead in both drawings (the plain lines and the movie's), and the banner moves with them; the death
    /// screen sends both values. Source pins, word for word.
    /// </summary>
    [Fact]
    public void The_HUD_applies_the_dead_reward_lines_shift_and_cap()
    {
        string client = Path.Combine(RepoRoot(), "client");
        string hud = File.ReadAllText(Path.Combine(client, "Hud.cs"));
        Assert.Contains("float cx = vs.X / 2f + 10f + (zoneF ? d.DeadRewardDx : 0f);", hud);
        Assert.Contains("int skip = zoneF ? Math.Max(0, _events.Count - Math.Max(0, d.DeadRewardLines)) : 0;", hud);
        Assert.Contains("if (skip > 0) { skip--; continue; }", hud);
        Assert.Contains("Txt(d.Banner, zoneF ? cx - 10f : vs.X / 2f,", hud);
        string movie = File.ReadAllText(Path.Combine(client, "Hud", "Hud.Fidelity.cs"));
        Assert.Contains("if (deadZone) stage = Transform2D.Identity.Translated(new Vector2(Data.DeadRewardDx, Data.DeadMovieRewardShift)) * stage;", movie);
        Assert.Contains("int lines = deadZone ? Math.Clamp(Data.DeadRewardLines, 0, 4) : 4;", movie);
        Assert.Contains("for (int i = _events.Count - 1; i >= 0 && n < lines; i--, n++)", movie);
        string wiring = File.ReadAllText(Path.Combine(client, "NetworkView.DeathScreen.cs"));
        Assert.Contains("_hudView.Data.DeadRewardDx = v.Dx; _hudView.Data.DeadRewardLines = v.MaxLines;", wiring);
    }

    /// <summary>
    /// Hide HUD hides everything 2D of a match (owner 2026-12-01, confirmed 2026-12-03 over the H1 ruling): every named full-screen layer the core view makes is in Hide HUD's sets (the
    /// stays: the loading screen, the loadout picker, the observer's own HUD), the full-screen layers follow Show HUD (made hidden when Hide HUD is on), and each added-content 2D item
    /// hides in its own code through HudShown. Drawing only: the blind ticks and the scope's aim are the simulation's, untouched here.
    /// </summary>
    [Fact]
    public void Hide_HUD_hides_every_2D_layer_of_a_match()
    {
        string client = Path.Combine(RepoRoot(), "client");
        string options = File.ReadAllText(Path.Combine(client, "NetworkView.HudOptions.cs"));
        HashSet<string> Set(string name) => Regex.Matches(Regex.Match(options, name + @" = new\(StringComparer\.Ordinal\) \{([^}]*)\}").Groups[1].Value, @"""(\w+)""").Select(m => m.Groups[1].Value).ToHashSet();
        var presentation = Set("HideLayers");
        var fullScreen = Set("FullScreenLayers");
        Assert.Equal(new[] { "Blindness", "FxBlur", "FxFlash", "ScopeOverlay", "SlashFlashScreen" }, fullScreen.Order());
        Assert.Superset(new HashSet<string> { "DeathVignette", "DamageFlash", "PickupPrompt", "LoadoutHint", "DeathScreen" }, presentation);   // DeathScreen: the Classic death screen's own layer (Hide HUD hides it, owner 2026-12-03)
        // Every named CanvasLayer of the core view is hidden by Hide HUD or a known stay.
        var stays = new HashSet<string> { "Loading", "LoadoutPicker", "ObserverHud", "MatchUi" };   // bug batch 10: MatchUi holds the Tab scoreboard and the match flow, which Hide HUD keeps
        var offenders = new List<string>();
        var made = new Dictionary<string, string>();
        foreach (var file in Directory.GetFiles(client, "NetworkView*.cs"))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"new CanvasLayer \{ Name = ""(\w+)""[^}]*\}"))
            {
                string name = m.Groups[1].Value;
                made[name] = m.Value;
                if (!presentation.Contains(name) && !fullScreen.Contains(name) && !stays.Contains(name)) offenders.Add($"{Path.GetFileName(file)}: {name}");
            }
        Assert.True(offenders.Count == 0, "layers Hide HUD leaves on screen: " + string.Join(", ", offenders));
        // The full-screen layers are made with Show HUD's state (one made while hidden never flashes before the next scan) and follow it per change, by Hide HUD alone.
        foreach (var name in fullScreen)
        {
            Assert.True(made.TryGetValue(name, out var creation), name + " is not made by the core view");
            Assert.Contains("Visible = SmClient.Customizer.Model.HudSession.Shown", creation);
        }
        foreach (var name in presentation.Where(made.ContainsKey).Where(n => n is "PickupPrompt" or "LoadoutHint"))
            Assert.Contains("Visible = HudShown", made[name]);   // the prompts are made hidden-aware too (re-review nit 3)
        Assert.Contains("bool fullScreen = HudSession.Shown;", options);
        Assert.Contains("foreach (var l in _fullScreenLayers) l.Visible = fullScreen;", options);
        // Added content: each 2D item hides in its own code.
        string extras = Path.Combine(client, "Extras");
        Assert.Contains("_warnLabel.Visible = warn && !WarningHidden;", File.ReadAllText(Path.Combine(extras, "Weather", "WeatherRig.Fx.cs")));
        Assert.Contains("_wxRig.WarningHidden = !HudShown;", File.ReadAllText(Path.Combine(extras, "Weather", "NetworkView.Weather.cs")));
        string rokkit = File.ReadAllText(Path.Combine(extras, "Musou", "NetworkView.MusouSquigRokkit.cs"));
        Assert.Contains("edgeLayer.Visible = HudShown;", rokkit);
        Assert.Contains("new CanvasLayer { Name = \"MusouIncoming\", Layer = 5, Visible = HudShown }", rokkit);
        Assert.Contains("_wfDownLayer.Visible = HudShown;", File.ReadAllText(Path.Combine(extras, "Warfront", "Stage", "NetworkView.WarfrontStage.cs")));
        // Warfront: the XP box and its LEVEL N banner hide; the Board (Tab) and the Picker (modal) stay (re-review Low 1).
        string progression = File.ReadAllText(Path.Combine(extras, "Warfront", "Progression", "NetworkView.WarfrontProgression.cs"));
        Assert.Contains("host.Hud.Visible = HudShown;", progression);
        Assert.DoesNotContain("host.Picker.Visible = HudShown", progression);
        Assert.DoesNotContain("host.Board.Visible = HudShown", progression);
        // Warfront's squad panel (F4) is a menu: in its own kept layer, never under the hidden HUD's fit root (re-review item 2).
        string squad = File.ReadAllText(Path.Combine(extras, "Warfront", "Squad", "NetworkView.WarfrontSquad.cs"));
        Assert.DoesNotContain("fit.AddChild(view.Panel)", squad);
        Assert.Contains("new CanvasLayer { Name = \"WarfrontSquadPanel\"", squad);
        Assert.Contains("panelFit.AddChild(view.Panel);", squad);
        Assert.DoesNotContain("WarfrontSquadPanel", options);   // not in Hide HUD's sets: it stays
        // Musou's drop: only the prompt hides; the take keeps working under Hide HUD (re-review N1).
        string drops = File.ReadAllText(Path.Combine(extras, "Musou", "MusouDrops.cs"));
        Assert.Contains("MusouDropPromptShow(near is null || !HudShown ? null", drops);
        Assert.DoesNotContain("me.Alive && HudShown", drops);
    }
}

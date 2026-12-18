using SmClient.Extras.Visuals;
using SmSim;

namespace SmNet.Tests.Extras.Visuals;

/// <summary>visuals-overhaul-1213 A1: the VISUAL STYLE resolution (owner 2026-12-13: D3 the default on Forward+, faithful shows today's look, Compatibility unaffected) and the toggles.</summary>
public class VisualStyleRulesTests
{
    [Fact]
    public void Rim_light_keeps_cutouts_and_stealth_surface_overrides_out_of_its_additive_pass()
    {
        string rim = DeathFadeLayersTests.Src("Extras", "Visuals", "RimLight.cs");
        string ghost = DeathFadeLayersTests.Src("Extras", "AddedEquipment", "Stealth", "StealthGhost.cs");
        Assert.Contains("display.SetSurfaceOverrideMaterial(i, ghost);", ghost);
        Assert.Contains("display.SetSurfaceOverrideMaterial(index, original);", ghost);
        Assert.Contains("uniform float body_alpha;", ghost);
        Assert.Contains("uniform float rim_alpha;", ghost);
        Assert.Contains("shader.Code.Contains(\"uniform float body_alpha;\"", rim);
        Assert.Contains("shader.Code.Contains(\"uniform float rim_alpha;\"", rim);
        Assert.Contains("if (m.NextPass is not null || IsCutOut(m) || IsStealthGhost(m)) continue;", rim);
        Assert.Contains("m.NextPass = _pass;", rim);
        Assert.Contains("ALPHA_SCISSOR_THRESHOLD", rim); // Painted cut-outs can have the later haze protection priority.
    }

    [Theory]
    [InlineData(VisualStyleOption.Default, false, false, VisualStyle.Enhanced)]
    [InlineData(VisualStyleOption.Enhanced, false, false, VisualStyle.Enhanced)]
    [InlineData(VisualStyleOption.Classic, false, false, VisualStyle.Today)]
    [InlineData(VisualStyleOption.Default, true, false, VisualStyle.Today)]
    [InlineData(VisualStyleOption.Enhanced, true, false, VisualStyle.Today)]
    [InlineData(VisualStyleOption.Default, false, true, VisualStyle.Today)]
    [InlineData(VisualStyleOption.Enhanced, false, true, VisualStyle.Today)]
    [InlineData(VisualStyleOption.Classic, true, true, VisualStyle.Today)]
    public void The_style_is_enhanced_only_on_Forward_plus_outside_the_faithful_profile_unless_classic_is_chosen(VisualStyleOption option, bool faithful, bool compatibility, VisualStyle expected)
    {
        var (style, why) = VisualStyleRules.Resolve(option, faithful, compatibility);
        Assert.Equal(expected, style);
        Assert.False(string.IsNullOrWhiteSpace(why));
    }

    [Theory]
    [InlineData(VisualStyleOption.Default, false, VisualStyle.Enhanced)]
    [InlineData(VisualStyleOption.Enhanced, false, VisualStyle.Enhanced)]
    [InlineData(VisualStyleOption.Classic, false, VisualStyle.Today)]
    [InlineData(VisualStyleOption.Enhanced, true, VisualStyle.Today)]
    [InlineData(VisualStyleOption.Default, true, VisualStyle.Today)]
    public void A_faithful_server_leaves_the_style_to_the_client_and_only_the_client_s_own_faithful_profile_forces_today_s_look(VisualStyleOption option, bool clientFaithful, VisualStyle expected)
    {
        // Owner card 2026-12-14 ("No, client's choice"): a match on the faithful profile (ContentExtras.None) no longer forces today's look.
        var client = clientFaithful ? ContentExtras.None : ContentExtras.Orks | ContentExtras.Gore;
        Assert.Equal(expected, VisualStyleRules.ResolveForMatch(option, client, ContentExtras.None, compatibility: false).Style);
        Assert.Equal(expected, VisualStyleRules.ResolveForMatch(option, client, null, compatibility: false).Style);
    }

    [Fact]
    public void The_own_profile_is_the_content_argument_else_the_saved_lobby_choice_else_the_default()
    {
        Assert.Equal(ContentExtras.None, VisualStyleRules.OwnProfile("faithful", ContentExtras.Orks));
        Assert.Equal(ContentExtras.None, VisualStyleRules.OwnProfile(null, ContentExtras.None));
        Assert.Equal(ContentExtras.Orks, VisualStyleRules.OwnProfile("not-a-profile", ContentExtras.Orks));
        Assert.Equal(ContentProfiles.Default, VisualStyleRules.OwnProfile(null, null));
    }

    /// <summary>
    /// Review B1 (a1c): the Esc / next-map sequence. The session profile (what <c>NetworkView.OfMatch</c> writes into the shared services at the first Esc, and what
    /// a followed server profile sets) changes between maps; the style must not, because only the client's own profile (argument or saved lobby choice) is an input.
    /// </summary>
    [Theory]
    [InlineData(null, false, true, VisualStyle.Enhanced)]        // scenario A: extended lobby, faithful server, DEFAULT: enhanced on every map
    [InlineData(null, true, false, VisualStyle.Today)]           // scenario B: faithful lobby, Extended server, DEFAULT: today's look on every map
    [InlineData("faithful", false, false, VisualStyle.Today)]    // --content faithful wins over an extended saved choice
    public void The_style_holds_across_the_Esc_and_the_next_map(string? contentArg, bool lobbyFaithful, bool serverFaithful, VisualStyle expected)
    {
        var extended = ContentExtras.Orks | ContentExtras.Gore;
        ContentExtras lobby = lobbyFaithful ? ContentExtras.None : extended;
        ContentExtras server = serverFaithful ? ContentExtras.None : extended;
        ContentExtras session = lobby;   // the shared services' profile before the match
        var seen = new List<VisualStyle>();
        for (int map = 0; map < 3; map++)
        {
            // map load: the style is resolved from the own profile and the match's flags
            seen.Add(VisualStyleRules.ResolveForMatch(VisualStyleOption.Default, VisualStyleRules.OwnProfile(contentArg, lobby), server, compatibility: false).Style);
            session = server;   // Esc: OfMatch writes the match's flags into the session (the old, wrong source); a rotation keeps it
        }
        Assert.Equal(server, session);
        Assert.All(seen, s => Assert.Equal(expected, s));
    }

    [Fact]
    public void Musou_and_Warfront_matches_and_the_Compatibility_renderer_draw_today_s_look()
    {
        var client = ContentExtras.Orks | ContentExtras.Gore;
        Assert.Equal(VisualStyle.Today, VisualStyleRules.ResolveForMatch(VisualStyleOption.Enhanced, client, ContentExtras.Musou, false).Style);
        Assert.Equal(VisualStyle.Today, VisualStyleRules.ResolveForMatch(VisualStyleOption.Enhanced, client, ContentExtras.Warfront, false).Style);
        Assert.Equal(VisualStyle.Today, VisualStyleRules.ResolveForMatch(VisualStyleOption.Default, client, null, true).Style);
    }

    [Fact]
    public void The_default_toggles_have_rim_light_on_and_film_grain_and_vignette_off()
    {
        // Owner card 2026-12-14: "Rim on, grain + vignette off".
        Assert.True(VisualToggles.Defaults[VisualPart.RimLight]);
        Assert.False(VisualToggles.Defaults[VisualPart.FilmGrain]);
        Assert.False(VisualToggles.Defaults[VisualPart.Vignette]);
        Assert.Equal(VisualToggles.All.Bits & ~((1 << (int)VisualPart.FilmGrain) | (1 << (int)VisualPart.Vignette)), VisualToggles.Defaults.Bits);
    }

    [Fact]
    public void Today_s_look_has_no_live_part_and_the_enhanced_look_has_the_chosen_ones()
    {
        var toggles = VisualToggles.All.With(VisualPart.FilmGrain, false);
        Assert.Equal(0, VisualStyleRules.Live(VisualStyle.Today, VisualToggles.All).Bits);
        var live = VisualStyleRules.Live(VisualStyle.Enhanced, toggles);
        Assert.False(live[VisualPart.FilmGrain]);
        foreach (var part in Enum.GetValues<VisualPart>()) if (part != VisualPart.FilmGrain) Assert.True(live[part], part.ToString());
    }

    [Fact]
    public void Every_part_has_its_own_word_and_the_off_list_reads_them_back()
    {
        var words = Enum.GetValues<VisualPart>().Select(VisualStyleRules.Word).ToList();
        Assert.Equal(words.Count, words.Distinct().Count());
        var unknown = new List<string>();
        var t = VisualStyleRules.Without(VisualToggles.All, "haze, GRAIN,nonsense", unknown);
        Assert.False(t[VisualPart.DistanceHaze]);
        Assert.False(t[VisualPart.FilmGrain]);
        Assert.True(t[VisualPart.Vignette]);
        Assert.Equal(["nonsense"], unknown);
        Assert.Equal(0, VisualStyleRules.Without(VisualToggles.All, "all", unknown).Bits);
    }

    [Theory]
    [InlineData("default", VisualStyleOption.Default)]
    [InlineData("ENHANCED", VisualStyleOption.Enhanced)]
    [InlineData("classic", VisualStyleOption.Classic)]
    [InlineData("today", VisualStyleOption.Classic)]
    public void Style_words_parse(string text, VisualStyleOption expected)
    {
        Assert.True(VisualStyleRules.TryParse(text, out var option));
        Assert.Equal(expected, option);
        Assert.True(VisualStyleRules.TryParse(VisualStyleRules.Word(option), out var again));
        Assert.Equal(option, again);
    }

    [Fact]
    public void An_unknown_style_word_is_refused()
    {
        Assert.False(VisualStyleRules.TryParse("shiny", out _));
        Assert.False(VisualStyleRules.TryParse(null, out _));
    }

    [Fact]
    public void The_look_keys_follow_the_live_parts()
    {
        Assert.Empty(VisualLook.For(VisualToggles.None));
        var all = VisualLook.For(VisualToggles.All);
        Assert.Equal(1.15f, all["tm.exp"]);              // D3 grade
        Assert.Equal(15f, all["fog.begin"]);             // D3 atmosphere
        Assert.Equal(0.38f, all["haze.shellmax"]);       // boundary light (owner 2026-12-13)
        Assert.Equal(20f, all["haze.s0"]);
        Assert.Equal(110f, all["haze.s1"]);
        Assert.Equal(0.35f, all["haze.horizon"]);
        Assert.Equal(1f, all["haze.shell"]);
        var noHaze = VisualLook.For(VisualToggles.All.With(VisualPart.DistanceHaze, false));
        Assert.DoesNotContain(noHaze.Keys, k => k.StartsWith("haze.", StringComparison.Ordinal));
        Assert.Contains("tm.exp", noHaze.Keys);
        var gradeOff = VisualLook.For(VisualToggles.All.With(VisualPart.ColourGrade, false));
        Assert.DoesNotContain("tm.exp", gradeOff.Keys);
    }

    // lowpoly-mode-1213 B1: the low-poly look turns the enhanced look off; today's look and the choice itself are untouched.
    [Theory]
    [InlineData(VisualStyle.Enhanced, true, VisualStyle.Today)]
    [InlineData(VisualStyle.Enhanced, false, VisualStyle.Enhanced)]
    [InlineData(VisualStyle.Today, true, VisualStyle.Today)]
    [InlineData(VisualStyle.Today, false, VisualStyle.Today)]
    public void Low_poly_turns_the_enhanced_look_off(VisualStyle resolved, bool lowPoly, VisualStyle expected)
    {
        var (style, why) = VisualStyleRules.UnderLowPoly((resolved, "x"), lowPoly);
        Assert.Equal(expected, style);
        if (resolved != expected) Assert.Contains("LOW POLY", why);
        else Assert.Equal("x", why);
        if (lowPoly) Assert.Equal(0, VisualStyleRules.Live(style, VisualToggles.All).Bits);   // no enhanced part is live under low poly
    }
}

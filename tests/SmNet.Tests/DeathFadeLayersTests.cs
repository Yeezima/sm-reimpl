using System.Text.RegularExpressions;
using SmClient.Looks;

namespace SmNet.Tests;

/// <summary>
/// Bug batch 10 (owner 2026-12-09: "the picker and other Ui elements like menu, armoury, options stay on top"): the respawn fade covers the world, the HUD and the prompts, and stays under the death
/// screen, the Tab scoreboard and every menu, the loading screen, the tooltips and the blink. The client's canvas layers are read from its sources (their names and numbers), so a layer moved
/// across the fade fails here.
/// </summary>
public class DeathFadeLayersTests
{
    static readonly string Client = Path.Combine(HudRedrawTests.RepoRoot(), "client");

    static string Src(params string[] parts) => File.ReadAllText(Path.Combine([Client, .. parts]));

    /// <summary>Every <c>new CanvasLayer { Name = "X", Layer = n</c> with a number in the client's sources, by name (the lowest number when a name repeats).</summary>
    static Dictionary<string, int> NamedLayers()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Client, "*.cs", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"new CanvasLayer \{ Name = ""(\w+)"", Layer = (-?\d+)"))
            {
                int n = int.Parse(m.Groups[2].Value);
                map[m.Groups[1].Value] = map.TryGetValue(m.Groups[1].Value, out int had) ? Math.Min(had, n) : n;
            }
        return map;
    }

    static int Const(string source, string pattern)
    {
        var m = Regex.Match(source, pattern);
        Assert.True(m.Success, pattern);
        return int.Parse(m.Groups[1].Value);
    }

    [Fact]
    public void The_stack_is_HUD_then_fade_then_death_screen_then_scoreboard_then_menus()
    {
        Assert.True(DeathFadeLayers.Hud < DeathFadeLayers.TopPresentation);
        Assert.True(DeathFadeLayers.TopPresentation < DeathFadeLayers.Fade);
        Assert.True(DeathFadeLayers.Fade < DeathFadeLayers.DeathScreen);
        Assert.True(DeathFadeLayers.DeathScreen < DeathFadeLayers.MatchUi);
        Assert.True(DeathFadeLayers.MatchUi < DeathFadeLayers.LowestMenu);
        Assert.True(DeathFadeLayers.Covers(DeathFadeLayers.Hud) && DeathFadeLayers.Covers(DeathFadeLayers.TopPresentation));
        Assert.False(DeathFadeLayers.Covers(DeathFadeLayers.Fade) || DeathFadeLayers.Covers(DeathFadeLayers.DeathScreen) || DeathFadeLayers.Covers(DeathFadeLayers.MatchUi));
    }

    [Fact]
    public void The_fade_the_death_screen_and_the_scoreboard_use_the_stack()
    {
        Assert.Contains("public const int FadeLayer = DeathFadeLayers.Fade;", Src("DeathScreen", "DeathFade.cs"));
        Assert.Contains("Layer = FadeLayer;", Src("DeathScreen", "DeathFade.cs"));
        Assert.Contains("new CanvasLayer { Name = \"DeathScreen\", Layer = DeathFadeLayers.DeathScreen, Visible = HudShown }", Src("NetworkView.DeathScreen.cs"));
        string view = Src("NetworkView.cs");
        Assert.Contains("_matchUiLayer = new CanvasLayer { Name = \"MatchUi\", Layer = SmClient.Looks.DeathFadeLayers.MatchUi };", view);
        Assert.Contains("AddMatchUi(_matchUiLayer);", view);
        // Warfront's fallen screen draws in the death screen's layer (over its fade), not the HUD's.
        string fallen = Src("Extras", "Warfront", "Fallen", "NetworkView.WarfrontFallen.cs");
        Assert.Contains("(_deathLayer ?? _hudView.GetParent()).AddChild(_wfFallen);", fallen);
        Assert.Contains("new DeathFade { Name = \"WarfrontFallenFade\" }", fallen);
        // The progression layer (its level-up picker over the fade) carries HUD too: the XP box and banner go dark with the fade.
        Assert.Contains("prog.Hud.Modulate = new Color(1f, 1f, 1f, a);", fallen);
        Assert.Equal(3, Regex.Matches(fallen, @"WarfrontXpUnderFade\(\)").Count);   // the method and its two calls (the fade's step, and the screen off)
    }

    [Fact]
    public void Presentation_layers_are_under_the_fade_and_menus_over_it()
    {
        var named = NamedLayers();
        // Covered: the vignettes and flashes, the prompts and hints, added content's HUD lines.
        foreach (var name in new[] { "DeathVignette", "DamageFlash", "Blindness", "FxFlash", "FxBlur", "SlashFlashScreen", "LoadoutHint", "PickupPrompt", "WeatherWarning", "MusouDropPrompt", "MusouIncoming", "WarfrontSquadPanel" })
        {
            Assert.True(named.TryGetValue(name, out int n), name + " not found");
            Assert.True(DeathFadeLayers.Covers(n) && n <= DeathFadeLayers.TopPresentation, $"{name} {n}");
        }
        // Over the fade: the menus, dialogs and editors.
        foreach (var name in new[] { "HudEditLayer", "WarfrontResults", "WarfrontMapPeek", "TfwModal" })
        {
            Assert.True(named.TryGetValue(name, out int n), name + " not found");
            Assert.True(n >= DeathFadeLayers.LowestMenu, $"{name} {n}");
        }
        var overFade = new (string Name, int Layer)[]
        {
            ("loadout picker", Const(Src("NetworkView.Loadout.cs"), @"public const int PickerLayer = (\d+);")),
            ("developer tools", Const(Src("DevToolsPanel.cs"), @"\bLayer = (\d+);")),
            ("loading screen", Const(Src("NetworkView.Loading.cs"), @"public const int LoadingLayer = (\d+);")),
            ("focus glow", Const(Src("Customizer", "FocusGlow.cs"), @"public const int GlowLayer = (\d+);")),
            ("tooltips", Const(Src("Customizer", "UiTooltip.cs"), @"new CanvasLayer \{ Layer = (\d+) \}")),
            ("brightness", Const(Src("FrontEnd", "OptionsHost.cs"), @"public const int BrightnessLayer = (\d+);")),
            ("screen blink", Const(Src("ScreenBlink.cs"), @"public const int BlinkLayer = (\d+);")),
            ("Warfront progression (level-up picker)", Const(Src("Extras", "Warfront", "Progression", "WarfrontProgressionHost.cs"), @"public const int LayerNumber = (\d+);")),
        };
        foreach (var (name, layer) in overFade) Assert.True(layer >= DeathFadeLayers.LowestMenu, $"{name} {layer}");
        Assert.Contains("_pickerLayer = new CanvasLayer { Name = \"LoadoutPicker\", Layer = PickerLayer };", Src("NetworkView.Loadout.cs"));
        // The blink stays over everything.
        Assert.Equal(overFade.Max(o => o.Layer), Const(Src("ScreenBlink.cs"), @"public const int BlinkLayer = (\d+);"));
    }
}

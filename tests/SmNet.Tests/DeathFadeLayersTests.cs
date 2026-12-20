using System.Text.RegularExpressions;
using SmClient.Looks;

namespace SmNet.Tests;

/// <summary>
/// Bug batch 10 (owner card 36, 2026-12-09: "the picker and other Ui elements like menu, armoury, options stay on top"): the respawn fade covers the world, the HUD and the prompts, and stays under the
/// death screen, the Tab scoreboard and every menu, the loading screen, the tooltips and the blink. The client's canvas layers are read from its sources: every numeric layer (a <c>Layer = n</c> or a
/// <c>const int ...Layer = n</c>) must sit at or under <see cref="DeathFadeLayers.TopPresentation"/> or at or over <see cref="DeathFadeLayers.LowestMenu"/>, so a layer moved or added across the fade fails
/// here (review b10 finding 4). Added content's own layers are pinned by name in <c>Extras/Warfront/Fallen/WarfrontDeathFadeLayersTests</c> and <c>Extras/Musou/MusouDeathFadeLayersTests</c>.
/// </summary>
[Trait("Category", "Guard")]   // the fast guard set: guards.cmd (dotnet test --filter Category=Guard)
public class DeathFadeLayersTests
{
    static readonly string Client = Path.Combine(HudRedrawTests.RepoRoot(), "client");

    internal static string Src(params string[] parts) => File.ReadAllText(Path.Combine([Client, .. parts]));

    static IEnumerable<(string File, string Text)> Sources() =>
        Directory.EnumerateFiles(Client, "*.cs", SearchOption.AllDirectories).Select(f => (Path.GetRelativePath(Client, f).Replace('\\', '/'), File.ReadAllText(f)));

    /// <summary>Every <c>new CanvasLayer { Name = "X", Layer = n</c> with a number in the client's sources, by name (the lowest number when a name repeats).</summary>
    internal static Dictionary<string, int> NamedLayers()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (_, text) in Sources())
            foreach (Match m in Regex.Matches(text, @"new CanvasLayer \{ Name = ""(\w+)"", Layer = (-?\d+)"))
            {
                int n = int.Parse(m.Groups[2].Value);
                map[m.Groups[1].Value] = map.TryGetValue(m.Groups[1].Value, out int had) ? Math.Min(had, n) : n;
            }
        return map;
    }

    /// <summary>Every numeric layer in the client's sources: <c>Layer = n</c> (an initializer or a subclass's own assignment) and <c>const int ...Layer = n</c> / <c>LayerNumber = n</c>.</summary>
    static List<(string File, int Layer)> NumericLayers()
    {
        var list = new List<(string, int)>();
        foreach (var (file, text) in Sources())
        {
            foreach (Match m in Regex.Matches(text, @"\bLayer = (-?\d+)\b")) list.Add((file, int.Parse(m.Groups[1].Value)));
            foreach (Match m in Regex.Matches(text, @"const int (?:\w*Layer|LayerNumber) = (-?\d+);")) list.Add((file, int.Parse(m.Groups[1].Value)));
        }
        return list;
    }

    /// <summary>
    /// The numeric layers allowed between <see cref="DeathFadeLayers.TopPresentation"/> and <see cref="DeathFadeLayers.LowestMenu"/> (file, layer). Empty: the fade (10), the death screen (11) and the
    /// match UI (12) are set by <see cref="DeathFadeLayers"/>' names, not by numbers. A new entry needs a reason (over or under the fade?) in the spec row "Respawn fade: layer".
    /// </summary>
    static readonly HashSet<(string File, int Layer)> BetweenAllowed = [];

    internal static int Const(string source, string pattern)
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
        Assert.False(DeathFadeLayers.Covers(DeathFadeLayers.LowestMenu));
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
    }

    /// <summary>Review b10 finding 4: no numeric layer of the client sits in the gap between the presentation the fade covers and the lowest menu, but for <see cref="BetweenAllowed"/>.</summary>
    [Fact]
    public void Every_numeric_layer_is_under_the_fade_or_a_menu_over_it()
    {
        var numeric = NumericLayers();
        Assert.True(numeric.Count >= 30, $"only {numeric.Count} numeric layers found: the pattern no longer matches the sources");
        foreach (var (file, layer) in numeric)
            Assert.True(layer <= DeathFadeLayers.TopPresentation || layer >= DeathFadeLayers.LowestMenu || BetweenAllowed.Contains((file, layer)), $"{file}: layer {layer} is between the presentation (<= {DeathFadeLayers.TopPresentation}) and the menus (>= {DeathFadeLayers.LowestMenu})");
        foreach (var (name, layer) in NamedLayers())
            Assert.True(layer <= DeathFadeLayers.TopPresentation || layer >= DeathFadeLayers.LowestMenu, $"{name} {layer}");
        // Every CanvasLayer subclass sets its own layer (no silent default 1 for a panel or a pass).
        foreach (var (file, text) in Sources())
            if (Regex.IsMatch(text, @"partial class \w+ : CanvasLayer\b"))
                Assert.True(Regex.IsMatch(text, @"\bLayer = \w+;"), $"{file}: a CanvasLayer subclass without its own Layer");
    }

    /// <summary>The layers made with no number take Godot's default (1, <see cref="DeathFadeLayers.Hud"/>): the HUD's own layer and the observer HUD, under the fade.</summary>
    [Fact]
    public void Default_layers_are_the_HUD_under_the_fade()
    {
        Assert.Equal(1, DeathFadeLayers.Hud);
        Assert.True(DeathFadeLayers.Covers(DeathFadeLayers.Hud));
        string view = Src("NetworkView.cs");
        Assert.Matches(@"var layer = new CanvasLayer\(\);[\s\S]{0,900}AddHud\(layer\);", view);
        Assert.Contains("_obsLayer = new CanvasLayer { Name = \"ObserverHud\" };", Src("NetworkView.Observer.cs"));
        // The match view's unnumbered layers are exactly these two: a new one there is a choice over or under the fade, so it gets a number (or joins this list with a reason).
        var unnumbered = new List<string>();
        foreach (var (file, text) in Sources())
            if (text.Contains("partial class NetworkView"))
                foreach (Match m in Regex.Matches(text, @"new CanvasLayer(?:\(\))?(?:\s*(\{[^}\r\n]*\}))?"))
                    if (!m.Groups[1].Value.Contains("Layer ="))
                        unnumbered.Add((file + " " + m.Groups[1].Value).Trim());
        Assert.Equal(["NetworkView.Observer.cs { Name = \"ObserverHud\" }", "NetworkView.cs"], unnumbered.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void World_smoke_covers_the_vignette_and_stays_visible_with_the_HUD_hidden()
    {
        Assert.True(DeathFadeLayers.SceneBlur < DeathFadeLayers.DeathVignette);
        Assert.True(DeathFadeLayers.DeathVignette < DeathFadeLayers.WorldSmoke);
        Assert.True(DeathFadeLayers.WorldSmoke < DeathFadeLayers.Hud);
        Assert.Contains("Layer = SmClient.Looks.DeathFadeLayers.DeathVignette", Src("NetworkView.Death.cs"));
        Assert.Contains("Layer = SmClient.Looks.DeathFadeLayers.SceneBlur", Src("NetworkView.GrenadeFx.cs"));
        Assert.Contains("new CanvasLayer { Name = \"WorldSmoke\", Layer = SmClient.Looks.DeathFadeLayers.WorldSmoke }",
            Src("Extras", "AddedEquipment", "Smoke", "NetworkView.Smoke.cs"));
        Assert.DoesNotContain("\"WorldSmoke\"", Src("NetworkView.HudOptions.cs"));
    }

    [Fact]
    public void Presentation_layers_are_under_the_fade_and_menus_over_it()
    {
        var named = NamedLayers();
        // Covered: the vignettes and flashes, the prompts and hints.
        foreach (var name in new[] { "DamageFlash", "Blindness", "FxFlash", "SlashFlashScreen", "LoadoutHint", "PickupPrompt" })
        {
            Assert.True(named.TryGetValue(name, out int n), name + " not found");
            Assert.True(DeathFadeLayers.Covers(n) && n <= DeathFadeLayers.TopPresentation, $"{name} {n}");
        }
        // Over the fade: the menus, dialogs and editors.
        Assert.True(named.TryGetValue("HudEditLayer", out int hudEdit) && hudEdit >= DeathFadeLayers.LowestMenu, $"HudEditLayer {hudEdit}");
        var overFade = new (string Name, int Layer)[]
        {
            ("loadout picker", Const(Src("NetworkView.Loadout.cs"), @"public const int PickerLayer = (\d+);")),
            ("developer tools", Const(Src("DevToolsPanel.cs"), @"\bLayer = (\d+);")),
            ("sound tuner", Const(Src("SoundTunerPanel.cs"), @"\bLayer = (\d+);")),
            ("cancel editor", Const(Src("CancelEditorPanel.cs"), @"\bLayer = (\d+);")),
            ("loading screen", Const(Src("NetworkView.Loading.cs"), @"public const int LoadingLayer = (\d+);")),
            ("focus glow", Const(Src("Customizer", "FocusGlow.cs"), @"public const int GlowLayer = (\d+);")),
            ("tooltips", Const(Src("Customizer", "UiTooltip.cs"), @"new CanvasLayer \{ Layer = (\d+) \}")),
            ("brightness", Const(Src("FrontEnd", "OptionsHost.cs"), @"public const int BrightnessLayer = (\d+);")),
            ("screen blink", Const(Src("ScreenBlink.cs"), @"public const int BlinkLayer = (\d+);")),
        };
        foreach (var (name, layer) in overFade) Assert.True(layer >= DeathFadeLayers.LowestMenu, $"{name} {layer}");
        Assert.Contains("_pickerLayer = new CanvasLayer { Name = \"LoadoutPicker\", Layer = PickerLayer };", Src("NetworkView.Loadout.cs"));
        // The blink stays over everything.
        Assert.Equal(NumericLayers().Max(l => l.Layer), Const(Src("ScreenBlink.cs"), @"public const int BlinkLayer = (\d+);"));
    }
}

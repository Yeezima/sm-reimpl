using System.Text.RegularExpressions;
using SmClient.Looks;

namespace SmNet.Tests.Extras.Warfront.Fallen;

/// <summary>
/// Bug batch 10 and its review (findings 1, 2 and 10): Warfront's layers against the respawn fade (<see cref="DeathFadeLayers"/>), moved here from the core's <c>DeathFadeLayersTests</c>. The fallen
/// screen draws in the death screen's layer over its fade; the squad panel (F4) is a menu over the fade, under the progression layer and the map peeks; the progression layer's XP HUD opacity has one
/// writer (<c>WarfrontXpUnderFade</c>: 0 while the squad panel is open or the war map is held, else 1 - the fade's).
/// </summary>
public class WarfrontDeathFadeLayersTests
{
    static string Warfront(params string[] parts) => DeathFadeLayersTests.Src(["Extras", "Warfront", .. parts]);

    static int ProgressionLayer => DeathFadeLayersTests.Const(Warfront("Progression", "WarfrontProgressionHost.cs"), @"public const int LayerNumber = (\d+);");

    [Fact]
    public void The_fallen_screen_is_over_the_fade_in_the_death_screens_layer()
    {
        string fallen = Warfront("Fallen", "NetworkView.WarfrontFallen.cs");
        Assert.Contains("(_deathLayer ?? _hudView.GetParent()).AddChild(_wfFallen);", fallen);
        Assert.Contains("new DeathFade { Name = \"WarfrontFallenFade\" }", fallen);
    }

    /// <summary>Review finding 1: the XP box and LEVEL banner hide under the squad panel and the held map, else go dark with the fade; one place writes their modulate.</summary>
    [Trait("Category", "Guard")]   // guards.cmd
    [Fact]
    public void The_XP_HUD_modulate_has_one_writer()
    {
        string fallen = Warfront("Fallen", "NetworkView.WarfrontFallen.cs");
        Assert.Contains("bool aside = _wfSquad is { Panel.Visible: true } || _wfPeekHeld;", fallen);
        Assert.Contains("float a = aside ? 0f : 1f - (_wfFade?.Alpha ?? 0f);", fallen);
        Assert.Contains("prog.Hud.Modulate = new Color(1f, 1f, 1f, a);", fallen);
        Assert.Equal(3, Regex.Matches(fallen, @"WarfrontXpUnderFade\(\)").Count);   // the method and its two calls (the fade's step, and the screen off)
        // No other writer in the client: a second one a frame undoes the first (the squad frame's did, until the review).
        var writers = new List<string>();
        string client = Path.Combine(HudRedrawTests.RepoRoot(), "client");
        foreach (var file in Directory.EnumerateFiles(client, "*.cs", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\.Hud\.Modulate\s*=[^=]"))
                writers.Add(Path.GetFileName(file));
        Assert.Equal(["NetworkView.WarfrontFallen.cs"], writers);
        // The hook call order: the squad frame first, the fallen frame (the writer, with the fade) last.
        string stage = Warfront("Stage", "NetworkView.WarfrontStage.cs");
        Assert.True(stage.IndexOf("WarfrontSquadFrame(me, dt);", StringComparison.Ordinal) < stage.IndexOf("WarfrontFallenFrame(me, dt);", StringComparison.Ordinal));
    }

    /// <summary>Review finding 2: the squad panel is a menu: over the fade, the fallen screen and the scoreboard; under the progression layer (its level-up picker) and the map peeks.</summary>
    [Fact]
    public void The_squad_panel_is_a_menu_over_the_fade()
    {
        string squad = Warfront("Squad", "NetworkView.WarfrontSquad.cs");
        Assert.Contains("new CanvasLayer { Name = \"WarfrontSquadPanel\", Layer = SmClient.Looks.DeathFadeLayers.LowestMenu, Visible = !NoHud };", squad);
        int panel = DeathFadeLayers.LowestMenu;
        var named = DeathFadeLayersTests.NamedLayers();
        Assert.False(DeathFadeLayers.Covers(panel));
        Assert.True(panel > DeathFadeLayers.DeathScreen && panel > DeathFadeLayers.MatchUi, "over the fallen screen and the scoreboard");
        Assert.True(panel < ProgressionLayer, $"under the progression layer {ProgressionLayer}");
        Assert.True(panel < named["WarfrontMapPeek"], "under the map peek");
        Assert.True(panel < DeathFadeLayersTests.Const(DeathFadeLayersTests.Src("NetworkView.Loadout.cs"), @"public const int PickerLayer = (\d+);"), "under the loadout picker");
    }

    [Fact]
    public void Warfront_menus_are_over_the_fade()
    {
        var named = DeathFadeLayersTests.NamedLayers();
        foreach (var name in new[] { "WarfrontResults", "WarfrontMapPeek", "WarfrontDown" })
        {
            Assert.True(named.TryGetValue(name, out int n), name + " not found");
            Assert.True(n >= DeathFadeLayers.LowestMenu, $"{name} {n}");
        }
        Assert.True(ProgressionLayer >= DeathFadeLayers.LowestMenu, $"progression {ProgressionLayer}");
        Assert.Contains("_pickerLayer = new CanvasLayer { Name = name, Layer = 60 };", Warfront("Stage", "NetworkView.WarfrontStage.cs"));
    }
}

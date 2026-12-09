using SmClient.Looks;

namespace SmNet.Tests.Extras.Musou;

/// <summary>
/// Bug batch 10 review (finding 10): Musou Mode's and the weather's layers against the respawn fade (<see cref="DeathFadeLayers"/>), moved here from the core's <c>DeathFadeLayersTests</c>. Their HUD lines
/// and prompts are presentation under the fade; their modals and map peek are menus over it.
/// </summary>
public class MusouDeathFadeLayersTests
{
    [Fact]
    public void Added_HUD_lines_are_under_the_fade_and_modals_over_it()
    {
        var named = DeathFadeLayersTests.NamedLayers();
        foreach (var name in new[] { "WeatherWarning", "MusouDropPrompt", "MusouIncoming" })
        {
            Assert.True(named.TryGetValue(name, out int n), name + " not found");
            Assert.True(DeathFadeLayers.Covers(n) && n <= DeathFadeLayers.TopPresentation, $"{name} {n}");
        }
        foreach (var name in new[] { "TfwModal", "RangeConfirm", "WarMap", "WarMapPeek" })
        {
            Assert.True(named.TryGetValue(name, out int n), name + " not found");
            Assert.True(n >= DeathFadeLayers.LowestMenu, $"{name} {n}");
        }
    }
}

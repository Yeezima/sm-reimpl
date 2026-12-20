using SmSim;
using SmSim.Extras.Musou;

namespace SmNet.Tests.Extras.Musou;

/// <summary>
/// launcher-off (owner, 2026-12-21, temporary) in Musou Mode: the match tuning hides the Vengeance Launcher after Musou's own loadout preparation
/// (<see cref="MusouLoadout.Prepare"/>), so no golden weapon drop (<see cref="MusouDropRules.Pool"/>) and no class list offers it; <c>--vengeance-launcher</c> brings it back.
/// </summary>
public class VengeanceLauncherMusouTests
{
    static SimConfig Musou(bool restored) =>
        VengeanceLauncher.Apply(MusouLoadout.Prepare(BotLoadoutsTests.Make() with { Extras = ContentExtras.Musou }), restored);

    static IEnumerable<string> DropNames(SimConfig c, int playerClass) =>
        MusouDropRules.Pool(c, new PlayerState(0, default, default, 0f, true) { Class = playerClass }).Select(i => i < c.Weapons.Count ? c.Weapons[i].Name : "melee");

    [Fact]
    public void Off_no_musou_drop_or_class_list_offers_the_launcher_and_the_switch_restores_it()
    {
        var off = Musou(restored: false);
        Assert.False(VengeanceLauncher.Offered(off));
        foreach (int k in new[] { 0, 3 })   // both Tacticals
        {
            Assert.NotEmpty(DropNames(off, k));
            Assert.DoesNotContain(DropNames(off, k), VengeanceLauncher.IsLauncher);
        }
        var on = Musou(restored: true);
        Assert.Contains(DropNames(on, 0), VengeanceLauncher.IsLauncher);
        // Musou's stripped default primary (none at spawn) is untouched.
        Assert.Equal(on.Classes.Select(c => c.Primary), off.Classes.Select(c => c.Primary));
    }
}

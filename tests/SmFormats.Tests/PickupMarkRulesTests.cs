using SmContent;
using Xunit;

namespace SmFormats.Tests;

/// <summary>Fidelity close-out A7: the drops' world icons (range from the blueprints' decorator_occlusion_distance; size and fade ours).</summary>
public sealed class PickupMarkRulesTests
{
    [Fact]
    public void ShownToTheLivingWithinTwentyMetres()
    {
        // b8b round 3 (owner 2026-12-08, lead 52 items 20-22): 20 m, not the blueprints' 75 (kept as DataRange).
        Assert.Equal(75f, PickupMarkRules.DataRange);
        Assert.Equal(20f, PickupMarkRules.Range);
        Assert.True(PickupMarkRules.Shown(0f, true));
        Assert.True(PickupMarkRules.Shown(20f, true));
        Assert.False(PickupMarkRules.Shown(20.1f, true));
        Assert.False(PickupMarkRules.Shown(25f, true));
        Assert.False(PickupMarkRules.Shown(10f, false));   // dead: no icons
    }

    [Fact]
    public void DrawnInClassicPvpOnly()
    {
        Assert.True(SmSim.ContentProfiles.ClassicPvp(SmSim.ContentExtras.None));
        Assert.True(SmSim.ContentProfiles.ClassicPvp(SmSim.ContentExtras.Orks | SmSim.ContentExtras.Gore));
        Assert.False(SmSim.ContentProfiles.ClassicPvp(SmSim.ContentExtras.Musou));
        Assert.False(SmSim.ContentProfiles.ClassicPvp(SmSim.ContentExtras.Musou | SmSim.ContentExtras.Warfront));
    }

    /// <summary>
    /// B8-CLOSE (fidelity close-out review polish): one shared Classic PvP test (<see cref="SmSim.ContentProfiles.ClassicPvp"/>) instead of a copy in RewardRules.cs and PickupMarkRules.cs; the
    /// simulation's own <c>World.ClassicPvp</c> and both client call sites use it; the unused <c>AssistWatch.Reset</c> is gone; docs/commands.md lists <c>--menu-screen countup|summary</c>.
    /// </summary>
    [Fact]
    public void OneSharedClassicPvpTestAndTheCloseOutPolish()
    {
        string Read(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));
        foreach (var file in new[] { "src/SmContent/RewardRules.cs", "src/SmContent/PickupMarkRules.cs" })
        {
            var text = Read(file);
            Assert.DoesNotContain("HasFlag(SmSim.ContentExtras.Musou)", text);
            Assert.DoesNotContain("ClassicPvpLines", text);
        }
        Assert.DoesNotContain("InMatch(", Read("src/SmContent/PickupMarkRules.cs"));
        Assert.Contains("ContentProfiles.ClassicPvp(Config.Extras)", Read("src/SmSim/SpawnChoice.cs"));
        Assert.Contains("ContentProfiles.ClassicPvp(MatchExtras)", Read("client/NetworkView.MatchFlow.cs"));
        Assert.Contains("ContentProfiles.ClassicPvp(MatchExtras)", Read("client/NetworkView.Pickups.cs"));
        Assert.DoesNotContain(typeof(AssistWatch).GetMethods(), m => m.Name == "Reset");
        Assert.Contains("--menu-screen countup|summary", Read("docs/commands.md"));
    }

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx");
    }

    [Fact]
    public void ShrinksAndFadesWithDistance()
    {
        // b8b round 3: a third of the old size at every distance it shows, still a little smaller far away.
        float OldScale(float d) => 1f - 0.45f * Math.Clamp((d - 5f) / 70f, 0f, 1f);   // before b8b round 3 (FarScale 0.55 at 75 m)
        Assert.Equal(1f / 3f, PickupMarkRules.Scale(2f, old: true), 4);   // b8b round 3's third (--old-pickup-icons)
        Assert.Equal(0.85f / 3f, PickupMarkRules.Scale(2f), 4);   // pickup-icons-1210: 15 % smaller
        Assert.Equal(PickupMarkRules.SizeScale * PickupMarkRules.FarScale, PickupMarkRules.Scale(200f), 4);
        Assert.True(PickupMarkRules.Scale(12f) < PickupMarkRules.Scale(5f) && PickupMarkRules.Scale(12f) > PickupMarkRules.Scale(20f));
        foreach (float d in new[] { 1f, 3f, 5f, 10f, 15f, 20f })
        {
            Assert.InRange(PickupMarkRules.Scale(d, old: true) / OldScale(d), 0.25f, 0.34f);   // about a third of the size it had at that distance
            Assert.Equal(0.85f, PickupMarkRules.Scale(d) / PickupMarkRules.Scale(d, old: true), 4);   // and 15 % smaller than that at every distance (the falloff kept)
        }
        Assert.Equal(1f, PickupMarkRules.Alpha(16.9f));
        Assert.Equal(0f, PickupMarkRules.Alpha(20f), 3);
        Assert.InRange(PickupMarkRules.Alpha(18.5f), 0.01f, 0.99f);
    }

    /// <summary>
    /// pickup-icons-1210 (owner 2026-12-10: "grenade and ammo icons don't match where the box is. make them 15% smaller and lined up floating just over the box"): the symbols' origin lies left
    /// of and above their art (on the install the art spans about 114..234 and 79..253 movie pixels across, down to 152), so each icon is pinned by the middle of its drawn box's bottom edge.
    /// </summary>
    [Fact]
    public void TheIconIsPinnedByItsBottomMiddle()
    {
        // A synthetic box like the ammunition symbol's (not the install's bytes): the pin is the middle across and the bottom edge.
        var (x, y) = PickupMarkRules.Pin(113.85f, 233.85f, 151.7f);
        Assert.Equal(173.85f, x, 3);
        Assert.Equal(151.7f, y, 3);
        // A box left of the origin pins left of it.
        Assert.Equal(-10f, PickupMarkRules.Pin(-30f, 10f, 5f).X, 3);
    }

    [Fact]
    public void TheIconFloatsJustOverTheBoxAndClearOfIt()
    {
        Assert.Equal(0.15f, PickupMarkRules.Gap);
        Assert.Equal(0.3f, PickupMarkRules.PlaceholderTop);
        Assert.InRange(PickupMarkRules.Gap, 0.05f, 0.3f);   // "just over": a hand's breadth, not the old 0.6 m over the drop's foot
        // The projected point over the box is well above the box's top on the screen: kept.
        Assert.Equal(400f, PickupMarkRules.IconBottom(400f, 500f, 1080f));
        // The box's far top corner reaches above the point (a view from above, close by): the icon is raised to stay clear of it.
        float raised = PickupMarkRules.IconBottom(400f, 405f, 1080f);
        Assert.Equal(405f - PickupMarkRules.ClearShare * 1080f, raised, 3);
        Assert.True(raised < 400f);
        // No corner known (all behind the camera): the point as projected.
        Assert.Equal(400f, PickupMarkRules.IconBottom(400f, float.NaN, 1080f));
    }

    /// <summary>pickup-icons-1210: both client call sites use the rules (the HUD pins by the symbol's drawn box; the view anchors over the model's top), and the restore switch is read.</summary>
    [Fact]
    public void TheClientPinsTheIconOverTheModel()
    {
        string Read(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));
        var hud = Read("client/Hud/Hud.PickupMarkers.cs");
        Assert.Contains("PickupMarkRules.Pin(", hud);
        Assert.Contains("GfxRaster.Bounds(", hud);
        Assert.Contains("\"--old-pickup-icons\"", hud);
        var view = Read("client/NetworkView.Pickups.cs");
        Assert.Contains("PickupMarkRules.Gap", view);
        Assert.Contains("PickupMarkRules.IconBottom(", view);
        Assert.Contains("ContentProfiles.ClassicPvp(MatchExtras)", view);
        Assert.Contains("--old-pickup-icons", Read("docs/commands.md"));
    }
}

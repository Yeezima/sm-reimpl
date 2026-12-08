using SmContent;
using Xunit;

namespace SmFormats.Tests;

/// <summary>Fidelity close-out A7: the drops' world icons (range from the blueprints' decorator_occlusion_distance; size and fade ours).</summary>
public sealed class PickupMarkRulesTests
{
    [Fact]
    public void ShownToTheLivingWithinTheBlueprintsRange()
    {
        Assert.Equal(75f, PickupMarkRules.Range);
        Assert.True(PickupMarkRules.Shown(0f, true));
        Assert.True(PickupMarkRules.Shown(75f, true));
        Assert.False(PickupMarkRules.Shown(75.1f, true));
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
        Assert.Equal(1f, PickupMarkRules.Scale(2f));
        Assert.Equal(PickupMarkRules.FarScale, PickupMarkRules.Scale(200f), 3);
        Assert.True(PickupMarkRules.Scale(40f) < 1f && PickupMarkRules.Scale(40f) > PickupMarkRules.FarScale);
        Assert.Equal(1f, PickupMarkRules.Alpha(60f));
        Assert.Equal(0f, PickupMarkRules.Alpha(75f), 3);
        Assert.InRange(PickupMarkRules.Alpha(70f), 0.01f, 0.99f);
    }
}

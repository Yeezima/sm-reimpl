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
        Assert.True(PickupMarkRules.InMatch(SmSim.ContentExtras.None));
        Assert.True(PickupMarkRules.InMatch(SmSim.ContentExtras.Orks | SmSim.ContentExtras.Gore));
        Assert.False(PickupMarkRules.InMatch(SmSim.ContentExtras.Musou));
        Assert.False(PickupMarkRules.InMatch(SmSim.ContentExtras.Musou | SmSim.ContentExtras.Warfront));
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

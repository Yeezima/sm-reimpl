using SmClient.Bullets;

namespace SmNet.Tests;

/// <summary>plasma-gas-1210 (owner, 2026-12-10): the plasma cannon's stop-fire gas rides the gun's vents for its whole life, both sides; other stop-fire smoke keeps the 0.08 s (client/Bullets/PlasmaGasFollow.cs, engine-free).</summary>
public class PlasmaGasFollowTests
{
    [Theory]
    [InlineData("plasma_gun_venting")]        // the loyalist cannon's stop_fire_fx (and its vent input's)
    [InlineData("csm_plasma_gun_venting")]    // the Chaos cannon's stop_fire_fx
    [InlineData("chaos_plasma_gun_venting")]  // the Chaos cannon's vent input
    [InlineData("PLASMA_GUN_VENTING")]
    public void BothSidesGasFollowsForItsWholeLife(string effect)
    {
        Assert.True(PlasmaGasFollow.IsPlasmaGas(effect));
        Assert.True(PlasmaGasFollow.FollowsWholeLife(effect, attached: true, old: false));
    }

    [Theory]
    [InlineData("bolter_smoke")]           // the bolters' and the plasma pistol's stop-fire smoke
    [InlineData("melta_gun_venting")]      // not a plasma effect (the melta's fire effects have their own rule)
    [InlineData("plasma_cannon_muzzle")]   // a fire effect, not a gas
    [InlineData("")]
    [InlineData(null)]
    public void OtherSmokeKeepsTheShortFollow(string? effect)
    {
        Assert.False(PlasmaGasFollow.IsPlasmaGas(effect));
        Assert.False(PlasmaGasFollow.FollowsWholeLife(effect, attached: true, old: false));
    }

    [Fact]
    public void TheSwitchAndTheDataFlagRestoreTheOldRelease()
    {
        Assert.False(PlasmaGasFollow.FollowsWholeLife("plasma_gun_venting", attached: true, old: true));    // --old-plasma-gas
        Assert.False(PlasmaGasFollow.FollowsWholeLife("plasma_gun_venting", attached: false, old: false));  // the data does not attach it: nothing to follow
    }
}

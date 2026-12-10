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

    [Fact]
    public void ChaosStopFireGasPlaysTheVentInputGas()
    {
        // owner 2026-12-10 "Use Chaos vent gas": csm_plasma_gun_venting is not in the install; the vent input's chaos_plasma_gun_venting plays in its place and follows the vents
        string name = PlasmaGasFollow.StopFireName("csm_plasma_gun_venting", old: false);
        Assert.Equal("chaos_plasma_gun_venting", name);
        Assert.True(PlasmaGasFollow.FollowsWholeLife(name, attached: true, old: false));
        Assert.Equal("chaos_plasma_gun_venting", PlasmaGasFollow.StopFireName("CSM_PLASMA_GUN_VENTING", old: false));
    }

    [Theory]
    [InlineData("plasma_gun_venting")]
    [InlineData("chaos_plasma_gun_venting")]
    [InlineData("bolter_smoke")]
    [InlineData("chaos_autocannon_smoke")]
    public void OtherStopFireNamesAreUnchanged(string effect) => Assert.Equal(effect, PlasmaGasFollow.StopFireName(effect, old: false));

    [Fact]
    public void TheSwitchKeepsTheChaosDataName() =>
        Assert.Equal("csm_plasma_gun_venting", PlasmaGasFollow.StopFireName("csm_plasma_gun_venting", old: true));   // --old-plasma-gas: the missing effect, nothing plays

    [Fact]
    public void ChaosStandInIsTintedTheChaosPlasmaPurple()
    {
        // owner 2026-12-10 "Tint it purple": the stand-in's data colours read blue; it takes the one Chaos plasma purple (the muzzle flash's, the tracer's)
        Assert.Equal(SmContent.PlasmaColour.ChaosPurple, PlasmaGasFollow.StopFireTint("csm_plasma_gun_venting", old: false));
        Assert.Equal(SmContent.PlasmaColour.ChaosPurple, PlasmaGasFollow.StopFireTint("CSM_PLASMA_GUN_VENTING", old: false));
        Assert.Equal((0.85f, 0.32f, 0.95f), SmContent.PlasmaColour.ChaosPurple);
    }

    [Theory]
    [InlineData("plasma_gun_venting")]          // the loyalist gas keeps the data's colours
    [InlineData("chaos_plasma_gun_venting")]    // the vent input's own gas (its stop-fire name never reaches here, but untinted either way)
    [InlineData("bolter_smoke")]
    [InlineData("melta_gun_venting")]
    public void OtherGasIsNotTinted(string effect) => Assert.Null(PlasmaGasFollow.StopFireTint(effect, old: false));

    [Fact]
    public void TheSwitchDropsTheTint() => Assert.Null(PlasmaGasFollow.StopFireTint("csm_plasma_gun_venting", old: true));

    [Fact]
    public void StopFireSmokeUsesTheRuleAtItsCallSite()
    {
        // review follow-up 5: pin the wiring in NetworkView.FxStopFireSmoke, not only the predicate
        string src = File.ReadAllText(Path.Combine(HudRedrawTests.RepoRoot(), "client", "NetworkView.Fx.cs"));
        int at = src.IndexOf("void FxStopFireSmoke()", StringComparison.Ordinal);
        Assert.True(at >= 0);
        int end = src.IndexOf("// ---- projectiles and explosions ----", at, StringComparison.Ordinal);
        string body = src[at..end];
        Assert.Contains("PlasmaGasFollow.StopFireName(p.Name, OldPlasmaGas)", body);
        Assert.Contains("PlasmaGasFollow.FollowsWholeLife(name, p.Attached, OldPlasmaGas)", body);
        Assert.Contains("_fx.Play(name,", body);
        Assert.Contains("followFor: followFor", body);
        Assert.Contains("var gasTint = Bullets.PlasmaGasFollow.StopFireTint(p.Name, OldPlasmaGas);", body);
        Assert.Contains("tint: gasTint is { } gas ? new Color(gas.R, gas.G, gas.B) : RaceTint(w.Wargear, name)", body);
        Assert.Contains("if (smoke is not null && gasTint is not null) smoke.NeutralHue = true;", body);   // the gas's "cool" textures drew it blue under the tint
    }
}

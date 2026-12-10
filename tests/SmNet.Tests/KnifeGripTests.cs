using SmContent;
using SmSim;
using Xunit;

namespace SmNet.Tests;

/// <summary>knife-grip-1210 (owner card 2026-12-10): the combat knife in the right hand, reverse grip, while the pistol is in hand.</summary>
public class KnifeGripTests
{
    [Theory]
    [InlineData("sm_mp_melee_combat_knife", true)]
    [InlineData("csm_mp_melee_combat_knife", true)]
    [InlineData("SM_MP_MELEE_COMBAT_KNIFE", true)]
    [InlineData("sm_mp_melee_chainsword", false)]
    [InlineData("sm_mp_melee_2hand_thunder_hammer", false)]
    [InlineData(null, false)]
    public void Only_the_combat_knife_of_either_side_counts(string? wargear, bool expected) => Assert.Equal(expected, KnifeGrip.IsKnife(wargear));

    [Theory]
    //          knife  shown               strike always away   holstered pistol old   expected
    [InlineData(true, WeaponSlot.Pistol, false, false, false, false, true, false, true)]    // the pistol out, at rest: reverse grip
    [InlineData(true, WeaponSlot.Ranged, false, false, false, false, true, false, false)]   // the primary out: hidden as before
    [InlineData(true, WeaponSlot.Second, false, false, false, false, true, false, false)]   // Weapon Versatility's second primary: hidden as before
    [InlineData(true, WeaponSlot.Pistol, true, false, false, false, true, false, false)]    // a strike: the clip's own grip (the rig's wield mount)
    [InlineData(true, WeaponSlot.Pistol, false, true, false, false, true, false, false)]    // a class that always holds its melee weapon: unchanged
    [InlineData(true, WeaponSlot.Pistol, false, false, true, false, true, false, false)]    // both guns away (switch gap, combat stim)
    [InlineData(true, WeaponSlot.Pistol, false, false, false, true, true, false, false)]    // the pistol holstered (an executor's grab)
    [InlineData(true, WeaponSlot.Pistol, false, false, false, false, false, false, false)]  // no pistol model
    [InlineData(true, WeaponSlot.Pistol, false, false, false, false, true, true, false)]    // --old-knife-grip
    [InlineData(false, WeaponSlot.Pistol, false, false, false, false, true, false, false)]  // another melee weapon
    public void Reverse_grip_only_with_the_pistol_in_hand_outside_strikes(bool knife, WeaponSlot shown, bool strike, bool always, bool away, bool holstered, bool pistol, bool old, bool expected) =>
        Assert.Equal(expected, KnifeGrip.Reverse(knife, shown, strike, always, away, holstered, pistol, old));

    [Fact]
    public void The_twist_is_the_datas_half_turn_about_the_props_local_y()
    {
        Assert.Equal(System.Numerics.Vector3.UnitY, KnifeGrip.TwistAxis);
        Assert.Equal(180f, KnifeGrip.TwistDegrees);
    }
}

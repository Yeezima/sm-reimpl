using SmSim;

namespace SmContent;

/// <summary>
/// knife-grip-1210 (owner card 2026-12-10, item 5: "tactical marines when they have the bolt pistol out should hold their combat knife in a reverse grip in their off hand"; the pistol is in the
/// left hand, the melee weapon in the right). Engine-free so it is tested; the client's <c>WeaponRig</c> applies it. A class whose melee weapon is the combat knife (the loyalist's and the
/// Chaos twin's) and that does not hold its melee weapon at all times (the jump-pack classes) shows the knife in the right hand while the pistol is in hand, turned into a reverse grip;
/// during a melee strike the strike's clip holds it as before (its own grip), and with the primary in hand it stays hidden as before.
/// <para>
/// The grip is the data's: every <c>BOOL_Combat_Knife</c> twist of the install's behaviour graphs turns the right-hand prop (<c>RIG_Prop_RHand</c>) 180 degrees about its local Y axis
/// (<c>SM_Pistol_NAV</c> 'TwistModifier02', <c>SM_Base_MP</c> 'Combat Knife Twist Modifier' and the sprint and dash states; <c>smtool graph-dump --twists</c>), and on the pistol's relaxed idle
/// that twist puts the blade where the knife strikes' own clips leave it at rest (<c>smtool graph-dump --prop-axes</c>: the twisted idle's blade points (right -0.08, ahead -0.95, up 0.31) in
/// the body's frame, <c>SM_MEL_CK_XATK_HVY_1m_miss</c>'s last frame (-0.08, -0.95, 0.30)). The pistol graph's own twist modifier is held by no state, so drawing the knife there at all is the
/// owner's rule (**ours**); the turn itself is **original**.
/// </para>
/// </summary>
public static class KnifeGrip
{
    /// <summary>The axis of the data's knife twist in the right-hand prop's local frame (<c>hkbTwistModifier</c> axis (0, 1, 0), axis coordinates local).</summary>
    public static readonly System.Numerics.Vector3 TwistAxis = System.Numerics.Vector3.UnitY;

    /// <summary>The data's knife twist angle in degrees (<c>hkbTwistModifier</c> twistAngle 180, every <c>BOOL_Combat_Knife</c> twist).</summary>
    public const float TwistDegrees = 180f;

    /// <summary>True for the combat knife's wargear on either side (<c>sm_mp_melee_combat_knife</c>, <c>csm_mp_melee_combat_knife</c>).</summary>
    public static bool IsKnife(string? wargear) =>
        wargear is not null && wargear.EndsWith("_mp_melee_combat_knife", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the knife is drawn in the right hand in the reverse grip this frame.
    /// </summary>
    /// <param name="knife">The character's melee weapon is the combat knife (<see cref="IsKnife"/>).</param>
    /// <param name="shown">The ranged slot in hand (after the switch delay).</param>
    /// <param name="strike">A melee strike is shown (the strike's clip holds the knife in its own grip).</param>
    /// <param name="alwaysMelee">The class holds its melee weapon at all times (the jump-pack classes: unchanged).</param>
    /// <param name="away">Both guns are away (between a switch's release and take, or a combat stim).</param>
    /// <param name="pistolHolstered">The pistol is holstered although its slot is shown (both hands on a hammer, an executor's grab).</param>
    /// <param name="hasPistol">The character carries a pistol model.</param>
    /// <param name="old"><c>--old-knife-grip</c>: the rule before (the knife only during a strike).</param>
    public static bool Reverse(bool knife, WeaponSlot shown, bool strike, bool alwaysMelee, bool away, bool pistolHolstered, bool hasPistol, bool old) =>
        knife && !old && !strike && !alwaysMelee && !away && !pistolHolstered && hasPistol && shown == WeaponSlot.Pistol;
}

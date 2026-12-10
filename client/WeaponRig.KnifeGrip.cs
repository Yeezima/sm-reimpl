using System;
using System.Linq;
using Godot;
using SmContent;
using SmSim;
using Role = SmContent.HandRole;

namespace SmClient;

/// <summary>
/// knife-grip-1210 (owner card 2026-12-10): with the pistol in hand, the combat knife is drawn in the right hand in the data's reverse grip (<see cref="KnifeGrip"/>: the right-hand prop turned
/// 180 degrees about its local Y, as the install's <c>BOOL_Combat_Knife</c> twists do); a melee strike shows it in the strike clip's own grip as before, the primary in hand hides it as before.
/// <c>--old-knife-grip</c> restores the rule before (the knife only during a strike). Presentation only.
/// </summary>
public sealed partial class WeaponRig
{
    /// <summary><c>--old-knife-grip</c> (restore switch, knife-grip-1210): the combat knife is drawn only during a melee strike, as before.</summary>
    public static readonly bool OldKnifeGrip = OS.GetCmdlineUserArgs().Contains("--old-knife-grip");

    /// <summary>The data's knife twist as a rotation in the prop's frame (Godot and the rig's bone frames share their axes: <see cref="MarineAssets.ToGodot(System.Numerics.Matrix4x4)"/> copies them).</summary>
    static readonly Transform3D KnifeTwist = new(new Basis(new Vector3(KnifeGrip.TwistAxis.X, KnifeGrip.TwistAxis.Y, KnifeGrip.TwistAxis.Z), Mathf.DegToRad(KnifeGrip.TwistDegrees)), Vector3.Zero);

    /// <summary>Whether the last <see cref="Update"/> drew the combat knife in the reverse grip (capture aids, logs).</summary>
    public bool KnifeReversed { get; private set; }

    /// <summary>The character's melee weapon is the combat knife (either side).</summary>
    public bool CarriesKnife { get; private set; }

    /// <summary>Per <see cref="Update"/>, before the items are placed: whether the knife goes into the right hand in the reverse grip this frame.</summary>
    bool KnifeReverseWanted(bool strike)
    {
        bool knife = false, pistol = false;
        foreach (var i in _items)
        {
            if (i.Role == Role.Melee && KnifeGrip.IsKnife(i.Attachment.Wargear)) knife = true;
            else if (i.Role == Role.Pistol) pistol = true;
        }
        CarriesKnife = knife;
        return KnifeGrip.Reverse(knife, _shown, strike, AlwaysMelee, _empty || StimStowed, StowPistol, pistol, OldKnifeGrip);
    }

    /// <summary>Per item after <see cref="Apply"/>: the knife in hand takes the reverse grip or its wield mount's (a strike), whichever this frame wants.</summary>
    void KnifeGripPose(Item i, bool reverse)
    {
        if (i.Role != Role.Melee || !KnifeGrip.IsKnife(i.Attachment.Wargear)) return;
        KnifeReversed = reverse && i.Mode == 1;
        if (i.Mode != 1 || !GodotObject.IsInstanceValid(i.Holder)) return;
        var want = KnifeReversed ? KnifeTwist * i.Wield : i.Wield;
        if (!i.Holder.Transform.IsEqualApprox(want)) i.Holder.Transform = want;
    }
}

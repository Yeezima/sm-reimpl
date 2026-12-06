using System;
using System.Globalization;
using System.Linq;
using Godot;
using SmContent;
using NV = System.Numerics;

namespace SmClient;

/// <summary>
/// Leg rules (batch strafe-legs-1206; ours, client presentation only; owner 2026-12-06: "the legs should never illogicaly bend except straight backwards at the knee, the legs should never
/// clip inside of each other"). Every two-bone IK solve of a marine leg (<see cref="SolveLeg"/>: the blend's leg correction, the stop settle's pins and late pass, the clip and entry foot
/// locks) keeps the knee on the original's hinge, and the leg correction, the stop pins and the late pass keep the two legs apart:
/// <list type="bullet">
/// <item><b>Knee hinge.</b> The hinge axis is the thigh's rotation applied to the reference calf's local Z (<c>hkbFootIkDriverInfo</c>: knee axis (0, 0, 1) in the calf's space, knee limits
/// 0 to 180 degrees; <see cref="LegGeometry"/>). Every one of the rig's 224 walk / run / idle clips bends both knees to the same side of it (<see cref="HingeSign"/>), within
/// 12.6 degrees (smtool graph-dump --legs). A solve whose knee would leave the hinge by more than <see cref="HingeToleranceDegrees"/> (or than the pose it starts from, whichever is larger:
/// what a clip authors is kept) has its bend turned back to that limit and the thigh twisted so the calf turns about the hinge; a straight leg bends along the hinge (the old fallback
/// bent it backwards, a reversed knee).</item>
/// <item><b>Legs apart.</b> The smallest distance between the two legs' thigh, calf and foot segments stays at least <see cref="LegDistanceFloor"/> (the clips' own minimum, 13.0 cm,
/// less a centimetre): when a solved pose comes closer, the movable ankle(s) are pushed apart horizontally, away from the other leg's nearest point, and solved again (up to
/// <see cref="ApartIterations"/> passes). A stepping boot thereby goes around the planted leg instead of through it.</item>
/// </list>
/// Poses already within the clips' range are not changed. <c>--old-strafe-legs</c> restores the legs as before (no rules); other rigs (the Ork boy) are untouched.
/// </summary>
public partial class CharacterViewer
{
    /// <summary><c>--old-strafe-legs</c> (restore switch): the leg IK and the stop settle exactly as before batch strafe-legs-1206 (no knee hinge, no leg separation).</summary>
    public static readonly bool OldStrafeLegs = OS.GetCmdlineUserArgs().Contains("--old-strafe-legs");

    /// <summary>The smallest leg-to-leg segment distance a solved pose may reach (m): the strafe set's own minimum (13.0 cm, <c>SM_NAV_Run_BR_AimForwardUp</c>) less 1 cm (ours).</summary>
    public const float LegDistanceFloor = 0.12f;

    /// <summary>How far an IK knee may leave the hinge (degrees): the strafe set's largest deviation (12.6, <c>SM_1HR_NAV_Run_F_AimF_01</c>) plus a margin (ours).</summary>
    public const float HingeToleranceDegrees = 15f;

    /// <summary>The side of the hinge axis the clips bend both knees to: hip-knee x knee-ankle points along minus the thigh-frame axis in all 224 strafe-set clips (measured).</summary>
    public const float HingeSign = -1f;

    /// <summary>Passes of the leg separation per solve.</summary>
    public const int ApartIterations = 4;

    /// <summary>The largest ankle push of one separation pass (m; ours): a deep contact is resolved over passes and frames instead of in one jump.</summary>
    public const float ApartMaxPush = 0.06f;

    /// <summary>Test aids (L1 measurement): <c>--no-hinge-twist</c> keeps the hinge's bend choice but not the thigh twist; <c>--no-leg-apart</c> drops the leg separation.</summary>
    public static readonly bool NoHingeTwist = OS.GetCmdlineUserArgs().Contains("--no-hinge-twist"), NoLegApart = OS.GetCmdlineUserArgs().Contains("--no-leg-apart");

    bool _legRules;
    /// <summary>Test aid counters: IK solves whose knee the hinge rule turned (bend or thigh twist), and leg separation pushes (all marines this client drew).</summary>
    public static int HingeActs, ApartActs;
    /// <summary>Test aid counter: IK solves under the rules skipped because the wanted ankle or the pose was not finite (review M2; expected 0).</summary>
    public static int LegSolvesNotFinite;
    int _hingeActsOwn, _apartActsOwn;

    /// <summary>The hinge axis of a leg in skeleton space (the thigh's rotation applied to <see cref="Leg.HingeInThigh"/>) and its allowance for this solve (<see cref="HingeAllowance"/>).</summary>
    static (Vector3 Axis, float Allow) HingeOf(Leg leg, Transform3D thigh, Vector3 hip, Vector3 knee, Vector3 ankle)
    {
        var axis = (thigh.Basis.GetRotationQuaternion() * leg.HingeInThigh).Normalized();
        return (axis, HingeAllowance(axis, hip, knee, ankle));
    }

    /// <summary>The bend direction for a solve with the leg rules on: the pose's bend (perpendicular to <paramref name="u"/>) unless it leaves the hinge by more than the allowance.</summary>
    Vector3 HingeBend((Vector3 Axis, float Allow) hinge, Vector3 u, Vector3 bend)
    {
        var r = LegGeometry.HingeBend(V(bend), V(u), V(hinge.Axis), HingeSign, hinge.Allow, out bool changed);
        if (changed) { HingeActs++; _hingeActsOwn++; }
        var b = G(r);
        if (!(b.LengthSquared() >= 1e-8f)) b = u.Cross(Vector3.Right).LengthSquared() > 1e-6f ? u.Cross(Vector3.Right) : u.Cross(Vector3.Up);
        return b.Normalized();
    }

    /// <summary>The hinge allowance of a leg (degrees): <see cref="HingeToleranceDegrees"/>, or the deviation the pose already has before the solve if larger (an authored pose is kept).</summary>
    static float HingeAllowance(Vector3 axis, Vector3 hip, Vector3 knee, Vector3 ankle)
    {
        var k = LegGeometry.Knee(V(hip), V(knee), V(ankle), V(axis), HingeSign, NV.Vector3.UnitX, NV.Vector3.UnitZ, true);
        return float.IsFinite(k.HingeDegrees) ? MathF.Max(HingeToleranceDegrees, k.HingeDegrees) : HingeToleranceDegrees;
    }

    /// <summary>
    /// After a solve's knee and ankle are placed: the thigh's swing <paramref name="q1"/>, twisted about the new thigh direction when the calf would otherwise turn off the hinge by more than
    /// the allowance (<see cref="LegGeometry.HingeTwistAngle"/>: the hinge axis carried by the swing against the new leg plane's normal, by the excess only).
    /// </summary>
    Quaternion HingeTwist((Vector3 Axis, float Allow) hinge, Vector3 hip, Vector3 newKnee, Vector3 newAnkle, Quaternion q1)
    {
        if (NoHingeTwist) return q1;
        var k1 = newKnee - hip;
        float angle = LegGeometry.HingeTwistAngle(V(k1), V(newAnkle - newKnee), V(q1 * hinge.Axis), HingeSign, hinge.Allow);
        if (angle == 0f) return q1;
        HingeActs++; _hingeActsOwn++;
        return new Quaternion(k1.Normalized(), angle) * q1;
    }

    /// <summary>
    /// Keeps the two legs at least <see cref="LegDistanceFloor"/> apart after they are solved: the legs with a share (0 = held, e.g. a planted boot) have their ankles pushed horizontally away from
    /// the other leg's nearest point and are solved again, the foot keeping its orientation (<see cref="LegGeometry.ApartPushes"/>). Nothing with the rules off, without two legs, or when the legs
    /// are already apart.
    /// </summary>
    void KeepLegsApart(float leftShare, float rightShare)
    {
        if (!_legRules || NoLegApart || _legs is not { Length: 2 } legs || _skeleton is null || !(leftShare + rightShare > 1e-6f)) return;
        var sk = _skeleton;
        for (int pass = 0; pass < ApartIterations; pass++)
        {
            if (!LegGeometry.ApartPushes(Points(legs[0]), Points(legs[1]), NV.Vector3.UnitZ, LegDistanceFloor, leftShare, rightShare, ApartMaxPush, out var pushL, out var pushR)) return;
            ApartActs++; _apartActsOwn++;
            if (pushL != NV.Vector3.Zero) SolveLeg(legs[0], sk.GetBoneGlobalPose(legs[0].Foot).Origin + G(pushL));
            if (pushR != NV.Vector3.Zero) SolveLeg(legs[1], sk.GetBoneGlobalPose(legs[1].Foot).Origin + G(pushR));
        }
    }

    LegPoints Points(Leg leg)
    {
        var sk = _skeleton!;
        return new LegPoints(V(sk.GetBoneGlobalPose(leg.Thigh).Origin), V(sk.GetBoneGlobalPose(leg.Calf).Origin), V(sk.GetBoneGlobalPose(leg.Foot).Origin),
            leg.Toe >= 0 ? V(sk.GetBoneGlobalPose(leg.Toe).Origin) : (NV.Vector3?)null);
    }

    /// <summary>
    /// Test aid (<c>--feel-trace</c>): the drawn legs' measures in skeleton space (Z up): lateral ankle separation and leg-to-leg distance (cm), per knee the flexion, the hinge deviation
    /// and the bend direction against the hips' forward (degrees; NaN for a straight leg), and this viewer's hinge and separation acts so far.
    /// Columns: sep_cm,legdist_cm,l_flex,l_hinge,l_kfwd,r_flex,r_hinge,r_kfwd,hinge_acts,apart_acts.
    /// </summary>
    public string LegTraceColumns()
    {
        ResolveLegs();
        if (_legs is not { Length: 2 } legs || _skeleton is null) return "nan,nan,nan,nan,nan,nan,nan,nan,0,0";
        var l = Points(legs[0]); var r = Points(legs[1]);
        var up = NV.Vector3.UnitZ;
        var right = LegGeometry.HipRight(l.Hip, r.Hip, up);
        float sep = LegGeometry.LateralSeparation(l.Hip, r.Hip, l.Ankle, r.Ankle, up);
        float dist = LegGeometry.LegDistance(l, r);
        string K(Leg leg, LegPoints p, bool left)
        {
            var axis = V((_skeleton.GetBoneGlobalPose(leg.Thigh).Basis.GetRotationQuaternion() * leg.HingeInThigh).Normalized());
            var k = LegGeometry.Knee(p.Hip, p.Knee, p.Ankle, axis, HingeSign, right, up, left);
            return string.Create(CultureInfo.InvariantCulture, $"{k.FlexDegrees:F1},{k.HingeDegrees:F1},{k.ForwardDegrees:F1}");
        }
        return string.Create(CultureInfo.InvariantCulture, $"{sep * 100f:F2},{dist * 100f:F2},") + K(legs[0], l, true) + "," + K(legs[1], r, false) + $",{_hingeActsOwn},{_apartActsOwn}";
    }

    static NV.Vector3 V(Vector3 v) => new(v.X, v.Y, v.Z);
    static Vector3 G(NV.Vector3 v) => new(v.X, v.Y, v.Z);
}

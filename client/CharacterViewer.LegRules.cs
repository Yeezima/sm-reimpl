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
    int _hingeActsOwn, _apartActsOwn;

    /// <summary>The bend direction for a solve with the leg rules on: the pose's bend (perpendicular to <paramref name="u"/>) unless it leaves the hinge by more than the allowance.</summary>
    Vector3 HingeBend(Leg leg, Transform3D thigh, Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 u, Vector3 bend)
    {
        var axis = (thigh.Basis.GetRotationQuaternion() * leg.HingeInThigh).Normalized();
        float allow = HingeAllowance(axis, hip, knee, ankle);
        var r = LegGeometry.HingeBend(V(bend), V(u), V(axis), HingeSign, allow, out bool changed);
        if (changed) { HingeActs++; _hingeActsOwn++; }
        var b = G(r);
        if (b.LengthSquared() < 1e-8f) b = u.Cross(Vector3.Right).LengthSquared() > 1e-6f ? u.Cross(Vector3.Right) : u.Cross(Vector3.Up);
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
    /// the allowance (the hinge axis carried by the swing against the new leg plane's normal), by the excess only.
    /// </summary>
    Quaternion HingeTwist(Leg leg, Transform3D thigh, Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 newKnee, Vector3 newAnkle, Quaternion q1)
    {
        if (NoHingeTwist) return q1;
        var k1 = newKnee - hip;
        var n = k1.Cross(newAnkle - newKnee);
        if (k1.LengthSquared() < 1e-8f || n.LengthSquared() < 1e-10f) return q1;
        k1 = k1.Normalized(); n = n.Normalized();
        // Straight enough legs have no plane to keep.
        float flex = Mathf.RadToDeg(MathF.Acos(Math.Clamp(k1.Dot((newAnkle - newKnee).Normalized()), -1f, 1f)));
        if (flex < LegGeometry.StraightFlexDegrees) return q1;
        var axis0 = (thigh.Basis.GetRotationQuaternion() * leg.HingeInThigh).Normalized();
        float allow = HingeAllowance(axis0, hip, knee, ankle);
        var h = (q1 * axis0) * HingeSign;
        var hp = h - k1 * h.Dot(k1);
        if (hp.LengthSquared() < 1e-8f) return q1;
        hp = hp.Normalized();
        float phi = MathF.Atan2(hp.Cross(n).Dot(k1), hp.Dot(n));   // signed angle from the carried axis to the plane normal, about the thigh
        float excess = MathF.Abs(phi) - Mathf.DegToRad(allow);
        if (excess <= 0f) return q1;
        HingeActs++; _hingeActsOwn++;
        return new Quaternion(k1, MathF.Sign(phi) * excess) * q1;
    }

    /// <summary>
    /// Keeps the two legs at least <see cref="LegDistanceFloor"/> apart after they are solved: the legs with a share (0 = held, e.g. a planted boot) have their ankles pushed horizontally away from
    /// the other leg's nearest point and are solved again, the foot keeping its orientation. Nothing with the rules off, without two legs, or when the legs are already apart.
    /// </summary>
    void KeepLegsApart(float leftShare, float rightShare)
    {
        if (!_legRules || NoLegApart || _legs is not { Length: 2 } legs || _skeleton is null || !(leftShare + rightShare > 1e-6f)) return;
        var sk = _skeleton;
        for (int pass = 0; pass < ApartIterations; pass++)
        {
            var l = Points(legs[0]); var r = Points(legs[1]);
            if (!Nearest(l, r, out float d, out var cl, out var cr, out float alongL, out float alongR) || d >= LegDistanceFloor) return;
            var dir = cl - cr;
            dir.Z = 0f;
            if (dir.LengthSquared() < 1e-8f)
            {
                // Touching: apart along the hips' axis (left hip to right hip).
                dir = sk.GetBoneGlobalPose(legs[0].Thigh).Origin - sk.GetBoneGlobalPose(legs[1].Thigh).Origin;
                dir.Z = 0f;
                if (dir.LengthSquared() < 1e-8f) return;
            }
            dir = dir.Normalized();
            float missing = LegDistanceFloor - d + 0.005f, total = leftShare + rightShare;
            ApartActs++; _apartActsOwn++;
            for (int i = 0; i < 2; i++)
            {
                float share = i == 0 ? leftShare : rightShare;
                if (share <= 0f) continue;
                // The ankle moves more than the nearest point when that point is up the leg (the leg turns about the hip); a contact at the top of the thigh is not the ankle's to fix.
                float alongRaw = i == 0 ? alongL : alongR;
                if (alongRaw < 0.15f) continue;
                float along = Math.Clamp(alongRaw, 0.35f, 1f);
                var ankle = sk.GetBoneGlobalPose(legs[i].Foot).Origin;
                var push = (i == 0 ? dir : -dir) * MathF.Min(missing * share / total / along, ApartMaxPush);
                SolveLeg(legs[i], ankle + push);
            }
        }
    }

    LegPoints Points(Leg leg)
    {
        var sk = _skeleton!;
        return new LegPoints(V(sk.GetBoneGlobalPose(leg.Thigh).Origin), V(sk.GetBoneGlobalPose(leg.Calf).Origin), V(sk.GetBoneGlobalPose(leg.Foot).Origin),
            leg.Toe >= 0 ? V(sk.GetBoneGlobalPose(leg.Toe).Origin) : (NV.Vector3?)null);
    }

    /// <summary>The nearest points of two legs' segments (skeleton space), their distance, and how far down each leg (0 hip, 1 ankle or beyond) the nearest point is.</summary>
    static bool Nearest(LegPoints l, LegPoints r, out float distance, out Vector3 onLeft, out Vector3 onRight, out float alongLeft, out float alongRight)
    {
        distance = float.MaxValue; onLeft = onRight = Vector3.Zero; alongLeft = alongRight = 1f;
        var ls = Segs(l); var rs = Segs(r);
        float lenL = l.Hip.Equals(l.Ankle) ? 1f : NV.Vector3.Distance(l.Hip, l.Knee) + NV.Vector3.Distance(l.Knee, l.Ankle);
        float lenR = r.Hip.Equals(r.Ankle) ? 1f : NV.Vector3.Distance(r.Hip, r.Knee) + NV.Vector3.Distance(r.Knee, r.Ankle);
        bool any = false;
        for (int i = 0; i < ls.Length; i++)
            for (int j = 0; j < rs.Length; j++)
            {
                Closest(ls[i].A, ls[i].B, rs[j].A, rs[j].B, out var pa, out var pb, out float sa, out float sb);
                float d = NV.Vector3.Distance(pa, pb);
                if (d >= distance) continue;
                any = true; distance = d; onLeft = G(pa); onRight = G(pb);
                alongLeft = (ls[i].Start + sa * NV.Vector3.Distance(ls[i].A, ls[i].B)) / MathF.Max(lenL, 1e-3f);
                alongRight = (rs[j].Start + sb * NV.Vector3.Distance(rs[j].A, rs[j].B)) / MathF.Max(lenR, 1e-3f);
            }
        return any;
    }

    static (NV.Vector3 A, NV.Vector3 B, float Start)[] Segs(LegPoints p)
    {
        float thigh = NV.Vector3.Distance(p.Hip, p.Knee), calf = NV.Vector3.Distance(p.Knee, p.Ankle);
        return p.Toe is { } t ? [(p.Hip, p.Knee, 0f), (p.Knee, p.Ankle, thigh), (p.Ankle, t, thigh + calf)] : [(p.Hip, p.Knee, 0f), (p.Knee, p.Ankle, thigh)];
    }

    /// <summary>Closest points of segments [p1, q1] and [p2, q2] with their parameters (0 to 1).</summary>
    static void Closest(NV.Vector3 p1, NV.Vector3 q1, NV.Vector3 p2, NV.Vector3 q2, out NV.Vector3 c1, out NV.Vector3 c2, out float s, out float t)
    {
        NV.Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = NV.Vector3.Dot(d1, d1), e = NV.Vector3.Dot(d2, d2), f = NV.Vector3.Dot(d2, r);
        if (a <= 1e-10f && e <= 1e-10f) { s = t = 0f; }
        else if (a <= 1e-10f) { s = 0f; t = Math.Clamp(f / e, 0f, 1f); }
        else
        {
            float c = NV.Vector3.Dot(d1, r);
            if (e <= 1e-10f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
            else
            {
                float b = NV.Vector3.Dot(d1, d2), denom = a * e - b * b;
                s = denom > 1e-10f ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
                else if (t > 1f) { t = 1f; s = Math.Clamp((b - c) / a, 0f, 1f); }
            }
        }
        c1 = p1 + d1 * s; c2 = p2 + d2 * t;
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

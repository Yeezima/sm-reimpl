using System.Numerics;
using SmFormats.Havok;

namespace SmContent;

/// <summary>
/// Leg geometry rules for the drawn marine (batch strafe-legs-1206; client presentation; engine-free so the client, smtool and the tests share it). Three measures of a
/// pose's two legs, and two rules built on them:
/// <list type="bullet">
/// <item><b>Lateral ankle separation</b> (<see cref="LateralSeparation"/>): the right ankle minus the left ankle along the hips' right axis (the horizontal line from the left
/// hip joint to the right one). Positive while each ankle stays on its own side; negative when the legs cross.</item>
/// <item><b>Leg-to-leg distance</b> (<see cref="LegDistance"/>): the smallest distance between the two legs' segments (thigh hip-knee, calf knee-ankle, foot ankle-toe).</item>
/// <item><b>Knee hinge</b> (<see cref="Knee"/>): the knee's flexion and how far its bend leaves the plane of the original's knee hinge. The marine rig's foot-IK driver
/// (<c>hkbFootIkDriverInfo</c>, read from the install: research section 3) names the knee axis as the calf's local Z with knee limits 0 to 180 degrees; a calf that turns
/// only about that axis keeps its local Z fixed in the thigh's frame, so the hinge axis is the thigh's rotation applied to the reference pose's calf-local Z
/// (<see cref="HingeInThigh"/>). A knee that bends the other way (reversed) or out of that plane (sideways) breaks the hinge.</item>
/// </list>
/// The rules act only where a pose breaks them beyond what the original clips themselves reach (owner, 2026-12-06: "Allow what SM1 does"; the baseline of
/// <see cref="Measure"/> over the clips): <see cref="KeepApart"/> moves wanted ankles apart along the hips' axis, <see cref="HingeBend"/> turns an IK knee bend back
/// into the hinge's plane. Any frame: positions in one space, <paramref name="up"/> its up axis (the rig: X right, Y forward, Z up; Godot: Y up).
/// </summary>
public static class LegGeometry
{
    /// <summary>The hips' right axis: horizontal, from the left hip joint to the right one. Zero when the hips are on one vertical line.</summary>
    public static Vector3 HipRight(Vector3 leftHip, Vector3 rightHip, Vector3 up)
    {
        var d = rightHip - leftHip;
        d -= up * Vector3.Dot(d, up);
        float l = d.Length();
        return l > 1e-5f ? d / l : Vector3.Zero;
    }

    /// <summary>The right ankle minus the left along the hips' right axis (m): positive while the legs do not cross.</summary>
    public static float LateralSeparation(Vector3 leftHip, Vector3 rightHip, Vector3 leftAnkle, Vector3 rightAnkle, Vector3 up) =>
        Vector3.Dot(rightAnkle - leftAnkle, HipRight(leftHip, rightHip, up));

    /// <summary>The smallest distance between the segments of the two legs (thigh, calf, foot; m). A leg given without a toe has no foot segment.</summary>
    public static float LegDistance(LegPoints left, LegPoints right)
    {
        Span<(Vector3 A, Vector3 B)> l = stackalloc (Vector3, Vector3)[3];
        Span<(Vector3 A, Vector3 B)> r = stackalloc (Vector3, Vector3)[3];
        int nl = Segments(left, l), nr = Segments(right, r);
        float best = float.MaxValue;
        for (int i = 0; i < nl; i++)
            for (int j = 0; j < nr; j++)
                best = MathF.Min(best, SegmentDistance(l[i].A, l[i].B, r[j].A, r[j].B));
        return best;
    }

    static int Segments(LegPoints p, Span<(Vector3, Vector3)> into)
    {
        into[0] = (p.Hip, p.Knee); into[1] = (p.Knee, p.Ankle);
        if (p.Toe is { } toe) { into[2] = (p.Ankle, toe); return 3; }
        return 2;
    }

    /// <summary>The distance between segments [p1, q1] and [p2, q2] (closest points, clamped to the segments).</summary>
    public static float SegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
    {
        ClosestPoints(p1, q1, p2, q2, out var c1, out var c2, out _, out _);
        return (c1 - c2).Length();
    }

    /// <summary>
    /// The knee of one leg: <see cref="KneeMeasure.FlexDegrees"/> 0 for a straight leg (the original's limits allow 0 to 180), and <see cref="KneeMeasure.HingeDegrees"/>, the angle between the
    /// leg plane's normal (hip-knee x knee-ankle) and the hinge axis times <paramref name="sign"/> (the side the clips bend to; <see cref="HingeSign"/>): 0 on the hinge, 90 sideways,
    /// 180 reversed. NaN hinge for a nearly straight leg (under <see cref="StraightFlexDegrees"/>), where the plane is not defined.
    /// <see cref="KneeMeasure.ForwardDegrees"/>: the knee's bend direction (the knee's offset from the hip-ankle line) against the hips' forward axis, positive outward (left knee to the
    /// left, right knee to the right), 0 straight ahead, ±180 behind.
    /// </summary>
    public static KneeMeasure Knee(Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 hingeAxis, float sign, Vector3 hipRight, Vector3 up, bool leftLeg)
    {
        Vector3 thigh = knee - hip, shin = ankle - knee;
        float lt = thigh.Length(), ls = shin.Length();
        if (lt < 1e-5f || ls < 1e-5f) return new KneeMeasure(float.NaN, float.NaN, float.NaN);
        float flex = MathF.Acos(Math.Clamp(Vector3.Dot(thigh / lt, shin / ls), -1f, 1f)) * 180f / MathF.PI;
        float hinge = float.NaN, forward = float.NaN;
        if (flex >= StraightFlexDegrees)
        {
            var n = Vector3.Cross(thigh, shin);
            var h = hingeAxis * sign;
            if (n.LengthSquared() > 1e-12f && h.LengthSquared() > 1e-12f)
                hinge = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(n), Vector3.Normalize(h)), -1f, 1f)) * 180f / MathF.PI;
            var u = ankle - hip;
            if (u.LengthSquared() > 1e-10f)
            {
                u = Vector3.Normalize(u);
                var bend = thigh - u * Vector3.Dot(thigh, u);
                var fwd = Vector3.Cross(up, hipRight);
                var outward = leftLeg ? -hipRight : hipRight;
                if (bend.LengthSquared() > 1e-10f && fwd.LengthSquared() > 1e-10f)
                    forward = MathF.Atan2(Vector3.Dot(bend, outward), Vector3.Dot(bend, fwd)) * 180f / MathF.PI;
            }
        }
        return new KneeMeasure(flex, hinge, forward);
    }

    /// <summary>Below this knee flexion (degrees) the leg counts as straight: its hinge plane is not measured.</summary>
    public const float StraightFlexDegrees = 5f;

    /// <summary>The hinge axis expressed in the thigh's frame: the reference pose's calf rotation (relative to the thigh) applied to the knee axis in the calf's frame.</summary>
    public static Vector3 HingeInThigh(Quaternion calfReferenceLocal, Vector3 kneeAxisInCalf) => Vector3.Normalize(Vector3.Transform(kneeAxisInCalf, calfReferenceLocal));

    /// <summary>The original's knee axis in the calf's frame (the rig's <c>hkbFootIkDriverInfo</c> leg: (0, 0, 1); interpretation of the Havok 2010 layout, research section 3).</summary>
    public static readonly Vector3 KneeAxisInCalf = Vector3.UnitZ;

    /// <summary>The sign that turns the hinge axis into the leg plane's normal for a knee bent the clips' way: +1 when hip-knee x knee-ankle points along the axis.</summary>
    public static float HingeSign(Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 hingeAxis) =>
        Vector3.Dot(Vector3.Cross(knee - hip, ankle - knee), hingeAxis) >= 0f ? 1f : -1f;

    /// <summary>
    /// The knee bend an IK solve should use: <paramref name="current"/> (the pose's bend, perpendicular to the hip-to-ankle direction <paramref name="u"/>) when it is within
    /// <paramref name="toleranceDegrees"/> of the hinge's bend (u x sign·axis), else turned about <paramref name="u"/> toward the hinge's bend until it is at that tolerance; the hinge's
    /// bend itself when <paramref name="current"/> is zero (a straight leg). Returns a unit vector, or <paramref name="current"/> normalised when the hinge gives no direction (u along
    /// the axis). <paramref name="changed"/> says whether the rule acted.
    /// </summary>
    public static Vector3 HingeBend(Vector3 current, Vector3 u, Vector3 hingeAxis, float sign, float toleranceDegrees, out bool changed)
    {
        changed = false;
        // Review M2 (repair round 1): a non-finite input passes every "too small" guard and reached MathF.Sign(NaN), which throws inside the pose; it is left as it is instead.
        if (!Finite(current) || !Finite(u) || !Finite(hingeAxis) || !float.IsFinite(sign) || !float.IsFinite(toleranceDegrees)) return current;
        var want = Vector3.Cross(u, hingeAxis * sign);
        bool hasCurrent = current.LengthSquared() > 1e-10f;
        if (want.LengthSquared() < 1e-8f) return hasCurrent ? Vector3.Normalize(current) : current;
        want = Vector3.Normalize(want);
        if (!hasCurrent) { changed = true; return want; }
        var cur = Vector3.Normalize(current);
        float angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(want, cur), u), Vector3.Dot(want, cur));   // signed angle from want to cur about u
        float tol = toleranceDegrees * MathF.PI / 180f;
        if (!float.IsFinite(angle) || MathF.Abs(angle) <= tol) return cur;
        changed = true;
        float to = MathF.Sign(angle) * tol;
        return Vector3.Normalize(Vector3.Transform(want, Quaternion.CreateFromAxisAngle(u, to)));
    }

    /// <summary>
    /// The thigh twist that keeps a solved knee on the hinge (radians, signed, about the new thigh direction; 0 for none): <paramref name="carriedAxis"/> is the hinge axis after the thigh's swing,
    /// <paramref name="newThigh"/> and <paramref name="newShin"/> the solved hip-to-knee and knee-to-ankle. When the leg plane's normal is more than <paramref name="allowDegrees"/> from the carried
    /// axis (times <paramref name="sign"/>) about the thigh, the twist turns it back by the excess only, so the knee stays where the solve put it. 0 for a straight leg (under
    /// <see cref="StraightFlexDegrees"/>), a degenerate or non-finite input (review M2). The client applies it as a rotation about the normalised <paramref name="newThigh"/>.
    /// </summary>
    public static float HingeTwistAngle(Vector3 newThigh, Vector3 newShin, Vector3 carriedAxis, float sign, float allowDegrees)
    {
        if (!Finite(newThigh) || !Finite(newShin) || !Finite(carriedAxis) || !float.IsFinite(sign) || !float.IsFinite(allowDegrees)) return 0f;
        var n = Vector3.Cross(newThigh, newShin);
        if (newThigh.LengthSquared() < 1e-8f || n.LengthSquared() < 1e-10f || newShin.LengthSquared() < 1e-10f) return 0f;
        var k1 = Vector3.Normalize(newThigh); n = Vector3.Normalize(n);
        float flex = MathF.Acos(Math.Clamp(Vector3.Dot(k1, Vector3.Normalize(newShin)), -1f, 1f)) * 180f / MathF.PI;
        if (flex < StraightFlexDegrees) return 0f;   // straight enough legs have no plane to keep
        var h = carriedAxis * sign;
        var hp = h - k1 * Vector3.Dot(h, k1);
        if (hp.LengthSquared() < 1e-8f) return 0f;
        hp = Vector3.Normalize(hp);
        float phi = MathF.Atan2(Vector3.Dot(Vector3.Cross(hp, n), k1), Vector3.Dot(hp, n));   // signed angle from the carried axis to the plane normal, about the thigh
        if (!float.IsFinite(phi)) return 0f;
        float excess = MathF.Abs(phi) - allowDegrees * MathF.PI / 180f;
        return excess > 0f ? (phi < 0f ? -excess : excess) : 0f;
    }

    /// <summary>
    /// The nearest points of two legs' segments (thigh, calf, foot), their distance, and how far down each leg the nearest point is (0 at the hip, 1 at the ankle, over 1 on the foot).
    /// False when either leg has no segment of finite length. Allocates nothing (review M5).
    /// </summary>
    public static bool NearestPoints(LegPoints left, LegPoints right, out float distance, out Vector3 onLeft, out Vector3 onRight, out float alongLeft, out float alongRight)
    {
        distance = float.MaxValue; onLeft = onRight = Vector3.Zero; alongLeft = alongRight = 1f;
        Span<(Vector3 A, Vector3 B)> l = stackalloc (Vector3, Vector3)[3];
        Span<(Vector3 A, Vector3 B)> r = stackalloc (Vector3, Vector3)[3];
        int nl = Segments(left, l), nr = Segments(right, r);
        float lenL = left.Hip.Equals(left.Ankle) ? 1f : Vector3.Distance(left.Hip, left.Knee) + Vector3.Distance(left.Knee, left.Ankle);
        float lenR = right.Hip.Equals(right.Ankle) ? 1f : Vector3.Distance(right.Hip, right.Knee) + Vector3.Distance(right.Knee, right.Ankle);
        bool any = false;
        float startL = 0f;
        for (int i = 0; i < nl; i++)
        {
            float segL = Vector3.Distance(l[i].A, l[i].B), startR = 0f;
            for (int j = 0; j < nr; j++)
            {
                float segR = Vector3.Distance(r[j].A, r[j].B);
                ClosestPoints(l[i].A, l[i].B, r[j].A, r[j].B, out var pa, out var pb, out float sa, out float sb);
                float d = Vector3.Distance(pa, pb);
                if (d < distance)
                {
                    any = true; distance = d; onLeft = pa; onRight = pb;
                    alongLeft = (startL + sa * segL) / MathF.Max(lenL, 1e-3f);
                    alongRight = (startR + sb * segR) / MathF.Max(lenR, 1e-3f);
                }
                startR += segR;
            }
            startL += segL;
        }
        return any;
    }

    /// <summary>A separation contact high on a leg (its nearest point under this share of the way from the hip to the ankle) is not the ankle's to fix (ours).</summary>
    public const float ApartAlongSkip = 0.15f;

    /// <summary>The ankle's push is the missing distance divided by how far down the leg the contact is, never by less than this (ours): at most about 2.9 times the missing distance.</summary>
    public const float ApartLeverMin = 0.35f;

    /// <summary>A separation push aims this far past the floor (m; ours), so the next pass does not find the same contact at the floor's edge.</summary>
    public const float ApartMargin = 0.005f;

    /// <summary>
    /// One pass of the leg separation (the client's leg rules): when the two legs' segments come closer than <paramref name="floor"/>, the horizontal ankle pushes (perpendicular to
    /// <paramref name="up"/>) that move them apart, away from the other leg's nearest point (touching: along the hips' axis), shared by <paramref name="leftShare"/> / <paramref name="rightShare"/>
    /// (0 = held), scaled by how far down the leg the contact is (<see cref="ApartLeverMin"/>, <see cref="ApartAlongSkip"/>) and capped at <paramref name="maxPush"/>.
    /// Returns false when the legs are apart (or the input is degenerate): nothing to do. True with zero pushes when the contact is no ankle's to fix.
    /// </summary>
    public static bool ApartPushes(LegPoints left, LegPoints right, Vector3 up, float floor, float leftShare, float rightShare, float maxPush, out Vector3 pushLeft, out Vector3 pushRight)
    {
        pushLeft = pushRight = Vector3.Zero;
        float total = leftShare + rightShare;
        if (!(total > 1e-6f)) return false;
        if (!NearestPoints(left, right, out float d, out var cl, out var cr, out float alongL, out float alongR) || !(d < floor)) return false;
        var dir = cl - cr;
        dir -= up * Vector3.Dot(dir, up);
        if (dir.LengthSquared() < 1e-8f)
        {
            dir = left.Hip - right.Hip;   // touching: apart along the hips' axis (right hip to left hip, for the left leg)
            dir -= up * Vector3.Dot(dir, up);
            if (dir.LengthSquared() < 1e-8f) return false;
        }
        dir = Vector3.Normalize(dir);
        float missing = floor - d + ApartMargin;
        for (int i = 0; i < 2; i++)
        {
            float share = i == 0 ? leftShare : rightShare;
            float alongRaw = i == 0 ? alongL : alongR;
            if (share <= 0f || alongRaw < ApartAlongSkip) continue;
            float along = Math.Clamp(alongRaw, ApartLeverMin, 1f);
            var push = (i == 0 ? dir : -dir) * MathF.Min(missing * share / total / along, maxPush);
            if (i == 0) pushLeft = push; else pushRight = push;
        }
        return true;
    }

    static void ClosestPoints(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out Vector3 c1, out Vector3 c2, out float s, out float t)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        if (a <= 1e-10f && e <= 1e-10f) { s = t = 0f; }
        else if (a <= 1e-10f) { s = 0f; t = Math.Clamp(f / e, 0f, 1f); }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= 1e-10f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
            else
            {
                float b = Vector3.Dot(d1, d2), denom = a * e - b * b;
                s = denom > 1e-10f ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Math.Clamp(-c / a, 0f, 1f); }
                else if (t > 1f) { t = 1f; s = Math.Clamp((b - c) / a, 0f, 1f); }
            }
        }
        c1 = p1 + d1 * s; c2 = p2 + d2 * t;
    }

    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>
    /// Keeps two wanted ankles at least <paramref name="minSeparation"/> apart along the hips' right axis (right minus left): when they are closer (or crossed), they are moved apart along
    /// that axis, shared by <paramref name="leftShare"/> / <paramref name="rightShare"/> (0 = the ankle is held, e.g. a planted boot; both 0 or the axis undefined: unchanged).
    /// Returns the separation it found before acting.
    /// </summary>
    public static float KeepApart(ref Vector3 leftAnkle, ref Vector3 rightAnkle, Vector3 leftHip, Vector3 rightHip, Vector3 up, float minSeparation, float leftShare = 1f, float rightShare = 1f)
    {
        var right = HipRight(leftHip, rightHip, up);
        float sep = Vector3.Dot(rightAnkle - leftAnkle, right);
        if (right == Vector3.Zero || sep >= minSeparation) return sep;
        float total = leftShare + rightShare;
        if (!(total > 1e-6f)) return sep;
        float missing = minSeparation - sep;
        leftAnkle -= right * (missing * leftShare / total);
        rightAnkle += right * (missing * rightShare / total);
        return sep;
    }

    /// <summary>
    /// The baseline of a set of clips: per clip, the smallest lateral ankle separation and leg-to-leg distance any of its sampled frames reaches, the largest hinge deviation and
    /// the outward / inward extremes of the knee's bend direction (bent legs only), and how much the hinge axis in the thigh's frame wanders (a check that the knee is a hinge
    /// about the calf's local Z). Read-only: the clips are sampled and posed by forward kinematics from the skeleton's reference pose.
    /// </summary>
    public static LegClipBaseline? Measure(HavokSkeleton skeleton, string name, HavokBoundAnimation clip, int samples = 32, LegBones? bones = null)
    {
        bones ??= LegBones.Marine;
        var ix = bones.Resolve(skeleton);
        if (ix is null || samples < 2) return null;
        var (lh, lk, la, lt, rh, rk, ra, rt) = ix.Value;
        var up = Vector3.UnitZ;
        var lHinge = HingeInThigh(skeleton.ReferencePose[lk].Rotation, KneeAxisInCalf);
        var rHinge = HingeInThigh(skeleton.ReferencePose[rk].Rotation, KneeAxisInCalf);
        float duration = clip.Animation.Duration;
        var local = new HavokTransform[skeleton.BoneNames.Count];
        float minSep = float.MaxValue, minDist = float.MaxValue, maxHinge = 0f, maxOut = float.MinValue, minOut = float.MaxValue, maxFlex = 0f, axisWander = 0f;
        float lSign = 0f, rSign = 0f;
        for (int i = 0; i < samples; i++)
        {
            for (int b = 0; b < local.Length; b++) local[b] = skeleton.ReferencePose[b];
            var sampled = clip.Animation.Sample(duration * i / samples);
            for (int t = 0; t < sampled.Length; t++)
                if ((uint)clip.TrackToBone[t] < (uint)local.Length) local[clip.TrackToBone[t]] = sampled[t];
            var m = skeleton.ModelSpace(local);
            Vector3 P(int b) => m[b].Translation;
            var right = HipRight(P(lh), P(rh), up);
            minSep = MathF.Min(minSep, LateralSeparation(P(lh), P(rh), P(la), P(ra), up));
            minDist = MathF.Min(minDist, LegDistance(new LegPoints(P(lh), P(lk), P(la), P(lt)), new LegPoints(P(rh), P(rk), P(ra), P(rt))));
            foreach (var (hip, knee, ankle, hingeLocal, left) in new[] { (lh, lk, la, lHinge, true), (rh, rk, ra, rHinge, false) })
            {
                var thighRot = Quaternion.CreateFromRotationMatrix(m[hip]);
                var axis = Vector3.Normalize(Vector3.Transform(hingeLocal, thighRot));
                // The calf's own local Z in model space against the thigh-frame axis: 0 when the knee turns only about it.
                var calfZ = Vector3.Normalize(Vector3.Transform(KneeAxisInCalf, Quaternion.CreateFromRotationMatrix(m[knee])));
                axisWander = MathF.Max(axisWander, MathF.Acos(Math.Clamp(Vector3.Dot(axis, calfZ), -1f, 1f)) * 180f / MathF.PI);
                var k0 = Knee(P(hip), P(knee), P(ankle), axis, 1f, right, up, left);
                if (!float.IsNaN(k0.HingeDegrees)) { if (left) lSign += k0.HingeDegrees < 90f ? 1 : -1; else rSign += k0.HingeDegrees < 90f ? 1 : -1; }
                maxFlex = MathF.Max(maxFlex, k0.FlexDegrees);
                if (!float.IsNaN(k0.ForwardDegrees)) { maxOut = MathF.Max(maxOut, k0.ForwardDegrees); minOut = MathF.Min(minOut, k0.ForwardDegrees); }
            }
        }
        // Second pass for the hinge deviation against the clip's own majority sign (so a clip-wide sign shows as 0, an odd frame as its deviation).
        float lS = lSign >= 0 ? 1f : -1f, rS = rSign >= 0 ? 1f : -1f;
        for (int i = 0; i < samples; i++)
        {
            for (int b = 0; b < local.Length; b++) local[b] = skeleton.ReferencePose[b];
            var sampled = clip.Animation.Sample(duration * i / samples);
            for (int t = 0; t < sampled.Length; t++)
                if ((uint)clip.TrackToBone[t] < (uint)local.Length) local[clip.TrackToBone[t]] = sampled[t];
            var m = skeleton.ModelSpace(local);
            Vector3 P(int b) => m[b].Translation;
            var right = HipRight(P(lh), P(rh), up);
            foreach (var (hip, knee, ankle, hingeLocal, left, sgn) in new[] { (lh, lk, la, lHinge, true, lS), (rh, rk, ra, rHinge, false, rS) })
            {
                var axis = Vector3.Normalize(Vector3.Transform(hingeLocal, Quaternion.CreateFromRotationMatrix(m[hip])));
                var k = Knee(P(hip), P(knee), P(ankle), axis, sgn, right, up, left);
                if (!float.IsNaN(k.HingeDegrees)) maxHinge = MathF.Max(maxHinge, k.HingeDegrees);
            }
        }
        return new LegClipBaseline(name, duration, minSep, minDist, maxHinge, minOut == float.MaxValue ? float.NaN : minOut, maxOut == float.MinValue ? float.NaN : maxOut, maxFlex, axisWander, lS, rS);
    }
}

/// <summary>One leg's joint positions (the toe optional).</summary>
public readonly record struct LegPoints(Vector3 Hip, Vector3 Knee, Vector3 Ankle, Vector3? Toe);

/// <summary>A knee's measures (degrees): flexion (0 straight), deviation from the hinge (0 on it, 180 reversed; NaN when straight), bend direction against the hips' forward (+ outward).</summary>
public readonly record struct KneeMeasure(float FlexDegrees, float HingeDegrees, float ForwardDegrees);

/// <summary>A clip's leg baseline (<see cref="LegGeometry.Measure"/>): metres and degrees; the hinge signs the clip bends each knee to.</summary>
public sealed record LegClipBaseline(string Clip, float Duration, float MinLateralSeparation, float MinLegDistance, float MaxHingeDegrees, float MinKneeForwardDegrees,
    float MaxKneeForwardDegrees, float MaxFlexDegrees, float HingeAxisWanderDegrees, float LeftHingeSign, float RightHingeSign);

/// <summary>The bone names of the two legs (hip = thigh joint, knee = calf joint, ankle = foot joint, toe).</summary>
public sealed record LegBones(string LeftThigh, string LeftCalf, string LeftFoot, string LeftToe, string RightThigh, string RightCalf, string RightFoot, string RightToe)
{
    public static readonly LegBones Marine = new("RIG_L_Thigh", "RIG_L_Calf", "RIG_L_Foot", "RIG_L_Toe", "RIG_R_Thigh", "RIG_R_Calf", "RIG_R_Foot", "RIG_R_Toe");

    public (int, int, int, int, int, int, int, int)? Resolve(HavokSkeleton skeleton)
    {
        int F(string n) { for (int i = 0; i < skeleton.BoneNames.Count; i++) if (string.Equals(skeleton.BoneNames[i], n, StringComparison.OrdinalIgnoreCase)) return i; return -1; }
        var v = (F(LeftThigh), F(LeftCalf), F(LeftFoot), F(LeftToe), F(RightThigh), F(RightCalf), F(RightFoot), F(RightToe));
        return v.Item1 < 0 || v.Item2 < 0 || v.Item3 < 0 || v.Item4 < 0 || v.Item5 < 0 || v.Item6 < 0 || v.Item7 < 0 || v.Item8 < 0 ? null : v;
    }
}

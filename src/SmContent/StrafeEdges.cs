using System.Numerics;

namespace SmContent;

/// <summary>
/// Strafe start and stop rules (batch strafe-legs-1206 milestone L2; ours, client presentation; engine-free so the client and the tests share it). The original has no strafe start,
/// stop, plant or pivot clip: its strafe start and stop are the idle / 8-way run cross-fade (research section 2). Our planted steps keep that cross-fade's clips and add:
/// <list type="bullet">
/// <item><b>Which moves are strafes</b> (<see cref="IsStrafe"/>): a heading whose sideways share is at least <see cref="StrafeLateralShare"/> (30 to 150 degrees off forward, either side:
/// the pure strafes and the four diagonals). Forward and backward runs keep their starts and stops as before.</item>
/// <item><b>Starts</b> (<see cref="StartPhase"/>, a client test aid, off by default): the gait begins on the foot of the strafe's side. The shared gait phase is 0 at the left foot's plant and 0.5 at the right's
/// (<see cref="GaitPhase"/>), so a strafe to the left starts at the right foot's plant (the left boot is free to step out first) and a strafe to the right at the left foot's.</item>
/// <item><b>Stops</b>: a stepping boot goes around the other boot (<see cref="ArcOffset"/>: the straight path bowed sideways, away from the other boot, by as much as it would come closer
/// than <see cref="StepClearance"/>), and the boot whose straight step would pass closest to the other steps first (<see cref="FirstStep"/>).</item>
/// </list>
/// Positions are horizontal in any frame whose ground plane is X / Y (the rig's skeleton space: X right, Y forward, Z up).
/// </summary>
public static class StrafeEdges
{
    /// <summary>The smallest sideways share of a heading (|sin| of its angle off forward) that counts as a strafe: 0.5, 30 degrees (ours).</summary>
    public const float StrafeLateralShare = 0.5f;

    /// <summary>The slowest move (m/s) whose heading counts (below it the heading is noise; ours).</summary>
    public const float HeadingMinSpeed = 0.2f;

    /// <summary>The horizontal distance a stepping boot's ankle keeps from the other boot's ankle (m; ours): the clips' 13 cm leg-to-leg floor plus a boot's half width (about 9 cm).</summary>
    public const float StepClearance = 0.22f;

    /// <summary>The largest sideways bow of a step (m; ours): a step never swings wider than this, however deep the straight path would cut through the other boot.</summary>
    public const float MaxArc = 0.30f;

    /// <summary>The strafe start window (s; ours): the start's own cross-fade (0.15 to 0.333 s) and the damped speed's climb through the walk band fit in it.</summary>
    public const float StartWindowSeconds = 0.6f;

    /// <summary>True when a move with this body-frame velocity (X right, Y forward) is a strafe (<see cref="StrafeLateralShare"/>); false when it is too slow to have a heading.</summary>
    public static bool IsStrafe(float right, float forward)
    {
        float speed = MathF.Sqrt(right * right + forward * forward);
        return float.IsFinite(speed) && speed >= HeadingMinSpeed && MathF.Abs(right) >= StrafeLateralShare * speed;
    }

    /// <summary>The gait phase a strafe start begins at: 0.5 (the right foot's plant) to the left (<paramref name="right"/> &lt; 0), 0 (the left foot's plant) to the right.</summary>
    public static float StartPhase(float right) => right < 0f ? 0.5f : 0f;

    /// <summary>
    /// How far a boot stepping straight from <paramref name="start"/> to <paramref name="end"/> comes closer to <paramref name="other"/> than <see cref="StepClearance"/> (m, horizontal; 0 when it
    /// keeps the clearance all the way).
    /// </summary>
    public static float Intrusion(Vector3 start, Vector3 end, Vector3 other)
    {
        var (d, _, _) = ClosestOnStep(start, end, other);
        return MathF.Max(0f, StepClearance - d);
    }

    /// <summary>
    /// The sideways offset (horizontal, Z 0) of a stepping boot at progress <paramref name="u"/> (0 to 1) of its step from <paramref name="start"/> to <paramref name="end"/>: zero when the straight
    /// path keeps <see cref="StepClearance"/> from <paramref name="other"/>, else a bow away from it (sin(pi u) shaped, at most <see cref="MaxArc"/>) deep enough that the path's closest point
    /// keeps the clearance. A path straight through the other boot bows toward <paramref name="preferSide"/> (e.g. the hips' forward: around the front). The side is decided from this frame's
    /// positions; a step under way passes its latched side (<see cref="ArcSide"/>) to the overload with <c>side</c>.
    /// </summary>
    public static Vector3 ArcOffset(Vector3 start, Vector3 end, Vector3 other, float u, Vector3 preferSide) => ArcOffset(start, end, other, u, preferSide, 0f);

    /// <summary>
    /// As <see cref="ArcOffset(Vector3, Vector3, Vector3, float, Vector3)"/>, the bow on the latched <paramref name="side"/> (+1 to the left of the step's direction, -1 to its right, as
    /// <see cref="ArcSide"/> returns; 0: decided from these positions). Review M4 (repair round 1): a side decided once per step does not flip when the other boot sits within a centimetre of the
    /// path line and the positions drift while the body settles.
    /// </summary>
    public static Vector3 ArcOffset(Vector3 start, Vector3 end, Vector3 other, float u, Vector3 preferSide, float side)
    {
        u = Math.Clamp(u, 0f, 1f);
        if (!Bow(start, end, other, out float missing, out float at, out var along)) return Vector3.Zero;
        float sign = side > 0f ? 1f : side < 0f ? -1f : SideOf(start, end, other, preferSide, along);
        var dir = new Vector3(-along.Y, along.X, 0f) * sign;
        // Review N1 (repair round 2): the bow's depth counts only a boot on the bow's side. Decided afresh the other boot is never on that side (its offset x along the bow is -d inside the step,
        // minus its sideways offset beyond an end), so the depth is the clearance less d, exactly as in L2, and goes to 0 as d reaches the clearance. A boot that drifted onto the latched side
        // (x > 0) needs 2x more (inside the step: the clearance plus x); the extra is held within twice the missing clearance, so the depth still goes to 0 at the clearance (no one-frame pop
        // when the distance crosses it; drifts of more than half the clearance, which a settling body does not make within one step, then keep less than the full clearance).
        var (_, closest, _) = ClosestOnStep(start, end, other);
        float x = Vector3.Dot(Flat(other - closest), dir);
        if (x > 0f) missing += 2f * MathF.Min(x, missing);
        // The bow's height at the closest point is sin(pi at); scale it so that point gains the missing clearance (the closest point rarely sits at an end: a step that only ends near the boot is
        // its landing spot's business, and the bow is capped).
        float shape = MathF.Sin(MathF.PI * Math.Clamp(at, BowAtMin, 1f - BowAtMin));
        float depth = MathF.Min(MaxArc, missing / MathF.Max(shape, BowShapeFloor));
        var r = dir * (depth * MathF.Sin(MathF.PI * u));
        return float.IsFinite(r.X) && float.IsFinite(r.Y) ? r : Vector3.Zero;
    }

    /// <summary>
    /// The side a step bows to (+1 left of its direction, -1 right; <see cref="ArcOffset(Vector3, Vector3, Vector3, float, Vector3, float)"/>), or 0 when the straight path needs no bow (keeps the
    /// clearance, has no length, or a position is not finite). The caller keeps the first non-zero answer for the rest of the step.
    /// </summary>
    public static float ArcSide(Vector3 start, Vector3 end, Vector3 other, Vector3 preferSide) =>
        Bow(start, end, other, out _, out _, out var along) ? SideOf(start, end, other, preferSide, along) : 0f;

    /// <summary>The closest point's share of the step the bow's depth is scaled at is kept within this much of either end (ours): a closest point at an end does not scale the bow without limit.</summary>
    public const float BowAtMin = 0.1f;

    /// <summary>The smallest sin(pi at) the bow's depth is divided by (ours): with <see cref="BowAtMin"/>, a bow is at most 3.3 times the missing clearance (and <see cref="MaxArc"/>).</summary>
    public const float BowShapeFloor = 0.3f;

    static bool Bow(Vector3 start, Vector3 end, Vector3 other, out float missing, out float at, out Vector3 along)
    {
        along = Vector3.Zero; at = 0f;
        var (d, _, t) = ClosestOnStep(start, end, other);
        missing = StepClearance - d;
        if (!(missing > 1e-4f)) return false;
        var step = Flat(end - start);
        float len = step.Length();
        if (!(len >= 1e-4f)) return false;
        along = step / len; at = t;
        return true;
    }

    static float SideOf(Vector3 start, Vector3 end, Vector3 other, Vector3 preferSide, Vector3 along)
    {
        var (_, closest, _) = ClosestOnStep(start, end, other);
        var left = new Vector3(-along.Y, along.X, 0f);
        float s = Vector3.Dot(Flat(closest - other), left);
        if (MathF.Abs(s) < 1e-4f) s = Vector3.Dot(Flat(preferSide), left);
        return s < 0f ? -1f : 1f;
    }

    /// <summary>
    /// Review M3 (repair round 1): whether the relaxed or ready run's blend, entered this frame from a stance that is not a gait, is a start from standing. When the last gait frame is more than
    /// <paramref name="gapSeconds"/> back, only the standing flags count (<paramref name="prevStanding"/>, <paramref name="wasStanding"/>: the body stood planted last frame or this one, as the run start
    /// arms on): a roll, jump, landing, melee, reaction or sprint exit clears them, so such an exit is not a start. A quick return to the gait (within the gap) is a start when the damped speed
    /// had fallen under <paramref name="fromSpeed"/>. Without standing flags (<paramref name="flagsKnown"/> false: turns off, no turn data) the damped speed decides, as before.
    /// </summary>
    public static bool FromStanding(bool prevStanding, bool wasStanding, double sinceGaitSeconds, float damperSpeed, double gapSeconds, float fromSpeed, bool flagsKnown)
    {
        bool slow = damperSpeed < fromSpeed;
        if (!(sinceGaitSeconds > gapSeconds)) return slow;
        return flagsKnown ? prevStanding || wasStanding : true;
    }

    /// <summary>
    /// Review N2 (repair round 2): the speed a start from standing is judged at (m/s, ground). Within <paramref name="gapSeconds"/> of the last gait frame the damped speed
    /// (<paramref name="damperSpeed"/>); after a longer gap the damper still holds that last gait frame's value until it is stepped (it then snaps to the raw speed), so the raw ground speed
    /// (<paramref name="rawSpeed"/>).
    /// </summary>
    public static float StartSpeed(double sinceGaitSeconds, double gapSeconds, float rawSpeed, float damperSpeed) => sinceGaitSeconds > gapSeconds ? rawSpeed : damperSpeed;

    /// <summary>
    /// Which boot steps first in a stop where both are planted: the order whose two straight steps intrude less on the other boot (<see cref="Intrusion"/>: the first step against the other boot
    /// where it stands, the second against the first boot's landing spot); null when both orders keep the clearance alike (within a millimetre), so the caller's usual order holds.
    /// </summary>
    public static int? FirstStep(Vector3 start0, Vector3 end0, Vector3 start1, Vector3 end1)
    {
        float zeroFirst = Intrusion(start0, end0, start1) + Intrusion(start1, end1, end0);
        float oneFirst = Intrusion(start1, end1, start0) + Intrusion(start0, end0, end1);
        if (MathF.Abs(zeroFirst - oneFirst) <= 1e-3f) return null;
        return zeroFirst < oneFirst ? 0 : 1;
    }

    static (float Distance, Vector3 Closest, float At) ClosestOnStep(Vector3 start, Vector3 end, Vector3 other)
    {
        var a = Flat(start); var b = Flat(end); var p = Flat(other);
        var ab = b - a;
        float l2 = ab.LengthSquared();
        float t = l2 > 1e-10f ? Math.Clamp(Vector3.Dot(p - a, ab) / l2, 0f, 1f) : 0f;
        var c = a + ab * t;
        return (Vector3.Distance(c, p), c, t);
    }

    static Vector3 Flat(Vector3 v) => new(v.X, v.Y, 0f);
}

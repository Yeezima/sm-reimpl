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
    /// keeps the clearance. A path straight through the other boot bows toward <paramref name="preferSide"/> (e.g. the hips' forward: around the front).
    /// </summary>
    public static Vector3 ArcOffset(Vector3 start, Vector3 end, Vector3 other, float u, Vector3 preferSide)
    {
        u = Math.Clamp(u, 0f, 1f);
        var (d, closest, at) = ClosestOnStep(start, end, other);
        float missing = StepClearance - d;
        if (!(missing > 1e-4f)) return Vector3.Zero;
        var step = Flat(end - start);
        float len = step.Length();
        if (len < 1e-4f) return Vector3.Zero;
        var along = step / len;
        var side = Flat(closest - other);
        side -= along * Vector3.Dot(side, along);
        if (side.LengthSquared() < 1e-8f)
        {
            side = Flat(preferSide);
            side -= along * Vector3.Dot(side, along);
            if (side.LengthSquared() < 1e-8f) side = new Vector3(-along.Y, along.X, 0f);
        }
        side = Vector3.Normalize(side);
        // The bow's height at the closest point is sin(pi at); scale it so that point gains the missing clearance (the closest point rarely sits at an end: a step that only ends near the boot is
        // its landing spot's business, and the bow is capped).
        float shape = MathF.Sin(MathF.PI * Math.Clamp(at, 0.1f, 0.9f));
        float depth = MathF.Min(MaxArc, missing / MathF.Max(shape, 0.3f));
        return side * (depth * MathF.Sin(MathF.PI * u));
    }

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

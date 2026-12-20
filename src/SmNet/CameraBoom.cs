using System.Numerics;

namespace SmNet;

/// <summary>
/// camera/hop-and-walls (the owner, 2026-11-01: "i don't like its behavior up against walls or other objects"), client presentation only: the place of a follow camera on its
/// collision cast, as a fraction of the cast's length. Pulls in fast and eases back out slowly, after a hold and only for a real gain, so a free distance flickering at an edge
/// (a pillar's corner, a door frame, a railing) moves the camera once instead of pumping it. All numbers are ours: the original's camera collision is not decoded (the rig has no
/// collision data). Tested in <c>CameraBoomTests</c>; <c>--old-camera-collision</c> restores the M40-T6 rule.
/// </summary>
public sealed class CameraBoom
{
    /// <summary>Ours: 1/s, the exponential rate of the pull-in (M40-T6's value).</summary>
    public const float PullRate = 20f;
    /// <summary>Ours: m/s, the pull-in's speed cap (M40-T6's value).</summary>
    public const float PullMaxSpeed = 28f;
    /// <summary>feel/flight-camera (ours, provisional): m/s², the most the pull-in's speed changes per second when a leg is stepped with an acceleration limit (the rig camera's legs):
    /// the 28 m/s cap is reached in 0.1 s (7.8 cm per frame² at 60 fps). <c>--old-boom-pull</c> restores the instant pull.</summary>
    public const float PullAccel = 280f;
    /// <summary>playtest-fixes-1221 (ours, owner direction 2026-12-21 "make the pull in smoother"): m/s, the rig camera's rear pull-in speed cap (<see cref="RearPullRig"/>): at most
    /// 0.1 m a frame at 60 fps on each of its two lines. Before: 28 m/s (0.47 m a frame). <c>--old-camera-pullin</c> restores the legs.</summary>
    public const float RearPullMaxSpeed = 6f;
    /// <summary>playtest-fixes-1221 (ours): m/s², the most the rear pull-in's speed changes in a second, up and down (braked: it slows to a stop at the soft place instead of passing it).
    /// The cap is reached in 0.1 s; 1.7 cm per frame² at 60 fps. Before: 280 m/s² (7.8 cm per frame²) with no braking.</summary>
    public const float RearPullAccel = 60f;
    /// <summary>Ours: seconds the cast must stay free by <see cref="ReleaseMargin"/> before the camera starts back out.</summary>
    public const float ReleaseHold = 0.2f;
    /// <summary>Ours: metres of freed distance that count as a gain; less leaves the camera where it is (hysteresis).</summary>
    public const float ReleaseMargin = 0.15f;
    /// <summary>Ours: 1/s, the exponential rate of growing back out (M40-T6's value).</summary>
    public const float ReleaseRate = 3f;
    /// <summary>Ours: seconds over which the release rate ramps up from nothing, so the way out has no sudden start.</summary>
    public const float ReleaseRamp = 0.25f;
    /// <summary>Ours: m/s, the release's speed cap.</summary>
    public const float ReleaseMaxSpeed = 5f;

    /// <summary>Ours: metres; the crosshair's world point is never taken closer than this to the rig's camera.</summary>
    public const float FocusMin = 4f;
    /// <summary>Ours: metres; and never farther (a shot's reach in the open; the correction at this distance is under a tenth of a degree).</summary>
    public const float FocusMax = 100f;
    /// <summary>Ours: 1/s, how fast the focus distance follows the ray's hit (in log distance, so a hit jumping from far to near turns the camera over a few frames).</summary>
    public const float FocusRate = 12f;
    /// <summary>Ours: radians, the most the view is turned toward the focus (10 degrees: the pivot's 0.64 m to the side at <see cref="FocusMin"/>, about 9 degrees, fits).</summary>
    public const float AimMaxTurn = 10f * MathF.PI / 180f;

    const float VerticalMargin = 0.002f;   // radians kept from straight up or down (about 0.1 degrees, the client's own limit on the view)

    /// <summary>The camera's place on its cast: 0 at the start, 1 at the wanted place.</summary>
    public float Fraction { get; set; } = 1f;
    float _free;   // seconds the cast has been free by the margin
    float _out;    // seconds the release has been running
    float _pullSpeed;   // feel/flight-camera: m/s, the pull-in's speed with an acceleration limit (0 without one)

    /// <summary>The soft free fraction the last <see cref="Step"/> was given (feel/flight-camera: the rig camera's chain coupling, the flight trace).</summary>
    public float LastSoft { get; private set; } = 1f;
    /// <summary>The pull-in's speed (m/s) under an acceleration limit after the last <see cref="Step"/> (0 without one; diagnostics, tests).</summary>
    public float PullSpeed => _pullSpeed;

    /// <summary>
    /// feel/flight-camera: keeps a held place in metres when the cast's length changes (the rig camera's single guard: the legs keep pulling the camera in while the guard holds, so a
    /// fraction of the shrinking line would sink the camera toward the head). A fraction under 1 is rescaled by <paramref name="previousLength"/> ÷ <paramref name="length"/>, at most 1.
    /// </summary>
    public void HoldLength(float previousLength, float length)
    {
        if (Fraction >= 1f || !(previousLength > 1e-3f) || !(length > 1e-3f) || !float.IsFinite(previousLength + length)) return;
        Fraction = MathF.Min(1f, Fraction * previousLength / length);
    }

    /// <summary>feel/flight-camera (fix 5, ours, provisional): m/s, how fast the clear distance may close on the held place and the guard still hold it (<see cref="HoldLengthIfClear"/>);
    /// times the frame's delta, so the tolerance is the same closing speed at every frame rate (0.06 m/s: 1 mm a frame at 60 fps, the fix-4 value).</summary>
    public const float HoldCloseSpeed = 0.06f;

    /// <summary>
    /// feel/flight-camera (fix 4): <see cref="HoldLength"/> only while the cast is clear up to the held place: <paramref name="clear"/> metres free along the line of
    /// <paramref name="length"/>, the held place the fraction's last place in metres (at most <paramref name="length"/>), with a tolerance of <see cref="HoldCloseSpeed"/> ×
    /// <paramref name="delta"/>. When the clear distance is short of it the fraction rides the shrinking line instead (a camera held against an edge that closes on the head re-clamped on
    /// every frame). Riding does not always end at the clear place: when the ridden place (fraction × <paramref name="length"/>) is already nearer than <paramref name="clear"/>, nothing
    /// cuts and the camera dips below the clear place by at most this frame's legs' share (fraction × (<paramref name="previousLength"/> − <paramref name="length"/>)); the next frame the
    /// ridden place is the held place, clear again, so the dip does not compound. Returns whether it held.
    /// </summary>
    public bool HoldLengthIfClear(float previousLength, float length, float clear, float delta)
    {
        if (Fraction >= 1f || !(previousLength > 1e-3f) || !(length > 1e-3f) || !float.IsFinite(previousLength + length) || float.IsNaN(clear)) return false;
        float tolerance = HoldCloseSpeed * (float.IsFinite(delta) ? MathF.Max(delta, 0f) : 0f);
        if (clear < MathF.Min(Fraction * previousLength, length) - tolerance) return false;
        HoldLength(previousLength, length);
        return true;
    }

    /// <summary>
    /// feel/flight-camera (fix 6, ours, provisional): m/s, the most the straight-line guard moves the camera toward the head in a second while only its line from the head is blocked and the
    /// rig's pivot still sees the camera's capped place (<see cref="CappedCutPlace"/>): the legs' own pull, exponential at <see cref="PullRate"/> and at most <see cref="PullMaxSpeed"/> (0.47 m
    /// a frame at 60 fps). Route 2's spawn-wall dash cut 3 m in one frame where the old camera's largest frame was 0.9 m. <c>--old-guard-cut</c>: the guard cuts at once (fix 5).
    /// </summary>
    public const float GuardCutMaxSpeed = PullMaxSpeed;

    /// <summary>
    /// feel/flight-camera (fix 6): where a speed-capped cut leaves the camera, in metres from the line's start: last frame's place <paramref name="previousPlace"/> moved toward
    /// <paramref name="clear"/>, the line's free distance, as a leg pulls (exponential at <see cref="PullRate"/>, at most <paramref name="maxSpeed"/> × <paramref name="delta"/>), and no farther
    /// out than the line's <paramref name="length"/> (legs that pulled in further this frame are not undone); never nearer than <paramref name="clear"/> (nothing moves in further than the line
    /// needs). So the place moves at most that step from last frame's unless the legs moved it, and slows as it nears the free distance (no dead stop at full speed).
    /// A place that is not finite gives <paramref name="clear"/> (the uncapped cut); the result is within 0..<paramref name="length"/>.
    /// </summary>
    public static float CappedCutPlace(float previousPlace, float clear, float length, float delta, float maxSpeed = GuardCutMaxSpeed)
    {
        if (!(length > 0f) || !float.IsFinite(length)) return 0f;
        clear = float.IsFinite(clear) ? Math.Clamp(clear, 0f, length) : 0f;
        if (!float.IsFinite(previousPlace)) return clear;
        float d = float.IsFinite(delta) ? MathF.Max(delta, 0f) : 0f;
        float step = float.IsFinite(maxSpeed * d) ? MathF.Max(maxSpeed * d, 0f) : 0f;
        step = MathF.Min(step, MathF.Max(previousPlace - clear, 0f) * (1f - MathF.Exp(-PullRate * d)));
        return Math.Clamp(MathF.Max(clear, MathF.Min(previousPlace - step, length)), 0f, length);
    }

    /// <summary>
    /// feel/flight-camera (fix 6): the farthest place in metres between <paramref name="near"/> (taken as seen: the line's free distance, where an instant cut goes) and <paramref name="far"/>
    /// that <paramref name="sees"/> accepts, by <paramref name="steps"/> halvings (4: within a sixteenth of the span). The guard's cut when the rig's pivot does not see the capped place stops
    /// where the pivot still sees the camera (the old camera's own hard clamp asks the same of its outer leg) instead of going all the way to the line's free distance. Assumes the seen places
    /// are the near part of the span; <paramref name="near"/> when <paramref name="far"/> is not beyond it.
    /// </summary>
    public static float FarthestSeen(float near, float far, Func<float, bool> sees, int steps = 4)
    {
        if (!(far > near) || !float.IsFinite(near) || !float.IsFinite(far)) return near;
        float lo = near, hi = far;
        for (int i = 0; i < steps; i++)
        {
            float mid = 0.5f * (lo + hi);
            if (sees(mid)) lo = mid; else hi = mid;
        }
        return lo;
    }

    /// <summary>
    /// feel/flight-camera (fix 6): after a <see cref="Step"/> that cut, moves the fraction back out to <paramref name="place"/> metres of the line's <paramref name="length"/> when that is
    /// farther than the step left it (the capped cut of <see cref="CappedCutPlace"/>); never beyond 1. Returns whether it moved.
    /// </summary>
    public bool CapCut(float place, float length)
    {
        if (!(length > 1e-3f) || !float.IsFinite(length) || !float.IsFinite(place)) return false;
        float f = Math.Clamp(place / length, 0f, 1f);
        if (f <= Fraction) return false;
        Fraction = f;
        return true;
    }

    /// <summary>
    /// feel/flight-camera (fix 6, review fix M1): the straight-line guard's capped cut for one frame, after the guard's <see cref="Step"/> (<paramref name="before"/>: the fraction before it,
    /// after the hold test). Applies only when the step cut (the soft fraction fell below <paramref name="before"/>) and <paramref name="clear"/> (the line's free distance in metres) is known.
    /// The capped place (<see cref="CappedCutPlace"/> from <paramref name="previousPlace"/>) replaces the step's cut when it is farther out and the rig's pivot is validated
    /// (<paramref name="pivotValid"/>: a hard cast along the legs from the head to the pivot is clear; a pivot in or behind geometry sees through a wall it overlaps, because a swept sphere that
    /// starts overlapping shrinks to almost a ray). With a validated pivot that does not see the capped place (<paramref name="pivotSees"/>: the hard cast from the pivot to a place on the line),
    /// the cut stops at the farthest place the pivot still sees (<see cref="FarthestSeen"/>). Without a validated pivot the step's instant cut to the free distance stands (fix 5).
    /// <paramref name="pivotValid"/> is asked only when a capped place is farther out than the step left the camera. Returns whether the fraction moved; <paramref name="place"/> is the camera's
    /// place in metres from the line's start (the step's place when it did not move).
    /// </summary>
    public bool CapGuardCut(float before, float previousPlace, float clear, float length, float delta, Func<bool> pivotValid, Func<float, bool> pivotSees, out float place)
    {
        place = Fraction * length;
        if (float.IsNaN(clear) || !(length > 1e-3f) || !float.IsFinite(length) || !(LastSoft < before - 1e-4f)) return false;
        float capped = CappedCutPlace(previousPlace, clear, length, delta);
        if (!(capped > Fraction * length + 1e-4f) || !pivotValid()) return false;
        if (!pivotSees(capped)) capped = FarthestSeen(clear, capped, pivotSees);
        if (!CapCut(capped, length)) return false;
        place = capped;
        return true;
    }

    /// <summary>
    /// feel/flight-camera (fix 6): the head the rig camera starts from when the way from the simulation's head <paramref name="sim"/> to the drawn head <paramref name="drawn"/> is free for
    /// only <paramref name="clear"/> metres (a hard-radius cast): the point where that way is blocked, so a drawn position pressed into a ceiling moves the camera's start continuously
    /// instead of switching to the simulation's head, which moves in tick steps (the ceiling hang's frames over 60 cm under lag). A free way (clear at least its length less 1 mm) gives the
    /// drawn head; NaN or no way, the drawn head too. <c>--old-head-fallback</c>: the simulation's head whenever the way is blocked.
    /// </summary>
    public static Vector3 BlockedHead(Vector3 sim, Vector3 drawn, float clear)
    {
        float way = Vector3.Distance(sim, drawn);
        if (!(way > 1e-3f) || float.IsNaN(clear) || clear >= way - 1e-3f) return drawn;
        return sim + (drawn - sim) * (Math.Clamp(clear, 0f, way) / way);
    }

    /// <summary>
    /// feel/flight-camera: after a step, a place that is free again (<see cref="LastSoft"/> 1) and under 1 mm short of the line's end over <paramref name="length"/> metres is
    /// taken as the end itself. The release eases out exponentially and stalls a few float steps under 1; with <see cref="HoldLength"/> such a residual would hold a growing line
    /// back (an aim release after a cut trailed the rig by most of a metre).
    /// </summary>
    public void ClearResidual(float length)
    {
        if (Fraction < 1f && LastSoft >= 1f && float.IsFinite(length) && (1f - Fraction) * length < 1e-3f) Fraction = 1f;
    }

    /// <summary>Back to the wanted place (a respawn).</summary>
    public void Reset() { Fraction = 1f; _free = 0f; _out = 0f; _pullSpeed = 0f; LastSoft = 1f; }

    /// <summary>
    /// One frame. <paramref name="soft"/> and <paramref name="hard"/> are the free fractions of the soft and hard casts, <paramref name="length"/> the cast's length in metres.
    /// Unplaced (a first frame, a cut): directly at <paramref name="soft"/>. The hard cast clamps at once (<paramref name="hardClamp"/>). Returns <see cref="Fraction"/>.
    /// <para>feel/flight-camera: with a finite <paramref name="pullAccel"/> (m/s²) the pull-in has a speed that changes by at most <paramref name="pullAccel"/> × delta a step,
    /// toward the exponential pull's speed (capped at <paramref name="pullMaxSpeed"/>; 0 once the soft cast is met); while it runs the camera moves in by it (it may pass a little
    /// below the soft cast while the speed runs down: speed² ÷ (2 × accel), at most 1.4 m) and the release waits. <paramref name="hardClamp"/> false: no instant clamp to the hard
    /// cast (the leg reaches it by its own pull; the rig camera's single guard keeps the final camera out of walls). The defaults return exactly what the step did before.</para>
    /// <para>playtest-fixes-1221: <paramref name="brake"/> (with a finite <paramref name="pullAccel"/>) also caps the speed at what can still stop at the soft place
    /// (√(2 × accel × distance)), and the pull never passes the soft place nor runs on once the soft place is at or beyond the camera (the release takes over).</para>
    /// </summary>
    public float Step(float soft, float hard, float length, float delta, bool placed, float pullMaxSpeed = PullMaxSpeed, bool hardClamp = true, float pullAccel = float.PositiveInfinity, bool brake = false)
    {
        soft = Sane(soft); hard = Sane(hard);
        delta = MathF.Max(delta, 0f);
        length = MathF.Max(length, 1e-3f);
        LastSoft = soft;
        float f = Fraction;
        if (float.IsFinite(pullAccel) && pullAccel > 0f)
        {
            if (!placed) _pullSpeed = 0f;
            float wanted = !placed ? 0f : soft < f && delta > 0f ? MathF.Min(pullMaxSpeed, (f - soft) * (1f - MathF.Exp(-PullRate * delta)) * length / delta) : 0f;
            if (brake && soft < f) wanted = MathF.Min(wanted, MathF.Sqrt(2f * pullAccel * (f - soft) * length));
            float dv = pullAccel * delta;
            if (placed) _pullSpeed = MathF.Max(Math.Clamp(wanted, _pullSpeed - dv, _pullSpeed + dv), 0f);
            if (brake && !(soft < f)) _pullSpeed = 0f;   // nothing left to pull toward: the release decides
            if (placed && _pullSpeed > 0f)
            {
                f = MathF.Max(0f, f - _pullSpeed * delta / length);
                if (brake && f <= soft) { f = soft; _pullSpeed = 0f; }
                _free = 0f; _out = 0f;
                if (hardClamp && hard < f) f = hard;
                Fraction = f;
                return f;
            }
        }
        if (!placed) { f = soft; _free = 0f; _out = 0f; }
        else if (soft < f)
        {
            float next = f + (soft - f) * (1f - MathF.Exp(-PullRate * delta));
            f = MathF.Max(MathF.Max(next, f - pullMaxSpeed * delta / length), soft);
            _free = 0f; _out = 0f;
        }
        else if ((soft - f) * length < ReleaseMargin && soft < 1f)
        {
            _free = 0f; _out = 0f;   // too little to be worth a move (the wanted place itself is always worth it, the last centimetres included)
        }
        else
        {
            _free += delta;
            if (_free >= ReleaseHold)
            {
                _out += delta;
                float ramp = MathF.Min(_out / ReleaseRamp, 1f);
                float step = (soft - f) * (1f - MathF.Exp(-ReleaseRate * ramp * delta));
                f += MathF.Min(step, ReleaseMaxSpeed * delta / length);
            }
        }
        if (hardClamp && hard < f) { f = hard; _free = 0f; _out = 0f; }
        Fraction = f;
        return f;
    }

    static float Sane(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;

    /// <summary>The focus distance after one frame toward <paramref name="target"/>, both in metres from the rig's camera (see <see cref="FocusRate"/>); kept within <see cref="FocusMin"/>..<see cref="FocusMax"/>.</summary>
    public static float StepFocus(float focus, float target, float delta, bool placed)
    {
        target = float.IsFinite(target) ? Math.Clamp(target, FocusMin, FocusMax) : FocusMax;
        if (!placed || !float.IsFinite(focus) || focus <= 0f) return target;
        float k = 1f - MathF.Exp(-FocusRate * MathF.Max(delta, 0f));
        return Math.Clamp(MathF.Exp(MathF.Log(focus) + (MathF.Log(target) - MathF.Log(focus)) * k), FocusMin, FocusMax);
    }

    /// <summary>sim/lascannon-steady-zoom: whether the scoped lascannon's view counts as steady (scope blend at least half up): the walking-synced footfall camera kick is then skipped.</summary>
    public static bool ScopeSteady(float scope) => scope >= 0.5f;

    /// <summary>
    /// sim/lascannon-steady-zoom (owner 2026-11-15): the camera's direction in a scope. <paramref name="scope"/> (0..1, the scoped weapon's aim blend; 0 for a weapon with no scope) fades the focus turn
    /// <paramref name="stable"/> out to the plain <paramref name="view"/>; at 1 the result is the view itself (exactly), so walking, which moves the camera and its wall casts, cannot sway the scoped crosshair.
    /// </summary>
    public static Vector3 ScopedLook(Vector3 stable, Vector3 view, float scope)
    {
        if (!(scope > 0f)) return stable;
        if (scope >= 1f) return view;
        var mix = Vector3.Lerp(stable, view, scope);
        return mix.LengthSquared() > 1e-8f ? Vector3.Normalize(mix) : view;
    }

    /// <summary>
    /// The direction from the camera at <paramref name="actual"/> that keeps the crosshair on the point the camera at <paramref name="rig"/> looks at <paramref name="focus"/> metres
    /// along <paramref name="view"/> (unit). Equal places: the view itself. A turn beyond <see cref="AimMaxTurn"/> stops there, and it never reaches straight up or down along the unit
    /// <paramref name="up"/> (past it a look-at camera flips round; the limit shrinks to nothing as the view nears vertical); a focus behind the camera leaves the view.
    /// </summary>
    public static Vector3 StableLook(Vector3 rig, Vector3 actual, Vector3 view, float focus, Vector3 up)
    {
        var to = rig + view * focus - actual;
        float length = to.Length();
        if (length < 0.5f || !float.IsFinite(length)) return view;
        to /= length;
        float cos = Math.Clamp(Vector3.Dot(view, to), -1f, 1f);
        if (cos <= 0f) return view;
        float angle = MathF.Acos(cos);
        float limit = MathF.Min(AimMaxTurn, MathF.Max(0f, MathF.Acos(Math.Clamp(MathF.Abs(Vector3.Dot(view, up)), 0f, 1f)) - VerticalMargin));
        if (angle <= limit) return to;
        var side = to - view * cos;
        float sideLength = side.Length();
        if (sideLength < 1e-6f) return view;
        return Vector3.Normalize(view * MathF.Cos(limit) + side / sideLength * MathF.Sin(limit));
    }
}

/// <summary>
/// playtest-fixes-1221 (owner 2026-12-21: "when a player steps forward into an object the camera should not move inwards"; card: "remove the zoom for objects from the front or side.
/// also when the camera does pull in for rear obstruction, make the pull in smoother"; every mode), client presentation only: the rig camera's pull-in on two lines instead of the four
/// legs (head up, out to the side, back to the pivot, back to the camera). The <b>rear line</b> runs from the head straight back to <c>rear</c>, the point behind the head at the camera's
/// distance and the head's height; the <b>lateral line</b> runs from where the camera sits on the rear line out by the camera's side and height offset (<c>wanted − rear</c>). A crate
/// or wall in front of the player, or a pillar at the shoulder, crosses neither line, so it moves nothing (it may cover part of the view: the owner was told). A wall behind crosses the
/// rear line; a wall that would hold the camera's own place crosses the lateral line. Each line is a <see cref="CameraBoom"/> stepped toward its soft cast with the braked, slower pull
/// (<see cref="CameraBoom.RearPullMaxSpeed"/>, <see cref="CameraBoom.RearPullAccel"/>), and clamped at once to its hard cast: the one instant move left, the hard guard that keeps the
/// camera out of geometry (the hard sphere has a clear path head → rear line → camera). Lookahead lines (the player a moment ahead) may lower the rear line's soft target only.
/// A wall right behind leaves the camera at the lateral offset (the shoulder), not in the head. All numbers ours. Tested in <c>RearPullRigTests</c>.
/// </summary>
public sealed class RearPullRig(CameraBoom back, CameraBoom side)
{
    /// <summary>How far a sphere of <c>radius</c> travels from <c>from</c> toward <c>to</c> before it touches the level (never more than the distance).</summary>
    public delegate float Cast(Vector3 from, Vector3 to, float radius);

    /// <summary>The rear line's boom (the rig camera's pivot-leg boom).</summary>
    public CameraBoom Back { get; } = back;
    /// <summary>The lateral line's boom (the rig camera's outer-leg boom).</summary>
    public CameraBoom Side { get; } = side;

    /// <summary>
    /// One frame: the camera's place. <paramref name="head"/> the casts' start, <paramref name="rear"/> the rear line's end, <paramref name="wanted"/> the unobstructed camera (returned
    /// exactly when nothing is in the way), <paramref name="aheadFrom"/> / <paramref name="aheadTo"/> rear lines a moment ahead (soft target only), <paramref name="placed"/> false on a first
    /// frame or a respawn (the booms go straight to their soft places). <paramref name="rearAt"/>: where the camera sits on the rear line.
    /// </summary>
    public Vector3 Place(Vector3 head, Vector3 rear, Vector3 wanted, ReadOnlySpan<Vector3> aheadFrom, ReadOnlySpan<Vector3> aheadTo, Cast cast, float softRadius, float hardRadius,
        float delta, bool placed, out Vector3 rearAt)
    {
        float backLength = Vector3.Distance(head, rear);
        if (!(backLength >= 1e-3f) || !float.IsFinite(backLength)) { Back.Reset(); rearAt = rear; }
        else
        {
            float soft = Math.Clamp(cast(head, rear, softRadius) / backLength, 0f, 1f);
            for (int i = 0; i < Math.Min(aheadFrom.Length, aheadTo.Length); i++)
            {
                float l = Vector3.Distance(aheadFrom[i], aheadTo[i]);
                if (l > 1e-3f) soft = MathF.Min(soft, Math.Clamp(cast(aheadFrom[i], aheadTo[i], softRadius) / l, 0f, 1f));
            }
            float hard = Math.Clamp(cast(head, rear, hardRadius) / backLength, 0f, 1f);
            Back.Step(soft, hard, backLength, delta, placed, CameraBoom.RearPullMaxSpeed, hardClamp: true, CameraBoom.RearPullAccel, brake: true);
            rearAt = Back.Fraction >= 1f ? rear : head + (rear - head) * Back.Fraction;
        }
        var lateral = wanted - rear;
        var sideEnd = rearAt + lateral;
        float sideLength = lateral.Length();
        if (!(sideLength >= 1e-3f) || !float.IsFinite(sideLength)) { Side.Reset(); return Back.Fraction >= 1f ? wanted : sideEnd; }
        float sideSoft = Math.Clamp(cast(rearAt, sideEnd, softRadius) / sideLength, 0f, 1f);
        float sideHard = Math.Clamp(cast(rearAt, sideEnd, hardRadius) / sideLength, 0f, 1f);
        Side.Step(sideSoft, sideHard, sideLength, delta, placed, CameraBoom.RearPullMaxSpeed, hardClamp: true, CameraBoom.RearPullAccel, brake: true);
        if (Side.Fraction >= 1f) return Back.Fraction >= 1f ? wanted : sideEnd;
        return rearAt + lateral * Side.Fraction;
    }
}

namespace SmNet;

/// <summary>
/// Engine-free decisions of the foot pins and the run start (M40-T5; client presentation only, so ours throughout): when a pinned foot is dropped, when the body has
/// jumped, how much of the aim the spine twists past the aim-offset idle's range, and what an armed run start does each frame. The client calls these; the tests pin them.
/// </summary>
public static class FootPinRules
{
    /// <summary>A pinned ankle farther than this beyond the leg's full length from the hip is dropped (m): the pin cannot be reached, so holding it would stretch the leg (aim-walk, a push, a teleport).</summary>
    public const float ReachMargin = 0.03f;

    /// <summary>The drawn body moving farther than this in one frame is a respawn, a round restart or another teleport, not a step (m): the pins are dropped.</summary>
    public const float TeleportDistance = 1f;

    /// <summary>True when the ankle cannot reach <paramref name="hipToAnkle"/> metres away with a leg of <paramref name="legLength"/> (thigh plus calf) within <see cref="ReachMargin"/>.</summary>
    public static bool OutOfReach(float hipToAnkle, float legLength) => !(hipToAnkle <= legLength + ReachMargin);

    /// <summary>True when the body moved <paramref name="dx"/>, <paramref name="dy"/>, <paramref name="dz"/> metres in one frame by more than <see cref="TeleportDistance"/> (also for non-finite input).</summary>
    public static bool Teleported(float dx, float dy, float dz) => !(dx * dx + dy * dy + dz * dz <= TeleportDistance * TeleportDistance);

    /// <summary>
    /// The spine twist (radians, positive: the aim is to the left of the body) the upper body adds to the aim-offset idle. The idle's clips reach <paramref name="rangeRadians"/> either way (the
    /// graph clamps the angle there), so a marine whose body lags the aim by more keeps the end pose and the spine twists the rest, up to <paramref name="capRadians"/>. The families
    /// with a procedural twist (<paramref name="proceduralTwist"/>: the pistol and the heavy bolter) twist the whole angle.
    /// </summary>
    public static float SpineTwist(float twist, bool proceduralTwist, float rangeRadians, float capRadians)
    {
        if (!float.IsFinite(twist)) return 0f;
        float capped = System.Math.Clamp(twist, -capRadians, capRadians);
        if (proceduralTwist) return capped;
        return capped - System.Math.Clamp(capped, -rangeRadians, rangeRadians);
    }

    /// <summary>
    /// Whether a marine's body is planted this frame (install transitions batch 3, review): not in an action clip, and either braced (the brace graph's idle: the stance never moves,
    /// and the locomotion's gait flags are not stepped while the brace pose is drawn, so a flag left set by a run into the brace must not count) or out of the gait blend
    /// (<paramref name="gaitMoving"/>) at no more than <paramref name="runThreshold"/> m/s.
    /// </summary>
    public static bool PlantedStanding(bool braced, bool inAction, bool gaitMoving, float groundSpeed, float runThreshold) =>
        !inAction && (braced || (!gaitMoving && groundSpeed <= runThreshold));

    /// <summary>
    /// As <see cref="SpineTwist(float, bool, float, float)"/> for an idle whose clips reach a different angle each way (install transitions batch 3: the brace's grid, left at 60 degrees,
    /// right at 77): <paramref name="leftRadians"/> for an aim to the left of the body (positive twist), <paramref name="rightRadians"/> to the right.
    /// </summary>
    public static float SpineTwist(float twist, bool proceduralTwist, float leftRadians, float rightRadians, float capRadians)
    {
        if (!float.IsFinite(twist)) return 0f;
        float capped = System.Math.Clamp(twist, -capRadians, capRadians);
        if (proceduralTwist) return capped;
        return capped - System.Math.Clamp(capped, -rightRadians, leftRadians);
    }

    // Player feel item 2 (movement transitions, owner approval 2026-11-30): the stop settle. All values ours (spec "Stop settle, reversal gate, sprint-stop flag and ready-run reversal").

    /// <summary>A boot closer than this to its idle spot does not step: no lift, a <see cref="StopNudgeSeconds"/> blend onto the spot (m).</summary>
    public const float StopStepMin = 0.04f;
    /// <summary>The distance at which the step has its longest time and full lift (m).</summary>
    public const float StopStepFull = 0.60f;
    /// <summary>The shortest step (s).</summary>
    public const float StopStepMinSeconds = 0.09f;
    /// <summary>The approved allowance after the stop blend: both boots settled within the blend plus this (s).</summary>
    public const float StopSettleBudget = 0.15f;
    /// <summary>Slack kept inside <see cref="StopSettleBudget"/> (s).</summary>
    public const float StopSettleMargin = 0.04f;
    /// <summary>The lift at <see cref="StopStepMin"/> and at <see cref="StopStepFull"/> and over (m; 0.07 is the M40-T5 step's lift).</summary>
    public const float StopLiftMin = 0.015f, StopLiftMax = 0.07f;
    /// <summary>The no-lift blend for a boot under <see cref="StopStepMin"/> and for a residual at the end (s).</summary>
    public const float StopNudgeSeconds = 0.08f;
    /// <summary>While the body still brakes a moving boot goes at most this share of its way (it does not land before the body is at rest).</summary>
    public const float StopHoverFraction = 0.8f;
    /// <summary>When both boots were in the air, the second lands at least this long after the first (s).</summary>
    public const float StopLandGap = 0.05f;
    /// <summary>The body is at rest at or under this ground speed (m/s).</summary>
    public const float StopRestSpeed = 0.05f;
    /// <summary>A remote marine begins its settle after this long at rest (s): more than two 30 Hz ticks, so a reversal's zero crossing never counts.</summary>
    public const double RemoteRestSeconds = 0.07;
    /// <summary>A body that speeds up by more than this over its slowest speed since the settle began releases the pins (m/s).</summary>
    public const float StopCancelRise = 0.5f;
    /// <summary>A body not at rest this long after the settle began releases the pins (s).</summary>
    public const double StopBrakeTimeout = 0.5;
    /// <summary>
    /// Lead ruling 2026-11-30: a held boot whose ankle comes within this distance of the leg's full stretch (hip to ankle at thigh plus calf) makes the boot in the air land at once, on the ground
    /// under the point of its path it has reached (the weight transfer); the held boot then steps. The early-landed boot is corrected afterwards only when it is more than <see cref="StopStepMin"/> off
    /// its spot (one step). A share of the leg (the lead's example, 90 %) fired at once in aim and ready: a standing leg is already at 90 to 97 % of its stretch (m; ours).
    /// </summary>
    public const float StopNearReachMargin = 0.02f;

    /// <summary>Whether a held ankle <paramref name="hipToAnkle"/> metres from the hip of a leg <paramref name="legLength"/> long is near its reach (<see cref="StopNearReachMargin"/>); false for non-finite input.</summary>
    public static bool NearReach(float hipToAnkle, float legLength) => float.IsFinite(hipToAnkle) && float.IsFinite(legLength) && legLength > 0f && hipToAnkle > legLength - StopNearReachMargin;

    /// <summary>Whether a boot that landed early <paramref name="offset"/> metres from its idle spot gets its one correction step (more than <see cref="StopStepMin"/>).</summary>
    public static bool EarlyLandCorrects(float offset) => float.IsFinite(offset) && offset > StopStepMin;

    /// <summary>
    /// QA fix (fourth rulings): a running settle lets go when the own marine's drawn body is this far from its predicted place (m): a prediction correction is carrying the drawn root (QA saw
    /// 1.1 m after a 134 ms hitch), and pins held in world space would drag the legs behind it (an ankle 105 cm from the root, a 142.9 cm end residual). Review I1 (2026-12-01): the first value,
    /// 0.25 m, was inside the ordinary lead of the drawn root: during settles it reached 38 to 47 cm at a re-press or a sprint after a short stop (3 spurious correction releases in 5 sprint-settle
    /// reps, one of them ending a settle while the body still braked), so 0.6 m: over every ordinary offset measured, under the 1.1 m correction.
    /// </summary>
    public const float StopCorrectionRelease = 0.6f;

    /// <summary>
    /// Re-review I-1 (2026-12-01): whether the viewer aims the boots under way and the landing spot for the own drawn body at rest, <paramref name="offset"/> metres from where it is drawn: up to
    /// <see cref="StopCorrectionRelease"/>, the same bound as the release (the old 0.25 m cut-off left 0.25 to 0.6 m neither released nor compensated, and the target stepped when the offset fell
    /// under it). Tied rather than clamped: past the bound the settle is released, so a clamp would never act. False when not finite. Not covered: a boot that has already landed stays pinned in
    /// world space, so an offset that grows after both boots landed (a correction under 0.6 m) is still followed at the creep's 0.03 m/s and nudged at the end, as before.
    /// </summary>
    public static bool RootOffsetCompensated(float offset) => float.IsFinite(offset) && offset <= StopCorrectionRelease;

    /// <summary>Whether a drawn body <paramref name="offset"/> metres from its predicted place releases a running settle (<see cref="StopCorrectionRelease"/>); true for non-finite input.</summary>
    public static bool CorrectionReleases(float offset) => !(offset <= StopCorrectionRelease);

    /// <summary>The settle arms above this ground speed (m/s; the client's run threshold).</summary>
    public const float StopArmSpeed = 0.5f;
    /// <summary>The deceleration floor of the expected time to rest (m/s squared) and that time's cap (s).</summary>
    public const float StopExpectDecelFloor = 20f, StopExpectMaxSeconds = 0.25f;

    /// <summary>The longest step for a stop blend of <paramref name="blendSeconds"/>: two of them one after the other fit inside the blend plus <see cref="StopSettleBudget"/> less <see cref="StopSettleMargin"/>, clamped to 0.10 .. 0.20 s.</summary>
    public static float StopStepMaxSeconds(float blendSeconds) =>
        float.IsFinite(blendSeconds) ? System.Math.Clamp((blendSeconds + StopSettleBudget - StopSettleMargin) / 2f, 0.10f, 0.20f) : 0.10f;

    /// <summary>
    /// How a boot <paramref name="distance"/> metres from its idle spot moves there: under <see cref="StopStepMin"/> a no-lift nudge of <see cref="StopNudgeSeconds"/>; else a step whose time
    /// (<see cref="StopStepMinSeconds"/> to <see cref="StopStepMaxSeconds"/>) and lift (<see cref="StopLiftMin"/> to <see cref="StopLiftMax"/>) grow linearly up to <see cref="StopStepFull"/>.
    /// Not finite: no move (0 s, no lift).
    /// </summary>
    public static StopStepPlan StopStep(float distance, float blendSeconds)
    {
        if (!float.IsFinite(distance)) return new StopStepPlan(0f, 0f);
        if (distance < StopStepMin) return new StopStepPlan(StopNudgeSeconds, 0f);
        float f = System.Math.Clamp((distance - StopStepMin) / (StopStepFull - StopStepMin), 0f, 1f);
        float max = StopStepMaxSeconds(blendSeconds);
        return new StopStepPlan(StopStepMinSeconds + (max - StopStepMinSeconds) * f, StopLiftMin + (StopLiftMax - StopLiftMin) * f);
    }

    /// <summary>
    /// Which boot moves first (0 left, 1 right): one boot in the air: that one; both in the air: the lower toe (ties: the left); both planted: the one farther from its idle spot (ties: the left).
    /// </summary>
    public static int StopFirstFoot(bool planted0, bool planted1, float toe0, float toe1, float distance0, float distance1)
    {
        if (planted0 != planted1) return planted0 ? 1 : 0;
        if (!planted0) return toe1 < toe0 ? 1 : 0;
        return distance1 > distance0 ? 1 : 0;
    }

    /// <summary>The time to rest the viewer plans the first boot's move with (s): <paramref name="speed"/> over the measured deceleration (at least <see cref="StopExpectDecelFloor"/>), at most <see cref="StopExpectMaxSeconds"/>.</summary>
    public static float ExpectedRestSeconds(float speed, float deceleration)
    {
        if (!(speed > 0f)) return 0f;
        float d = float.IsFinite(deceleration) ? System.MathF.Max(deceleration, StopExpectDecelFloor) : StopExpectDecelFloor;
        return System.MathF.Min(speed / d, StopExpectMaxSeconds);
    }

    /// <summary>
    /// The stop settle's decision for one marine this frame (called once per frame). <paramref name="rawSpeed"/> is the undamped ground speed (the predicted state for the own marine, the shown one
    /// for remote ones); <paramref name="stickHeld"/> the own sampled input's stick (ignored for remote marines); <paramref name="excluded"/> an action, the air, death, the sprint, the sprint
    /// edges or a charge; <paramref name="running"/> a stop settle is under way in the viewer; <paramref name="legacyRunning"/> another settle (the run start's) is.
    /// Begin (own): the stick is let go, the body is not speeding up and the drawn body is within <see cref="StopCorrectionRelease"/> of its predicted place (I1 repair 1: held, still armed, while
    /// it is farther); (remote): at rest for <see cref="RemoteRestSeconds"/>; both only when armed by a run since the last settle. Release: the stick
    /// is held again, the speed rises <see cref="StopCancelRise"/> over its lowest since the begin, no rest within <see cref="StopBrakeTimeout"/>, the own drawn body is
    /// <paramref name="correctionOffset"/> metres from its predicted place, over <see cref="StopCorrectionRelease"/> (a prediction correction carries it; also disarms), or
    /// <paramref name="softExcluded"/> (the sprint, its edges, the brace, the air took over from the stop: the boots slide onto them as before item 2; also disarms).
    /// Cancel: <paramref name="excluded"/> (an action, death, a charge) while a settle runs.
    /// <para>
    /// Review B1 (2026-12-01): a settle is released at most once. The viewer keeps reporting it as running while its boots slide onto the pose (<see cref="StopReleaseSeconds"/>), and the
    /// release conditions usually last (the marine moves on), so every later frame of a released settle is <see cref="StopSettleVerdict.None"/> (a Cancel still drops it).
    /// <see cref="StopSettleState.Releases"/> and <see cref="StopSettleState.CorrectionReleases"/> count releases, not frames.
    /// </para>
    /// <para>
    /// B3-TR-02 fix (2026-12-05): <paramref name="endedThisFrame"/>, the viewer ended the settle outright (every boot within <see cref="StopHandOffDrop"/> of the pose, no hand-off blend) in this
    /// frame's pose, which runs before this frame's input. A re-press, a rising speed or a soft exclusion on that same frame still releases it (the viewer then slides the boots from
    /// where they ended onto the moving pose, as a running settle's release does); a correction does not (review N1: the boots are already on the pose, and a slide while the root is carried is the
    /// drag the correction release prevents); nothing else happens for an ended settle (no Rest, no Cancel, no begin or arming on that frame). With the
    /// flight camera's landing step the drawn body comes to rest on its prediction, so the hand-off residual fell under the drop limit and the end no longer blended: a re-press on the end's frame
    /// moved the boots straight onto the run.
    /// </para>
    /// </summary>
    public static StopSettleVerdict StopSettle(StopSettleState st, double now, float rawSpeed, bool own, bool stickHeld, bool excluded, bool running, bool legacyRunning,
        bool softExcluded = false, float correctionOffset = 0f, bool endedThisFrame = false)
    {
        bool ended = endedThisFrame && !running;
        float raw = float.IsFinite(rawSpeed) ? System.MathF.Max(0f, rawSpeed) : 0f;
        float previous = float.IsFinite(st.PrevRawSpeed) ? st.PrevRawSpeed : raw;
        st.PrevRawSpeed = raw;
        if (!float.IsFinite(rawSpeed)) excluded = true;
        if (excluded)
        {
            st.Armed = false; st.RestSince = double.NaN;
            return running ? StopSettleVerdict.Cancel : StopSettleVerdict.None;
        }
        if (softExcluded)
        {
            st.Armed = false; st.RestSince = double.NaN;
            return running || ended ? ReleaseOnce(st, correction: false) : StopSettleVerdict.None;
        }
        if (raw <= StopRestSpeed) { if (double.IsNaN(st.RestSince)) st.RestSince = now; }
        else st.RestSince = double.NaN;
        if (legacyRunning && !running && !ended) { if (raw > StopArmSpeed) st.Armed = true; return StopSettleVerdict.None; }
        if (running || ended)
        {
            if (st.Released) return StopSettleVerdict.None;   // B1: its boots slide onto the pose, which ends the settle by itself
            if (own && CorrectionReleases(correctionOffset))
            {
                // Review N1: an ended settle's boots are already on the pose; reviving them for a slide while a correction carries the root would be the drag the correction release prevents.
                if (ended) return StopSettleVerdict.None;
                st.Armed = false; return ReleaseOnce(st, correction: true);
            }
            st.MinSpeedSinceBegin = System.MathF.Min(st.MinSpeedSinceBegin, raw);
            if ((own && stickHeld) || raw > st.MinSpeedSinceBegin + StopCancelRise) return ReleaseOnce(st, correction: false);
            if (ended) return StopSettleVerdict.None;   // B3-TR-02 fix: an ended settle is only released on its end's frame
            if (!st.AtRest)
            {
                if (raw <= StopRestSpeed) { st.AtRest = true; return StopSettleVerdict.Rest; }
                if (now - st.BeganAt > StopBrakeTimeout) return ReleaseOnce(st, correction: false);
            }
            return StopSettleVerdict.None;
        }
        if (raw > StopArmSpeed) st.Armed = true;
        if (!st.Armed) return StopSettleVerdict.None;
        bool begin = own ? !stickHeld && raw <= previous : !double.IsNaN(st.RestSince) && now - st.RestSince >= RemoteRestSeconds - 1e-9;
        if (!begin) { st.BeginHeld = false; return StopSettleVerdict.None; }
        // I1 repair 1 (2026-12-03): the own drawn body still being carried to its predicted place (a client stall ran 14 to 35 ticks in one frame and the prediction jumped 2.4 m while the drawn
        // root followed 1.8 to 2.3 m behind) holds the begin, still armed, until it is back within the release bound: the old rule began and the correction released it on the next frame.
        if (own && CorrectionReleases(correctionOffset))
        {
            if (!st.BeginHeld) { st.BeginHeld = true; st.HeldBegins++; }
            return StopSettleVerdict.None;
        }
        st.BeginHeld = false;
        st.Armed = false; st.BeganAt = now; st.MinSpeedSinceBegin = raw; st.BeganSpeed = raw; st.AtRest = raw <= StopRestSpeed; st.Released = false; st.LastReleaseCorrection = false;
        return st.AtRest ? StopSettleVerdict.BeginAtRest : StopSettleVerdict.Begin;
    }

    static StopSettleVerdict ReleaseOnce(StopSettleState st, bool correction)
    {
        if (st.Released) return StopSettleVerdict.None;
        st.Released = true; st.LastReleaseCorrection = correction; st.Releases++;
        if (correction) st.CorrectionReleases++;
        return StopSettleVerdict.Release;
    }

    /// <summary>How long a released settle's boots slide from where they are drawn onto the moving pose, no lift (s; animation pass 3's pin release, ours).</summary>
    public const float StopReleaseSeconds = 0.15f;

    /// <summary>
    /// Review M3 (2026-12-01): the viewer's own backstop for a settle whose body never reported rest (the caller stopped stepping it): released this long after it began (s; ours). Longer than
    /// <see cref="StopBrakeTimeout"/> plus the longest stop blend (0.333 s) plus the end backstop (0.25 s), so it never acts while the rule still steps the settle.
    /// </summary>
    public const float StopViewerBackstopSeconds = 1.2f;

    /// <summary>The settle hands a boot to the pose at once only within this of the pose's ankle (m; ours, QA fix of the fourth rulings, the 2 to 4 mm settle-end pop): a larger hand-off is
    /// blended over <see cref="StopNudgeSeconds"/>.</summary>
    public const float StopHandOffDrop = 0.0003f;
    /// <summary>An end residual (a landed boot against the pose's own ankle) over this is counted as a residual (gate T4, the trace's largest residual; m).</summary>
    public const float StopResidualCount = 0.002f;

    /// <summary>The settle's hand-off of a boot <paramref name="residual"/> metres from the pose's ankle: dropped at once up to <see cref="StopHandOffDrop"/>, else blended over
    /// <see cref="StopNudgeSeconds"/> (counted as a residual over <see cref="StopResidualCount"/>). Not finite: blended and counted.</summary>
    public static StopHandOffPlan StopHandOff(float residual)
    {
        if (residual <= StopHandOffDrop) return new StopHandOffPlan(false, 0f, false);
        return new StopHandOffPlan(true, StopNudgeSeconds, !(residual <= StopResidualCount));
    }

    /// <summary>
    /// QA re-gate (2026-12-02): the unit quaternion of <paramref name="q"/>; false (and identity) when it is not finite or has no length. The stop settle keeps foot turns across frames (a landed boot
    /// turns a share of the way to the live footprint every frame, a slerp of its own last value), and the products and slerps lose a little length each time: after about 1000 s of sweeping one
    /// stored turn was far enough off for Godot's <c>Quaternion.Slerp</c> to throw on every frame (12367 errors, the settle stuck on). Every stored turn goes through here.
    /// </summary>
    public static bool TryUnitQuaternion(System.Numerics.Quaternion q, out System.Numerics.Quaternion unit)
    {
        float l2 = q.LengthSquared();
        if (!float.IsFinite(l2) || l2 < 1e-12f) { unit = System.Numerics.Quaternion.Identity; return false; }
        float k = 1f / System.MathF.Sqrt(l2);
        unit = new System.Numerics.Quaternion(q.X * k, q.Y * k, q.Z * k, q.W * k);
        return true;
    }

    /// <summary>
    /// The stop settle's slerp: both ends made unit first, the result made unit, <paramref name="t"/> clamped to 0 .. 1 (non-finite: 0); the shorter way round. False (and <paramref name="a"/>, or
    /// identity) when an end is not finite or has no length: the caller ends the settle that frame instead of throwing on every frame after it.
    /// </summary>
    public static bool TrySlerpUnit(System.Numerics.Quaternion a, System.Numerics.Quaternion b, float t, out System.Numerics.Quaternion result)
    {
        if (!TryUnitQuaternion(a, out var ua)) { result = System.Numerics.Quaternion.Identity; return false; }
        if (!TryUnitQuaternion(b, out var ub)) { result = ua; return false; }
        float w = float.IsFinite(t) ? System.Math.Clamp(t, 0f, 1f) : 0f;
        return TryUnitQuaternion(System.Numerics.Quaternion.Slerp(ua, ub, w), out result);
    }

    /// <summary>Review M1 (2026-12-01): a landed boot follows the live rest footprint at most this fast (m/s; 0.5 mm a frame at 60 fps, as before; ours).</summary>
    public const float StopConvergeSpeed = 0.03f;
    /// <summary>The share of a landed boot's turn toward the live footprint's per 1/60 s (as before at 60 fps; ours).</summary>
    public const float StopConvergeTurnPerFrame = 0.2f;

    /// <summary>How far a landed boot may follow the live footprint in a frame of <paramref name="dt"/> seconds (<see cref="StopConvergeSpeed"/>, frames capped at 0.25 s); 0 for no or a non-finite frame.</summary>
    public static float StopConvergeStep(float dt) => float.IsFinite(dt) && dt > 0f ? StopConvergeSpeed * System.MathF.Min(dt, 0.25f) : 0f;

    /// <summary>The slerp share of a landed boot's turn in a frame of <paramref name="dt"/> seconds: <see cref="StopConvergeTurnPerFrame"/> per 1/60 s, compounded; 0 for no or a non-finite frame.</summary>
    public static float StopConvergeTurn(float dt) =>
        float.IsFinite(dt) && dt > 0f ? 1f - System.MathF.Pow(1f - StopConvergeTurnPerFrame, System.MathF.Min(dt, 0.25f) * 60f) : 0f;

    /// <summary>F4 (player feel item 2): the ready run's blend stays through the damped velocity's zero crossing while the raw ground speed is above <paramref name="walkAbove"/> (m/s).</summary>
    public static bool KeepBlendThroughReversal(float rawSpeed, float walkAbove) => rawSpeed > walkAbove;
}

/// <summary>The settle's hand-off of one boot to the pose (<see cref="FootPinRules.StopHandOff"/>): blended (else dropped at once) over <see cref="Seconds"/>, and whether it counts as an end residual.</summary>
public readonly record struct StopHandOffPlan(bool Blend, float Seconds, bool CountsAsResidual);

/// <summary>How a boot moves to its idle spot at a stop (<see cref="FootPinRules.StopStep"/>): seconds and lift (m; 0: a no-lift nudge, or no move when the seconds are 0 too).</summary>
public readonly record struct StopStepPlan(float Seconds, float Lift)
{
    /// <summary>A real step (with a lift).</summary>
    public bool IsStep => Lift > 0f;
}

/// <summary>What the stop settle does this frame (<see cref="FootPinRules.StopSettle"/>).</summary>
public enum StopSettleVerdict : byte
{
    /// <summary>Nothing changes.</summary>
    None,
    /// <summary>Begin a settle while the body still brakes.</summary>
    Begin,
    /// <summary>Begin a settle with the body already at rest.</summary>
    BeginAtRest,
    /// <summary>The body of a running settle has come to rest.</summary>
    Rest,
    /// <summary>Let the boots slide onto the pose (the marine moves on, or no rest came).</summary>
    Release,
    /// <summary>Drop the settle at once (an action took the body).</summary>
    Cancel,
}

/// <summary>Per-marine state of <see cref="FootPinRules.StopSettle"/> (player feel item 2).</summary>
public sealed class StopSettleState
{
    /// <summary>The marine ran (above <see cref="FootPinRules.StopArmSpeed"/>) since the last settle began.</summary>
    public bool Armed;
    /// <summary>The raw speed of the frame before (NaN: none yet).</summary>
    public float PrevRawSpeed = float.NaN;
    /// <summary>Since when the body has been at rest (NaN: moving).</summary>
    public double RestSince = double.NaN;
    /// <summary>When the running settle began, its slowest and its first speed since then.</summary>
    public double BeganAt = double.NaN;
    public float MinSpeedSinceBegin, BeganSpeed;
    /// <summary>The running settle's body has come to rest.</summary>
    public bool AtRest;
    /// <summary>The running settle was released (review B1: at most once a settle; reset when the next begins).</summary>
    public bool Released;
    /// <summary>The last release was a prediction correction's (<see cref="FootPinRules.StopCorrectionRelease"/>).</summary>
    public bool LastReleaseCorrection;
    /// <summary>Releases of this marine's settles, and those a prediction correction caused (test aid counters: releases, not frames).</summary>
    public int Releases, CorrectionReleases;
    /// <summary>I1 repair 1: an own begin is being held while the drawn body is over <see cref="FootPinRules.StopCorrectionRelease"/> from its predicted place.</summary>
    public bool BeginHeld;
    /// <summary>Stops whose begin was held that way (test aid counter: stops, not frames).</summary>
    public int HeldBegins;
}

/// <summary>What an armed or playing run start does this frame.</summary>
public enum RunStartVerdict : byte
{
    /// <summary>Keep waiting with the idle pose (the speed has not reached the clip's yet).</summary>
    Hold,
    /// <summary>Drop the start (and the pins armed for it): a stop, a walk, a sprint, a turn away or a posture change.</summary>
    Reset,
    /// <summary>Begin the clip.</summary>
    Play,
}

/// <summary>The run start's arm / cancel / begin decision, engine-free (M40-T5; thresholds ours, the clip's entry speed from the graph).</summary>
public static class RunStartRules
{
    /// <summary>A start needs the speed to reach the clip's threshold within this many seconds of leaving standing.</summary>
    public const double ArmSeconds = 0.3;
    /// <summary>A start is played for a run within this many degrees of the facing.</summary>
    public const float ForwardCone = 45f;
    /// <summary>A marine waiting for the clip's speed is still accelerating when its speed rises faster than this, m/s squared.</summary>
    public const float MinAcceleration = 15f;
    /// <summary>The average acceleration is judged after this long, seconds.</summary>
    public const double MinWait = 0.08;

    /// <summary>Whether a marine that just left standing at <paramref name="speed"/> arms a start.</summary>
    public static bool ShouldArm(bool wasStanding, bool standingNow, float speed, float runThreshold) => wasStanding && !standingNow && speed > runThreshold;

    /// <summary>The decision for an armed start that has not begun its clip.</summary>
    public static RunStartVerdict Armed(float speed, double elapsed, float acceleration, bool postureChanged, float sprintAbove, float headingDegrees, float enterSpeed, float runThreshold)
    {
        if (elapsed > ArmSeconds || speed < runThreshold || postureChanged) return RunStartVerdict.Reset;
        if (speed > sprintAbove || headingDegrees > ForwardCone) return RunStartVerdict.Reset;
        if (speed < enterSpeed)
            return acceleration < MinAcceleration && elapsed > MinWait ? RunStartVerdict.Reset : RunStartVerdict.Hold;
        return RunStartVerdict.Play;
    }

    /// <summary>Whether a playing start is over early: the body stopped or turned away, the sprint began or the posture changed.</summary>
    public static bool Aborted(float speed, float headingDegrees, float sprintAbove, bool postureChanged, float runThreshold) =>
        speed < runThreshold || headingDegrees > ForwardCone * 2f || speed > sprintAbove || postureChanged;
}

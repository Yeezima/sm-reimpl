using System;
using System.Numerics;
using SmSim;

namespace SmClient.Extras.FirstShot;

/// <summary>
/// Move fire, client pose layers (player feel item 1b, milestone M5; plan sections C.1 and C.2): the engine-free part of the firing arm laid over a move. Under move fire a pistol fires inside
/// the roll, the heavy hop, the jump-pack dash and its landing, and in jump-pack flight, while the body shows a whole-body clip whose arm is anywhere (QA report 5: the barrel 80 to 134 degrees
/// off the aim on the fire frame). The networked view lays the pistol's standing aim pose over the left arm, and then the arm is turned at the shoulder by <see cref="Correction"/> so the barrel
/// lies along the aim, as far as <see cref="MaxFromTorsoDegrees"/> from the torso's front allows. A rigid turn of the arm about the shoulder turns the barrel by the same rotation, so one turn
/// puts it exactly on the (clamped) aim. Only the drawing changes: the damaging ray never depends on the pose. All values here are <b>ours</b> (spec "Added content: first shot").
/// </summary>
public static class MoveFireAim
{
    /// <summary>A shot this recent (seconds) counts as firing: the arm is raised (plan C.1; ours).</summary>
    public const float FireWindowSeconds = 0.311f;
    /// <summary>The arm fades back into the move's own clip over the last part of the fire window (seconds; ours).</summary>
    public const float FadeSeconds = 0.2f;
    /// <summary>
    /// The farthest the barrel is turned from the reach axis (degrees; ours, plan C.2 named about 100 from the torso's front): beyond it the arm stops and the barrel stays off by the rest. The
    /// reach axis is the torso's front tilted <see cref="ReachTiltDegrees"/> toward its head, since an arm reaches overhead far more easily than behind the back (measured on the install's roll:
    /// a front-only 100-degree cone left a mid-roll pistol 53 to 58 degrees off, the aim lying over the curled marine's head). Widened from 135 to 150 (owner 2026-12-04, batch 2 MF-05): the
    /// later tap of a diagonal roll asked for 143 to 147 degrees and kept 8 to 12 degrees of barrel error at 135.
    /// </summary>
    public const float MaxFromTorsoDegrees = 150f;
    /// <summary>The reach axis's tilt from the torso's front toward its head (degrees; ours).</summary>
    public const float ReachTiltDegrees = 45f;
    /// <summary>
    /// On a stance (the ready posture after a move), the barrel is only turned by what lies beyond this angle from the aim (degrees; ours): a frame closer than this is left exactly as the clips
    /// pose it, an outlier is brought back to this edge. 4 since batch 4 (2026-12-05, post-roll yaw lag): batch 2 QA round 2 read rifle shots 5.9 to 6.3 degrees off inside the window, which the
    /// old 8-degree edge (<see cref="OldStanceToleranceDegrees"/>, <c>--old-post-move-yaw</c>) left alone; the old flag's settled hip frames read 3.9 to 4.4.
    /// </summary>
    public const float StanceToleranceDegrees = 4f;
    /// <summary>The tolerance before batch 4 (degrees; ours): ordinary hip-fire frames (QA: 3 to 6 degrees, recoil included) were left as posed. <c>--old-post-move-yaw</c> restores it.</summary>
    public const float OldStanceToleranceDegrees = 8f;

    /// <summary>The tolerance in force: <see cref="StanceToleranceDegrees"/>, or <see cref="OldStanceToleranceDegrees"/> under <c>--old-post-move-yaw</c>.</summary>
    public static float StanceTolerance(bool oldPostMoveYaw) => oldPostMoveYaw ? OldStanceToleranceDegrees : StanceToleranceDegrees;

    /// <summary>
    /// The weight of the firing arm (0 to 1): full while a charge is held and on the fire frame up to <see cref="FireWindowSeconds"/> minus <see cref="FadeSeconds"/> after the shot, then a
    /// smooth fade to nothing at <see cref="FireWindowSeconds"/>. <paramref name="sinceShot"/> is the seconds since the last shot (negative or not finite: none).
    /// </summary>
    public static float Weight(double sinceShot, bool charging)
    {
        if (charging) return 1f;
        if (!double.IsFinite(sinceShot) || sinceShot < 0) return 0f;
        double full = FireWindowSeconds - FadeSeconds;
        if (sinceShot <= full) return 1f;
        if (sinceShot >= FireWindowSeconds) return 0f;
        float x = (float)((FireWindowSeconds - sinceShot) / FadeSeconds);
        return x * x * (3f - 2f * x);
    }

    /// <summary>
    /// The hop hold (batch pistol-hop-arm-1206; the owner, 2026-12-06: "make it stay there for 2 seconds and return to normal position if the player doesn't shoot within 2 seconds after the
    /// initial shot while hopping"): a pistol shot fired in the jump-pack hop's flight keeps the firing arm raised at full weight this long after the last such shot (seconds; ours, the owner's
    /// value), then the arm fades back over <see cref="FadeSeconds"/>. A further pistol shot while the hold lasts (in the flight, the landing or after it) starts the 2 s again.
    /// <c>--old-hop-arm-hold</c> gives back the plain <see cref="FireWindowSeconds"/>.
    /// </summary>
    public const float HopHoldSeconds = 2f;

    /// <summary>
    /// The hold's weight <paramref name="sinceHoldShot"/> seconds after the last held shot: 1 up to <see cref="HopHoldSeconds"/>, then a smoothstep to 0 at <see cref="HopHoldSeconds"/> plus
    /// <see cref="FadeSeconds"/> (the move fire window's own fade); 0 when there is none (negative or not finite).
    /// </summary>
    public static float HoldWeight(double sinceHoldShot)
    {
        if (!double.IsFinite(sinceHoldShot) || sinceHoldShot < 0) return 0f;
        if (sinceHoldShot <= HopHoldSeconds) return 1f;
        double end = HopHoldSeconds + FadeSeconds;
        if (sinceHoldShot >= end) return 0f;
        float x = (float)((end - sinceHoldShot) / FadeSeconds);
        return x * x * (3f - 2f * x);
    }

    /// <summary>Whether a hold started <paramref name="sinceHoldShot"/> seconds ago still counts for a further shot: within <see cref="HopHoldSeconds"/> (the fade does not).</summary>
    public static bool HoldLive(double sinceHoldShot) => double.IsFinite(sinceHoldShot) && sinceHoldShot >= 0 && sinceHoldShot <= HopHoldSeconds;

    /// <summary>
    /// The time of the hold's last shot after this frame (<see cref="double.NegativeInfinity"/>: none). <paramref name="taken"/> (an action that takes the arm, <see cref="HoldTaken"/>) or
    /// <paramref name="oldHold"/> (<c>--old-hop-arm-hold</c>) ends it. Otherwise a pistol shot seen <paramref name="now"/> (<paramref name="shotNow"/>, <paramref name="pistol"/>) starts it in the
    /// hop's flight (<paramref name="hopFlight"/>) and restarts it anywhere while it is live (<see cref="HoldLive"/>); a shot in the landing part alone, a roll, a heavy hop or jump-pack flight
    /// starts none (they keep <see cref="FireWindowSeconds"/>).
    /// </summary>
    public static double HoldNext(double holdAt, double now, bool shotNow, bool pistol, bool hopFlight, bool taken, bool oldHold)
    {
        if (oldHold || taken) return double.NegativeInfinity;
        if (shotNow && pistol && (hopFlight || HoldLive(now - holdAt))) return now;
        return holdAt;
    }

    /// <summary>
    /// What the view sees of a player in one frame, for the hold's end rules (<see cref="HoldTaken(in HoldSeen)"/>). The record fields (<see cref="Switching"/>, <see cref="Reloading"/>) are
    /// the own record's only: another player's slim record carries neither, so the view's own trackers (<see cref="SwitchShown"/>, <see cref="ReloadShown"/>) stand for them (repair round 1, B3).
    /// </summary>
    public readonly record struct HoldSeen
    {
        public bool Alive { get; init; }
        public bool Reacting { get; init; }
        public bool Melee { get; init; }
        /// <summary>The record's switch time left (own record only).</summary>
        public bool Switching { get; init; }
        /// <summary>The view's switch plan is live (<c>LocoTrack.Switch</c>; own and seen players).</summary>
        public bool SwitchShown { get; init; }
        /// <summary>The record's reload time left (own record only).</summary>
        public bool Reloading { get; init; }
        /// <summary>The view's reload clip is shown (<c>ReloadPlayer.Shown</c>; for another player inferred from its shots).</summary>
        public bool ReloadShown { get; init; }
        /// <summary>The plasma vent (every record carries it).</summary>
        public bool Venting { get; init; }
        public bool Throwing { get; init; }
        public bool Rushing { get; init; }
        public JumpPhase Jump { get; init; }
        public bool Grounded { get; init; }
        public bool SprintStop { get; init; }
        /// <summary>The last locomotion placement showed the sprint loop (<c>SprintEdgeTrack.SprintLast</c>): renewed only by frames the locomotion path draws.</summary>
        public bool SprintLast { get; init; }
        /// <summary>The locomotion path owns this frame (not a roll, hop, jump or charge pose).</summary>
        public bool Locomotion { get; init; }
        public bool Aiming { get; init; }
        public bool HopFlight { get; init; }
    }

    /// <summary>
    /// An action that takes the arm ends the hold, as it ends the plain fire window (the lead's brief: the action wins as today): death, a hit reaction, a melee attack, a weapon switch, a
    /// reload, the plasma vent, a throw, the bull rush, a jump-pack jump (not its take-off, which a hop shares: <see cref="HoldJumping"/>), a sprint or its stop
    /// (<see cref="HoldSprinting"/>), or aim mode outside the hop's flight (Aim in the hop's flight keeps it, item 1b Q1).
    /// </summary>
    public static bool HoldTaken(in HoldSeen s) =>
        !s.Alive || s.Reacting || s.Melee || s.Switching || s.SwitchShown || s.Reloading || s.ReloadShown || s.Venting || s.Throwing || s.Rushing
        || HoldJumping(s.Jump, s.Grounded) || HoldSprinting(s.SprintStop, s.SprintLast, s.Locomotion) || (s.Aiming && !s.HopFlight);

    /// <summary>
    /// A jump-pack jump once it leaves the ground: the take-off on the ground is shared with the hop, and another player's slim record reads every jump phase (the hop's take-off included) as
    /// <see cref="JumpPhase.Ascent"/>, so the ground test tells them apart as the view's <c>JumpView</c> does (c7611250: a seen second hop's take-off ended a live hold).
    /// </summary>
    public static bool HoldJumping(JumpPhase jump, bool grounded) => jump switch
    {
        JumpPhase.None or JumpPhase.TakeOff => false,
        JumpPhase.Ascent or JumpPhase.Hang or JumpPhase.Fall => !grounded,
        _ => true,
    };

    /// <summary>
    /// A sprint takes the arm: the record's sprint stop, or the sprint loop shown by the locomotion placement, read only when the locomotion path owns the frame
    /// (<paramref name="locomotion"/>). The loop flag is renewed only by frames that path draws, so in a hop entered from a sprint it still says "sprinting" through the take-off, flight and
    /// landing (repair round 1, B1: such a hop never started the hold).
    /// </summary>
    public static bool HoldSprinting(bool sprintStop, bool sprintLast, bool locomotion) => sprintStop || (locomotion && sprintLast);

    /// <summary>
    /// The hold after a frame gap: a frame drawn by another pose path (a strike, a throw, a reaction clip, an execution ...) reckons no hold, so a gap of more than one process frame since the
    /// last reckoning (<paramref name="priorFrame"/>; <see cref="ulong.MaxValue"/>: never) ends it.
    /// </summary>
    public static double HoldAfterGap(double holdAt, ulong priorFrame, ulong frame) =>
        priorFrame != ulong.MaxValue && priorFrame < frame && frame - priorFrame > 1 ? double.NegativeInfinity : holdAt;

    /// <summary>
    /// A thunder hammer or daemon maul carrier keeps the pistol drawn in the raised hand while the hold is live (owner card "Keep pistol in hand", repair round 1, B2): only on a frame the
    /// hold was reckoned (<paramref name="reckonedNow"/>: a hold path drew it), with the pistol slot shown, within <see cref="HopHoldSeconds"/> of the last held shot.
    /// </summary>
    public static bool HoldKeepsPistol(double sinceHoldShot, bool reckonedNow, bool pistolSlot) => reckonedNow && pistolSlot && HoldLive(sinceHoldShot);

    /// <summary>
    /// When the kept pistol is let go (<paramref name="keptLastFrame"/>, not <paramref name="keepsNow"/>) where the hammer stance would holster it (<paramref name="stowedNow"/>) and nothing
    /// else holds the arm (<paramref name="armFree"/>: the locomotion path drew the frame, no reload, switch, vent, throw, reaction or aim), the hammer graph's pistol-to-hammer clip is started
    /// again: the pistol goes to its holster at the clip's stow point and the hands take the hammer, as the original's pistol state hands back to the hammer after its timeout.
    /// </summary>
    public static bool HammerDrawAgain(bool keptLastFrame, bool keepsNow, bool stowedNow, bool armFree) => keptLastFrame && !keepsNow && stowedNow && armFree;

    /// <summary>Where another player's raised arm aims (<see cref="SeenAim"/>).</summary>
    public enum SeenArmAim
    {
        /// <summary>The aim yaw the body follows and the record's pitch.</summary>
        CurrentAim,
        /// <summary>The last shot record's end point (exact; inside <see cref="FireWindowSeconds"/>).</summary>
        ShotEnd,
        /// <summary>The direction of the hold's last shot, kept while the shooter is still in the hop (the record's yaw is the body's there: a diagonal hop turns it 45 degrees).</summary>
        HeldShot,
    }

    /// <summary>
    /// Another player's raised arm: on the last shot's end point while that shot is fresh (<paramref name="shotFresh"/>); after it, while the hold is up (<paramref name="holdUp"/>) and the shooter
    /// still evades (<paramref name="evading"/>), along the direction of that last shot (<paramref name="hasHeldShot"/>), since the record's yaw is the body's in an evade (review S1); else along
    /// the current aim.
    /// </summary>
    public static SeenArmAim SeenAim(bool shotFresh, bool evading, bool holdUp, bool hasHeldShot) =>
        shotFresh ? SeenArmAim.ShotEnd : evading && holdUp && hasHeldShot ? SeenArmAim.HeldShot : SeenArmAim.CurrentAim;

    /// <summary>The firing arm's weight: the larger of the fire window's (<see cref="Weight"/>) and the hop hold's (<see cref="HoldWeight"/>).</summary>
    public static float ArmWeight(double sinceShot, bool charging, double sinceHoldShot) => Math.Max(Weight(sinceShot, charging), HoldWeight(sinceHoldShot));

    /// <summary>
    /// The hold is drawn over the locomotion after the hop (<c>NetworkView.ExtrasMoveFireHold</c>) only when its weight is up and nothing else holds the weapon: not when the ready posture was
    /// placed this frame (<paramref name="readyPlaced"/>: it already aims, with its own correction), in aim mode, or in a sprint.
    /// </summary>
    public static bool HoldDrawn(float holdWeight, bool readyPlaced, bool aiming, bool sprinting) =>
        float.IsFinite(holdWeight) && holdWeight > 1e-3f && !readyPlaced && !aiming && !sprinting;

    /// <summary>The angle between two directions in degrees (0 when either is zero or not finite).</summary>
    public static float AngleDegrees(Vector3 a, Vector3 b)
    {
        if (!Usable(a) || !Usable(b)) return 0f;
        float d = Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f);
        return MathF.Acos(d) * 180f / MathF.PI;
    }

    /// <summary>
    /// <paramref name="dir"/> kept within <paramref name="maxRadians"/> of <paramref name="axis"/>: unchanged inside the cone, else turned toward the axis onto the cone's edge (in the plane of
    /// the two). Unit length. A direction straight opposite the axis has no plane; it is turned about any axis square to it. Zero or not finite inputs return the other, or +Y.
    /// </summary>
    public static Vector3 ClampToCone(Vector3 dir, Vector3 axis, float maxRadians)
    {
        if (!Usable(dir)) return Usable(axis) ? Vector3.Normalize(axis) : Vector3.UnitY;
        dir = Vector3.Normalize(dir);
        if (!Usable(axis) || !float.IsFinite(maxRadians)) return dir;
        axis = Vector3.Normalize(axis);
        maxRadians = Math.Clamp(maxRadians, 0f, MathF.PI);
        float angle = MathF.Acos(Math.Clamp(Vector3.Dot(dir, axis), -1f, 1f));
        if (angle <= maxRadians) return dir;
        var side = dir - axis * Vector3.Dot(dir, axis);
        if (side.LengthSquared() < 1e-10f) side = Square(axis);
        side = Vector3.Normalize(side);
        return Vector3.Normalize(axis * MathF.Cos(maxRadians) + side * MathF.Sin(maxRadians));
    }

    /// <summary>The shortest rotation that turns <paramref name="from"/> onto <paramref name="to"/> (identity for zero or not finite inputs; a half turn about a square axis when opposite).</summary>
    public static Quaternion Arc(Vector3 from, Vector3 to)
    {
        if (!Usable(from) || !Usable(to)) return Quaternion.Identity;
        from = Vector3.Normalize(from); to = Vector3.Normalize(to);
        float d = Math.Clamp(Vector3.Dot(from, to), -1f, 1f);
        if (d > 0.999999f) return Quaternion.Identity;
        var axis = Vector3.Cross(from, to);
        if (axis.LengthSquared() < 1e-12f) axis = Square(from);
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(d));
    }

    /// <summary>
    /// The turn to lay on the firing arm at its shoulder, in the same space as the inputs: the barrel <paramref name="barrel"/> onto the aim <paramref name="aim"/> kept within
    /// <paramref name="maxFromTorsoDegrees"/> of the torso's front <paramref name="torsoForward"/>, scaled toward identity by <paramref name="weight"/> (0 to 1).
    /// </summary>
    public static Quaternion Correction(Vector3 barrel, Vector3 aim, Vector3 torsoForward, float weight, float maxFromTorsoDegrees = MaxFromTorsoDegrees, float toleranceDegrees = 0f)
    {
        if (!float.IsFinite(weight) || weight <= 1e-4f) return Quaternion.Identity;
        var target = ClampToCone(aim, torsoForward, maxFromTorsoDegrees * MathF.PI / 180f);
        float angle = AngleDegrees(barrel, target);
        float share = 1f;
        if (float.IsFinite(toleranceDegrees) && toleranceDegrees > 0f)
        {
            if (angle <= toleranceDegrees) return Quaternion.Identity;   // within the tolerance: left as posed
            share = (angle - toleranceDegrees) / angle;                    // turned only onto the tolerance's edge
        }
        var full = Arc(barrel, target);
        float f = Math.Clamp(weight, 0f, 1f) * share;
        return f >= 0.9999f ? full : Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, full, f));
    }

    /// <summary>The reach axis: <paramref name="forward"/> tilted <see cref="ReachTiltDegrees"/> toward <paramref name="up"/> (both from <see cref="TorsoFrame"/>).</summary>
    public static Vector3 ReachAxis(Vector3 forward, Vector3 up)
    {
        float t = ReachTiltDegrees * MathF.PI / 180f;
        var axis = forward * MathF.Cos(t) + up * MathF.Sin(t);
        return Usable(axis) ? Vector3.Normalize(axis) : forward;
    }

    /// <summary>
    /// The torso's front from three points of the posed skeleton (any one space): the left and right shoulders and a point low on the spine. The front is square to the shoulder line and to the
    /// spine's run, on the side a body with +Z up and its right along +X faces (+Y). Null when the points are degenerate.
    /// </summary>
    public static Vector3? TorsoForward(Vector3 shoulderLeft, Vector3 shoulderRight, Vector3 spineLow) =>
        TorsoFrame(shoulderLeft, shoulderRight, spineLow) is { } f ? f.Forward : null;

    /// <summary>The torso's front (as <see cref="TorsoForward"/>) and its head direction (square to the front, along the spine's run), unit length; null when degenerate.</summary>
    public static (Vector3 Forward, Vector3 Up)? TorsoFrame(Vector3 shoulderLeft, Vector3 shoulderRight, Vector3 spineLow)
    {
        var right = shoulderRight - shoulderLeft;
        var up = (shoulderLeft + shoulderRight) * 0.5f - spineLow;
        if (!Usable(right) || !Usable(up)) return null;
        var forward = Vector3.Cross(up, right);
        if (!Usable(forward) || forward.LengthSquared() <= 1e-10f) return null;
        forward = Vector3.Normalize(forward);
        var head = Vector3.Cross(Vector3.Normalize(right), forward);
        return (forward, Vector3.Normalize(head));
    }

    static bool Usable(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && v.LengthSquared() > 1e-12f;

    static Vector3 Square(Vector3 v) => Vector3.Cross(v, MathF.Abs(v.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);

    /// <summary>The stance correction of a raised weapon (to <see cref="StanceToleranceDegrees"/>) runs only this long after a move's clip (roll, hop, dash, landing, flight, charge) was last shown (seconds; ours).</summary>
    public const float AfterMoveSeconds = FireWindowSeconds;

    /// <summary>
    /// The stance correction fades out over the last part of <see cref="AfterMoveSeconds"/> (seconds; ours, estimate; batch 4 review S2): dropped at once at the window's end, the 4-degree
    /// edge left a one-frame spine step of about 2 degrees in a held-trigger rifle burst. Under <c>--old-post-move-yaw</c> there is no fade (the 8-degree edge rarely acted there).
    /// </summary>
    public const float AfterMoveFadeSeconds = 0.1f;

    /// <summary>
    /// The weight factor of the stance correction <paramref name="sinceMove"/> seconds after a move's clip: 1 until <see cref="AfterMoveSeconds"/> minus <see cref="AfterMoveFadeSeconds"/>,
    /// then a smoothstep to 0 at <see cref="AfterMoveSeconds"/>; 0 outside the window; always 1 inside it under <paramref name="oldPostMoveYaw"/>.
    /// </summary>
    public static float AfterMoveRamp(double sinceMove, bool oldPostMoveYaw)
    {
        if (!AfterMove(sinceMove)) return 0f;
        if (oldPostMoveYaw) return 1f;
        double start = AfterMoveSeconds - AfterMoveFadeSeconds;
        if (sinceMove <= start) return 1f;
        float x = (float)Math.Clamp((AfterMoveSeconds - sinceMove) / AfterMoveFadeSeconds, 0.0, 1.0);
        return x * x * (3f - 2f * x);
    }

    /// <summary>
    /// Whether this frame counts as a shot frame for the raise snap and the body's turn (batch 4 review S1): a real shot seen now (<paramref name="recoilAt"/>, set only on shots), not a
    /// frame of a held charge (<paramref name="shotAt"/> is renewed on every frame a charge is held, which snapped every stance change of the window). Under <paramref name="oldPostMoveYaw"/>
    /// the batch 2 reading (<paramref name="shotAt"/>).
    /// </summary>
    public static bool ShotFrame(bool oldPostMoveYaw, double shotAt, double recoilAt, double now) => oldPostMoveYaw ? shotAt == now : recoilAt == now;

    /// <summary>
    /// The raised posture is posed at once (its stance fades ended): while raising, out of aim mode, the posture entered now or not shown in the frame before, or on a shot frame within
    /// <see cref="AfterMoveSeconds"/> of a move's clip (batch 2 MF-05: a held trigger raised the posture a frame or more before the first shot out of a roll, so neither snap fired and the
    /// roll's cross-fade drew the first two shots 40 to 90 degrees off, held at the old 8-degree edge only by the correction). <paramref name="shotThisFrame"/> is <see cref="ShotFrame"/>: a real shot on this frame
    /// (<c>HipTrack.RecoilAt</c>), not a charge held (batch 4: <c>ShotAt</c> is renewed on every frame a charge is held, which snapped the stances on every frame of the window).
    /// Both move arguments are required, so a caller cannot leave the term off by omission.
    /// </summary>
    public static bool RaiseSnap(bool raise, bool oldBlend, bool aimKind, bool entering, ulong hipFrame, ulong frame, bool shotThisFrame, bool afterMove) =>
        raise && !oldBlend && !aimKind && (entering || hipFrame + 1 < frame || (shotThisFrame && afterMove));

    /// <summary>
    /// The drawn body takes the aim's heading at once this frame instead of following it at the turn's follow rate (batch 4, post-roll yaw lag; ours): on a real shot frame
    /// (<paramref name="shotThisFrame"/>, not a held charge) within <see cref="AfterMoveSeconds"/> of a move's clip (<paramref name="afterMove"/>), once the move itself is over
    /// (<paramref name="inAction"/>: no roll, hop, jump view, charge, reaction or other action clip owns the body). Batch 2 QA round 2: a roll leaves the body on the roll's heading and it
    /// turned back at 12 degrees a frame, so the first pistol shot after a diagonal roll left the body 9 to 36 degrees off the aim and the barrel at the old 8-degree edge. A planted standing
    /// body (<paramref name="planted"/>) keeps its own rule. Off under <c>--old-post-move-yaw</c>.
    /// </summary>
    public static bool BodyTakesAim(bool oldPostMoveYaw, bool shotThisFrame, bool afterMove, bool inAction, bool planted) =>
        !oldPostMoveYaw && shotThisFrame && afterMove && !inAction && !planted;

    /// <summary>
    /// The most the body turns toward the aim in the frame it takes the aim (degrees; ours, batch 4 review S3b): a camera flick during the roll could otherwise flip the body (own or remote) up to
    /// 180 degrees in one frame. The rest closes at the normal follow rate on later frames.
    /// </summary>
    public const float BodyTakeAimMaxDegrees = 60f;

    /// <summary>
    /// The follow rate (radians a second) for this frame's body step: <paramref name="normalRate"/>, or, when <see cref="BodyTakesAim"/> holds, the rate that turns up to
    /// <see cref="BodyTakeAimMaxDegrees"/> in this frame of <paramref name="dt"/> seconds (never below <paramref name="normalRate"/>). A planted body always keeps <paramref name="normalRate"/>
    /// (review S3a: past the 135-degree twist cap its drag reads the rate too). A frame with no usable <paramref name="dt"/> keeps the normal rate (the body snaps on such a frame anyway).
    /// </summary>
    public static float BodyFollowRate(bool oldPostMoveYaw, bool shotThisFrame, bool afterMove, bool inAction, bool planted, float dt, float normalRate)
    {
        if (!BodyTakesAim(oldPostMoveYaw, shotThisFrame, afterMove, inAction, planted) || !float.IsFinite(dt) || dt <= 0f) return normalRate;
        return MathF.Max(normalRate, BodyTakeAimMaxDegrees * MathF.PI / 180f / dt);
    }

    /// <summary>True from the frame a move was last shown until <see cref="AfterMoveSeconds"/> later.</summary>
    public static bool AfterMove(double sinceMove) => double.IsFinite(sinceMove) && sinceMove >= 0 && sinceMove <= AfterMoveSeconds;

    /// <summary>
    /// The pose is applied once more at the end of placement (after every late layer): only while raised and placed, on a snap, a shot frame, or the first frame of a correction (the
    /// stances were applied at the frame's start, before this frame's request).
    /// </summary>
    public static bool Reapply(bool placed, bool raise, bool snap, bool shotThisFrame, bool newCorrection) =>
        placed && raise && (snap || shotThisFrame || newCorrection);

    /// <summary>A request is laid in the frame it was made and the next one's first application, and only on the pose it was made for (a clip change drops it).</summary>
    public static bool RequestLive(ulong requestFrame, ulong now, string? requestKey, string? poseKey) =>
        requestFrame <= now && requestFrame + 1 >= now && requestKey is not null && string.Equals(requestKey, poseKey, StringComparison.Ordinal);
}

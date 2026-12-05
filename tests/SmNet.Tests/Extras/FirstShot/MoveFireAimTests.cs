using System;
using System.Numerics;
using SmClient.Extras.FirstShot;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>Move fire, client pose layers (item 1b M5): the engine-free arm correction (<see cref="MoveFireAim"/>). Synthetic directions only.</summary>
public class MoveFireAimTests
{
    static float Deg(Vector3 a, Vector3 b) => MoveFireAim.AngleDegrees(a, b);

    static Vector3 Dir(float yawDeg, float pitchDeg)
    {
        float y = yawDeg * MathF.PI / 180f, p = pitchDeg * MathF.PI / 180f;
        return new Vector3(MathF.Sin(y) * MathF.Cos(p), MathF.Cos(y) * MathF.Cos(p), MathF.Sin(p));
    }

    [Fact]
    public void The_weight_is_full_on_the_fire_frame_and_while_charging_and_fades_to_nothing_at_the_window()
    {
        Assert.Equal(1f, MoveFireAim.Weight(0, charging: false));
        Assert.Equal(1f, MoveFireAim.Weight(MoveFireAim.FireWindowSeconds - MoveFireAim.FadeSeconds, charging: false));
        Assert.Equal(1f, MoveFireAim.Weight(double.NegativeInfinity, charging: true));
        Assert.Equal(0f, MoveFireAim.Weight(MoveFireAim.FireWindowSeconds, charging: false));
        Assert.Equal(0f, MoveFireAim.Weight(5, charging: false));
        Assert.Equal(0f, MoveFireAim.Weight(double.PositiveInfinity, charging: false));   // _connectedFor - NegativeInfinity: never fired
        Assert.Equal(0f, MoveFireAim.Weight(double.NaN, charging: false));
        Assert.Equal(0f, MoveFireAim.Weight(-0.1, charging: false));
        float last = 1f;
        for (double t = 0; t <= MoveFireAim.FireWindowSeconds + 0.01; t += 0.005)
        {
            float w = MoveFireAim.Weight(t, false);
            Assert.InRange(w, 0f, 1f);
            Assert.True(w <= last + 1e-6f, $"the fade never rises (t {t})");
            last = w;
        }
        Assert.Equal(0.5f, MoveFireAim.Weight(MoveFireAim.FireWindowSeconds - MoveFireAim.FadeSeconds * 0.5, false), 3);
    }

    public static TheoryData<float, float, float, float> Cases() => new()
    {
        { 0f, 0f, 0f, 0f },        // already on target
        { 80f, -30f, 0f, 0f },     // a tucked arm in a roll, aim level ahead
        { -120f, 40f, 10f, -20f }, // far behind and up, aim a little right and down
        { 0f, -89f, 0f, 30f },     // pointing at the ground, aim up
        { 170f, 0f, 0f, 0f },      // nearly opposite
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Inside_the_torso_cone_the_turned_barrel_lies_exactly_on_the_aim(float barrelYaw, float barrelPitch, float aimYaw, float aimPitch)
    {
        var barrel = Dir(barrelYaw, barrelPitch);
        var aim = Dir(aimYaw, aimPitch);
        var forward = Vector3.UnitY;   // the aim is within 100 degrees of the front in every case
        var q = MoveFireAim.Correction(barrel, aim, forward, 1f);
        Assert.InRange(Deg(Vector3.Transform(barrel, q), aim), 0f, 0.05f);
        Assert.InRange(MathF.Abs(q.Length() - 1f), 0f, 1e-4f);
    }

    [Fact]
    public void An_aim_beyond_the_cone_stops_at_its_edge()
    {
        var forward = Vector3.UnitY;   // a torso tumbled so the aim is behind it
        var aim = Dir(160f, 0f);
        var barrel = Dir(-30f, -60f);
        var turned = Vector3.Transform(barrel, MoveFireAim.Correction(barrel, aim, forward, 1f));
        Assert.Equal(MoveFireAim.MaxFromTorsoDegrees, Deg(turned, forward), 1);
        Assert.Equal(160f - MoveFireAim.MaxFromTorsoDegrees, Deg(turned, aim), 1);   // the rest of the way stays off
        Assert.Equal(MoveFireAim.MaxFromTorsoDegrees, Deg(MoveFireAim.ClampToCone(-forward, forward, MoveFireAim.MaxFromTorsoDegrees * MathF.PI / 180f), forward), 1);   // straight behind: any plane
    }

    [Fact]
    public void A_partial_weight_turns_part_of_the_way_and_zero_turns_nothing()
    {
        var barrel = Dir(90f, 0f);
        var aim = Dir(0f, 0f);
        Assert.Equal(Quaternion.Identity, MoveFireAim.Correction(barrel, aim, Vector3.UnitY, 0f));
        Assert.Equal(Quaternion.Identity, MoveFireAim.Correction(barrel, aim, Vector3.UnitY, float.NaN));
        var half = Vector3.Transform(barrel, MoveFireAim.Correction(barrel, aim, Vector3.UnitY, 0.5f));
        Assert.Equal(45f, Deg(half, aim), 1);
    }

    [Fact]
    public void Degenerate_inputs_give_identity_or_a_usable_direction()
    {
        Assert.Equal(Quaternion.Identity, MoveFireAim.Arc(Vector3.Zero, Vector3.UnitY));
        Assert.Equal(Quaternion.Identity, MoveFireAim.Arc(new Vector3(float.NaN, 0, 0), Vector3.UnitY));
        Assert.Equal(180f, Deg(Vector3.Transform(Vector3.UnitY, MoveFireAim.Arc(Vector3.UnitY, -Vector3.UnitY)), Vector3.UnitY), 1);
        Assert.Equal(Vector3.UnitY, MoveFireAim.ClampToCone(Vector3.Zero, Vector3.Zero, 1f));
        Assert.Null(MoveFireAim.TorsoForward(Vector3.Zero, Vector3.Zero, Vector3.Zero));
    }

    [Fact]
    public void The_torso_front_is_square_to_the_shoulders_and_the_spine_and_follows_a_tumble()
    {
        // Standing: shoulders along X, the spine up Z: the front is +Y.
        var f = MoveFireAim.TorsoForward(new Vector3(-0.2f, 0, 1.5f), new Vector3(0.2f, 0, 1.5f), new Vector3(0, 0, 1.0f))!.Value;
        Assert.InRange(Deg(f, Vector3.UnitY), 0f, 0.01f);
        // Curled forward in a roll (the spine leaning 90 degrees ahead): the front points at the ground.
        var g = MoveFireAim.TorsoForward(new Vector3(-0.2f, 0.5f, 0.6f), new Vector3(0.2f, 0.5f, 0.6f), new Vector3(0, 0, 0.6f))!.Value;
        Assert.InRange(Deg(g, -Vector3.UnitZ), 0f, 0.01f);
    }

    [Fact]
    public void With_a_tolerance_a_small_error_is_left_and_a_large_one_is_brought_to_its_edge()
    {
        var aim = Vector3.UnitY;
        var near = Dir(3f, 0f);
        Assert.Equal(Quaternion.Identity, MoveFireAim.Correction(near, aim, Vector3.UnitY, 1f, toleranceDegrees: MoveFireAim.StanceToleranceDegrees));
        var far = Dir(-89f, 66f);   // the measured first shot out of a roll
        var turned = Vector3.Transform(far, MoveFireAim.Correction(far, aim, Vector3.UnitY, 1f, toleranceDegrees: MoveFireAim.StanceToleranceDegrees));
        Assert.Equal(MoveFireAim.StanceToleranceDegrees, Deg(turned, aim), 1);
        var half = Vector3.Transform(far, MoveFireAim.Correction(far, aim, Vector3.UnitY, 0.5f, toleranceDegrees: 8f));
        Assert.InRange(Deg(half, aim), 8f, Deg(far, aim));
    }

    [Fact]
    public void The_reach_axis_tilts_the_front_toward_the_head_and_the_frame_is_square()
    {
        var frame = MoveFireAim.TorsoFrame(new Vector3(-0.2f, 0, 1.5f), new Vector3(0.2f, 0, 1.5f), new Vector3(0, 0.05f, 1.0f))!.Value;
        Assert.InRange(MathF.Abs(Vector3.Dot(frame.Forward, frame.Up)), 0f, 1e-5f);
        Assert.InRange(Deg(frame.Up, Vector3.UnitZ), 0f, 10f);
        var axis = MoveFireAim.ReachAxis(frame.Forward, frame.Up);
        Assert.Equal(MoveFireAim.ReachTiltDegrees, Deg(axis, frame.Forward), 1);
        Assert.Equal(90f - MoveFireAim.ReachTiltDegrees, Deg(axis, frame.Up), 1);
        // A curled roll: the aim straight over the head and straight behind the back (135 degrees from the axis) are inside the reach cone, behind the back and low (about 162) is not.
        Assert.True(Deg(frame.Up, axis) < MoveFireAim.MaxFromTorsoDegrees);
        Assert.Equal(135f, Deg(-frame.Forward, axis), 1);
        Assert.True(Deg(-frame.Forward, axis) < MoveFireAim.MaxFromTorsoDegrees);
        Assert.True(Deg(Vector3.Normalize(-frame.Forward - 0.5f * frame.Up), axis) > MoveFireAim.MaxFromTorsoDegrees);
    }

    [Fact]
    public void The_reach_is_150_degrees_so_the_diagonal_rolls_measured_aim_is_reached_exactly()
    {
        // Owner 2026-12-04 (batch 2 MF-05): 135 -> 150. The later tap of a diagonal roll asked for up to 147.1 degrees from the reach axis and kept 12.1 degrees of barrel error at 135.
        Assert.Equal(150f, MoveFireAim.MaxFromTorsoDegrees);
        var axis = Vector3.UnitY;
        var aim = Dir(147.1f, 0f);
        var barrel = Dir(-60f, -40f);
        var turned = Vector3.Transform(barrel, MoveFireAim.Correction(barrel, aim, axis, 1f));
        Assert.InRange(Deg(turned, aim), 0f, 0.05f);
        var beyond = Dir(165f, 0f);   // still beyond the cone: stopped at its edge
        var stopped = Vector3.Transform(barrel, MoveFireAim.Correction(barrel, beyond, axis, 1f));
        Assert.Equal(15f, Deg(stopped, beyond), 1);
    }

    [Fact]
    public void The_raised_posture_snaps_only_while_raising_out_of_aim_mode_when_new_or_not_shown_the_frame_before()
    {
        Assert.True(MoveFireAim.RaiseSnap(raise: true, oldBlend: false, aimKind: false, entering: true, hipFrame: 99, frame: 100, shotThisFrame: false, afterMove: false));
        Assert.True(MoveFireAim.RaiseSnap(true, false, false, entering: false, hipFrame: 97, frame: 100, false, false));    // not shown in the frame before (a move in between)
        Assert.False(MoveFireAim.RaiseSnap(true, false, false, entering: false, hipFrame: 99, frame: 100, false, false));   // shown in the frame before: the fade runs on
        Assert.False(MoveFireAim.RaiseSnap(false, false, false, true, 0, 100, false, false));                              // not raising
        Assert.False(MoveFireAim.RaiseSnap(true, oldBlend: true, false, true, 0, 100, false, false));                      // --old-first-shot-blend
        Assert.False(MoveFireAim.RaiseSnap(true, false, aimKind: true, true, 0, 100, false, false));                       // the hand-over from aim mode keeps its blend
    }

    [Fact]
    public void A_shot_frame_soon_after_a_move_snaps_the_raised_posture_even_when_shown_the_frame_before()
    {
        // Batch 2 MF-05: the held trigger raised the posture a frame before the first shot out of a roll; the roll's cross-fade ran on and drew the first two shots 40 to 90 degrees off.
        Assert.True(MoveFireAim.RaiseSnap(true, false, false, entering: false, hipFrame: 99, frame: 100, shotThisFrame: true, afterMove: true));
        Assert.False(MoveFireAim.RaiseSnap(true, false, false, entering: false, hipFrame: 99, frame: 100, shotThisFrame: true, afterMove: false));   // no move: an ordinary shot keeps its fade
        Assert.False(MoveFireAim.RaiseSnap(true, false, false, entering: false, hipFrame: 99, frame: 100, shotThisFrame: false, afterMove: true));   // no shot this frame: the fade runs on
        Assert.False(MoveFireAim.RaiseSnap(false, false, false, false, 99, 100, shotThisFrame: true, afterMove: true));                             // not raising
        Assert.False(MoveFireAim.RaiseSnap(true, oldBlend: true, false, false, 99, 100, shotThisFrame: true, afterMove: true));                     // --old-first-shot-blend
        Assert.False(MoveFireAim.RaiseSnap(true, false, aimKind: true, false, 99, 100, shotThisFrame: true, afterMove: true));                      // from aim mode
    }

    [Fact]
    public void The_stance_tolerance_is_4_degrees_and_the_old_switch_gives_back_8()
    {
        // Batch 4 (2026-12-05): batch 2 QA round 2 read rifle shots 5.9 to 6.3 degrees off inside the post-move window, which the 8-degree edge left alone.
        Assert.Equal(4f, MoveFireAim.StanceToleranceDegrees);
        Assert.Equal(8f, MoveFireAim.OldStanceToleranceDegrees);
        Assert.Equal(4f, MoveFireAim.StanceTolerance(oldPostMoveYaw: false));
        Assert.Equal(8f, MoveFireAim.StanceTolerance(oldPostMoveYaw: true));
        var aim = Vector3.UnitY;
        var rifle = Dir(6.2f, 0f);   // the measured RE shot
        var turned = Vector3.Transform(rifle, MoveFireAim.Correction(rifle, aim, Vector3.UnitY, 1f, toleranceDegrees: MoveFireAim.StanceTolerance(false)));
        Assert.Equal(4f, Deg(turned, aim), 1);
        Assert.Equal(Quaternion.Identity, MoveFireAim.Correction(rifle, aim, Vector3.UnitY, 1f, toleranceDegrees: MoveFireAim.StanceTolerance(true)));
    }

    [Fact]
    public void The_body_takes_the_aim_only_on_a_real_shot_after_a_move_once_the_move_is_over_and_not_when_planted()
    {
        // Batch 4: the roll left the body on its heading and it turned back at 12 degrees a frame (QA round 2: body 9 and 36 degrees off on the first pistol shot after a diagonal roll).
        Assert.True(MoveFireAim.BodyTakesAim(oldPostMoveYaw: false, shotThisFrame: true, afterMove: true, inAction: false, planted: false));
        Assert.False(MoveFireAim.BodyTakesAim(false, shotThisFrame: false, afterMove: true, inAction: false, planted: false));   // a held charge or no shot: the follow rate
        Assert.False(MoveFireAim.BodyTakesAim(false, true, afterMove: false, inAction: false, planted: false));                 // an ordinary shot, no move: the follow rate
        Assert.False(MoveFireAim.BodyTakesAim(false, true, true, inAction: true, planted: false));                              // still in the roll (or another action clip): its own heading
        Assert.False(MoveFireAim.BodyTakesAim(false, true, true, false, planted: true));                                        // a planted standing body keeps its own rule (review S3a)
        Assert.False(MoveFireAim.BodyTakesAim(oldPostMoveYaw: true, true, true, false, false));                                // --old-post-move-yaw
    }

    [Fact]
    public void A_held_charge_is_not_a_shot_frame_but_a_real_shot_is()
    {
        // Review S1: ShotAt is renewed on every frame a charge is held; RecoilAt only on shots. The old switch reads ShotAt as batch 2 did.
        double now = 10.0, earlier = 9.5;
        Assert.False(MoveFireAim.ShotFrame(oldPostMoveYaw: false, shotAt: now, recoilAt: earlier, now));   // charge held: no snap
        Assert.True(MoveFireAim.ShotFrame(false, shotAt: now, recoilAt: now, now));                        // a shot (or the charge's release)
        Assert.False(MoveFireAim.ShotFrame(false, shotAt: earlier, recoilAt: earlier, now));
        Assert.True(MoveFireAim.ShotFrame(oldPostMoveYaw: true, shotAt: now, recoilAt: earlier, now));     // batch 2: every held frame counted
        Assert.False(MoveFireAim.ShotFrame(true, shotAt: earlier, recoilAt: now, now));
    }

    static float Turned(float startDeg, float aimDeg, bool planted, float rate)
    {
        var body = new SmNet.BodyYaw(); body.Snap(startDeg * MathF.PI / 180f);
        var profile = SmNet.BodyYaw.Profile(new[] { 0f, 0f }, 0.833f, 1f, 0.92f);   // a turn clip that turns nothing: only the drag moves a planted body
        float enter = 75f * MathF.PI / 180f, maxTwist = 135f * MathF.PI / 180f;
        body.Step(aimDeg * MathF.PI / 180f, 1f / 60f, canTwist: planted, enter, profile, profile, 0.1f, maxTwist, rate);
        return MathF.Abs(SmNet.ViewSmoothing.WrapPi(body.Yaw - startDeg * MathF.PI / 180f)) * 180f / MathF.PI;
    }

    [Fact]
    public void The_turn_reaches_a_moving_bodys_aim_up_to_60_degrees_and_leaves_a_planted_body_on_its_normal_drag()
    {
        float normal = 720f * MathF.PI / 180f, dt = 1f / 60f;
        float Rate(bool planted) => MoveFireAim.BodyFollowRate(false, shotThisFrame: true, afterMove: true, inAction: false, planted, dt, normal);
        // Moving, 36 degrees off: on the aim in that frame (normal rate: 12).
        Assert.Equal(12f, Turned(0f, 36f, planted: false, normal), 1);
        Assert.Equal(36f, Turned(0f, 36f, planted: false, Rate(false)), 2);
        // Review S3b: a flick of 170 degrees turns 60 in that frame, not 170.
        Assert.Equal(MoveFireAim.BodyTakeAimMaxDegrees, Turned(0f, 170f, planted: false, Rate(false)), 2);
        // Review S3a: planted, the aim 170 degrees off (beyond the 135 twist cap): the drag stays at the normal 12 degrees a frame. An unbounded rate (the first batch 4 commit) jumped 35.
        Assert.Equal(12f, Turned(0f, 170f, planted: true, Rate(true)), 1);
        Assert.Equal(35f, Turned(0f, 170f, planted: true, float.PositiveInfinity), 1);
        // Not taking the aim (no shot), no usable frame time, or the old switch: the normal rate.
        Assert.Equal(normal, MoveFireAim.BodyFollowRate(false, shotThisFrame: false, true, false, false, dt, normal));
        Assert.Equal(normal, MoveFireAim.BodyFollowRate(false, true, true, false, false, float.PositiveInfinity, normal));
        Assert.Equal(normal, MoveFireAim.BodyFollowRate(oldPostMoveYaw: true, true, true, false, false, dt, normal));
    }

    [Fact]
    public void The_stance_correction_fades_out_over_the_windows_last_tenth_of_a_second()
    {
        // Review S2: dropped at once at the window's end, the 4-degree edge left a one-frame spine step.
        Assert.Equal(1f, MoveFireAim.AfterMoveRamp(0, false));
        Assert.Equal(1f, MoveFireAim.AfterMoveRamp(MoveFireAim.AfterMoveSeconds - MoveFireAim.AfterMoveFadeSeconds, false));
        Assert.Equal(0.5f, MoveFireAim.AfterMoveRamp(MoveFireAim.AfterMoveSeconds - MoveFireAim.AfterMoveFadeSeconds / 2, false), 3);
        Assert.Equal(0f, MoveFireAim.AfterMoveRamp(MoveFireAim.AfterMoveSeconds, false), 4);
        Assert.Equal(0f, MoveFireAim.AfterMoveRamp(MoveFireAim.AfterMoveSeconds + 0.01, false));
        Assert.Equal(0f, MoveFireAim.AfterMoveRamp(double.PositiveInfinity, false));
        Assert.Equal(1f, MoveFireAim.AfterMoveRamp(MoveFireAim.AfterMoveSeconds, oldPostMoveYaw: true));   // the old switch: no fade
        // Frame to frame at 60 fps the factor never steps by more than a quarter (the smoothstep's steepest slope is 1.5 per fade length; 0.1 s is 6 frames).
        float prev = 1f;
        for (double t = 0; t <= MoveFireAim.AfterMoveSeconds + 0.02; t += 1.0 / 60)
        {
            float f = MoveFireAim.AfterMoveRamp(t, false);
            Assert.InRange(prev - f, -1e-6f, 0.26f);
            prev = f;
        }
    }

    [Fact]
    public void The_correction_window_and_the_reapply_frames()
    {
        Assert.True(MoveFireAim.AfterMove(0));
        Assert.True(MoveFireAim.AfterMove(MoveFireAim.AfterMoveSeconds));
        Assert.False(MoveFireAim.AfterMove(MoveFireAim.AfterMoveSeconds + 0.01));
        Assert.False(MoveFireAim.AfterMove(-0.01));
        Assert.False(MoveFireAim.AfterMove(double.PositiveInfinity));   // never in a move: (now - -inf)
        Assert.False(MoveFireAim.AfterMove(double.NaN));
        // Only placed and raised, and only on a snap, a shot frame or a new correction: an ordinary hip-fire frame is not applied twice.
        Assert.True(MoveFireAim.Reapply(placed: true, raise: true, snap: true, shotThisFrame: false, newCorrection: false));
        Assert.True(MoveFireAim.Reapply(true, true, false, shotThisFrame: true, false));
        Assert.True(MoveFireAim.Reapply(true, true, false, false, newCorrection: true));
        Assert.False(MoveFireAim.Reapply(true, true, false, false, false));
        Assert.False(MoveFireAim.Reapply(placed: false, true, true, true, true));
        Assert.False(MoveFireAim.Reapply(true, raise: false, true, true, true));
    }

    [Fact]
    public void A_request_lives_its_frame_and_the_next_and_only_on_its_own_pose()
    {
        Assert.True(MoveFireAim.RequestLive(100, 100, "stances", "stances"));
        Assert.True(MoveFireAim.RequestLive(100, 101, "SM_Roll", "SM_Roll"));   // the next frame's first application (stances applied before the view places them)
        Assert.False(MoveFireAim.RequestLive(100, 102, "SM_Roll", "SM_Roll"));  // stale
        Assert.False(MoveFireAim.RequestLive(100, 101, "SM_Roll", "stances"));  // the clip changed: dropped
        Assert.False(MoveFireAim.RequestLive(101, 100, "a", "a"));             // from the future (frame counter reset)
        Assert.False(MoveFireAim.RequestLive(100, 100, null, null));           // no pose
    }
}

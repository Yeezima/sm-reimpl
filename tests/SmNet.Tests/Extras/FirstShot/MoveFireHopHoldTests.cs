using System;
using System.Linq;
using SmClient.Extras.FirstShot;
using SmSim;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// Batch pistol-hop-arm-1206 (the owner, 2026-12-06): a pistol shot in the jump-pack hop's flight keeps the firing arm raised for 2 s after the last shot, then the usual fade
/// (<see cref="MoveFireAim.HopHoldSeconds"/>, <see cref="MoveFireAim.HoldNext"/>, <see cref="MoveFireAim.ArmWeight"/>). Test plan cases PA-01 to PA-03. Synthetic timelines only.
/// </summary>
public class MoveFireHopHoldTests
{
    const double Frame = 1.0 / 60.0;

    /// <summary>One frame of a scripted timeline: what the view sees for the player.</summary>
    readonly record struct Step(bool Shot = false, bool HopFlight = false, bool Taken = false, bool Pistol = true);

    /// <summary>
    /// Runs a timeline frame by frame the way <c>NetworkView.MoveFireHoldAt</c> reckons it, and returns the arm weight on each frame (the fire window's and the hold's, as
    /// <c>MoveFireWeight</c> takes them).
    /// </summary>
    static float[] Run(int frames, Func<int, Step> at, bool oldHold = false)
    {
        var weights = new float[frames];
        double holdAt = double.NegativeInfinity, shotAt = double.NegativeInfinity;
        for (int f = 0; f < frames; f++)
        {
            double now = f * Frame;
            var s = at(f);
            if (s.Shot) shotAt = now;
            holdAt = MoveFireAim.HoldNext(holdAt, now, s.Shot, s.Pistol, s.HopFlight, s.Taken, oldHold);
            weights[f] = MoveFireAim.ArmWeight(now - shotAt, charging: false, now - holdAt);
        }
        return weights;
    }

    static int F(double seconds) => (int)Math.Round(seconds / Frame);

    // PA-01 -----------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void PA01_A_hop_shot_keeps_the_arm_at_full_weight_for_2_s_then_fades_back_with_the_usual_fade()
    {
        Assert.Equal(2f, MoveFireAim.HopHoldSeconds);
        // The hop's flight is 0.73 s on the install; one shot at 0.1 s into it, then nothing.
        int shot = F(0.1);
        var w = Run(F(4.0), f => new Step(Shot: f == shot, HopFlight: f < F(0.73)));
        for (int f = shot; f < shot + F(2.0); f++) Assert.Equal(1f, w[f]);   // full for the 2 s after the shot, through the landing at 0.73 s and after it
        Assert.InRange(w[shot + F(2.0 + MoveFireAim.FadeSeconds * 0.5)], 0.4f, 0.6f);   // the fade: the move fire window's own 0.2 s
        Assert.Equal(0f, w[shot + F(2.0 + MoveFireAim.FadeSeconds) + 1]);   // back to the normal pose
        for (int f = shot + 1; f < w.Length; f++) Assert.True(w[f] <= w[f - 1] + 1e-6f, $"the weight never rises without a shot (frame {f})");
        Assert.True(w[..shot].All(x => x == 0f), "nothing before the shot");
    }

    [Fact]
    public void PA01_The_hold_weight_is_full_to_2_s_and_a_smoothstep_to_nothing_over_the_fade()
    {
        Assert.Equal(1f, MoveFireAim.HoldWeight(0));
        Assert.Equal(1f, MoveFireAim.HoldWeight(MoveFireAim.HopHoldSeconds));
        Assert.Equal(0.5f, MoveFireAim.HoldWeight(MoveFireAim.HopHoldSeconds + MoveFireAim.FadeSeconds * 0.5), 3);
        Assert.Equal(0f, MoveFireAim.HoldWeight(MoveFireAim.HopHoldSeconds + MoveFireAim.FadeSeconds));
        Assert.Equal(0f, MoveFireAim.HoldWeight(double.PositiveInfinity));   // never held: now - NegativeInfinity
        Assert.Equal(0f, MoveFireAim.HoldWeight(double.NaN));
        Assert.Equal(0f, MoveFireAim.HoldWeight(-0.01));
        Assert.True(MoveFireAim.HoldLive(MoveFireAim.HopHoldSeconds));
        Assert.False(MoveFireAim.HoldLive(MoveFireAim.HopHoldSeconds + 0.01));   // a shot in the fade starts nothing
    }

    // PA-02 -----------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void PA02_A_second_shot_within_2_s_restarts_the_hold_and_it_runs_on_after_the_landing()
    {
        int first = F(0.1), second = F(1.5);   // the second shot is 0.77 s after the landing (flight 0.73 s), 1.4 s after the first
        var w = Run(F(5.0), f => new Step(Shot: f == first || f == second, HopFlight: f < F(0.73)));
        for (int f = first; f < second + F(2.0); f++) Assert.Equal(1f, w[f]);   // up from the first shot to 2 s after the second
        Assert.True(w[first + F(2.0 + MoveFireAim.FadeSeconds) + 1] == 1f, "without the restart the arm would be down here");
        Assert.Equal(0f, w[second + F(2.0 + MoveFireAim.FadeSeconds) + 1]);
    }

    [Fact]
    public void PA02_Shots_in_the_landing_part_restart_a_live_hold_but_a_shot_after_it_ran_out_starts_none()
    {
        int first = F(0.2), landing = F(0.9), late = F(0.9) + F(2.0) + F(0.3);
        var w = Run(F(6.0), f => new Step(Shot: f == first || f == landing || f == late, HopFlight: f < F(0.73)));
        Assert.Equal(1f, w[landing + F(2.0) - 1]);   // restarted by the landing shot
        // The late shot is on the ground 2.3 s after the landing shot: the hold has run out, so it raises the plain window only (the ready posture shows it there).
        Assert.Equal(0f, w[late + F(MoveFireAim.FireWindowSeconds) + 1]);
    }

    // PA-03 -----------------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void PA03_Shots_outside_the_hops_flight_keep_the_0_311_s_window()
    {
        // A landing-only shot, a roll or heavy hop shot, a jump-pack flight shot: none of them is the hop's flight, so no hold starts.
        int shot = F(0.5);
        var w = Run(F(3.0), f => new Step(Shot: f == shot, HopFlight: false));
        Assert.Equal(1f, w[shot + F(0.1)]);   // inside the window's full part (0.111 s)
        Assert.Equal(0f, w[shot + F(MoveFireAim.FireWindowSeconds) + 1]);
        Assert.Equal(double.NegativeInfinity, MoveFireAim.HoldNext(double.NegativeInfinity, 1.0, shotNow: true, pistol: true, hopFlight: false, taken: false, oldHold: false));
    }

    [Fact]
    public void PA03_A_two_handed_weapon_in_the_hop_starts_no_hold()
    {
        int shot = F(0.1);
        var w = Run(F(3.0), f => new Step(Shot: f == shot, HopFlight: f < F(0.73), Pistol: false));
        Assert.Equal(0f, w[shot + F(MoveFireAim.FireWindowSeconds) + 1]);
    }

    [Fact]
    public void PA03_The_restore_switch_gives_the_old_window_exactly()
    {
        int shot = F(0.1);
        var held = Run(F(3.0), f => new Step(Shot: f == shot, HopFlight: f < F(0.73)), oldHold: true);
        var plain = Run(F(3.0), f => new Step(Shot: f == shot, HopFlight: false));
        Assert.Equal(plain, held);
        for (int f = 0; f < held.Length; f++) Assert.Equal(MoveFireAim.Weight(f * Frame - shot * Frame, false), held[f]);
    }

    [Fact]
    public void PA03_An_action_that_takes_the_arm_ends_the_hold_at_once()
    {
        int shot = F(0.1), reload = F(1.0);
        var w = Run(F(3.0), f => new Step(Shot: f == shot, HopFlight: f < F(0.73), Taken: f == reload));
        Assert.Equal(1f, w[reload - 1]);
        Assert.Equal(0f, w[reload]);
        Assert.Equal(0f, w[reload + 10]);   // and it does not come back once the action is over
    }

    [Theory]
    //          alive  react  melee  switch reload throw  rush   jump   sprint aim    flight  taken
    [InlineData(true,  false, false, false, false, false, false, false, false, false, false, false)]
    [InlineData(false, false, false, false, false, false, false, false, false, false, false, true)]    // death
    [InlineData(true,  true,  false, false, false, false, false, false, false, false, false, true)]    // a hit reaction
    [InlineData(true,  false, true,  false, false, false, false, false, false, false, false, true)]    // a melee attack
    [InlineData(true,  false, false, true,  false, false, false, false, false, false, false, true)]    // a weapon switch
    [InlineData(true,  false, false, false, true,  false, false, false, false, false, false, true)]    // a reload
    [InlineData(true,  false, false, false, false, true,  false, false, false, false, false, true)]    // a throw
    [InlineData(true,  false, false, false, false, false, true,  false, false, false, false, true)]    // the bull rush
    [InlineData(true,  false, false, false, false, false, false, true,  false, false, false, true)]    // a jump-pack jump
    [InlineData(true,  false, false, false, false, false, false, false, true,  false, false, true)]    // a sprint
    [InlineData(true,  false, false, false, false, false, false, false, false, true,  false, true)]    // aim mode on the ground
    [InlineData(true,  false, false, false, false, false, false, false, false, true,  true,  false)]   // Aim in the hop's flight keeps it (item 1b Q1)
    public void PA03_What_takes_the_arm(bool alive, bool reacting, bool melee, bool switching, bool reloading, bool throwing, bool rushing, bool jumping, bool sprinting, bool aiming, bool hopFlight, bool taken) =>
        Assert.Equal(taken, MoveFireAim.HoldTaken(new MoveFireAim.HoldSeen
        {
            Alive = alive, Reacting = reacting, Melee = melee, Switching = switching, Reloading = reloading, Throwing = throwing, Rushing = rushing,
            Jump = jumping ? JumpPhase.Hang : JumpPhase.None, Grounded = !jumping, SprintLast = sprinting, Locomotion = true, Aiming = aiming, HopFlight = hopFlight,
        }));

    // Repair round 1 (review review-pistol-hop-arm-fable.md on c7611250) --------------------------------------------------------------------------

    /// <summary>One frame of a timeline with what the view sees, reckoned through <see cref="MoveFireAim.HoldTaken(in MoveFireAim.HoldSeen)"/> as <c>MoveFireHoldAt</c> does.</summary>
    static float[] RunSeen(int frames, Func<int, (bool Shot, MoveFireAim.HoldSeen Seen)> at)
    {
        var weights = new float[frames];
        double holdAt = double.NegativeInfinity, shotAt = double.NegativeInfinity;
        for (int f = 0; f < frames; f++)
        {
            double now = f * Frame;
            var (shot, seen) = at(f);
            if (shot) shotAt = now;
            holdAt = MoveFireAim.HoldNext(holdAt, now, shot, pistol: true, seen.HopFlight, MoveFireAim.HoldTaken(seen), oldHold: false);
            weights[f] = MoveFireAim.ArmWeight(now - shotAt, charging: false, now - holdAt);
        }
        return weights;
    }

    [Fact]
    public void B1_Sprint_hop_shot_the_hold_starts()
    {
        // 0 to 0.5 s: the sprint loop on the locomotion path. 0.5 s: the hop out of the sprint (allowed by the sim): take-off and flight to 1.23 s, landing part to 2.38 s; the
        // locomotion placement is not reached, so SprintLast stays true (stale) through all of it. 2.38 s on: walking, the locomotion clears the flag. One shot at 0.7 s in the flight.
        int hop = F(0.5), landing = F(1.23), after = F(2.38), shot = F(0.7);
        var w = RunSeen(F(4.0), f =>
        {
            bool loco = f < hop || f >= after;
            var seen = new MoveFireAim.HoldSeen
            {
                Alive = true, Locomotion = loco, SprintLast = f < after,   // set by the sprint frames, cleared only by the first locomotion frame after the hop
                HopFlight = f >= hop && f < landing, Grounded = f < hop || f >= landing,
            };
            return (f == shot, seen);
        });
        for (int f = shot; f < shot + F(2.0); f++) Assert.Equal(1f, w[f]);   // the hold runs its 2 s (on c7611250 the stale flag took it: down after 0.311 s)
        Assert.Equal(0f, w[shot + F(2.0 + MoveFireAim.FadeSeconds) + 1]);
    }

    [Fact]
    public void B1_The_sprint_loop_flag_counts_only_on_a_locomotion_frame_the_stop_always()
    {
        Assert.False(MoveFireAim.HoldSprinting(sprintStop: false, sprintLast: true, locomotion: false));   // a hop, jump or roll frame: the flag is stale
        Assert.True(MoveFireAim.HoldSprinting(sprintStop: false, sprintLast: true, locomotion: true));     // a real sprint on the ground takes the arm
        Assert.True(MoveFireAim.HoldSprinting(sprintStop: true, sprintLast: false, locomotion: false));    // the record's sprint stop, every path
        Assert.False(MoveFireAim.HoldSprinting(false, false, true));
    }

    [Fact]
    public void B1_A_sprint_on_the_ground_after_the_hop_still_ends_the_hold()
    {
        int shot = F(0.1), sprint = F(1.5);
        var w = RunSeen(F(3.0), f => (f == shot, new MoveFireAim.HoldSeen
        {
            Alive = true, HopFlight = f < F(0.73), Locomotion = f >= F(1.2), SprintLast = f >= sprint, Grounded = true,
        }));
        Assert.Equal(1f, w[sprint - 1]);
        Assert.Equal(0f, w[sprint]);
    }

    [Theory]
    //          jump               grounded  jumping
    [InlineData(JumpPhase.None,    true,     false)]
    [InlineData(JumpPhase.TakeOff, true,     false)]   // the take-off on the ground is the hop's too
    [InlineData(JumpPhase.Ascent,  true,     false)]   // c7611250: a seen hop's take-off reads Ascent on the ground; it must not end a live hold
    [InlineData(JumpPhase.Ascent,  false,    true)]
    [InlineData(JumpPhase.Hang,    false,    true)]
    [InlineData(JumpPhase.Fall,    false,    true)]
    [InlineData(JumpPhase.Dive,    false,    true)]
    [InlineData(JumpPhase.Landed,  true,     true)]
    [InlineData(JumpPhase.Recover, true,     true)]
    public void P3_A_jump_counts_once_it_leaves_the_ground(JumpPhase jump, bool grounded, bool jumping) =>
        Assert.Equal(jumping, MoveFireAim.HoldJumping(jump, grounded));

    [Fact]
    public void P3_A_frame_gap_ends_the_hold_a_frame_in_a_row_keeps_it()
    {
        Assert.Equal(5.0, MoveFireAim.HoldAfterGap(5.0, priorFrame: 99, frame: 100));
        Assert.Equal(double.NegativeInfinity, MoveFireAim.HoldAfterGap(5.0, priorFrame: 98, frame: 100));   // a frame drawn by another pose path in between
        Assert.Equal(5.0, MoveFireAim.HoldAfterGap(5.0, priorFrame: ulong.MaxValue, frame: 100));          // never reckoned
        Assert.Equal(5.0, MoveFireAim.HoldAfterGap(5.0, priorFrame: 100, frame: 100));
    }

    [Theory]
    //          switchShown reloadShown venting
    [InlineData(true,       false,      false)]   // another player's switch: LocoTrack.Switch (the slim record has no SwitchLeft)
    [InlineData(false,      true,       false)]   // another player's inferred reload clip shown (the slim record has no ReloadLeft)
    [InlineData(false,      false,      true)]    // the plasma pistol's vent, own and seen
    public void B3_Another_players_reload_switch_or_vent_ends_the_hold(bool switchShown, bool reloadShown, bool venting)
    {
        int shot = F(0.1), action = F(1.0);
        var w = RunSeen(F(3.0), f => (f == shot, new MoveFireAim.HoldSeen
        {
            Alive = true, HopFlight = f < F(0.73), Grounded = true, Locomotion = f >= F(0.73),
            // the record fields stay false all along, as in a slim record
            SwitchShown = switchShown && f >= action, ReloadShown = reloadShown && f >= action, Venting = venting && f >= action,
        }));
        Assert.Equal(1f, w[action - 1]);
        Assert.Equal(0f, w[action]);
        Assert.Equal(0f, w[action + F(0.5)]);
    }

    [Fact]
    public void B2_The_hold_keeps_the_pistol_in_hand_for_its_2_s_on_frames_it_was_reckoned()
    {
        Assert.True(MoveFireAim.HoldKeepsPistol(0.0, reckonedNow: true, pistolSlot: true));
        Assert.True(MoveFireAim.HoldKeepsPistol(MoveFireAim.HopHoldSeconds, true, true));
        Assert.False(MoveFireAim.HoldKeepsPistol(MoveFireAim.HopHoldSeconds + 0.01, true, true));   // in the fade the hammer's draw clip has the pistol
        Assert.False(MoveFireAim.HoldKeepsPistol(1.0, reckonedNow: false, pistolSlot: true));         // a frame another pose path drew (strike, reaction, execution)
        Assert.False(MoveFireAim.HoldKeepsPistol(1.0, true, pistolSlot: false));
        Assert.False(MoveFireAim.HoldKeepsPistol(double.PositiveInfinity, true, true));               // no hold
    }

    [Fact]
    public void B2_When_the_hold_lets_the_pistol_go_the_hammer_draw_starts_again_only_once_and_only_where_the_stance_would_holster_it()
    {
        Assert.True(MoveFireAim.HammerDrawAgain(keptLastFrame: true, keepsNow: false, stowedNow: true, armFree: true));
        Assert.False(MoveFireAim.HammerDrawAgain(keptLastFrame: false, keepsNow: false, stowedNow: true, armFree: true));   // not kept before: the core's own draw rules
        Assert.False(MoveFireAim.HammerDrawAgain(true, keepsNow: true, stowedNow: true, armFree: true));                   // still held
        Assert.False(MoveFireAim.HammerDrawAgain(true, false, stowedNow: false, armFree: true));                           // no hammer stance (no hammer, pistol up, a strike)
        Assert.False(MoveFireAim.HammerDrawAgain(true, false, true, armFree: false));                                      // a reload, switch, vent, reaction or a move owns the arm
    }

    [Fact]
    public void S1_A_seen_players_held_arm_keeps_the_last_shots_direction_while_evading_then_follows_the_aim()
    {
        Assert.Equal(MoveFireAim.SeenArmAim.ShotEnd, MoveFireAim.SeenAim(shotFresh: true, evading: true, holdUp: true, hasHeldShot: true));
        Assert.Equal(MoveFireAim.SeenArmAim.HeldShot, MoveFireAim.SeenAim(shotFresh: false, evading: true, holdUp: true, hasHeldShot: true));    // flight or landing after 0.311 s
        Assert.Equal(MoveFireAim.SeenArmAim.CurrentAim, MoveFireAim.SeenAim(shotFresh: false, evading: false, holdUp: true, hasHeldShot: true)); // on the ground: the record's yaw is the aim again
        Assert.Equal(MoveFireAim.SeenArmAim.CurrentAim, MoveFireAim.SeenAim(false, true, holdUp: false, hasHeldShot: true));                    // a plain window in a roll: as before
        Assert.Equal(MoveFireAim.SeenArmAim.CurrentAim, MoveFireAim.SeenAim(false, true, true, hasHeldShot: false));
    }

    [Fact]
    public void PA03_The_hold_is_drawn_over_the_movement_only_when_nothing_else_holds_the_weapon()
    {
        Assert.True(MoveFireAim.HoldDrawn(1f, readyPlaced: false, aiming: false, sprinting: false));
        Assert.False(MoveFireAim.HoldDrawn(0f, false, false, false));
        Assert.False(MoveFireAim.HoldDrawn(1f, readyPlaced: true, aiming: false, sprinting: false));   // the ready posture aims already
        Assert.False(MoveFireAim.HoldDrawn(1f, false, aiming: true, sprinting: false));
        Assert.False(MoveFireAim.HoldDrawn(1f, false, false, sprinting: true));
        Assert.False(MoveFireAim.HoldDrawn(float.NaN, false, false, false));
    }

    [Fact]
    public void PA03_Without_a_hold_the_arm_weight_is_the_fire_windows_unchanged()
    {
        for (double t = -0.1; t < 0.5; t += 0.01)
        {
            Assert.Equal(MoveFireAim.Weight(t, false), MoveFireAim.ArmWeight(t, false, double.PositiveInfinity));
            Assert.Equal(1f, MoveFireAim.ArmWeight(t, true, double.PositiveInfinity));
        }
    }
}

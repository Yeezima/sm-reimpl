using System;
using System.Linq;
using SmClient.Extras.FirstShot;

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
        Assert.Equal(taken, MoveFireAim.HoldTaken(alive, reacting, melee, switching, reloading, throwing, rushing, jumping, sprinting, aiming, hopFlight));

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

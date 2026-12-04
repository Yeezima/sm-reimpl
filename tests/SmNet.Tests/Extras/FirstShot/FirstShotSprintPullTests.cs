using SmNet;
using SmSim;
using static SmNet.Tests.Extras.FirstShot.FirstShotKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// First shot: the sprint pull (player feel item 1; lead ruling 2026-11-30, the sentinel latch). A fresh press that really fires ends the ground sprint and fires on its tick; while the trigger
/// stays engaged the body runs (<see cref="PlayerState.ReadyTicks"/> = <see cref="SmSim.FirstShot.LatchTicks"/>); on release the sprint resumes. Shift pressed onto a held trigger sprints and blocks it,
/// and a trigger held through a sprint fires only on a fresh press, as in the faithful game. A press that cannot fire leaves the sprint alone.
/// </summary>
public class FirstShotSprintPullTests
{
    const InputButtons F = InputButtons.Fire, S = InputButtons.Sprint, N = InputButtons.None;

    static PlayerState Sprinted(SimConfig c, int cls, int ticks = 30)
    {
        var s = Fresh(c, cls);
        for (int k = 0; k < ticks; k++) Step(ref s, c, S, 0f, 1f);
        Assert.Equal(SprintSpeed, Speed(s), 1e-3f);
        return s;
    }

    [Theory]
    [InlineData(AssaultBolt)]
    [InlineData(AssaultPlasma)]
    [InlineData(Tactical)]
    [InlineData(TacticalBurst)]
    [InlineData(ReadyDevastator)]
    public void A_fresh_press_in_a_sprint_fires_on_its_tick(int cls)
    {
        var s = Sprinted(Flag, cls);
        var e = Step(ref s, Flag, S | F, 0f, 1f);
        if (cls == AssaultPlasma) { Assert.False(e.Fired); Assert.True(s.Charging); }   // the charge starts on the press tick
        else Assert.True(e.Fired);
        Assert.Equal(SmSim.FirstShot.LatchTicks(Flag), s.ReadyTicks);
    }

    [Fact]
    public void While_the_trigger_is_down_the_body_runs_and_on_release_it_sprints_again()
    {
        var s = Sprinted(Flag, Tactical);
        var speeds = new List<float>();
        for (int k = 0; k < 15; k++)
        {
            Step(ref s, Flag, S | F, 0f, 1f);
            Assert.Equal(SmSim.FirstShot.LatchTicks(Flag), s.ReadyTicks);
            speeds.Add(Speed(s));
        }
        Assert.Equal(Run, speeds[^1], 1e-3f);   // the full-auto rifle fires on and the body runs
        Step(ref s, Flag, S, 0f, 1f);
        Assert.Equal(0, s.ReadyTicks);   // the first sprint tick after: lowered
        for (int k = 0; k < 15; k++) Step(ref s, Flag, S, 0f, 1f);
        Assert.Equal(SprintSpeed, Speed(s), 1e-3f);
    }

    [Fact]
    public void A_plasma_charge_begun_by_a_pull_fires_on_release_and_then_the_sprint_resumes()
    {
        var s = Sprinted(Flag, AssaultPlasma);
        Assert.False(Step(ref s, Flag, S | F, 0f, 1f).Fired);
        for (int k = 0; k < 5; k++) { Assert.False(Step(ref s, Flag, S | F, 0f, 1f).Fired); Assert.True(s.Charging); }
        var e = Step(ref s, Flag, S, 0f, 1f);
        Assert.True(e.Fired);
        Assert.Equal(0, e.ShotStage);
        Assert.True(s.ReadyTicks <= Flag.ReadyHoldTicks);
        for (int k = 0; k < 20; k++) Step(ref s, Flag, S, 0f, 1f);
        Assert.Equal(SprintSpeed, Speed(s), 1e-3f);
    }

    [Fact]
    public void A_burst_begun_by_a_pull_finishes()
    {
        var s = Sprinted(Flag, TacticalBurst);
        int clip = s.Clip;
        Assert.True(Step(ref s, Flag, S | F, 0f, 1f).Fired);
        int shots = 1;
        for (int k = 0; k < 10; k++) if (Step(ref s, Flag, S, 0f, 1f).Fired) shots++;   // trigger released at once
        Assert.Equal(3, shots);
        Assert.Equal(clip - 3, s.Clip);
    }

    [Theory]
    [InlineData(AssaultBolt)]
    [InlineData(Tactical)]
    public void Shift_pressed_onto_a_held_trigger_sprints_and_stops_the_fire(int cls)
    {
        foreach (var c in new[] { Flag, Faithful })
        {
            var s = Fresh(c, cls);
            for (int k = 0; k < 10; k++) Step(ref s, c, F, 0f, 1f);   // walking, trigger held (gun up)
            var shots = new List<int>();
            for (int k = 0; k < 30; k++) if (Step(ref s, c, F | S, 0f, 1f).Fired) shots.Add(k);
            Assert.Empty(shots);
            Assert.Equal(SprintSpeed, Speed(s), 1e-3f);
            Assert.True(s.ReadyTicks <= c.ReadyHoldTicks);
        }
    }

    [Fact]
    public void A_trigger_held_through_a_sprint_fires_only_on_a_fresh_press()
    {
        // Held from before the sprint: nothing; a fresh press (release, press) pulls.
        var s = Fresh(Flag, AssaultBolt);
        Step(ref s, Flag, F);
        for (int k = 0; k < 30; k++) Assert.False(Step(ref s, Flag, F | S, 0f, 1f).Fired);
        Step(ref s, Flag, S, 0f, 1f);
        Assert.True(Step(ref s, Flag, F | S, 0f, 1f).Fired);

        // Held through a reload that ends in the sprint: no shot when the reload ends.
        var r = Sprinted(Flag, Tactical) with { Clip = 0 };
        r = r with { ReloadLeft = 0.2f };
        for (int k = 0; k < 30; k++) Assert.False(Step(ref r, Flag, F | S, 0f, 1f).Fired);
        Assert.Equal(SprintSpeed, Speed(r), 1e-3f);
    }

    [Fact]
    public void A_press_that_cannot_fire_leaves_the_sprint_alone()
    {
        var spoilers = new (string Name, int Cls, Func<PlayerState, PlayerState> Spoil)[]
        {
            ("dry", AssaultBolt, p => p with { Clip = 0, Reserve = 0 }),
            ("cooling", Tactical, p => p with { Cooldown = 1f }),
            ("overheated", AssaultPlasma, p => p with { Overheated = true, Heat = 100f }),
            ("reloading", Tactical, p => p with { ReloadLeft = 1f, Clip = 0 }),
            ("switching", Tactical, p => p with { SwitchLeft = 0.5f }),
        };
        foreach (var (name, cls, spoil) in spoilers)
        {
            var s = spoil(Sprinted(Flag, cls));
            for (int k = 0; k < 6; k++)
            {
                var e = Step(ref s, Flag, S | (k % 2 == 0 ? F : N), 0f, 1f);
                Assert.False(e.Fired, name);
                Assert.Equal(SprintSpeed, Speed(s), 1e-3f);
                Assert.True(s.ReadyTicks <= Flag.ReadyHoldTicks, name);
            }
        }
    }

    [Fact]
    public void The_bull_rush_stays_committed()
    {
        // Item 1's rule (--old-move-fire): move fire (item 1b) fires during the charge instead (MoveFireChargeTests).
        var rushConfig = ChargeCancelKit() with { OldMoveFire = true };
        var s = Combat.Respawned(new PlayerState(1, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, 0f, true) { Class = 0 }, rushConfig);
        for (int k = 0; k < 30; k++) Step(ref s, rushConfig, S, 0f, 1f);
        Step(ref s, rushConfig, S | InputButtons.MeleeHeavy, 0f, 1f);
        Assert.NotEqual(RushPhase.None, s.Rush);
        for (int k = 0; k < 20 && s.Rush != RushPhase.None; k++) Assert.False(Step(ref s, rushConfig, S | (k % 2 == 0 ? F : N), 0f, 1f).Fired);
    }

    /// <summary>The flag on the charge class of the bull-rush tests (RushTests' config).</summary>
    static SimConfig ChargeCancelKit() => RushTests.Config with { Extras = ContentExtras.FirstShot, Cancel = CancelLive.Of(CancelData.Baseline) };

    [Fact]
    public void The_latch_survives_the_own_record()
    {
        var s = Sprinted(Flag, Tactical);
        Step(ref s, Flag, S | F, 0f, 1f);
        Assert.Equal(SmSim.FirstShot.LatchTicks(Flag), s.ReadyTicks);
        // The own record of a snapshot (the client reconciles from it): ReadyTicks is a u16, exact.
        var bytes = Protocol.Write(new Snapshot(1, 1, 1, [s], Self: s.PlayerId));
        var back = Assert.Single(Assert.IsType<Snapshot>(Protocol.Read(bytes)).Players);
        Assert.Equal(s.ReadyTicks, back.ReadyTicks);
        Assert.True(SmSim.FirstShot.Latched(back, Flag));
    }

    [Theory]
    [InlineData(AssaultBolt)]
    [InlineData(AssaultPlasma)]
    [InlineData(Tactical)]
    [InlineData(TacticalBurst)]
    public void Faithful_and_the_restore_switch_fire_nothing_in_a_sprint(int cls)
    {
        foreach (var c in new[] { Faithful, Restored })
        {
            var s = Sprinted(c, cls);
            for (int k = 0; k < 20; k++)
            {
                Assert.False(Step(ref s, c, S | (k % 3 == 0 ? F : N), 0f, 1f).Fired);
                Assert.Equal(SprintSpeed, Speed(s), 1e-3f);
                Assert.False(s.Charging);
            }
        }
    }
}

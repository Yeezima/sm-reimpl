using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// The 12-05 cancel default (owner 2026-12-05) under move fire (Extended): fire and aim in a charge or an aerial tackle do nothing before 0.3 s and end it from 0.3 s (fire shooting on that tick),
/// where move fire alone fired through them with no cut. The faithful side is in <see cref="CancelDefaultTests"/>. Synthetic data only.
/// </summary>
public class MoveFireCancelDefaultTests(ITestOutputHelper output)
{
    const float Dt = 1f / 30f;
    const InputButtons F = InputButtons.Sprint | InputButtons.MeleeHeavy;
    static (PlayerState Before, PlayerState After, bool Fired) ChargeThen(SimConfig c, int cls, int idle, InputButtons press, WeaponSlot? slot = null) => CancelDefaultTests.ChargeThen(c, cls, idle, press, slot);

    [Fact]
    public void A_fire_press_in_a_charge_does_nothing_before_0_3_s_and_ends_it_and_fires_on_that_tick()
    {
        // On the 11-23 default move fire fired with no cut through the whole charge; the 12-05 table decides now (window 0.3 s-end).
        var c = MoveFireKit.On with { Cancel = CancelLive.Of(CancelData.Shipped) };
        int refused = 0, ended = 0;
        for (int idle = 1; idle < 25; idle++)
        {
            var (before, after, fired) = CancelDefaultTests.ChargeThen(c, MoveFireKit.Tactical, idle, InputButtons.Fire, WeaponSlot.Pistol);
            if (before.Rush != RushPhase.Rush) break;
            float t = before.RushTicks * Dt;
            if (t < 0.3f - 1e-3f) { refused++; Assert.False(fired, $"t {t:F3}: a shot before 0.3 s"); Assert.Equal(RushPhase.Rush, after.Rush); }
            else { ended++; Assert.True(fired, $"t {t:F3}: no shot on the tick the charge ended"); Assert.NotEqual(RushPhase.Rush, after.Rush); }
            output.WriteLine($"fire at {t:F3} s -> rush {after.Rush}, fired {fired}");
        }
        Assert.True(refused >= 7 && ended >= 3, $"refused {refused}, ended {ended}");
    }

    [Fact]
    public void A_fire_hold_from_the_charge_start_ends_it_at_0_3_s_and_a_full_auto_weapon_fires_there()
    {
        var c = MoveFireKit.On with { Cancel = CancelLive.Of(CancelData.Shipped) };
        var s = MoveFireKit.Fresh(c, MoveFireKit.Tactical, WeaponSlot.Ranged);
        s = CancelDefaultTests.StepE(s, c, CancelDefaultTests.F | InputButtons.Fire, 1f, out var e0);
        Assert.Equal(RushPhase.Rush, s.Rush);
        Assert.False(e0.Fired);
        int endTick = -1, firstShot = -1;
        for (int k = 1; k < 20; k++)
        {
            bool wasRush = s.Rush == RushPhase.Rush; int ticks = s.RushTicks;
            s = CancelDefaultTests.StepE(s, c, InputButtons.Fire, 0f, out var e);
            output.WriteLine($"tick {k}: rush {s.Rush} ticks {s.RushTicks} fired {e.Fired} (was {wasRush}, {ticks} ticks)");
            if (wasRush && s.Rush != RushPhase.Rush && endTick < 0) { endTick = ticks; }
            if (e.Fired && firstShot < 0) firstShot = k;
            if (firstShot < 0 && wasRush && s.Rush == RushPhase.Rush) Assert.False(e.Fired);
        }
        output.WriteLine($"ended with {endTick} ticks of charge, first shot on tick {firstShot}");
        Assert.Equal(9, endTick);   // 0.3 s
        Assert.True(firstShot > 0);
    }

    [Fact]
    public void An_aim_press_in_a_charge_does_nothing_before_0_3_s_and_ends_it_into_aim_mode_after()
    {
        var c = MoveFireKit.On with { Cancel = CancelLive.Of(CancelData.Shipped) };
        int refused = 0, ended = 0;
        for (int idle = 1; idle < 25; idle++)
        {
            var (before, after, _) = ChargeThen(c, MoveFireKit.Tactical, idle, InputButtons.Aim);
            if (before.Rush != RushPhase.Rush) break;
            float t = before.RushTicks * Dt;
            if (t < 0.3f - 1e-3f) { refused++; Assert.Equal(RushPhase.Rush, after.Rush); Assert.False(after.Aiming); }
            else { ended++; Assert.NotEqual(RushPhase.Rush, after.Rush); Assert.True(after.Aiming); }
        }
        Assert.True(refused >= 7 && ended >= 3, $"refused {refused}, ended {ended}");
    }

    [Fact]
    public void A_fire_press_in_an_aerial_tackle_does_nothing_before_0_3_s_and_ends_it_and_fires_after()
    {
        var c = MoveFireKit.On with { Cancel = CancelLive.Of(CancelData.Shipped) };
        int refused = 0, ended = 0;
        for (int idle = 0; idle < 20; idle++)
        {
            var s = MoveFireKit.Fresh(c, MoveFireKit.AssaultBolt, WeaponSlot.Pistol);
            MoveFireKit.Step(ref s, c, InputButtons.Jump, 0f, 1f);
            MoveFireKit.Step(ref s, c, InputButtons.None, 0f, 1f);
            while (s.EvadeTicks < 11) MoveFireKit.Step(ref s, c, InputButtons.None);
            MoveFireKit.Step(ref s, c, InputButtons.Melee, 0f, 1f);
            Assert.Equal(RushPhase.DashAttack, s.Rush);
            MoveFireKit.Step(ref s, c, InputButtons.None);
            for (int i = 0; i < idle; i++) MoveFireKit.Step(ref s, c, InputButtons.None);
            if (s.Rush != RushPhase.DashAttack) break;
            float t = s.RushTicks * Dt;
            var e = MoveFireKit.Step(ref s, c, InputButtons.Fire);
            if (t < 0.3f - 1e-3f) { refused++; Assert.False(e.Fired, $"t {t:F3}"); Assert.Equal(RushPhase.DashAttack, s.Rush); }
            else { ended++; Assert.True(e.Fired, $"t {t:F3}"); Assert.NotEqual(RushPhase.DashAttack, s.Rush); }
            output.WriteLine($"tackle: fire at {t:F3} s -> rush {s.Rush}, fired {e.Fired}");
        }
        Assert.True(refused >= 5 && ended >= 3, $"refused {refused}, ended {ended}");
    }

    [Fact]
    public void Prediction_parity_through_a_charge_with_fire_at_0_1_s_and_0_4_s_under_move_fire()
    {
        var c = MoveFireKit.On with { Cancel = CancelLive.Of(CancelData.Shipped) };
        var a = MoveFireKit.Fresh(c, MoveFireKit.Tactical, WeaponSlot.Pistol); var b = a;
        int shots = 0; bool endedAtFire = false;
        for (int t = 0; t < 60; t++)
        {
            var buttons = t == 0 ? F : t is 3 or 12 ? InputButtons.Fire : InputButtons.None;   // the charge from tick 0; fire 0.1 s and 0.4 s into it
            var input = new PlayerInput((uint)t, 0f, t == 0 ? 1f : 0f, 0f, buttons);
            var before = a;
            a = Combat.StepPlayer(a, input, c, out var ea);
            b = Combat.StepSelf(b, input, c, out bool fb, out _);
            Assert.Equal(a, b);
            Assert.Equal(ea.Fired, fb);
            if (ea.Fired) shots++;
            if (t == 3) { Assert.False(ea.Fired); Assert.Equal(RushPhase.Rush, a.Rush); }
            if (t == 12) endedAtFire = before.Rush == RushPhase.Rush && a.Rush != RushPhase.Rush && ea.Fired;
        }
        Assert.True(endedAtFire, "fire 0.4 s into the charge ends it and fires on that tick");
        Assert.Equal(1, shots);
    }
}

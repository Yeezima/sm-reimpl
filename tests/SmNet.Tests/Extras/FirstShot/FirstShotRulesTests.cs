using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.FirstShotKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// First shot (player feel batch 2026-11-29, item 1; <see cref="ContentExtras.FirstShot"/>): the sim rules under the flag against the faithful rules, on synthetic classes
/// (<see cref="FirstShotKit"/>). The default-config tests (OwnerRulesTests, ChargeTests, Combat2Tests, NoFireWhileSprintingTests, InputBufferTests) keep the faithful expectations unchanged.
/// </summary>
public class FirstShotRulesTests(ITestOutputHelper output)
{
    const InputButtons F = InputButtons.Fire, M = InputButtons.Melee, N = InputButtons.None;

    [Theory]
    [InlineData(AssaultBolt, 5)]   // pistol 0.167 s
    [InlineData(Tactical, 6)]      // rifle 0.2 s
    [InlineData(Devastator, 10)]   // the heavy family 0.333 s
    public void A_lowered_weapon_fires_on_the_press_tick_under_the_flag_and_after_its_raise_without(int cls, int raise)
    {
        var s = Fresh(Flag, cls);
        Assert.Equal(0, s.ReadyTicks);
        Assert.Equal([1], ShotTicks(ref s, Flag, k => k == 1 ? F : N, 20));
        Assert.Equal(0, s.RaiseTicks);
        var f = Fresh(Faithful, cls);
        Assert.Equal([1 + raise], ShotTicks(ref f, Faithful, k => k == 1 ? F : N, 20));
        var r = Fresh(Restored, cls);
        Assert.Equal([1 + raise], ShotTicks(ref r, Restored, k => k == 1 ? F : N, 20));
    }

    [Theory]
    [InlineData(AssaultBolt, 101)]
    [InlineData(AssaultPlasma, 102)]
    [InlineData(Tactical, 103)]
    [InlineData(TacticalBurst, 104)]
    [InlineData(Devastator, 105)]
    public void The_flag_lowered_trace_equals_the_faithful_raised_trace(int cls, int seed)
    {
        // Ammunition, reload, overheat and the rate of fire are unchanged: from a lowered weapon under the flag the weapon behaves tick for tick as the faithful one already raised.
        var rng = new Random(seed);
        for (int run = 0; run < 40; run++)
        {
            int clip = rng.Next(0, 2) == 0 ? rng.Next(0, 4) : -1;   // dry and nearly dry runs
            var fl = Fresh(Flag, cls);
            var fa = Fresh(Faithful, cls) with { ReadyTicks = Faithful.ReadyHoldTicks };
            if (clip >= 0) { fl = fl with { Clip = clip }; fa = fa with { Clip = clip }; }
            var buttons = N;
            for (int k = 0; k < 150; k++)
            {
                int roll = rng.Next(100);
                if (roll < 12) buttons ^= F;                       // taps and holds
                if (roll is >= 12 and < 15) buttons |= InputButtons.Reload; else buttons &= ~InputButtons.Reload;
                var a = Combat.StepPlayer(fl, new PlayerInput(0, 0f, 0f, 0f, buttons), Flag, out var ea);
                var b = Combat.StepPlayer(fa, new PlayerInput(0, 0f, 0f, 0f, buttons), Faithful, out var eb);
                Assert.True((ea.Fired, ea.ShotStage, a.Clip, a.Reserve, a.Heat, a.Overheated, a.Cooldown, a.ReloadLeft, a.Charging, a.ChargeTime, a.BurstLeft)
                    == (eb.Fired, eb.ShotStage, b.Clip, b.Reserve, b.Heat, b.Overheated, b.Cooldown, b.ReloadLeft, b.Charging, b.ChargeTime, b.BurstLeft),
                    $"class {cls} run {run} tick {k}: flag {a}; faithful {b}");
                (fl, fa) = (a, b);
            }
        }
    }

    public static TheoryData<string, int> Actions()
    {
        var d = new TheoryData<string, int>();
        foreach (var a in new[] { "hop", "swing", "sprint", "throw" })
            for (int j = 1; j <= 6; j++) d.Add(a, j);
        return d;
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public void L1_a_tap_then_a_hop_swing_sprint_or_throw_keeps_its_shot(string action, int j)
    {
        InputButtons Act() => action switch { "hop" => InputButtons.Jump, "swing" => M, "sprint" => InputButtons.Sprint, _ => InputButtons.Grenade };
        List<int> Play(SimConfig c, out PlayerState after)
        {
            var s = Fresh(c, AssaultBolt);
            var shots = new List<int>();
            for (int k = 1; k <= 20; k++)
            {
                var b = (k == 1 ? F : N) | (k == 1 + j || (action == "sprint" && k > 1 + j) ? Act() : N);
                if (Step(ref s, c, b, 0f, action == "sprint" && k >= 1 + j ? 1f : 0f).Fired) shots.Add(k);
                if (k == 1 + j)
                {
                    // The action starts on its own tick.
                    switch (action)
                    {
                        case "hop": Assert.True(s.Jump != JumpPhase.None || s.EvadeTicks > 0, $"{c.Extras}: no take-off"); break;
                        case "swing": Assert.True(s.MeleeStep > 0); break;
                        case "throw": Assert.True(s.Throwing); break;
                    }
                }
            }
            after = s;
            return shots;
        }
        Assert.Equal([1], Play(Flag, out var flagged));
        if (action == "sprint") Assert.True(Speed(flagged) > Run + 0.5f, "the sprint still runs");
        var faithful = Play(Faithful, out _);
        if (j <= 5) Assert.Empty(faithful);   // lost to the action that lowered the weapon in its raise (D1's measurement)
        else Assert.Equal([6], faithful);
    }

    static PlayerState InSwing(SimConfig c, int cls, int step, float time, bool queued = false) =>
        Fresh(c, cls) with { MeleeStep = step, MeleeTime = time, MeleeQueued = queued, MeleeHeld = false };

    [Fact]
    public void L4_a_pistol_tap_on_the_chain_tick_ends_the_string_and_fires()
    {
        // Light attack 1 with attack 2 queued, one tick before the combo window opens (0.5 s): the next tick chains.
        PlayerState Chain(SimConfig c) => InSwing(c, PlainPistol, 1, 0.5f - Dt * 0.5f, queued: true);
        var probe = Chain(Faithful);
        Step(ref probe, Faithful, N);
        Assert.Equal(2, probe.MeleeStep);   // the chain tick

        var s = Chain(Flag);
        var e = Step(ref s, Flag, F | M);   // a pistol press (and a melee press) on the chain tick
        Assert.True(e.Fired);
        Assert.Equal(0, s.MeleeStep);
        for (int k = 0; k < 15; k++) { Step(ref s, Flag, N); Assert.Equal(0, s.MeleeStep); }   // the melee press is used up: no strike replayed by the buffer

        var f = Chain(Faithful);
        Assert.False(Step(ref f, Faithful, F).Fired);
        Assert.Equal(2, f.MeleeStep);
        Assert.Empty(ShotTicks(ref f, Faithful, _ => N, 20));   // the press is lost
    }

    [Fact]
    public void L4_a_pistol_tap_on_the_string_reset_tick_ends_the_string_and_fires()
    {
        // Attack 3 (the string's end) one tick before its string reset (1.0 s): a melee press there starts attack 1 from rest in the faithful game.
        PlayerState Reset(SimConfig c) => InSwing(c, PlainPistol, 3, 1.0f - Dt * 0.5f) with { MeleeLock = 0f };
        var s = Reset(Flag);
        Assert.True(Step(ref s, Flag, F | M).Fired);
        Assert.Equal(0, s.MeleeStep);
        for (int k = 0; k < 15; k++) { Step(ref s, Flag, N); Assert.Equal(0, s.MeleeStep); }

        var f = Reset(Faithful);
        Assert.False(Step(ref f, Faithful, F | M).Fired);
        Assert.Equal(1, f.MeleeStep);   // the new string started
        Assert.Empty(ShotTicks(ref f, Faithful, _ => N, 20));
    }

    [Theory]
    [InlineData(AssaultBolt)]
    [InlineData(AssaultPlasma)]
    [InlineData(Tactical)]
    public void L3_fire_and_melee_on_the_same_tick_from_rest_swing_and_fire_nothing(int cls)
    {
        foreach (var c in new[] { Faithful, Flag })
        {
            var s = Fresh(c, cls);
            var e = Step(ref s, c, F | M);
            Assert.False(e.Fired);
            Assert.Equal(1, s.MeleeStep);
            Assert.False(s.Charging);
            Assert.Empty(ShotTicks(ref s, c, _ => N, 20));
        }
    }

    [Fact]
    public void L5_the_plasma_pistol_tap_in_a_swing_ends_it_and_fires_on_release()
    {
        int rangedTicks = (int)(LightSteps[0].RangedAt / Dt);
        for (int k = 1; k < rangedTicks; k++)
        {
            var s = Fresh(Flag, AssaultPlasma);
            Step(ref s, Flag, M);
            for (int t = 1; t < k; t++) Step(ref s, Flag, N);
            Assert.True(s.MeleeStep > 0);
            Assert.False(Step(ref s, Flag, F).Fired);
            Assert.Equal(0, s.MeleeStep);   // the press ended the swing
            Assert.True(s.Charging);        // and started the charge at once
            var e = Step(ref s, Flag, N);
            Assert.True(e.Fired, $"tap at swing tick {k}");
            Assert.Equal(0, e.ShotStage);

            var f = Fresh(Faithful, AssaultPlasma);
            Step(ref f, Faithful, M);
            for (int t = 1; t < k; t++) Step(ref f, Faithful, N);
            Assert.False(Step(ref f, Faithful, F).Fired);
            Assert.True(f.MeleeStep > 0);   // ignored in the faithful game
            Assert.Empty(ShotTicks(ref f, Faithful, _ => N, 5));
        }
    }

    [Fact]
    public void L5_the_plasma_pistol_hold_in_a_swing_gives_the_charged_shot()
    {
        var s = Fresh(Flag, AssaultPlasma);
        Step(ref s, Flag, M);
        for (int t = 0; t < 3; t++) Step(ref s, Flag, N);
        for (int t = 0; t < 20; t++) Assert.False(Step(ref s, Flag, F).Fired);
        var e = Step(ref s, Flag, N);
        Assert.Equal((true, 2), (e.Fired, e.ShotStage));
    }

    [Fact]
    public void A_dry_cooling_or_overheated_plasma_press_cancels_nothing()
    {
        foreach (var spoil in new Func<PlayerState, PlayerState>[] { p => p with { Clip = 0 }, p => p with { Cooldown = 1f }, p => p with { Overheated = true, Heat = 100f } })
        {
            var s = Fresh(Flag, AssaultPlasma);
            Step(ref s, Flag, M);
            Step(ref s, Flag, N);
            s = spoil(s);
            Assert.False(Step(ref s, Flag, F).Fired);
            Assert.True(s.MeleeStep > 0);
            Assert.False(s.Charging);
        }
    }

    [Fact]
    public void The_bolt_pistol_cancel_fires_on_the_press_tick_with_a_real_raise_delay()
    {
        var s = Fresh(Flag, PlainPistol);
        Step(ref s, Flag, M);
        Step(ref s, Flag, N);
        Assert.True(Step(ref s, Flag, F).Fired);
        Assert.Equal(0, s.MeleeStep);

        // Faithful (pins today's behaviour that Combat2Tests' no-raise pistol hides): the swing ends on the press, the shot 5 ticks later.
        var f = Fresh(Faithful, PlainPistol);
        Step(ref f, Faithful, M);
        Step(ref f, Faithful, N);
        Assert.False(Step(ref f, Faithful, F).Fired);
        Assert.Equal(0, f.MeleeStep);
        Assert.Equal([5], ShotTicks(ref f, Faithful, _ => N, 10));
    }

    [Fact]
    public void Plasma_tap_and_hold_thresholds_heat_and_cadence_are_unchanged()
    {
        // The ChargeTests numbers, from a LOWERED pistol under the flag.
        var s = Fresh(Flag, AssaultPlasma);
        Assert.False(Step(ref s, Flag, F).Fired);
        Assert.True(s.Charging);
        var e = Step(ref s, Flag, N);
        Assert.True(e.Fired);
        Assert.Equal(0, e.ShotStage);
        Assert.Equal(99, s.Clip);
        Assert.Equal(28f * Dt + 6.5f, s.Heat, 3);

        s = Fresh(Flag, AssaultPlasma);
        for (int k = 0; k < 19; k++) Step(ref s, Flag, F);
        e = Step(ref s, Flag, N);
        Assert.Equal((true, 0, 99), (e.Fired, e.ShotStage, s.Clip));

        s = Fresh(Flag, AssaultPlasma);
        for (int k = 0; k < 20; k++) Step(ref s, Flag, F);
        e = Step(ref s, Flag, N);
        Assert.Equal((true, 2, 90), (e.Fired, e.ShotStage, s.Clip));
        Assert.True(s.Overheated);

        s = Fresh(Flag, AssaultPlasma) with { Clip = 5 };
        Assert.True(Step(ref s, Flag, F).Fired);   // too few rounds to charge: the basic shot on the press
        Assert.Equal(4, s.Clip);

        // Cadence: taps every tick fire no faster than the shot cooldown (0.1 s, 3 ticks).
        s = Fresh(Flag, AssaultPlasma);
        var shots = ShotTicks(ref s, Flag, k => k % 2 == 1 ? F : N, 30);
        Assert.All(shots.Zip(shots.Skip(1)), p => Assert.True(p.Second - p.First >= 3));
    }

    /// <summary>The tick (1-based) the Assault's dash starts after a Space tap on tick 1 (the charge cancel tick in the faithful game).</summary>
    static int HopTick(SimConfig c)
    {
        var s = Fresh(c, AssaultPlasma);
        for (int k = 1; k <= 20; k++)
        {
            Step(ref s, c, k == 1 ? InputButtons.Jump : N, 0f, 1f);
            if (s.EvadeTicks > 0) return k;
        }
        return -1;
    }

    [Fact]
    public void A_release_on_the_tick_a_hop_or_swing_starts_still_fires()
    {
        // Swing: a 3-tick charge, released on the tick a melee press starts the swing.
        foreach (var c in new[] { Flag, Faithful })
        {
            var s = Fresh(c, AssaultPlasma) with { ReadyTicks = c.ReadyHoldTicks };
            for (int k = 0; k < 3; k++) Step(ref s, c, F);
            var e = Step(ref s, c, M);
            Assert.Equal(1, s.MeleeStep);
            Assert.Equal(c == Flag, e.Fired);   // faithful: the swing cancels the charge first
            Assert.False(s.Charging);
        }
        // Hop: the charge released on the dash's start tick.
        int hop = HopTick(Flag);
        Assert.True(hop > 0);
        foreach (var c in new[] { Flag, Faithful })
        {
            var s = Fresh(c, AssaultPlasma) with { ReadyTicks = c.ReadyHoldTicks };
            s = s with { Charging = false };
            var shots = new List<int>();
            for (int k = -2; k <= hop; k++)
            {
                var b = (k < hop ? F : N) | (k == 1 ? InputButtons.Jump : N);
                if (Step(ref s, c, b, 0f, 1f).Fired) shots.Add(k);
            }
            Assert.Equal(c == Flag ? [hop] : [], shots);
        }
    }

    [Fact]
    public void A_trigger_still_held_when_the_swing_starts_fires_its_tap_below_the_first_stage()
    {
        // Lead ruling 2026-11-30 (R2): a charge below its first firing stage that the player's own swing or hop cuts fires its tap shot on that tick; at or above it, the charge is lost.
        foreach (var (held, fires) in new[] { (3, true), (18, true), (20, false) })
        {
            var s = Fresh(Flag, AssaultPlasma);
            for (int k = 0; k < held; k++) Step(ref s, Flag, F);
            var e = Step(ref s, Flag, F | M);
            Assert.Equal(1, s.MeleeStep);
            Assert.Equal(fires, e.Fired);
            if (fires) Assert.Equal(0, e.ShotStage);
            Assert.False(s.Charging);
            Assert.Empty(ShotTicks(ref s, Flag, _ => N, 5));   // no second shot on the later release

            var f = Fresh(Faithful, AssaultPlasma) with { ReadyTicks = Faithful.ReadyHoldTicks };
            for (int k = 0; k < held; k++) Step(ref f, Faithful, F);
            Assert.False(Step(ref f, Faithful, F | M).Fired);
            Assert.False(f.Charging);
        }
        // The hop (the Assault's dash) the same way: Fire held through the dash's start. Item 1's rule (--old-move-fire): under move fire the pistol's charge carries into the dash (MoveFireEvadeTests).
        int hop = HopTick(Item1);
        var h = Fresh(Item1, AssaultPlasma);
        var shots = new List<int>();
        for (int k = -2; k <= hop + 3; k++)
            if (Step(ref h, Item1, (k <= hop ? F : N) | (k == 1 ? InputButtons.Jump : N), 0f, 1f).Fired) shots.Add(k);
        Assert.Equal([hop], shots);
    }

    [Fact]
    public void Leaves_is_never_true_when_nothing_fires()
    {
        // Item 1's rules (--old-move-fire): move fire's roll shortening and instant Aim cut change speeds the speed test below would read as a pull.
        // Soundness of the first-shot predicate: whenever the flag ends a swing the faithful rules keep, or keeps a body from the sprint the faithful rules apply, the tick fired or started a charge.
        var rng = new Random(20261130);
        int classes = Item1.Classes.Count, checks = 0, acted = 0;
        InputButtons[] extra = [M, InputButtons.MeleeHeavy, InputButtons.Reload, InputButtons.Grenade, InputButtons.Jump, InputButtons.Switch, InputButtons.Aim];
        for (int i = 0; i < 20000; i++)
        {
            int cls = rng.Next(classes);
            var s = Fresh(Item1, cls);
            int prefix = rng.Next(0, 24);
            for (int k = 0; k < prefix; k++)
            {
                var b = N;
                if (rng.Next(4) == 0) b |= InputButtons.Sprint;
                if (rng.Next(6) == 0) b |= extra[rng.Next(extra.Length)];
                if (rng.Next(5) == 0) b |= F;
                s = Combat.StepPlayer(s, new PlayerInput(0, 0f, rng.Next(3) == 0 ? 0f : 1f, 0f, b), Item1, out _);
            }
            if (rng.Next(4) == 0) s = s with { Clip = rng.Next(0, 3) };
            if (rng.Next(5) == 0) s = s with { Cooldown = (float)rng.NextDouble() * 0.2f };
            if (rng.Next(8) == 0) s = s with { Overheated = true, Heat = 90f };
            // A fresh press on a weapon with nothing under way (an engaged trigger keeps a sprint pull by the latch rule, not by the predicate).
            if (s.Charging || s.PendingShot > 0 || s.BurstLeft > 0 || s.ReadyTicks > Item1.ReadyHoldTicks) continue;
            s = s with { FireHeld = false };
            var tickButtons = F | (rng.Next(2) == 0 ? InputButtons.Sprint : N) | (rng.Next(4) == 0 ? extra[rng.Next(extra.Length)] : N);
            var input = new PlayerInput(0, 0f, rng.Next(4) == 0 ? 0f : 1f, 0f, tickButtons);
            var a = Combat.StepPlayer(s, input, Item1, out var ea);
            var b2 = Combat.StepPlayer(s, input, Faithful, out _);
            checks++;
            bool swingEnded = a.MeleeStep == 0 && b2.MeleeStep > 0;
            bool sprintTaken = a.MeleeStep == b2.MeleeStep && Speed(a) + 1e-3f < Speed(b2);   // the same attack state in both (a faithful swing cancel moves the body too)
            if (!swingEnded && !sprintTaken) continue;
            acted++;
            Assert.True(ea.Fired || (a.Charging && !s.Charging) || (a.Overheated && !s.Overheated), $"iteration {i}, class {cls}: the flag ended a swing or a sprint with no shot; before {s}; after {a}");
        }
        output.WriteLine($"{checks} checks, {acted} with the flag ending a swing or a sprint");
        Assert.True(acted > 200);
    }

    [Fact]
    public void ReadyTicks_never_exceeds_the_hold_without_a_sprint_pull()
    {
        var rng = new Random(7);
        foreach (var c in new[] { Faithful, Flag, Restored })
            for (int run = 0; run < 400; run++)
            {
                var s = Fresh(c, rng.Next(c.Classes.Count));
                var buttons = N;
                for (int k = 0; k < 80; k++)
                {
                    if (rng.Next(6) == 0) buttons ^= F;
                    if (rng.Next(8) == 0) buttons ^= InputButtons.Sprint;
                    if (rng.Next(20) == 0) buttons ^= M;
                    var input = new PlayerInput(0, 0f, rng.Next(5) == 0 ? 0f : 1f, 0f, buttons);
                    s = Combat.StepPlayer(s, input, c, out _);
                    if (s.ReadyTicks <= c.ReadyHoldTicks) continue;
                    Assert.True(c == Flag, $"{c.Extras} old {c.OldFirstShot}: ReadyTicks {s.ReadyTicks}");
                    Assert.Equal(SmSim.FirstShot.LatchTicks(c), s.ReadyTicks);
                    Assert.True((buttons & InputButtons.Sprint) != 0 && input.MoveY > 0f && ((buttons & F) != 0 || s.Charging || s.PendingShot > 0 || s.BurstLeft > 0));
                }
            }
    }
}

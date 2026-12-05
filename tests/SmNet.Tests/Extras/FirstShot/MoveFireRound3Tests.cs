using System.Numerics;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// Batch 4 round 3 (owner 2026-12-05 answers to the review): the evade's trigger lock rides the real trigger (a reaction, a sprint, a switch or a swing in between does not clear it) and reads as the
/// weapon down; a held trigger ends a charge at 0.3 s and fires with Shift + W held as without; no shot during a ledge charge; the no-evade-shot rules under the shipped table too. Synthetic data only.
/// </summary>
public class MoveFireRound3Tests(ITestOutputHelper output)
{
    static readonly SimConfig Shipped = On with { Cancel = CancelLive.Of(CancelData.Shipped) };
    public static TheoryData<bool> Tables() => [false, true];
    static SimConfig Cfg(bool shipped) => shipped ? Shipped : On;

    /// <summary>A Tactical with the full-auto rifle that rolls with the trigger held from tick 1; returns the state on the first tick after the roll (the lock on) and that tick's index.</summary>
    static (PlayerState S, int Tick) RolledHolding(SimConfig c)
    {
        var s = Fresh(c, Tactical, WeaponSlot.Ranged);
        Step(ref s, c, J, 0f, 1f);
        int k = 1;
        for (; k < 80 && s.EvadeTicks > 0; k++) Assert.False(Step(ref s, c, F).Fired, $"a shot in the roll on tick {k}");
        Assert.Equal(0, s.EvadeTicks);
        Assert.True(MoveFire.TriggerLocked(s, c), "no lock after the roll");
        return (s, k);
    }

    static int ShotsWhile(ref PlayerState s, SimConfig c, int ticks, InputButtons b, float my = 0f)
    {
        int shots = 0;
        for (int k = 0; k < ticks; k++) if (Step(ref s, c, b, 0f, my).Fired) shots++;
        return shots;
    }

    static void ReleaseAndPressFires(ref PlayerState s, SimConfig c, string what)
    {
        Step(ref s, c, N);
        Step(ref s, c, N);
        Assert.False(MoveFire.TriggerLocked(s, c), $"{what}: the lock outlived the release");
        int shots = ShotsWhile(ref s, c, 30, F);
        Assert.True(shots > 0, $"{what}: the new press fired nothing");
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void The_lock_survives_a_hit_reaction_with_the_trigger_held(bool shipped)
    {
        var c = Cfg(shipped) with { Reactions = Reaction.Placeholders };
        var (s, _) = RolledHolding(c);
        s = s with { Reaction = ReactionKind.Stun, ReactionDirection = ReactionDirection.Front, ReactionTicks = 0 };
        int k = 0;
        for (; k < 120 && s.Reaction != ReactionKind.None; k++) Assert.False(Step(ref s, c, F).Fired, $"a shot in the reaction on tick {k}");
        Assert.Equal(ReactionKind.None, s.Reaction);
        Assert.True(MoveFire.TriggerLocked(s, c), "the reaction cleared the lock");
        Assert.Equal(0, ShotsWhile(ref s, c, 30, F));
        ReleaseAndPressFires(ref s, c, "reaction");
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void The_lock_survives_a_sprint_with_the_trigger_held(bool shipped)
    {
        var c = Cfg(shipped);
        var (s, _) = RolledHolding(c);
        Assert.Equal(0, ShotsWhile(ref s, c, 30, F | S, 1f));   // Shift + W with the trigger held: the sprint, no shot
        Assert.True(MoveFire.TriggerLocked(s, c));
        Assert.Equal(0, ShotsWhile(ref s, c, 20, F));            // Shift let go, the trigger still held: still nothing
        ReleaseAndPressFires(ref s, c, "sprint");
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void The_lock_survives_a_weapon_switch_with_the_trigger_held(bool shipped)
    {
        var c = Cfg(shipped);
        var (s, _) = RolledHolding(c);
        var slot = s.Slot;
        Step(ref s, c, F | InputButtons.Switch);
        int k = 0;
        for (; k < 90 && (s.SwitchLeft > 0f || s.Slot == slot); k++) Assert.False(Step(ref s, c, F).Fired, $"a shot in the switch on tick {k}");
        Assert.NotEqual(slot, s.Slot);
        Assert.True(MoveFire.TriggerLocked(s, c), "the switch cleared the lock");
        Assert.Equal(0, ShotsWhile(ref s, c, 30, F));
        ReleaseAndPressFires(ref s, c, "switch");
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void The_lock_survives_a_swing_started_with_the_trigger_held(bool shipped)
    {
        var c = Cfg(shipped);
        var (s, _) = RolledHolding(c);
        Step(ref s, c, F | M);
        Assert.True(s.MeleeStep > 0, "no swing");
        int k = 0;
        for (; k < 120 && s.MeleeStep > 0; k++) Step(ref s, c, F);
        Assert.Equal(0, s.MeleeStep);
        Assert.True(MoveFire.TriggerLocked(s, c), "the swing cleared the lock");
        Assert.Equal(0, ShotsWhile(ref s, c, 30, F));
        ReleaseAndPressFires(ref s, c, "swing");
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void The_lock_reads_as_the_weapon_down_and_the_prediction_agrees(bool shipped)
    {
        var c = Cfg(shipped);
        var (s, _) = RolledHolding(c);
        Assert.Equal(MoveFire.TriggerLockValue, s.ReadyTicks);
        Assert.False(MoveFire.ReadyUp(s));                         // the slim record's "weapon up" bit and the client's ready poses read it as down
        Assert.Equal(0, MoveFire.ReadyCount(s, c));
        Assert.True(MoveFire.ReadyUp(s with { ReadyTicks = c.ReadyHoldTicks }));
        // Prediction parity through a roll, a reaction-free sprint and a switch with the trigger held, then a new press.
        var a = Fresh(c, Tactical, WeaponSlot.Ranged); var b = a;
        int shotsBeforeRelease = 0, shots = 0;
        for (int k = 0; k < 140; k++)
        {
            var buttons = (k == 0 ? J : N) | (k is >= 1 and < 100 ? F : N) | (k is >= 40 and < 60 ? S : N) | (k == 70 ? InputButtons.Switch : N) | (k >= 103 && k % 3 == 0 ? F : N);
            var input = new PlayerInput((uint)k, 0f, k == 0 || k is >= 40 and < 60 ? 1f : 0f, 0f, buttons);
            a = Combat.StepPlayer(a, input, c, out var ea);
            b = Combat.StepSelf(b, input, c, out bool fb, out _);
            Assert.Equal(a, b);
            Assert.Equal(ea.Fired, fb);
            if (ea.Fired) { shots++; if (k < 100) shotsBeforeRelease++; }
        }
        Assert.Equal(0, shotsBeforeRelease);
        Assert.True(shots > 0);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void The_no_evade_shot_rules_hold_under_either_table(bool shipped)
    {
        var c = Cfg(shipped);
        foreach (var m in new[] { Move.Roll, Move.HeavyHop, Move.SideHop })
        {
            var plain = RunMove(c, m, _ => N);
            var during = EvadeTicksOf(plain);
            var tapped = RunMove(c, m, k => k == during[during.Count / 2] ? F : N);
            Assert.DoesNotContain(tapped, r => r.E.Fired);
            Assert.Equal(during, EvadeTicksOf(tapped));
        }
        var hop = RunMove(c, Move.Dash, _ => N);
        var hopDuring = EvadeTicksOf(hop);
        var hopFire = RunMove(c, Move.Dash, k => k == hopDuring[5] ? F : N);
        Assert.True(hopFire[hopDuring[5]].E.Fired, "the jump-pack hop's pistol");
        Assert.Equal(hopDuring, EvadeTicksOf(hopFire));
    }

    [Fact]
    public void The_restore_switch_changes_the_config_hash()
    {
        Assert.NotEqual(On.Hash(), On1201.Hash());
        Assert.NotEqual(Shipped.Hash(), (Shipped with { OldMoveFireEvades = true }).Hash());
        Assert.Equal(Faithful.Hash(), (Faithful with { OldMoveFireEvades = true }).Hash());   // no move fire: the switch is not hashed
    }

    // ---- a held trigger and a charge with Shift + W held (owner card "Shoot at 0.3 s") ----

    [Fact]
    public void A_trigger_held_from_the_charge_start_with_shift_and_w_held_ends_it_at_0_3_s_and_fires()
    {
        var c = Shipped;
        var s = Sprinted(c, Tactical, WeaponSlot.Ranged);
        var e0 = Step(ref s, c, S | InputButtons.MeleeHeavy | F, 0f, 1f);
        Assert.Equal(RushPhase.Rush, s.Rush);
        Assert.False(e0.Fired);
        int endTick = -1, firstShot = -1;
        for (int k = 1; k < 30; k++)
        {
            bool wasRush = s.Rush == RushPhase.Rush; int ticks = s.RushTicks;
            var e = Step(ref s, c, S | F, 0f, 1f);
            if (wasRush && s.Rush != RushPhase.Rush && endTick < 0) endTick = ticks;
            if (e.Fired && firstShot < 0) firstShot = k;
            if (wasRush && s.Rush == RushPhase.Rush) Assert.False(e.Fired, $"a shot in the charge on tick {k}");
        }
        output.WriteLine($"Shift + W held: the charge ended after {endTick} ticks, first shot on tick {firstShot}");
        Assert.Equal(9, endTick);                       // 0.3 s
        Assert.Equal(9, firstShot);                     // the shot on that tick, not a sprint
        Assert.True(SmSim.FirstShot.Latched(s, c), "the sprint took over after the charge");
    }

    [Fact]
    public void A_fresh_fire_press_at_or_after_0_3_s_with_shift_and_w_held_ends_the_charge_and_fires()
    {
        var c = Shipped;
        int tried = 0;
        for (int idle = 9; idle < 20; idle++)
        {
            var s = Sprinted(c, Tactical, WeaponSlot.Ranged);
            Step(ref s, c, S | InputButtons.MeleeHeavy, 0f, 1f);
            for (int i = 1; i < idle; i++) Step(ref s, c, S, 0f, 1f);
            if (s.Rush != RushPhase.Rush) break;
            float t = s.RushTicks * Dt;
            var e = Step(ref s, c, S | F, 0f, 1f);
            output.WriteLine($"press at {t:F3} s with Shift + W: rush {s.Rush}, fired {e.Fired}");
            Assert.True(t >= 0.3f - 1e-3f);
            Assert.True(e.Fired, $"t {t:F3}: no shot");
            Assert.NotEqual(RushPhase.Rush, s.Rush);
            tried++;
        }
        Assert.True(tried >= 3, $"only {tried} presses inside the charge");
    }

    // ---- the ledge charge (owner: "No shooting during a ledge charge") ----

    static CollisionWorld Ledge(float edge, float height) => new MoveFireReviewTests.Level().Box(new(-100, -100, -1), new(100, 200, 0)).Box(new(-100, -100, 0), new(100, edge, height)).World();

    static List<(PlayerState S, SelfEvents E)> RunIn(CollisionWorld world, SimConfig c, PlayerState s, int ticks, Func<int, (InputButtons B, float My)> script)
    {
        var list = new List<(PlayerState, SelfEvents)>();
        for (int k = 0; k < ticks; k++)
        {
            var (b, my) = script(k);
            s = Combat.StepPlayer(s, new PlayerInput((uint)k, 0f, my, 0f, b), c, out var e, world);
            list.Add((s, e));
        }
        return list;
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void A_charge_held_off_a_ledge_takes_no_shot_and_its_path_is_unchanged(bool shipped)
    {
        var c = Cfg(shipped);
        var world = Ledge(0f, 3f);
        var start = Combat.Respawned(new PlayerState(1, new Vector3(0f, -12f, 3f), Vector3.Zero, 0f, true) { Class = Tactical, Equipment = 0 }, c) with { Slot = WeaponSlot.Ranged, Grounded = true };
        (InputButtons, float) Lead(int k) => k < 25 ? (S, 1f) : k == 25 ? (S | InputButtons.MeleeHeavy, 1f) : (N, 0f);
        var plain = RunIn(world, c, start, 80, Lead);
        var air = plain.Select((r, k) => (r, k)).Where(p => p.r.S.Rush == RushPhase.Rush && !p.r.S.Grounded).Select(p => p.k).ToList();
        Assert.True(air.Count >= 5, $"the charge was held in the air for {air.Count} ticks");
        var fire = RunIn(world, c, start, 80, k => { var (b, my) = Lead(k); return (b | (k > air[0] && k % 3 == 0 ? F : N), my); });   // from the first tick that starts in the air (on the ground the table's 5.6 applies: 0.3 s-end)
        foreach (int k in air.Skip(1))
        {
            Assert.False(fire[k].E.Fired, $"a shot in the ledge charge on tick {k}");
            Assert.Equal(plain[k].S.Rush, fire[k].S.Rush);
            Assert.True(Vector3.Distance(plain[k].S.Position, fire[k].S.Position) < 1e-5f, $"tick {k}: the path changed");
        }
        // The 12-01 rules (Warfront, --old-move-fire-evades) still fire there.
        var old = c with { OldMoveFireEvades = true };
        var oldFire = RunIn(world, old, start, 80, k => { var (b, my) = Lead(k); return (b | (k > air[0] && k % 3 == 0 ? F : N), my); });
        Assert.Contains(air, k => oldFire[k].E.Fired);
    }

    // ---- the charge's 1 s spacing after a table-ended charge (owner 2026-12-05, "Keep the 1 s gap") ----

    [Fact]
    public void A_charge_ended_by_fire_at_0_3_s_keeps_the_1_s_gap_and_F_falls_through_to_the_stun_strike()
    {
        var c = Shipped;
        var s = Sprinted(c, Tactical, WeaponSlot.Ranged);
        Step(ref s, c, S | InputButtons.MeleeHeavy, 0f, 1f);
        Assert.Equal(RushPhase.Rush, s.Rush);
        int k = 1;
        for (; k < 9; k++) Step(ref s, c, S, 0f, 1f);
        Assert.True(Step(ref s, c, S | F, 0f, 1f).Fired);              // 0.3 s: the table ends the charge and fires
        Assert.NotEqual(RushPhase.Rush, s.Rush);
        k++;
        Assert.True(s.RushLock > 0, "the spacing was reset");
        Step(ref s, c, S, 0f, 1f); k++;                                  // let Fire go
        var held = s;
        Step(ref held, c, S | InputButtons.MeleeHeavy, 0f, 1f);
        Assert.NotEqual(RushPhase.Rush, held.Rush);                      // Shift + W + F inside the spacing: no charge (the press waits in the input buffer, combat-pass item 8)
        Assert.Equal(0, held.MeleeStep);
        Step(ref s, c, InputButtons.MeleeHeavy, 0f, 1f); k++;            // W + F without Shift inside the spacing: the stun strike (spec "Charge spacing and a mashed F")
        output.WriteLine($"W + F on tick {k - 1}: rush {s.Rush}, melee step {s.MeleeStep} heavy {s.MeleeHeavy}, spacing left {s.RushLock}");
        Assert.NotEqual(RushPhase.Rush, s.Rush);                         // no new charge inside 1 s of the first start
        Assert.True(s.MeleeStep > 0 && s.MeleeHeavy, "the press did not fall through to the stun strike");
        // The stun strike is a melee attack, which lifts the spacing (spec "The 1 s spacing (reading)"); without it, Shift + W + F charges only from 1 s after the first start.
        var spaced = held;
        int nextSpaced = -1;
        for (int j = 0; j < 60 && nextSpaced < 0; j++) { Step(ref spaced, c, S | (j % 2 == 0 ? InputButtons.MeleeHeavy : N), 0f, 1f); if (spaced.Rush == RushPhase.Rush) nextSpaced = k + j; }
        output.WriteLine($"Shift + W + F mashed with no melee in between: the next charge on tick {nextSpaced}");
        Assert.True(nextSpaced >= 30, $"a charge on tick {nextSpaced}, inside 1 s of the first start");
    }

    [Fact]
    public void A_charge_then_a_light_swing_then_a_charge_still_chains()
    {
        var c = Shipped;
        var s = Sprinted(c, Tactical, WeaponSlot.Ranged);
        Step(ref s, c, S | InputButtons.MeleeHeavy, 0f, 1f);
        Assert.Equal(RushPhase.Rush, s.Rush);
        for (int k = 1; k < 10; k++) Step(ref s, c, S, 0f, 1f);
        Step(ref s, c, M);                                               // 0.33 s: the table's 5.1 (0.3 s-end) ends the charge into a swing
        Assert.NotEqual(RushPhase.Rush, s.Rush);
        Assert.True(s.MeleeStep > 0, "no swing");
        Assert.Equal(0, s.RushLock);                                     // a melee attack starting lifts the spacing
        int charged = -1;
        for (int k = 0; k < 40 && charged < 0; k++) { Step(ref s, c, S | (k % 2 == 0 ? InputButtons.MeleeHeavy : N), 0f, 1f); if (s.Rush == RushPhase.Rush) charged = k; }
        output.WriteLine($"charge after the swing on tick {charged}");
        Assert.True(charged >= 0, "the charge did not chain after the swing");
    }

    // ---- the aim cells 3.7, 7.7, 9.7, 38.7: window 0.3 s-end (owner card "Aim ends after 0.3 s") ----

    [Theory]
    [MemberData(nameof(Tables))]
    public void Aim_in_an_aerial_tackle_does_nothing_before_0_3_s_and_ends_it_after(bool faithful)
    {
        var c = (faithful ? Faithful : On) with { Cancel = CancelLive.Of(CancelData.Shipped) };
        int refused = 0, ended = 0;
        for (int idle = 0; idle < 20; idle++)
        {
            var s = Fresh(c, AssaultBolt, WeaponSlot.Pistol);
            Step(ref s, c, J, 0f, 1f);
            Step(ref s, c, N, 0f, 1f);
            while (s.EvadeTicks < 11) Step(ref s, c, N);
            Step(ref s, c, M, 0f, 1f);
            Assert.Equal(RushPhase.DashAttack, s.Rush);
            Step(ref s, c, N);
            for (int i = 0; i < idle; i++) Step(ref s, c, N);
            if (s.Rush != RushPhase.DashAttack) break;
            float t = s.RushTicks * Dt;
            Step(ref s, c, A);
            if (t < 0.3f - 1e-3f) { refused++; Assert.Equal(RushPhase.DashAttack, s.Rush); }
            else { ended++; Assert.NotEqual(RushPhase.DashAttack, s.Rush); }
            output.WriteLine($"tackle ({(faithful ? "faithful" : "extended")}): aim at {t:F3} s -> rush {s.Rush}");
        }
        Assert.True(refused >= 5 && ended >= 3, $"refused {refused}, ended {ended}");
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void Aim_in_a_heavy_strike_does_nothing_before_0_3_s_and_ends_it_after(bool faithful)
    {
        var c = (faithful ? Faithful : On) with { Cancel = CancelLive.Of(CancelData.Shipped) };
        int refused = 0, ended = 0;
        for (int idle = 0; idle < 30; idle++)
        {
            var s = Fresh(c, Tactical, WeaponSlot.Ranged);
            Step(ref s, c, InputButtons.MeleeHeavy);
            Assert.True(s.MeleeStep > 0 && s.MeleeHeavy, "no heavy strike");
            for (int i = 0; i < idle; i++) Step(ref s, c, N);
            if (s.MeleeStep == 0) break;
            float t = s.MeleeTime;
            Step(ref s, c, A);
            if (t < 0.3f - 1e-3f) { refused++; Assert.True(s.MeleeStep > 0, $"t {t:F3}: the strike ended"); }
            else { ended++; Assert.Equal(0, s.MeleeStep); }
        }
        Assert.True(refused >= 5 && ended >= 3, $"refused {refused}, ended {ended}");
    }
}

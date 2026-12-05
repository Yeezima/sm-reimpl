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
    /// <summary>The faithful profile (true) or extended (false) under the shipped table.</summary>
    public static TheoryData<bool> Profiles() => [false, true];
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
        // The swing's length with nothing held, for comparison (round 4, ruling S6: a locked trigger never ends it through the table's Fire column, 1.6 window 0.3 s-end).
        var free = s with { ReadyTicks = 0, FireHeld = false };
        Step(ref free, c, M);
        int freeLength = 1;
        for (; freeLength < 120 && free.MeleeStep > 0; freeLength++) Step(ref free, c, N);
        Step(ref s, c, F | M);
        Assert.True(s.MeleeStep > 0, "no swing");
        int k = 1;
        for (; k < 120 && s.MeleeStep > 0; k++) Assert.False(Step(ref s, c, F).Fired, $"a shot in the swing on tick {k}");
        Assert.Equal(0, s.MeleeStep);
        output.WriteLine($"swing length: {k} ticks with the locked trigger held, {freeLength} with nothing held");
        Assert.Equal(freeLength, k);                                       // the locked trigger cut nothing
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
    [MemberData(nameof(Profiles))]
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
    [MemberData(nameof(Profiles))]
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

    // ---- round 4: the snapshot's "weapon up" check, the locked and held triggers in the table's Fire column, the ledge and stab aim cells ----

    [Fact]
    public void A_locked_own_record_survives_the_wire()
    {
        var (s, _) = RolledHolding(Shipped);
        Assert.Equal(MoveFire.TriggerLockValue, s.ReadyTicks);
        var bytes = Protocol.Write(new Snapshot(1, 1, 1, [s], Self: s.PlayerId));
        var snap = Assert.IsType<Snapshot>(Protocol.Read(bytes));       // review B1: the decoder's "weapon up" check refused every snapshot with the lock on
        var back = Assert.Single(snap.Players);
        Assert.Equal(s.ReadyTicks, back.ReadyTicks);
        Assert.True(MoveFire.TriggerLocked(back, Shipped));
        // As another player's (slim) record: the weapon down.
        var other = Protocol.Write(new Snapshot(1, 1, 1, [s], Self: s.PlayerId + 1));
        var slim = Assert.Single(Assert.IsType<Snapshot>(Protocol.Read(other)).Players);
        Assert.Equal(0, slim.ReadyTicks);
    }

    [Fact]
    public void Over_the_network_a_roll_with_the_trigger_held_refuses_no_snapshot()
    {
        var tactical = Shipped.Classes[Tactical];
        var config = Shipped with { Classes = [tactical with { Side = Team.SpaceMarines }, tactical with { Side = Team.Chaos }] };
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(30), TimeSpan.Zero, 0), seed: 7, 0, config);
        var client = h.AddClient(config, nonce: 93);
        h.Run(TimeSpan.FromSeconds(1.5));
        Assert.True(client.PlayerId > 0);
        uint start = 0;
        PlayerInput Input(int who, uint tick)
        {
            if (start == 0) start = tick + 5;
            long k = (long)tick - start;
            var b = k == 0 ? InputButtons.Jump : InputButtons.None;
            if (k >= 1 && k < 90) b |= InputButtons.Fire;                    // held through the roll and 2 s past it
            return new(tick, 0f, k == 0 ? 1f : 0f, 0f, b);
        }
        int refusedBefore = client.RefusedSnapshots, lockedTicks = 0, snapshotsWhileLocked = 0;
        uint lastSnapshot = client.LatestSnapshotTick;
        for (int i = 0; i < 4000; i++)
        {
            h.Step(Input);
            if (h.Server.World.Players.TryGetValue(client.PlayerId, out var p) && MoveFire.TriggerLocked(p, config))
            {
                lockedTicks++;
                if (client.LatestSnapshotTick != lastSnapshot) snapshotsWhileLocked++;
            }
            lastSnapshot = client.LatestSnapshotTick;
        }
        output.WriteLine($"locked on the server for {lockedTicks} ms; {snapshotsWhileLocked} snapshots taken meanwhile; refused {client.RefusedSnapshots - refusedBefore}");
        Assert.True(lockedTicks > 500, "the lock never held on the server");
        Assert.Equal(refusedBefore, client.RefusedSnapshots);
        Assert.True(snapshotsWhileLocked > 10, "the client took no snapshot while the lock held");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_locked_trigger_never_cuts_a_charge_through_the_table(bool placeholderReactions)
    {
        // A roll with the trigger held, then (still held) a charge: the charge runs its full length (the table's 5.6 would end it at 0.3 s for a trigger that is not locked).
        var c = placeholderReactions ? Shipped with { Reactions = Reaction.Placeholders } : Shipped;
        var (s, _) = RolledHolding(c);
        for (int i = 0; i < 30; i++) Step(ref s, c, F | S, 0f, 1f);
        var free = s with { ReadyTicks = 0, FireHeld = false };
        Step(ref free, c, S | InputButtons.MeleeHeavy, 0f, 1f);
        int freeLength = 1;
        for (; freeLength < 120 && free.Rush == RushPhase.Rush; freeLength++) Step(ref free, c, S, 0f, 1f);
        Step(ref s, c, F | S | InputButtons.MeleeHeavy, 0f, 1f);
        Assert.Equal(RushPhase.Rush, s.Rush);
        int k = 1;
        for (; k < 120 && s.Rush == RushPhase.Rush; k++) Assert.False(Step(ref s, c, F | S, 0f, 1f).Fired, $"a shot in the charge on tick {k}");
        output.WriteLine($"charge length: {k} ticks with the locked trigger held, {freeLength} without");
        Assert.Equal(freeLength, k);
        Assert.True(freeLength > 9, "the charge is no longer than 0.3 s");
        Assert.True(MoveFire.TriggerLocked(s, c));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_semi_automatic_trigger_held_from_before_a_charge_fires_once_at_0_3_s(bool faithful)
    {
        // Under move fire (extended) the shot leaves on the end tick with Shift + W still held. Without move fire (faithful) Shift + W held keeps the weapon down as a sprint, and a fresh
        // press that ends the charge shoots after the weapon's raise: there the held trigger must do exactly what that fresh press does, once.
        var c = (faithful ? Faithful : On) with { Cancel = CancelLive.Of(CancelData.Shipped) };
        var after = faithful ? F : S | F;
        (int End, List<int> Shots) Run(bool heldFromStart)
        {
            var s = Sprinted(c, Tactical, WeaponSlot.Pistol);                // the bolt pistol: semi-automatic
            Step(ref s, c, S | InputButtons.MeleeHeavy | (heldFromStart ? F : InputButtons.None), 0f, 1f);
            Assert.Equal(RushPhase.Rush, s.Rush);
            var shots = new List<int>(); int end = -1;
            for (int k = 1; k < 30; k++)
            {
                bool was = s.Rush == RushPhase.Rush; int ticks = s.RushTicks;
                var b = heldFromStart || k >= 9 ? after : (faithful ? InputButtons.None : S);
                if (Step(ref s, c, b, 0f, 1f).Fired) shots.Add(k);
                if (was && s.Rush != RushPhase.Rush && end < 0) end = ticks;
            }
            return (end, shots);
        }
        var held = Run(true); var fresh = Run(false);
        output.WriteLine($"{(faithful ? "faithful" : "extended")}: held from before: ended after {held.End} ticks, shots on {string.Join(",", held.Shots)}; fresh press at 0.3 s: ended after {fresh.End}, shots on {string.Join(",", fresh.Shots)}");
        Assert.Equal(9, held.End);
        Assert.Equal(fresh.End, held.End);
        Assert.Equal(fresh.Shots, held.Shots);                              // the 0.3 s end counts as the press
        Assert.Single(held.Shots);                                           // one shot, none after while still held
        if (!faithful) Assert.Equal([9], held.Shots);                        // move fire: on the end tick
    }

    [Fact]
    public void A_charge_weapon_held_from_before_a_charge_starts_charging_at_0_3_s()
    {
        var c = Shipped;
        var s = Sprinted(c, TacticalPlasma, WeaponSlot.Pistol);              // the plasma pistol: a charge weapon
        Step(ref s, c, S | InputButtons.MeleeHeavy | F, 0f, 1f);
        Assert.Equal(RushPhase.Rush, s.Rush);
        for (int k = 1; k < 9; k++) { Step(ref s, c, S | F, 0f, 1f); Assert.False(s.Charging, $"charging in the charge on tick {k}"); }
        Step(ref s, c, S | F, 0f, 1f);
        Assert.NotEqual(RushPhase.Rush, s.Rush);
        Assert.True(s.Charging, "the 0.3 s end did not start the weapon's charge");
    }

    [Fact]
    public void A_held_trigger_whose_weapon_cannot_fire_cuts_no_charge()
    {
        var c = Shipped;
        var s = Sprinted(c, Tactical, WeaponSlot.Ranged) with { Clip = 0 };   // empty
        var free = s;
        Step(ref free, c, S | InputButtons.MeleeHeavy, 0f, 1f);
        int freeLength = 1;
        for (; freeLength < 120 && free.Rush == RushPhase.Rush; freeLength++) Step(ref free, c, S, 0f, 1f);
        Step(ref s, c, S | InputButtons.MeleeHeavy | F, 0f, 1f);
        int k = 1;
        for (; k < 120 && s.Rush == RushPhase.Rush; k++) Step(ref s, c, S | F, 0f, 1f);
        Assert.Equal(freeLength, k);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Aim_and_switch_in_a_ledge_charge_count_the_charge_s_ground_ticks(bool faithful)
    {
        // Cells 7.7 (aim) and 7.9 (switch), window 0.3 s-end. The charge's clock (RushTicks) waits while it is held in the air (Rush.Begin, Held), so "0.3 s" counts the charge's ticks
        // before it left the ledge (documented, spec "Cancel table"): a charge that left before 0.3 s is not ended in the air, one that left after is.
        var c = (faithful ? Faithful : On) with { Cancel = CancelLive.Of(CancelData.Shipped) };
        int early = 0, late = 0;
        foreach (float from in new[] { -3f, -4f, -5f, -6f, -8f, -10f, -12f, -14f, -18f })
        foreach (var press in new[] { A, InputButtons.Switch })
        {
            var world = Ledge(0f, 6f);
            var start = Combat.Respawned(new PlayerState(1, new Vector3(0f, from, 6f), Vector3.Zero, 0f, true) { Class = Tactical, Equipment = 0 }, c) with { Slot = WeaponSlot.Ranged, Grounded = true };
            (InputButtons, float) Lead(int k) => k < 20 ? (S, 1f) : k == 20 ? (S | InputButtons.MeleeHeavy, 1f) : (N, 0f);
            var plain = RunIn(world, c, start, 70, Lead);
            int air = plain.FindIndex(r => r.S.Rush == RushPhase.Rush && !r.S.Grounded);
            if (air < 0 || air + 2 >= plain.Count || plain[air + 1].S.Rush != RushPhase.Rush || plain[air + 1].S.Grounded) continue;
            int frozen = plain[air].S.RushTicks;
            var run = RunIn(world, c, start, 70, k => { var (b, my) = Lead(k); return (b | (k == air + 1 ? press : N), my); });
            bool ended = run[air + 1].S.Rush != RushPhase.Rush;
            output.WriteLine($"{press} from {from} m: left the ledge after {frozen} ticks; ended in the air {ended}");
            if (frozen < 9) { early++; Assert.False(ended, $"{press}: ended in the air with {frozen} ground ticks"); }
            else { late++; Assert.True(ended, $"{press}: not ended in the air with {frozen} ground ticks"); }
        }
        Assert.True(early > 0 && late > 0, $"early {early}, late {late}");
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Aim_in_the_power_sword_stab_does_nothing_before_0_3_s_and_ends_it_after(bool faithful)
    {
        var c = StabKeyTests.Config() with { Cancel = CancelLive.Of(CancelData.Shipped), Extras = faithful ? ContentExtras.None : ContentExtras.FirstShot };
        int refused = 0, ended = 0;
        for (int idle = 0; idle < 30; idle++)
        {
            var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0 }, c);
            s = Combat.StepPlayer(s, new PlayerInput(0, 0f, 0f, 0f, InputButtons.Stab), c, out _);
            Assert.Equal(3, s.MeleeStep);
            for (int i = 0; i < idle; i++) s = Combat.StepPlayer(s, new PlayerInput(0, 0f, 0f, 0f, N), c, out _);
            if (s.MeleeStep != 3) break;
            float t = s.MeleeTime;
            s = Combat.StepPlayer(s, new PlayerInput(0, 0f, 0f, 0f, A), c, out _);
            if (t < 0.3f - 1e-3f) { refused++; Assert.Equal(3, s.MeleeStep); }
            else { ended++; Assert.Equal(0, s.MeleeStep); }
        }
        Assert.True(refused >= 5 && ended >= 3, $"refused {refused}, ended {ended}");
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_shot_cooldown_past_0_3_s_cuts_no_charge_until_the_shot_can_leave(bool heldFromStart)
    {
        // Round 6 (S7): the Fire column cuts only on a tick the shot (or charge start) can leave, by the simulation's own cooldown test.
        var c = Shipped;
        var s = Sprinted(c, Tactical, WeaponSlot.Pistol);                    // the bolt pistol: semi-automatic
        Step(ref s, c, S | InputButtons.MeleeHeavy | (heldFromStart ? F : N), 0f, 1f);
        Assert.Equal(RushPhase.Rush, s.Rush);
        s = s with { Cooldown = 0.6f };                                      // 18 ticks of cooldown left, past the 0.3 s window's start
        var shots = new List<int>(); int end = -1;
        for (int k = 1; k < 40 && end < 0; k++)
        {
            bool was = s.Rush == RushPhase.Rush;
            if (Step(ref s, c, S | F, 0f, 1f).Fired) shots.Add(k);
            if (was && s.Rush != RushPhase.Rush) end = k;
        }
        output.WriteLine($"held from start {heldFromStart}: the charge ended on tick {end}; shots on {string.Join(",", shots)}");
        Assert.True(end > 9, "the charge was cut while the cooldown ran");
        Assert.Equal([end], shots);                                          // the cut comes with the shot, on the first tick the cooldown allows
    }

    [Fact]
    public void Faithful_with_shift_and_w_held_fire_cuts_no_charge_the_sprint_would_block()
    {
        // Round 6: without the first shot, Shift + W held after the end is the sprint, which fires nothing; the Fire column then does not cut (held or fresh presses alike).
        var c = Faithful with { Cancel = CancelLive.Of(CancelData.Shipped) };
        int Length(Func<int, InputButtons> fire, out int shots)
        {
            var s = Sprinted(c, Tactical, WeaponSlot.Pistol);
            Step(ref s, c, S | InputButtons.MeleeHeavy | fire(0), 0f, 1f);
            shots = 0; int k = 1;
            for (; k < 120 && s.Rush == RushPhase.Rush; k++) if (Step(ref s, c, S | fire(k), 0f, 1f).Fired) shots++;
            return k;
        }
        int free = Length(_ => N, out _);
        int held = Length(_ => F, out int heldShots);
        int presses = Length(k => k % 3 == 0 ? F : N, out int pressShots);
        output.WriteLine($"faithful, Shift + W held: charge {free} ticks free, {held} with the trigger held, {presses} with presses");
        Assert.True(free > 9);
        Assert.Equal(free, held);
        Assert.Equal(free, presses);
        Assert.Equal(0, heldShots + pressShots);
    }
}

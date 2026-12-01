using System.Numerics;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// Move fire (item 1b, owner 2026-12-01, round 2: "ALL weapons hip-fire DURING them, with no cut"): every class and weapon fires during the charge (the bull rush, its collision stop) and the aerial
/// tackle (the dash attack's phases); their motion, timing and phases are unchanged; the charge's start keeps a weapon charge; Aim ends the charge on the ground (into aim mode) and never the tackle;
/// a dry press does nothing harmful. Item 1 (<c>--old-move-fire</c>) keeps BR-02 (nothing fires in the charge).
/// </summary>
public class MoveFireChargeTests(ITestOutputHelper output)
{
    /// <summary>The charge classes and the slot in hand (every weapon of the kit's charge classes).</summary>
    public static TheoryData<int, WeaponSlot> Chargers()
    {
        var d = new TheoryData<int, WeaponSlot>();
        foreach (int cls in new[] { Tactical, TacticalPlasma, TacticalBurst, Devastator, TrueGritTactical })
        {
            d.Add(cls, WeaponSlot.Ranged);
            d.Add(cls, WeaponSlot.Pistol);
        }
        d.Add(Ork, WeaponSlot.Pistol);
        return d;
    }

    /// <summary>A charge started on tick 0 from a sprint (Shift + W + F), then <paramref name="input"/> each tick; every tick's state and events.</summary>
    static List<(PlayerState S, SelfEvents E)> Charge(SimConfig c, int cls, WeaponSlot slot, Func<int, InputButtons> input, int ticks = 50, Func<PlayerState, PlayerState>? setup = null)
    {
        var s = Sprinted(c, cls, slot);
        if (setup is not null) s = setup(s);
        var list = new List<(PlayerState, SelfEvents)>();
        for (int k = 0; k < ticks; k++)
        {
            var b = k == 0 ? S | InputButtons.MeleeHeavy : N;
            var e = Step(ref s, c, b | input(k), 0f, k == 0 ? 1f : 0f, (uint)(100 + k));
            list.Add((s, e));
        }
        return list;
    }

    static List<int> Charging(List<(PlayerState S, SelfEvents E)> run) => [.. run.Select((r, k) => (r, k)).Where(p => p.r.S.Rush != RushPhase.None).Select(p => p.k)];

    [Theory]
    [MemberData(nameof(Chargers))]
    public void Every_weapon_fires_on_its_tick_during_the_charge_and_the_path_is_unchanged(int cls, WeaponSlot slot)
    {
        var plain = Charge(On, cls, slot, _ => N);
        var during = Charging(plain);
        Assert.True(during.Count >= 10, $"class {cls}: the charge lasts {during.Count} ticks");
        Assert.Equal(RushPhase.Rush, plain[0].S.Rush);
        foreach (int t in during.Skip(1).Where(t => plain[t - 1].S.Rush != RushPhase.None))
        {
            var run = Charge(On, cls, slot, k => k == t ? F : N);
            var shots = run.Select((r, k) => (r, k)).Where(p => p.r.E.Fired).Select(p => p.k).ToList();
            // The plasma pistol's press starts its charge (no shot); its release on the next tick fires the tap.
            var weapon = Loadouts.InHand(On, plain[0].S)!;
            bool charge = weapon.Charge is { Stages.Count: > 0, FiresOnPress: false };
            Assert.Equal(charge ? t + 1 : t, shots[0]);
            Assert.Equal(weapon.Bursts ? weapon.BurstLength : 1, shots.Count);   // a burst's later rounds follow as standing
            for (int k = 0; k < plain.Count; k++)
            {
                Assert.Equal(plain[k].S.Rush, run[k].S.Rush);
                Assert.Equal(plain[k].S.RushTicks, run[k].S.RushTicks);
                Assert.True(Vector3.Distance(plain[k].S.Position, run[k].S.Position) < 1e-5f, $"class {cls} {slot}, tap {t}, tick {k}");
            }
            // Item 1 (--old-move-fire): BR-02, nothing fires in the charge.
            var old = Charge(Item1, cls, slot, k => k == t ? F : N);
            Assert.DoesNotContain(old.Take(during[^1] + 1), r => r.E.Fired);
        }
        output.WriteLine($"class {cls} {slot}: {during.Count - 1} taps in a {during.Count}-tick charge");
    }

    [Theory]
    [InlineData(Tactical, WeaponSlot.Ranged)]
    [InlineData(TacticalBurst, WeaponSlot.Ranged)]
    [InlineData(Devastator, WeaponSlot.Ranged)]
    public void A_full_auto_or_burst_trigger_held_through_the_charge_keeps_firing(int cls, WeaponSlot slot)
    {
        var plain = Charge(On, cls, slot, _ => N);
        var held = Charge(On, cls, slot, k => k >= 1 ? F : N);
        int ticks = Charging(plain).Count;
        Assert.True(held.Take(ticks).Count(r => r.E.Fired) >= 3);
        for (int k = 0; k < plain.Count; k++) Assert.True(Vector3.Distance(plain[k].S.Position, held[k].S.Position) < 1e-5f);
    }

    [Fact]
    public void The_charge_start_keeps_a_weapon_charge_and_its_release_fires_in_the_rush()
    {
        // The plasma pistol held from before the charge's start: still charging in the rush; released inside it, the shot leaves (the stage it reached).
        var s = Sprinted(On, TacticalPlasma, WeaponSlot.Pistol);
        Step(ref s, On, S | F, 0f, 1f);
        Assert.True(s.Charging);
        var shots = new List<(int, int)>();
        for (int k = 0; k < 30; k++)
        {
            var e = Step(ref s, On, (k == 0 ? S | InputButtons.MeleeHeavy : N) | (k < 22 ? F : N), 0f, k == 0 ? 1f : 0f);
            if (k == 0) { Assert.Equal(RushPhase.Rush, s.Rush); Assert.True(s.Charging); }
            if (e.Fired) shots.Add((k, e.ShotStage));
        }
        Assert.Equal([(22, 2)], shots);
        // Item 1: the charge's start cancels the weapon charge (BR-02).
        var o = Sprinted(Item1, TacticalPlasma, WeaponSlot.Pistol);
        Step(ref o, Item1, S | F, 0f, 1f);
        Step(ref o, Item1, S | InputButtons.MeleeHeavy | F, 0f, 1f);
        Assert.False(o.Charging);
    }

    [Theory]
    [InlineData(Tactical, WeaponSlot.Ranged)]
    [InlineData(Devastator, WeaponSlot.Ranged)]
    [InlineData(Tactical, WeaponSlot.Pistol)]
    public void Aim_ends_the_charge_on_the_ground_into_aim_mode(int cls, WeaponSlot slot)
    {
        var plain = Charge(On, cls, slot, _ => N);
        foreach (int t in new[] { 1, 5, 12 })
        {
            var run = Charge(On, cls, slot, k => k >= t ? A : N);
            Assert.Equal(RushPhase.None, run[t].S.Rush);
            Assert.True(run[t].S.Aiming, $"tap {t}: not aiming on the tick Aim ended the charge");
            Assert.True(Speed(run[t].S) <= On.SprintSpeed + 1e-3f);   // the clip's burst is not carried on
            Assert.NotEqual(RushPhase.None, plain[t].S.Rush);
            // Item 1: Aim does nothing in the charge (BR-02).
            Assert.NotEqual(RushPhase.None, Charge(Item1, cls, slot, k => k >= t ? A : N)[t].S.Rush);
        }
        // Aim and Fire together: the charge ends and the shot leaves on that tick (aimed).
        var both = Charge(On, cls, slot, k => k == 6 ? A | F : k > 6 ? A : N);
        Assert.Equal(RushPhase.None, both[6].S.Rush);
        if (Loadouts.InHand(On, plain[0].S)?.Charge is null) Assert.True(both[6].E.Fired);
    }

    [Fact]
    public void Aim_ends_the_collision_stop_too_and_fire_is_allowed_in_it()
    {
        // The collision stop (the charge met a wall or a player): put a body in it directly.
        var s = Fresh(On, Tactical) with { Rush = RushPhase.Collision, RushTicks = 2, Grounded = true };
        var fired = s;
        Assert.True(Step(ref fired, On, F).Fired);
        Assert.Equal(RushPhase.Collision, fired.Rush);   // fire does not end it
        var aimed = s;
        Step(ref aimed, On, A);
        Assert.Equal(RushPhase.None, aimed.Rush);
        Assert.True(aimed.Aiming);
        var old = s;
        Assert.False(Step(ref old, Item1, F).Fired);
    }

    [Theory]
    [MemberData(nameof(Chargers))]
    public void A_dry_press_in_the_charge_does_nothing(int cls, WeaponSlot slot)
    {
        var plain = Charge(On, cls, slot, _ => N);
        var dry = Charge(On, cls, slot, k => k is 3 or 4 or 8 ? F : k == 6 ? InputButtons.Reload : N, setup: s => s with { Clip = 0 });
        int end = Charging(plain)[^1];
        for (int k = 0; k <= end; k++)
        {
            Assert.False(dry[k].E.Fired);
            Assert.Equal(0f, dry[k].S.ReloadLeft);   // no reload starts in the charge
            Assert.Equal(plain[k].S.Rush, dry[k].S.Rush);
            Assert.True(Vector3.Distance(plain[k].S.Position, dry[k].S.Position) < 1e-5f);
        }
    }

    // ---------------------------------------------------------------- the aerial tackle (the dash attack)

    /// <summary>A dash (Space tapped on tick 0) and a melee press in the dash's window (tick 12) start the tackle; then <paramref name="input"/>.</summary>
    static List<(PlayerState S, SelfEvents E)> Tackle(SimConfig c, int cls, Func<int, InputButtons> input, int ticks = 60)
    {
        var s = Fresh(c, cls, WeaponSlot.Pistol);
        var list = new List<(PlayerState, SelfEvents)>();
        for (int k = 0; k < ticks; k++)
        {
            var b = (k == 0 ? J : N) | (k == 12 ? M : N) | (k > 12 ? input(k) : N);
            var e = Step(ref s, c, b, 0f, k == 0 ? 1f : 0f, (uint)k);
            list.Add((s, e));
        }
        return list;
    }

    [Theory]
    [InlineData(AssaultBolt)]
    [InlineData(AssaultPlasma)]
    public void Every_weapon_fires_during_the_aerial_tackle_and_aim_does_not_end_it(int cls)
    {
        var plain = Tackle(On, cls, _ => N);
        Assert.True(Rush.IsDash(plain[12].S.Rush), $"no tackle: {plain[12].S.Rush}");
        var during = plain.Select((r, k) => (r, k)).Where(p => p.k > 12 && Rush.IsDash(p.r.S.Rush)).Select(p => p.k).ToList();
        Assert.True(during.Count >= 10);
        bool charge = Loadouts.InHand(On, plain[0].S)?.Charge is not null;
        foreach (int t in during.Where(t => Rush.IsDash(plain[t - 1].S.Rush) && t < plain.Count - 2))
        {
            var run = Tackle(On, cls, k => k == t ? F : N);
            var shots = run.Select((r, k) => (r, k)).Where(p => p.r.E.Fired).Select(p => p.k).ToList();
            Assert.Equal([charge ? t + 1 : t], shots);
            for (int k = 0; k < plain.Count; k++)
            {
                Assert.Equal(plain[k].S.Rush, run[k].S.Rush);
                Assert.True(Vector3.Distance(plain[k].S.Position, run[k].S.Position) < 1e-5f, $"tap {t}, tick {k}");
            }
            Assert.DoesNotContain(Tackle(Item1, cls, k => k == t ? F : N).Take(during[^1] + 1), r => r.E.Fired);
        }
        // Aim held through the tackle: it plays on, no aim mode.
        var aimed = Tackle(On, cls, _ => A);
        for (int k = 0; k <= during[^1]; k++)
        {
            Assert.Equal(plain[k].S.Rush, aimed[k].S.Rush);
            if (Rush.IsDash(aimed[k].S.Rush)) Assert.False(aimed[k].S.Aiming);
        }
    }

    [Fact]
    public void The_charge_spacing_and_a_melee_press_still_end_it_as_before()
    {
        // Melee in the rush ends it and swings (charge-melee-chain), with or without a shot on that tick.
        var swing = Charge(On, Tactical, WeaponSlot.Ranged, k => k == 5 ? M | F : N);
        Assert.Equal(RushPhase.None, swing[5].S.Rush);
        Assert.Equal(1, swing[5].S.MeleeStep);
        var tap = Charge(On, Tactical, WeaponSlot.Ranged, k => k == 5 ? F : N);
        Assert.True(tap[5].E.Fired);
        Assert.Equal(RushPhase.Rush, tap[5].S.Rush);

        // The S cancel (charge-responsive: S held back ends the bull rush at once from its second tick): with a shot on that tick it ends on the same tick, at the same place, and the shot leaves.
        List<(PlayerState S, SelfEvents E)> Backed(int at, InputButtons extra)
        {
            var s = Sprinted(On, Tactical, WeaponSlot.Ranged);
            var list = new List<(PlayerState, SelfEvents)>();
            for (int k = 0; k < 20; k++)
            {
                var e = Step(ref s, On, (k == 0 ? S | InputButtons.MeleeHeavy : N) | (k == at ? extra : N), 0f, k == 0 ? 1f : k >= at ? -1f : 0f, (uint)(100 + k));
                list.Add((s, e));
            }
            return list;
        }
        foreach (int at in new[] { 1, 4, 9 })
        {
            var back = Backed(at, N);
            var backFire = Backed(at, F);
            Assert.NotEqual(RushPhase.None, back[at - 1].S.Rush);
            Assert.Equal(RushPhase.None, back[at].S.Rush);   // S ends it on its tick
            Assert.Equal(RushPhase.None, backFire[at].S.Rush);
            Assert.True(backFire[at].E.Fired, $"S at {at}: the shot of the cancel tick did not leave");
            for (int k = 0; k < back.Count; k++)
            {
                Assert.Equal(back[k].S.Rush, backFire[k].S.Rush);
                Assert.True(Vector3.Distance(back[k].S.Position, backFire[k].S.Position) < 1e-5f, $"S at {at}, tick {k}");
            }
        }

        // The 1 s spacing between charges (RushLock) runs as without fire: a charge with shots in it and a plain one; Shift + W + heavy pressed every tick after each ends: the next charge starts
        // on the same tick, no earlier than the spacing allows.
        List<(PlayerState S, SelfEvents E)> Twice(Func<int, InputButtons> fire)
        {
            var s = Sprinted(On, Tactical, WeaponSlot.Ranged);
            var list = new List<(PlayerState, SelfEvents)>();
            bool ended = false;
            for (int k = 0; k < 90; k++)
            {
                if (k > 0 && s.Rush == RushPhase.None) ended = true;
                var b = k == 0 || ended ? S | InputButtons.MeleeHeavy : fire(k);
                var e = Step(ref s, On, b, 0f, k == 0 || ended ? 1f : 0f, (uint)(100 + k));
                list.Add((s, e));
            }
            return list;
        }
        var plain = Twice(_ => N);
        var fired = Twice(k => k % 4 == 1 ? F : N);
        Assert.True(fired.Count(r => r.E.Fired) >= 3);
        int interval = (int)MathF.Ceiling(RushTests.Spec.MinInterval / Dt - 1e-3f);
        int second = plain.FindIndex(1, r => r.S.Rush == RushPhase.Rush && r.S.RushTicks == 1);
        Assert.True(second >= interval, $"the second charge started on tick {second}, before the {interval}-tick spacing");
        Assert.Equal(second, fired.FindIndex(1, r => r.S.Rush == RushPhase.Rush && r.S.RushTicks == 1));
        for (int k = 0; k < plain.Count; k++) Assert.Equal(plain[k].S.RushLock, fired[k].S.RushLock);
        output.WriteLine($"spacing {interval} ticks: the second charge starts on tick {second} with and without shots");
    }
}

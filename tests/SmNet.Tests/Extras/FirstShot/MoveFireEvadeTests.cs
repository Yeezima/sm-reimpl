using System.Numerics;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// Move fire (item 1b, owner 2026-12-01): a pistol-family weapon fires during the Tactical roll, the heavy hop, the Ork's side hop and the jump-pack dash (its flight and landing), on the press tick,
/// as standing; the move goes on (fire ends none of them), its path unchanged except the roll, which is shortened to 2/3 of its remaining distance from the first shot on with the same timing.
/// Rifles and heavies keep item 1's block. No new reload starts in a move. Item 1 (<c>--old-move-fire</c>) and the faithful game are unchanged.
/// </summary>
public class MoveFireEvadeTests(ITestOutputHelper output)
{
    /// <summary>Batch 4 (2026-12-05): these tests pin the 2026-12-01 move fire in the evades (a pistol fires in the roll, the heavy hop and the side hop), which Musou Mode and Warfront keep and
    /// <c>--old-move-fire-evades</c> restores in Classic; Classic's own rule since (no shot in those evades) is in <see cref="MoveFireNoEvadeShotTests"/>.</summary>
    static readonly SimConfig On = MoveFireKit.On1201;

    public static TheoryData<Move> Moves() => [Move.Roll, Move.HeavyHop, Move.SideHop, Move.Dash];

    [Theory]
    [MemberData(nameof(Moves))]
    public void A_pistol_tap_fires_on_its_tick_on_every_tick_of_the_move(Move m)
    {
        var plain = RunMove(On, m, _ => N);
        var during = EvadeTicksOf(plain);
        Assert.True(during.Count >= 10, $"{m}: the move lasts {during.Count} ticks");
        int fired = 0;
        foreach (int t in during.Skip(1))   // a tap on every tick the move is under way at the tick's start
        {
            var run = RunMove(On, m, k => k == t ? F : N);
            var shots = run.Select((r, k) => (r, k)).Where(p => p.r.E.Fired).Select(p => p.k).ToList();
            Assert.Equal([t], shots);
            Assert.True(run[t].S.EvadeTicks > 0 || run[t - 1].S.EvadeTicks > 0, $"{m}: tick {t}");
            fired++;
            // Item 1 (--old-move-fire): no shot in the move's first ticks (later a branch may free the trigger: the hop's or the landing's RangedAt).
            if (t > during[0] + 5) continue;
            var old = RunMove(Item1, m, k => k == t ? F : N);
            Assert.DoesNotContain(t, old.Select((r, k) => (r, k)).Where(p => p.r.E.Fired).Select(p => p.k));
        }
        output.WriteLine($"{m}: {fired} taps, {fired} shots on their tick; the move lasts {during.Count} ticks");
    }

    [Theory]
    [InlineData(Move.HeavyHop)]
    [InlineData(Move.SideHop)]
    [InlineData(Move.Dash)]
    public void Firing_leaves_the_path_and_timing_of_every_other_move_unchanged(Move m)
    {
        // Fire held the whole way (a semi-automatic pistol: a shot whenever the cooldown allows a fresh press) and alternating taps: the positions, the evade's ticks and its end are those without fire.
        var plain = RunMove(On, m, _ => N);
        foreach (var script in new Func<int, InputButtons>[] { k => k % 2 == 1 ? F : N, k => k % 3 == 0 ? F : N, k => k % 4 < 2 ? F : N })
        {
            var run = RunMove(On, m, script);
            Assert.True(run.Count(r => r.E.Fired) >= 3, $"{m}: only {run.Count(r => r.E.Fired)} shots");
            for (int k = 0; k < plain.Count; k++)
            {
                Assert.Equal(plain[k].S.EvadeTicks, run[k].S.EvadeTicks);
                Assert.Equal(plain[k].S.EvadeLanded, run[k].S.EvadeLanded);
                Assert.True(Vector3.Distance(plain[k].S.Position, run[k].S.Position) < 1e-5f, $"{m} tick {k}: {plain[k].S.Position} vs {run[k].S.Position}");
            }
        }
    }

    [Fact]
    public void The_roll_covers_two_thirds_of_its_remaining_distance_from_the_first_shot_with_the_same_timing()
    {
        var plain = RunMove(On, Move.Roll, _ => N);
        var during = EvadeTicksOf(plain);
        foreach (int t0 in new[] { 2, 8, 15, during[^2] })
        {
            var run = RunMove(On, Move.Roll, k => k == t0 ? F : N);
            Assert.True(run[t0].E.Fired);
            Vector3 prevA = Vector3.Zero, prevB = Vector3.Zero;
            for (int k = 0; k < plain.Count; k++)
            {
                Assert.Equal(plain[k].S.EvadeTicks, run[k].S.EvadeTicks);   // the same timing: the roll ends on the same tick
                var stepPlain = plain[k].S.Position - prevA;
                var stepRun = run[k].S.Position - prevB;
                (prevA, prevB) = (plain[k].S.Position, run[k].S.Position);
                if (plain[k].S.EvadeTicks == 0 && k > 0 && plain[k - 1].S.EvadeTicks == 0) continue;   // after the roll: walking from whatever speed the roll left
                bool inRoll = plain[k].S.EvadeTicks > 0;
                if (!inRoll) continue;
                float expected = k >= t0 ? MoveFire.RollFireDistance : 1f;
                Assert.True(Vector3.Distance(stepPlain * expected, stepRun) < 1e-4f, $"shot at {t0}, tick {k}: step {stepRun} against {stepPlain} x {expected}");
            }
            float full = Vector3.Distance(plain[during[0]].S.Position, plain[during[^1]].S.Position);
            float shortened = Vector3.Distance(run[during[0]].S.Position, run[during[^1]].S.Position);
            output.WriteLine($"shot at tick {t0}: roll {full:F3} m -> {shortened:F3} m");
            // While the roll is marked, ReadyTicks carries the roll mark (and never the sprint latch); after it, an ordinary count.
            Assert.Equal(MoveFire.RollMarkTicks(On), run[t0].S.ReadyTicks);
            Assert.False(SmSim.FirstShot.Latched(run[t0].S, On));
            int after = during[^1] + 2;
            Assert.True(run[after].S.ReadyTicks <= On.ReadyHoldTicks);
        }
        // Without a shot the roll is the clip's, and so it is under item 1 with a press (nothing fires there).
        var item1 = RunMove(Item1, Move.Roll, k => k == 8 ? F : N);
        for (int k = 0; k < plain.Count; k++) Assert.True(Vector3.Distance(plain[k].S.Position, item1[k].S.Position) < 1e-5f);
    }

    [Fact]
    public void A_chained_roll_starts_unshortened()
    {
        // A shot in the first roll (tick 3), then Space pressed every other tick from tick 22: a second roll starts when the first allows it. Its ticks move as the unfired body's.
        var a = Fresh(On, Tactical, WeaponSlot.Pistol);
        var b = Fresh(On, Tactical, WeaponSlot.Pistol);
        int chained = -1;
        var trace = new List<string>();
        for (int k = 0; k < 80; k++)
        {
            bool jump = k == 0 || (k >= 22 && k % 2 == 0 && chained < 0);
            int beforeA = a.EvadeTicks;
            Step(ref a, On, (jump ? J : N) | (k == 3 ? F : N), 0f, k == 0 ? 1f : 0f, (uint)k);
            Step(ref b, On, jump ? J : N, 0f, k == 0 ? 1f : 0f, (uint)k);
            trace.Add($"{k}:{a.EvadeTicks}");
            if (chained < 0 && k > 0 && a.EvadeTicks == 1 && beforeA != 1) chained = k;
            if (chained > 0 && k > chained && k < chained + 6)
                Assert.True(Vector3.Distance(b.Velocity, a.Velocity) < 1e-5f, $"tick {k}: {a.Velocity} vs {b.Velocity}");   // the second roll moves as the unfired one
        }
        Assert.True(chained > 0, "no second roll: " + string.Join(" ", trace));
        Assert.NotEqual(MoveFire.RollMarkTicks(On), a.ReadyTicks);
        output.WriteLine($"second roll on tick {chained}");
    }

    [Theory]
    [InlineData(Move.Roll)]
    [InlineData(Move.HeavyHop)]
    [InlineData(Move.Dash)]
    public void The_plasma_pistol_charges_through_the_move_as_standing(Move m)
    {
        // TacticalPlasma rolls, the Assault's plasma pistol dashes; the heavy hop has no plasma class in the kit: the roll class stands in with the heavy hop's spec.
        int cls = m == Move.Dash ? AssaultPlasma : TacticalPlasma;
        var c = m == Move.HeavyHop ? On with { Classes = [.. On.Classes.Select((k, i) => i == TacticalPlasma ? k with { Evade = 2 } : k)] } : On;
        var (_, mx, my) = MoveSetup(m);
        float Stick(int k, float v) => k == 0 ? v : 0f;
        // A hold from tick -3 (before the move) to tick 22 (in it), and a tap at 26: the shots and stages equal a standing body's.
        List<(int Tick, int Stage)> Shots(bool move)
        {
            var s = Fresh(c, cls, WeaponSlot.Pistol);
            var shots = new List<(int, int)>();
            for (int k = -3; k < 40; k++)
            {
                var b = (k is >= -3 and < 22 ? F : N) | (k == 26 ? F : N) | (move && k == 0 ? J : N);
                var e = Step(ref s, c, b, move ? Stick(k, mx) : 0f, move ? Stick(k, my) : 0f, (uint)(k + 3));
                if (move && k == 1) Assert.True(s.EvadeTicks > 0 || s.Jump != JumpPhase.None, $"{m}: no move started");
                if (move && k is > 0 and < 20 && s.EvadeTicks > 0) Assert.True(s.Charging, $"{m}: the charge was lost on tick {k}");
                if (e.Fired) shots.Add((k, e.ShotStage));
            }
            return shots;
        }
        var standing = Shots(false);
        var moving = Shots(true);
        output.WriteLine($"{m}: standing {string.Join(",", standing)}; moving {string.Join(",", moving)}");
        Assert.Equal(standing, moving);
        Assert.Contains(standing, p => p.Stage > 0);   // the 25-tick hold reached the charged stage
    }

    [Theory]
    [MemberData(nameof(Moves))]
    public void No_new_reload_starts_in_the_move_and_a_dry_press_does_nothing(Move m)
    {
        var plain = RunMove(On, m, _ => N);
        int mid = EvadeTicksOf(plain)[3];
        // An empty clip: a dry press and a Reload press in the move start nothing; the reload waits for the move's end.
        var dry = RunMove(On, m, k => k == mid ? F : k == mid + 2 ? InputButtons.Reload : N, setup: s => s with { Clip = 0 });
        for (int k = 0; k < dry.Count && dry[k].S.EvadeTicks > 0 || k <= mid; k++)
        {
            Assert.False(dry[k].E.Fired);
            Assert.Equal(0f, dry[k].S.ReloadLeft);
        }
        for (int k = 0; k < plain.Count; k++) Assert.True(Vector3.Distance(plain[k].S.Position, dry[k].S.Position) < 1e-5f);
        // A reload already under way runs on through the move (and is not ended by a press).
        var reloading = RunMove(On, m, k => k == mid ? F : N, setup: s => s with { Clip = 2, ReloadLeft = 0.9f });
        Assert.True(reloading[mid].S.ReloadLeft < 0.9f - mid * Dt + 1e-3f);
        Assert.False(reloading[mid].E.Fired);   // a reload in progress takes the weapon, as standing
    }

    [Theory]
    [InlineData(Tactical, Move.Roll)]
    [InlineData(TacticalBurst, Move.Roll)]
    [InlineData(Devastator, Move.HeavyHop)]
    public void Rifles_and_heavies_fire_nothing_in_the_roll_or_hop_and_fire_on_the_first_tick_after(int cls, Move m)
    {
        var (_, mx, my) = MoveSetup(m);
        var c = On;
        // The primary in hand: a tap during the move fires nothing; a tap on the first tick after the move fires on that tick.
        List<(PlayerState S, SelfEvents E)> Run(SimConfig cfg, Func<int, InputButtons> fire)
        {
            var s = Fresh(cfg, cls);
            Assert.NotEqual(WeaponSlot.Pistol, s.Slot);
            var list = new List<(PlayerState, SelfEvents)>();
            for (int k = 0; k < 60; k++) { var e = Step(ref s, cfg, (k == 0 ? J : N) | fire(k), k == 0 ? mx : 0f, k == 0 ? my : 0f, (uint)k); list.Add((s, e)); }
            return list;
        }
        var plain = Run(c, _ => N);
        var during = EvadeTicksOf(plain);
        foreach (int t in during.Skip(1).Where(t => m == Move.Roll || t * Dt < 0.45f - 1e-4f))   // the heavy hop: Fire ends it at its RangedAt (0.45 s) as before
            Assert.DoesNotContain(Run(c, k => k == t ? F : N), r => r.E.Fired);
        int firstAfter = during[^1] + 1;
        var after = Run(c, k => k == firstAfter ? F : N);
        Assert.True(after[firstAfter].E.Fired, $"no shot on the first tick after the move ({firstAfter})");
        // Item 1 is the same for rifles and heavies.
        for (int t = 1; t <= firstAfter; t++)
            Assert.Equal(Run(Item1, k => k == t ? F : N).Select(r => r.E.Fired), Run(c, k => k == t ? F : N).Select(r => r.E.Fired));
    }

    [Fact]
    public void A_heavy_still_ends_the_heavy_hop_on_fire_but_a_pistol_does_not()
    {
        var heavy = RunMove(On, Move.HeavyHop, _ => F, slot: WeaponSlot.Ranged);
        var pistol = RunMove(On, Move.HeavyHop, _ => F);
        var plain = RunMove(On, Move.HeavyHop, _ => N);
        Assert.True(EvadeTicksOf(heavy).Count < EvadeTicksOf(plain).Count, "the heavy's fire no longer ends the hop at its RangedAt");
        Assert.Equal(EvadeTicksOf(plain), EvadeTicksOf(pistol));
        // The dash's landing: a pistol held through it does not end it either.
        var dashPlain = RunMove(On, Move.Dash, _ => N);
        var dashFire = RunMove(On, Move.Dash, _ => F);
        Assert.Equal(EvadeTicksOf(dashPlain), EvadeTicksOf(dashFire));
        Assert.Contains(dashFire, r => r.S.EvadeLanded);
        // Item 1 (--old-move-fire): the pistol's fire ends the landing at its RangedAt, as before.
        Assert.True(EvadeTicksOf(RunMove(Item1, Move.Dash, _ => F)).Count < EvadeTicksOf(dashPlain).Count);
    }

    [Theory]
    [InlineData(Move.Roll)]
    [InlineData(Move.HeavyHop)]
    [InlineData(Move.SideHop)]
    public void Aim_ends_a_ground_move_on_the_tick_it_is_seen_into_aim_mode(Move m)
    {
        // Lead ruling 2026-12-01 (the owner: "Only aiming down sights actually cancels any movement or action"): Aim pressed (and held) on any tick of the move ends it on that tick.
        var plain = RunMove(On, m, _ => N);
        var during = EvadeTicksOf(plain);
        foreach (int t in during.Skip(1))
        {
            var run = RunMove(On, m, k => k >= t ? A : N);
            for (int k = 0; k < t; k++) Assert.True(Vector3.Distance(plain[k].S.Position, run[k].S.Position) < 1e-5f, $"{m}: Aim at {t} moved tick {k}");
            Assert.Equal(0, run[t].S.EvadeTicks);   // the cut tick: the move is over
            Assert.True(run[t].S.Aiming, $"{m}: no aim mode on the cut tick {t}");
            Assert.False(run[t].E.Fired);
            Assert.All(run.Skip(t), r => Assert.Equal(0, r.S.EvadeTicks));   // it does not start again while Aim is held
            // The cut tick moves the body by normal (aim-mode) movement from the speed the move left, as a RangedAt cut always did: no step longer than the move's longest.
            float longest = Enumerable.Range(1, during[^1]).Max(k => Vector3.Distance(plain[k].S.Position, plain[k - 1].S.Position));
            Assert.True(Vector3.Distance(run[t].S.Position, run[t - 1].S.Position) <= longest + 0.01f, $"{m}: the cut tick at {t} jumped");
        }
        // Item 1 (--old-move-fire): Aim ends the move only at its RangedAt, as before.
        var old = RunMove(Item1, m, k => k >= 2 ? A : N);
        Assert.True(EvadeTicksOf(old).Count > 2, $"{m}: item 1 ended the move at once");
    }

    [Fact]
    public void Aim_ends_the_dash_landing_at_once_and_aims_in_its_flight_without_ending_it()
    {
        var plain = RunMove(On, Move.Dash, _ => N);
        var landing = plain.Select((r, k) => (r, k)).Where(p => p.r.S.EvadeLanded).Select(p => p.k).ToList();
        var flight = EvadeTicksOf(plain).Where(k => !plain[k].S.EvadeLanded).ToList();
        Assert.True(landing.Count >= 5 && flight.Count >= 10);
        // Aim held through the flight (the owner 2026-12-01: you aim as you fly; Aim does not stop the dash's flight): the flight is the plain one, tick for tick, and aim mode is on in it
        // (the zoom and the aim spread set). Item 1 (--old-move-fire) gives no aim mode in the flight.
        var held = RunMove(On, Move.Dash, k => k >= 1 ? A : N);
        var old = RunMove(Item1, Move.Dash, k => k >= 1 ? A : N);
        foreach (int k in flight)
        {
            Assert.True(Vector3.Distance(plain[k].S.Position, held[k].S.Position) < 1e-5f, $"flight tick {k}");
            Assert.Equal(plain[k].S.EvadeTicks, held[k].S.EvadeTicks);
            Assert.Equal(plain[k].S.EvadeLanded, held[k].S.EvadeLanded);
            if (k >= 1) Assert.True(held[k].S.Aiming, $"no aim mode in the dash's flight on tick {k}");
            Assert.False(old[k].S.Aiming);
        }
        // A pistol shot in the flight with Aim held: fired, aimed, the flight unchanged.
        int mid = flight[flight.Count / 2];
        var aimedShot = RunMove(On, Move.Dash, k => (k >= 1 ? A : N) | (k == mid ? F : N));
        Assert.True(aimedShot[mid].E.Fired && aimedShot[mid].S.Aiming);
        foreach (int k in flight) Assert.True(Vector3.Distance(plain[k].S.Position, aimedShot[k].S.Position) < 1e-5f);
        // ... and the landing part ends on its first tick with Aim held.
        Assert.Contains(held.Skip(flight[^1] + 1).Take(3), r => r.S.EvadeTicks == 0 && r.S.Aiming);
        // Aim pressed on any tick of the landing part ends it there.
        foreach (int t in landing.Skip(1))
        {
            var run = RunMove(On, Move.Dash, k => k >= t ? A : N);
            for (int k = 0; k < t; k++) Assert.True(Vector3.Distance(plain[k].S.Position, run[k].S.Position) < 1e-5f);
            Assert.Equal(0, run[t].S.EvadeTicks);
            Assert.True(run[t].S.Aiming, $"landing tick {t}: no aim mode");
        }
    }

    [Theory]
    [InlineData(Move.Roll)]
    [InlineData(Move.HeavyHop)]
    [InlineData(Move.SideHop)]
    public void Aim_held_from_before_the_move_ends_it_on_its_second_tick(Move m)
    {
        // Decision (as with the charge): Space with Aim already held starts the move on its press tick and Aim ends it on the next.
        var run = RunMove(On, m, _ => A, setup: s => s);
        Assert.True(run[0].S.EvadeTicks > 0, $"{m}: the move did not start");
        Assert.Equal(0, run[1].S.EvadeTicks);
        Assert.True(run[1].S.Aiming);
        // Item 1: the move plays to its RangedAt.
        Assert.True(EvadeTicksOf(RunMove(Item1, m, _ => A)).Count > 2);
    }

    [Theory]
    [MemberData(nameof(Moves))]
    public void Ammunition_and_heat_are_spent_as_standing(Move m)
    {
        // The same fire script standing and through the move: the shot ticks and the clip after each tick are equal (no reload in either: the clip holds 10, 12 or 100).
        var (cls, mx, my) = MoveSetup(m);
        int Fire(int k) => k % 2 == 1 && k < 20 ? 1 : 0;
        var moving = RunMove(On, m, k => Fire(k) == 1 ? F : N, 30);
        var s = Fresh(On, cls, WeaponSlot.Pistol);
        for (int k = 0; k < 30; k++)
        {
            var e = Step(ref s, On, Fire(k) == 1 ? F : N, 0f, 0f, (uint)k);
            Assert.Equal(e.Fired, moving[k].E.Fired);
            Assert.Equal(s.Clip, moving[k].S.Clip);
            Assert.Equal(s.Heat, moving[k].S.Heat, 1e-5f);
        }
    }

    [Theory]
    [MemberData(nameof(Moves))]
    public void The_faithful_game_fires_nothing_in_a_pistol_roll_hop_or_dash_flight(Move m)
    {
        var plain = RunMove(Faithful, m, _ => N);
        var during = EvadeTicksOf(plain);
        var run = RunMove(Faithful, m, _ => F);
        // Pistol shots in the faithful game only where a branch frees the trigger (the landing or hop's RangedAt, after the roll), never on the move's first ticks.
        Assert.DoesNotContain(during.Take(5), t => run[t].E.Fired);
    }

    [Fact]
    public void The_true_grit_bolter_and_the_slugga_are_pistols()
    {
        Assert.True(MoveFire.PistolInHand(Fresh(On, TrueGritTactical, WeaponSlot.Pistol), TrueGrit));
        Assert.True(MoveFire.PistolInHand(Fresh(On, Ork, WeaponSlot.Pistol), Slugga));
        Assert.False(MoveFire.PistolInHand(Fresh(On, Tactical, WeaponSlot.Ranged), Rifle));
        Assert.False(MoveFire.PistolInHand(Fresh(On, Tactical, WeaponSlot.Pistol), null));
        // The True Grit bolter (full-auto) fires through the roll, every cooldown.
        var run = RunMove(On, Move.Roll, _ => F, 40, cls0: TrueGritTactical);
        Assert.True(run.Take(25).Count(r => r.E.Fired) >= 5);
    }
}

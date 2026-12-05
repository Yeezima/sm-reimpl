using System.Numerics;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// Batch 4 (owner 2026-12-05: "remove shooting while rolling and keep shooting while hopping as assault/raptor. remove firing canceling hopping"; card answers "No shot at all", "Jump-pack hop
/// only"; <see cref="SimConfig.MoveFireNoEvadeShot"/>): in Classic PvP under move fire the roll, the heavy hop and the Ork side hop take no shot at all (fire is ignored through the move and a trigger
/// held through its end fires only after a new press), fire ends no evade, and the jump-pack hop keeps its pistol fire with no cut. Musou Mode and Warfront keep the 2026-12-01 rules, and
/// <c>--old-move-fire-evades</c> restores them in Classic (<see cref="MoveFireEvadeTests"/> pins those). Synthetic data only.
/// </summary>
public class MoveFireNoEvadeShotTests(ITestOutputHelper output)
{
    public static TheoryData<Move> DeadMoves() => [Move.Roll, Move.HeavyHop, Move.SideHop];

    static List<int> Shots(List<(PlayerState S, SelfEvents E)> run) => [.. run.Select((r, k) => (r, k)).Where(p => p.r.E.Fired).Select(p => p.k)];

    [Fact]
    public void The_rule_is_on_only_for_classic_under_move_fire()
    {
        Assert.True(On.MoveFireNoEvadeShot);
        Assert.False(On1201.MoveFireNoEvadeShot);                                                        // the restore switch
        Assert.False(Item1.MoveFireNoEvadeShot);                                                         // --old-move-fire: no move fire at all
        Assert.False(Faithful.MoveFireNoEvadeShot);                                                      // the faithful game: no move fire
        Assert.False((On with { Extras = ContentExtras.FirstShot | ContentExtras.Musou }).MoveFireNoEvadeShot);   // Musou Mode / Warfront keep the 12-01 rules
        Assert.False((On with { Extras = ContentExtras.FirstShot | ContentExtras.Musou | ContentExtras.Warfront }).MoveFireNoEvadeShot);
        Assert.True((On with { Extras = ContentExtras.All }).MoveFireNoEvadeShot == (On with { Extras = ContentExtras.All }).MoveFire);   // the extended profile
    }

    [Theory]
    [MemberData(nameof(DeadMoves))]
    public void A_pistol_tap_on_any_tick_of_the_move_fires_nothing_and_leaves_the_move_as_it_was(Move m)
    {
        var plain = RunMove(On, m, _ => N);
        var during = EvadeTicksOf(plain);
        Assert.True(during.Count >= 10, $"{m}: the move lasts {during.Count} ticks");
        foreach (int t in during.Skip(1))
        {
            var run = RunMove(On, m, k => k == t ? F : N);
            Assert.Empty(Shots(run));                                                                   // no shot in the move, none buffered after it
            for (int k = 0; k < run.Count; k++)
            {
                Assert.Equal(plain[k].S.EvadeTicks, run[k].S.EvadeTicks);                               // fire ends nothing
                Assert.True(Vector3.Distance(plain[k].S.Position, run[k].S.Position) < 1e-4f, $"{m}: tap {t}, tick {k}: the path changed");   // no 2/3 shortening
            }
            Assert.DoesNotContain(run, r => r.S.ReadyTicks == MoveFire.RollMarkTicks(On));
        }
        // The 12-01 rules (Warfront, --old-move-fire-evades) still fire there.
        Assert.NotEmpty(Shots(RunMove(On1201, m, k => k == during[3] ? F : N)));
    }

    [Theory]
    [InlineData(Move.Roll, Tactical, WeaponSlot.Pistol)]          // semi-automatic bolt pistol
    [InlineData(Move.Roll, TrueGritTactical, WeaponSlot.Pistol)]  // full-auto bolter in the pistol slot
    [InlineData(Move.Roll, Tactical, WeaponSlot.Ranged)]          // full-auto rifle
    [InlineData(Move.HeavyHop, Devastator, WeaponSlot.Ranged)]    // full-auto heavy bolter
    [InlineData(Move.HeavyHop, Devastator, WeaponSlot.Pistol)]
    [InlineData(Move.SideHop, Ork, WeaponSlot.Pistol)]
    public void A_trigger_held_through_the_move_fires_only_after_it_is_let_go_and_pressed_again(Move m, int cls, WeaponSlot slot)
    {
        var plain = RunMove(On, m, _ => N, 80, slot, cls0: cls);
        int end = EvadeTicksOf(plain).Last() + 1;                                                       // the first tick after the move
        // Held from the move's second tick to 15 ticks past its end, released for 2 ticks, pressed again.
        int release = end + 15, again = release + 2;
        var run = RunMove(On, m, k => k >= 1 && k < release ? F : k >= again ? F : N, again + 10, slot, cls0: cls);
        var shots = Shots(run);
        output.WriteLine($"{m} class {cls} {slot}: move ends on tick {end}; shots {string.Join(",", shots)}");
        Assert.Equal(EvadeTicksOf(plain), EvadeTicksOf(run));                                            // fire ends nothing
        Assert.DoesNotContain(shots, k => k < again);                                                     // nothing in the move, nothing while still held after it
        Assert.Equal(again, shots.FirstOrDefault(-1));                                                    // the new press fires on its tick
        for (int k = end; k < release; k++) Assert.Equal(MoveFire.TriggerLockTicks(On), run[k].S.ReadyTicks);   // the lock rides the hold after the move
        Assert.NotEqual(MoveFire.TriggerLockTicks(On), run[release].S.ReadyTicks);                       // and lapses on release
        // The 12-01 rules for comparison: a full-auto weapon held through the move fires on after it (a pistol already in it).
        var old = Shots(RunMove(On1201, m, k => k >= 1 && k < release ? F : N, release, slot, cls0: cls));
        if (slot == WeaponSlot.Pistol || run[0].S.Slot == WeaponSlot.Pistol) Assert.Contains(old, k => k < end);
    }

    [Fact]
    public void Fire_never_ends_the_heavy_hop_for_any_weapon()
    {
        var plain = RunMove(On, Move.HeavyHop, _ => N, 60, WeaponSlot.Ranged);
        var held = RunMove(On, Move.HeavyHop, _ => F, 60, WeaponSlot.Ranged);
        Assert.Equal(EvadeTicksOf(plain), EvadeTicksOf(held));
        Assert.DoesNotContain(Shots(held), k => k <= EvadeTicksOf(plain).Last());
        // The 12-01 rules and the faithful game keep the data's Fire exit (RangedAt): the heavy's trigger ends the hop early and fires.
        var oldHeld = RunMove(On1201, Move.HeavyHop, _ => F, 60, WeaponSlot.Ranged);
        Assert.True(EvadeTicksOf(oldHeld).Count < EvadeTicksOf(plain).Count, "the 12-01 heavy hop keeps the Fire exit");
        var faithful = RunMove(Faithful, Move.HeavyHop, _ => F, 60, WeaponSlot.Ranged);
        Assert.True(EvadeTicksOf(faithful).Count < EvadeTicksOf(RunMove(Faithful, Move.HeavyHop, _ => N, 60, WeaponSlot.Ranged)).Count, "the faithful heavy hop keeps the Fire exit");
    }

    [Fact]
    public void The_jump_pack_hop_keeps_pistol_fire_on_every_tick_and_fire_ends_neither_its_flight_nor_its_landing()
    {
        var plain = RunMove(On, Move.Dash, _ => N);
        var during = EvadeTicksOf(plain);
        Assert.True(during.Count >= 20, $"the hop lasts {during.Count} ticks");
        foreach (int t in during.Skip(1))
        {
            var run = RunMove(On, Move.Dash, k => k == t ? F : N);
            Assert.Equal([t], Shots(run));
            Assert.Equal(during, EvadeTicksOf(run));
        }
        var held = RunMove(On, Move.Dash, _ => F);
        Assert.Equal(during, EvadeTicksOf(held));                                                        // the landing part's RangedAt is no Fire exit
        Assert.DoesNotContain(held, r => r.S.ReadyTicks == MoveFire.TriggerLockTicks(On));
    }

    [Fact]
    public void Aim_still_ends_the_roll_at_once()
    {
        var plain = RunMove(On, Move.Roll, _ => N);
        int mid = EvadeTicksOf(plain)[8];
        var run = RunMove(On, Move.Roll, k => k >= mid ? A : N);
        Assert.Equal(0, run[mid].S.EvadeTicks);
        Assert.True(run[mid].S.Aiming);
    }

    [Theory]
    [MemberData(nameof(DeadMoves))]
    public void Prediction_parity_the_self_step_and_the_server_step_agree_through_a_held_trigger_and_a_new_press(Move m)
    {
        var (cls, mx, my) = MoveSetup(m);
        var a = Fresh(On, cls, m == Move.HeavyHop ? WeaponSlot.Ranged : WeaponSlot.Pistol);
        var b = a;
        int shots = 0;
        for (int k = 0; k < 90; k++)
        {
            var buttons = (k == 0 ? J : N) | (k is >= 2 and < 60 ? F : N) | (k >= 63 && k % 4 == 0 ? F : N);
            var input = new PlayerInput((uint)k, k == 0 ? mx : 0f, k == 0 ? my : 0f, 0f, buttons);
            a = Combat.StepPlayer(a, input, On, out var ea);
            b = Combat.StepSelf(b, input, On, out bool fb, out _);
            Assert.Equal(a, b);
            Assert.Equal(ea.Fired, fb);
            if (ea.Fired) { shots++; Assert.True(k >= 63, $"{m}: a shot on tick {k} before the new press"); }
        }
        Assert.True(shots > 0, $"{m}: the new presses fired nothing");
    }
}

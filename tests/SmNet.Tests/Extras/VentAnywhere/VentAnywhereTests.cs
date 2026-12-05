using System.Numerics;
using SmNet;
using SmServer;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests.Extras.VentAnywhere;

/// <summary>
/// Vent anywhere (plasma-vent-1206, owner 2026-12-05; <see cref="SimConfig.VentAnywhere"/>, Extended and Warfront): a plasma vent starts and runs on through every move (roll, heavy hop, the
/// jump-pack's hop, take-off, flight and landing, the charge, the ledge charge) and the move is unchanged; Fire does not end it and fires nothing until it ends; a held trigger blocks its start
/// and a press on the tick after the last shot starts it; only the stop table (<see cref="Vent.AnywhereStops"/>) stops it. The faithful game, Musou Mode alone and <c>--old-vent</c> keep the
/// ground-only vent. Plan cases PV-01, PV-02, PV-03, PV-08 and the ledge charge's vent presses (rule 6). Synthetic data only.
/// </summary>
public class VentAnywhereTests(ITestOutputHelper output)
{
    const InputButtons R = InputButtons.Reload;

    static readonly VentSpec Vent45 = new([new(0.25f, 45f), new(0.5f, 45f), new(1f, 45f)], 1f, 0.01f, 0.5f);
    /// <summary>The kit's plasma pistol (a charge weapon whose Reload cancels the charge) with a vent.</summary>
    static readonly WeaponSpec VentPistol = PlasmaPistol with { Vent = Vent45 };
    /// <summary>A plasma-gun-like semi-automatic with a vent and no charge (in the burst Tactical's primary slot).</summary>
    static readonly WeaponSpec VentGun = Rifle with { Name = "plasma_gun", Trigger = TriggerKind.SemiAuto, ShotCooldown = 0.1f, Heat = new HeatSpec(10f, 100f, 80f, 0.1f, 4f, 0.35f, 1f), Vent = Vent45 };

    /// <summary>The kit's config with the vent weapons: every pistol slot of the plasma classes (and the Devastator's) is the vent pistol; the burst Tactical carries the vent gun.</summary>
    static SimConfig K(SimConfig c0) => c0 with
    {
        Weapons = [BoltPistol, VentPistol, Rifle, VentGun, HeavyGun, TrueGrit, Slugga],
        Classes = [.. c0.Classes.Select((k, i) => i == Devastator ? k with { Pistol = 1 } : k)],
    };
    static readonly SimConfig Ext = K(On), Faith = K(Faithful), OldVent = K(On) with { OldVent = true };
    /// <summary>Warfront's flags on the kit (Musou's simulation rides along; the kit's classes are plain marines).</summary>
    static readonly SimConfig Warfront = K(On) with { Extras = ContentProfiles.WarfrontProfile };
    static readonly SimConfig MusouAlone = K(On) with { Extras = ContentExtras.Musou };

    static PlayerState Hot(SimConfig c, int cls, WeaponSlot slot, float heat = 60f) => Fresh(c, cls, slot) with { Heat = heat, SinceHeat = 0f };

    static CollisionWorld Ledge(float height) => new SmNet.Tests.Extras.FirstShot.MoveFireReviewTests.Level().Box(new(-100, -100, -1), new(100, 200, 0)).Box(new(-100, -100, 0), new(100, 0f, height)).World();

    /// <summary>Runs a script twice from <paramref name="start"/>: as given and with Reload added on <paramref name="presses"/>; returns both runs (state after each tick).</summary>
    static (List<PlayerState> Plain, List<PlayerState> Vented) Twice(SimConfig c, PlayerState start, int ticks, Func<int, (InputButtons B, float Mx, float My)> script, Func<int, bool> presses, CollisionWorld? world = null)
    {
        List<PlayerState> Run(bool vent)
        {
            var s = start; var list = new List<PlayerState>();
            for (int k = 0; k < ticks; k++)
            {
                var (b, mx, my) = script(k);
                s = Combat.StepPlayer(s, new PlayerInput((uint)k, mx, my, 0f, b | (vent && presses(k) ? R : N)), c, out _, world);
                list.Add(s);
            }
            return list;
        }
        return (Run(false), Run(true));
    }

    /// <summary>The move is untouched by the vent: position, velocity and every move phase and clock equal tick by tick.</summary>
    static void SameMove(List<PlayerState> plain, List<PlayerState> vented, string what)
    {
        for (int k = 0; k < plain.Count; k++)
        {
            var (a, b) = (plain[k], vented[k]);
            Assert.True(Vector3.Distance(a.Position, b.Position) < 1e-5f && Vector3.Distance(a.Velocity, b.Velocity) < 1e-4f, $"{what}: tick {k}: the path changed");
            Assert.Equal((a.Jump, a.JumpTicks, a.EvadeTicks, a.EvadeDirection, a.Rush, a.RushTicks, a.Grounded, a.Yaw), (b.Jump, b.JumpTicks, b.EvadeTicks, b.EvadeDirection, b.Rush, b.RushTicks, b.Grounded, b.Yaw));
        }
    }

    public enum VentMove { Roll, HeavyHop, JumpPackHop, TakeOff, Flight, Fall, Landing, Charge, LedgeCharge }

    /// <summary>A run of the move with its start state, script, the press tick and the predicate for "the press lands in that move".</summary>
    static (PlayerState Start, int Ticks, Func<int, (InputButtons, float, float)> Script, Func<PlayerState, bool> InMove, CollisionWorld? World) Setup(SimConfig c, VentMove m) => m switch
    {
        VentMove.Roll => (Hot(c, TacticalPlasma, WeaponSlot.Pistol), 40, k => (k == 0 ? J : N, 0f, k == 0 ? 1f : 0f), s => s.EvadeTicks > 0, null),
        VentMove.HeavyHop => (Hot(c, Devastator, WeaponSlot.Pistol), 40, k => (k == 0 ? J : N, 0f, k == 0 ? 1f : 0f), s => s.EvadeTicks > 0, null),
        VentMove.JumpPackHop => (Hot(c, AssaultPlasma, WeaponSlot.Pistol), 40, k => (k == 0 ? J : N, 0f, k == 0 ? 1f : 0f), s => s.EvadeTicks > 0, null),
        VentMove.TakeOff => (Hot(c, AssaultPlasma, WeaponSlot.Pistol), 90, k => (k < 40 ? J : N, 0f, 0f), s => s.Jump == JumpPhase.TakeOff, null),
        VentMove.Flight => (Hot(c, AssaultPlasma, WeaponSlot.Pistol), 90, k => (k < 40 ? J : N, 0f, 0f), s => s.Jump is JumpPhase.Ascent or JumpPhase.Hang, null),
        VentMove.Fall => (Hot(c, AssaultPlasma, WeaponSlot.Pistol), 90, k => (k < 40 ? J : N, 0f, 0f), s => s.Jump == JumpPhase.Fall, null),
        VentMove.Landing => (Hot(c, AssaultPlasma, WeaponSlot.Pistol), 90, k => (k < 40 ? J : N, 0f, 0f), s => s.Jump == JumpPhase.Landed, null),
        VentMove.Charge => (Hot(c, TacticalPlasma, WeaponSlot.Pistol), 70, k => k < 25 ? (S, 0f, 1f) : k == 25 ? (S | InputButtons.MeleeHeavy, 0f, 1f) : (N, 0f, 0f), s => s.Rush == RushPhase.Rush && s.Grounded, null),
        VentMove.LedgeCharge => (Combat.Respawned(new PlayerState(1, new Vector3(0f, -12f, 6f), Vector3.Zero, 0f, true) { Class = TacticalPlasma, Equipment = 0 }, c) with { Slot = WeaponSlot.Pistol, Grounded = true, Heat = 60f, SinceHeat = 0f },
            80, k => k < 25 ? (S, 0f, 1f) : k == 25 ? (S | InputButtons.MeleeHeavy, 0f, 1f) : (N, 0f, 0f), s => s.Rush == RushPhase.Rush && !s.Grounded, Ledge(6f)),
        _ => throw new ArgumentException(m.ToString()),
    };

    public static TheoryData<VentMove> Moves() => [.. Enum.GetValues<VentMove>()];

    [Theory]
    [MemberData(nameof(Moves))]
    public void PV01_Extended_and_Warfront_vent_in_every_move_and_the_move_is_unchanged(VentMove m)
    {
        foreach (var (name, c) in new[] { ("extended", Ext), ("warfront", Warfront) })
        {
            Assert.True(c.VentAnywhere, name);
            var (start, ticks, script, inMove, world) = Setup(c, m);
            // The press tick: the second tick inside the move (a tick that starts in it, so the press is seen there).
            var probe = Twice(c, start, ticks, script, _ => false, world).Plain;
            int first = probe.FindIndex(x => inMove(x));
            Assert.True(first >= 0, $"{name} {m}: the move never ran");
            int press = first + 1 < ticks && inMove(probe[first + 1]) ? first + 1 : first;
            var (plain, vented) = Twice(c, start, ticks, script, k => k == press, world);
            SameMove(plain, vented, $"{name} {m}");
            Assert.True(vented[press].Venting, $"{name} {m}: no vent on the press tick {press} ({probe[press].Jump} {probe[press].EvadeTicks} {probe[press].Rush})");
            Assert.True(vented[press].Heat < plain[press].Heat - 1f, $"{name} {m}: the vent cooled nothing");
            // It runs on to heat 0 (or the run's end) through the rest of the move: the move never stops it.
            int k = press;
            while (k + 1 < ticks && vented[k + 1].Heat > 0f) { k++; Assert.True(vented[k].Venting, $"{name} {m}: the vent stopped on tick {k} ({vented[k].Jump} {vented[k].EvadeTicks} {vented[k].Rush})"); }
            output.WriteLine($"{name} {m}: pressed on tick {press}, vented until tick {k} (heat {vented[k].Heat:0.0})");
        }
    }

    [Theory]
    [MemberData(nameof(Moves))]
    public void PV02_Faithful_and_the_restore_switch_keep_the_ground_only_vent(VentMove m)
    {
        foreach (var (name, c) in new[] { ("faithful", Faith), ("--old-vent", OldVent), ("musou", MusouAlone) })
        {
            Assert.False(c.VentAnywhere, name);
            var (start, ticks, script, inMove, world) = Setup(c, m);
            var probe = Twice(c, start, ticks, script, _ => false, world).Plain;
            int first = probe.FindIndex(x => inMove(x));
            if (first < 0) { Assert.Equal("musou", name); continue; }   // Musou's own jump rules (air jumps) may shape the jump differently; only the vent matters here
            int press = first + 1 < ticks && inMove(probe[first + 1]) ? first + 1 : first;
            var (plain, vented) = Twice(c, start, ticks, script, k => k == press, world);
            SameMove(plain, vented, $"{name} {m}");
            Assert.False(vented[press].Venting, $"{name} {m}: a vent started inside the move");
        }
    }

    [Fact]
    public void PV02_the_faithful_and_Musou_hashes_do_not_move_and_the_restore_switch_gives_the_old_extended_hash()
    {
        Assert.Equal(Faith.Hash(), (Faith with { OldVent = true }).Hash());             // no first-shot block: nothing written
        Assert.Equal(MusouAlone.Hash(), (MusouAlone with { OldVent = true }).Hash());   // Musou Mode alone: no first-shot flag
        Assert.NotEqual(Ext.Hash(), OldVent.Hash());                                    // the extended hash moved; the switch takes the line out
        Assert.NotEqual(Warfront.Hash(), (Warfront with { OldVent = true }).Hash());    // Warfront's too
        var all = K(On) with { Extras = ContentExtras.All };
        Assert.True(all.VentAnywhere);
        Assert.False((all with { OldVent = true }).VentAnywhere);
    }

    [Fact]
    public void PV03_fire_waits_for_the_vent_a_held_trigger_blocks_its_start_and_a_press_after_the_shot_starts_it_at_once()
    {
        var c = Ext;
        // A running vent: Fire (pressed, held, pressed again) fires nothing and the vent runs on to heat 0.
        var s = Hot(c, TacticalBurst, WeaponSlot.Ranged);
        Step(ref s, c, R);
        Assert.True(s.Venting);
        int k = 0;
        for (; k < 200 && s.Heat > 0f; k++)
        {
            var b = (k % 7) < 4 ? F : N;
            Assert.False(Step(ref s, c, b).Fired, $"a shot during the vent on tick {k}");
            if (s.Heat > 0f) Assert.True(s.Venting, $"Fire ended the vent on tick {k}");
        }
        Assert.Equal(0f, s.Heat);
        Assert.False(s.Venting);
        // After it a fresh press fires.
        Step(ref s, c, N);
        Assert.True(Step(ref s, c, F).Fired, "no shot after the vent");
        // The faithful rule for comparison: Fire ends the vent (the shot follows its raise).
        var f = Hot(Faith, TacticalBurst, WeaponSlot.Ranged);
        Step(ref f, Faith, R);
        Assert.True(f.Venting);
        Step(ref f, Faith, F);
        Assert.False(f.Venting);

        // A held trigger blocks the start ("you cannot vent while firing"), and the press on the tick after the last shot starts it.
        s = Hot(c, TacticalBurst, WeaponSlot.Ranged);
        Assert.True(Step(ref s, c, F).Fired);
        Step(ref s, c, F | R);
        Assert.False(s.Venting, "a vent started with the trigger held");
        s = Hot(c, TacticalBurst, WeaponSlot.Ranged);
        Assert.True(Step(ref s, c, F).Fired);
        Step(ref s, c, R);
        Assert.True(s.Venting, "the press on the tick after the shot did not start the vent");
        // A charge held on the plasma pistol: a Reload press is ignored (no vent, the charge goes on); the faithful game's Reload cancels the charge.
        s = Hot(c, TacticalPlasma, WeaponSlot.Pistol);
        Step(ref s, c, F); Step(ref s, c, F);
        Assert.True(s.Charging);
        Step(ref s, c, F | R);
        Assert.False(s.Venting);
        Assert.True(s.Charging, "the Reload press cut the charge");
        f = Hot(Faith, TacticalPlasma, WeaponSlot.Pistol);
        Step(ref f, Faith, F); Step(ref f, Faith, F);
        Step(ref f, Faith, F | R);
        Assert.False(f.Charging);
        // The overheated weapon vents by itself in the air (the jump-pack's flight).
        var a = Hot(c, AssaultPlasma, WeaponSlot.Pistol, heat: 100f) with { Overheated = true };
        for (int t = 0; t < 12; t++) Step(ref a, c, J);
        Assert.NotEqual(JumpPhase.None, a.Jump);
        Assert.True(a.Venting, "no automatic vent in the air");
    }

    [Fact]
    public void The_stop_table_switch_grenade_melee_and_reaction_stop_the_vent_and_a_reaction_in_the_air_too()
    {
        var c = Ext with { Reactions = Reaction.Placeholders };
        PlayerState Airborne()
        {
            var s = Hot(c, AssaultPlasma, WeaponSlot.Pistol, heat: 90f);
            for (int t = 0; t < 10; t++) Step(ref s, c, J);
            Step(ref s, c, J | R);
            Assert.True(s.Venting);
            Assert.NotEqual(JumpPhase.None, s.Jump);
            return s;
        }
        var r = Airborne() with { Reaction = ReactionKind.Stun, ReactionTicks = 0 }; Step(ref r, c, N); Assert.False(r.Venting, "reaction");
        // Melee on the ground (a melee press in flight is the slash or pound, not a swing).
        var s = Hot(c, TacticalPlasma, WeaponSlot.Pistol, heat: 90f);
        Step(ref s, c, R); Assert.True(s.Venting);
        Step(ref s, c, M); Assert.False(s.Venting, "melee");
        var g = Hot(c, TacticalPlasma, WeaponSlot.Pistol, heat: 90f);   // a throw (in flight the press waits for the landing, where it throws and stops the vent)
        Step(ref g, c, R); Assert.True(g.Venting);
        Step(ref g, c, InputButtons.Grenade); Assert.False(g.Venting, "grenade");
        var w = Hot(c, TacticalPlasma, WeaponSlot.Pistol, heat: 90f);   // the kit's jump-pack classes carry no second weapon to switch to
        Step(ref w, c, R); Assert.True(w.Venting);
        Step(ref w, c, InputButtons.Switch); Assert.False(w.Venting, "switch");
        Assert.Equal(Vent.AnywhereStops, VentStop.Switch | VentStop.Throw | VentStop.Melee | VentStop.Reaction | VentStop.WeaponCharge | VentStop.Execution);
        Assert.Equal(0, (int)(Vent.AnywhereStops & VentStop.Move));
    }

    [Fact]
    public void Rule6_vent_presses_in_a_ledge_charge_never_touch_the_charge_in_any_profile()
    {
        foreach (var (name, c) in new[] { ("faithful", Faith), ("extended", Ext), ("--old-vent", OldVent) })
        foreach (var shipped in new[] { false, true })
        {
            var cfg = shipped ? c with { Cancel = CancelLive.Of(CancelData.Shipped) } : c;
            var (start, ticks, script, inMove, world) = Setup(cfg, VentMove.LedgeCharge);
            // Rapid presses (every other tick) from the charge's start to its landing, as in the owner's clips.
            var (plain, vented) = Twice(cfg, start, ticks, script, k => k > 25 && k % 2 == 0, world);
            int air = plain.Count(inMove);
            Assert.True(air >= 5, $"{name}: the charge was held in the air for {air} ticks");
            SameMove(plain, vented, $"{name} (shipped table {shipped})");
            // The charge starts once: no second start tick (RushTicks back to 1) anywhere in the run.
            Assert.Equal(1, vented.Count(s => s.Rush == RushPhase.Rush && s.RushTicks == 1));
            Assert.Equal(c.VentAnywhere, vented.Any(s => s.Venting && s.Rush == RushPhase.Rush));
        }
    }

    [Theory]
    [InlineData(false, 611)]
    [InlineData(true, 612)]
    public void Rule6_prediction_matches_the_server_through_a_ledge_charge_with_rapid_vent_presses(bool extended, int seed)
    {
        // The client's prediction against the server through a ledge charge with Reload pressed every other tick (a disagreement would redraw the charge from its start on the client).
        var world = Ledge(6f);
        var config = (extended ? Ext : Faith) with { Weapons = [.. Ext.Weapons.Select(w => w with { Damage = 0f })] };
        var map = new GameMap("ledge", world, [new SpawnPoint(new Vector3(0f, -14f, 6f), 0f), new SpawnPoint(new Vector3(4f, -14f, 6f), 0f)], 611);
        var link = new LinkConditions(TimeSpan.FromMilliseconds(75), TimeSpan.FromMilliseconds(10), 0.05);
        var h = new Harness(link, seed, 0, config, new ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5) }, map: map);
        h.AddClient(nonce: 100, options: new ClientOptions { RequestedClass = (byte)TacticalPlasma, LoadMap = _ => new LoadedMap(world, 611) });
        var truth = new SortedDictionary<uint, PlayerState>();
        var predicted = new Dictionary<uint, PlayerState>();
        uint? t0 = null;
        PlayerInput Input(int i, uint t)
        {
            t0 ??= t;
            uint k = t - t0.Value;
            // Build heat with plasma pistol taps, then sprint off the ledge, charge, and press Reload every other tick.
            var b = k < 60 ? (k % 4 == 0 ? F : N) | InputButtons.SlotPistol : k < 120 ? N : k < 145 ? S : k == 145 ? S | InputButtons.MeleeHeavy : k < 200 && k % 2 == 0 ? R : N;
            float my = k is >= 120 and <= 145 ? 1f : 0f;
            return new PlayerInput(t, 0f, my, 0f, b);
        }
        h.Run(TimeSpan.FromSeconds(9), Input, () =>
        {
            if (h.Clients[0].Status != ClientStatus.Connected) return;
            if (h.Server.World.Players.TryGetValue(h.Clients[0].PlayerId, out var p)) truth[h.Server.World.Tick] = p;
            predicted[h.Clients[0].Tick] = h.Clients[0].Predicted;
        });
        int compared = 0, airTicks = 0, ventInCharge = 0;
        var mismatches = new List<string>();
        foreach (var (tick, pred) in predicted)
        {
            if (!truth.TryGetValue(tick, out var real) || tick < truth.Keys.First() + 30) continue;
            compared++;
            if (real.Rush == RushPhase.Rush && !real.Grounded) airTicks++;
            if (real.Rush == RushPhase.Rush && real.Venting) ventInCharge++;
            if (pred != real) mismatches.Add($"tick {tick}: predicted {pred}; server {real}");
        }
        output.WriteLine($"{(extended ? "extended" : "faithful")}: compared {compared} ticks, {airTicks} in a ledge charge, {ventInCharge} venting in the charge, {mismatches.Count} mismatches");
        foreach (var m in mismatches.Take(3)) output.WriteLine("  " + m);
        Assert.True(compared > 150 && airTicks >= 5, $"compared {compared}, air {airTicks}");
        Assert.Equal(extended, ventInCharge > 0);
        Assert.Empty(mismatches);
    }
    [Fact]
    public void Pass2_an_execution_ends_a_running_vent_in_both_tables()
    {
        // Owner card 2026-12-06 ("Switch, grenade, melee, hits" plus executions): executing or being executed ends a running vent. Both stop tables carry it; a move ends it only in the
        // faithful table. The executions code applies it (ExecutionTrack.Disarm at the start and in every pin): tests/SmNet.Tests/Extras/Executions/ExecutionStateTests.
        Assert.True(Vent.Ends(VentStop.Execution, anywhere: true));
        Assert.True(Vent.Ends(VentStop.Execution, anywhere: false));
        Assert.False(Vent.Ends(VentStop.Move, anywhere: true));
        Assert.True(Vent.Ends(VentStop.Move, anywhere: false));
        Assert.NotEqual(0, (int)(Vent.FaithfulStops & VentStop.Execution));
    }
}

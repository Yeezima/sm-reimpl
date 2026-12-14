using System.Numerics;
using SmContent;
using SmSim;
using static SmNet.Tests.Extras.FirstShot.FirstShotKit;

namespace SmNet.Tests;

/// <summary>
/// sprint-ramp-1213 (<see cref="SprintRamp"/>; owner 2026-12-13): the sprint keeps climbing from sprint speed to 1.5 times it over about 2 s; ending the sprint, stopping, a real shot, melee, a grenade
/// throw, an evade, a charge, a reaction, a jump-pack phase, death, respawn or a sudden flick drops it back at once; Musou Mode alone off, Warfront on; null (the restore switch) is today's sprint.
/// Synthetic configs only (<see cref="Extras.FirstShot.FirstShotKit"/>: run 6.5, sprint 10, so the top is 15 m/s); no original bytes.
/// </summary>
public class SprintRampTests
{
    const InputButtons S = InputButtons.Sprint, N = InputButtons.None;
    static readonly SimConfig Off = Faithful with { SprintStopTime = SprintStopTuning.FallbackTime };
    static readonly SimConfig On = Off with { SprintRamp = SprintRampSpec.Owner };
    static readonly SimConfig Extended = On with { Extras = ContentExtras.FirstShot };   // the sprint pull: a press in a sprint really fires
    static readonly SimConfig Charger = On with { Classes = [.. On.Classes.Select((cl, i) => i == Tactical ? cl with { MeleeRush = RushTests.Spec } : cl)] };
    const float Top = SprintSpeed * 1.5f;

    static float Speed(PlayerState s) => new Vector2(s.Velocity.X, s.Velocity.Y).Length();

    static void Go(ref PlayerState s, SimConfig c, InputButtons b, float mx = 0f, float my = 1f, float yaw = 0f) =>
        s = Combat.StepPlayer(s, new PlayerInput(0, mx, my, yaw, b), c, out _);

    /// <summary>A Tactical (or <paramref name="cls"/>) sprinting straight ahead from rest for <paramref name="ticks"/> ticks.</summary>
    static PlayerState Ramped(SimConfig c, int ticks, int cls = Tactical)
    {
        var s = Fresh(c, cls);
        for (int k = 0; k < ticks; k++) Go(ref s, c, S);
        return s;
    }

    // ---------------------------------------------------------------- the curve

    [Fact]
    public void The_curve_is_a_quadratic_ease_out_from_1_to_1_5_over_60_ticks()
    {
        Assert.Equal(60, SprintRamp.MaxTicks(On));
        Assert.Equal(0, SprintRamp.MaxTicks(Off));
        Assert.Equal(1f, SprintRamp.Factor(On, 0));
        Assert.Equal(1.21875f, SprintRamp.Factor(On, 15), 5);   // 1 + 0.5 × (1 − 0.75²)
        Assert.Equal(1.375f, SprintRamp.Factor(On, 30), 5);
        Assert.Equal(1.46875f, SprintRamp.Factor(On, 45), 5);
        Assert.Equal(1.5f, SprintRamp.Factor(On, 60));
        Assert.Equal(1.5f, SprintRamp.Factor(On, 255));
        Assert.Equal(1f, SprintRamp.Factor(Off, 30));
        float last = 1f;
        for (int t = 1; t <= 60; t++) { float f = SprintRamp.Factor(On, t); Assert.True(f > last); last = f; }
        Assert.Equal(Top, SprintRamp.TopSpeed(On, Tactical), 4);
        Assert.Equal(0f, SprintRamp.TopSpeed(Off, Tactical));
        Assert.False((On with { SprintRamp = new SprintRampSpec(0.5f, 2f) }).SprintRamp!.Valid);
        Assert.False(SprintRamp.Active(On with { SprintRamp = new SprintRampSpec(1.5f, float.NaN) }));
    }

    [Fact]
    public void The_start_from_rest_is_todays_tick_for_tick_until_sprint_speed_and_the_top_is_reached_about_2_s_later()
    {
        var a = Fresh(On, Tactical);
        var b = Fresh(Off, Tactical);
        int started = -1;
        for (int k = 1; k <= 120; k++)
        {
            Go(ref a, On, S); Go(ref b, Off, S);
            if (a.SprintRampTicks == 0) Assert.Equal(b, a);   // the factor is exactly 1 until the counter runs: today's states bit for bit
            if (started < 0 && a.SprintRampTicks > 0) started = k;
            Assert.True(Speed(b) <= SprintSpeed + 1e-4f);
        }
        Assert.Equal(SprintSpeed, Speed(Ramped(Off, 6)), 3);   // today's start: sprint speed in 6 ticks (0.2 s)
        Assert.Equal(Speed(Ramped(Off, 6)), Speed(Ramped(On, 6)));
        Assert.InRange(started, 7, 8);
        var s = Ramped(On, started + 59);
        Assert.Equal(60, s.SprintRampTicks);
        Assert.Equal(Top, Speed(s), 1);
        s = Ramped(On, started + 66);
        Assert.Equal(Top, Speed(s), 3);
        Assert.Equal(60, s.SprintRampTicks);   // saturates
        Assert.InRange(Speed(Ramped(On, started + 15)), SprintSpeed * 1.15f, SprintSpeed * 1.25f);
    }

    // ---------------------------------------------------------------- resets

    static PlayerState Full(SimConfig c, int cls = Tactical) { var s = Ramped(c, 80, cls); Assert.Equal(60, s.SprintRampTicks); return s; }

    static void DropsAtOnce(PlayerState s, SimConfig c)
    {
        Assert.Equal(0, s.SprintRampTicks);
        Assert.True(Speed(s) < Top - 0.5f, $"speed {Speed(s)}");
    }

    [Fact]
    public void Letting_go_of_Sprint_or_W_or_aiming_resets_it()
    {
        var s = Full(On); Go(ref s, On, N); DropsAtOnce(s, On);
        s = Full(On); Go(ref s, On, S, my: 0f); Assert.Equal(0, s.SprintRampTicks);
        s = Full(On); Go(ref s, On, S | InputButtons.Aim); DropsAtOnce(s, On);
        s = Full(On); Go(ref s, On, S, my: -1f); Assert.Equal(0, s.SprintRampTicks);
        // and the ground rule sheds the extra speed within a few ticks
        s = Full(On); Go(ref s, On, InputButtons.None, my: 1f);
        Go(ref s, On, InputButtons.None, my: 1f); Go(ref s, On, InputButtons.None, my: 1f);
        Assert.True(Speed(s) <= SprintSpeed, $"speed {Speed(s)}");
    }

    [Fact]
    public void A_melee_attack_a_charge_an_evade_and_a_jump_pack_take_off_reset_it()
    {
        var s = Full(On); Go(ref s, On, S | InputButtons.Melee); Assert.True(s.MeleeStep > 0); Assert.Equal(0, s.SprintRampTicks);
        s = Full(On); Go(ref s, On, S | InputButtons.MeleeHeavy, my: 0f); Assert.True(s.MeleeStep > 0); Assert.Equal(0, s.SprintRampTicks);
        s = Full(Charger); Go(ref s, Charger, S | InputButtons.MeleeHeavy); Assert.NotEqual(RushPhase.None, s.Rush); Assert.Equal(0, s.SprintRampTicks);
        s = Full(On); Go(ref s, On, S | InputButtons.Jump); Assert.True(s.EvadeTicks > 0); Assert.Equal(0, s.SprintRampTicks);
        s = Full(On, AssaultBolt); Go(ref s, On, S | InputButtons.Jump); Assert.True(s.Jump != JumpPhase.None || s.EvadeTicks > 0); Assert.Equal(0, s.SprintRampTicks);
    }

    [Fact]
    public void A_reaction_death_and_respawn_reset_it()
    {
        var s = Full(On) with { Reaction = ReactionKind.Stagger, ReactionTicks = 10 };
        Go(ref s, On, S); Assert.Equal(0, s.SprintRampTicks);
        Assert.Equal(0, Combat.Killed(Full(On), On).SprintRampTicks);
        Assert.Equal(0, Combat.Respawned(Full(On), On).SprintRampTicks);
    }

    [Fact]
    public void A_grenade_throw_resets_it()
    {
        var s = Full(On);
        Go(ref s, On, S | InputButtons.Grenade);
        Assert.True(s.Throwing);
        Assert.Equal(0, s.SprintRampTicks);
    }

    [Fact]
    public void A_real_shot_resets_it_but_a_blocked_faithful_trigger_press_keeps_it()
    {
        var s = Full(On);
        Go(ref s, On, S | InputButtons.Fire);   // the faithful sprint blocks the trigger: nothing fires
        Assert.Equal(60, s.SprintRampTicks);
        Assert.True(Speed(s) > Top - 0.01f);
        s = Full(Extended);
        s = Combat.StepPlayer(s, new PlayerInput(0, 0f, 1f, 0f, S | InputButtons.Fire), Extended, out var e);   // Extended's sprint pull fires on the press
        Assert.True(e.Fired);
        Assert.Equal(0, s.SprintRampTicks);
    }

    [Fact]
    public void A_stop_against_something_resets_it_through_the_speed_gate()
    {
        var s = Full(On);
        s = s with { Velocity = new Vector3(0f, 2f, 0f) };   // a wall or a body took the speed
        Go(ref s, On, S);
        Assert.Equal(0, s.SprintRampTicks);
        s = Full(On) with { Velocity = new Vector3(0f, SprintStop.Threshold(On) + 0.01f, 0f) };
        Go(ref s, On, S);
        Assert.Equal(60, s.SprintRampTicks);   // still above the sprint gate: kept
    }

    [Fact]
    public void Only_a_sudden_flick_resets_it_gentle_turns_and_strafing_keep_it()
    {
        // a flick of 120 degrees in one tick: the wish points away from the momentum
        var s = Full(On);
        Go(ref s, On, S, yaw: MathF.PI * 2f / 3f);
        DropsAtOnce(s, On);
        // a 100 degree flick
        s = Full(On);
        Go(ref s, On, S, yaw: 100f * MathF.PI / 180f);
        Assert.Equal(0, s.SprintRampTicks);
        // an 80 degree flick: the body can still follow (under 90 degrees)
        s = Full(On);
        Go(ref s, On, S, yaw: 80f * MathF.PI / 180f);
        Assert.Equal(60, s.SprintRampTicks);
        // a steady 90 degrees per second turn for 4 s (a full circle): kept throughout
        s = Full(On);
        float yaw = 0f;
        for (int k = 0; k < 120; k++) { yaw += 3f * MathF.PI / 180f; Go(ref s, On, S, yaw: yaw); Assert.Equal(60, s.SprintRampTicks); }
        Assert.True(Speed(s) > Top - 0.5f);
        // A and D while sprinting
        s = Full(On);
        for (int k = 0; k < 30; k++) { Go(ref s, On, S, mx: k < 15 ? 1f : -1f); Assert.Equal(60, s.SprintRampTicks); }
        // U-turns: the fastest one that keeps the climb (the momentum swings round with the view) is the boundary of "the body cannot follow"
        Assert.True(UTurnResets(4));    // 45 degrees a tick (0.13 s): reset
        Assert.False(UTurnResets(UTurnKeptFrom));   // measured boundary (see UTurnKeptFrom)
        Assert.True(UTurnResets(UTurnKeptFrom - 1));
    }

    /// <summary>The fewest ticks a steady 180 degree turn at full ramp may take without a reset (measured with the synthetic body: sprint 10, top 15, acceleration cap 100 m/s²).</summary>
    const int UTurnKeptFrom = 10;   // 0.33 s; 9 ticks (0.3 s) and faster reset. The speed ratios match the install's body (9 / 13.5 m/s, cap 90), so the boundary is the same there

    static bool UTurnResets(int ticks)
    {
        var s = Full(On);
        float yaw = 0f;
        for (int k = 0; k < ticks; k++) { yaw += MathF.PI / ticks; Go(ref s, On, S, yaw: yaw); if (s.SprintRampTicks == 0) return true; }
        return false;
    }

    [Fact]
    public void A_curb_keeps_the_climb_and_a_real_drop_resets_it_on_landing()
    {
        // walked off a curb: in the air for a tick or two with the sprint held, the counter is kept (not raised)
        var s = Full(On) with { Position = new Vector3(0f, 0f, 0.3f), Grounded = false };
        Go(ref s, On, S);
        Assert.Equal(60, s.SprintRampTicks);
        s = Ramped(On, 20);
        int mid = s.SprintRampTicks;
        Assert.InRange(mid, 5, 59);
        s = s with { Position = s.Position + new Vector3(0f, 0f, 0.2f), Grounded = false };
        Go(ref s, On, S);
        Assert.Equal(mid, s.SprintRampTicks);
        // a real drop: falling, the horizontal speed is gone (the walk-off rule), so the landing resets it
        s = Full(On) with { Position = new Vector3(0f, 0f, 4f), Grounded = false, Velocity = new Vector3(0f, Top, -1f) };
        for (int k = 0; k < 40 && !s.Grounded; k++) Go(ref s, On, S);
        Assert.True(s.Grounded);
        Go(ref s, On, S);
        Assert.Equal(0, s.SprintRampTicks);
    }

    [Fact]
    public void A_reload_and_a_weapon_switch_keep_it()
    {
        var s = Full(On) with { Clip = 3 };
        Go(ref s, On, S | InputButtons.Reload);
        Assert.Equal(60, s.SprintRampTicks);
        s = Full(On);
        Go(ref s, On, S | InputButtons.Switch);
        Assert.Equal(60, s.SprintRampTicks);
    }

    // ---------------------------------------------------------------- modes, switch, hash

    [Fact]
    public void Musou_Mode_alone_has_no_ramp_and_Warfront_has_it()
    {
        Assert.True(SprintRamp.Active(On));
        Assert.True(SprintRamp.Active(On with { Extras = ContentExtras.All }));
        Assert.True(SprintRamp.Active(On with { Extras = ContentExtras.Orks }));
        Assert.True(SprintRamp.Active(On with { Extras = ContentProfiles.WarfrontProfile }));
        Assert.False(SprintRamp.Active(On with { Extras = ContentExtras.Musou }));
        Assert.False(SprintRamp.Active(On with { Extras = ContentExtras.Musou | ContentExtras.Orks }));
        var musou = On with { Extras = ContentExtras.Musou };
        var s = Ramped(musou, 90);
        Assert.Equal(0, s.SprintRampTicks);
        Assert.Equal(SprintSpeed, Speed(s), 3);
    }

    [Fact]
    public void The_restore_switch_is_todays_sprint_bit_for_bit_over_a_scripted_run()
    {
        // Off (null spec) against a config carrying the spec under Musou Mode alone (inactive): the same states, the same hash as without a spec.
        var inactive = On with { Extras = ContentExtras.Musou };
        var plainMusou = Off with { Extras = ContentExtras.Musou };
        var a = Fresh(Off, Tactical); var b = Fresh(plainMusou, Tactical); var c = Fresh(inactive, Tactical);
        float yaw = 0f;
        for (int k = 0; k < 150; k++)
        {
            var buttons = k % 50 < 40 ? S : N;
            if (k == 70) yaw += 2f;   // a flick
            yaw += 0.02f;
            Go(ref a, Off, buttons, mx: k % 30 < 5 ? 1f : 0f, yaw: yaw);
            Go(ref b, plainMusou, buttons, mx: k % 30 < 5 ? 1f : 0f, yaw: yaw);
            Go(ref c, inactive, buttons, mx: k % 30 < 5 ? 1f : 0f, yaw: yaw);
            Assert.Equal(0, a.SprintRampTicks);
            Assert.True(Speed(a) <= SprintSpeed + 1e-4f);
            Assert.Equal(b, c);
        }
        Assert.Equal(plainMusou.Hash(), inactive.Hash());
        Assert.Equal(new SimConfig().Hash(), (new SimConfig() with { SprintRamp = null }).Hash());
    }

    [Fact]
    public void The_config_hash_moves_only_while_the_ramp_is_active()
    {
        Assert.NotEqual(Off.Hash(), On.Hash());
        Assert.NotEqual(On.Hash(), (On with { SprintRamp = new SprintRampSpec(1.4f, 2f) }).Hash());
        Assert.NotEqual(On.Hash(), (On with { SprintRamp = new SprintRampSpec(1.5f, 1.5f) }).Hash());
        var warfront = Off with { Extras = ContentProfiles.WarfrontProfile };
        Assert.NotEqual(warfront.Hash(), (warfront with { SprintRamp = SprintRampSpec.Owner }).Hash());
        var musou = Off with { Extras = ContentExtras.Musou };
        Assert.Equal(musou.Hash(), (musou with { SprintRamp = SprintRampSpec.Owner }).Hash());
    }

    [Fact]
    public void Warfront_ramps_like_Classic()
    {
        var warfront = On with { Extras = ContentProfiles.WarfrontProfile };
        var s = Ramped(warfront, 90);
        Assert.Equal(60, s.SprintRampTicks);
        Assert.Equal(Top, Speed(s), 2);
    }

    // ---------------------------------------------------------------- review follow-ups (Fable High, 2026-12-13)

    [Fact]
    public void A_diagonal_sprint_ramps_from_rest_as_a_straight_one_does()
    {
        // S2: W + D from rest tops out below the straight sprint speed; the start gate follows the stick's own sprint wish
        foreach (float mx in new[] { 1f, -1f })
        {
            var s = Fresh(On, Tactical);
            var off = Fresh(Off, Tactical);
            for (int k = 0; k < 90; k++) { Go(ref s, On, S, mx: mx); Go(ref off, Off, S, mx: mx); }
            Assert.Equal(60, s.SprintRampTicks);
            Assert.True(Speed(s) > Speed(off) + 1f, $"ramped {Speed(s)} vs today {Speed(off)}");
            Assert.True(SprintRamp.Travel(new PlayerInput(0, mx, 1f, 0f, S), On).Length() < SprintSpeed);   // the diagonal's wish is below the straight gate
        }
        // and it keeps climbing when a strafe key comes and goes after the start
        var t = Fresh(On, Tactical);
        for (int k = 0; k < 20; k++) Go(ref t, On, S);
        int before = t.SprintRampTicks;
        Assert.True(before > 0);
        for (int k = 0; k < 20; k++) Go(ref t, On, S, mx: k % 10 < 5 ? 1f : -1f);
        Assert.Equal(before + 20, t.SprintRampTicks);
        // a pure sideways sprint press (no W) never sprints, so it never ramps
        var side = Fresh(On, Tactical);
        for (int k = 0; k < 60; k++) Go(ref side, On, S, mx: 1f, my: 0f);
        Assert.Equal(0, side.SprintRampTicks);
    }

    [Fact]
    public void A_body_with_its_own_sprint_rules_never_ramps()
    {
        // S1: the Warfront Dreadnought's body (BodySpec.NoSprintRamp); here a synthetic body with the marines' speeds
        var body = BodySpec.Of(On, "own-sprint") with { NoSprintRamp = true };
        var cfg = On with { Bodies = [body], Classes = [.. On.Classes.Select((cl, i) => i == Tactical ? cl with { Body = 0 } : cl)] };
        var s = Ramped(cfg, 90);
        Assert.Equal(0, s.SprintRampTicks);
        Assert.Equal(SprintSpeed, Speed(s), 3);
        Assert.Equal(0f, SprintRamp.TopSpeed(cfg, Tactical));
        Assert.True(SprintRamp.LeftOut(cfg, Tactical));
        Assert.False(SprintRamp.LeftOut(cfg, AssaultBolt));
        Assert.Equal(60, Ramped(cfg, 90, AssaultBolt).SprintRampTicks);   // the other classes still ramp
        // hashed only in the ramp's block: the flag moves an active config's hash, not Musou Mode's
        var plain = cfg with { Bodies = [body with { NoSprintRamp = false }] };
        Assert.NotEqual(plain.Hash(), cfg.Hash());
        Assert.Equal((plain with { Extras = ContentExtras.Musou }).Hash(), (cfg with { Extras = ContentExtras.Musou }).Hash());
        // and in Warfront too
        var warfront = cfg with { Extras = ContentProfiles.WarfrontProfile };
        Assert.Equal(0, Ramped(warfront, 90).SprintRampTicks);
    }

    [Fact]
    public void A_stim_use_and_a_vent_keep_it()
    {
        var stims = new ThrownSpec("test_stims", 1, -1, 6f, 0f, ThrownSpec.NoProjectile) { Stim = new StimSpec(5f, 0.3f, 0.9f) };
        var withStims = On with { Thrown = [stims] };
        var s = Full(withStims);
        Go(ref s, withStims, S | InputButtons.Grenade);
        Assert.True(s.Throwing);
        Assert.Equal(60, s.SprintRampTicks);
        for (int k = 0; k < 10; k++) Go(ref s, withStims, S);
        Assert.Equal(60, s.SprintRampTicks);
        // a vent (plasma pistol with a vent, heat built) started by Reload in the sprint
        var vent = new VentSpec([new(0.25f, 10f), new(0.5f, 20f), new(1f, 40f)], 0.5f, 0.01f, 0.5f);
        var venting = On with { Weapons = [.. On.Weapons.Select((w, i) => i == 1 ? w with { Vent = vent } : w)] };
        var v = Full(venting, AssaultPlasma) with { Heat = 50f };
        Go(ref v, venting, S | InputButtons.Reload);
        Assert.True(v.Venting);
        Assert.Equal(60, v.SprintRampTicks);
    }

    [Fact]
    public void The_own_record_carries_the_counter_and_slim_records_do_not()
    {
        foreach (int ticks in new[] { 0, 1, 60, 61, 200, 255 })
        {
            var me = new PlayerState(3, Vector3.One, Vector3.Zero, 0f, true) { Alive = true, SprintRampTicks = ticks };
            var other = new PlayerState(4, Vector3.UnitX, Vector3.Zero, 0f, true) { Alive = true, SprintRampTicks = ticks };
            var back = Assert.IsType<SmNet.Snapshot>(SmNet.Protocol.Read(SmNet.Protocol.Write(new SmNet.Snapshot(9, 1, 1, [me, other], Self: 3))));
            Assert.Equal(ticks, back.Players.Single(p => p.PlayerId == 3).SprintRampTicks);
            Assert.Equal(0, back.Players.Single(p => p.PlayerId == 4).SprintRampTicks);
        }
        Assert.Equal(181, SmNet.Protocol.FullRecordBytes);
        Assert.True(SmNet.Protocol.MaxSnapshotBytes <= SmNet.Protocol.SnapshotBudget);
    }
}

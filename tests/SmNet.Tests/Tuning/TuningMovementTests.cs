using System.Numerics;
using SmContent;
using SmFormats.Baf;
using SmFormats.Obpk;
using SmNet;
using SmServer;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M3c (plan m3-architect.md section 2 "M3c Movement &amp; jump pack"): the Movement &amp; jump pack tab. The general rows (speeds, ground, fall, sprint, action and weapon timings),
/// the jump packs' rows (fuel as Classic plays it, recharge, gravities, flight, landing blasts, Advanced times) and the evades' rows. Evidence EMPTY (defaults equal the old constant, nothing
/// hashes differently), APPLY (each row reaches the field the simulation reads, at its timing class), the wire refusals, the linked pack edit, the SM1 data marker of the speeds on a synthetic
/// loader run, and PRED (a movement and a jump-pack edit, then the sync: no reconcile after the first round trip). No original values: every number here is made up.
/// </summary>
public class TuningMovementTests(ITestOutputHelper output)
{
    const ushort G = TuneEntry.GlobalTarget;
    const byte B = TuneEntry.BaseVariant;
    static TuneRow Row(string key) => TuneCatalog.Default.Find(key) ?? throw new ArgumentException(key);
    static TuneEntry At(string key, ushort target, float value, byte variant = B) => new(Row(key).Id, target, variant, value);
    static TuningResult Apply(SimConfig c, params TuneEntry[] entries) => TuningApply.Resolve(c, TuningSet.FromEntries(entries));

    /// <summary>A Loyalist pack whose Classic fuel is the data's capacity (the owner's larger one in <see cref="JumpPackSpec.MaxPower"/>), with a perk copy that changes the recharge only.</summary>
    static readonly JumpPackSpec Loyalist = JumpPackTests.Pack with
    {
        Name = "sm_mp_abil_jumppack", MaxPower = 300f, DataMaxPower = 100f, AirSpeed = 8f, AirAcceleration = 15f,
        Variants = [new(["perk_recharge"], JumpPackTests.Pack with { Name = "sm_mp_abil_jumppack", MaxPower = 300f, DataMaxPower = 100f, RechargeRate = 15f })],
    };
    /// <summary>Its Chaos twin, without a data capacity (the fuel row edits <see cref="JumpPackSpec.MaxPower"/> there).</summary>
    static readonly JumpPackSpec Chaos = JumpPackTests.Pack with { Name = "csm_mp_abil_jumppack", Landings = [JumpPackTests.Pack.Landings[0]] };

    static readonly SimConfig Packs = JumpPackTests.Config with
    {
        JumpPacks = [Loyalist, Chaos],
        Classes = [JumpPackTests.Config.Classes[0], JumpPackTests.Config.Classes[1] with { JumpPack = 1, Evade = 0 }],
        Evades = [EvadeTests.Roll with { Name = "sm_mp_core_abil_evade", TargetableModeTime = 0.3f }, EvadeTests.Roll with { Name = "csm_mp_core_abil_evade" }],
    };

    // ---------------------------------------------------------------- EMPTY

    [Fact]
    public void The_ledge_charge_gravity_default_equals_the_old_constant_and_nothing_hashes_differently()
    {
        Assert.Equal(2f, LedgeChargeAir.DefaultGravity);
        Assert.Equal(LedgeChargeAir.DefaultGravity, TuneMovementConstants.Default.LedgeChargeAirGravity);
        Assert.Equal(new SimConfig().Hash(), (new SimConfig() with { Tunables = new TuneConstants { Movement = new TuneMovementConstants() } }).Hash());
        Assert.NotEqual(new SimConfig().Hash(), (new SimConfig() with { Tunables = new TuneConstants { Movement = new TuneMovementConstants { LedgeChargeAirGravity = 3f } } }).Hash());
        // the rows read the config's own values: an empty set changes nothing
        Assert.Same(Packs, TuningApply.Apply(Packs, TuningSet.Empty));
        Assert.Equal(2f, Row("movement/fall_ledge_charge_gravity").Get(Packs, G, B));
    }

    [Fact]
    public void Every_movement_row_is_in_its_id_range_on_the_movement_tab_and_reads_the_config()
    {
        var rows = TuneCatalog.Default.Rows.Where(r => r.Id >= TuneCatalog.MovementFirstId && r.Id < 1200).ToList();
        Assert.True(rows.Count >= 40, $"{rows.Count} movement rows");
        Assert.All(rows, r => Assert.Equal(TuneTab.Movement, r.Tab));
        Assert.All(rows, r => Assert.False(r.ReadOnly));
        var c = Packs with { SprintRamp = SprintRampSpec.Owner };
        foreach (var r in rows)
        {
            if (!r.IsList) { Assert.True(float.IsFinite(r.Get(c, G, B)), r.Key); continue; }
            var names = r.TargetNames!(c);
            for (int t = 0; t < names.Count; t++) if (r.Applies(c, t)) Assert.True(float.IsFinite(r.Get(c, t, B)), $"{r.Key} {names[t]}");
        }
        Assert.Equal(["sm_mp_abil_jumppack", "csm_mp_abil_jumppack"], Row("jumppack/{target}/fuel_capacity").TargetNames!(Packs));
        Assert.Equal(["sm_mp_core_abil_evade", "csm_mp_core_abil_evade"], Row("evade/{target}/cooldown_interval").TargetNames!(Packs));
    }

    // ---------------------------------------------------------------- APPLY: the general rows

    [Theory]
    [InlineData("movement/speed_run", 7f)]
    [InlineData("movement/speed_strafe", 6f)]
    [InlineData("movement/speed_back", 4f)]
    [InlineData("movement/speed_sprint", 11f)]
    [InlineData("movement/speed_aim_run", 3.5f)]
    [InlineData("movement/speed_aim_strafe", 2.5f)]
    [InlineData("movement/speed_aim_back", 1.5f)]
    [InlineData("movement/ground_time_to_top", 0.3f)]
    [InlineData("movement/ground_acceleration_cap", 60f)]
    [InlineData("movement/fall_gravity", 25f)]
    [InlineData("movement/fall_max_speed", 40f)]
    [InlineData("movement/fall_ledge_charge_gravity", 3f)]
    [InlineData("movement/sprint_stop_time", 0.5f)]
    [InlineData("movement/action_lock_scale", 0.8f)]
    [InlineData("movement/action_input_buffer", 0.2f)]
    [InlineData("movement/weapon_switch_time", 0.3f)]
    [InlineData("movement/weapon_ready_hold", 4f)]
    public void A_general_row_sets_the_field_the_simulation_reads(string key, float value)
    {
        var r = Apply(Packs, At(key, G, value));
        Assert.Empty(r.Refused);
        Assert.Equal(value, Row(key).Get(r.Config, G, B));
        Assert.NotEqual(value, Row(key).Get(Packs, G, B));
    }

    [Fact]
    public void The_general_rows_reach_their_fields()
    {
        var c = Apply(Packs, At("movement/speed_run", G, 7f), At("movement/speed_sprint", G, 11f), At("movement/fall_gravity", G, 25f), At("movement/fall_ledge_charge_gravity", G, 3f),
            At("movement/action_input_buffer", G, 0.2f), At("movement/weapon_ready_hold", G, 4f)).Config;
        Assert.Equal((7f, 11f, 25f, 3f), (c.RunSpeed, c.SprintSpeed, c.Gravity, c.Tunables.Movement.LedgeChargeAirGravity));
        Assert.Equal((6, 120), (c.InputBufferTicks, c.ReadyHoldTicks));
    }

    [Fact]
    public void A_sprint_speed_edit_moves_the_player_on_the_next_tick()
    {
        float Top(SimConfig c)
        {
            var s = new PlayerState(1, Vector3.Zero, Vector3.Zero, 0, true);
            for (int i = 0; i < 60; i++) s = Movement.Step(s, new PlayerInput((uint)i, 0, 1, 0, InputButtons.Sprint), c);
            return new Vector2(s.Velocity.X, s.Velocity.Y).Length();
        }
        var tuned = Apply(new SimConfig(), At("movement/speed_sprint", G, 11f)).Config;
        Assert.Equal(new SimConfig().SprintSpeed, Top(new SimConfig()), 3);
        Assert.Equal(11f, Top(tuned), 3);
    }

    [Fact]
    public void The_ledge_charge_gravity_row_is_what_the_rush_falls_under()
    {
        var rushing = new PlayerState(1, Vector3.Zero, Vector3.Zero, 0, false) { Rush = RushPhase.Rush };
        Assert.Equal(2f, LedgeChargeAir.GravityScale(rushing, Packs));
        var c = Apply(Packs, At("movement/fall_ledge_charge_gravity", G, 3f)).Config;
        Assert.Equal(3f, LedgeChargeAir.GravityScale(rushing, c));
        Assert.Equal(1f, LedgeChargeAir.GravityScale(rushing with { Rush = RushPhase.None }, c));
        Assert.Equal(1f, LedgeChargeAir.GravityScale(rushing, c with { LedgeChargeHalfAir = false }));   // the restore switch still wins
        Assert.Equal(TuneRefusal.OutOfRange, Apply(Packs, At("movement/fall_ledge_charge_gravity", G, 0.5f)).Refused.Single().Reason);   // a scale below 1 is not this rule
    }

    [Fact]
    public void The_sprint_ramp_rows_exist_only_with_a_ramp_and_set_it()
    {
        var top = Row("movement/sprint_ramp_top");
        Assert.Equal(TuneRefusal.NotLoaded, Apply(Packs, At("movement/sprint_ramp_top", G, 1.3f)).Refused.Single().Reason);
        var ramped = Packs with { SprintRamp = SprintRampSpec.Owner };
        var c = Apply(ramped, At("movement/sprint_ramp_top", G, 1.3f), At("movement/sprint_ramp_seconds", G, 1f)).Config;
        Assert.Equal(new SprintRampSpec(1.3f, 1f), c.SprintRamp);
        Assert.Equal(30, SprintRamp.MaxTicks(c));
        Assert.Equal(1.3f, SprintRamp.Factor(c, 30), 4);
        Assert.Equal(TuneRefusal.OutOfRange, Apply(ramped, At("movement/sprint_ramp_top", G, 0.9f)).Refused.Single().Reason);   // below 1 the ramp is not valid
        Assert.False(top.Loaded!(Packs));
        Assert.True(top.Loaded!(ramped));
    }

    [Fact]
    public void Wire_limits_refuse_the_values_the_own_record_cannot_carry()
    {
        var ramped = Packs with { SprintRamp = SprintRampSpec.Owner };
        // input buffer: at most InputBuffer.MaxTicks (15) ticks; 0.5 s is 15 at 30 Hz
        Assert.Empty(Apply(Packs, At("movement/action_input_buffer", G, 0.5f)).Refused);
        Assert.Equal(TuneRefusal.Relational, Apply(Packs, At("movement/action_input_buffer", G, 0.6f)).Refused.Single().Reason);
        // ready hold: a u16 of ticks
        Assert.Empty(Apply(Packs, At("movement/weapon_ready_hold", G, 2000f)).Refused);
        Assert.Equal(TuneRefusal.Relational, Apply(Packs, At("movement/weapon_ready_hold", G, 2200f)).Refused.Single().Reason);
        // sprint ramp: one byte of ticks
        Assert.Empty(Apply(ramped, At("movement/sprint_ramp_seconds", G, 8.5f)).Refused);
        Assert.Equal(TuneRefusal.Relational, Apply(ramped, At("movement/sprint_ramp_seconds", G, 8.6f)).Refused.Single().Reason);
        // evade cooldown: one byte of ticks
        Assert.Empty(Apply(Packs, At("evade/{target}/cooldown_interval", 0, 8.5f)).Refused);
        Assert.Equal(TuneRefusal.Relational, Apply(Packs, At("evade/{target}/cooldown_interval", 0, 8.6f)).Refused.Single().Reason);
    }

    // ---------------------------------------------------------------- APPLY: jump packs

    [Fact]
    public void The_fuel_row_edits_the_capacity_classic_plays_and_fills_it_at_the_next_spawn()
    {
        var fuel = Row("jumppack/{target}/fuel_capacity");
        Assert.Equal(TuneTiming.NextSpawn, fuel.Timing);
        Assert.Equal(100f, fuel.Get(Packs, 0, B));   // the data's capacity, not the owner's 300 in MaxPower
        Assert.Equal(100f, Loadouts.JumpPack(Packs, 0)!.MaxPower);
        Assert.Equal(100f, fuel.Get(Packs, 1, B));   // the Chaos pack has no data capacity: its MaxPower
        var c = Apply(Packs, At("jumppack/{target}/fuel_capacity", 0, 140f), At("jumppack/{target}/fuel_capacity", 1, 120f)).Config;
        Assert.Equal((140f, 300f), (c.JumpPacks[0].DataMaxPower, c.JumpPacks[0].MaxPower));
        Assert.Equal(120f, c.JumpPacks[1].MaxPower);
        Assert.Equal(140f, Loadouts.JumpPack(c, 0)!.MaxPower);
        // the perk copy changed the recharge only: it follows the fuel edit
        Assert.Equal(140f, c.JumpPacks[0].Variants[0].Spec.DataMaxPower);
        // a player alive keeps the power he has; the next life starts full at the new capacity
        var alive = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0 }, Packs);
        Assert.Equal(100f, alive.JumpPower);
        Assert.Equal(140f, Combat.Respawned(alive, c).JumpPower);
    }

    [Fact]
    public void The_fuel_row_at_its_minimum_plays_that_fuel_and_zero_is_refused()
    {
        // M3 review P2: 0 written to DataMaxPower would read as "no data capacity" and play the owner's 300
        var fuel = Row("jumppack/{target}/fuel_capacity");
        Assert.True(fuel.Min > 0f);
        var r = Apply(Packs, At("jumppack/{target}/fuel_capacity", 0, fuel.Min));
        Assert.Empty(r.Refused);
        Assert.Equal(fuel.Min, Loadouts.JumpPack(r.Config, 0)!.MaxPower);
        Assert.Equal(fuel.Min, fuel.Get(r.Config, 0, B));
        Assert.NotEqual(TuneRefusal.None, TuningApply.Check(Packs, At("jumppack/{target}/fuel_capacity", 0, 0f)));
    }

    [Theory]
    [InlineData("jumppack/{target}/fuel_recharge", 12f)]
    [InlineData("jumppack/{target}/gravity_jumping", 25f)]
    [InlineData("jumppack/{target}/gravity_hang", 10f)]
    [InlineData("jumppack/{target}/gravity_falling", 35f)]
    [InlineData("jumppack/{target}/flight_forward_speed", 18f)]
    [InlineData("jumppack/{target}/flight_move_gain", 0.05f)]
    [InlineData("jumppack/{target}/flight_drift_gain", 0.02f)]
    [InlineData("jumppack/{target}/flight_air_speed", 10f)]
    [InlineData("jumppack/{target}/flight_air_acceleration", 20f)]
    [InlineData("jumppack/{target}/landing_1_radius", 5f)]
    [InlineData("jumppack/{target}/landing_1_damage", 9f)]
    [InlineData("jumppack/{target}/landing_2_armour_damage", 7f)]
    [InlineData("jumppack/{target}/takeoff_delay", 0.25f)]
    [InlineData("jumppack/{target}/hang_time", 0.7f)]
    public void A_pack_row_sets_the_loyalist_pack_and_leaves_the_chaos_pack(string key, float value)
    {
        var r = Apply(Packs, At(key, 0, value));
        Assert.Empty(r.Refused);
        Assert.Equal(value, Row(key).Get(r.Config, 0, B));
        Assert.Equal(Chaos, r.Config.JumpPacks[1]);
    }

    [Fact]
    public void The_pack_rows_reach_the_jump_pack_fields()
    {
        var c = Apply(Packs, At("jumppack/{target}/gravity_jumping", 0, 25f), At("jumppack/{target}/flight_forward_speed", 0, 18f), At("jumppack/{target}/landing_2_radius", 0, 6f),
            At("jumppack/{target}/landing_2_damage", 0, 30f), At("jumppack/{target}/takeoff_delay", 0, 0.25f)).Config;
        var p = c.JumpPacks[0];
        Assert.Equal((25f, 18f, 0.25f), (p.JumpingGravity, p.ForwardSpeed, p.TakeOffDelay));
        Assert.Equal((6f, 30f), (p.Landings[1].Blast.Radius, p.Landings[1].Blast.Damage.Damage));
        Assert.Equal(15f, p.Landings[1].MinDrop);
        Assert.True(Row("jumppack/{target}/takeoff_delay").Advanced);
        Assert.True(Row("jumppack/{target}/hang_time").Advanced);
    }

    [Fact]
    public void A_landing_row_is_listed_only_for_a_pack_with_that_landing_and_optional_rules_only_when_on()
    {
        Assert.True(Row("jumppack/{target}/landing_2_radius").Applies(Packs, 0));
        Assert.False(Row("jumppack/{target}/landing_2_radius").Applies(Packs, 1));   // the Chaos pack here has one landing
        Assert.False(Row("jumppack/{target}/landing_3_radius").Applies(Packs, 0));
        Assert.Equal(TuneRefusal.UnknownTarget, Apply(Packs, At("jumppack/{target}/landing_2_radius", 1, 5f)).Refused.Single().Reason);
        Assert.False(Row("jumppack/{target}/release_cut_delay").Applies(Packs, 0));   // no release cut on the synthetic pack
        Assert.False(Row("jumppack/{target}/hang_small_time").Applies(Packs, 0));
        var tiered = Packs with { JumpPacks = [Loyalist with { ReleaseCut = true, SmallHangTime = 0.3f }, Chaos] };
        Assert.True(Row("jumppack/{target}/release_cut_delay").Applies(tiered, 0));
        Assert.True(Row("jumppack/{target}/hang_small_time").Applies(tiered, 0));
        Assert.True(Row("jumppack/{target}/hang_small_floor").Applies(tiered, 0));
    }

    [Fact]
    public void A_linked_pack_edit_reaches_the_chaos_pack()
    {
        var names = Row("jumppack/{target}/gravity_falling").TargetNames!(Packs);
        var linked = TuneTwins.Linked(At("jumppack/{target}/gravity_falling", 0, 40f), names);
        Assert.Equal([0, 1], linked.Select(e => (int)e.Target));
        var c = TuningApply.Apply(Packs, TuningSet.FromEntries(linked));
        Assert.Equal((40f, 40f), (c.JumpPacks[0].FallingGravity, c.JumpPacks[1].FallingGravity));
        // the evades are twins too
        Assert.Equal(2, TuneTwins.Of(Row("evade/{target}/cooldown_interval").TargetNames!(Packs), 0).Count);
    }

    [Fact]
    public void A_recharge_edit_keeps_the_perk_copys_own_recharge()
    {
        var c = Apply(Packs, At("jumppack/{target}/fuel_recharge", 0, 12f)).Config;
        Assert.Equal(12f, c.JumpPacks[0].RechargeRate);
        Assert.Equal(15f, c.JumpPacks[0].Variants[0].Spec.RechargeRate);
        Assert.Equal(["perk_recharge"], Row("jumppack/{target}/fuel_recharge").VariantNames!(Packs, 0));
    }

    // ---------------------------------------------------------------- APPLY: evades

    [Fact]
    public void The_evade_rows_set_the_cooldown_the_wall_angle_and_the_hyper_armour()
    {
        var c = Apply(Packs, At("evade/{target}/cooldown_interval", 0, 1.2f), At("evade/{target}/wall_hit_angle", 0, 40f), At("evade/{target}/hyper_targetable", 0, 0.5f),
            At("evade/{target}/hyper_collision", 0, 0.2f)).Config;
        var e = c.Evades[0];
        Assert.Equal((1.2f, 40f, 0.5f, 0.2f), (e.MinInterval, e.WallHitAngle, e.TargetableModeTime, e.CollisionModeTime));
        Assert.Equal(36, Evade.LockTicks(e, c));
        Assert.Equal(Packs.Evades[1], c.Evades[1]);
        Assert.Equal(TuneTiming.NextAction, Row("evade/{target}/cooldown_interval").Timing);
        Assert.Equal(TuneRefusal.UnknownTarget, Apply(Packs, At("evade/{target}/cooldown_interval", 2, 1f)).Refused.Single().Reason);
    }

    // ---------------------------------------------------------------- the SM1 data marker of the speeds

    [Fact]
    public void The_speed_rows_mark_the_sm1_value_where_the_owners_scale_changed_it()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sm-tuning-m3c-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "data", "packages"));
        try
        {
            var blueprint = SyntheticBafWriter.PlayerBlueprint(6.5f, 6f, 4.5f, 10f, 3.6f, 0.2f, 100f);
            File.WriteAllBytes(Path.Combine(dir, "data", "packages", "ebps.oppc"), SyntheticObpkWriter.Build(
                [new("attr_pc", GameplayTuning.MarineBlueprint, blueprint), new("attr_pc", GameplayTuning.ChaosBlueprint, blueprint)]));
            var owner = GameplayTuning.Load(dir).Config;
            var run = Row("movement/speed_run");
            Assert.Equal(6.5f * MovementScale.OwnerFactor, run.Get(owner, G, B));
            Assert.True(run.DataDiffers(owner, G, B));
            Assert.Equal(6.5f, run.DataValue(owner, G, B));
            Assert.Equal(10f, Row("movement/speed_sprint").DataValue(owner, G, B));
            Assert.Equal(100f, Row("movement/ground_acceleration_cap").DataValue(owner, G, B));
            Assert.False(Row("movement/ground_time_to_top").DataDiffers(owner, G, B));   // not scaled
            // an edit keeps the SM1 marker (the data value is the install's, not the config's)
            var edited = TuningApply.Apply(owner, TuningSet.FromEntries([At("movement/speed_run", G, 7f)]));
            Assert.Equal(6.5f, run.DataValue(edited, G, B));
            // the data's speeds (no owner scale): no marker
            var data = GameplayTuning.Load(dir, ownerFeel: false).Config;
            Assert.False(run.DataDiffers(data, G, B));
            Assert.Equal(owner, owner with { DataValues = TuneDataValues.None });   // never makes two configs differ
            Assert.Equal(owner.Hash(), (owner with { DataValues = TuneDataValues.None }).Hash());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void The_pack_rows_mark_the_sm1_flight_speed()
    {
        var data = Packs;
        var built = MovementScale.Apply(Packs, MovementScale.OwnerFactor);
        var c = built with { DataValues = TuneDataValues.None.WithMovement(data, built) };
        var forward = Row("jumppack/{target}/flight_forward_speed");
        Assert.True(forward.DataDiffers(c, 0, B));
        Assert.Equal(Loyalist.ForwardSpeed, forward.DataValue(c, 0, B));
        Assert.False(Row("jumppack/{target}/gravity_jumping").DataDiffers(c, 0, B));
        Assert.Same(TuneDataValues.None, TuneDataValues.None.WithMovement(null, built));
    }

    // ---------------------------------------------------------------- PRED

    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);

    static readonly SimConfig Flyer = JumpPackTests.Config with { Classes = [JumpPackTests.Config.Classes[0]], JumpPacks = [Loyalist with { RechargeRate = 100f, HangTime = 0.1f }] };

    /// <summary>Forward, sprinting, a slow turn; Jump held 3 ticks every 50 (a short pack flight each time).</summary>
    static PlayerInput Script(int client, uint tick) =>
        new(tick, 0f, 1f, MathF.Sin(tick * 0.01f) * 0.5f, InputButtons.Sprint | (tick % 50 < 3 ? InputButtons.Jump : InputButtons.None));

    (Harness H, float Max) Run(bool syncClient)
    {
        var options = new ServerOptions { DevTools = new DevToolsSetup(System.Net.IPAddress.Loopback, null) };
        var h = new Harness(Link, seed: 29, 0, Flyer, options);
        var client = h.AddClient(nonce: 741);
        var editor = h.AddClient(nonce: 742);
        h.Run(TimeSpan.FromSeconds(2.0), Script);
        TuneEntry[] entries = [At("movement/speed_sprint", G, 11f), At("jumppack/{target}/gravity_jumping", 0, 28f)];
        if (syncClient) editor.SendTuneEdit(DevTuneOp.Apply, entries);
        else h.Server.SetTuning(TuningSet.FromEntries(entries));
        void Hold()
        {
            if (!syncClient && !client.LiveTuning.IsEmpty)
                typeof(GameClient).GetMethod("PlayTuning", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(client, [TuningSet.Empty]);
        }
        h.Run(TimeSpan.FromMilliseconds(300), Script, Hold);
        Assert.Equal((11f, 28f), (h.Server.World.Config.SprintSpeed, h.Server.World.Config.JumpPacks[0].JumpingGravity));
        if (syncClient) Assert.True(client.TuneInSync && client.LiveTuning == h.Server.LiveTuning);
        int from = client.CorrectionErrors.Count;
        int jumps = 0;
        var last = JumpPhase.None;
        h.Run(TimeSpan.FromSeconds(4.0), Script, () =>
        {
            Hold();
            var phase = h.Server.World.Players[client.PlayerId].Jump;
            if (phase == JumpPhase.Ascent && last != JumpPhase.Ascent) jumps++;
            last = phase;
        });
        var after = client.CorrectionErrors.Skip(from).ToList();
        output.WriteLine($"sync {syncClient}: {after.Count} snapshots after the first round trip, {jumps} jumps, max reconcile {after.DefaultIfEmpty().Max():F5} m");
        Assert.True(jumps >= 2, $"{jumps} jumps");
        return (h, after.DefaultIfEmpty().Max());
    }

    [Fact]
    public void After_the_first_round_trip_a_movement_and_a_jump_pack_edit_need_no_prediction_correction()
    {
        var (h, max) = Run(syncClient: true);
        Assert.True(h.Clients[0].CorrectionErrors.Count > 100);
        Assert.True(max < 1e-4f, $"max reconcile distance {max} m after the sync");
    }

    [Fact]
    public void The_control_a_client_kept_off_the_movement_set_is_corrected()
    {
        var (_, max) = Run(syncClient: false);
        Assert.True(max > 1e-3f, $"max reconcile distance {max} m: the edits should move the player");
    }
}

using System.Runtime.CompilerServices;

namespace SmSim;

/// <summary>
/// tuning-panel M3c (plan m3-architect.md section 2 "M3c Movement &amp; jump pack"): the Movement &amp; jump pack tab. Three kinds of rows (ids 1000..1199):
/// <list type="bullet">
/// <item>General ("All movement", global <c>movement/...</c>): the ground speeds a class without a body of its own plays (<see cref="SimConfig.For"/>; the Ork's body keeps its own), the ground
/// acceleration, gravity and the fastest fall, the ledge-charge gravity (<see cref="TuneMovementConstants.LedgeChargeAirGravity"/>), the sprint stop and the sprint ramp (listed only when the config has a
/// ramp, <see cref="TuneRow.Loaded"/>), the action lock scale, the input buffer, the weapon switch and the ready hold.</item>
/// <item>Jump packs (<c>jumppack/{target}/...</c> over <see cref="SimConfig.JumpPacks"/>): fuel as Classic PvP plays it (the data's capacity, <see cref="JumpPackSpec.DataMaxPower"/>, where the loader
/// recorded one: <c>Loadouts.JumpPack</c>), recharge, the three gravities, the flight's speeds and gains, the release cut, the small jump's hang floor, the landing blasts by drop (lowest drop first) and,
/// behind Advanced, the take-off delay and the hang times. A perk's copy follows a base edit unless the perk changed that field (<see cref="TuneCarry"/>).</item>
/// <item>Evades (<c>evade/{target}/...</c> over <see cref="SimConfig.Evades"/>): the cooldown, the wall-hit angle and the two hyper-armour windows.</item>
/// </list>
/// Not offered: the walk speed (recorded, not simulated) and <see cref="SimConfig.MoveSpeedScale"/> (a record of what the loader did), the capsule and slope (baked into collision), the jump pack's land
/// locks and the evade's <see cref="EvadeSpec.ToJumpAt"/> (branch times), the height and cost curves. The host rules Gravity, Jump pack fuel and Jump pack recharge are catalogued but not wired: these rows
/// edit the absolute values. Ranges are ours (generous editing bounds, not balance limits); a time the own record carries in ticks has a relation against its field's width.
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of this family's rows (ids 1000..1199).</summary>
    public const ushort MovementFirstId = 1000;

    /// <summary>Landing blasts offered per jump pack (lowest drop first; a pack with fewer has rows for those it has).</summary>
    public const int LandingsOffered = 3;

    static readonly ConditionalWeakTable<IReadOnlyList<JumpPackSpec>, string[]> JumpPackNameCache = new();
    static readonly ConditionalWeakTable<IReadOnlyList<EvadeSpec>, string[]> EvadeNameCache = new();

    /// <summary>The jump packs' names by index (a list row's targets).</summary>
    public static IReadOnlyList<string> JumpPackNames(SimConfig c) => JumpPackNameCache.GetValue(c.JumpPacks, l => l.Select(p => p.Name).ToArray());

    /// <summary>The evades' names by index.</summary>
    public static IReadOnlyList<string> EvadeNames(SimConfig c) => EvadeNameCache.GetValue(c.Evades, l => l.Select(e => e.Name).ToArray());

    /// <summary>Whole ticks of a time as the simulation rounds it (up, with the usual 1e-3 slack).</summary>
    static float TicksOf(float seconds, SimConfig c) => MathF.Ceiling(seconds / c.TickSeconds - 1e-3f);

    /// <summary>A general row: <c>movement/&lt;group&gt;_&lt;field&gt;</c>.</summary>
    static TuneRow Move(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<SimConfig, float> get, Func<SimConfig, float, SimConfig> set,
        Func<TuneDataSpeeds, float>? data = null) =>
        new(id, "movement/" + field, TuneTab.Movement, label, unit, min, max, 0f, timing)
        {
            Get = (c, _, _) => get(c), Set = (c, _, _, v) => set(c, v),
            Data = data is null ? null : (c, _, _) => c.DataValues.Speeds is { } s ? data(s) : null,
        };

    /// <summary>
    /// The fuel Classic PvP plays: the data's capacity where the loader recorded one (<see cref="JumpPackSpec.DataMaxPower"/>; <c>Loadouts.JumpPack</c> puts it in <see cref="JumpPackSpec.MaxPower"/>
    /// unless the match keeps the owner's capacity, Musou Mode, which never takes a tuning set), else <see cref="JumpPackSpec.MaxPower"/>.
    /// </summary>
    static float Fuel(JumpPackSpec p) => p.DataMaxPower > 0f ? p.DataMaxPower : p.MaxPower;
    static JumpPackSpec WithFuel(JumpPackSpec p, float v) => p.DataMaxPower > 0f ? p with { DataMaxPower = v } : p with { MaxPower = v };

    /// <summary>A jump pack row (<c>jumppack/{target}/&lt;field&gt;</c>), with the SM1 data value where the owner's movement scale changed the pack (<see cref="TuneDataValues.JumpPack"/>).</summary>
    static TuneRow Pack(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<JumpPackSpec, float?> get, Func<JumpPackSpec, float, JumpPackSpec> set)
    {
        float? Data(SimConfig c, int t, int v)
        {
            var built = c.JumpPacks[t];
            if (c.DataValues.JumpPack(built.Name) is not { } d) return null;
            if (v == TuneEntry.BaseVariant) return get(d);
            string name = VariantName(built.Variants[v]);
            return d.Variants.FirstOrDefault(x => VariantName(x) == name) is { } dv ? get(dv.Spec) : null;
        }
        return ItemRow(id, "jumppack/" + TuneRow.TargetSlot + "/" + field, TuneTab.Movement, label, unit, min, max, timing,
            c => c.JumpPacks, (c, l) => c with { JumpPacks = l }, p => p.Variants, (p, l) => p with { Variants = l }, JumpPackNames, get, set, Data);
    }

    /// <summary>A jump pack row whose value the pack has only when <paramref name="has"/> (a rule switched on for it).</summary>
    static TuneRow PackIf(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<JumpPackSpec, bool> has, Func<JumpPackSpec, float> get,
        Func<JumpPackSpec, float, JumpPackSpec> set) =>
        Pack(id, field, label, unit, min, max, timing, p => has(p) ? get(p) : null, set);

    static JumpPackSpec WithLanding(JumpPackSpec p, int k, Func<SplashSpec, SplashSpec> f) => p with { Landings = Replace(p.Landings, k, p.Landings[k] with { Blast = f(p.Landings[k].Blast) }) };

    /// <summary>An evade row (<c>evade/{target}/&lt;field&gt;</c>): evades have no perk copies.</summary>
    static TuneRow EvadeRow(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<EvadeSpec, float> get, Func<EvadeSpec, float, EvadeSpec> set) =>
        new(id, "evade/" + TuneRow.TargetSlot + "/" + field, TuneTab.Movement, label, unit, min, max, 0f, timing)
        {
            Get = (c, t, _) => get(c.Evades[t]),
            Set = (c, t, _, v) => c with { Evades = Replace(c.Evades, t, set(c.Evades[t], v)) },
            TargetNames = EvadeNames,
        };

    /// <summary>This family's rows.</summary>
    internal static IEnumerable<TuneRow> MovementRows()
    {
        const string BodyNote = "what every class without a body of its own plays (an added-content body keeps its own)";

        // ---- general: speeds (ids 1000..1009) ----
        yield return Move(1000, "speed_run", "Run speed", "m/s", 0f, 100f, TuneTiming.Live, c => c.RunSpeed, (c, v) => c with { RunSpeed = v }, s => s.Run) with { Note = BodyNote };
        yield return Move(1001, "speed_strafe", "Strafe speed", "m/s", 0f, 100f, TuneTiming.Live, c => c.StrafeSpeed, (c, v) => c with { StrafeSpeed = v }, s => s.Strafe);
        yield return Move(1002, "speed_back", "Backward speed", "m/s", 0f, 100f, TuneTiming.Live, c => c.BackSpeed, (c, v) => c with { BackSpeed = v }, s => s.Back);
        yield return Move(1003, "speed_sprint", "Sprint speed", "m/s", 0f, 100f, TuneTiming.Live, c => c.SprintSpeed, (c, v) => c with { SprintSpeed = v }, s => s.Sprint) with
        {
            Note = "the sprint ramp multiplies it; the client's sprint threshold follows it",
        };
        yield return Move(1004, "speed_aim_run", "Aimed run speed", "m/s", 0f, 100f, TuneTiming.Live, c => c.AimRunSpeed, (c, v) => c with { AimRunSpeed = v }, s => s.AimRun);
        yield return Move(1005, "speed_aim_strafe", "Aimed strafe speed", "m/s", 0f, 100f, TuneTiming.Live, c => c.AimStrafeSpeed, (c, v) => c with { AimStrafeSpeed = v }, s => s.AimStrafe);
        yield return Move(1006, "speed_aim_back", "Aimed backward speed", "m/s", 0f, 100f, TuneTiming.Live, c => c.AimBackSpeed, (c, v) => c with { AimBackSpeed = v }, s => s.AimBack);

        // ---- general: ground (ids 1010..1014) ----
        yield return Move(1010, "ground_time_to_top", "Time to top speed", "s", 0f, 10f, TuneTiming.Live, c => c.GroundTimeToMaxSpeed, (c, v) => c with { GroundTimeToMaxSpeed = v }) with
        {
            Note = "starts and stops: the rate is the speed over this time, capped by the acceleration cap",
        };
        yield return Move(1011, "ground_acceleration_cap", "Acceleration cap", "m/s/s", 0.1f, 10000f, TuneTiming.Live, c => c.MaxAcceleration, (c, v) => c with { MaxAcceleration = v }, s => s.MaxAcceleration);

        // ---- general: falling (ids 1015..1019) ----
        yield return Move(1015, "fall_gravity", "Gravity", "m/s/s", 0.1f, 200f, TuneTiming.Live, c => c.Gravity, (c, v) => c with { Gravity = v }) with
        {
            Note = "a placeholder (no value found in the data); the host rule Gravity is not wired yet and will scale it",
        };
        yield return Move(1016, "fall_max_speed", "Fastest fall", "m/s", 1f, 1000f, TuneTiming.Live, c => c.MaxFallSpeed, (c, v) => c with { MaxFallSpeed = v }) with
        {
            Note = "a placeholder; applies with level collision only",
        };
        yield return Move(1017, "fall_ledge_charge_gravity", "Ledge charge: gravity", "x gravity", 1f, 10f, TuneTiming.Live, c => c.Tunables.Movement.LedgeChargeAirGravity,
            (c, v) => c with { Tunables = c.Tunables with { Movement = c.Tunables.Movement with { LedgeChargeAirGravity = v } } }) with
        {
            Note = "a bull rush held in the air after a ledge (Classic PvP; owner 2026-11-24: 2, ours): air time and travel 1/sqrt of it",
        };

        // ---- general: sprint (ids 1020..1024) ----
        yield return Move(1020, "sprint_stop_time", "Sprint stop time", "s (0: off)", 0f, 10f, TuneTiming.Live, c => c.SprintStopTime, (c, v) => c with { SprintStopTime = v }) with
        {
            Note = "the slow-down from full sprint speed with every key let go (ours)",
        };
        // without a ramp the rows are not loaded (hidden, refused); their value then reads the owner's ramp so it stays a number in range
        static bool Ramp(SimConfig c) => c.SprintRamp is not null;
        static bool RampTicks(SimConfig c) => c.SprintRamp is not { } r || TicksOf(r.Seconds, c) <= SprintRamp.MaxWireTicks;
        yield return Move(1021, "sprint_ramp_top", "Sprint ramp: top factor", "x sprint speed", 1f, 5f, TuneTiming.Live, c => (c.SprintRamp ?? SprintRampSpec.Owner).TopFactor,
            (c, v) => c with { SprintRamp = c.SprintRamp! with { TopFactor = v } }) with
        {
            Loaded = Ramp, Note = "owner 2026-12-13: 1.5 (ours); listed only with the ramp on",
        };
        yield return Move(1022, "sprint_ramp_seconds", "Sprint ramp: time to the top", "s", 0.05f, 60f, TuneTiming.Live, c => (c.SprintRamp ?? SprintRampSpec.Owner).Seconds,
            (c, v) => c with { SprintRamp = c.SprintRamp! with { Seconds = v } }) with
        {
            Loaded = Ramp, Relation = (c, _, _) => RampTicks(c), RelationNote = $"at most {SprintRamp.MaxWireTicks} ticks (the own record's ramp counter)",
        };

        // ---- general: actions (ids 1025..1029) ----
        yield return Move(1025, "action_lock_scale", "Action lock scale", "x", 0.05f, 5f, TuneTiming.NextAction, c => c.ActionLockScale, (c, v) => c with { ActionLockScale = v }) with
        {
            Note = "every time that gates moving, jumping or evading out of an action (owner 2026-10-29: 0.7, an estimate)",
        };
        yield return Move(1026, "action_input_buffer", "Input buffer", "s (0: off)", 0f, 10f, TuneTiming.NextAction, c => c.InputBufferWindow, (c, v) => c with { InputBufferWindow = v }) with
        {
            Relation = (c, _, _) => TicksOf(c.InputBufferWindow, c) <= InputBuffer.MaxTicks, RelationNote = $"at most {InputBuffer.MaxTicks} ticks (the own record's buffer field)",
            Note = "a blocked press is kept this long for the first tick its action is allowed",
        };

        // ---- general: weapon (ids 1030..1034) ----
        yield return Move(1030, "weapon_switch_time", "Weapon switch time", "s", 0f, 10f, TuneTiming.NextAction, c => c.WeaponSwitchTime, (c, v) => c with { WeaponSwitchTime = v });
        yield return Move(1031, "weapon_ready_hold", "Weapon stays raised for", "s", 0f, 10000f, TuneTiming.NextAction, c => c.ReadyHold, (c, v) => c with { ReadyHold = v }) with
        {
            Relation = (c, _, _) => TicksOf(c.ReadyHold, c) <= SimConfig.MaxReadyTicks, RelationNote = $"at most {SimConfig.MaxReadyTicks} ticks (the own record's ready field)",
            Note = "after a shot, a charge or aiming (owner's estimate 10 s)",
        };

        // ---- jump packs: fuel (ids 1100..1104) ----
        yield return Pack(1100, "fuel_capacity", "Fuel", "power", 1f, 100000f, TuneTiming.NextSpawn, p => Fuel(p), WithFuel) with
        {
            Note = "as Classic PvP plays it (the data's capacity; at least 1: 0 would mean no data capacity, and the pack would play the owner's); filled at the next spawn, the recharge stops at the new value live; the host rule Jump pack fuel is not wired yet",
        };
        yield return Pack(1101, "fuel_recharge", "Fuel recharge", "power/s", 0f, 100000f, TuneTiming.Live, p => p.RechargeRate, (p, v) => p with { RechargeRate = v }) with
        {
            Note = "the host rule Jump pack recharge is not wired yet",
        };

        // ---- jump packs: gravity (ids 1105..1109) ----
        yield return Pack(1105, "gravity_jumping", "Gravity rising", "m/s/s", 0f, 1000f, TuneTiming.Live, p => p.JumpingGravity, (p, v) => p with { JumpingGravity = v });
        yield return Pack(1106, "gravity_hang", "Gravity at the top", "m/s/s", 0f, 1000f, TuneTiming.Live, p => p.HangGravity, (p, v) => p with { HangGravity = v });
        yield return Pack(1107, "gravity_falling", "Gravity falling", "m/s/s", 0f, 1000f, TuneTiming.Live, p => p.FallingGravity, (p, v) => p with { FallingGravity = v });

        // ---- jump packs: flight (ids 1110..1114) ----
        yield return Pack(1110, "flight_forward_speed", "Forward speed", "m/s", 0f, 1000f, TuneTiming.Live, p => p.ForwardSpeed, (p, v) => p with { ForwardSpeed = v });
        yield return Pack(1111, "flight_move_gain", "Move gain", "per tick", 0f, 1f, TuneTiming.Live, p => p.MoveGain, (p, v) => p with { MoveGain = v });
        yield return Pack(1112, "flight_drift_gain", "Drift gain", "per tick", 0f, 1f, TuneTiming.Live, p => p.DriftGain, (p, v) => p with { DriftGain = v });
        yield return Pack(1113, "flight_air_speed", "Air control speed", "m/s", 0f, 1000f, TuneTiming.Live, p => p.AirSpeed, (p, v) => p with { AirSpeed = v }) with
        {
            Note = "0: the data's gains alone (air control is ours, the owner's request)",
        };
        yield return Pack(1114, "flight_air_acceleration", "Air control acceleration", "m/s/s", 0f, 10000f, TuneTiming.Live, p => p.AirAcceleration, (p, v) => p with { AirAcceleration = v });

        // ---- jump packs: release cut and small hang (ids 1115..1119) ----
        yield return PackIf(1115, "release_cut_delay", "Release: rise goes on for", "s", 0f, 10f, TuneTiming.Live, p => p.ReleaseCut, p => p.ReleaseCutDelay, (p, v) => p with { ReleaseCutDelay = v });
        yield return PackIf(1116, "release_cut_decay", "Release: rise decays over", "s", 0f, 10f, TuneTiming.Live, p => p.ReleaseCut, p => p.ReleaseCutDecay, (p, v) => p with { ReleaseCutDecay = v });
        yield return PackIf(1117, "hang_small_floor", "Small jump: hang gravity starts at", "x hang gravity", 0f, 1f, TuneTiming.Live, p => p.SmallHangTime > 0f, p => p.SmallHangFloor,
            (p, v) => p with { SmallHangFloor = v });

        // ---- jump packs: landing blasts (ids 1120 + 4 k: radius, damage, armour damage), lowest drop first ----
        for (int k = 0; k < LandingsOffered; k++)
        {
            int i = k;
            ushort id = (ushort)(1120 + 4 * k);
            string n = (k + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            JumpLanding? L(JumpPackSpec p) => i < p.Landings.Count ? p.Landings[i] : null;
            yield return Pack(id, $"landing_{n}_radius", $"Landing blast {n}: radius", "m", 0f, 100f, TuneTiming.Live, p => L(p)?.Blast.Radius, (p, v) => WithLanding(p, i, s => s with { Radius = v })) with
            {
                Note = "landing blasts by drop, the lowest drop first",
            };
            yield return Pack((ushort)(id + 1), $"landing_{n}_damage", $"Landing blast {n}: damage", "health points", 0f, 10000f, TuneTiming.Live, p => L(p)?.Blast.Damage.Damage,
                (p, v) => WithLanding(p, i, s => WithSplashDamage(s, d => d with { Damage = v })));
            yield return Pack((ushort)(id + 2), $"landing_{n}_armour_damage", $"Landing blast {n}: armour damage", "armour points", 0f, 10000f, TuneTiming.Live, p => L(p)?.Blast.Damage.ShieldDamage,
                (p, v) => WithLanding(p, i, s => WithSplashDamage(s, d => d with { ShieldDamage = v })));
        }

        // ---- jump packs: Advanced (ids 1140..1149): times that move the simulation but not the animation; the jump counters are u16 ticks (no limit in these ranges) ----
        yield return Pack(1140, "takeoff_delay", "Take-off delay", "s", 0f, 10f, TuneTiming.NextAction, p => p.TakeOffDelay, (p, v) => p with { TakeOffDelay = v }) with { Advanced = true };
        yield return Pack(1141, "hang_time", "Hang time", "s", 0f, 10f, TuneTiming.Live, p => p.HangTime, (p, v) => p with { HangTime = v }) with { Advanced = true };
        yield return PackIf(1142, "hang_small_time", "Small jump: extra hang", "s", 0f, 10f, TuneTiming.Live, p => p.SmallHangTime > 0f, p => p.SmallHangTime, (p, v) => p with { SmallHangTime = v }) with
        {
            Advanced = true, Note = "0 switches the small jump's hang off",
        };

        // ---- evades (ids 1160..1169) ----
        yield return EvadeRow(1160, "cooldown_interval", "Evade cooldown", "s", 0f, 60f, TuneTiming.NextAction, e => e.MinInterval, (e, v) => e with { MinInterval = v }) with
        {
            Relation = (c, t, _) => TicksOf(c.Evades[t].MinInterval, c) <= Evade.MaxTicks, RelationNote = $"at most {Evade.MaxTicks} ticks (the own record's evade lock)",
            Note = "from one evade's start to the next",
        };
        yield return EvadeRow(1161, "wall_hit_angle", "Wall hit within", "deg of head-on", 0f, 180f, TuneTiming.Live, e => e.WallHitAngle, (e, v) => e with { WallHitAngle = v });
        yield return EvadeRow(1162, "hyper_targetable", "Hyper armour (targetable window)", "s", 0f, 10f, TuneTiming.NextAction, e => e.TargetableModeTime, (e, v) => e with { TargetableModeTime = v }) with
        {
            Note = "seconds from the evade press; hyper armour lasts the longer of the two windows",
        };
        yield return EvadeRow(1163, "hyper_collision", "Hyper armour (collision window)", "s", 0f, 10f, TuneTiming.NextAction, e => e.CollisionModeTime, (e, v) => e with { CollisionModeTime = v }) with { Note = "seconds from the evade press" };
    }
}

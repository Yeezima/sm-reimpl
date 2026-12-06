namespace SmSim;

public sealed partial record SimConfig
{
    /// <summary>
    /// Vent-anywhere restore switch (<c>--old-vent</c> on the server and every client; plasma-vent-1206): true keeps the faithful vent rules (ground only, stopped by every move and by Fire, the vent pose)
    /// under the Extended and Warfront profiles. Lives here so a build without added content compiles; read only by the vent-anywhere hook (<see cref="VentAnywhere"/>). Not hashed itself: with it on
    /// the hash's <c>vent-anywhere-1206</c> line is absent, so the config hashes exactly as before the change.
    /// </summary>
    public bool OldVent { get; init; }
}

/// <summary>
/// What may stop a plasma vent (<see cref="Vent.Free(VentStop, bool)"/>): one bit per kind of action under way or asked this tick. The faithful rules stop it on every bit
/// (<see cref="Vent.FaithfulStops"/>); vent anywhere only on <see cref="Vent.AnywhereStops"/>.
/// </summary>
[Flags]
public enum VentStop
{
    None = 0,
    /// <summary>A weapon switch asked or under way.</summary>
    Switch = 1,
    /// <summary>A throw under way or a Grenade press.</summary>
    Throw = 2,
    /// <summary>A melee attack (light, heavy, strike, stab) under way.</summary>
    Melee = 4,
    /// <summary>A hit reaction or knock-down.</summary>
    Reaction = 8,
    /// <summary>A move: an evade (roll, hop, heavy hop, jump-pack hop), a jump-pack phase (take-off, flight, dive, recovery, landing) or the charge (bull rush, ledge charge, aerial tackle).</summary>
    Move = 16,
    /// <summary>A weapon charge held (the trigger) or a charged shot due.</summary>
    WeaponCharge = 32,
    /// <summary>
    /// An execution (added content's finisher; plasma-vent-1206 pass 2, owner card 2026-12-06): executing (the locked executor) or being executed. Not set by <see cref="Combat"/>: the executions
    /// code ends the vent when a run starts and on every locked tick (<c>ExecutionTrack.Disarm</c>, the server's pin and the own prediction pin alike) through <see cref="Vent.Ends"/>. Only in
    /// <see cref="Vent.AnywhereStops"/>: with the faithful table (<c>--old-vent</c> under Extended or Warfront; the faithful game has no executions) a vent runs on through an execution, as before.
    /// </summary>
    Execution = 64,
}

/// <summary>
/// A plasma weapon's heat vent (wargear <c>ability_utility</c> of type <c>heat_vent</c>; <c>SmContent.WeaponTuning</c>): heat
/// vented per second by the weapon's heat fraction (<c>heat_vented</c>: 45 on every MP plasma weapon; the plasma pistol's
/// <c>ability_utility_upgraded</c>, which the Plasma Heat Sink perk selects, 70), the multiplier while overheated
/// (<c>overheat_heat_venting_multiplier</c>: 1, the plasma cannon 0.6) and the presentation stages' heat fractions
/// (<c>vent_stages</c>: low from 0.01, high from 0.5; the "medium" stage's 0 is never reached).
/// </summary>
/// <param name="Rates">(heat fraction, heat per second) from <c>heat_vented</c>, fractions ascending.</param>
/// <param name="OverheatMultiplier">The rate's factor while the weapon is overheated.</param>
/// <param name="LowFrom">The low-heat stage's <c>heat_percent</c> (its sounds and effects play from this fraction).</param>
/// <param name="HighFrom">The high-heat stage's <c>heat_percent</c>.</param>
public sealed record VentSpec(IReadOnlyList<DistancePoint> Rates, float OverheatMultiplier, float LowFrom, float HighFrom)
{
    /// <summary>The wargear ability the values come from (<c>ability_utility</c>, or <c>ability_utility_upgraded</c> with the perk).</summary>
    public string Ability { get; init; } = "ability_utility";

    /// <summary>Writes every field for a config hash (null: a single false).</summary>
    public static void Write(BinaryWriter w, VentSpec? v)
    {
        w.Write(v is not null);
        if (v is null) return;
        w.Write(v.Rates.Count); foreach (var p in v.Rates) { w.Write(p.Distance); w.Write(p.Value); }
        w.Write(v.OverheatMultiplier); w.Write(v.LowFrom); w.Write(v.HighFrom); w.Write(v.Ability);
    }
}

/// <summary>What a vent shows (<see cref="Vent.StageOf"/>): the wargear's <c>vent_stages</c> and the graph's vent states.</summary>
public enum VentStage : byte { NoHeat = 0, Low = 1, High = 2, Overheat = 3 }

/// <summary>
/// Venting a plasma weapon (fidelity gap 7). Evidence (spec/behavior.md "Brace and vent"): the UI text "%ABILITY_RELOAD% to Vent Heat"
/// and the graph: the plasma gun's, pistol's and cannon's states go to their Vent state <c>on BTN_Reload</c> and <c>if
/// BOOL_Wargear_Overheated</c>; the Vent state leaves when <c>BOOL_Wargear_Vent_NoHeat</c>, on Sprint, on the evade and on Fire
/// (the pistol's on <c>EVT_Plasma_Pistol_Fire</c>), and its blend keeps the locomotion graph (the player walks while venting). The owner's recollection
/// (2026-10-28; an estimate to check in a playtest): venting cooled the gun on top of normal cooling, about 6 s to cool fully, and everything but walking
/// at normal walk speed stopped it. Rules:
/// <list type="bullet">
/// <item>A vent runs with a vent weapon in hand while the player is free (<see cref="Free"/>); it starts on a Reload press edge (a charge
/// that Reload cancels is cancelled, interpretation) or by itself while the weapon is overheated, and only with heat above 0.</item>
/// <item>Each tick of a vent the heat falls by the rate at the tick's heat fraction (<see cref="RateAt"/>) times the overheat multiplier
/// while overheated, on top of the passive cooling (owner's recollection); the overheat ends at the recovery amount as when cooling.
/// The time since the last heat gain keeps counting (the cooling's own delay is unchanged). With the data's 45 heat/s a full gun cools in about 2 s,
/// not the owner's 6 s (spec "Brace and vent").</item>
/// <item>It ends at heat 0, when the player is no longer free, or when Fire is down with the weapon not overheated (the shot then
/// leaves as usual; while overheated Fire is ignored and the vent runs on).</item>
/// </list>
/// The plasma cannon's overheat also slows its carrier (<see cref="OverheatSpeed"/>).
/// </summary>
public static class Vent
{
    /// <summary>
    /// Heat vented per second at <paramref name="fraction"/> of the overheat amount: the entry with the smallest fraction at or above it
    /// (the table's top entry above every one, its lowest below every one; **interpretation**: on the install all entries are equal);
    /// 0 without entries.
    /// </summary>
    public static float RateAt(VentSpec v, float fraction)
    {
        if (v.Rates.Count == 0) return 0f;
        foreach (var p in v.Rates)
            if (p.Distance + 1e-6f >= fraction) return p.Value;
        return v.Rates[^1].Value;
    }

    /// <summary>
    /// The faithful rules (a vent runs only while the player stands, walks, aims or sprints): every <see cref="VentStop"/> <see cref="Combat"/> sets. Not <see cref="VentStop.Execution"/>
    /// (pass 4, review F1): <c>--old-vent</c> is a full restore, so a vent runs on through an execution there as it did before plasma-vent-1206.
    /// </summary>
    public const VentStop FaithfulStops = VentStop.Switch | VentStop.Throw | VentStop.Melee | VentStop.Reaction | VentStop.Move | VentStop.WeaponCharge;

    /// <summary>
    /// What stops a vent under vent anywhere (<see cref="SimConfig.VentAnywhere"/>; plasma-vent-1206, owner card 2026-12-06, rule 4 of the brief: the ONE place to change it):
    /// a weapon switch, a grenade throw, a melee attack (light, heavy, strike; and from the air: the ground pound and the jump-pack sword slash, their dive and recovery, and the aerial tackle,
    /// owner card 2026-12-06 "Yes, they stop it"), a hit reaction or knock-down and an execution (executing or being executed; owner card 2026-12-06). A move (<see cref="VentStop.Move"/>) neither
    /// blocks nor stops it. A held weapon charge blocks it (no vent while the trigger is held); a press so blocked is kept for the input buffer's window and starts the vent when the trigger comes
    /// up (<see cref="HeldPress"/>; owner card 2026-12-06 "Yes, hold the press").
    /// </summary>
    public const VentStop AnywhereStops = VentStop.Switch | VentStop.Throw | VentStop.Melee | VentStop.Reaction | VentStop.WeaponCharge | VentStop.Execution;

    /// <summary>Whether the vent may run this tick: none of <paramref name="under"/> (what is under way or asked) is in the profile's stop table.</summary>
    public static bool Free(VentStop under, bool anywhere) => (under & (anywhere ? AnywhereStops : FaithfulStops)) == 0;

    /// <summary>Whether <paramref name="what"/> ends a running vent under the profile's stop table (the executions code's read of <see cref="VentStop.Execution"/>).</summary>
    public static bool Ends(VentStop what, bool anywhere) => !Free(what, anywhere);

    /// <summary>
    /// Vent anywhere's held press (pass 4, review F7; owner card 2026-12-06 "Yes, hold the press"): whether a vent press (<paramref name="press"/>) on a vent weapon that did not start a vent
    /// (<paramref name="venting"/> false) was kept back only by the trigger: Fire down on a weapon that is not overheated, a held weapon charge or a charged shot due
    /// (<see cref="VentStop.WeaponCharge"/>), with nothing else of the stop table under way. <see cref="Combat.StepPlayer"/> then keeps the press in the input buffer for its window
    /// (<see cref="SimConfig.InputBufferTicks"/>, 0.3 s), replayed every tick until the trigger comes up and the vent starts. False without vent anywhere (the faithful press is dropped).
    /// Heat is not asked: the charge's own release this tick may be what heats the weapon.
    /// </summary>
    public static bool HeldPress(WeaponSpec? weapon, PlayerState s, VentStop under, bool press, bool fireDown, bool venting, bool anywhere) =>
        anywhere && press && !venting && weapon is { Vent: not null, Heat: not null } && Free(under & ~VentStop.WeaponCharge, anywhere: true)
        && ((fireDown && !s.Overheated) || (under & VentStop.WeaponCharge) != 0);

    /// <summary>
    /// Whether the in-hand weapon vents this tick (<see cref="Runs(WeaponSpec?, PlayerState, bool, bool, bool)"/>); under vent anywhere (<paramref name="anywhere"/>) Fire does not end a running vent
    /// (no shot until it ends), it only keeps one from starting (no vent while firing).
    /// </summary>
    public static bool Runs(WeaponSpec? weapon, PlayerState s, bool free, bool reloadPress, bool fireDown, bool anywhere) =>
        Runs(weapon, s, free, reloadPress, fireDown && !(anywhere && s.Venting));

    /// <summary>
    /// Whether the vent may run this tick: <paramref name="busy"/> is false (no reaction or charge, melee, throw or Grenade press, evade, weapon switch under way or asked,
    /// jump-pack jump, dive or recovery, pending charged shot). Aim mode and a sprint do not stop it (owner's playtest 2026-11-06: "You should be able to perform this
    /// action by holding r while sprinting and while aiming down sights"; sim/vent-aim-sprint; an earlier reading of "everything but walking stops venting" had them stop it).
    /// </summary>
    public static bool Free(bool busy) => !busy;

    /// <summary>
    /// Whether the in-hand weapon vents this tick: it has a vent and heat; the player is <paramref name="free"/>; a vent was running,
    /// <paramref name="reloadPress"/> asks for one or the weapon is overheated; and Fire is not down on a weapon that may fire.
    /// </summary>
    public static bool Runs(WeaponSpec? weapon, PlayerState s, bool free, bool reloadPress, bool fireDown) =>
        weapon is { Vent: not null, Heat: not null } && free && s.Heat > 0f
        && (s.Venting || reloadPress || s.Overheated) && !(fireDown && !s.Overheated);

    /// <summary>One tick of venting on top of this tick's cooling (<see cref="Combat.Cool"/>'s result goes in; see the class summary).</summary>
    public static (float Heat, bool Overheated) Step(VentSpec v, HeatSpec h, float heat, bool overheated, float dt)
    {
        float rate = RateAt(v, h.Overheat > 0f ? heat / h.Overheat : 0f) * (overheated ? v.OverheatMultiplier : 1f);
        heat = Math.Clamp(heat - rate * dt, 0f, h.Overheat);
        if (overheated && heat <= h.Recovery) overheated = false;
        return (heat, overheated);
    }

    /// <summary>The stage a vent at this heat shows: overheat while overheated, high from <see cref="VentSpec.HighFrom"/>, low from <see cref="VentSpec.LowFrom"/>.</summary>
    public static VentStage StageOf(VentSpec v, HeatSpec h, float heat, bool overheated)
    {
        if (overheated) return VentStage.Overheat;
        float f = h.Overheat > 0f ? heat / h.Overheat : 0f;
        return f + 1e-6f >= v.HighFrom ? VentStage.High : f > 0f && f + 1e-6f >= v.LowFrom ? VentStage.Low : VentStage.NoHeat;
    }

    /// <summary>
    /// The carrier's speed factor from a weapon's overheat (the plasma cannon: <c>actions/overheat</c> applies <c>speed_maximum</c> × 0.5 for
    /// 1.5 s): <see cref="HeatSpec.OverheatSpeed"/> while overheated and less than <see cref="HeatSpec.OverheatSpeedTime"/> after the heat gain that
    /// overheated it (the time since the last gain counts from the overheat: nothing adds heat while overheated); 1 otherwise. The holstered
    /// weapon's counts too (the modifier is on the player).
    /// </summary>
    public static float OverheatSpeed(HeatSpec? h, bool overheated, float since) =>
        h is { OverheatSpeedTime: > 0f } && overheated && since + 1e-5f < h.OverheatSpeedTime ? h.OverheatSpeed : 1f;

    /// <summary>Whether a vent is usable: 1 to 255 rate points with fractions ascending and finite non-negative values, a finite non-negative multiplier and stage fractions.</summary>
    public static bool SpecOk(VentSpec? v) => v is null || (v.Rates is { Count: > 0 and <= 255 } && v.Ability is not null
        && v.Rates.All(p => float.IsFinite(p.Distance) && p.Distance >= 0f && float.IsFinite(p.Value) && p.Value >= 0f)
        && v.Rates.Zip(v.Rates.Skip(1)).All(q => q.Second.Distance >= q.First.Distance)
        && float.IsFinite(v.OverheatMultiplier) && v.OverheatMultiplier >= 0f
        && float.IsFinite(v.LowFrom) && v.LowFrom >= 0f && float.IsFinite(v.HighFrom) && v.HighFrom >= 0f);
}

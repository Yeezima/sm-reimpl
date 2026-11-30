namespace SmSim;

public sealed partial record SimConfig
{
    /// <summary>
    /// First-shot restore switch (<c>--old-first-shot</c> on the server and every client; ours, player feel batch 2026-11-29 item 1): true keeps the faithful raise wait, sprint block and pistol cancel
    /// under <see cref="ContentExtras.FirstShot"/>, so the extended and Warfront profiles play as before the first-shot rules. Lives here so a build without added content compiles; read only by the
    /// first-shot hook (<see cref="InstantFirstShot"/>) and hashed in the first-shot block only when the flag is set.
    /// </summary>
    public bool OldFirstShot { get; init; }
}

/// <summary>
/// First shot (player feel batch 2026-11-29, item 1; <see cref="ContentExtras.FirstShot"/>, read through <see cref="SimConfig.InstantFirstShot"/>): the pure helpers of the rules
/// <see cref="Combat.StepPlayer"/> applies under the flag. Core code (no added-content namespace), so a build without <c>Extras/</c> compiles; with the hook compiled away
/// <see cref="SimConfig.InstantFirstShot"/> is always false and nothing here is reached.
/// <list type="bullet">
/// <item>A legal trigger press fires (or starts its charge) on the tick that accepts it: no raise wait.</item>
/// <item>The pistols' swing cancel covers the plasma pistol and fires on the cancel tick, also on the tick a combo step chains or a string resets (no one-tick holes).</item>
/// <item>A fresh press that really fires ends a ground sprint (the "pull"); while the trigger stays engaged the body runs; on release the sprint resumes. Shift pressed onto a
/// trigger already held sprints and blocks the trigger, as in the faithful game. The pull is remembered across ticks (and the client's reconcile) by a value of the own record's
/// <see cref="PlayerState.ReadyTicks"/> no other rule produces (<see cref="LatchTicks"/>).</item>
/// <item>A plasma tap whose release falls on the tick the player's own swing or hop starts still fires; a charge below its first stage that the player's own swing or hop cancels fires its tap shot (lead ruling 2026-11-30).</item>
/// </list>
/// </summary>
public static class FirstShot
{
    /// <summary>The rules' version, hashed in the first-shot block (<c>SimConfig.Extras.cs</c>) under the flag only. Raise it for any later change of these rules.</summary>
    public const int Version = 1;

    /// <summary>
    /// The sprint pull's latch value of <see cref="PlayerState.ReadyTicks"/>: one above <see cref="SimConfig.ReadyHoldTicks"/>, which nothing else ever sets (a shot, a charge or aim mode set the hold
    /// itself, and the hold only counts down). Exact on the wire (a u16 in the own record), so the client's reconcile keeps it.
    /// </summary>
    // The latch needs ReadyHoldTicks < MaxReadyTicks (65535, the own record's u16): at the ceiling the latch would equal the hold and Latched never be true. The data's hold is 300 (10 s at 30 Hz).
    public static int LatchTicks(SimConfig c)
    {
        System.Diagnostics.Debug.Assert(c.ReadyHoldTicks < SimConfig.MaxReadyTicks, "first shot: the sprint pull's latch needs ReadyHoldTicks below the u16 ceiling");
        return Math.Min(c.ReadyHoldTicks + 1, SimConfig.MaxReadyTicks);
    }

    /// <summary>Whether <paramref name="s"/> carries the sprint pull's latch (<see cref="LatchTicks"/>): only under <see cref="SimConfig.InstantFirstShot"/>.</summary>
    public static bool Latched(PlayerState s, SimConfig c) => c.InstantFirstShot && s.ReadyTicks > c.ReadyHoldTicks;

    /// <summary>
    /// Whether this tick's fresh trigger press really fires a basic shot or starts a charge in <see cref="Combat.StepPlayer"/>'s weapon branch (it mirrors the branch's thresholds; keep the two
    /// together). Sound, not complete: it is never true on a tick where no shot leaves and no charge starts; it may be false on a tick an overheat or a cooldown ends just in time.
    /// <paramref name="blocked"/> is what the caller knows takes the weapon this tick (a throw, a dive, an evade, the charge, a switch request, a melee attack that stays).
    /// </summary>
    /// <param name="press">The fresh press for the weapon's kind: the basic press, or the charge press of a charge weapon.</param>
    /// <param name="switchLeft">The switch time left after this tick's step (<c>s.SwitchLeft - dt</c>, clamped).</param>
    /// <param name="fireDt">The fire clock's step of this tick (the cooldown runs down by it).</param>
    public static bool Leaves(PlayerState s, WeaponSpec? weapon, ChargeSpec? charge, bool press, float switchLeft, bool blocked, float fireDt, bool reloadDown)
    {
        if (!press || blocked || weapon is null || switchLeft > 0f) return false;
        if (s.PendingShot > 0 || s.Charging || s.RaiseTicks > 0 || (weapon.Bursts && s.BurstLeft > 0)) return false;   // the weapon is busy with what it had under way
        if (s.Overheated || s.Venting || reloadDown) return false;   // no shot while overheated or venting; a Reload held may start a reload instead (conservative)
        if (s.Clip <= 0) return false;
        if (MathF.Max(0f, s.Cooldown - fireDt) > 1e-6f) return false;
        if (s.ReloadLeft > 0f && weapon.Recharge is null) return false;   // a reload in progress takes the weapon (a recharging clip's shot interrupts its recharge)
        if (weapon.Recharge is not null && charge is not null) return false;   // a recharging charge weapon would recharge instead (no such weapon; conservative)
        return true;
    }
}

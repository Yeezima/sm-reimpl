namespace SmSim;

public sealed partial record SimConfig
{
    /// <summary>
    /// First-shot restore switch (<c>--old-first-shot</c> on the server and every client; ours, player feel batch 2026-11-29 item 1): true keeps the faithful raise wait, sprint block and pistol cancel
    /// under <see cref="ContentExtras.FirstShot"/>, so the extended and Warfront profiles play as before the first-shot rules. Lives here so a build without added content compiles; read only by the
    /// first-shot hook (<see cref="InstantFirstShot"/>) and hashed in the first-shot block only when the flag is set.
    /// </summary>
    public bool OldFirstShot { get; init; }

    /// <summary>
    /// Move fire restore switch (<c>--old-move-fire</c> on the server and every client; ours, player feel batch item 1b, 2026-12-01): true keeps item 1's rules on the move (no fire during an evade,
    /// none during the charge, the movement spread bands) under <see cref="ContentExtras.FirstShot"/>, so the extended and Warfront profiles play as the first-shot rules alone did. Hashed in the
    /// first-shot block only when the flag is set; <see cref="OldFirstShot"/> turns move fire off too.
    /// </summary>
    public bool OldMoveFire { get; init; }

    /// <summary>
    /// Move fire (player feel batch item 1b, owner 2026-12-01; <see cref="SmSim.MoveFire"/>): hip fire never cuts an action, the shot happens during it. True only under the first-shot rules
    /// (<see cref="InstantFirstShot"/>: Extended and Warfront) without <see cref="OldMoveFire"/>; false in the faithful game, Musou Mode alone, with <c>--old-first-shot</c> and with <c>--old-move-fire</c>.
    /// Not hashed itself (the first-shot block's version and switch cover it).
    /// </summary>
    public bool MoveFire => InstantFirstShot && !OldMoveFire;

    /// <summary>
    /// Move fire's evade restore switch (<c>--old-move-fire-evades</c> on the server and every client; ours, batch 4, 2026-12-05): true keeps the 2026-12-01 move fire in the Classic PvP evades
    /// (a pistol fires during the roll, the heavy hop and the Ork side hop, the roll shortened to 2/3 from the first shot; fire ends no hop for a pistol only). Hashed in the first-shot block under
    /// the flag, Classic only.
    /// </summary>
    public bool OldMoveFireEvades { get; init; }

    /// <summary>
    /// Move fire in the Classic PvP evades (owner 2026-12-05: "remove shooting while rolling and keep shooting while hopping as assault/raptor. remove firing canceling hopping"; card answers
    /// "No shot at all", "Jump-pack hop only"; <see cref="SmSim.MoveFire"/>): under <see cref="MoveFire"/> in Classic PvP (not Musou Mode or Warfront, which keep the 2026-12-01 rules), the roll,
    /// the heavy hop and the Ork side hop take no shot at all (fire is ignored for the whole move and on the tick it is cut short; a trigger held through the move's end fires only after a new
    /// press), and fire ends no evade (the jump-pack hop keeps its pistol fire, with no cut). False with <see cref="OldMoveFireEvades"/>.
    /// </summary>
    public bool MoveFireNoEvadeShot => MoveFire && !OldMoveFireEvades && (Extras & ContentExtras.Musou) == 0;
}

/// <summary>
/// First shot (player feel batch 2026-11-29, item 1; <see cref="ContentExtras.FirstShot"/>, read through <see cref="SimConfig.InstantFirstShot"/>): the pure helpers of the rules
/// <see cref="Combat.StepPlayer"/> applies under the flag. Core code (no added-content namespace), so a build without <c>Extras/</c> compiles; with the hook compiled away
/// <see cref="SimConfig.InstantFirstShot"/> is always false and nothing here is reached.
/// <list type="bullet">
/// <item>A legal trigger press fires (or starts its charge) on the tick that accepts it: no raise wait.</item>
/// <item>The pistols' swing cancel covers the plasma pistol and fires on the cancel tick, also on the tick a combo step chains or a string resets (no one-tick holes).</item>
/// <item>A fresh press that really fires ends a ground sprint (the "pull"); while the trigger stays engaged the body runs; on release the sprint resumes. Shift pressed onto a
/// trigger already held sprints and blocks the trigger, as in the faithful game (move fire's exception: a trigger still engaged when an evade or a charge ends counts as latched,
/// <see cref="MoveFire"/>). The pull is remembered across ticks (and the client's reconcile) by a value of the own record's
/// <see cref="PlayerState.ReadyTicks"/> no other rule produces (<see cref="LatchTicks"/>).</item>
/// <item>A plasma tap whose release falls on the tick the player's own swing or hop starts still fires; a charge below its first stage that the player's own swing or hop cancels fires its tap shot (lead ruling 2026-11-30).</item>
/// </list>
/// </summary>
public static class FirstShot
{
    /// <summary>
    /// The rules' version, hashed in the first-shot block (<c>SimConfig.Extras.cs</c>) under the flag only. Raise it for any later change of these rules.
    /// 2: move fire (item 1b, 2026-12-01; <see cref="SmSim.MoveFire"/>), with <c>old-move-fire</c> hashed when its restore switch is on.
    /// </summary>
    public const int Version = 2;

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

    /// <summary>
    /// Whether <paramref name="s"/> carries the sprint pull's latch (<see cref="LatchTicks"/>): only under <see cref="SimConfig.InstantFirstShot"/>. Exactly the latch value (move fire's roll mark,
    /// <see cref="MoveFire.RollMarkTicks"/>, is another value above the hold; before move fire nothing but the latch was above it, so the test reads as before).
    /// </summary>
    public static bool Latched(PlayerState s, SimConfig c) => c.InstantFirstShot && s.ReadyTicks == LatchTicks(c);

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

/// <summary>
/// Move fire (player feel batch item 1b, owner 2026-12-01, round 2 answers; <see cref="SimConfig.MoveFire"/>, Extended and Warfront): hip fire never cuts an action, the shot happens during it.
/// The pure helpers and values of the rules <see cref="Combat.StepPlayer"/> applies under it. Core code, as <see cref="FirstShot"/>.
/// <list type="bullet">
/// <item>A pistol-family weapon (<see cref="PistolInHand"/>: the bolt and plasma pistols, the True Grit bolters, the slugga) fires during the Tactical roll, every hop (the heavy hop, the Ork side hop),
/// the jump-pack dash's flight and landing, as standing (shot, charge, release, a charged shot due, a burst). Fire never ends such a move; Aim, a grenade and the stick still do at their branches.
/// A charge or charged shot carries into the move. No new reload starts in it (a reload under way runs on, Reload and a dry press do nothing), no vent.</item>
/// <item>The roll is shortened while firing: from the tick of the first shot in a roll, every tick left moves <see cref="RollFireDistance"/> of the clip's step (the same timing). Remembered across
/// ticks by <see cref="RollMarkTicks"/> in <see cref="PlayerState.ReadyTicks"/> (exact on the wire; no new field).</item>
/// <item>Every weapon fires during the charge (the bull rush, its collision stop, a charge held off a ledge) and the aerial tackle (the dash attack's phases): their motion, timing, collision and
/// hits are unchanged; the charge's start keeps a weapon charge or charged shot under way; no new reload starts there.</item>
/// <item>Aim ends the charge on the ground (the rush and its collision stop) on any tick after its start, into aim mode on that tick; it never ends the tackle or a charge held in the air.</item>
/// <item>Aim ends the roll, the hops and the dash's landing on the tick it is seen; in the dash's flight it gives aim mode without ending or changing the flight.</item>
/// <item>A trigger still engaged on the tick a charge or an evade ends counts as the sprint pull's latch (Shift + W held: the sprint stays off, the shot, charge or burst goes on as standing),
/// also when the move ends inside the tick's step (a wall, a landing) and for a rifle held through the roll; only a weapon that could fire (<see cref="CanCarry"/>).</item>
/// <item>No movement spread: every shot uses the idle band (<see cref="Spread.SetFor"/>).</item>
/// <item>On target: a converged shot (<see cref="Converged"/>) leaves from the eye before the tick's move (<see cref="AimedFrom"/>, <see cref="ShotRay"/>).</item>
/// </list>
/// Rifles and heavies keep item 1's rules in the roll, dash and hop (blocked; instant on the first tick after). The pound dive and recovery and the sword slash's dive stay locked.
/// <para>Classic PvP since batch 4 (owner 2026-12-05; <see cref="SimConfig.MoveFireNoEvadeShot"/>, every Classic profile with move fire; restore <c>--old-move-fire-evades</c>): the list above is the
/// 12-01 behaviour that Musou Mode, Warfront and the restore switch keep. In Classic the roll, the heavy hop and the Ork side hop take no shot at all for any weapon (so no roll shortening and
/// no <see cref="RollMarkTicks"/>), fire ends no evade, and a trigger held through them is locked (<see cref="TriggerLockValue"/>, <see cref="TriggerLocked"/>) until let go: read as the weapon
/// down (<see cref="ReadyUp"/>), never firing and never ending an action through the cancel table's Fire column. The jump-pack hop keeps pistol fire. The charge and tackle follow the cancel
/// table instead of the items above (Fire and Aim nothing before 0.3 s, then they end it; <see cref="CancelGate"/>), a charge held in the air takes no shot, and a charge the table ends counts
/// as a move's end for the latch.</para>
/// </summary>
public static class MoveFire
{
    /// <summary>
    /// The share of the roll's remaining distance covered once a shot has left in it (ours, provisional; owner 2026-12-01: "The roll is shortened while firing", about 2/3). Each tick from the first
    /// shot's on moves this share of the clip's own step, so the timing is unchanged.
    /// </summary>
    public const float RollFireDistance = 2f / 3f;

    /// <summary>Whether the weapon in hand is of the pistol family (the slot rule: <see cref="WeaponSlot.Pistol"/>).</summary>
    public static bool PistolInHand(PlayerState s, WeaponSpec? weapon) => weapon is not null && s.Slot == WeaponSlot.Pistol;

    /// <summary>
    /// The value of <see cref="PlayerState.ReadyTicks"/> that marks "a shot has left in this roll" (two above <see cref="SimConfig.ReadyHoldTicks"/>, one above the sprint pull's latch
    /// <see cref="FirstShot.LatchTicks"/>): set only during a roll under move fire, read back as the hold once the roll is over.
    /// </summary>
    public static int RollMarkTicks(SimConfig c)
    {
        System.Diagnostics.Debug.Assert(c.ReadyHoldTicks + 2 <= SimConfig.MaxReadyTicks, "move fire: the roll mark needs ReadyHoldTicks two below the u16 ceiling");
        return Math.Min(c.ReadyHoldTicks + 2, SimConfig.MaxReadyTicks);
    }

    /// <summary>Whether <paramref name="s"/> (after its last tick) is in a roll in which a shot has already left (only under <see cref="SimConfig.MoveFire"/>).</summary>
    public static bool RollMarked(PlayerState s, SimConfig c) => c.MoveFire && s.EvadeTicks > 0 && s.ReadyTicks == RollMarkTicks(c);

    /// <summary>
    /// Whether an input carries a converged shot: a real camera ray, which the client sends as an origin offset from the eye (<see cref="PlayerInput.WithShot"/>; its direction offsets come with it).
    /// Only the origin offset counts: a Classic bot's aim error sets <see cref="PlayerInput.ShotYawOffset"/> and <see cref="PlayerInput.ShotPitchOffset"/> alone (ClassicBotBrain.BotAim) and is no
    /// camera ray. Only such a shot takes move fire's on-target rules in the world (the origin from the eye before the tick's move, a projectile along the view): a bot's or an AI puppet's input
    /// carries no origin offset and keeps the eye and heading it had.
    /// </summary>
    public static bool Converged(PlayerInput input) => input.Sanitized().ShotOrigin != System.Numerics.Vector3.Zero;

    /// <summary>
    /// The state a shot fired on a tick is resolved from (hit-scan origin, projectile launch; the server's <c>World.Step</c> and the client's own-shot picture both use it): under
    /// <see cref="SimConfig.MoveFire"/> a converged shot (<see cref="Converged"/>) of a body alive before the tick leaves from the position before the tick's move (the eye the client converged its
    /// ray on), with everything else (the scatter, the pitch) the state after the tick's; otherwise the state after the tick (<paramref name="next"/>), as before move fire.
    /// </summary>
    /// <param name="before">The state before the tick (the client: the predicted state after the tick before).</param>
    /// <param name="next">The state after the tick.</param>
    public static PlayerState AimedFrom(PlayerState before, PlayerState next, PlayerInput input, SimConfig c) =>
        c.MoveFire && before.Alive && Converged(input) ? next with { Position = before.Position } : next;

    /// <summary>
    /// The hit-scan ray of a shot fired on a tick, as the server resolves it (<see cref="AimedFrom"/>, <see cref="Combat.ShotOrigin"/>, <see cref="Combat.ShotDirection(PlayerInput, SimConfig, PlayerState)"/>):
    /// the client's own-shot picture draws this (NetworkView.Bullets: <c>SentShotRay</c>). <paramref name="before"/> null: the state after the tick only (no state before is known).
    /// </summary>
    /// <remarks>
    /// barrel-shots-1213: while <see cref="BarrelShots.Active"/>, the barrel ray of the weapon in hand (<see cref="BarrelShots.WeaponRay"/>; hit-scan: <see cref="BarrelShots.HitScan"/>, the muzzle toward
    /// the crosshair ray's first stop among the level and <paramref name="targets"/>, the client's drawn players; null targets: the level only). Who a hit-scan shot hits still lies along the crosshair
    /// ray (<see cref="Combat.ShotOrigin"/>, <see cref="Combat.ShotDirection(PlayerInput, SimConfig, PlayerState)"/>); this ray is the tracer's line from the muzzle. A blocked barrel's ray is returned as it is (its origin is the muzzle; the world resolves it as a hit on
    /// the cover: callers that draw it ask <see cref="BarrelShots.WeaponRay"/> for <see cref="BarrelRay.Blocked"/>).
    /// </remarks>
    public static (System.Numerics.Vector3 Origin, System.Numerics.Vector3 Direction) ShotRay(PlayerState? before, PlayerState next, PlayerInput input, SimConfig c, CollisionWorld? world = null,
        AimTargets? targets = null, int stage = 0)
    {
        var from = before is { } b ? AimedFrom(b, next, input, c) : next;
        if (BarrelShots.Active(c) && Loadouts.InHand(c, from) is { } weapon && BarrelShots.WeaponRay(from, input, c, world, targets, weapon, stage) is { } barrel)
            return (barrel.Origin, barrel.Direction);
        return (Combat.ShotOrigin(from, input, c, world), Combat.ShotDirection(input, c, from));
    }

    /// <summary>
    /// Whether the weapon in hand could carry a trigger held through a move's end into fire (review MIN-2): a weapon, not mid-switch, not overheated or venting, a round in the clip and no
    /// reload taking it. Only then does the move's end latch the sprint pull (<see cref="FirstShot.LatchTicks"/>); a dry or overheated weapon lets the sprint take over as before.
    /// </summary>
    public static bool CanCarry(WeaponSpec? weapon, float switchLeft, int clip, bool overheated, bool venting, float reloadLeft) =>
        weapon is not null && switchLeft <= 0f && !overheated && !venting && clip > 0 && !(reloadLeft > 0f && weapon.Recharge is null);

    /// <summary><see cref="PlayerState.ReadyTicks"/> as the weapon-up count: the roll mark reads as the hold (a shot has just left), the evade's trigger lock as down (no shot has left), everything else as it is.</summary>
    public static int ReadyCount(PlayerState s, SimConfig c) => c.MoveFire && s.ReadyTicks == RollMarkTicks(c) ? c.ReadyHoldTicks : TriggerLocked(s, c) ? 0 : s.ReadyTicks;

    /// <summary>
    /// The value of <see cref="PlayerState.ReadyTicks"/> that marks "the trigger was held through a no-shot evade and is not let go yet" (only under <see cref="SimConfig.MoveFireNoEvadeShot"/>;
    /// batch 4, owner 2026-12-05 "No shot at all": a trigger held through the roll's end does not fire until it is released and pressed again, a full-auto weapon's too). The u16 ceiling
    /// (<see cref="SimConfig.MaxReadyTicks"/>, <see cref="TriggerLockValue"/>), the same for every config, so the readers without a config (the slim record's "weapon up" bit, the client's poses)
    /// read it as the weapon down (<see cref="ReadyUp"/>; batch 4 round 3, review S2). Exact on the wire (the own record's u16), so the client's reconcile keeps it; no new field.
    /// </summary>
    public static int TriggerLockTicks(SimConfig c)
    {
        System.Diagnostics.Debug.Assert(c.ReadyHoldTicks + 3 <= SimConfig.MaxReadyTicks, "move fire: the trigger lock needs ReadyHoldTicks below the u16 ceiling");
        return TriggerLockValue;
    }

    /// <summary>The trigger lock's value of <see cref="PlayerState.ReadyTicks"/> (<see cref="TriggerLockTicks"/>): the u16 ceiling, which no hold reaches (the data's hold is 300).</summary>
    public const int TriggerLockValue = SimConfig.MaxReadyTicks;

    /// <summary>
    /// Whether <see cref="PlayerState.ReadyTicks"/> says the weapon is up, read without a config (the slim record's bit, the client's ready poses): above 0 and not the evade's trigger lock
    /// (<see cref="TriggerLockValue"/>), which is the weapon down (batch 4 round 3, review S2).
    /// </summary>
    public static bool ReadyUp(PlayerState s) => s.ReadyTicks > 0 && s.ReadyTicks != TriggerLockValue;

    /// <summary>Whether <paramref name="s"/> (after its last tick) carries the evade's trigger lock (<see cref="TriggerLockTicks"/>): only under <see cref="SimConfig.MoveFireNoEvadeShot"/>.</summary>
    public static bool TriggerLocked(PlayerState s, SimConfig c) => c.MoveFireNoEvadeShot && s.ReadyTicks == TriggerLockTicks(c);
}

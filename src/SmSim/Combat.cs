using System.Numerics;

namespace SmSim;

public enum HitZone : byte { None = 0, Body = 1, Head = 2 }

/// <summary>
/// What one player's tick produced for the world to resolve: a shot that left the barrel (<see cref="ShotStage"/> names
/// it as <see cref="Shots"/> does: 0 basic, k the charge stage k − 1), the melee combo step whose hit lands (0 none), and
/// a remote detonation request (the reload input with grenades out).
/// </summary>
/// <paramref name="Threw"/>: the player's equipment item left the hand this tick (the world launches its projectile).
/// <paramref name="Jump"/>: what the player's jump pack did this tick (lift-off, dive, landing, impact).
/// <paramref name="MeleeHeavy"/>: <see cref="MeleeHitStep"/> indexes the heavy strikes (M28).
/// <paramref name="SlashHit"/>: protocol 30, the jump pack's sword slash hits this tick (<see cref="JumpPack.SlashHits"/>; the world resolves the cone).
public readonly record struct SelfEvents(bool Fired, int ShotStage, int MeleeHitStep, bool Detonate, bool Threw = false, JumpEventKind Jump = JumpEventKind.None, bool MeleeHeavy = false,
    bool SlashHit = false);

/// <summary>
/// Weapon (bolter), health and armour shield rules. Values come from <see cref="SimConfig"/>, read from the install
/// (wargear <c>sm_mp_ranged_bolter</c>, player blueprint <c>health_ext</c>). How they combine is partly **inferred**
/// (spec/behavior.md): shots wear the regenerating armour shield down first at its own multipliers, the remainder goes
/// to health at the health multipliers; damage falls off linearly between the file's fall-off points.
/// </summary>
public static class Combat
{
    /// <summary>The blast with its reach (radius and fall-off distances) times <paramref name="scale"/> (Musou Mode's doubled frag, owner 2026-11-09; <see cref="SimConfig.ThrownBlastScale"/>); damage and shares unchanged.</summary>
    public static SplashSpec ScaledReach(SplashSpec splash, float scale) =>
        splash with { Radius = splash.Radius * scale, FallOff = splash.FallOff.Select(pt => pt with { Distance = pt.Distance * scale }).ToArray() };

    /// <summary>
    /// A fresh life for the player's class and loadout (<see cref="PlayerState.Class"/> and the choices, kept; a choice
    /// not valid for the class becomes the class default): full health, shield and ammunition for both weapons, no heat,
    /// the primary in hand (the pistol when there is no primary).
    /// </summary>
    public static PlayerState Respawned(PlayerState s, SimConfig c)
    {
        s = Loadouts.Resolved(c, s);
        var primary = Loadouts.Weapon(c, s, WeaponSlot.Ranged);
        var pistol = Loadouts.Weapon(c, s, WeaponSlot.Pistol);
        var slot = primary is null && pistol is not null ? WeaponSlot.Pistol : WeaponSlot.Ranged;
        var inHand = slot == WeaponSlot.Ranged ? primary : pistol;
        var other = Loadouts.Weapon(c, s, Loadouts.Other(slot));
        var third = Loadouts.Weapon(c, s, Loadouts.Third(slot));   // protocol 44: the second primary (Weapon Versatility) or the primary
        var body = Loadouts.Body(c, s);   // M43: the perks' health and shield (Iron Halo)
        return s with
        {
            Alive = true, Health = body.HealthMax, Shield = body.ShieldMax, BurstLeft = 0,
            Slot = slot, Clip = inHand?.ClipSize ?? 0, Reserve = inHand?.ReserveSize ?? 0,
            OtherClip = other?.ClipSize ?? 0, OtherReserve = other?.ReserveSize ?? 0, SwitchLeft = 0,
            ThirdClip = third?.ClipSize ?? 0, ThirdReserve = third?.ReserveSize ?? 0, ThirdHeat = 0, ThirdOverheated = false, ThirdSinceHeat = 0,
            Cooldown = 0, OtherCooldown = 0, ThirdCooldown = 0, ReloadLeft = 0, OtherReloadLeft = 0, ThirdReloadLeft = 0, SinceDamage = 0, HealthRegenWaived = false, RespawnLeft = 0, Velocity = Vector3.Zero, Grounded = true,
            MeleeStep = 0, MeleeTime = 0, MeleeQueued = false, MeleeDirection = EvadeDirection.Forward, MeleeLock = 0f,
            Heat = 0, Overheated = false, SinceHeat = 0, OtherHeat = 0, OtherOverheated = false, OtherSinceHeat = 0,
            Charging = false, ChargeTime = 0, PendingShot = 0, PendingLeft = 0,
            Grenades = Loadouts.Equipment(c, s)?.SpawnCount ?? 0, GrenadeCooldown = 0, Throwing = false, ThrowTime = 0, StimLeft = 0, FireBoostLeft = 0,
            Jump = JumpPhase.None, JumpTicks = 0, JumpMark = 0, JumpHolding = false, JumpLandMoving = false, JumpCut = false, JumpSmall = false, JumpAirOpen = false, JumpSlash = false, Aiming = false,
            JumpPower = Loadouts.JumpPack(c, s)?.MaxPower ?? 0f,
            EvadeTicks = 0, EvadeDirection = EvadeDirection.Forward, EvadeLock = 0, EvadeLanded = false, JumpDashDirection = EvadeDirection.Forward,
            MeleeHeavy = false, MeleeQueuedHeavy = false,
            Reaction = ReactionKind.None, ReactionDirection = ReactionDirection.Front, ReactionTicks = 0, PushYaw = 0, PushDistance = 0, PushTicks = 0, BlindTicks = 0,
            Rush = RushPhase.None, RushTicks = 0, RushLock = 0, ReadyTicks = 0, RaiseTicks = 0,
            Brace = BracePhase.None, BraceTicks = 0, Venting = false,
            SpreadBloom = 0f, SpreadSince = 0f, SpreadYaw = 0f, SpreadPitch = 0f,   // weapons/spread: a respawn (a round restart too) rests the weapon
            FlinchTicks = 0,   // sim/light-melee-flinch
            Buffered = BufferedAction.None, BufferTicks = 0, BufferedCharge = false,   // feel/buffer-speed
            SprintStop = false,   // feel/locks-sprint-stop
            SprintRampTicks = 0,   // sprint-ramp-1213
        };
    }

    /// <summary>sim/stab-key (protocol 81): the 1-based index in a heavy list of the strike the stab key starts (<see cref="MeleeStep.Stab"/>), or 0 when the weapon has none.</summary>
    public static int StabIndex(IReadOnlyList<MeleeStep> heavy)
    {
        for (int i = 0; i < heavy.Count; i++) if (heavy[i].Stab) return i + 1;
        return 0;
    }

    /// <summary>The attack step the player is in (light or heavy list by <see cref="PlayerState.MeleeHeavy"/>), or null.</summary>
    public static MeleeStep? MeleeStepOf(SimConfig c, PlayerState s)
    {
        var list = s.MeleeHeavy ? Loadouts.MeleeHeavy(c, s) : Loadouts.Melee(c, s);
        return s.MeleeStep >= 1 && s.MeleeStep <= list.Count ? list[s.MeleeStep - 1] : null;
    }

    /// <summary>Tolerance, in seconds, for comparing an accumulated timer with a delay (sums of 1/TickRate are inexact).</summary>
    const float TimeEpsilon = 1e-5f;

    /// <summary>
    /// One tick of a weapon's heat (in hand or holstered) before any shot of this tick. Rules (provisional; spec/behavior.md):
    /// the tick covers the time (before, after] since the last heat gain, before = <paramref name="since"/>, after =
    /// before + dt. The delay is <see cref="HeatSpec.CoolDelay"/>, or <see cref="HeatSpec.CoolDelayAfterOverheat"/> while
    /// overheated. Heat falls by CoolRate × the part of the tick after the delay: max(0, min(dt, after − delay)), with
    /// differences within 1e-5 s snapped to 0 or dt (so a delay of a whole number of ticks gives whole-tick steps). Heat is
    /// clamped to [0, Overheat]; once it is at or below <see cref="HeatSpec.Recovery"/>, the weapon is no longer
    /// overheated. Without a spec, heat is 0 and nothing is tracked.
    /// </summary>
    public static (float Heat, bool Overheated, float Since) Cool(HeatSpec? spec, float heat, bool overheated, float since, float dt)
    {
        if (spec is null) return (0f, false, 0f);
        float delay = overheated ? spec.CoolDelayAfterOverheat : spec.CoolDelay;
        float after = since + dt;
        float cooling = after - delay;
        if (cooling <= TimeEpsilon) cooling = 0f;
        else if (cooling >= dt - TimeEpsilon) cooling = dt;
        heat = Math.Clamp(heat - spec.CoolRate * cooling, 0f, spec.Overheat);
        if (overheated && heat <= spec.Recovery) overheated = false;
        return (heat, overheated, after);
    }

    /// <summary>A shot's heat: PerShot more (clamped to Overheat), the delay restarts, and reaching Overheat overheats the weapon.</summary>
    public static (float Heat, bool Overheated, float Since) AddShotHeat(HeatSpec? spec, float heat, bool overheated)
    {
        if (spec is null) return (0f, false, 0f);
        heat = Math.Min(spec.Overheat, heat + spec.PerShot);
        return (heat, overheated || heat >= spec.Overheat, 0f);
    }

    /// <summary>Death: no health or shield, the respawn timer starts, and any reload, switch, melee attack, charge, pending charged shot, raise, evade, reaction or blindness stops.</summary>
    public static PlayerState Killed(PlayerState s, SimConfig c) => s with
    {
        ReadyTicks = 0, RaiseTicks = 0, BurstLeft = 0,
        MeleeHeavy = false, MeleeQueuedHeavy = false,
        Reaction = ReactionKind.None, ReactionDirection = ReactionDirection.Front, ReactionTicks = 0, PushYaw = 0, PushDistance = 0, PushTicks = 0, BlindTicks = 0,
        Rush = RushPhase.None, RushTicks = 0, RushLock = 0,
        Alive = false, Health = 0f, Shield = 0f, RespawnLeft = Loadouts.RespawnTime(c, s), Velocity = Vector3.Zero, ReloadLeft = 0f, OtherReloadLeft = 0f, ThirdReloadLeft = 0f, SwitchLeft = 0f,
        MeleeStep = 0, MeleeTime = 0f, MeleeQueued = false, MeleeDirection = EvadeDirection.Forward, MeleeLock = 0f,   // fix/dead-melee-direction: it outlived the attack and the reader refuses that
        Charging = false, ChargeTime = 0f, PendingShot = 0, PendingLeft = 0f, Throwing = false, ThrowTime = 0f, StimLeft = 0f, FireBoostLeft = 0f,
        Jump = JumpPhase.None, JumpTicks = 0, JumpMark = 0, JumpHolding = false, JumpLandMoving = false, JumpCut = false, JumpSmall = false, JumpAirOpen = false, JumpSlash = false, Aiming = false,
        EvadeTicks = 0, EvadeDirection = EvadeDirection.Forward, EvadeLock = 0, EvadeLanded = false, JumpDashDirection = EvadeDirection.Forward,
        Brace = BracePhase.None, BraceTicks = 0, Venting = false,
        Buffered = BufferedAction.None, BufferTicks = 0, BufferedCharge = false, SprintStop = false, SprintRampTicks = 0,
    };

    /// <summary>
    /// feel/locks-sprint-stop: when movement input applies again during attack <paramref name="m"/> (seconds from its start): its
    /// <see cref="MeleeStep.MoveAt"/> × <see cref="SimConfig.ActionLockScale"/> (<see cref="SimConfig.LockTime"/>).
    /// </summary>
    public static float MoveAtOf(MeleeStep m, SimConfig c) => c.LockTime(m.MoveAt);

    /// <summary>
    /// feel/locks-sprint-stop: whether a Jump press this tick ends attack <paramref name="m"/>, given the attack time <paramref name="played"/> before the tick:
    /// from <see cref="MeleeStep.EvadeAt"/> × the lock scale, but the scale never opens the branch before the attack's hit has landed when the data opens it after
    /// the hit (<see cref="MeleeGateAt"/>). Never without a branch.
    /// </summary>
    public static bool MeleeEvadeOpen(MeleeStep m, float played, SimConfig c)
    {
        if (!float.IsFinite(m.EvadeAt) || played + TimeEpsilon < c.LockTime(m.EvadeAt)) return false;
        return m.EvadeAt < m.HitTime ? played + TimeEpsilon >= m.EvadeAt : played >= m.HitTime;
    }

    /// <summary>
    /// feel/locks-sprint-stop: the attack time from which <see cref="MeleeEvadeOpen"/> lets a Jump press end attack <paramref name="m"/>: <see cref="MeleeStep.EvadeAt"/>
    /// × the lock scale, at least the hit (<see cref="MeleeStep.HitTime"/>) when the data's branch opens after it, else the data's branch; infinity without one.
    /// </summary>
    public static float MeleeGateAt(MeleeStep m, SimConfig c) =>
        !float.IsFinite(m.EvadeAt) ? float.PositiveInfinity : MathF.Max(c.LockTime(m.EvadeAt), MathF.Min(m.EvadeAt, m.HitTime));

    /// <summary>
    /// feel/locks-sprint-stop: whether the player's throw still keeps an evade from starting: throwing, with less played than
    /// <see cref="SimConfig.ThrowDuration"/> × the lock scale (never before the release: the item always leaves). An evade that starts ends the throw.
    /// </summary>
    public static bool ThrowHolds(PlayerState s, SimConfig c) =>
        s.Throwing && (Loadouts.Equipment(c, s) is var item) && s.ThrowTime + TimeEpsilon
            < MathF.Max(c.LockTime(item?.DurationOf(c) ?? c.ThrowDuration), item?.ReleaseAt(c) ?? c.ThrowRelease);   // perks/inert-2: a stim's use has its own times

    /// <summary>
    /// The charge stage reached after <paramref name="chargeTime"/> seconds (1-based; 0: none): the last stage whose
    /// MinTime × <see cref="ChargeSpec.MinTimeMultiplier"/> is at most the time (within 1e-5 s). With
    /// <paramref name="firing"/>, only stages with a shot count (the shot a release fires).
    /// </summary>
    public static int ChargeStage(ChargeSpec? charge, float chargeTime, bool firing)
    {
        if (charge is null) return 0;
        int reached = 0;
        for (int i = 0; i < charge.Stages.Count; i++)
        {
            var st = charge.Stages[i];
            if (st.MinTime * charge.MinTimeMultiplier <= chargeTime + TimeEpsilon && (!firing || st.Shot is not null)) reached = i + 1;
        }
        return reached;
    }

    /// <summary>
    /// A blast's intensity at <paramref name="distance"/> from its centre: linear between the fall-off points (in file
    /// order, distances ascending), the first point's value before it, 0 beyond the last point; 1 without points
    /// (**interpretation**: the files do not say whether intensity steps or interpolates; spec/behavior.md).
    /// </summary>
    public static float SplashIntensity(IReadOnlyList<DistancePoint> points, float distance)
    {
        if (points.Count == 0) return 1f;
        if (distance <= points[0].Distance) return points[0].Value;
        for (int i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            if (distance > b.Distance) continue;
            float span = b.Distance - a.Distance;
            return span <= 1e-6f ? b.Value : a.Value + (b.Value - a.Value) * ((distance - a.Distance) / span);
        }
        return 0f;
    }

    /// <summary>
    /// A piecewise-linear table (points ascending by key) at <paramref name="key"/>: linear between points, the first value
    /// before the first point and the last value after the last; 0 without points. Used for the rigid-body wall reductions
    /// (by angle) and the cone's coverage multiplier (by coverage).
    /// </summary>
    public static float PointValue(IReadOnlyList<DistancePoint> points, float key)
    {
        if (points.Count == 0) return 0f;
        if (key <= points[0].Distance) return points[0].Value;
        for (int i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            if (key > b.Distance) continue;
            float span = b.Distance - a.Distance;
            return span <= 1e-6f ? b.Value : a.Value + (b.Value - a.Value) * ((key - a.Distance) / span);
        }
        return points[^1].Value;
    }

    /// <summary>
    /// The factor of gravity on a projectile that has travelled <paramref name="travelled"/>: the value of the last point
    /// at or before that distance (a step lookup; the first point's value before it); 1 without points (ours).
    /// </summary>
    public static float GravityFactor(IReadOnlyList<DistancePoint> points, float travelled)
    {
        if (points.Count == 0) return 1f;
        float factor = points[0].Value;
        for (int i = 1; i < points.Count && points[i].Distance <= travelled; i++) factor = points[i].Value;
        return factor;
    }

    /// <summary>
    /// Everything about one player's tick that does not involve others: movement, timers, regeneration, reloading,
    /// and spending ammunition on a shot. Pure, so client prediction reproduces it exactly. <paramref name="fired"/>
    /// says a shot left the barrel this tick; the world resolves what it hit. <paramref name="world"/> is the level's
    /// collision (null: flat ground at z = 0).
    /// </summary>
    public static PlayerState StepSelf(PlayerState s, PlayerInput input, SimConfig c, out bool fired, CollisionWorld? world = null)
        => StepSelf(s, input, c, out fired, out _, world);

    /// <summary>As <see cref="StepPlayer"/>, reporting only whether a shot left and the melee hit step.</summary>
    public static PlayerState StepSelf(PlayerState s, PlayerInput input, SimConfig c, out bool fired, out int meleeHitStep, CollisionWorld? world = null,
        IReadOnlyDictionary<int, PlayerState>? others = null)
    {
        var next = StepPlayer(s, input, c, out var events, world, others);
        fired = events.Fired;
        meleeHitStep = events.MeleeHitStep;
        return next;
    }

    /// <summary>
    /// One player's tick with everything the world resolves (<see cref="SelfEvents"/>): the shot (above), melee, charged fire and remote
    /// detonation. <see cref="SelfEvents.MeleeHitStep"/> is the combo step (1..N) whose hit lands this tick, or 0;
    /// the world resolves whom it hits. Melee rules (timings original per step, their combination **provisional**;
    /// spec/behavior.md): a melee press edge starts step 1 (cancelling a reload); during an attack a press before
    /// ComboClose is buffered and moves on to the next step (after the last: step 1) once the time reaches ComboOpen;
    /// the attack ends at Duration. Fire is ignored until RangedAt, after which it ends the attack and fires that tick;
    /// reload input is ignored during an attack. Movement input counts as zero until MoveAt; protocol 32 (feel/melee-lock): an attack with
    /// <see cref="MeleeStep.Reach"/> moves the body by its root motion along its heading (until MoveAt, and after it while the stick is idle),
    /// the heading turning to the locked target in its alignment window (<see cref="MeleeLock"/>; <paramref name="others"/> is the attacker's
    /// view of the other players at its input's view tick: the server's rewound world, the client's interpolated one; null: no lock).
    /// Each tick covers the attack time (before, after]: the hit lands in the tick whose interval contains HitTime.
    /// The combo is the player's class's (<see cref="ClassLoadout.Melee"/>; empty: a melee press does nothing).
    /// <para>
    /// Weapons (rules provisional; spec/behavior.md): the weapon in hand (<see cref="PlayerState.Slot"/>) fires, reloads
    /// and is ranged with its own <see cref="WeaponSpec"/> values. A full-automatic weapon fires while Fire is held, a
    /// semi-automatic one only on a press edge. A Switch press edge, when the class has both weapons, no melee attack is
    /// in progress and no switch is under way, puts the other weapon in hand at once (the ammunition states swap), drops
    /// any reload in progress, and blocks firing and reloading for <see cref="SimConfig.WeaponSwitchTime"/>; the first
    /// shot can leave in the tick that time is reached. Presses during an attack or a switch are ignored (not buffered).
    /// The weapons are the player's chosen ones (<see cref="Loadouts.InHand"/>), the combo its chosen one.
    /// </para>
    /// <para>
    /// Slot selection (M22, protocol 14; bindings from the user's knowledge of the original): a press edge of
    /// <see cref="InputButtons.SlotPistol"/> (key 1) or <see cref="InputButtons.SlotPrimary"/> (key 2) that names the slot not
    /// in hand, when that slot holds a weapon, is a switch request exactly like a Switch press edge (<see cref="SwitchRequested"/>):
    /// same blocking, same switch time, same evade branch. Naming the slot in hand, or an empty slot, does nothing (not even
    /// ending an evade). Within one tick a slot press overrides a Switch press, and a SlotPistol press overrides a SlotPrimary press.
    /// </para>
    /// <para>
    /// Heat (rules provisional; spec/behavior.md): each living tick, first both weapons cool (<see cref="Cool"/>), the
    /// holstered one included; a switch then swaps the heat states like the ammunition; an overheated weapon in hand
    /// neither fires nor starts a reload; a shot adds heat (<see cref="AddShotHeat"/>), so the shot that reaches Overheat
    /// still leaves. Dead players' heat is frozen; a respawn zeroes it.
    /// </para>
    /// <para>
    /// Charged fire (rules **interpretation**; spec/behavior.md): Fire drives it whichever ability holds the <see cref="ChargeSpec"/>
    /// (M31, owner's decision 2026-10-28: tap the trigger for the normal shot, hold it for the charged shot). A press edge of Fire
    /// starts a charge when the weapon could fire (no reload, overheat, switch, attack, pending shot; cooldown over) and the clip
    /// holds <see cref="ChargeSpec.AmmoToStart"/> (at least 1); a press that cannot start one (the lascannon with 1 round) fires
    /// the basic shot at once. Every tick the button is down counts one tick of
    /// <see cref="PlayerState.ChargeTime"/> (the press tick included) and adds the reached stage's HeatPerSecond × dt
    /// (restarting the cool-down delay); heat reaching Overheat overheats the weapon and cancels the charge. While charging,
    /// movement is scaled by the reached stage's MoveSpeedMultiplier. Releasing fires the last reached stage that has a shot
    /// (<see cref="ChargeStage"/>); none reached (a tap): the basic shot (the other ability). A shot with a FireDelay leaves that long after the
    /// release (<see cref="PlayerState.PendingShot"/>; the weapon does nothing else meanwhile). A charged shot uses
    /// AmmoCost (at most the clip), adds HeatPerShot and sets its cooldown. Reload input cancels a charge when
    /// <see cref="ChargeSpec.ReloadCancels"/> (and may start a reload in the same tick), else it is ignored while charging. A
    /// switch or a melee attack cancels a charge or a pending shot; so does death. No hold limit (MaxChargeTime unused).
    /// </para>
    /// <para>
    /// Remote detonation: with a <see cref="Shots.RemoteDetonated"/> weapon in hand (the grenade launcher), a Reload press
    /// edge while <see cref="PlayerState.ProjectilesOut"/> &gt; 0 asks the world to detonate them; that press is no reload
    /// request (nor a charge cancel) until the button is released (<see cref="PlayerState.DetonateHeld"/>);
    /// each basic shot of such a weapon counts one more, up to the projectile's MaxActive.
    /// </para>
    /// <para>
    /// Throwing (timings original, rules **interpretation**; spec/behavior.md): a <see cref="InputButtons.Grenade"/> press
    /// edge starts a throw of the player's equipment item when it carries one (<see cref="PlayerState.Grenades"/> &gt; 0), the
    /// item's cooldown is over, no melee attack (one starting this tick included), switch or pending charged shot is under way
    /// and no throw is in progress. Starting cancels a reload and a charge. The press tick is throw time 0; each later tick adds
    /// dt; the item leaves (one fewer carried, its cooldown starts, <see cref="SelfEvents.Threw"/>) in the tick whose interval
    /// contains <see cref="SimConfig.ThrowRelease"/>, and the throw ends at <see cref="SimConfig.ThrowDuration"/>. While
    /// throwing, the weapon neither fires, charges nor reloads, and melee and switch presses are ignored (not buffered).
    /// Death cancels a throw before its release (nothing is spent). Respawn refills to the item's spawn count.
    /// </para>
    /// <para>
    /// Recharging clips (<see cref="WeaponSpec.Recharge"/>, the melta; **interpretation**): no reload input; whenever the
    /// weapon is idle with its clip below capacity and reserve left (and it is not firing this tick), a recharge of
    /// <see cref="RechargeSpec.RoundTime"/> seconds starts and moves one round; it is lost like a reload (switch, melee, throw).
    /// </para>
    /// <para>
    /// Evade (M21; <see cref="Evade"/>): on a class with an <see cref="EvadeSpec"/> (no jump pack), a Jump press may start an
    /// evade roll. While it lasts, the weapon only finishes a reload or recharge in progress (no firing, charging, detonation
    /// or new reload), melee, throw and switch presses are ignored, aim mode is off, and the roll's motion replaces walking.
    /// Starting it cancels a charge and a pending charged shot.
    /// </para>
    /// <para>
    /// Raising the weapon (M31; owner's decision 2026-10-28: the first shot waits for the gun to come up; delays from the data,
    /// the rest **interpretation**, spec/behavior.md "Hip fire"): the weapon is up while <see cref="PlayerState.ReadyTicks"/> &gt; 0, in
    /// aim mode, and always for a weapon that does not wait (<see cref="WeaponSpec.WaitsToRaise"/>). A trigger press that would fire
    /// (or start a charge) with the weapon down starts a raise of <see cref="WeaponSpec.RaiseDelay"/> (in ticks, rounded up): the basic
    /// shot leaves in the tick the raise ends (presses meanwhile are lost; a charge runs on and a release during the raise fires the
    /// tap's basic shot when it ends). While a raise runs the weapon neither reloads nor fires otherwise and the Sprint bit is not applied.
    /// A shot, a charge, a raise or aim mode keep the weapon up for <see cref="SimConfig.ReadyHold"/>; an always-ready weapon is kept up every
    /// tick. Lowered at once (ready and raise cleared): a sprint (the Sprint bit applied with the stick forward on the ground), a weapon
    /// switch, a melee attack, a throw, an evade, a jump-pack jump's start, a ground pound, a reaction and the charge (bull rush). With <see cref="SimConfig.QuickdrawSwitch"/>
    /// (feel/grenades-quickdraw, the owner's feel) a switch does not lower it: the weapon it takes is kept up through the switch, so the first shot after it needs no raise.
    /// First shot (added content, Extended + Warfront; <see cref="SimConfig.InstantFirstShot"/>, <see cref="FirstShot"/>): no raise at all; a legal press fires (or starts its charge) on the tick that
    /// accepts it, the pistols' swing cancel fires on its tick (plasma pistol included), and a fresh press that really fires ends a ground sprint (the sprint pull). Lowering still clears the pose.
    /// </para>
    /// <para>
    /// Brace and vent (fidelity gap 7; <see cref="Brace"/>, <see cref="Vent"/>): with a brace weapon in hand (the heavy bolter) Reload changes
    /// stance; the stance masks the input first (<see cref="Brace.Mask"/>) and braced fire shoots <see cref="Brace.Braced"/>. With a vent weapon (the
    /// plasma weapons) Reload, or an overheat, vents its heat on top of the cooling while the player stands or walks (<see cref="Vent.Runs"/>, <see cref="Vent.Free"/>); an overheat's speed modifier scales the movement.
    /// </para>
    /// <para>
    /// Protocol 30: a melee press in a jump-pack dash's window starts the dash attack (<see cref="Rush.CanDashAttack"/>; a charge phase like the bull rush);
    /// a charge leaving the ground is held in the air (<see cref="Rush.Held"/>); a melee press in a jump below 8 m starts the sword slash's dive, whose hit
    /// this tick is <see cref="SelfEvents.SlashHit"/> (<see cref="JumpPack.SlashHits"/>); walking off an edge drops straight down (<see cref="Movement.Step"/>).
    /// </para>
    /// </summary>
    public static PlayerState StepPlayer(PlayerState s, PlayerInput input, SimConfig c, out SelfEvents events, CollisionWorld? world = null,
        IReadOnlyDictionary<int, PlayerState>? others = null)
    {
        if (s.DamageFresh) s = s with { DamageFresh = false };   // protocol 71: a new tick, a new damage mark (the server's tick and the client's prediction alike)
        // feel/buffer-speed: a buffered press is replayed into the tick (InputBuffer.Begin) and the buffer updated from what started (InputBuffer.End).
        // A replayed melee press goes through the melee lock like a fresh one (the input's MeleeTarget is the tick's own).
        var buffer = InputBuffer.Begin(s, input, c);
        // cancel-editor (developer tools): the owner's edited cancel table (CancelGate); null, and nothing else here, with the default table, in Musou Mode and on a real server.
        var gate = CancelGate.Evaluate(s, input, c);
        bool gateEndedRush = false;
        if (gate is not null)
        {
            var beforeGate = buffer.State;
            buffer = buffer with { State = gate.Begin(buffer.State, c), Input = gate.Filter(buffer.Input) };
            gateEndedRush = beforeGate.Rush != RushPhase.None && buffer.State.Rush == RushPhase.None;   // batch 4 round 3: the table ended a charge or tackle this tick (move fire's exit, below)
        }
        // feel/jump-pack-2: a long buffered Jump press (held past the dash's decision) takes off committed to the small jump; whether the real button is down decides if it holds on.
        // sim/lascannon-shot-first (2026-11-17): a hop pressed with a lascannon shot due waits (at most 0.1 s, in the buffer) until the shot has left; this tick sees no Jump press.
        bool holdHop = LascannonShotFirst.Holds(c, buffer, buffer.Input);
        if (holdHop) buffer = buffer with { Input = buffer.Input with { Buttons = buffer.Input.Buttons & ~InputButtons.Jump } };
        var longJump = buffer.Replayed == BufferedAction.JumpLong ? ((input.Buttons & InputButtons.Jump) != 0 ? LongJump.Held : LongJump.Released) : LongJump.None;
        var next = StepPlayerCore(buffer.State, buffer.Input, c, out events, world, others, out int used, out int ventHold, longJump, gateEndedRush);
        next = InputBuffer.End(s, input, next, buffer, used, c, (gate?.Queue ?? 0) | (holdHop ? InputBuffer.Bit(BufferedAction.Jump) : 0) | ventHold, gate?.Block ?? 0);
        if (holdHop) next = next with { JumpHeld = (input.Buttons & InputButtons.Jump) != 0 };   // the real button's state, so the kept press replays as an edge
        if (gate is not null) next = gate.Restore(next, input);
        // Batch 4 round 3 (review S3): the evade's trigger lock rides the real button, not the tick's filtered input. A tick that masks Fire (a hit reaction, a brace, a swing, the gate, the charge's start)
        // would otherwise clear it and a full-auto trigger still held would fire with no new press after it. The lock goes on while the real trigger stays down and lapses only when it is let go.
        if (c.MoveFireNoEvadeShot && s.Alive && next.Alive && (input.Buttons & InputButtons.Fire) != 0 && MoveFire.TriggerLocked(s, c) && !MoveFire.TriggerLocked(next, c))
            next = next with { ReadyTicks = MoveFire.TriggerLockTicks(c), FireHeld = true };
        return Spread.After(s, next, input, c, events);   // weapons/spread: the bloom and this tick's shot's scatter (Spread.cs)
    }

    /// <param name="used">feel/buffer-speed: the actions whose press started something this tick (bits of <see cref="InputBuffer.Bit"/>; see <see cref="InputBuffer.Locked"/>).</param>
    /// <param name="ventHold">Vent anywhere's held press (<see cref="Vent.HeldPress"/>): the Reload bit when this tick's vent press waits for the trigger (kept as a queued press), else 0.</param>
    static PlayerState StepPlayerCore(PlayerState s, PlayerInput input, SimConfig c, out SelfEvents events, CollisionWorld? world,
        IReadOnlyDictionary<int, PlayerState>? others, out int used, out int ventHold, LongJump longJump = LongJump.None, bool gateEndedRush = false)
    {
        used = 0;
        ventHold = 0;
        var start = s;   // feel/locks-sprint-stop: the state after the last tick (whether a sprint stop may run: SprintStop.Continues)
        c = c.For(s.Class);   // Ork O4: the class's own body (speeds, health, shield, hit volumes); the config itself for every other class
        bool first = c.InstantFirstShot;   // first shot (added content, Extended + Warfront; FirstShot): false in the faithful game, Musou Mode and with --old-first-shot
        bool fired = false, detonate = false, hitHeavy = false;
        int shotStage = 0, meleeHitStep = 0;
        float dt = c.TickSeconds;
        float attackSpeed = Stims.AttackSpeed(c, s);   // Musou Mode's combat stims (owner 2026-11-09): 1.2 while they work, 1 everywhere else
        float meleeScale = c.MeleeClockScale;   // melee overhaul M1 (Extended + Warfront): the whole strike 1.5x; 1 exactly in the faithful game, Musou Mode alone and with --old-melee
        float meleeSpeed = attackSpeed * meleeScale;   // the melee clock's rate (the stims' and the overhaul's)
        // Melee repair g2 (review-1 R1): one tick of the strike's clock as its root motion, its move gate and the slam's steering read it: the clock's whole step under the overhaul, so the
        // steering window and the lunge's clip are covered without a gap; dt exactly without it (the faithful game and Musou Mode keep their reading, the stims' clock included).
        float meleeDt = meleeScale == 1f ? dt : dt * meleeSpeed;
        bool noHeat = Stims.NoHeat(c, s);               // the Dreadnought's Overcharge: the gun builds no heat while the power-up runs (heat built before cools as usual)
        bool freeAmmo = Stims.FreeAmmo(c, s);          // … and no round leaves the magazine
        // Added content's fire boost (Musou Mode's Rapid Fire powerup, owner 2026-11-10; PlayerState.FireBoostLeft): the guns fire SimConfig.FireBoost times as fast and spend nothing. 1 and never set in Classic PvP.
        float fireBoost = s.Alive && s.FireBoostLeft > 0f ? c.FireBoost : 1f;
        if (fireBoost > 1f) freeAmmo = true;
        var realButtons = input.Buttons;
        // The heavy bolter's braced stance (Brace; fidelity gap 7): its transition this tick, and the input as the stance lets it act
        // (the presses it takes are lost, as in a reaction; the held flags follow the real buttons, below).
        bool rawMeleePress = ((input.Buttons & InputButtons.Melee) != 0 && !s.MeleeHeld) || ((input.Buttons & InputButtons.MeleeHeavy) != 0 && !s.MeleeHeavyHeld);
        var brace = Brace.Begin(s, s.Alive ? Loadouts.InHand(c, s)?.Brace : null,
            (input.Buttons & InputButtons.Reload) != 0 && !s.ReloadHeld && !s.DetonateHeld,
            (input.Buttons & InputButtons.Jump) != 0 && !s.JumpHeld && Evade.StartsFromRest(s, Loadouts.Evade(c, s), rawMeleePress, c), c);
        // A Reload press that entered or left the stance (feel/buffer-speed: used).
        if ((s.Brace == BracePhase.None && brace.Phase == BracePhase.Entering) || (s.Brace == BracePhase.Braced && brace.Phase == BracePhase.Exiting)) used |= InputBuffer.Bit(BufferedAction.Reload);
        var unmasked = input;
        input = Brace.Mask(input, brace);
        bool braceMasked = input != unmasked;
        bool meleeDown = (input.Buttons & InputButtons.Melee) != 0;
        bool meleePress = meleeDown && !s.MeleeHeld;
        bool heavyDown = (input.Buttons & InputButtons.MeleeHeavy) != 0;
        bool heavyPress = heavyDown && !s.MeleeHeavyHeld;
        // sim/stab-key (owner, 2026-11-17; protocol 81): the direct stab. The client holds the bit for a few ticks after a press of the key; from rest it starts the stab (the heavy list's MeleeStep.Stab) on its own. Never a charge, never queued.
        bool stabPress = (input.Buttons & InputButtons.Stab) != 0 && StabIndex(Loadouts.MeleeHeavy(c, s)) > 0;
        bool fireDown = (input.Buttons & InputButtons.Fire) != 0;
        bool firePress = fireDown && !s.FireHeld;
        bool switchDown = (input.Buttons & InputButtons.Switch) != 0;
        bool slotPistolDown = (input.Buttons & InputButtons.SlotPistol) != 0;
        bool slotPrimaryDown = (input.Buttons & InputButtons.SlotPrimary) != 0;
        bool slotSecondDown = (input.Buttons & InputButtons.SlotSecond) != 0;
        // A toggle press, or a slot press naming a holstered weapon: one switch request, under the same rules below (protocol 44: to the slot SwitchTarget names).
        var switchTo = SwitchTarget(c, s, switchDown && !s.SwitchHeld, slotPistolDown && !s.SlotPistolHeld, slotPrimaryDown && !s.SlotPrimaryHeld, slotSecondDown && !s.SlotSecondHeld);
        bool switchPress = switchTo is not null;
        bool reloadDown = (input.Buttons & InputButtons.Reload) != 0;
        bool reloadPress = reloadDown && !s.ReloadHeld;
        bool grenadeDown = (input.Buttons & InputButtons.Grenade) != 0;
        bool grenadePress = grenadeDown && !s.GrenadeHeld;
        bool jumpDown = (input.Buttons & InputButtons.Jump) != 0;
        bool threw = false;
        // A Reload press that detonated grenades is not a reload request until the button is released.
        bool reloadBlocked = s.DetonateHeld && reloadDown;
        if (!s.Alive)
        {
            // Dead players do not move or act; the world respawns them when RespawnLeft reaches 0.
            events = default;
            return s with
            {
                RespawnLeft = MathF.Max(0f, s.RespawnLeft - dt), Velocity = Vector3.Zero, MeleeHeld = meleeDown, MeleeStep = 0, MeleeTime = 0f, MeleeQueued = false, MeleeLock = 0f,
                FireHeld = fireDown, SwitchHeld = switchDown, SlotPistolHeld = slotPistolDown, SlotPrimaryHeld = slotPrimaryDown, SlotSecondHeld = slotSecondDown, SwitchLeft = 0f,
                ReloadHeld = reloadDown, Charging = false, ChargeTime = 0f, PendingShot = 0, PendingLeft = 0f, ReadyTicks = 0, RaiseTicks = 0,
                DetonateHeld = reloadBlocked, GrenadeHeld = grenadeDown, Throwing = false, ThrowTime = 0f, StimLeft = 0f, FireBoostLeft = 0f, JumpHeld = jumpDown,
                GrenadeCooldown = MathF.Max(0f, s.GrenadeCooldown - dt), Aiming = false,
                MeleeHeavyHeld = heavyDown, MeleeHeavy = false, MeleeQueuedHeavy = false,
            };
        }

        // Move fire (added content, Extended + Warfront; item 1b, owner 2026-12-01; MoveFire): hip fire never cuts an action, the shot happens during it. False in the faithful game, Musou Mode alone,
        // with --old-first-shot and with --old-move-fire. mfPistol: a pistol-family weapon in hand (the slot rule), which also fires during the roll, the hops and the jump-pack dash.
        bool mf = c.MoveFire;
        // Batch 4 (owner 2026-12-05, SimConfig.MoveFireNoEvadeShot; Classic PvP only): no shot at all in the roll, the heavy hop and the Ork side hop, and fire ends no evade; only the jump-pack
        // hop (the dash evade) keeps a pistol's move fire. Musou Mode and Warfront keep the 2026-12-01 rules (a pistol fires in every evade).
        bool mfEvades = c.MoveFireNoEvadeShot;
        bool mfPistol = mf && MoveFire.PistolInHand(s, Loadouts.InHand(c, s)) && (!mfEvades || Loadouts.Evade(c, s) is { Dash: true });
        // A hit reaction (Reaction; M28): over (by time, or ended by a Jump, melee or stick input from its branch times), or
        // holding this tick: then the tick runs with no movement and no buttons (presses are lost), and the knockback moves the body.
        var sanitized = input.Sanitized();
        // sim/evade-cooldowns: a Jump press the evade's cooldown refuses ends nothing and starts nothing (it only waits in the input buffer): not a reaction or a
        // charge at their Jump branches, not a take-off that a tap would leave with no dash.
        bool jumpPressed = jumpDown && !s.JumpHeld && !Evade.RefusesJump(s, Loadouts.JumpPack(c, s), longJump);
        // sim/jump-escape (protocol 62; the owner 2026-11-06): the Assault / Raptor's fresh Jump press ends any reaction and any throw at once (JumpEscape), even one the evade's
        // cooldown refuses (the press then waits in the input buffer as before); the melee attack and the charge follow below.
        bool jumpEscape = jumpDown && !s.JumpHeld && JumpEscape.Eligible(c, s);
        s = JumpEscape.Apply(s, c, jumpEscape);
        var (reacting, reacted) = Reaction.Begin(s, c, jumpPressed, meleePress || heavyPress || stabPress, sanitized.MoveX != 0f || sanitized.MoveY != 0f,
            anyInput: sanitized.MoveX != 0f || sanitized.MoveY != 0f || (input.Buttons & ~InputButtons.Execute) != InputButtons.None);   // executions X3 (X1 review): holding Execute never ends a reaction's tail
        s = reacted with { RushLock = Math.Max(0, reacted.RushLock - 1) };   // the charge's spacing counts down every living tick, as the evade's
        // The charge, i.e. the bull rush (Rush; M29): under way, ended by time or input, or started by a heavy press while running forward.
        // Protocol 30: also the dash attack (a melee press in a jump-pack dash's window), and a charge held in the air (Rush.Held).
        bool rushing = false, rushHeld = false, fireDropped = false, cancelStart = false;
        float cancelLock = 0f;
        // sim/hop-rules (protocol 72; the owner 2026-11-14): a fresh Jump press of a jump-pack class that ends a bull rush held in the air (a charge off a ledge) opens the air jump, and one that ends the
        // aerial tackle (the dash attack, any of its phases) starts the hop at once, past the hop's spacing (MeleeCancel clears both below).
        bool chargeOffLedge = false, tackleCancel = false;
        if (!reacting)
        {
            if (c.HopRules && jumpEscape) { chargeOffLedge = s.Rush == RushPhase.Rush && !s.Grounded; tackleCancel = Rush.IsDash(s.Rush); }
            // BR-02: the Tactical classes' charge is not ended by Fire (and fires nothing; below); every other class's is, as before.
            // sim/combat-2 (item 31, owner's decision 2026-10-30): W did not end the bull rush. feel/charge-no-cancel (protocol 53, the owner 2026-11-02: "movement keys should not end
            // the animation of the charge - the only way to end a charge movement is for it to hit an enemy or wall"): no stick direction ends the bull rush any more. What ends it
            // is still the clip's end, a hit or wall (its recoil), Jump, melee, a grenade, a reaction or death; the stick still ends the recoil, the dash attack's hit and its run-out.
            // charge-cancel (protocol 66): S (the stick held back) ends the bull rush again, a grenade nothing (below).
            // sim/no-fire-charging-all (protocol 48; owner 2026-10-31): neither Fire nor Aim ends the charge (for every class); only the stick (not W), a grenade, Jump,
            // melee or the clip's end do. They are ignored while it plays: no shot, no aim state (the camera stays), nothing buffered.
            // charge-cancel (protocol 66; the owner 2026-11-11): S held back ends the bull rush from its stick branch, tapped or held, and a Grenade press ends no charge phase
            // any more (with or without a grenade left: the press waits in the input buffer); SimConfig.ChargeBackCancel false: the protocol 65 rule (ChargeCancel.EndsAtBranch).
            bool other = ChargeCancel.EndsAtBranch(s, sanitized, grenadePress, c);
            // feel/melee-cancels (protocol 54): a melee press ends the hop or the bull rush and swings at once; the swing after it waits for the cancelled clip's end (MeleeCancel).
            // charge-melee-chain (protocol 70; the owner 2026-11-12: "if I charge, then right click for melee light attack mid charge, it should happen immediately"): a light press ends the bull rush on that very
            // tick (any class, any tick of it, its last included) and the swing starts at once, with no wait after it (MeleeCancel's cancel wait and the melee wait both skipped).
            // sim/sprint-melee-charge (protocol 77; the owner's recollection 2026-11-15, Classic PvP): a light press with Shift and W held on the ground is a charge press, never a swing (the swing needs Shift let go).
            bool sprintCharge = ChargeCancel.SprintMeleeStarts(c, s, input, meleePress);
            // sim/ledge-charge-cancel (protocol 77; the owner's recollection 2026-11-15, every mode): a light press in a charge held in the air (off a ledge) ends the charge's momentum at once; the swing's step goes the stick's way (the view without one).
            if (meleePress && ChargeCancel.MeleeEndsCharge(c, s) && Loadouts.Melee(c, s).Count > 0)
            {
                bool ledge = ChargeCancel.LedgeCancels(c, s);
                s = Rush.Cleared(s);
                if (ledge) s = s with { Velocity = new Vector3(0f, 0f, s.Velocity.Z) };
                cancelStart = true;
            }
            else if (MeleeCancel.Apply(s, c, meleePress, jumpPressed || jumpEscape, world) is { } cancel) { s = cancel.State; cancelLock = cancel.Lock; cancelStart = meleePress; }
            // charge-responsive (protocol 69; the owner 2026-11-12): a charge press once the attack under way has hit ends the attack and its combo and charges at once; the melee wait ends with it.
            if ((heavyPress || sprintCharge) && ChargeCancel.CanChargeFromMelee(c, s) && Loadouts.Rush(c, s) is { } meleeRush && s.RushLock == 0)
            {
                var ended = s with { MeleeStep = 0, MeleeTime = 0f, MeleeQueued = false, MeleeHeavy = false, MeleeQueuedHeavy = false, MeleeLock = 0f };
                if (Rush.CanStart(ended, input, meleeRush, c)) s = ended;
            }
            // Move fire (item 1b, owner 2026-12-01: "Only aiming down sights actually cancels any movement or action"): Aim ends the charge on the ground (the rush and its collision stop) on any tick
            // after its start, as the instant S cancel does (the clip's opening burst not carried on: Rush.Landed); aim mode starts on this tick (below). Never the aerial tackle or a charge held in the air.
            if (mf && (input.Buttons & InputButtons.Aim) != 0 && s.Rush is RushPhase.Rush or RushPhase.Collision && s.Grounded
                && (Loadouts.InHand(c, s) is not null || c.AimsWithoutWeapon(s.Class)))
                s = Rush.Landed(s, c);
            var rushBefore = s;
            var rush = Rush.Begin(s, input, c, heavyPress || sprintCharge, jumpPressed, meleePress, other, world);
            (rushing, rushHeld, s) = (rush.Active, rush.Held, rush.State);
            // Move fire: a charge's start (the bull rush or the aerial tackle) keeps the weapon's charge or charged shot under way; the trigger acts during the charge (below).
            if (mf && rush.Started) s = s with { Charging = rushBefore.Charging, ChargeTime = rushBefore.ChargeTime, PendingShot = rushBefore.PendingShot, PendingLeft = rushBefore.PendingLeft };
            if (sprintCharge)
            {
                if (rush.Started) used |= InputBuffer.Bit(BufferedAction.Melee);   // the press was the charge
                else if (!rush.Active) meleePress = false;   // refused (spacing, a swing under way): no swing; the press waits in the input buffer for Shift to be let go or the charge to be allowed
            }
            // A charge ended this tick by the stick, a grenade, Jump or melee before its clip's end is still the charge's tick: the trigger fires nothing in it.
            // Move fire: nothing is dropped (the trigger acted during the charge, so it acts on the tick the charge ends too).
            fireDropped = !mf && !rushing && rushBefore.Rush != RushPhase.None && Loadouts.Rush(c, rushBefore) is not null && Rush.MoveOf(c, rushBefore) is { } endMove
                && Rush.Time(rushBefore, c) + 1e-5f < endMove.End;
            // Batch 4 (the 12-05 cancel default, owner "Nothing until 0.3 s"): under move fire the trigger acts during the charge, but where the table closes the charge's Fire cell at its start
            // the start tick fires nothing either (the gate saw the state before the charge); a weapon charge carried into it is dropped as the gate's later ticks would drop it.
            if (mf && rush.Started && CancelGate.DropsFireOnStart(c, s)) fireDropped = true;
            if (rush.Started && c.ChargeAfterMelee && s.MeleeLock > 0f) s = s with { MeleeLock = 0f };   // charge-responsive: a swing may follow the charge at once (a melee press cancelling it keeps its own cancel wait)
            if (rush.Started) used |= InputBuffer.Bit(s.Rush == RushPhase.Rush ? BufferedAction.MeleeHeavy : BufferedAction.Melee);   // the bull rush or the dash attack
            // feel/melee-lock (protocol 32): the bull rush steers to its locked target, inside the charge's cone, while it still connects.
            if (rushing && !rushHeld && s.Rush == RushPhase.Rush && s.Grounded && Rush.Connecting(s, c)
                && MeleeLock.Target(s, sanitized, sanitized.MeleeTarget, others, c, world, s.RushTicks <= 1 ? MeleeLock.Phase.RushStart : MeleeLock.Phase.Rush) is { } rushTarget)
                // feel/charge-directions (protocol 39): a locked charge starts along the view (the stick's A / D offset only without a target) and steers from there.
                s = s with { Yaw = MeleeLock.Steer(rush.Started ? sanitized.Yaw : s.Yaw, MeleeLock.Offset(s, rushTarget), c) };
        }
        // sim/combat-pass (item 8; the owner's decision of 2026-10-30; protocol 49: Shift + W + F): A heavy press with Shift and W held that did not start a charge (the spacing
        // since the last one is not over, or the body is in the air) or a combo is under way) is never a stun strike, queued or struck: it is left unused, so the input buffer (0.3 s, an
        // estimate) replays it and the charge starts as soon as it is allowed (owner's follow-up decision).
        if (!rushing && heavyPress && Loadouts.Rush(c, s) is { } rushForKey && Rush.ChargeHeld(input, rushForKey)) heavyPress = false;
        // BR-02 (owner's recollection; for every class since protocol 48): nothing fires from the charge's start to its end. Fire is dropped from the input (below), and what a trigger
        // pressed just before had under way (a held charge, a delayed charged shot) is cancelled with the melee attacks'.
        // Move fire (item 1b, owner 2026-12-01: "ALL weapons hip-fire DURING them, with no cut"; reverses BR-02 for Extended and Warfront): every weapon's trigger acts during the charge (the rush,
        // its collision stop, a charge held in the air) and the aerial tackle; the other buttons are still ignored (Aim ended the charge above, or does nothing in the tackle), the motion is the charge's.
        // Batch 4 round 3 (owner 2026-12-05: "No shooting during a ledge charge"): under Classic's move-fire rules (SimConfig.MoveFireNoEvadeShot) a charge held in the air (off a ledge) takes no
        // shot at all, as the table's cell 7.6 (no) says; a weapon charge carried into it is cancelled. The stop phases (row 8) keep move fire.
        bool ledgeNoFire = mfEvades && rushing && s.Rush == RushPhase.Rush && (rushHeld || !s.Grounded);
        bool chargeFire = mf && rushing && !reacting && !ledgeNoFire;
        bool noFire = (rushing && (!mf || ledgeNoFire)) || fireDropped;
        if (fireDropped) fireDown = firePress = false;
        // Vent anywhere (plasma-vent-1206, SimConfig.VentAnywhere; Extended + Warfront): a Reload press in the charge (the bull rush, a ledge charge, the aerial tackle) still asks for a vent; the charge
        // ignores every other button as before. Read before the charge masks the buttons; a reaction still loses the press.
        bool ventAnywhere = c.VentAnywhere;
        bool chargeVentPress = ventAnywhere && rushing && !reacting && reloadPress && !reloadBlocked;
        if (reacting || rushing)
        {
            input = input with { MoveX = 0f, MoveY = 0f, Buttons = chargeFire ? input.Buttons & InputButtons.Fire : InputButtons.None };
            stabPress = false;
            bool keptDown = fireDown, keptPress = firePress;
            meleeDown = meleePress = heavyDown = heavyPress = fireDown = firePress = switchDown = slotPistolDown = slotPrimaryDown = slotSecondDown = switchPress = false;
            reloadDown = reloadPress = grenadeDown = grenadePress = jumpDown = reloadBlocked = false;
            if (chargeFire) (fireDown, firePress) = (keptDown, keptPress);
        }

        // feel/locks-sprint-stop: a Jump press from an attack's (scaled) BRANCH_Evade ends the attack, so the evade or the jump-pack take-off below starts in
        // this tick (MeleeEvadeOpen); the attack is kept when neither starts.
        var beforeJumpBranch = s;
        // sim/jump-escape (protocol 62): the Assault / Raptor's Jump press ends any attack at any time of its clip, and the attack is not given back when nothing takes the press.
        bool escapeMelee = jumpEscape && s.MeleeStep > 0;
        bool meleeJumpBranch = escapeMelee || (jumpDown && !s.JumpHeld && s.MeleeStep > 0 && MeleeStepOf(c, s) is { } branchStep && MeleeEvadeOpen(branchStep, s.MeleeTime, c));
        if (meleeJumpBranch) s = s with { MeleeStep = 0, MeleeTime = 0f, MeleeQueued = false, MeleeHeavy = false, MeleeQueuedHeavy = false };

        // Jump pack (JumpPack): timers, power, take-off, lift-off and pound start; in a jump melee presses start no attack.
        var pack = Loadouts.JumpPack(c, s);
        var evadeSpec = Loadouts.Evade(c, s);
        // M44: with a jump-pack dash (the pack classes' evade) a tap dashes, a hold jumps; no take-off during the dash's flight.
        float? dashAt = pack is not null && evadeSpec is { Dash: true } ? evadeSpec.ToJumpAt : null;
        // Protocol 30: the height above the ground decides a press in flight between the pound and the sword slash (probed only then).
        // feel/jump-pack: a slash press buffered in the take-off also probes (JumpPack.Begin; it fires on the tick after the lift-off).
        bool heldOver = s.JumpSlash && pack?.Slash is { Snappy: true } && s.Jump == JumpPhase.Ascent;
        float aboveGround = (meleePress || heldOver) && pack?.Slash is not null && JumpPack.InFlight(s.Jump) ? JumpPack.AboveGround(s, world) : float.PositiveInfinity;
        var jump = JumpPack.Begin(s, pack, jumpDown, jumpPressed && Evade.JumpAllowed(s, evadeSpec, c), meleePress, s.MeleeStep > 0, c, dashAt, aboveGround, longJump, escape: jumpEscape,
            airOpen: c.HopRules && ((s.JumpAirOpen && s.EvadeTicks == 0) || chargeOffLedge), hopNow: tackleCancel);
        if (jump.Started) used |= InputBuffer.Bit(BufferedAction.Jump);
        if (meleePress && (jump.PoundStart || (jump.Buffered && !(s.JumpSlash && s.Jump == JumpPhase.TakeOff)))) used |= InputBuffer.Bit(BufferedAction.Melee);   // the pound, the slash or its take-off buffer
        if (jump.BlocksMelee) { meleePress = false; heavyPress = false; stabPress = false; }
        bool jumpBusy = jump.Busy;   // dive and recovery: the weapon, switch and throw wait
        // Evade (Evade): end, chaining and start; while it lasts, melee, switch and throw presses do nothing.
        bool aimDown = (input.Buttons & InputButtons.Aim) != 0;
        // M44: the dash's direction is latched from the stick at the take-off's press (a key let go a tick before Space still counts).
        var dashDirection = dashAt is not null && jump.Started ? Evade.DirectionOf(input.Sanitized().MoveX, input.Sanitized().MoveY, evadeSpec!.Diagonals) : s.JumpDashDirection;
        // sim/roll-fire-pitch (protocol 51; the owner 2026-11-01: "ensure you can never shoot while the roll animation is playing"): on the Tactical classes' roll the
        // trigger does not end the evade at the data's BRANCH_ToRanged (RangedAt) any more; Aim and a grenade still do, the stick at BRANCH_Run as before.
        bool roll = IsRoll(evadeSpec);
        // Move fire (item 1b): a pistol's trigger ends no evade (the heavy hop's and the dash landing's RangedAt included); it fires during the move. Aim, a grenade and the stick still end it.
        // Batch 4 (mfEvades, Classic): the trigger ends no evade for any weapon ("remove firing canceling hopping": the heavy hop, the Ork side hop and the jump-pack hop's landing).
        var evade = Evade.Begin(s, evadeSpec, input.Sanitized(), jumpDown && !s.JumpHeld, meleePress || heavyPress || stabPress, switchPress, (fireDown && !roll && !mfPistol && !mfEvades) || aimDown || grenadePress, c,
            jump.DashStart, jump.Started, dashDirection, world, ignoreLock: tackleCancel && jump.DashStart,
            // Move fire (lead ruling 2026-12-01, the owner: "Only aiming down sights actually cancels any movement or action"): Aim ends the roll, the hops and the dash's landing on the tick it is
            // seen (aim mode on that tick, below), not at RangedAt; the dash's flight goes on (you aim while flying). Aim held when the move starts ends it on its second tick, as with the charge.
            aimNow: mf && aimDown && (Loadouts.InHand(c, s) is not null || c.AimsWithoutWeapon(s.Class)));
        if (meleeJumpBranch && !escapeMelee && !jump.Started && !evade.Started) s = beforeJumpBranch;   // nothing took the press: the attack goes on (not for the jump escape)
        bool evading = evade.Active;
        if (evade.Started) used |= InputBuffer.Bit(BufferedAction.Jump);
        if (evading) { meleePress = false; heavyPress = false; stabPress = false; switchPress = false; grenadePress = false; }
        var lightSteps = Loadouts.Melee(c, s);
        var heavySteps = Loadouts.MeleeHeavy(c, s);
        bool heavy = s.MeleeHeavy;
        var steps = heavy ? heavySteps : lightSteps;   // the list the attack step indexes
        var weapon = Loadouts.InHand(c, s);
        if (brace.Phase == BracePhase.Braced && weapon is { Brace: not null }) weapon = Brace.Braced(weapon);   // braced fire (fidelity gap 7)
        var holstered = Loadouts.Holstered(c, s);
        float switchLeft = s.SwitchLeft - dt;
        if (switchLeft <= 1e-6f) switchLeft = 0f;
        // Fire drives the weapon (M31, owner's decision 2026-10-28): on a charge weapon a press starts the charge and a tap's
        // release fires the basic shot (below); on any other weapon it is the basic trigger.
        var charge = weapon?.Charge is { Stages.Count: > 0, FiresOnPress: false } spec ? spec : null;   // sim/instant-fire: the lascannon has no charge to hold, its press fires
        bool chargeDown = charge is not null && fireDown;
        bool chargePress = charge is not null && firePress;
        bool basicDown = charge is null && fireDown;
        bool basicPress = charge is null && firePress;
        // Whether the trigger asks for a shot this tick (the shot still needs ammunition and the cooldown).
        bool shotWanted = weapon is not null && switchLeft <= 0f && (weapon.Trigger == TriggerKind.SemiAuto ? basicPress : basicDown);
        int step = s.MeleeStep >= 1 && s.MeleeStep <= steps.Count ? s.MeleeStep : 0;
        if (step == 0) { heavy = false; steps = lightSteps; }
        float time = step > 0 ? s.MeleeTime : 0f;
        bool queued = step > 0 && s.MeleeQueued;
        // feel/melee-cooldown (protocol 53; the owner 2026-11-02, classic PvP only): once an attack starts, no melee attack may start until that attack's combo window opens
        // (ComboOpen, when the next one of a string may follow), whatever ended it (a shot, a roll, a jump, a hit); firing may still cancel. Musou Mode has no such wait.
        bool musou = c.Extras.HasFlag(ContentExtras.Musou);
        float meleeLock = MathF.Max(0f, s.MeleeLock - dt * meleeScale);   // Musou never sets it but through a cancel (feel/melee-cancels). Melee overhaul: the wait (a strike's combo window, a cancel's clip end) runs on the melee clock
        meleeLock = MathF.Max(meleeLock, cancelLock);
        if (meleeLock <= TimeEpsilon) meleeLock = 0f;
        bool spam = c.MeleeSpam;   // Musou Mode (hook; the owner 2026-11-12): light attacks have no cooldown or delay
        if (spam) meleeLock = 0f;
        // sim/hop-rules (protocol 72; the owner 2026-11-14: "keep the cooldown on light combo attack melee swings but make a hop reduce it"): the hop's start cuts the melee wait still running (HopTuning.HopLock).
        if (c.HopRules && evade.Started && pack is not null && evadeSpec is { Dash: true }) meleeLock = HopTuning.HopLock(meleeLock, c);
        bool queuedHeavy = queued && s.MeleeQueuedHeavy;
        // sim/no-fire-while-sprinting (protocol 51; the owner 2026-11-01: "you should not be able to shoot while sprinting"): while the sprint is applied (Sprint held with
        // the stick forward, on the ground; not in aim mode, a jump-pack phase, an evade, a reaction, the charge, a brace, or a melee attack's movement lock) the trigger does
        // nothing for every weapon: no shot, no charge, no raise (nothing buffered). What a trigger had under way (a held charge, a pending charged shot, a raise and its shot,
        // a burst's later rounds) is cancelled below, so a release during the sprint fires nothing. The held trigger no longer takes the sprint away (M27's rule, superseded).
        // Whether the button is held stays the real one, so after the sprint a semi-automatic or charge weapon needs a new press; a full-auto trigger fires on.
        bool sprintWould = (input.Buttons & InputButtons.Sprint) != 0 && sanitized.MoveY > 0f && s.Grounded && !reacting && !rushing && !evading
            && jump.Phase == JumpPhase.None && !jump.Started && !(aimDown && (weapon is not null || c.AimsWithoutWeapon(s.Class))) && !(step > 0 && time < MoveAtOf(steps[step - 1], c));
        // Musou Mode's combat stims: the fire rate rises with the attack speed. With added content's fire boost (Musou's Rapid Fire) the two together never pass SimConfig.FireBoostCap
        // (owner 2026-11-10: "Cap at x2"); without it (always in Classic PvP) the stims' alone, the expression as before.
        // Warfront's attack-speed card raises that cap by the same factor (PlayerState.AttackSpeedBonus is 0 outside Warfront, so the cap is unchanged).
        // (Hoisted here, pure, for the first-shot predicate; used below as before.)
        float fireDt = fireBoost > 1f ? dt * MathF.Min(attackSpeed * fireBoost, c.FireBoostCap * (1f + s.AttackSpeedBonus)) : dt * attackSpeed;
        // sim/roll-fire-pitch (protocol 51; the owner 2026-11-01: "ensure you can never shoot while the roll animation is playing"): for the whole roll the trigger does
        // nothing for every weapon (no shot, no charge start, no raise; nothing buffered), and in the tick the stick, Aim or a grenade cuts the roll short (before its clip's
        // end) neither, as the charge's fireDropped. A charge or pending charged shot held into the roll is cancelled at its start (the M21 rule, below), a raise and a
        // burst's later rounds by the lowering. As with the sprint, the button's held state stays the real one: after the roll a full-auto trigger fires on, a
        // semi-automatic or charge weapon needs a new press. Only the roll: the heavies' hop and the jump-pack dash keep their rules (the owner named the roll).
        // Batch 4 (mfEvades, owner 2026-12-05 "No shot at all"): the heavy hop and the Ork side hop take the roll's rule too (every evade but the jump-pack hop).
        bool deadEvade = roll || (mfEvades && evadeSpec is { Dash: false });
        bool rollCut = deadEvade && !evade.Active && s.EvadeTicks > 0 && Evade.Move(s, c) is { } rollMove && Evade.Time(s, c) + 1e-5f < rollMove.Duration;
        // Move fire (item 1b): not for a pistol, which fires during the roll and on its cut tick (rifles and heavies keep this rule). Batch 4: mfPistol is false in Classic's dead evades.
        bool rollNoFire = deadEvade && (evading || rollCut) && !mfPistol;
        // Batch 4 (mfEvades; the card answer: "a trigger held through the roll's end does not fire until it is released and pressed again"): a trigger held in a dead evade stays locked after it,
        // full auto included, until it is let go (MoveFire.TriggerLockTicks in ReadyTicks; FireHeld keeps a semi-automatic or charge weapon waiting for a new press as before).
        bool lockHeld = mfEvades && fireDown && (rollNoFire || MoveFire.TriggerLocked(start, c));
        bool triggerLock = lockHeld && !rollNoFire;   // after the evade: the trigger does nothing, as in it
        // First shot (added content, Extended + Warfront; FirstShot): whether this tick's fresh trigger press really fires (or starts a charge) in the weapon branch below. Conservative: what may take
        // the weapon this tick blocks it (a throw, a dive, an evade, the charge, a switch request, a swing starting from rest: the rest tie L3, a melee attack that stays). Inside a swing only a pistol
        // (its cancel, below) or a strike past its RangedAt that nothing chains leaves a shot.
        bool firstLeaves = false;
        if (first)
        {
            bool strikeStays = step > 0 && (steps[step - 1].InPlace
                || (s.Slot != WeaponSlot.Pistol && (s.MeleeQueued || meleePress || heavyPress || stabPress || time + dt * meleeSpeed < steps[step - 1].RangedAt)));
            bool weaponBlocked = s.Throwing || grenadePress || jumpBusy || evading || reacting || rushing || noFire || rollNoFire || triggerLock || switchPress || strikeStays
                || (step == 0 && (meleePress || heavyPress || stabPress));
            firstLeaves = FirstShot.Leaves(s, weapon, charge, basicPress || chargePress, switchLeft, weaponBlocked, fireDt, reloadDown);
        }
        // First shot: the sprint pull. A fresh press that really fires ends the ground sprint and fires; while the trigger stays engaged (held, a charge, a charged shot due, a burst) the body runs,
        // remembered by the latch value of ReadyTicks (FirstShot.LatchTicks); on release the sprint resumes. Shift pressed onto a trigger already held sprints and blocks it (no latch): the faithful rule.
        bool engaged = (fireDown && !lockHeld) || s.Charging || s.PendingShot > 0 || (weapon is { Bursts: true } && s.BurstLeft > 0);
        // Move fire (item 1b, lead ruling 2026-12-01): on the tick a charge (the bull rush, its collision stop, the aerial tackle) or an evade (the roll, a hop, the dash) ends, a trigger still engaged
        // counts as latched, since the move overwrote the latch: with Shift + W held the sprint pull applies (the sprint stays off while the trigger is held) and the shot, charge, burst or full auto
        // goes on exactly as standing instead of being wiped by the sprint.
        // Only a weapon that could fire (review MIN-2: MoveFire.CanCarry; dry, overheated, venting, mid-switch or reloading: the sprint takes over as before). A rifle held through the roll (rollNoFire
        // on the cut tick) latches too (review MIN-1): the shot is still blocked on the cut tick, it fires from the next one. A move that ends inside the tick's step (a wall, a landing) latches below.
        // A bare Fire hold counts at a move's end only where a hold fires (review M-2, lead ruling): a full-auto weapon without a charge; a charge, a charged shot due or a burst count for every weapon.
        // A semi-automatic or a charge weapon whose charge the move cancelled, held through a move, sprints after it as before.
        bool holdFires = weapon is not null && charge is null && weapon.Trigger != TriggerKind.SemiAuto;
        bool exitEngaged = (fireDown && holdFires && !lockHeld) || s.Charging || s.PendingShot > 0 || (weapon is { Bursts: true } && s.BurstLeft > 0);
        // Batch 4 round 3 (owner card "Shoot at 0.3 s"): a charge the cancel table ended this tick (Fire or Aim in its window) is a move's end too (gateEndedRush: the state here is already past it),
        // so a trigger held with Shift + W latches and fires instead of turning into a sprint.
        bool exitTick = mf && ((start.Rush != RushPhase.None && !rushing) || (start.EvadeTicks > 0 && !evading) || (gateEndedRush && !rushing));
        bool moveExit = exitTick && MoveFire.CanCarry(weapon, switchLeft, s.Clip, s.Overheated, s.Venting, s.ReloadLeft);
        bool pull = first && sprintWould && (firstLeaves || (FirstShot.Latched(s, c) && engaged) || (moveExit && exitEngaged));
        bool sprintNoFire = sprintWould && !pull;
        // First shot: the pistols' swing cancel (bolt and plasma pistol) on the press tick, also on the tick a queued strike chains or a string resets (handled in the attack's block below).
        bool pistolPull = first && step > 0 && s.Slot == WeaponSlot.Pistol && firstLeaves && !sprintNoFire && !rollNoFire && !triggerLock;
        bool fireHeldThroughSprint = (sprintNoFire || rollNoFire || triggerLock) && fireDown;
        if (sprintNoFire || rollNoFire || triggerLock) fireDown = firePress = chargeDown = chargePress = basicDown = basicPress = shotWanted = false;
        // sim/hammer-180 (protocol 93; the owner 2026-11-25, "Add it for the hammer"): the graph's FLT_LStick_Angle_Char test, the stick against where the character faces (the latched attack
        // direction during an attack, the view at rest), read on the tick a press starts or chains a strike. Classic only (Musou reads no Dir 180 strikes and draws its own swings).
        // Review fix: once the strike in progress no longer holds its facing (past max(MoveAt, hit + dt), the rule at the body's facing below), the stick walks the body in the view's frame (Movement.Step faces
        // the view) or an idle stick keeps the heading it glided on: the character then faces where the body faces, so the offset is the body's own (its yaw against the view, to the nearest of eight
        // for the facing a Dir 180 strike turns from or a strike chained from one keeps).
        var characterFacing = s.MeleeStep > 0 ? s.MeleeDirection : EvadeDirection.Forward;
        float characterOffset = s.MeleeStep > 0 ? Rush.DashOffset(s.MeleeDirection) : 0f;
        if (step > 0 && steps[step - 1] is var held && s.MeleeTime + TimeEpsilon >= MathF.Max(MoveAtOf(held, c), held.HitTime + dt + TimeEpsilon) && float.IsFinite(s.Yaw))
        {
            // Quantised to the way of eight for the stick test too (re-review): a walking body faces the previous tick's view, so the raw offset is the view's turn over one tick, and keyboard S + A /
            // S + D (exactly 135 degrees) would flip to stick-back on any mouse pan.
            characterFacing = MeleeChain.DirectionOfOffset(MathF.IEEERemainder(s.Yaw - sanitized.Yaw, 2f * MathF.PI));
            characterOffset = Rush.DashOffset(characterFacing);
        }
        bool stickBack = !musou && MeleeChain.StickBack(sanitized.MoveX, sanitized.MoveY, characterOffset);
        bool keepDirection = false;   // a strike chained from a Dir 180 one keeps the facing that strike left (the graph has no directional strike there)
        bool stompReleased = false;   // sim/stomp-release: the stomp ended this tick (the weapon comes up with it, below)
        bool startedNow = false;   // sim/combat-2 (item 39): an attack (from rest, or the next of a string) began in this very tick
        MeleeStep? motionStep = null;   // feel/melee-lock: the attack whose root motion and alignment this tick covers, over (motionFrom, motionTo]
        float motionFrom = 0f, motionTo = 0f;
        if (step > 0)
        {
            var m = steps[step - 1];
            float before = time;
            time += dt * meleeSpeed;   // Musou Mode's combat stims: +20 % attack speed (Stims.Speed; 1 elsewhere); melee overhaul: x1.5 (Extended + Warfront)
            if (m.Reach is not null) (motionStep, motionFrom, motionTo) = (m, MathF.Min(before + dt * meleeSpeed, m.Duration), MathF.Min(time + dt * meleeSpeed, m.Duration));   // sim/combat-2: one tick ahead of the clock (below)
            if (before < m.HitTime && m.HitTime <= time) { meleeHitStep = step; hitHeavy = heavy; }
            // First shot (Extended + Warfront): a pistol press that really fires ends the attack on this tick (any tick of it but the uninterruptible stomp, the chain and string-reset ticks
            // included), and the shot or the plasma pistol's charge starts below. The hit that lands on this very tick still counts. This tick's melee presses are used up (not replayed by the buffer).
            if (pistolPull && !m.InPlace && !s.Throwing)
            {
                if (meleePress) used |= InputBuffer.Bit(BufferedAction.Melee);
                if (heavyPress) used |= InputBuffer.Bit(BufferedAction.MeleeHeavy);
                meleePress = false; heavyPress = false; stabPress = false;
                step = 0; time = 0f; queued = false; queuedHeavy = false; heavy = false; steps = lightSteps; motionStep = null;
                goto stringReset;
            }
            // sim/stomp-release (the owner 2026-11-14: "allow a devastator/havoc player ... to be able to act after a stomp move (F) 1.2 seconds into the animation"): the in-place stomp ends 1.2 s into its clip
            // (after its hit); the attack is over in this tick, so a shot, aim, move, switch, reload, throw, melee press or charge of this very tick acts as from rest (the label below starts a swing).
            if (c.StompRelease && StompTuning.Released(m, time, TimeEpsilon, c))
            {
                step = 0; time = 0f; queued = false; queuedHeavy = false; heavy = false; steps = lightSteps; motionStep = null; stompReleased = true;
                goto stringReset;
            }
            // sim/stab-release (protocol 88; the owner 2026-11-20): the power sword's stab ends at its release (StabTuning), after its hit, like the released stomp: this tick's input acts as from rest.
            // A queued press that can no longer chain (its combo or Y window has closed) is dropped here, so it never keeps the player locked to the clip's end; one whose window is still ahead chains as before.
            if (c.StabRelease && StabTuning.Released(m, time, TimeEpsilon)
                && (!queued || StabTuning.StaleQueue(MeleeChain.Window(m, heavy, queuedHeavy), time, TimeEpsilon))
                && StabTuning.Ends(m, time, TimeEpsilon, firePress || aimDown || switchPress || grenadePress || reloadPress || jumpPressed || meleePress || stabPress))
            {
                step = 0; time = 0f; queued = false; queuedHeavy = false; heavy = false; steps = lightSteps; motionStep = null; stompReleased = true;
                goto stringReset;
            }
            // sim/stomp-uninterruptible (protocol 51; the owner 2026-11-01: "devastator/havoc stomp can only be cancelled by a hop move. shooting, aim down sight, or any
            // other action should never interrupt a stomp animation"): the heavy classes' stomp (MeleeStep.InPlace) queues no next attack, so it always plays to its end;
            // only the hop (a Jump press from its BRANCH_Evade, above) ends it early. The presses are left unused (the input buffer's own rules decide a replay).
            if (m.InPlace) { meleePress = false; heavyPress = false; stabPress = false; }
            // sim/string-reset (protocol 62; the owner's batch of 2026-11-06 late): a light attack takes a new string from its BRANCH_Melee_String_Reset (MeleeStep.StringResetAt;
            // the hammer's and the maul's X3 at 1.544 s of 2.333 s, X1 and X2 at their combo window's close): a light or heavy press from there that nothing queued ends it, and the
            // press starts attack 1 or heavy strike 1 from rest below in this same tick (the melee lock, set at the attack's start up to its combo window, is over by then).
            // sim/slam-recovery (the owner, 2026-11-07): the hammer's and the maul's Y,Y slam too (a heavy strike with a StringResetAt: its hit + the light combo's 0.633 s), so mashing
            // (presses kept by the input buffer) starts the next swing or stun strike on the reset's tick.
            if (!queued && (meleePress || heavyPress || stabPress) && time + TimeEpsilon >= m.StringResetAt)
            {
                step = 0; time = 0f; queuedHeavy = false; heavy = false; steps = lightSteps; motionStep = null;
                goto stringReset;
            }
            // Buffering (M28 adds heavy presses): before the combo window closes a press is kept for the next attack; a heavy
            // press during a light attack replaces a buffered light one; heavy presses during a heavy strike do nothing, except in
            // its Y-chain window (Weapons C: the Y,Y finishers, MeleeStep.YNext). A light press after an attack that ends the string does nothing.
            // feel/musou-melee-spam (the owner 2026-11-02; Musou Mode only): a light press once the swing's hit has landed starts a new attack at once, a random other swing of the
            // weapon's light chain (MeleeChain.MusouSwing; a press before the hit queues as usual); the heavy strikes and the in-place stomp keep their rules.
            // Musou melee spam (MeleeSpam, the owner 2026-11-12: "spam melee attacks with no cooldown or delay"): a light press before the hit lands queues (whatever the combo window) and the next swing starts on the
            // tick the hit lands; a press after it starts the next swing at once (the rule above).
            if (spam && meleePress && !heavy && !m.InPlace && time < m.HitTime) { queued = true; queuedHeavy = false; meleePress = false; used |= InputBuffer.Bit(BufferedAction.Melee); }
            if (musou && meleePress && !heavy && !m.InPlace && time >= m.HitTime)
            {
                used |= InputBuffer.Bit(BufferedAction.Melee);
                step = MeleeChain.MusouSwing(lightSteps, step, input.Tick, s.PlayerId);
                m = lightSteps[step - 1];
                time = ChainLead(m); queued = false; queuedHeavy = false; startedNow = true; meleePress = false;
                if (m.HitTime <= 0f) { meleeHitStep = step; hitHeavy = false; }
                if (m.Reach is not null) (motionStep, motionFrom, motionTo) = (m, 0f, MathF.Min(dt, m.Duration));
            }
            if (heavyPress && !heavy && before < m.ComboClose) { queued = true; queuedHeavy = true; heavyPress = false; used |= InputBuffer.Bit(BufferedAction.MeleeHeavy); }
            if (heavyPress && heavy && m.YNext > 0 && before < m.YComboClose) { queued = true; queuedHeavy = true; heavyPress = false; used |= InputBuffer.Bit(BufferedAction.MeleeHeavy); }
            if (meleePress && before < m.ComboClose && (heavy || !m.StringEnd)) { queued = true; meleePress = false; used |= InputBuffer.Bit(BufferedAction.Melee); }   // a later press does nothing (feel/buffer-speed: InputBuffer keeps it for the next attack)
            // A buffered heavy press chains into heavy strike n + 1 after light attack n (or the step's own target), when the weapon has one; else it is dropped.
            int heavyTarget = queuedHeavy ? MeleeChain.HeavyTarget(m, step, heavy, heavySteps.Count) : 0;
            if (queuedHeavy && heavyTarget == 0) { queued = false; queuedHeavy = false; }
            // The next attack starts only once this one's hit has landed (no data has a hit after its combo window opens).
            var (open, close) = MeleeChain.Window(m, heavy, queuedHeavy);
            if (queued && time >= m.HitTime && ((spam && !queuedHeavy) || (time >= open && before < close)))
            {
                keepDirection = !heavy && m.Dir180;   // sim/hammer-180
                if (queuedHeavy) { step = heavyTarget; heavy = true; }
                else { step = musou ? MeleeChain.MusouSwing(lightSteps, heavy ? 0 : step, input.Tick, s.PlayerId) : MeleeChain.LightNext(lightSteps, step, heavy, stickBack); heavy = false; }   // after a heavy strike, light attack 1; sim/hammer-180: the stick-back chains
                steps = heavy ? heavySteps : lightSteps;
                time = heavy ? 0f : ChainLead(steps[step - 1]); queued = false; queuedHeavy = false; startedNow = true;
                if (steps[step - 1].HitTime <= 0f) { meleeHitStep = step; hitHeavy = heavy; }
            }
            else if (time >= m.Duration) { step = 0; time = 0f; queued = false; queuedHeavy = false; heavy = false; steps = lightSteps; }
        }
        stringReset:
        // From rest a heavy press starts heavy strike 1 (it wins over a light press in the same tick), a light press attack 1.
        if (step == 0 && !s.Throwing && (meleeLock <= 0f || cancelStart) && ((heavyPress && heavySteps.Count > 0) || (meleePress && lightSteps.Count > 0) || stabPress))
        {
            bool stabStart = stabPress && !heavyPress && !meleePress;   // a heavy or light press of the same tick wins (the stab key is the F + F follow-up's twin, not a replacement for the first strike)
            heavy = stabStart || (heavyPress && heavySteps.Count > 0);
            if (!stabStart) used |= InputBuffer.Bit(heavy ? BufferedAction.MeleeHeavy : BufferedAction.Melee);
            steps = heavy ? heavySteps : lightSteps;
            // sim/hammer-180: a light press from rest with the stick back starts the Dir 180 strike (not a cancel's swing: the hop's and the charge's swing stay attack 1, sim/hop-swing).
            int backStart = !heavy && !stabStart && stickBack && !cancelStart ? MeleeChain.BackStartIndex(lightSteps) : 0;
            step = stabStart ? StabIndex(heavySteps) : musou && !heavy ? MeleeChain.MusouSwing(lightSteps, 0, input.Tick, s.PlayerId) : backStart > 0 ? backStart : 1;
            time = 0f; queued = false; queuedHeavy = false; startedNow = true;
            if (steps[step - 1].HitTime <= 0f) { meleeHitStep = step; hitHeavy = heavy; }
        }
        if (startedNow && c.ChargeMeleeChain && s.RushLock > 0) s = s with { RushLock = 0 };   // charge-melee-chain: a melee attack between two charges lifts the 1 s spacing (the owner 2026-11-12)
        if (startedNow && !musou) meleeLock = MathF.Max(MathF.Max(0f, steps[step - 1].ComboOpen), cancelLock);   // the lock runs from the attack's start (this very tick) to its combo window, a cancel's to its clip's end
        // sim/combat-2 (item 39; the owner's decision of 2026-10-30: "the step forward of melee swings and F stun strikes starts the instant the button is pressed"):
        // the body's root motion runs one tick ahead of the attack's clock (the tick covering (t, t + dt] moves the body by the clip's (t + dt, t + 2dt]), so the press
        // tick itself already steps (0, dt]; before, the lunge began 1/30 s after the press. The attack's own clock, hit time and windows are unchanged.
        if (step > 0 && steps[step - 1].InPlace) motionStep = null;   // sim/stomp-in-place: the tick a chain starts the stomp carries no motion of the strike before it
        if (startedNow && steps[step - 1].Reach is not null) (motionStep, motionFrom, motionTo) = (steps[step - 1], 0f, MathF.Min(meleeDt, steps[step - 1].Duration));   // repair g2 R1: the next tick starts at meleeDt
        if (step > 0 && !s.Throwing && !steps[step - 1].InPlace   // sim/stomp-uninterruptible: no shot ends the stomp
            && (shotWanted || (chargePress && switchLeft <= 0f)) && (time >= steps[step - 1].RangedAt || (s.Slot == WeaponSlot.Pistol && basicPress && !startedNow && s.Clip > 0 && !s.Overheated && s.ReloadLeft <= 1e-6f && MathF.Max(0f, s.Cooldown - dt) <= TimeEpsilon)))   // review: only a shot that really leaves cancels
        {
            step = 0; time = 0f; queued = false; queuedHeavy = false;   // firing (or starting a charge) ends the attack; handled below this tick
            motionStep = null;   // and its root motion
        }

        var slot = s.Slot;
        int clip = s.Clip, reserve = s.Reserve, otherClip = s.OtherClip, otherReserve = s.OtherReserve, thirdClip = s.ThirdClip, thirdReserve = s.ThirdReserve;
        // sim/reload-keeps (protocol 56; the owner 2026-11-03: "reloads should not be cancelled by anything other than switching weapons"): no melee attack, throw,
        // ground pound, reaction or charge ends the reload in hand; it runs on through them (below). A switch stores it with its weapon (sim/combat-pass, item 10).
        float reloadLeft = s.ReloadLeft;
        float otherReloadLeft = s.OtherReloadLeft, thirdReloadLeft = s.ThirdReloadLeft;   // sim/combat-pass: reloads of the holstered weapons
        // sim/holstered-cooldown (protocol 62): each weapon's shot cooldown runs down in or out of hand and follows its weapon through a switch (below).
        // The fire clock's step (fireDt, computed above with the sprint rule): the stims, added content's fire boost and its cap.
        float cooldown = MathF.Max(0f, s.Cooldown - fireDt), otherCooldown = MathF.Max(0f, s.OtherCooldown - fireDt), thirdCooldown = MathF.Max(0f, s.ThirdCooldown - fireDt);
        bool charging = s.Charging && charge is not null;
        float chargeTime = charging ? s.ChargeTime : 0f;
        int pending = weapon is not null && Shots.ChargeShotOf(weapon, s.PendingShot) is not null ? s.PendingShot : 0;
        float pendingLeft = pending > 0 ? s.PendingLeft : 0f;
        int projectilesOut = s.ProjectilesOut;
        // First shot (Extended + Warfront): the player's own cut of a charge. When the swing that starts this tick (from rest) or the hop (a non-roll evade) that starts this tick would cancel a charge,
        // a release of this same tick is processed first and fires (the release tie-break), and a charge still held but below its first stage fires its tap shot (lead ruling 2026-11-30, R2); a charge
        // at or above its first stage is cancelled with no shot, as before. Not for the bull rush, the roll, a ground pound, a reaction or the sprint (only the two named cuts).
        // Move fire: not the hop's cut for a pistol (the plasma pistol's charge carries into the move and builds and releases there).
        bool ownCut = first && charging && charge is not null && (startedNow || (evade.Started && evading && !roll && !mfPistol)) && !noFire && !sprintNoFire && !rollNoFire && !triggerLock && !jump.PoundStart && !reacting;
        // "Below its first stage": no stage with a shot reached (ChargeStage firing: the plasma pistol's light stage from 0 s has none), so the cut fires exactly what a release would fire as the tap.
        bool cutFires = ownCut && (!chargeDown || ChargeStage(charge, chargeTime, firing: true) == 0);
        if (!cutFires && (step > 0 || (evade.Started && !mfPistol) || noFire || sprintNoFire || rollNoFire || triggerLock)) { charging = false; chargeTime = 0f; pending = 0; pendingLeft = 0f; }   // a melee attack, an evade or a sprint cancels them (and a raise: below)
        if (jump.PoundStart) { charging = false; chargeTime = 0f; pending = 0; pendingLeft = 0f; }   // and so does a ground pound (not a reload: sim/reload-keeps)
        // Venting (Vent; fidelity gap 7): on Reload or by itself while overheated, while the player does nothing else but may aim and sprint (owner 2026-11-06); it adds to the in-hand weapon's cooling and takes the weapon (no shot, charge or reload).
        bool switching = switchPress && step == 0 && !s.Throwing && !jumpBusy && weapon is not null && holstered is not null;
        // What is under way or asked (Vent.Free's table): the faithful rules stop the vent on all of it; vent anywhere (Extended + Warfront) only on Vent.AnywhereStops (no move stops it, and a held
        // plasma charge blocks it: no Reload cancel of the charge into a vent, "no vent while the trigger is held"), and Fire does not end a running vent (Vent.Runs).
        // Pass 4 (review F6, owner card 2026-12-06 "Yes, they stop it"): melee from the air is a melee attack too: the ground pound and the jump-pack sword slash (their dive and recovery, from the
        // start tick) and the aerial tackle (the dash attack, any of its phases). All of them are moves as well, so the faithful table (which stops on both bits) is unchanged.
        bool airMelee = jumpBusy || (rushing && Rush.IsDash(s.Rush));
        var ventUnder = (reacting ? VentStop.Reaction : VentStop.None) | (step > 0 || airMelee ? VentStop.Melee : VentStop.None) | (s.Throwing || grenadePress ? VentStop.Throw : VentStop.None)
            | (switching || switchLeft > 0f ? VentStop.Switch : VentStop.None)
            | (rushing || evading || jumpBusy || jump.Started || jump.Phase != JumpPhase.None ? VentStop.Move : VentStop.None)
            | (pending > 0 || (charging && (ventAnywhere || !(reloadPress && !reloadBlocked && charge!.ReloadCancels))) ? VentStop.WeaponCharge : VentStop.None);
        bool ventFree = Vent.Free(ventUnder, ventAnywhere);
        bool ventPress = (reloadPress && !reloadBlocked) || chargeVentPress;
        bool venting = Vent.Runs(weapon, s, ventFree, ventPress, fireDown, ventAnywhere);
        if (venting && !s.Venting && (reloadPress || chargeVentPress)) used |= InputBuffer.Bit(BufferedAction.Reload);
        // Pass 4 (review F7, owner card 2026-12-06 "Yes, hold the press"; vent anywhere only): a vent press kept back only by the trigger (Fire down, a held charge, a charged shot due) waits in the
        // input buffer for its window and starts the vent on the first tick the trigger lets it (InputBuffer's queued bit, replayed as a fresh press; server and prediction alike).
        if (Vent.HeldPress(weapon, s, ventUnder, ventPress, fireDown, venting, ventAnywhere)) ventHold = InputBuffer.Bit(BufferedAction.Reload);
        if (venting) { charging = false; chargeTime = 0f; }
        // Both weapons cool every tick (each with its own spec), before any switch or shot of this tick.
        var (heat, overheated, sinceHeat) = Cool(weapon?.Heat, s.Heat, s.Overheated, s.SinceHeat, dt);
        if (venting) (heat, overheated) = Vent.Step(weapon!.Vent!, weapon.Heat!, heat, overheated, dt);   // on top of the cooling (owner's recollection)
        var (otherHeat, otherOverheated, otherSinceHeat) = Cool(Loadouts.Weapon(c, s, Loadouts.Other(s.Slot))?.Heat, s.OtherHeat, s.OtherOverheated, s.OtherSinceHeat, dt);
        var (thirdHeat, thirdOverheated, thirdSinceHeat) = Cool(Loadouts.Weapon(c, s, Loadouts.Third(s.Slot))?.Heat, s.ThirdHeat, s.ThirdOverheated, s.ThirdSinceHeat, dt);
        bool switched = false;
        // sim/switch-cancel (owner's recollection 2026-10-31): a request while a switch is under way is not blocked; it cancels that switch and starts the new one (full switch time).
        if (switchPress && step == 0 && !s.Throwing && !jumpBusy && weapon is not null && switchTo!.Value != s.Slot && Loadouts.Weapon(c, s, switchTo.Value) is { } next)
        {
            switched = true;
            used |= InputBuffer.Bit(BufferedAction.Switch);
            // Protocol 44: three stores (in hand, first holstered, second holstered) follow the weapons to their new places (two weapons: a plain swap).
            var from = slot;
            slot = switchTo.Value;
            // sim/combat-pass (item 10, owner's recollection 2026-10-30): a reload in progress is not lost; the holstered weapon's runs on (below) and a weapon
            // taken back in hand has what is left of its own.
            var stores = new (int Clip, int Reserve, float Heat, bool Overheated, float SinceHeat, float Reload, float Cooldown)[3];
            stores[(int)from] = (clip, reserve, heat, overheated, sinceHeat, reloadLeft, cooldown);
            stores[(int)Loadouts.Other(from)] = (otherClip, otherReserve, otherHeat, otherOverheated, otherSinceHeat, otherReloadLeft, otherCooldown);
            stores[(int)Loadouts.Third(from)] = (thirdClip, thirdReserve, thirdHeat, thirdOverheated, thirdSinceHeat, thirdReloadLeft, thirdCooldown);
            (clip, reserve, heat, overheated, sinceHeat, reloadLeft, cooldown) = stores[(int)slot];   // sim/holstered-cooldown: the cooldown goes with its weapon
            (otherClip, otherReserve, otherHeat, otherOverheated, otherSinceHeat, otherReloadLeft, otherCooldown) = stores[(int)Loadouts.Other(slot)];
            (thirdClip, thirdReserve, thirdHeat, thirdOverheated, thirdSinceHeat, thirdReloadLeft, thirdCooldown) = stores[(int)Loadouts.Third(slot)];
            weapon = next;
            switchLeft = c.WeaponSwitchTime;
            if (switchLeft <= 1e-6f) switchLeft = 0f;
            shotWanted = false;
            charging = false; chargeTime = 0f; pending = 0; pendingLeft = 0f;   // and so is a charge or a pending shot
        }

        // sim/combat-pass (item 10): the holstered weapons' reloads run on while they are not in hand (owner's recollection: "reloads continue while the weapon
        // is not equipped", all weapons), on their own timers, whatever the player is doing.
        if (Loadouts.Weapon(c, s, Loadouts.Other(slot)) is { } otherSpec) ProgressHolstered(otherSpec, ref otherClip, ref otherReserve, ref otherReloadLeft);
        if (Loadouts.Weapon(c, s, Loadouts.Third(slot)) is { } thirdSpec) ProgressHolstered(thirdSpec, ref thirdClip, ref thirdReserve, ref thirdReloadLeft);
        void ProgressHolstered(WeaponSpec w, ref int hClip, ref int hReserve, ref float hLeft)
        {
            if (hLeft <= 0f) return;
            hLeft -= dt;
            if (hLeft > (w.Recharge is null ? 1e-6f : TimeEpsilon)) return;
            int moved = Math.Min(w.Recharge is null && !LascannonTapTuning.Applies(c, w) ? w.ClipSize - hClip : Math.Min(1, w.ClipSize - hClip), hReserve);
            hClip += Math.Max(0, moved); hReserve -= Math.Max(0, moved);
            hLeft = w.Recharge is { } r && hClip < w.ClipSize && hReserve > 0 ? r.RoundTime : 0f;   // a recharging clip goes on round by round
        }

        // Throwing (rules provisional; see the summary): progress, release and end of a throw in progress, else a new throw.
        var item = Loadouts.Equipment(c, s);
        int grenades = s.Grenades;
        float grenadeCooldown = MathF.Max(0f, s.GrenadeCooldown - dt);
        if (grenadeCooldown <= TimeEpsilon) grenadeCooldown = 0f;
        bool throwing = s.Throwing && item is not null && !jump.PoundStart && !evade.Started;   // a ground pound cancels a throw (before its release: nothing spent); feel/locks-sprint-stop: so does an evade past the throw's scaled gate (released by then)
        float throwTime = throwing ? s.ThrowTime : 0f;
        float releaseAt = item?.ReleaseAt(c) ?? c.ThrowRelease, useEnd = item?.DurationOf(c) ?? c.ThrowDuration;   // perks/inert-2: a stim's use has its own times
        float stimLeft = s.StimLeft > dt + TimeEpsilon ? s.StimLeft - dt : 0f;   // perks/inert-2: the stim's modifiers wear off
        float fireBoostLeft = s.FireBoostLeft > dt + TimeEpsilon ? s.FireBoostLeft - dt : 0f;   // added content's fire boost wears off the same way
        if (throwing)
        {
            float before = throwTime;
            throwTime += dt;
            if (before + TimeEpsilon < releaseAt && throwTime + TimeEpsilon >= releaseAt) Release();
            if (throwTime + TimeEpsilon >= useEnd) { throwing = false; throwTime = 0f; }
        }
        else if (grenadePress && item is not null && grenades > 0 && grenadeCooldown <= 0f && step == 0 && !jumpBusy && switchLeft <= 0f && pending == 0)
        {
            throwing = true; throwTime = 0f;
            used |= InputBuffer.Bit(BufferedAction.Grenade);
            charging = false; chargeTime = 0f;        // a charge is lost (a reload runs on: sim/reload-keeps)
            shotWanted = false;
            if (releaseAt <= TimeEpsilon) Release();
            if (useEnd <= TimeEpsilon) { throwing = false; throwTime = 0f; }
        }
        void Release()
        {
            grenades--;
            grenadeCooldown = item!.Cooldown;
            threw = true;
            if (item.Stim is { } stim) stimLeft = Stims.LifetimeOf(c, stim);   // perks/inert-2: the stim works from its release (nothing is launched)
        }

        // Aim mode (protocol 12; interpretation, spec/behavior.md): the Aim button held with a ranged weapon in hand, outside
        // melee attacks, throws, jump-pack jumps and dives, and evades.
        // Move fire (item 1b, owner 2026-12-01: "In jump-pack flight and the dash's flight Aim doesn't stop you mid-air; you aim as you fly"): Aim held in the jump-pack dash's flight gives aim mode
        // (the zoom and the aim spread set) without ending or changing the flight (Evade.Begin never ends the flight on Aim; Evade.Step moves the body). Every other evade still has no aim mode
        // (Aim ends the ground moves at once: Evade.Begin's aimNow).
        bool dashFlight = mf && evading && evadeSpec is { Dash: true } && !evade.Landed;
        bool aiming = aimDown && (weapon is not null || c.AimsWithoutWeapon(s.Class)) && step == 0 && !throwing && !threw
            && !JumpPack.Pounding(jump.Phase) && (!evading || dashFlight);   // the owner, 2026-11-02: zoom in the air as on the ground
        // Raising the weapon (M31; see the summary): what lowered it this tick, the raise under way, and whether it is up.
        bool lowerOther = reacting || rushing || step > 0 || throwing || threw || evading || jump.Started || jump.PoundStart || jumpBusy
            || sprintNoFire;   // sim/no-fire-while-sprinting: the sprint drops a raise and its waiting shot, and a burst's later rounds
        bool lowering = lowerOther || switched;
        int raise = lowering || weapon is null ? 0 : s.RaiseTicks;
        // First shot (Extended + Warfront): the weapon is always ready for a legal press (no raise wait: the shot or the charge starts on the accepting tick; RaiseTicks stays 0). Lowering still clears the pose.
        bool raised = first || weapon is null || !weapon.WaitsToRaise || aiming || stompReleased || (!lowering && s.ReadyTicks > 0);   // sim/stomp-release: the released stomp leaves the weapon up (the pistol fires at 1.2 s)

        float since = s.SinceDamage + dt;
        var body = Loadouts.Body(c, s);   // M43: the perks' regeneration and shield (Larraman's Blessing, Iron Halo, Artificer Armor)
        // sim/stim-regen-now (owner's recollection, 2026-11-14): using a combat stim cancels the rest of the health regeneration delay, so
        // regeneration (the normal rate, or Larraman's Blessing's) starts on the next tick. Both modes share this step.
        bool regenWaived = s.HealthRegenWaived || (threw && item!.Stim is not null);   // the armour keeps SinceDamage and its own delay (owner: health only)
        float shield = s.SinceDamage >= body.ShieldRegenDelay ? MathF.Min(body.ShieldMax, s.Shield + body.ShieldRegenRate * dt) : s.Shield;
        if (s.Shield > body.ShieldMax && c.KeepsOvershield) shield = s.Shield;   // executions X1 (Warfront): the overshield above the maximum never decays; damage alone takes it
        float health = s.SinceDamage >= body.HealthRegenDelay || s.HealthRegenWaived ? MathF.Min(body.HealthMax, s.Health + body.HealthRegenRate * dt) : s.Health;
        // A burst under way (M43, Burst Fire): lost with the weapon in hand changing or being lowered, or without a burst weapon.
        // Move fire (item 1b): not by the charge (every weapon) or a pistol's evade, during which the weapon fires.
        bool burstLost = mf ? reacting || step > 0 || throwing || threw || (evading && !mfPistol) || jump.Started || jump.PoundStart || jumpBusy || sprintNoFire || switched : lowering;
        int burstLeft = weapon is { Bursts: true } && !burstLost && !switched ? s.BurstLeft : 0;

        void BasicShot(WeaponSpec w)
        {
            if (!freeAmmo && !c.EndlessClip(w)) clip -= Math.Min(Math.Max(1, w.AmmoPerShot), clip);   // EndlessClip: added content's weapon with no clip (Musou's autocannon); false in Classic PvP
            cooldown += w.ShotCooldown;
            fired = true; shotStage = 0;
            if (!noHeat) (heat, overheated, sinceHeat) = AddShotHeat(w.Heat, heat, overheated);
            if (Shots.RemoteDetonated(w)) projectilesOut = Math.Min(projectilesOut + 1, w.Projectile!.MaxActive);
            if (w.Bursts) burstLeft = w.BurstLength - 1;   // the burst's later rounds follow (BurstRound)
        }
        // A burst's later round (M43): due once BurstInterval × its number has passed since the first (counted on the cooldown,
        // which the first round set to ShotCooldown); spends ammunition and adds heat like the first, no cooldown of its own.
        bool BurstRound(WeaponSpec w)
        {
            int number = w.BurstLength - burstLeft;   // 1 for the second round
            // Once the cooldown has run out every round is due (never a locked weapon, whatever the data).
            if (cooldown > TimeEpsilon && w.ShotCooldown - cooldown + TimeEpsilon < number * w.BurstInterval) return false;
            if (!freeAmmo && !c.EndlessClip(w)) clip -= Math.Min(Math.Max(1, w.AmmoPerShot), clip);
            fired = true; shotStage = 0;
            if (!noHeat) (heat, overheated, sinceHeat) = AddShotHeat(w.Heat, heat, overheated);
            burstLeft--;
            return true;
        }
        // A basic shot when the weapon is up; with the weapon down the trigger starts the raise and the shot waits for it (M31).
        void Shoot(WeaponSpec w)
        {
            if (raised) BasicShot(w);
            else raise = RaiseTicksOf(w, c);
        }
        void ChargedShot(WeaponSpec w, int stage)
        {
            var shot = Shots.ChargeShotOf(w, stage)!;
            if (!freeAmmo && !c.EndlessClip(w)) clip -= Math.Min(Math.Max(0, shot.AmmoCost), clip);
            cooldown += shot.ShotCooldown;
            fired = true; shotStage = stage;
            if (w.Heat is { } hs && shot.HeatPerShot > 0f)
            {
                heat = MathF.Min(hs.Overheat, heat + shot.HeatPerShot); sinceHeat = 0f;
                overheated |= heat >= hs.Overheat;
            }
        }
        // One tick of holding the charge: its time, then the reached stage's heat (an overheat cancels the charge).
        void ChargeTick(WeaponSpec w, ChargeSpec ch)
        {
            chargeTime += dt;
            int reached = ChargeStage(ch, chargeTime, firing: false);
            if (reached == 0 || w.Heat is not { } hs || ch.Stages[reached - 1].HeatPerSecond <= 0f) return;
            heat = MathF.Min(hs.Overheat, heat + ch.Stages[reached - 1].HeatPerSecond * dt); sinceHeat = 0f;
            if (heat >= hs.Overheat) { overheated = true; charging = false; chargeTime = 0f; }
        }

        // A reload (or a recharge) in progress runs down and moves its rounds when done.
        void ProgressReload(WeaponSpec w)
        {
            reloadLeft -= dt;
            // A recharge (M13) uses the whole-tick tolerance of the other timers; a reload keeps its M6 rule.
            if (reloadLeft <= (w.Recharge is null ? 1e-6f : TimeEpsilon))
            {
                // A recharging clip gets one round per recharge; a reload fills the clip.
                bool oneRound = w.Recharge is not null || LascannonTapTuning.Applies(c, w);   // sim/lascannon-tap-reload: one round per reload
                int moved = Math.Min(!oneRound ? w.ClipSize - clip : Math.Min(1, w.ClipSize - clip), reserve);
                clip += moved; reserve -= moved; reloadLeft = 0f;
            }
        }

        // A charge's release: the last reached stage with a shot fires; none reached (a tap): the basic shot, unless a raise is still under way.
        void ReleaseCharge(WeaponSpec w, ChargeSpec ch)
        {
            int stage = ChargeStage(ch, chargeTime, firing: true);
            charging = false; chargeTime = 0f;
            if (stage > 0)
            {
                raise = 0;   // the charged shot is the one that leaves; no basic shot after the raise
                // sim/instant-fire (owner, 2026-10-31): the charged shot leaves on the release tick; the data's FireDelay (plasma cannon 0.1 s) is not applied.
                ChargedShot(w, stage);
            }
            else if (raise == 0 && clip > 0 && cooldown <= 1e-6f) BasicShot(w);
        }

        // First shot: the player's own cut (ownCut above) fires the release, or a held charge below its first stage its tap shot, before the swing or hop takes the weapon.
        // R2 (lead ruling 2026-11-30): the held tap is the "chargeDown" half of cutFires; without it only the release tie-break would remain.
        if (cutFires && weapon is not null) ReleaseCharge(weapon, charge!);

        if (step > 0 || throwing || threw || jumpBusy || noFire)
        {
            // Attacking or throwing: the weapon waits (fire before RangedAt and reload input are ignored); a reload in progress carries on (sim/reload-keeps).
            if (weapon is not null && switchLeft <= 0f && reloadLeft > 0f) ProgressReload(weapon);
        }
        else if (evading && !mfPistol)
        {
            // Evading: a reload in progress carries on; nothing else of the weapon acts (interpretation). Move fire: a pistol's weapon acts below as standing, but for a new reload.
            if (weapon is not null && switchLeft <= 0f && reloadLeft > 0f) ProgressReload(weapon);
        }
        else if (venting)
        {
            // Venting (fidelity gap 7): the vent takes the weapon this tick.
        }
        else if (weapon is null)
        {
            reloadLeft = 0f;   // nothing in hand
        }
        else if (switchLeft > 0f)
        {
            // Switching: the weapon cannot fire or reload yet.
        }
        else
        {
            // Move fire (item 1b): in a pistol's evade and in the charge no new reload starts (one under way runs on): Reload, a dry press and a recharge start do nothing; no detonation.
            bool noNewReload = mf && (evading || rushing);
            // Remote detonation does not depend on what the weapon is doing; the press then starts no reload.
            bool reloadUsed = reloadBlocked || noNewReload;
            if (!noNewReload && reloadPress && projectilesOut > 0 && Shots.RemoteDetonated(weapon)) { detonate = true; projectilesOut = 0; reloadUsed = true; used |= InputBuffer.Bit(BufferedAction.Reload); }
            bool busy = false;   // a pending shot or a charge took the weapon this tick
            if (pending > 0)
            {
                busy = true;
                pendingLeft -= dt;
                if (pendingLeft <= 1e-6f) { ChargedShot(weapon, pending); pending = 0; pendingLeft = 0f; }
            }
            else if (charging && charge is not null)
            {
                if (!chargeDown || PlasmaCannonAutoRelease.Fires(c, weapon, charge, chargeTime))
                {
                    // Release (or sim/plasma-cannon-auto-release: the cannon's charge reached its firing stage): the last reached stage with a shot fires (after its delay); none reached (a tap): the basic shot,
                    // which waits for a raise still under way (below).
                    busy = true;
                    ReleaseCharge(weapon, charge);
                }
                // Vent anywhere (plasma-vent-1206): on a vent weapon a Reload press during a held charge does not cut it ("no vent while the trigger is held"; the faithful game's press cancels the charge);
                // pass 4: the press waits in the input buffer and starts the vent when the trigger comes up (Vent.HeldPress, above).
                else if (reloadDown && !reloadUsed && charge.ReloadCancels && !(ventAnywhere && weapon.Vent is not null)) { charging = false; chargeTime = 0f; raise = 0; if (reloadPress) used |= InputBuffer.Bit(BufferedAction.Reload); }   // a reload may start below
                else { busy = true; ChargeTick(weapon, charge); }
            }
            if (!busy && burstLeft > 0)
            {
                // A burst under way (M43): its rounds leave on their own time; nothing else of the weapon meanwhile. An empty
                // clip or an overheat ends it.
                busy = true;
                if (clip <= 0 || overheated) burstLeft = 0;
                else BurstRound(weapon);
            }
            if (raise > 0 && pending == 0)
            {
                // The weapon is coming up (M31): nothing else meanwhile; the shot waiting for it leaves in the tick it is up,
                // unless the trigger still holds a charge (that charge then fires on its release as usual).
                busy = true;
                if (--raise == 0 && !charging && clip > 0 && !overheated) BasicShot(weapon);
            }
            if (busy) { }
            else if (weapon.Recharge is not null && reloadLeft > 0f && shotWanted && clip > 0 && cooldown <= 1e-6f && !overheated)
            {
                reloadLeft = 0f;   // a shot interrupts a recharge (the round under way is lost; the next starts over)
                Shoot(weapon);
            }
            else if (reloadLeft > 0f) ProgressReload(weapon);
            else if (overheated)
            {
                // Overheated: the weapon neither fires nor reloads until its heat falls to the recovery amount.
            }
            else
            {
                // A recharging clip has no reload input: it refills by itself whenever below capacity.
                bool wantsReload = !noNewReload && (weapon.Recharge is not null || (reloadDown && !reloadUsed) || ((basicDown || chargeDown) && clip == 0));
                bool shootsNow = weapon.Recharge is not null && shotWanted && clip > 0 && cooldown <= 1e-6f;
                if (wantsReload && !shootsNow && clip < weapon.ClipSize && reserve > 0)
                {
                    reloadLeft = LascannonTapTuning.Applies(c, weapon) ? LascannonTapTuning.ReloadTimeOf(c) : weapon.Recharge?.RoundTime ?? weapon.ReloadTime;   // sim/lascannon-tap-reload
                    if (reloadPress && !reloadUsed) used |= InputBuffer.Bit(BufferedAction.Reload);
                }
                else if (chargePress && charge is not null && cooldown <= 1e-6f && clip >= Math.Max(1, charge.AmmoToStart))
                {
                    charging = true; chargeTime = 0f;
                    ChargeTick(weapon, charge);
                    if (!raised) raise = RaiseTicksOf(weapon, c);   // the weapon comes up while the charge builds
                }
                // A charge that cannot start (too few rounds) fires the basic shot on the press instead.
                else if ((shotWanted || chargePress) && clip > 0 && cooldown <= 1e-6f) Shoot(weapon);
            }
        }

        // Movement after the weapon, so a charge started this tick slows it at once.
        float speedScale = charging && charge is not null && ChargeStage(charge, chargeTime, firing: false) is var reachedStage and > 0
            ? charge.Stages[reachedStage - 1].MoveSpeedMultiplier : 1f;
        // An overheat's speed modifier (the plasma cannon; fidelity gap 7), from either weapon (it is on the player).
        speedScale *= Vent.OverheatSpeed(weapon?.Heat, overheated, sinceHeat) * Vent.OverheatSpeed(Loadouts.Weapon(c, s, Loadouts.Other(slot))?.Heat, otherOverheated, otherSinceHeat)
            * Vent.OverheatSpeed(Loadouts.Weapon(c, s, Loadouts.Third(slot))?.Heat, thirdOverheated, thirdSinceHeat);
        var moveInput = step > 0 && time < MoveAtOf(steps[step - 1], c)   // feel/locks-sprint-stop: MoveAt × the lock scale
            ? input with { MoveX = 0f, MoveY = 0f, Buttons = input.Buttons & ~(InputButtons.Sprint | InputButtons.Jump) }
            : input;
        // Hip fire (M27; spec/behavior.md "Hip fire"): while the trigger is held with a ranged weapon in hand (or a charge, delayed charged shot or raise runs) the
        // Sprint bit is not applied. Since protocol 51 (sim/no-fire-while-sprinting) a sprint on the ground blocks the trigger instead (sprintNoFire, above), so this
        // only acts where the sprint is not applied anyway for firing's sake: in a jump-pack phase or the air, and with the stick not forward.
        bool shooting = weapon is not null && step == 0 && !throwing && switchLeft <= 0f && (basicDown || chargeDown || charging || pending > 0 || raise > 0 || burstLeft > 0);
        if (shooting || pull) moveInput = moveInput with { Buttons = moveInput.Buttons & ~InputButtons.Sprint };
        // feel/melee-lock: an attack that starts from rest this tick with a lock the start's cone accepts faces the direction that found it (the stick's,
        // else the view's: MeleeLock.SearchDirection), so the target stays in the attack's cone while its alignment window turns to it.
        // (feel/melee-charge-2: kept: only a stick pushed to a side turns the body here, the original's directional attack; the turn to the target itself eases.)
        // sim/combat-pass (item 19; the owner's decision of 2026-10-30): directional melee. The stick's way of eight (Evade.DirectionOf, dead zone 0.1) at the tick an
        // attack begins sets the facing it is struck in, relative to the view: S turns the body round and strikes backwards, A / D sideways, the diagonals between,
        // no key forwards. Latched for the attack (PlayerState.MeleeDirection; it follows the view's turns), re-read by each combo attack. A lock the start's cone
        // accepts (the search already goes along the stick) still turns the body to the stick's continuous direction, then to the target.
        bool newAttack = step > 0 && startedNow;
        // sim/hammer-180: a Dir 180 strike turns the character half round from the facing it had (the latched direction, the view at rest); a strike chained from one keeps that facing.
        var meleeDirection = step == 0 ? EvadeDirection.Forward : !newAttack ? s.MeleeDirection
            : steps[step - 1].TurnsBack ? MeleeChain.Opposite(characterFacing)
            : keepDirection ? characterFacing
            : Evade.DirectionOf(sanitized.MoveX, sanitized.MoveY, diagonals: true);
        float meleeTurn = Rush.DashOffset(meleeDirection);
        // sim/slam-steer (the owner, 2026-11-07): a steered strike (the hammer's and the maul's Y,Y slam) begins along its strike facing, holds it until its steering window, turns
        // toward the view there at its rate (MeleeSteer; at most 185 degrees in all) and keeps the facing it reached; no locked target's alignment acts on it.
        float SteeredHeading(MeleeStep m, float previous) =>
            startedNow ? sanitized.Yaw + meleeTurn : MeleeSteer.Heading(m, previous, sanitized.Yaw + meleeTurn, MathF.Max(0f, time - meleeDt), time);   // repair g2 R1: the clock's whole step
        if (step > 0 && time < MoveAtOf(steps[step - 1], c)) moveInput = moveInput with { Yaw = sanitized.Yaw + meleeTurn };   // while the stick is held off (a stick that moves the body keeps the view's frame)
        if (s.MeleeStep == 0 && step > 0 && sanitized.MeleeTarget > 0
            && MeleeLock.Target(s, sanitized, sanitized.MeleeTarget, others, c, world, MeleeLock.Phase.MeleeStart) is not null)
            moveInput = moveInput with { Yaw = MeleeLock.YawOf(MeleeLock.SearchDirection(sanitized)) };
        // A sprint lowers the weapon (M31): the Sprint bit applied with the stick forward, walking on the ground (no aim mode).
        bool sprinting = !reacting && !rushing && !evading && !aiming && jump.Phase == JumpPhase.None && s.Grounded
            && (moveInput.Buttons & InputButtons.Sprint) != 0 && moveInput.Sanitized().MoveY > 0f;
        // feel/grenades-quickdraw (the owner, 2026-11-06: "near instant, like a quickdraw"): with SimConfig.QuickdrawSwitch the weapon a switch takes comes up during the
        // switch, so it is up on the tick the switch ends (no raise before the first shot); anything else that lowers it still does.
        bool quickdraw = c.QuickdrawSwitch && weapon is not null && (switched || switchLeft > 0f) && !lowerOther && !sprinting;
        bool weaponUp = fired || stompReleased || charging || pending > 0 || raise > 0 || aiming || quickdraw || (weapon is { WaitsToRaise: false } && !lowering && !sprinting);
        int readyTicks = weapon is null ? 0 : weaponUp ? c.ReadyHoldTicks : lowering || sprinting ? 0 : Math.Max(0, MoveFire.ReadyCount(s, c) - 1);   // move fire: the roll mark counts as the hold
        // First shot: the sprint pull's latch (FirstShot.LatchTicks, a value nothing else sets) while the trigger stays engaged after this tick; the tick it ends is an ordinary sprint tick.
        if (pull && weapon is not null && (fireDown || (fireHeldThroughSprint && holdFires && !lockHeld) || charging || pending > 0 || burstLeft > 0)) readyTicks = FirstShot.LatchTicks(c);   // move fire: a full-auto rifle held through the roll's cut tick
        // Planting the feet (fidelity gap 7): the press tick of a brace stops the body at once (ours, after the owner: "could not walk"; the entry
        // clip has no root motion), so a sprint does not slide on through the entry.
        if (s.Brace == BracePhase.None && brace.Phase != BracePhase.None) s = s with { Velocity = new Vector3(0f, 0f, s.Velocity.Z) };
        var jumpEvent = JumpEventKind.None;
        bool wallHit = false, dashLanded = false;
        // feel/melee-lock (protocol 32): an attack with reach data moves the body by its root motion along its heading, which turns to the locked
        // target in the attack's alignment window (MeleeLock). On the ground outside the jump pack's phases, until MoveAt, after it while the stick is idle.
        (float Yaw, Vector2 Velocity)? meleeGlide = null;
        if (motionStep is { } attack && motionTo > motionFrom && !reacting && !rushing && !evading && s.Grounded && jump.Phase == JumpPhase.None && !jump.Started
            && (motionFrom - (startedNow ? 0f : meleeDt) + TimeEpsilon < MoveAtOf(attack, c) || (sanitized.MoveX == 0f && sanitized.MoveY == 0f)))
        {
            Vector2? toTarget = MeleeLock.Target(s, sanitized, sanitized.MeleeTarget, others, c, world, s.MeleeStep == 0 ? MeleeLock.Phase.MeleeStart : MeleeLock.Phase.Melee) is { } target ? MeleeLock.Offset(s, target) : null;
            // The press tick starts from the strike's facing (the view turned by the stick's way; before, the next tick started from it), later ticks from the heading they hold.
            float heading = attack.Steers ? SteeredHeading(attack, s.Yaw)   // sim/slam-steer: the turret turn replaces the alignment
                : MeleeLock.Align(startedNow ? sanitized.Yaw + meleeTurn : s.Yaw, sanitized.Yaw + meleeTurn, attack, motionFrom, motionTo, toTarget, c);
            float lunge = MeleeLock.LungeStep(attack, motionFrom, motionTo, heading, toTarget, c);
            meleeGlide = (heading, MeleeLock.Forward(heading) * (lunge / dt));
        }
        // sim/hop-cancel-momentum (protocol 62; the owner 2026-11-06): an Assault / Raptor swing in the air outside a jump (after a hop cancelled by melee, TuneMeleeConstants.HopCancelCarry) moves
        // horizontally: the carried speed in the state's velocity rides on until the ground, plus the swing's own step or lock-on lunge (as on the ground, while its motion runs);
        // gravity brings the body down from where it was (the cancel kept no upward speed).
        Vector2? airCarry = null;
        // sim/ledge-charge-cancel (protocol 77): a charging class's swing in the air rides the same way (after a ledge charge the carried speed is zero: the step alone moves the body).
        if (meleeGlide is null && step > 0 && !s.Grounded && ((pack is not null && evadeSpec is { Dash: true }) || (c.LedgeChargeCancel && Loadouts.Rush(c, s) is not null)) && !reacting && !rushing && !evading
            && jump.Phase == JumpPhase.None && !jump.Started && !steps[step - 1].InPlace)
        {
            var carry = new Vector2(s.Velocity.X, s.Velocity.Y);
            if (!float.IsFinite(carry.X) || !float.IsFinite(carry.Y)) carry = Vector2.Zero;
            float heading = steps[step - 1].Steers ? SteeredHeading(steps[step - 1], s.Yaw) : startedNow ? sanitized.Yaw + meleeTurn : s.Yaw;
            var lungeVelocity = Vector2.Zero;
            if (motionStep is { } airAttack && motionTo > motionFrom
                && (motionFrom - (startedNow ? 0f : meleeDt) + TimeEpsilon < MoveAtOf(airAttack, c) || (sanitized.MoveX == 0f && sanitized.MoveY == 0f)))
            {
                Vector2? toTarget = MeleeLock.Target(s, sanitized, sanitized.MeleeTarget, others, c, world, s.MeleeStep == 0 ? MeleeLock.Phase.MeleeStart : MeleeLock.Phase.Melee) is { } target ? MeleeLock.Offset(s, target) : null;
                if (!airAttack.Steers) heading = MeleeLock.Align(heading, sanitized.Yaw + meleeTurn, airAttack, motionFrom, motionTo, toTarget, c);
                lungeVelocity = MeleeLock.Forward(heading) * (MeleeLock.LungeStep(airAttack, motionFrom, motionTo, heading, toTarget, c) / dt);
            }
            meleeGlide = (heading, carry + lungeVelocity);
            airCarry = carry;
        }
        // Move fire (item 1b, owner 2026-12-01: "The roll is shortened while firing"): from the tick of the first shot in a roll (the mark in ReadyTicks, MoveFire.RollMarkTicks) every tick left moves
        // MoveFire.RollFireDistance of the clip's step, with the same timing. A chained roll starts unmarked. Only the Tactical roll (not the Ork's side hop, which IsRoll also counts when its clips
        // have no height); every other evade's path is unchanged.
        bool rollFired = mf && roll && evadeSpec is { SideOnly: false } && evading && (fired || (!evade.Started && MoveFire.RollMarked(start, c)));
        // sprint-ramp-1213 (SprintRamp): this tick's ramp counter, before the move (Movement.Step reads it for the sprint speed). A sprinting tick (above) with no melee attack, real shot or
        // grenade throw (a stim's use keeps it) climbs; plain locomotion in the air with the sprint held keeps it; anything else resets it.
        bool grenadeThrow = (throwing || threw) && item is { Stim: null };
        int rampTicks = SprintRamp.Next(c, s, moveInput.Sanitized(), sprinting && step == 0 && !fired && !grenadeThrow && brace.Phase == BracePhase.None,
            !s.Grounded && s.Alive && !reacting && !rushing && !evading && !aiming && step == 0 && !fired && !grenadeThrow && jump.Phase == JumpPhase.None && !jump.Started
            && (moveInput.Buttons & InputButtons.Sprint) != 0 && moveInput.Sanitized().MoveY > 0f);
        if (rampTicks != s.SprintRampTicks) s = s with { SprintRampTicks = rampTicks };
        var beforeMove = s;
        s = (reacting || rushing ? (reacting ? Reaction.Move(s, input.Sanitized().Yaw, c, world) : Rush.Move(s, c, world, rushHeld)) with
            {
                JumpPower = pack is not null ? jump.Power : s.JumpPower, Jump = JumpPhase.None, JumpTicks = 0, JumpMark = 0, JumpHolding = false, JumpLandMoving = false, JumpCut = false, JumpSmall = false, JumpAirOpen = false,
                JumpSlash = false,
            }
            : evading ? Evade.Step(s, evadeSpec!, evade, c, world, out wallHit, out dashLanded, rollFired ? MoveFire.RollFireDistance : 1f) with
            {
                // M44: a dash (jump-pack classes) keeps the pack's power and recharge; no jump runs during it. (JumpAirOpen is the ledge charge hop's carry latch here: Evade.Step sets it.)
                JumpPower = pack is not null ? jump.Power : s.JumpPower, Jump = JumpPhase.None, JumpTicks = 0, JumpMark = 0, JumpHolding = false, JumpLandMoving = false, JumpCut = false, JumpSmall = false,
                JumpSlash = false,
            }
            : pack is not null ? JumpPack.Move(chargeOffLedge && c.LedgeHopCarry ? s with { JumpAirOpen = true, Buffered = BufferedAction.Jump } : s, moveInput, c, pack, world, speedScale, jump, out jumpEvent, aiming) : Movement.Step(s, moveInput, c, world, speedScale, aiming))
            with { Pitch = input.Pitch, Aiming = aiming };
        // sim/combat-pass (review note): the chosen direction holds through the hit even when the hit comes after the move-on time (the walk then uses the view's frame, the body keeps the strike's facing).
        if (step > 0 && meleeGlide is null && !reacting && !rushing && !evading && time < MathF.Max(MoveAtOf(steps[step - 1], c), steps[step - 1].HitTime + dt + TimeEpsilon))
            s = s with { Yaw = steps[step - 1].Steers ? SteeredHeading(steps[step - 1], beforeMove.Yaw) : sanitized.Yaw + meleeTurn };
        if (meleeGlide is { } glide)
        {
            // The attack's motion replaces the walk (the jump pack's bookkeeping of the walk tick stays).
            var glided = Movement.Glide(beforeMove, glide.Yaw, glide.Velocity, c, world);
            // The clip's speed is not momentum: a lunge that left the ground drops from there (the walk-off rule) instead of flying on at the lunge's speed.
            var velocity = glided.Grounded ? glided.Velocity : airCarry is { } kept ? new Vector3(kept.X, kept.Y, glided.Velocity.Z) : new Vector3(0f, 0f, glided.Velocity.Z);
            s = s with { Position = glided.Position, Velocity = velocity, Yaw = glided.Yaw, Grounded = glided.Grounded };
        }
        // sim/stomp-in-place (protocol 49; owner, 2026-10-31): the heavy classes' stomp keeps the body exactly where it stands until the strike lets movement return
        // (no lunge, and the speed it began with does not carry it on): grounded, horizontal position and velocity held; a reaction, charge or evade overrides it as before.
        if (step > 0 && steps[step - 1].InPlace && meleeGlide is null && !reacting && !rushing && !evading && beforeMove.Grounded && s.Grounded
            && jump.Phase == JumpPhase.None && !jump.Started && time < MoveAtOf(steps[step - 1], c))
            s = s with { Position = new Vector3(beforeMove.Position.X, beforeMove.Position.Y, s.Position.Z), Velocity = new Vector3(0f, 0f, s.Velocity.Z) };
        // feel/locks-sprint-stop (the owner's change): the sprint stop (SprintStop). With every movement key let go after a sprint the body slows along its
        // velocity (v² falling at SprintStop.Rate) instead of braking at once; a movement key, Jump, Fire or Aim, or an action that moves the body, cancels it
        // into the normal movement (the walk above). The jump pack's bookkeeping of the walk tick stays, as for the attack's motion.
        bool sprintStopping = false;
        if (SprintStop.Continues(start, c) && !reacting && !rushing && !evading && meleeGlide is null && step == 0 && jump.Phase == JumpPhase.None && !jump.Started
            && brace.Phase == BracePhase.None && beforeMove.Grounded && !SprintStop.Cancels(sanitized, realButtons))
        {
            var slowed = SprintStop.Slowed(new Vector2(beforeMove.Velocity.X, beforeMove.Velocity.Y), c);
            var glided = Movement.Glide(beforeMove, sanitized.Yaw, slowed, c, world);
            s = s with { Position = glided.Position, Velocity = glided.Velocity, Yaw = glided.Yaw, Grounded = glided.Grounded };
            sprintStopping = slowed != Vector2.Zero;
        }
        // Melee overhaul M1 g2 (LightPush): a light strike's push without a reaction moves the body on top of this tick's own motion; the action runs on (never in the faithful game).
        if (!reacting && LightPush.Active(s)) s = LightPush.Move(s, c, world);
        if (wallHit) evading = false;   // a wall within the hit angle ends the evade (after this tick's motion)
        // Move fire (review IMP-1): a move that ended inside this tick's step (an evade into a wall, a charge held off a ledge or the aerial tackle landing) has no exit tick of its own, and a move
        // may end in the air (a dash stopped by a wall in its flight, an evade carried off a ledge), where no sprint pull runs. With the trigger still engaged after the tick and a weapon that could
        // fire, the latch is written on the exit tick (before the roll mark's hold) whether or not Shift + W is held, and kept while the body is in the air, so the first grounded tick with
        // Shift + W held carries the trigger as standing. On the ground without Shift + W it lapses on the next tick, as item 1's latch does.
        bool innerExit = mf && (wallHit || (rushing && !reacting && s.Rush == RushPhase.None));
        // Not when a new evade or charge is under way after the tick (a charge ending into a roll: the roll's own mark and rules apply; review M-1), nor when a jump-pack jump started or runs
        // (an air jump opened by a ledge charge's Jump press lifts the pack in the air: the take-off lowers the weapon there too, so the latch never rides into the pack's flight; review Q6).
        bool exitLatch = (innerExit || exitTick || (mf && FirstShot.Latched(start, c) && !start.Grounded)) && !evading && s.Rush == RushPhase.None && jump.Phase == JumpPhase.None && !jump.Started
            && (((fireDown || (fireHeldThroughSprint && !lockHeld)) && holdFires) || charging || pending > 0 || burstLeft > 0) && MoveFire.CanCarry(weapon, switchLeft, clip, overheated, venting, reloadLeft);
        var (evadeTicks, evadeDirection, evadeLanded) = Evade.After(evade, evading, dashLanded);
        events = new SelfEvents(fired, shotStage, meleeHitStep, detonate, threw, jumpEvent, hitHeavy, JumpPack.SlashHits(s, pack, c));
        var result = s with
        {
            SinceDamage = since, HealthRegenWaived = regenWaived, Shield = shield, Health = health, Cooldown = cooldown,
            ReloadLeft = reloadLeft, OtherReloadLeft = otherReloadLeft, ThirdReloadLeft = thirdReloadLeft, OtherCooldown = otherCooldown, ThirdCooldown = thirdCooldown, Clip = clip, Reserve = reserve,
            Slot = slot, OtherClip = otherClip, OtherReserve = otherReserve, SwitchLeft = switchLeft,
            ThirdClip = thirdClip, ThirdReserve = thirdReserve, ThirdHeat = thirdHeat, ThirdOverheated = thirdOverheated, ThirdSinceHeat = thirdSinceHeat,
            Heat = heat, Overheated = overheated, SinceHeat = sinceHeat, OtherHeat = otherHeat, OtherOverheated = otherOverheated, OtherSinceHeat = otherSinceHeat,
            FireHeld = fireDown || fireHeldThroughSprint, SwitchHeld = switchDown, SlotPistolHeld = slotPistolDown, SlotPrimaryHeld = slotPrimaryDown, SlotSecondHeld = slotSecondDown,
            MeleeStep = step, MeleeTime = time, MeleeQueued = queued, MeleeHeld = meleeDown, MeleeLock = meleeLock,
            ReloadHeld = reloadDown, Charging = charging, ChargeTime = chargeTime, PendingShot = pending, PendingLeft = pendingLeft,
            ReadyTicks = lockHeld ? MoveFire.TriggerLockTicks(c) : rollFired && evading ? MoveFire.RollMarkTicks(c) : exitLatch ? FirstShot.LatchTicks(c) : rollFired ? c.ReadyHoldTicks : readyTicks, RaiseTicks = raise, BurstLeft = burstLeft,   // move fire: the roll mark while the roll goes on
            DetonateHeld = (detonate || reloadBlocked) && reloadDown,
            ProjectilesOut = projectilesOut,
            Grenades = grenades, GrenadeCooldown = grenadeCooldown, Throwing = throwing, ThrowTime = throwTime, GrenadeHeld = grenadeDown, StimLeft = stimLeft, FireBoostLeft = fireBoostLeft,
            JumpHeld = jumpDown,
            JumpAirOpen = evading ? c.HopRules && c.LedgeHopCarry && s.JumpAirOpen && !s.Grounded && !reacting   // the ledge charge hop's carry latch (Evade.Step)
                : c.HopRules && (chargeOffLedge || (s.JumpAirOpen && beforeMove.EvadeTicks == 0)) && !s.Grounded && !reacting && jump.Phase == JumpPhase.None && !jump.Started,   // sim/hop-rules: the air jump stays open until landing or another phase; a carry latch of a hop that ended this tick (ledge-charge-hop) is not an opening
            EvadeTicks = evadeTicks, EvadeDirection = evadeDirection, EvadeLock = evade.Lock, EvadeLanded = evadeLanded,
            JumpDashDirection = dashAt is not null && s.Jump == JumpPhase.TakeOff ? dashDirection : EvadeDirection.Forward,
            MeleeHeavy = step > 0 && heavy, MeleeQueuedHeavy = queued && queuedHeavy, MeleeHeavyHeld = heavyDown,
            BlindTicks = Math.Max(0, s.BlindTicks - 1),
            Brace = brace.Phase, BraceTicks = brace.Ticks, Venting = venting && heat > 0f,
            SprintStop = sprintStopping, MeleeDirection = meleeDirection, SprintRampTicks = rampTicks,
        };
        if (!reacting && !rushing && !braceMasked && !fireDropped) return result;
        // Reacting, charging or a brace mask (fidelity gap 7): the buttons were ignored, but whether they are held is the real input's (a press during the reaction is lost).
        bool Real(InputButtons b) => (realButtons & b) != 0;
        return result with
        {
            FireHeld = Real(InputButtons.Fire), SwitchHeld = Real(InputButtons.Switch), SlotPistolHeld = Real(InputButtons.SlotPistol),
            SlotPrimaryHeld = Real(InputButtons.SlotPrimary), SlotSecondHeld = Real(InputButtons.SlotSecond), MeleeHeld = Real(InputButtons.Melee), MeleeHeavyHeld = Real(InputButtons.MeleeHeavy),
            ReloadHeld = Real(InputButtons.Reload), DetonateHeld = s.DetonateHeld && Real(InputButtons.Reload),
            GrenadeHeld = Real(InputButtons.Grenade), JumpHeld = Real(InputButtons.Jump),
        };
    }

    /// <summary>
    /// Whether this tick's presses ask for a weapon switch (M22). The slot the presses name: SlotPistol's press first, then
    /// SlotPrimary's (both in one tick: the pistol); without a slot press, the Switch toggle's press asks for the other slot.
    /// A named slot asks for a switch only when it is not in hand and holds a weapon (<see cref="Loadouts.Holstered"/>);
    /// a slot press overrides a Switch press in the same tick. Whether the switch then happens is
    /// <see cref="StepPlayer"/>'s rules for the request (melee, throw, jump dive, a switch under way, evade timing).
    /// </summary>
    public static bool SwitchRequested(SimConfig c, PlayerState s, bool togglePress, bool pistolPress, bool primaryPress, bool secondPress = false) =>
        SwitchTarget(c, s, togglePress, pistolPress, primaryPress, secondPress) is not null;

    /// <summary>
    /// The slot a switch request goes to (protocol 44), or null for none: a named slot (pistol first, then primary, then the second primary) when it is not in hand
    /// and holds a weapon; without a slot press, a toggle press goes to <see cref="Loadouts.ToggleSlot"/>.
    /// </summary>
    public static WeaponSlot? SwitchTarget(SimConfig c, PlayerState s, bool togglePress, bool pistolPress, bool primaryPress, bool secondPress = false)
    {
        WeaponSlot? named = pistolPress ? WeaponSlot.Pistol : primaryPress ? WeaponSlot.Ranged : secondPress ? WeaponSlot.Second : null;
        if (named is not { } slot) return togglePress ? Loadouts.ToggleSlot(c, s) ?? s.Slot : null;   // a toggle press with nothing to go to is still a request (it ends an evade), to the slot in hand
        return slot != s.Slot && Loadouts.Weapon(c, s, slot) is not null ? slot : null;
    }

    /// <summary>
    /// Most ticks a raise takes (protocol 33: 6 bits of the own record's raise byte, the other two carry the input buffer's ticks; 2.1 s at 30 Hz,
    /// against the data's longest raise of 0.2 s; it was 255 before).
    /// </summary>
    public const int MaxRaiseTicks = 63;

    /// <summary>Ticks a raise of <paramref name="w"/> takes (M31): its <see cref="WeaponSpec.RaiseDelay"/> rounded up to whole ticks, 1 to <see cref="MaxRaiseTicks"/>.</summary>
    public static int RaiseTicksOf(WeaponSpec w, SimConfig c) =>
        Math.Clamp((int)MathF.Ceiling((float.IsFinite(w.RaiseDelay) ? w.RaiseDelay : 0f) / c.TickSeconds - 1e-3f), 1, MaxRaiseTicks);

    /// <summary>
    /// Whether this tick's Sprint bit would be applied (M31's charge gate until protocol 39, which needs only W; still the vent's sprint rule): held, and not taken away by aim mode (the
    /// Aim button with a ranged weapon in hand). Protocol 51 (sim/no-fire-while-sprinting): the trigger, a charge, a delayed charged shot or a raise no longer take it away
    /// (on the ground the sprint blocks the trigger and cancels them; <see cref="StepPlayer"/>).
    /// </summary>
    public static bool SprintApplies(PlayerState s, PlayerInput input, SimConfig c)
    {
        if ((input.Buttons & InputButtons.Sprint) == 0) return false;
        return !((Loadouts.InHand(c, s) is not null || c.AimsWithoutWeapon(s.Class)) && (input.Buttons & InputButtons.Aim) != 0);
    }

    /// <summary>
    /// sim/roll-fire-pitch: whether the class's evade is a roll (the Tactical classes' <c>evade</c> set): not the jump-pack dash and no move that hops
    /// (the heavies' <c>heavy_evade</c>, the Ork's side hop). The trigger is blocked for the whole roll (owner's decision 2026-11-01).
    /// </summary>
    public static bool IsRoll(EvadeSpec? spec) => spec is { Dash: false } && !spec.Forward.Hops && !spec.Back.Hops && !spec.Left.Hops && !spec.Right.Hops;

    /// <summary>Unit aim direction from yaw (0 faces +Y, as in movement) and pitch (positive up).</summary>
    public static Vector3 AimDirection(float yaw, float pitch)
    {
        float cp = MathF.Cos(pitch);
        return new Vector3(-MathF.Sin(yaw) * cp, MathF.Cos(yaw) * cp, MathF.Sin(pitch));
    }

    /// <summary>
    /// The eye: <see cref="SimConfig.EyeHeight"/> above the player's feet (placeholder height). Shots leave from here moved by
    /// the input's origin offset (<see cref="ShotOrigin"/>); the client sends that offset relative to this point.
    /// </summary>
    public static Vector3 EyePosition(PlayerState s, SimConfig c) => s.Position + new Vector3(0, 0, c.EyeHeight);

    /// <summary>musou/chain-lead-in: the clip time a chained light swing of step <paramref name="m"/> starts at (<see cref="MeleeStep.ChainLeadIn"/>, kept clear of its hit so the hit still lands); 0 for every step without it.</summary>
    static float ChainLead(MeleeStep m) => m.ChainLeadIn > 0f ? MathF.Min(m.ChainLeadIn, MathF.Max(0f, m.HitTime - 0.05f)) : 0f;

    /// <summary>
    /// Where a shot, projectile, thrown item or melta cone leaves from (protocol 12; rules ours, spec/behavior.md): the eye
    /// moved by the input's <see cref="PlayerInput.ShotOrigin"/>, shortened to <see cref="SimConfig.MaxShotOriginOffset"/>;
    /// the eye itself when level weapon collision (<paramref name="world"/>) lies on the way from the eye to that point.
    /// <paramref name="limit"/>: a cut in place of the body's (barrel-shots-1213: the aim ray's, <see cref="BarrelShots.AimOrigin"/>).
    /// </summary>
    public static Vector3 ShotOrigin(PlayerState s, PlayerInput input, SimConfig c, CollisionWorld? world = null, float? limit = null)
    {
        var eye = EyePosition(s, c);
        var offset = input.Sanitized().ShotOrigin;
        float length = offset.Length();
        if (length < 1e-6f) return eye;
        var body = c.For(s.Class);   // a class body may carry its own cut (BodySpec.MaxShotOrigin: the Musou Dreadnought's)
        float cutAt = limit ?? body.MaxShotOriginOffset;
        float max = float.IsFinite(cutAt) ? MathF.Max(0f, cutAt) : 0f;
        bool cut = length > max;
        if (cut) { offset *= max / length; length = max; }
        if (length < 1e-6f) return eye;
        if (world?.Weapons.Raycast(eye, offset / length, length) is { } wall && wall.Distance <= length)
        {
            // A body with a longer cut (the Dreadnought's camera sits about 4 m from his eye) keeps the camera ray when level geometry lies between his eye and the ray's nearest point (a wall behind him):
            // the origin slides along the camera ray, forward, to the first point the eye sees, so the round still passes the point of aim; the eye itself when there is none within the cut.
            if (!cut && body.MaxShotOriginOffset > c.MaxShotOriginOffset)
            {
                var from = eye + offset;
                var along = ShotDirection(input, c);
                for (float t = 0.25f; t <= max; t += 0.25f)
                {
                    var p = from + along * t;
                    var seg = p - eye;
                    float len = seg.Length();
                    if (len < 1e-4f || world.Weapons.Raycast(eye, seg / len, len) is not { } blocked || blocked.Distance > len) return p;
                }
            }
            return eye;
        }
        return eye + offset;
    }

    /// <summary>
    /// The shot's heading and elevation (radians) for an input (protocol 12): the view (Yaw, Pitch) turned by the input's
    /// shot offsets, kept within <see cref="SimConfig.ShotConeDegrees"/> of the view (a farther one is turned back onto the
    /// cone's edge, toward the requested side). Offsets of 0 give the view exactly. Rules ours (spec/behavior.md).
    /// </summary>
    public static (float Yaw, float Pitch) ShotAim(PlayerInput input, SimConfig c) => ShotAim(input, c, 0f, 0f);

    /// <summary>
    /// As <see cref="ShotAim(PlayerInput, SimConfig)"/> for the shot <paramref name="shooter"/> fired this tick: the aim turned by its
    /// scatter (<see cref="PlayerState.SpreadYaw"/>, <see cref="PlayerState.SpreadPitch"/>; weapons/spread, <see cref="Spread"/>) on top of
    /// the input's offsets, then kept within the cone of the view.
    /// </summary>
    public static (float Yaw, float Pitch) ShotAim(PlayerInput input, SimConfig c, PlayerState shooter) => ShotAim(input, c, shooter.SpreadYaw, shooter.SpreadPitch);

    /// <summary>As <see cref="ShotAim(PlayerInput, SimConfig)"/> with a scatter turn of <paramref name="across"/> and <paramref name="up"/> radians (<see cref="Spread.Turn"/>).</summary>
    public static (float Yaw, float Pitch) ShotAim(PlayerInput input, SimConfig c, float across, float up)
    {
        input = input.Sanitized();
        if (input.ShotYawOffset == 0f && input.ShotPitchOffset == 0f && across == 0f && up == 0f) return (input.Yaw, input.Pitch);
        var view = AimDirection(input.Yaw, input.Pitch);
        var wanted = Spread.Turn(AimDirection(input.Yaw + input.ShotYawOffset, Math.Clamp(input.Pitch + input.ShotPitchOffset, -MathF.PI / 2, MathF.PI / 2)),
            float.IsFinite(across) ? across : 0f, float.IsFinite(up) ? up : 0f);
        float max = Math.Clamp(float.IsFinite(c.ShotConeDegrees) ? c.ShotConeDegrees : 0f, 0f, 180f) * (MathF.PI / 180f);
        float cos = Math.Clamp(Vector3.Dot(view, wanted), -1f, 1f);
        var direction = wanted;
        if (MathF.Acos(cos) > max)
        {
            var side = wanted - view * cos;   // the part of the request across the view
            if (side.LengthSquared() < 1e-12f) return (input.Yaw, input.Pitch);   // straight behind: no side to turn to
            direction = view * MathF.Cos(max) + Vector3.Normalize(side) * MathF.Sin(max);
        }
        return (MathF.Atan2(-direction.X, direction.Y), MathF.Asin(Math.Clamp(direction.Z, -1f, 1f)));
    }

    /// <summary>The unit shot direction of <see cref="ShotAim"/>.</summary>
    public static Vector3 ShotDirection(PlayerInput input, SimConfig c)
    {
        var (yaw, pitch) = ShotAim(input, c);
        return AimDirection(yaw, pitch);
    }

    /// <summary>The unit shot direction of <see cref="ShotAim(PlayerInput, SimConfig, PlayerState)"/> (the shooter's scatter applied).</summary>
    public static Vector3 ShotDirection(PlayerInput input, SimConfig c, PlayerState shooter)
    {
        var (yaw, pitch) = ShotAim(input, c, shooter);
        return AimDirection(yaw, pitch);
    }

    /// <summary>Damage multiplier for a hit at this distance (×1 to FallOffStart, linear to the end multiplier, then constant).</summary>
    public static float FallOff(float distance, SimConfig c)
    {
        if (distance <= c.FallOffStart) return 1f;
        if (distance >= c.FallOffEnd || c.FallOffEnd <= c.FallOffStart) return c.FallOffEndMultiplier;
        float t = (distance - c.FallOffStart) / (c.FallOffEnd - c.FallOffStart);
        return 1f + (c.FallOffEndMultiplier - 1f) * t;
    }

    public static float DamageAt(float distance, SimConfig c) => c.Damage * FallOff(distance, c);

    /// <summary>As <see cref="FallOff(float, SimConfig)"/> for a weapon of a loadout.</summary>
    public static float FallOff(float distance, WeaponSpec w)
    {
        if (distance <= w.FallOffStart) return 1f;
        if (distance >= w.FallOffEnd || w.FallOffEnd <= w.FallOffStart) return w.FallOffEndMultiplier;
        float t = (distance - w.FallOffStart) / (w.FallOffEnd - w.FallOffStart);
        return 1f + (w.FallOffEndMultiplier - 1f) * t;
    }

    public static float DamageAt(float distance, WeaponSpec w) => w.Damage * FallOff(distance, w);

    /// <summary>
    /// Ray against a player's hit volumes standing at <paramref name="feet"/>: the install's ragdoll-derived volumes
    /// (<see cref="SimConfig.HitVolumes"/>, M20; this overload faces them along yaw 0) or the placeholder head sphere and
    /// vertical body capsule. Returns the nearer hit within range. A shot fired from inside a target's volumes (players do
    /// not collide yet) does not hit that target.
    /// </summary>
    public static (HitZone Zone, float Distance) HitTest(Vector3 origin, Vector3 direction, Vector3 feet, SimConfig c)
        => HitTest(origin, direction, feet, c, c.MaxRange);

    /// <summary>
    /// Whether a point is inside the space a player's hit volumes occupy: with <see cref="SimConfig.HitVolumes"/>, inside one
    /// of them (the player facing <paramref name="yaw"/>); with the placeholders, an upright cylinder of the body radius from
    /// BodyBottom to the top of the head.
    /// </summary>
    public static bool InsideHitVolumes(Vector3 point, Vector3 feet, SimConfig c, float yaw = 0f)
    {
        if (c.HitVolumes is { } volumes) return HitVolumes.Contains(volumes, point, feet, yaw) != HitZone.None;
        var local = point - feet;
        return local.X * local.X + local.Y * local.Y <= c.BodyRadius * c.BodyRadius && local.Z >= c.BodyBottom && local.Z <= c.HeadHeight + c.HeadRadius;
    }

    /// <summary>
    /// The hit shape a point is inside (the head sphere first, then the body capsule; the same shapes <see cref="HitTest"/>
    /// rays hit), or <see cref="HitZone.None"/>. Unlike <see cref="InsideHitVolumes"/> (the hit-scan exclusion, a larger
    /// upright cylinder), a point beside the head or over the shoulder is outside.
    /// </summary>
    public static HitZone InsideHitShapes(Vector3 point, Vector3 feet, SimConfig c, float yaw = 0f)
    {
        if (c.HitVolumes is { } volumes) return HitVolumes.Contains(volumes, point, feet, yaw);
        if (Vector3.DistanceSquared(point, feet + new Vector3(0, 0, c.HeadHeight)) <= c.HeadRadius * c.HeadRadius) return HitZone.Head;
        float low = c.BodyBottom + c.BodyRadius, high = MathF.Max(low + 1e-3f, c.BodyTop - c.BodyRadius);
        var local = point - feet;
        var axis = new Vector3(0, 0, Math.Clamp(local.Z, low, high));
        return Vector3.DistanceSquared(local, axis) <= c.BodyRadius * c.BodyRadius ? HitZone.Body : HitZone.None;
    }

    /// <summary>As above, within <paramref name="maxRange"/> (the weapon's).</summary>
    public static (HitZone Zone, float Distance) HitTest(Vector3 origin, Vector3 direction, Vector3 feet, SimConfig c, float maxRange, float yaw = 0f)
        => InsideHitVolumes(origin, feet, c, yaw) ? (HitZone.None, float.MaxValue) : HitShapes(origin, direction, feet, c, maxRange, yaw);

    /// <summary>
    /// A ray against the hit shapes (head sphere, body capsule) within <paramref name="maxRange"/>, without
    /// <see cref="HitTest"/>'s exclusion of origins inside the hit-scan cylinder (a ray starting inside a shape hits it at 0).
    /// </summary>
    public static (HitZone Zone, float Distance) HitShapes(Vector3 origin, Vector3 direction, Vector3 feet, SimConfig c, float maxRange, float yaw = 0f)
    {
        if (c.HitVolumes is { } volumes) return HitVolumes.Raycast(volumes, origin, direction, feet, yaw, maxRange);
        var zone = HitZone.None; float best = maxRange;
        if (RaySphere(origin, direction, feet + new Vector3(0, 0, c.HeadHeight), c.HeadRadius) is { } h && h <= best) { best = h; zone = HitZone.Head; }
        // BodyBottom and BodyTop are the capsule's outer extents, so the body ends where the head begins.
        float low = c.BodyBottom + c.BodyRadius, high = MathF.Max(low + 1e-3f, c.BodyTop - c.BodyRadius);
        if (RayCapsule(origin, direction, feet + new Vector3(0, 0, low), feet + new Vector3(0, 0, high), c.BodyRadius) is { } b && b < best) { best = b; zone = HitZone.Body; }
        return (zone, zone == HitZone.None ? float.MaxValue : best);
    }

    /// <summary>
    /// Shield first, at the shield multiplier for the zone; whatever the shield cannot absorb is converted back to raw
    /// damage and applied to health at the health multiplier. Health 0 kills.
    /// </summary>
    public static (PlayerState After, float ShieldDamage, float HealthDamage) ApplyDamage(PlayerState s, float damage, HitZone zone, SimConfig c) =>
        ApplyDamage(s, damage,
            zone == HitZone.Head ? c.ShieldHeadMultiplier : c.ShieldBodyMultiplier,
            zone == HitZone.Head ? c.HeadMultiplier : c.BodyMultiplier, c);

    /// <summary>As above with the multipliers of a loadout weapon.</summary>
    public static (PlayerState After, float ShieldDamage, float HealthDamage) ApplyDamage(PlayerState s, float damage, HitZone zone, WeaponSpec w, SimConfig c) =>
        ApplyDamage(s, damage,
            zone == HitZone.Head ? w.ShieldHeadMultiplier : w.ShieldBodyMultiplier,
            zone == HitZone.Head ? w.HeadMultiplier : w.BodyMultiplier, c);

    /// <summary>As above with explicit multipliers (melee weapons carry their own).</summary>
    public static (PlayerState After, float ShieldDamage, float HealthDamage) ApplyDamage(PlayerState s, float damage, float shieldMultiplier, float healthMultiplier, SimConfig c)
    {
        if (!s.Alive || damage <= 0f) return (s, 0f, 0f);
        float shieldDamage = 0f, raw = damage;
        if (s.Shield > 0f && shieldMultiplier > 0f)
        {
            shieldDamage = MathF.Min(s.Shield, raw * shieldMultiplier);
            raw -= shieldDamage / shieldMultiplier;
        }
        float healthDamage = MathF.Max(0f, raw) * healthMultiplier;
        float health = s.Health - healthDamage;
        var after = s with { Shield = s.Shield - shieldDamage, Health = MathF.Max(0f, health), SinceDamage = 0f, HealthRegenWaived = false };
        if (shieldDamage > 0f || healthDamage > 0f)
        {
            // protocol 71: the damage mark: the counter rises at most once per tick per victim (a many-pellet weapon cannot wrap it), the shield and health bits of the tick's damages are ORed;
            // a damage that took nothing (zero multipliers) leaves the mark alone.
            bool fresh = s.DamageFresh;
            after = after with
            {
                DamageCount = fresh ? s.DamageCount : (byte)((s.DamageCount + 1) & 7), DamageFresh = true,
                DamageShield = (fresh && s.DamageShield) || shieldDamage > 0f, DamageHealth = (fresh && s.DamageHealth) || healthDamage > 0f,
            };
        }
        if (health <= 0f) after = Killed(after, c);
        else if ((shieldDamage > 0f || healthDamage > 0f) && CancelGate.Active(c)) after = CancelGate.OnDamage(after, c);   // cancel-editor: a damage that ends the action in progress when the table says so
        return (after, shieldDamage, healthDamage);
    }

    static float? RaySphere(Vector3 o, Vector3 d, Vector3 center, float r)
    {
        var m = o - center;
        float b = Vector3.Dot(m, d), cc = Vector3.Dot(m, m) - r * r;
        if (cc > 0f && b > 0f) return null;
        float disc = b * b - cc;
        if (disc < 0f) return null;
        return MathF.Max(0f, -b - MathF.Sqrt(disc));
    }

    /// Ray against a capsule (segment a–b, radius r): nearest distance along the ray, or null.
    static float? RayCapsule(Vector3 o, Vector3 d, Vector3 a, Vector3 b, float r)
    {
        // Sample the closest approach between the ray and the segment, then refine with the end spheres and the cylinder.
        float? best = null;
        void Take(float? t) { if (t is { } v && (best is null || v < best)) best = v; }
        Take(RaySphere(o, d, a, r));
        Take(RaySphere(o, d, b, r));
        var axis = b - a; float len = axis.Length(); var u = axis / len;
        // Cylinder: project onto the plane perpendicular to the axis.
        var dp = d - Vector3.Dot(d, u) * u;
        var op = (o - a) - Vector3.Dot(o - a, u) * u;
        float A = Vector3.Dot(dp, dp), B = Vector3.Dot(op, dp), C = Vector3.Dot(op, op) - r * r;
        if (A > 1e-9f)
        {
            float disc = B * B - A * C;
            if (disc >= 0f)
            {
                float t = (-B - MathF.Sqrt(disc)) / A;
                if (t < 0f && C <= 0f) t = 0f;   // starts inside
                if (t >= 0f)
                {
                    float along = Vector3.Dot(o + d * t - a, u);
                    if (along >= 0f && along <= len) Take(t);
                }
            }
        }
        return best;
    }
}

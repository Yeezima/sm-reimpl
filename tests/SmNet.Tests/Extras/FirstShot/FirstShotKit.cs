using System.Numerics;
using SmSim;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// First shot (player feel batch 2026-11-29, item 1): the synthetic classes and configs of the first-shot tests. No install data.
/// <list type="bullet">
/// <item><see cref="Faithful"/>: no added content (the faithful rules: the M31 raise, the 2026-11-01 no-fire sprint, the old pistol cancel).</item>
/// <item><see cref="Flag"/>: <see cref="ContentExtras.FirstShot"/> alone (the rules under test).</item>
/// <item><see cref="Restored"/>: the flag with the restore switch <c>--old-first-shot</c>.</item>
/// <item><see cref="Item1"/>: the flag with move fire's restore switch <c>--old-move-fire</c> (item 1b, 2026-12-01): item 1's rules alone, for the tests that pin them where move fire changes them.</item>
/// </list>
/// </summary>
internal static class FirstShotKit
{
    public const float Dt = 1f / 30f;
    public const float Run = 6.5f, SprintSpeed = 10f;

    static WeaponSpec Gun(string name, WeaponSlot slot, TriggerKind trigger, float cooldown, int clip) =>
        new(name, slot, trigger, 20f, cooldown, clip, clip * 4, 1.0f, 250f, 245f, 250f, 1f, 2.5f, 1f, 0.5f, 0.5f);

    // The families' raise delays (spec "Hip fire"): pistol 0.167 s (5 ticks), rifle 0.2 s (6), the heavy family 0.333 s (10).
    public static readonly WeaponSpec BoltPistol = Gun("bolt_pistol", WeaponSlot.Pistol, TriggerKind.SemiAuto, 0.25f, 10) with { RaiseDelay = 1f / 6f };
    public static readonly WeaponSpec PlasmaPistol = ChargeTests.PlasmaPistol with { RaiseDelay = 1f / 6f };
    public static readonly WeaponSpec Rifle = Gun("bolter", WeaponSlot.Ranged, TriggerKind.FullAuto, 0.133f, 30) with { RaiseDelay = 0.2f };
    public static readonly WeaponSpec Burst = Gun("stalker_burst", WeaponSlot.Ranged, TriggerKind.SemiAuto, 0.475f, 12) with { RaiseDelay = 0.2f, BurstLength = 3, BurstInterval = 0.1f };
    public static readonly WeaponSpec HeavyGun = Gun("heavy_family", WeaponSlot.Ranged, TriggerKind.SemiAuto, 0.3f, 20) with { RaiseDelay = 0.333f };
    public static readonly WeaponSpec ReadyHeavy = Gun("ready_heavy", WeaponSlot.Ranged, TriggerKind.FullAuto, 0.233f, 100) with { AlwaysReady = true, RaiseDelay = 0.333f };

    // Light strikes with a RangedAt after the hit (the placeholder shape: hit 0.3 s, combo 0.5-0.8 s, RangedAt 0.45 s, MoveAt 0.8 s), the third ends the string and resets it at 1.0 s.
    static readonly MeleeStep Light = new(1.5f, 0.3f, 0.5f, 0.8f, 0.45f, 0.8f, 40f, 20f, 3.5f);
    public static readonly IReadOnlyList<MeleeStep> LightSteps = [Light, Light, Light with { StringEnd = true, StringResetAt = 1.0f }];
    // A heavy stun strike, and the heavy classes' in-place stomp (uninterruptible).
    public static readonly IReadOnlyList<MeleeStep> HeavySteps = [new MeleeStep(1.2f, 0.4f, 0.6f, 0.9f, 0.7f, 0.9f, 60f, 20f, 2f)];
    public static readonly IReadOnlyList<MeleeStep> StompSteps = [new MeleeStep(1.6f, 0.5f, 2f, 2f, 1.4f, 1.4f, 60f, 20f, 0f) { InPlace = true }];

    public const int AssaultBolt = 0, AssaultPlasma = 1, Tactical = 2, TacticalBurst = 3, Devastator = 4, ReadyDevastator = 5, PlainPistol = 6, PlainRifle = 7;

    static readonly SimConfig Raw = new()
    {
        Cancel = CancelLive.Of(CancelData.Baseline),
        Weapons = [BoltPistol, PlasmaPistol, Rifle, Burst, HeavyGun, ReadyHeavy],
        Classes =
        [
            new ClassLoadout("assault", -1, 0, LightSteps) { MeleeHeavy = HeavySteps, JumpPack = 0, Evade = 0 },
            new ClassLoadout("assault_plasma", -1, 1, LightSteps) { MeleeHeavy = HeavySteps, JumpPack = 0, Evade = 0 },
            new ClassLoadout("tactical", 2, 0, LightSteps) { MeleeHeavy = HeavySteps, Evade = 1 },
            new ClassLoadout("tactical_burst", 3, 0, LightSteps) { MeleeHeavy = HeavySteps, Evade = 1 },
            new ClassLoadout("devastator", 4, 0, LightSteps) { MeleeHeavy = StompSteps, Evade = 2 },
            new ClassLoadout("devastator_ready", 5, 0, LightSteps) { MeleeHeavy = StompSteps, Evade = 2 },
            new ClassLoadout("plain_pistol", -1, 0, LightSteps) { MeleeHeavy = HeavySteps },
            new ClassLoadout("plain_rifle", 2, 1, LightSteps) { MeleeHeavy = HeavySteps },
        ],
        JumpPacks = [JumpPackTests.Pack with { MaxPower = 110f }],
        Evades = [JumpPackDashTests.Dash, EvadeTests.Roll, EvadeTests.Hop],
        Thrown = [GrenadeTests.Frag],
        RunSpeed = Run, StrafeSpeed = 6f, BackSpeed = 4.5f, SprintSpeed = SprintSpeed, AimRunSpeed = 3f, AimStrafeSpeed = 3f, AimBackSpeed = 2f,
        GroundTimeToMaxSpeed = 0.2f, MaxAcceleration = 100f, HealthMax = 1e6f,
    };

    static readonly SimConfig Base = Raw with { Classes = [.. Raw.Classes.Select(cl => cl with { EquipmentChoices = [0] })] };   // every class carries the frag
    public static readonly SimConfig Faithful = Base;
    public static readonly SimConfig Flag = Base with { Extras = ContentExtras.FirstShot };
    public static readonly SimConfig Restored = Flag with { OldFirstShot = true };
    public static readonly SimConfig Item1 = Flag with { OldMoveFire = true };

    public static PlayerState Fresh(SimConfig c, int cls, WeaponSlot? slot = null)
    {
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = cls, Equipment = 0 }, c);
        return slot is { } sl ? s with { Slot = sl } : s;
    }

    public static PlayerState Step(ref PlayerState s, SimConfig c, InputButtons b, out SelfEvents e, float mx = 0f, float my = 0f)
    {
        s = Combat.StepPlayer(s, new PlayerInput(0, mx, my, 0f, b), c, out e);
        return s;
    }

    public static SelfEvents Step(ref PlayerState s, SimConfig c, InputButtons b, float mx = 0f, float my = 0f)
    {
        s = Combat.StepPlayer(s, new PlayerInput(0, mx, my, 0f, b), c, out var e);
        return e;
    }

    public static float Speed(PlayerState s) => new Vector2(s.Velocity.X, s.Velocity.Y).Length();

    /// <summary>Ticks of a script; returns the ticks (1-based) a shot left.</summary>
    public static List<int> ShotTicks(ref PlayerState s, SimConfig c, Func<int, InputButtons> buttons, int ticks, Func<int, float>? my = null)
    {
        var shots = new List<int>();
        for (int k = 1; k <= ticks; k++)
            if (Step(ref s, c, buttons(k), 0f, my?.Invoke(k) ?? 0f).Fired) shots.Add(k);
        return shots;
    }
}

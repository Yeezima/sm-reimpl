using System.Numerics;
using SmSim;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>The kinds of move a pistol fires through (move fire tests).</summary>
public enum Move { Roll, HeavyHop, SideHop, Dash }

/// <summary>
/// Move fire (player feel batch item 1b, owner 2026-12-01): the synthetic classes and configs of the move-fire tests. No install data.
/// Every gun carries spread sets that differ by movement band (idle, walking, running, aiming), so the idle-band rule shows.
/// <list type="bullet">
/// <item><see cref="Faithful"/>: no added content.</item>
/// <item><see cref="On"/>: <see cref="ContentExtras.FirstShot"/> alone: item 1 and move fire.</item>
/// <item><see cref="Item1"/>: the flag with <c>--old-move-fire</c>: item 1's rules alone.</item>
/// </list>
/// </summary>
internal static class MoveFireKit
{
    public const float Dt = 1f / 30f;
    public const InputButtons F = InputButtons.Fire, N = InputButtons.None, J = InputButtons.Jump, M = InputButtons.Melee, S = InputButtons.Sprint, A = InputButtons.Aim;

    static SpreadSet Set(string name, float initial, float max) => new(name, new ScatterSet(initial, initial * 0.8f, 0.2f, max, max * 0.8f, 3f, 0.25f), HandlingSet.None);

    /// <summary>Spread sets by band: standing idle, walking, running; aiming idle, walking, running (each wider than the last while standing).</summary>
    public static SpreadSpec Bands(float idle) => new(new SpreadStances(
        [Set("idle", idle, idle * 3f), Set("walk", idle * 2.5f, idle * 5f), Set("run", idle * 5f, idle * 8f), Set("aim", idle * 0.3f, idle * 1.5f), Set("aim_walk", idle * 0.6f, idle * 2f), Set("aim_run", idle * 1.2f, idle * 3f)]), []);

    static WeaponSpec Gun(string name, WeaponSlot slot, TriggerKind trigger, float cooldown, int clip) =>
        new(name, slot, trigger, 20f, cooldown, clip, clip * 4, 1.0f, 250f, 245f, 250f, 1f, 2.5f, 1f, 0.5f, 0.5f);

    public static readonly WeaponSpec BoltPistol = Gun("bolt_pistol", WeaponSlot.Pistol, TriggerKind.SemiAuto, 0.25f, 10) with { RaiseDelay = 1f / 6f, Spread = Bands(0.5f) };
    public static readonly WeaponSpec PlasmaPistol = ChargeTests.PlasmaPistol with { RaiseDelay = 1f / 6f, Spread = Bands(0.6f) };
    public static readonly WeaponSpec Rifle = Gun("bolter", WeaponSlot.Ranged, TriggerKind.FullAuto, 0.133f, 30) with { RaiseDelay = 0.2f, Spread = Bands(0.25f) };
    public static readonly WeaponSpec Burst = Gun("stalker_burst", WeaponSlot.Ranged, TriggerKind.SemiAuto, 0.475f, 12) with { RaiseDelay = 0.2f, BurstLength = 3, BurstInterval = 0.1f, Spread = Bands(0.4f) };
    public static readonly WeaponSpec HeavyGun = Gun("heavy_bolter", WeaponSlot.Ranged, TriggerKind.FullAuto, 0.12f, 60) with { RaiseDelay = 0.333f, Spread = Bands(0.9f) };
    /// <summary>True Grit: a bolter carried in the pistol slot (the slot rule makes it a pistol-family weapon).</summary>
    public static readonly WeaponSpec TrueGrit = Gun("bolter_true_grit", WeaponSlot.Pistol, TriggerKind.FullAuto, 0.133f, 30) with { RaiseDelay = 0.2f, Spread = Bands(0.35f) };
    /// <summary>The Ork's slugga (the Ork's pistol slot).</summary>
    public static readonly WeaponSpec Slugga = Gun("slugga", WeaponSlot.Pistol, TriggerKind.SemiAuto, 0.2f, 12) with { RaiseDelay = 1f / 6f, Spread = Bands(0.7f) };

    static readonly MeleeStep Light = new(1.5f, 0.3f, 0.5f, 0.8f, 0.45f, 0.8f, 40f, 20f, 3.5f);
    static readonly IReadOnlyList<MeleeStep> LightSteps = [Light, Light, Light with { StringEnd = true }];
    static readonly IReadOnlyList<MeleeStep> HeavySteps = [new MeleeStep(1.2f, 0.4f, 0.6f, 0.9f, 0.7f, 0.9f, 60f, 20f, 2f)];
    static readonly IReadOnlyList<MeleeStep> StompSteps = [new MeleeStep(1.6f, 0.5f, 2f, 2f, 1.4f, 1.4f, 60f, 20f, 0f) { InPlace = true }];

    public const int AssaultBolt = 0, AssaultPlasma = 1, Tactical = 2, TacticalPlasma = 3, TacticalBurst = 4, Devastator = 5, TrueGritTactical = 6, Ork = 7;
    public static readonly int[] AllClasses = [AssaultBolt, AssaultPlasma, Tactical, TacticalPlasma, TacticalBurst, Devastator, TrueGritTactical, Ork];

    static EvadeMove Window(EvadeMove m) => m with { DashAttackAt = 10f / 30f };
    static readonly EvadeSpec Dash = JumpPackDashTests.Dash with
    {
        Forward = Window(JumpPackDashTests.Dash.Forward), Back = Window(JumpPackDashTests.Dash.Back), Left = Window(JumpPackDashTests.Dash.Left), Right = Window(JumpPackDashTests.Dash.Right),
    };
    /// <summary>The Ork's side hop: the roll's clip, side clips only (no height, so <see cref="Combat.IsRoll"/> counts it as a roll too).</summary>
    public static readonly EvadeSpec SideHop = EvadeTests.Roll with { Name = "side", SideOnly = true, AnimationSet = "ork_side_hop" };

    static readonly SimConfig Raw = new()
    {
        Cancel = CancelLive.Of(CancelData.Baseline),
        Weapons = [BoltPistol, PlasmaPistol, Rifle, Burst, HeavyGun, TrueGrit, Slugga],
        Classes =
        [
            new ClassLoadout("assault", -1, 0, LightSteps) { MeleeHeavy = HeavySteps, JumpPack = 0, Evade = 0 },
            new ClassLoadout("assault_plasma", -1, 1, LightSteps) { MeleeHeavy = HeavySteps, JumpPack = 0, Evade = 0 },
            new ClassLoadout("tactical", 2, 0, LightSteps) { MeleeHeavy = HeavySteps, MeleeRush = RushTests.Spec, Evade = 1 },
            new ClassLoadout("tactical_plasma", 2, 1, LightSteps) { MeleeHeavy = HeavySteps, MeleeRush = RushTests.Spec, Evade = 1 },
            new ClassLoadout("tactical_burst", 3, 0, LightSteps) { MeleeHeavy = HeavySteps, MeleeRush = RushTests.Spec, Evade = 1 },
            new ClassLoadout("devastator", 4, 0, LightSteps) { MeleeHeavy = StompSteps, MeleeRush = RushTests.Spec, Evade = 2 },
            new ClassLoadout("tactical_true_grit", 2, 5, LightSteps) { MeleeHeavy = HeavySteps, MeleeRush = RushTests.Spec, Evade = 1 },
            new ClassLoadout("ork", -1, 6, LightSteps) { MeleeHeavy = HeavySteps, MeleeRush = RushTests.Spec, Evade = 3 },
        ],
        JumpPacks = [JumpPackTests.Pack with { MaxPower = 110f, DashAttack = JumpPackAttackTests.DashAttack }],
        Evades = [Dash, EvadeTests.Roll, EvadeTests.Hop, SideHop],
        Thrown = [GrenadeTests.Frag],
        RunSpeed = 6.5f, StrafeSpeed = 6f, BackSpeed = 4.5f, SprintSpeed = 10f, AimRunSpeed = 3f, AimStrafeSpeed = 3f, AimBackSpeed = 2f,
        GroundTimeToMaxSpeed = 0.2f, MaxAcceleration = 100f, HealthMax = 1e6f,
    };

    public static readonly SimConfig Faithful = Raw with { Classes = [.. Raw.Classes.Select(cl => cl with { EquipmentChoices = [0] })] };
    public static readonly SimConfig On = Faithful with { Extras = ContentExtras.FirstShot };
    public static readonly SimConfig Item1 = On with { OldMoveFire = true };
    /// <summary>The flag with <c>--old-move-fire-evades</c>: the 2026-12-01 move fire in the evades (a pistol fires in the roll, the heavy hop and the side hop), as Musou Mode and Warfront keep it.</summary>
    public static readonly SimConfig On1201 = On with { OldMoveFireEvades = true };

    public static PlayerState Fresh(SimConfig c, int cls, WeaponSlot? slot = null)
    {
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = cls, Equipment = 0 }, c);
        return slot is { } sl ? s with { Slot = sl } : s;
    }

    public static SelfEvents Step(ref PlayerState s, SimConfig c, InputButtons b, float mx = 0f, float my = 0f, uint tick = 0)
    {
        s = Combat.StepPlayer(s, new PlayerInput(tick, mx, my, 0f, b), c, out var e);
        return e;
    }

    /// <summary>The pistol slot in hand when the class has one in that slot (every kit class does).</summary>
    public static WeaponSlot PistolSlot => WeaponSlot.Pistol;

    /// <summary>A body sprinting forward on the ground (30 ticks of Shift + W), ready to charge.</summary>
    public static PlayerState Sprinted(SimConfig c, int cls, WeaponSlot? slot = null)
    {
        var s = Fresh(c, cls, slot);
        for (int k = 0; k < 30; k++) Step(ref s, c, S, 0f, 1f);
        return s;
    }

    public static (int Cls, float Mx, float My) MoveSetup(Move m) => m switch
    {
        Move.Roll => (Tactical, 0f, 1f),
        Move.HeavyHop => (Devastator, 0f, 1f),
        Move.SideHop => (Ork, 1f, 0f),
        Move.Dash => (AssaultBolt, 0f, 1f),
        _ => throw new ArgumentException(m.ToString()),
    };

    /// <summary>
    /// One run of a move started by Space on tick 0 (the stick on that tick only: the direction is latched at the press, and no stick ends the move early), with <paramref name="fire"/> on each tick; returns every tick's state and events (ticks 0..<paramref name="ticks"/>-1).
    /// The pistol slot is in hand unless <paramref name="slot"/> says otherwise.
    /// </summary>
    public static List<(PlayerState S, SelfEvents E)> RunMove(SimConfig c, Move m, Func<int, InputButtons> fire, int ticks = 70, WeaponSlot? slot = null, Func<PlayerState, PlayerState>? setup = null, int? cls0 = null)
    {
        var (cls, mx, my) = MoveSetup(m);
        cls = cls0 ?? cls;
        var s = Fresh(c, cls, slot ?? WeaponSlot.Pistol);
        if (setup is not null) s = setup(s);
        var list = new List<(PlayerState, SelfEvents)>();
        for (int k = 0; k < ticks; k++)
        {
            // A dash: a one-tick tap of Space (the take-off turns into the dash on its release).
            var b = (k == 0 ? J : N) | fire(k);
            var e = Step(ref s, c, b, k == 0 ? mx : 0f, k == 0 ? my : 0f, (uint)k);
            list.Add((s, e));
        }
        return list;
    }

    /// <summary>The ticks (0-based) of a run on which the evade is under way after the tick.</summary>
    public static List<int> EvadeTicksOf(List<(PlayerState S, SelfEvents E)> run) => [.. run.Select((r, k) => (r, k)).Where(p => p.r.S.EvadeTicks > 0).Select(p => p.k)];

    public static float Speed(PlayerState s) => new Vector2(s.Velocity.X, s.Velocity.Y).Length();
}

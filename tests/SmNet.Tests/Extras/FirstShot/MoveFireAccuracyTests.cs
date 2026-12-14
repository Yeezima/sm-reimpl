using System.Numerics;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// Move fire (item 1b, plan D.1): every shot on the move is on target. A synthetic camera 1 m right of, 1 m behind and 0.3 m above the eye looks at a point 10 m or 30 m along the view; the
/// input carries the converged shot (the camera ray's point nearest the eye and the camera ray's direction, as the client's <c>Converged</c> sends it, from the eye of the state the client
/// predicted before the tick). For each state and weapon, 200 shots (each with its own scatter draw): the unscattered shot passes within 1 cm of the point (the parallel offset), and the
/// scatter stays inside the standing idle ellipse for the bloom (no movement spread). The server's origin rule (World: the eye before the tick's move) and its projectile direction (the view)
/// are checked in a World per cell. The item 1 column (the eye after the move, as before move fire) is printed, not asserted.
/// </summary>
public class MoveFireAccuracyTests(ITestOutputHelper output)
{
    /// <summary>Batch 4 (2026-12-05): these tests pin the 2026-12-01 move fire in the evades (a pistol fires in the roll, the heavy hop and the side hop), which Musou Mode and Warfront keep and
    /// <c>--old-move-fire-evades</c> restores in Classic; Classic's own rule since (no shot in those evades) is in <see cref="MoveFireNoEvadeShotTests"/>.</summary>
    static readonly SimConfig On = MoveFireKit.On1201 with { BarrelShots = false };   // barrel-shots-1213: these pin the camera-ray origin under move fire (the barrel version: BarrelShotTests)

    const float ViewYaw = 0.7f, ViewPitch = -0.05f, Deg = MathF.PI / 180f;

    /// <summary>One cell: the class, the slot, the script before the shot (tick -> buttons, stick), and the shot tick's buttons and stick.</summary>
    sealed record Cell(string Name, int Cls, WeaponSlot Slot, Func<int, (InputButtons B, float Mx, float My)> Before, int Ticks, InputButtons Shot, float ShotMy = 0f, Func<PlayerState, bool>? Check = null);

    static (InputButtons, float, float) Idle(int _) => (N, 0f, 0f);

    static IEnumerable<Cell> Cells()
    {
        var weapons = new (string Name, int Cls, WeaponSlot Slot)[]
        {
            ("bolt pistol", Tactical, WeaponSlot.Pistol), ("plasma tap", TacticalPlasma, WeaponSlot.Pistol), ("true grit", TrueGritTactical, WeaponSlot.Pistol),
            ("slugga", Ork, WeaponSlot.Pistol), ("bolter", Tactical, WeaponSlot.Ranged), ("heavy bolter", Devastator, WeaponSlot.Ranged),
        };
        foreach (var w in weapons)
        {
            bool plasma = w.Name == "plasma tap";
            // The plasma pistol's tap: pressed on the tick before and released on the shot tick; every other weapon: the press is the shot.
            InputButtons shot = plasma ? N : F;
            (InputButtons, float, float) Press(int k, int last, (InputButtons B, float Mx, float My) b) => plasma && k == last ? (b.B | F, b.Mx, b.My) : b;
            yield return new($"standing / {w.Name}", w.Cls, w.Slot, k => Press(k, 9, (N, 0f, 0f)), 10, shot);
            yield return new($"sprint pull / {w.Name}", w.Cls, w.Slot, k => Press(k, 29, (S, 0f, 1f)), 30, shot | S, 1f);
            yield return new($"charge / {w.Name}", w.Cls, w.Slot, k => Press(k, 35, k < 30 ? (S, 0f, 1f) : k == 30 ? (S | InputButtons.MeleeHeavy, 0f, 1f) : (N, 0f, 0f)), 36, shot,
                Check: s => s.Rush != RushPhase.None);
            if (w.Slot == WeaponSlot.Pistol)
            {
                // The roll (the Ork: its side hop) at tick 2, mid, last, and the stick's cut.
                int evadeClass = w.Cls;
                float mx = w.Cls == Ork ? 1f : 0f, my = w.Cls == Ork ? 0f : 1f;
                foreach (var (name, at) in new[] { ("tick 2", 1), ("mid", 14), ("last", 28) })
                    yield return new($"roll {name} / {w.Name}", evadeClass, w.Slot, k => Press(k, at, k == 0 ? (J, mx, my) : (N, 0f, 0f)), at + 1, shot, Check: s => s.EvadeTicks > 0);
                yield return new($"roll cut / {w.Name}", evadeClass, w.Slot, k => Press(k, 24, k == 0 ? (J, mx, my) : (N, 0f, 0f)), 25, shot, 1f);
            }
        }
        // The heavy hop with the Devastator's pistol; the dash (start, apex, end), its landing; the jump-pack flight (take-off, ascent, hang, fall); the tackle; the first tick after a roll or hop for a rifle and a heavy.
        yield return new("heavy hop / bolt pistol", Devastator, WeaponSlot.Pistol, k => k == 0 ? (J, 0f, 1f) : (N, 0f, 0f), 8, F, Check: s => s.EvadeTicks > 0);
        foreach (var (name, at) in new[] { ("dash start", 3), ("dash apex", 12), ("dash end", 19), ("landing", 25) })
            foreach (var (wn, cls) in new[] { ("bolt pistol", AssaultBolt), ("plasma tap", AssaultPlasma) })
                yield return new($"{name} / {wn}", cls, WeaponSlot.Pistol, k => ((k == 0 ? J : N) | (cls == AssaultPlasma && k == at - 1 ? F : N), 0f, k == 0 ? 1f : 0f), at,
                    cls == AssaultPlasma ? N : F, Check: s => s.EvadeTicks > 0);
        foreach (var (name, at) in new[] { ("take-off", 2), ("ascent", 8), ("hang", 16), ("fall", 26) })
            yield return new($"{name} / bolt pistol", AssaultBolt, WeaponSlot.Pistol, k => (k < 13 ? J : N, 0f, 0f), at, F, Check: s => s.Jump != JumpPhase.None);
        yield return new("tackle / bolt pistol", AssaultBolt, WeaponSlot.Pistol, k => ((k == 0 ? J : N) | (k == 12 ? M : N), 0f, k == 0 ? 1f : 0f), 20, F, Check: s => Rush.IsDash(s.Rush));
        yield return new("after the roll / bolter", Tactical, WeaponSlot.Ranged, k => (k == 0 ? J : N, 0f, k == 0 ? 1f : 0f), 31, F);
        yield return new("after the hop / heavy bolter", Devastator, WeaponSlot.Ranged, k => (k == 0 ? J : N, 0f, k == 0 ? 1f : 0f), 31, F);
    }

    public static TheoryData<float> Distances() => [10f, 30f];

    static PlayerInput Shot(uint tick, InputButtons b, float mx, float my, PlayerState pre, SimConfig c, float distance, out Vector3 target, out Vector3 start)
    {
        var eye = Combat.EyePosition(pre, c);
        var view = Combat.AimDirection(ViewYaw, ViewPitch);
        var forward = Combat.AimDirection(ViewYaw, 0f);
        var right = new Vector3(forward.Y, -forward.X, 0f);
        var camera = eye + right * 1f - forward * 1f + new Vector3(0f, 0f, 0.3f);
        target = eye + view * distance;
        var ray = Vector3.Normalize(target - camera);
        start = camera + ray * MathF.Max(0f, Vector3.Dot(eye - camera, ray));   // the camera ray's point nearest the eye
        return new PlayerInput(tick, mx, my, ViewYaw, b, ViewPitch).WithShot(start, ray, eye);
    }

    static float LineDistance(Vector3 point, Vector3 origin, Vector3 direction)
    {
        var d = Vector3.Normalize(direction);
        var v = point - origin;
        return (v - d * Vector3.Dot(v, d)).Length();
    }

    static float Angle(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f));

    [Theory]
    [MemberData(nameof(Distances))]
    public void Every_shot_on_the_move_is_on_target_with_the_idle_spread(float distance)
    {
        var c = On;
        int cells = 0;
        foreach (var cell in Cells())
        {
            // The state before the shot tick (the script with the view held), then the shot tick with 200 scatter draws.
            var pre = Fresh(c, cell.Cls, cell.Slot);
            for (int k = 0; k < cell.Ticks; k++)
            {
                var (b, mx, my) = cell.Before(k);
                pre = Combat.StepPlayer(pre, new PlayerInput((uint)k, mx, my, ViewYaw, b, ViewPitch), c, out _);
            }
            float worstParallel = 0f, worstAngle = 0f, worstScatter = 0f, beforeParallel = 0f;
            int fired = 0;
            for (int d = 0; d < 200; d++)
            {
                var input = Shot((uint)(1000 + d * 7), cell.Shot, 0f, cell.ShotMy, pre, c, distance, out var target, out var start);
                var next = Combat.StepPlayer(pre, input, c, out var e);
                Assert.True(e.Fired, $"{cell.Name}: no shot");
                if (cell.Check is { } check) Assert.True(check(next) || check(pre), $"{cell.Name}: not in the state ({next.EvadeTicks}, {next.Jump}, {next.Rush})");
                fired++;
                // The server's rule under move fire: the origin from the eye before the move (World), the direction the input's (Combat.ShotDirection) with the shot's scatter.
                var origin = Combat.ShotOrigin(pre, input, c);
                var straight = Combat.ShotDirection(input, c);
                worstParallel = MathF.Max(worstParallel, LineDistance(target, origin, straight));
                worstAngle = MathF.Max(worstAngle, Angle(straight, target - origin));
                var scattered = Combat.ShotDirection(input, c, next);
                // The idle ellipse for the bloom the shot had: the standing idle set (stance from the state: hip fire here).
                var weapon = Loadouts.InHand(c, next)!;
                var idleSet = weapon.Spread!.For(e.ShotStage).SetFor(SpreadStance.Standing, SpreadMovement.Idle)!.Scatter;
                float bloom = MathF.Max(0f, pre.SpreadBloom);
                float h = MathF.Min(idleSet.MaxHorizontal, idleSet.InitialHorizontal + bloom), v = MathF.Min(idleSet.MaxVertical, idleSet.InitialVertical + bloom);
                float across = next.SpreadYaw / Deg, up = next.SpreadPitch / Deg;
                Assert.True(h <= 0f || (across * across) / (h * h) + (up * up) / (v * v) <= 1f + 1e-3f, $"{cell.Name}: scatter {across:F3},{up:F3} outside the idle ellipse {h:F3},{v:F3}");
                worstScatter = MathF.Max(worstScatter, Angle(scattered, straight) / Deg);
                // Before move fire (item 1, the eye after the move): the parallel offset the tick's own move gave.
                beforeParallel = MathF.Max(beforeParallel, LineDistance(target, Combat.ShotOrigin(next, input, c), straight));
            }
            Assert.True(worstParallel <= 0.01f, $"{cell.Name}: parallel offset {worstParallel * 100f:F2} cm at {distance} m");
            Assert.True(worstAngle < 1e-3f, $"{cell.Name}: the unscattered shot is {worstAngle / Deg:F3} degrees off the point");
            output.WriteLine($"{cell.Name,-30} {distance,2} m: {fired} shots, parallel {worstParallel * 100f:F2} cm (eye after the move: {beforeParallel * 100f:F1} cm), scatter up to {worstScatter:F3} deg");
            cells++;
        }
        Assert.True(cells >= 40, $"only {cells} cells");
    }

    [Fact]
    public void The_idle_band_is_used_at_any_speed_and_the_old_bands_without_move_fire()
    {
        foreach (var w in new[] { BoltPistol, PlasmaPistol, Rifle, Burst, HeavyGun, TrueGrit, Slugga })
        {
            var standing = Fresh(On, Tactical) with { Velocity = Vector3.Zero, SpreadBloom = 0.2f };
            foreach (float speed in new[] { 0.5f, 2f, 6.5f, 10f, 16f, 30f })
            {
                var moving = standing with { Velocity = new Vector3(speed, 0f, 0f) };
                Assert.Equal(Spread.HalfWidths(w, standing, 0, 1f, On), Spread.HalfWidths(w, moving, 0, 1f, On));
                Assert.Equal(Spread.SetFor(w, standing, 0, 1f, idle: false), Spread.SetFor(w, moving, 0, 1f, On.MoveFire));
                if (speed >= Spread.RunSpeed) Assert.NotEqual(Spread.HalfWidths(w, standing, 0, 1f, Item1), Spread.HalfWidths(w, moving, 0, 1f, Item1));
                // The reticle's fraction follows the same rule.
                Assert.Equal(SmContent.ReticleRules.SpreadFraction(w, standing, 1f, idle: true), SmContent.ReticleRules.SpreadFraction(w, moving, 1f, idle: true));
            }
            // Aim mode keeps its own idle set (the stance still counts).
            var aiming = Fresh(On, Tactical) with { Aiming = true };
            Assert.NotEqual(Spread.HalfWidths(w, Fresh(On, Tactical), 0, 1f, On), Spread.HalfWidths(w, aiming, 0, 1f, On));
        }
    }

    [Fact]
    public void A_world_shot_leaves_from_the_eye_before_the_move_along_the_view()
    {
        // The real server: a Tactical rolling with the bolt pistol and the plasma pistol (its charged shot is a projectile), the view turned 40 degrees off the roll's heading.
        foreach (var (cls, charged) in new[] { (Tactical, false), (TacticalPlasma, false), (TacticalPlasma, true) })
        {
            foreach (var config in new[] { On, Item1 })
            {
                var world = new World(config, null, [new SpawnPoint(Vector3.Zero, 0f)]);
                world.Spawn(1, cls);
                // Take the pistol.
                for (int k = 0; k < 40; k++) world.Step(_ => new PlayerInput((uint)k, 0f, 0f, 0f, k == 0 ? InputButtons.SlotPistol : N, 0f));
                Assert.Equal(WeaponSlot.Pistol, world.Players[1].Slot);
                // A charge from before the roll (the charged case), the roll on tick 0 along yaw 0, the view turned to ViewYaw from tick 1, the shot (or release) on tick 10.
                int shotTick = 10;
                Vector3 target = default, start = default;
                PlayerInput last = default;
                for (int k = charged ? -22 : 0; k <= shotTick; k++)
                {
                    var pre = world.Players[1];
                    bool fireDown = charged ? k < shotTick : (cls == TacticalPlasma ? k == shotTick - 1 : k == shotTick);
                    var b = (k == 0 ? J : N) | (fireDown ? F : N);
                    var input = k >= 1 ? Shot((uint)(200 + k), b, 0f, 0f, pre, config, 30f, out target, out start) : new PlayerInput((uint)(200 + k), 0f, k == 0 ? 1f : 0f, 0f, b, 0f);
                    world.Step(_ => input);
                    last = input;
                }
                var after = world.Players[1];
                Assert.True(after.EvadeTicks > 0, "the roll ended early");
                if (config == Item1) { Assert.Empty(world.LastShots); continue; }
                Assert.True(MathF.Abs(after.Yaw - ViewYaw) > 0.5f, "the body turned with the view");
                if (charged)
                {
                    var p = world.Projectiles.Single();
                    var spec = Shots.ProjectileOf(PlasmaPistol, 2)!;
                    var (yaw, _) = Combat.ShotAim(last, config, after);
                    float yawOff = MathF.Abs(MathF.IEEERemainder(MathF.Atan2(-p.Velocity.X, p.Velocity.Y) - yaw, 2f * MathF.PI));
                    output.WriteLine($"charged plasma projectile: yaw off the crosshair {yawOff / Deg:F3} degrees (extra aim {spec.ExtraAimAngle} degrees)");
                    Assert.True(yawOff < 0.5f * Deg, $"the projectile left {yawOff / Deg:F2} degrees off the crosshair");
                }
                else
                {
                    var shot = world.LastShots.Single();
                    float parallel = LineDistance(target, shot.Origin, shot.End - shot.Origin);
                    output.WriteLine($"class {cls}: origin {Vector3.Distance(shot.Origin, start) * 100f:F2} cm from the camera ray's point; the point {parallel * 100f:F2} cm off the shot");
                    Assert.True(Vector3.Distance(shot.Origin, start) < 0.01f);
                    Assert.True(parallel < 0.01f + 30f * MathF.Tan(3f * Deg));   // within the scatter at 30 m
                }
            }
        }
    }
}

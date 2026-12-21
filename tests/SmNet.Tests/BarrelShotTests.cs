using System.Numerics;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// barrel-shots-1213 (owner 2026-12-13: "Real path from barrel", "Hit the cover, no mark", "All modes, switch kept"): every gun shot leaves the muzzle (<see cref="BarrelShots.Muzzle"/>, the
/// measured <see cref="MuzzleTable"/>) and flies straight to the crosshair ray's first hit; cover in front of the barrel takes the hit. The plan's 17 cases (lead 57, plan section 7) on
/// synthetic geometry and weapons only (no game data). Positions use the default config: the legacy bolter (rifle family), a Space Marine at the hip, so the muzzle is the rifle hip row.
/// </summary>
public class BarrelShotTests
{
    const float Deg = MathF.PI / 180f;

    /// <summary>The original exploration camera at level (as AimTests: right, back, up of the feet at yaw 0).</summary>
    static readonly Vector3 RigCamera = new(0.644f, -3.384f, 2.382f);
    /// <summary>The same camera flipped to the left shoulder (the camera batch's flip).</summary>
    static readonly Vector3 FlippedCamera = new(-0.644f, -3.384f, 2.382f);

    internal static SimConfig Tough(SimConfig? c = null) => (c ?? new SimConfig()) with { HealthMax = 1e6f, ShieldMax = 0f, HealthRegenDelay = 1e6f };

    static StaticMesh Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) => new([a, b, c, d], [0, 1, 2, 0, 2, 3]);
    /// <summary>A wall across +Y at <paramref name="y"/> from x0 to x1, from z -1 to <paramref name="top"/>.</summary>
    internal static StaticMesh WallAcross(float y, float x0, float x1, float top) => Quad(new(x0, y, -1f), new(x1, y, -1f), new(x1, y, top), new(x0, y, top));
    internal static CollisionWorld Level(StaticMesh mesh) => new(mesh, mesh);

    static World Make(SimConfig c, CollisionWorld? level, Vector3 shooter, params Vector3[] targets)
    {
        var world = new World(c, level, [new SpawnPoint(shooter, 0f), .. targets.Select(t => new SpawnPoint(t, MathF.PI))]);
        for (int i = 0; i <= targets.Length; i++) world.Spawn(i + 1);
        return world;
    }

    static Vector3 NearestOnRay(Vector3 from, Vector3 direction, Vector3 point)
    {
        var d = Vector3.Normalize(direction);
        return from + d * Vector3.Dot(point - from, d);
    }

    /// <summary>A human's input with the crosshair on <paramref name="point"/> from a camera at <paramref name="camera"/> of the feet (the client's <c>Converged</c>).</summary>
    internal static PlayerInput Crosshair(PlayerState s, SimConfig c, Vector3 point, Vector3? camera = null, uint tick = 0)
    {
        var cam = s.Position + (camera ?? RigCamera);
        var ray = point - cam;
        float yaw = MathF.Atan2(-ray.X, ray.Y), pitch = MathF.Atan2(ray.Z, new Vector2(ray.X, ray.Y).Length());
        var eye = Combat.EyePosition(s, c);
        return new PlayerInput(tick, 0, 0, yaw, InputButtons.Fire, pitch).WithShot(NearestOnRay(cam, ray, eye), ray, eye);
    }

    /// <summary>A bot's input: the view from the eye at <paramref name="point"/>, no origin offset.</summary>
    static PlayerInput FromEye(PlayerState s, SimConfig c, Vector3 point, uint tick = 0)
    {
        var to = point - Combat.EyePosition(s, c);
        return new PlayerInput(tick, 0, 0, MathF.Atan2(-to.X, to.Y), InputButtons.Fire, MathF.Atan2(to.Z, new Vector2(to.X, to.Y).Length()));
    }

    static PlayerInput Idle(uint tick = 0) => new(tick, 0, 0, MathF.PI, InputButtons.None);

    static float LineDistance(Vector3 origin, Vector3 direction, Vector3 point)
    {
        var d = Vector3.Normalize(direction);
        var v = point - origin;
        return (v - d * Vector3.Dot(v, d)).Length();
    }

    static Vector3 Chest(Vector3 feet, SimConfig c) => feet + new Vector3(0, 0, (c.BodyBottom + c.BodyTop) / 2f);
    static Vector3 Head(Vector3 feet, SimConfig c) => feet + new Vector3(0, 0, c.HeadHeight);

    // ---------------------------------------------------------------- 1. open ground

    [Theory]
    [InlineData(5f)]
    [InlineData(15f)]
    [InlineData(40f)]
    public void On_open_ground_the_shot_leaves_the_muzzle_and_passes_the_aim_point(float distance)
    {
        var c = Tough();
        var level = Level(WallAcross(distance, -50f, 50f, 30f));
        var world = Make(c, level, Vector3.Zero);
        var s = world.Players[1];
        var input = Crosshair(s, c, new Vector3(0.3f, distance, 1.2f));
        var ray = BarrelShots.HitScan(s, input, c, level, null, 250f, null)!.Value;
        Assert.False(ray.Blocked);
        Assert.Equal(distance, ray.AimPoint.Y, 1e-3f);   // the crosshair ray's first hit: the wall
        Assert.Equal(BarrelShots.Muzzle(s, input.Yaw, input.Pitch, c)!.Value, ray.Origin);
        Assert.True(LineDistance(ray.Origin, ray.Direction, ray.AimPoint) < 1e-3f);

        world.Step(id => id == 1 ? input : Idle());
        var shot = Assert.Single(world.LastShots);
        Assert.Equal(ShotHit.World, shot.Hit);
        Assert.True(Vector3.Distance(ray.Origin, shot.Origin) < 1e-5f, $"origin {shot.Origin} vs muzzle {ray.Origin}");
        Assert.True(Vector3.Distance(ray.AimPoint, shot.End) < 1e-3f, $"end {shot.End} vs aim point {ray.AimPoint}");
    }

    // ---------------------------------------------------------------- 2. low cover

    [Fact]
    public void Over_low_cover_a_clear_barrel_hits_and_a_barrel_on_the_wall_hits_the_wall()
    {
        var c = Tough();
        var target = new Vector3(0.3f, 8f, 0f);
        // Waist-high cover (1 m): the barrel line to the chest passes over it.
        var low = Level(WallAcross(3f, -20f, 20f, 1.0f));
        var world = Make(c, low, Vector3.Zero, target);
        world.Step(id => id == 1 ? Crosshair(world.Players[1], c, Chest(target, c) + new Vector3(0, 0, 0.2f)) : Idle());
        Assert.Contains(world.LastHits, h => h.Target == 2);

        // Chest-high cover (1.8 m), crosshair on the head: the camera sees it over the wall, the barrel line meets the wall.
        var high = Level(WallAcross(3f, -20f, 20f, 1.8f));
        world = Make(c, high, Vector3.Zero, target);
        var input = Crosshair(world.Players[1], c, Head(target, c));
        world.Step(id => id == 1 ? input : Idle());
        Assert.Empty(world.LastHits);
        var shot = Assert.Single(world.LastShots);
        Assert.Equal(ShotHit.World, shot.Hit);
        Assert.Equal(3f, shot.End.Y, 1e-3f);
        Assert.True(shot.End.Z < 1.8f);

        // The restore switch: the camera ray of the same input hits.
        var old = Make(c with { BarrelShots = false }, high, Vector3.Zero, target);
        old.Step(id => id == 1 ? input : Idle());
        Assert.Contains(old.LastHits, h => h.Target == 2);
    }

    // ---------------------------------------------------------------- 3. and 4. corners

    /// <summary>A wall across +Y at 2 m covering x below (right side open) or above (left side open) <paramref name="edge"/>.</summary>
    static CollisionWorld Corner(float edge, bool openRight) => Level(openRight ? WallAcross(2f, -20f, edge, 5f) : WallAcross(2f, edge, 20f, 5f));

    [Fact]
    public void Peeking_a_right_hand_corner_hits_the_corner_until_the_gun_clears_it()
    {
        var c = Tough();
        var level = Corner(0.45f, openRight: true);
        var target = new Vector3(0.6f, 10f, 0f);
        var world = Make(c, level, Vector3.Zero, target);
        world.Step(id => id == 1 ? Crosshair(world.Players[1], c, Chest(target, c)) : Idle());
        Assert.Empty(world.LastHits);   // the camera sees the body past the wall's end; the gun does not
        Assert.Equal((ShotHit.World, 2f), (world.LastShots[0].Hit, MathF.Round(world.LastShots[0].End.Y, 3)));
        var old = Make(c with { BarrelShots = false }, level, Vector3.Zero, target);
        old.Step(id => id == 1 ? Crosshair(old.Players[1], c, Chest(target, c)) : Idle());
        Assert.Contains(old.LastHits, h => h.Target == 2);   // the camera-ray rule's right-shoulder peek

        // Stepped out 0.4 m to the right: the gun clears the corner.
        world = Make(c, level, new Vector3(0.4f, 0f, 0f), target);
        world.Step(id => id == 1 ? Crosshair(world.Players[1], c, Chest(target, c)) : Idle());
        Assert.Contains(world.LastHits, h => h.Target == 2);
    }

    [Fact]
    public void Peeking_a_left_hand_corner_with_a_flipped_camera_is_blocked_while_the_gun_is_hidden()
    {
        var c = Tough();
        var level = Corner(-0.45f, openRight: false);
        var target = new Vector3(-0.6f, 10f, 0f);
        var world = Make(c, level, Vector3.Zero, target);
        world.Step(id => id == 1 ? Crosshair(world.Players[1], c, Chest(target, c), FlippedCamera) : Idle());
        Assert.Empty(world.LastHits);   // the gun stays on the right shoulder
        Assert.Equal(ShotHit.World, world.LastShots[0].Hit);

        world = Make(c, level, new Vector3(-0.9f, 0f, 0f), target);
        world.Step(id => id == 1 ? Crosshair(world.Players[1], c, Chest(target, c), FlippedCamera) : Idle());
        Assert.Contains(world.LastHits, h => h.Target == 2);
    }

    // ---------------------------------------------------------------- 5. muzzle inside a wall

    static readonly ProjectileSpec Dart = new("ebps\\test\\dart", 30f, 5f, "raycast", 0f, [new(0f, 0f)], true, true, false, 0, 0f, 0f, 0, null,
        new SplashSpec(2f, new DamageSpec(10f, 0f, 1f, 1f, 0f, 0f, false), [new(0f, 1f)], true, false, "target_all"));
    static WeaponSpec Launcher(ProjectileSpec spec) => new("test_launcher", WeaponSlot.Ranged, TriggerKind.SemiAuto, 0f, 0.2f, 10, 20, 0.6f, 150f, 150f, 150f, 1f, 1f, 1f, 0f, 0f)
        { Delivery = DeliveryKind.Projectile, Projectile = spec };
    static SimConfig Launching(ProjectileSpec spec) => Tough(new SimConfig { Weapons = [Launcher(spec)], Classes = [new ClassLoadout("test", 0, -1, [])] });

    [Fact]
    public void A_muzzle_inside_a_wall_hits_the_wall_where_the_eye_to_muzzle_line_meets_it_and_nothing_behind()
    {
        var c = Tough();
        var level = Level(WallAcross(0.5f, -20f, 20f, 5f));   // the eye at y 0, the muzzle at y 0.7: inside the wall's far side
        var target = new Vector3(0f, 6f, 0f);
        var world = Make(c, level, Vector3.Zero, target);
        var s = world.Players[1];
        var input = Crosshair(s, c, Chest(target, c));
        var ray = BarrelShots.HitScan(s, input, c, level, null, 250f, null)!.Value;
        Assert.True(ray.Blocked);
        var eye = Combat.EyePosition(s, c);
        var crossing = eye + (ray.Origin - eye) * (0.5f / ray.Origin.Y);
        Assert.True(Vector3.Distance(crossing, ray.BlockPoint) < 1e-3f);

        world.Step(id => id == 1 ? input : Idle());
        Assert.Empty(world.LastHits);
        var shot = Assert.Single(world.LastShots);
        Assert.Equal(ShotHit.World, shot.Hit);
        Assert.True(Vector3.Distance(crossing, shot.End) < 1e-3f, $"end {shot.End} vs crossing {crossing}");

        // A projectile launches 0.02 m short of the crossing along the barrel direction and goes off on the wall.
        var p = Launching(Dart);
        var launcher = Make(p, level, Vector3.Zero);
        var pin = Crosshair(launcher.Players[1], p, new Vector3(0f, 6f, 1.2f));
        launcher.Step(_ => pin);
        var expected = BarrelShots.Ray(launcher.Players[1], pin, p, level, null, 150f, null, 0f, 0f, projectileView: true)!.Value;   // the state after the tick: the projectile's base view
        Assert.True(expected.Blocked);
        var blast = Assert.Single(launcher.LastDetonations);
        Assert.True(Vector3.Distance(blast.Position, expected.BlockPoint) < 0.1f, $"blast {blast.Position} vs {expected.BlockPoint}");
        Assert.True(blast.Position.Y <= 0.5f + 1e-3f);
    }

    // ---------------------------------------------------------------- 6. point blank

    [Fact]
    public void A_point_blank_target_is_still_hit_along_the_aim_ray_from_the_muzzle()
    {
        var c = Tough();
        var target = new Vector3(0f, 1.95f, 0f);   // its front 0.8 m ahead of the muzzle
        var world = Make(c, null, Vector3.Zero, target);
        var s = world.Players[1];
        var input = Crosshair(s, c, Chest(target, c));
        var ray = BarrelShots.HitScan(s, input, c, null, (o, d, max) => Combat.HitTest(o, d, target, c, max, MathF.PI) is { Zone: not HitZone.None } h ? h.Distance : null, 250f, null)!.Value;
        Assert.True(ray.Fallback);
        Assert.True(Vector3.Dot(ray.AimPoint - ray.Origin, Combat.ShotDirection(input, c)) < BarrelShots.NearAimMetres);
        Assert.True(Vector3.Distance(Combat.ShotDirection(input, c), ray.Direction) < 1e-5f);   // parallel to the crosshair ray
        world.Step(id => id == 1 ? input : Idle());
        Assert.Contains(world.LastHits, h => h.Target == 2);
    }

    // ---------------------------------------------------------------- 7. sky

    [Fact]
    public void With_nothing_on_the_aim_ray_the_aim_point_is_at_range()
    {
        var c = new SimConfig();
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), c);
        var input = Crosshair(s, c, new Vector3(0f, 30f, 25f));
        var ray = BarrelShots.Ray(s, input, c, null, null, 120f, null, 0f, 0f)!.Value;
        var aimOrigin = BarrelShots.AimOrigin(s, input, c, null);   // the aim ray's own cut (MaxAimOriginOffset, owner 2026-12-13 "Raise the limit")
        Assert.True(Vector3.Distance(aimOrigin + Combat.ShotDirection(input, c) * 120f, ray.AimPoint) < 1e-3f);
        Assert.False(ray.Fallback);
        Assert.True(LineDistance(ray.Origin, ray.Direction, ray.AimPoint) < 1e-3f);
        // Range 0 or nonsense: the config's.
        Assert.True(Vector3.Distance(aimOrigin + Combat.ShotDirection(input, c) * c.MaxRange, BarrelShots.Ray(s, input, c, null, null, float.NaN, null, 0f, 0f)!.Value.AimPoint) < 1e-2f);
    }

    // ---------------------------------------------------------------- 8. projectiles

    [Fact]
    public void A_projectile_launches_from_the_muzzle_toward_the_aim_point_raised_by_its_extra_aim_angle_and_scatters_as_today()
    {
        var spec = Dart with { ExtraAimAngle = 4f };
        var c = Launching(spec);
        var level = Level(WallAcross(20f, -50f, 50f, 30f));
        var world = Make(c, level, Vector3.Zero);
        var s = world.Players[1];
        var input = Crosshair(s, c, new Vector3(1f, 20f, 1.5f));
        world.Step(_ => input);
        s = world.Players[1];   // the projectile's base view is the body's heading after the tick (no move fire here)
        var muzzle = BarrelShots.Muzzle(s, s.Yaw, s.Pitch, c)!.Value;
        var flat = BarrelShots.Ray(s, input, c, level, null, 150f, null, 0f, 0f, projectileView: true)!.Value;
        var ray = BarrelShots.Ray(s, input, c, level, null, 150f, null, 0f, 0f, projectileView: true, extraAimDegrees: 4f)!.Value;
        Assert.True(LineDistance(flat.Origin, flat.Direction, flat.AimPoint) < 1e-3f);
        float flatPitch = MathF.Asin(flat.Direction.Z), pitch = MathF.Asin(ray.Direction.Z);
        Assert.Equal(flatPitch + 4f * Deg, pitch, 1e-4f);

        var dart = Assert.Single(world.Projectiles);
        Assert.Equal(muzzle, dart.Origin);
        Assert.True(Vector3.Distance(ray.Direction, Vector3.Normalize(dart.Velocity)) < 1e-4f, $"velocity {Vector3.Normalize(dart.Velocity)} vs {ray.Direction}");

        // Scatter turns the barrel direction exactly as Spread.Turn turns any shot direction (then the cone bound).
        var scattered = BarrelShots.Ray(s, input, c, level, null, 150f, null, 0.02f, -0.01f, projectileView: true)!.Value;
        Assert.True(Vector3.Distance(Spread.Turn(flat.Direction, 0.02f, -0.01f), scattered.Direction) < 1e-5f);

        // A throw keeps the hand origin of today (Combat.ShotOrigin).
        var g = GrenadeTests.Config;
        var thrower = new World(g, null, [new SpawnPoint(Vector3.Zero, 0f)]);
        thrower.Spawn(1, 0);
        var release = new PlayerInput(0, 0, 0, 0f, InputButtons.Grenade, 0f);
        for (int k = 0; k < 30 && thrower.Projectiles.Count == 0; k++) thrower.Step(_ => release);
        var frag = Assert.Single(thrower.Projectiles);
        Assert.Equal(Combat.EyePosition(thrower.Players[1], g), frag.Origin);
    }

    // ---------------------------------------------------------------- 9. melta cone

    [Fact]
    public void The_melta_cone_leaves_the_muzzle_and_cover_in_front_of_the_barrel_excludes_a_target()
    {
        var c = Tough(new SimConfig { Weapons = [MeltaTests.Melta], Classes = [new ClassLoadout("test - melta", 0, -1, []), new ClassLoadout("test - target", -1, -1, [])] });
        var target = new Vector3(0.3f, 6f, 0f);
        World Melta(SimConfig config, CollisionWorld? level)
        {
            var world = new World(config, level, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(target, MathF.PI)]);
            world.Spawn(1, 0); world.Spawn(2, 1);
            return world;
        }
        var open = Melta(c, null);
        var input = Crosshair(open.Players[1], c, Head(target, c));
        var muzzle = BarrelShots.Muzzle(open.Players[1], input.Yaw, input.Pitch, c)!.Value;
        open.Step(id => id == 1 ? input : Idle());
        Assert.Contains(open.LastHits, h => h.Target == 2 && h.Cone);
        Assert.True(Vector3.Distance(muzzle, open.LastShots[0].Origin) < 1e-5f);
        var hit = open.LastHits.First(h => h.Target == 2);
        Assert.Equal(Vector3.Distance(muzzle, target + new Vector3(0, 0, HitVolumes.CentreHeight(c))), hit.Distance, 1e-3f);   // the reach counts from the muzzle

        // Cover 1.45 m high at 3 m: the camera's line clears it, the barrel's line to the target does not.
        var cover = Level(WallAcross(3f, -20f, 20f, 1.45f));
        var blocked = Melta(c, cover);
        blocked.Step(id => id == 1 ? input : Idle());
        Assert.DoesNotContain(blocked.LastHits, h => h.Target == 2);
        var old = Melta(c with { BarrelShots = false }, cover);
        old.Step(id => id == 1 ? input : Idle());
        Assert.Contains(old.LastHits, h => h.Target == 2 && h.Cone);
    }

    // ---------------------------------------------------------------- 10. bots

    [Fact]
    public void A_bot_input_without_an_origin_offset_converges_on_the_eye_rays_first_hit()
    {
        var c = Tough();
        var target = new Vector3(-1.5f, 12f, 0f);
        var world = Make(c, null, Vector3.Zero, target);
        var s = world.Players[1];
        var input = FromEye(s, c, Chest(target, c));
        Assert.False(MoveFire.Converged(input));
        world.Step(id => id == 1 ? input : Idle());
        Assert.Contains(world.LastHits, h => h.Target == 2);
        var shot = Assert.Single(world.LastShots);
        Assert.True(Vector3.Distance(BarrelShots.Muzzle(s, input.Yaw, input.Pitch, c)!.Value, shot.Origin) < 1e-5f);
        // The shot's line runs through the point the eye ray first meets the body.
        var eye = Combat.EyePosition(s, c);
        var aim = Combat.ShotDirection(input, c);
        float first = Combat.HitTest(eye, aim, target, c, 250f, MathF.PI).Distance;
        Assert.True(LineDistance(shot.Origin, shot.End - shot.Origin, eye + aim * first) < 0.05f);
    }

    // ---------------------------------------------------------------- 11. lag rewind

    [Fact]
    public void The_aim_point_lies_on_the_body_as_the_shooter_saw_it()
    {
        var c = Tough();
        var world = Make(c, null, Vector3.Zero, new Vector3(0f, 14f, 0f));
        for (int t = 0; t < 14; t++) world.Step(id => id == 2 ? new PlayerInput(world.Tick, 1f, 0f, MathF.PI, InputButtons.None) : Idle());
        uint seenTick = world.Tick - 12;
        var input0 = new PlayerInput(world.Tick, 0, 0, 0f, InputButtons.Fire) with { ViewTick = seenTick };
        var then = world.ShotView(input0)[2];
        var now = world.Players[2];
        Assert.True(Vector2.Distance(new(then.Position.X, then.Position.Y), new(now.Position.X, now.Position.Y)) > 1.5f, "the target must have moved away");
        var input = Crosshair(world.Players[1], c, Chest(then.Position, c), tick: world.Tick) with { ViewTick = seenTick };
        world.Step(id => id == 1 ? input : new PlayerInput(world.Tick, 1f, 0f, MathF.PI, InputButtons.None));
        var hit = Assert.Single(world.LastHits, h => h.Target == 2);
        var shot = Assert.Single(world.LastShots);
        Assert.Equal(ShotHit.Body, shot.Hit);
        Assert.True(Vector2.Distance(new(shot.End.X, shot.End.Y), new(then.Position.X, then.Position.Y)) < c.BodyRadius + 0.05f, $"end {shot.End} vs seen {then.Position}");
    }

    // ---------------------------------------------------------------- 12. stances

    [Fact]
    public void Aimed_and_braced_rows_are_chosen_by_the_state_and_families_by_the_weapon()
    {
        var heavyBolter = new SimConfig().Weapons[0] with { Name = "test_heavy_bolter" };
        var lascannon = new SimConfig().Weapons[0] with { Name = "sm_mp_exotic_las_cannon" };
        var pistol = new SimConfig().Weapons[0] with { Name = "test_pistol", Slot = WeaponSlot.Pistol };
        var c = new SimConfig
        {
            Weapons = [heavyBolter, lascannon, pistol],
            Classes = [new ClassLoadout("sm - devastator", 0, 2, []) { Role = "heavy", Side = Team.SpaceMarines }, new ClassLoadout("sm - lancer", 1, 2, []) { Role = "heavy", Side = Team.SpaceMarines }],
        };
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0, Team = Team.SpaceMarines }, c);
        Assert.Equal((MuzzleTable.Heavy, MuzzleStance.Hip), (MuzzleTable.Row(c, s)!.Family, MuzzleTable.Row(c, s)!.Stance));
        Assert.Equal(MuzzleStance.Aimed, MuzzleTable.Row(c, s with { Aiming = true })!.Stance);
        Assert.Equal(MuzzleStance.Braced, MuzzleTable.Row(c, s with { Aiming = true, Brace = BracePhase.Braced })!.Stance);
        Assert.Equal(MuzzleTable.Pistol, MuzzleTable.Row(c, s with { Slot = WeaponSlot.Pistol })!.Family);
        var lancer = s with { Class = 1 };
        Assert.Equal(MuzzleTable.Lascannon, MuzzleTable.Row(c, lancer)!.Family);
        // A lascannon has no braced row: aim mode's.
        Assert.Equal(MuzzleStance.Aimed, MuzzleTable.Row(c, lancer with { Brace = BracePhase.Braced })!.Stance);
        // The rows move the muzzle.
        Assert.NotEqual(BarrelShots.Muzzle(s, 0f, 0f, c), BarrelShots.Muzzle(s with { Aiming = true }, 0f, 0f, c));
        Assert.NotEqual(BarrelShots.Muzzle(s with { Aiming = true }, 0f, 0f, c), BarrelShots.Muzzle(s with { Brace = BracePhase.Braced }, 0f, 0f, c));
        // The muzzle follows the view's yaw and pitch about the pivot, the pitch only to the row's reach.
        var row = MuzzleTable.Row(c, s)!;
        var level = BarrelShots.Muzzle(s, 0f, 0f, c)!.Value;
        Assert.Equal(new Vector3(row.Offset.X, row.Offset.Y, row.PivotHeight + row.Offset.Z), level);
        var turned = BarrelShots.Muzzle(s, MathF.PI / 2, 0f, c)!.Value;   // yaw 90 degrees: forward is -X, right is +Y
        Assert.Equal(-row.Offset.Y, turned.X, 1e-5f);
        Assert.Equal(row.Offset.X, turned.Y, 1e-5f);
        Assert.Equal(BarrelShots.Muzzle(s, 0f, row.MaxPitchUp * Deg, c)!.Value, BarrelShots.Muzzle(s, 0f, 89f * Deg, c)!.Value);
    }

    // ---------------------------------------------------------------- 13. no row

    [Fact]
    public void A_body_without_a_muzzle_row_keeps_the_camera_ray_rule()
    {
        // A walker body with its own shot-origin cut (the Musou Dreadnought's shape): no row.
        var plain = new SimConfig();
        var walker = BodySpec.Of(plain, "walker") with { MaxShotOrigin = 8f, CapsuleRadius = 1f };
        var c = plain with { Bodies = [walker], Classes = [new ClassLoadout("test - walker", 0, -1, []) { Body = 0 }] };
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), c);
        Assert.Null(MuzzleTable.Row(c, s));
        var input = Crosshair(s, c, new Vector3(0f, 20f, 1f));
        Assert.Null(BarrelShots.Ray(s, input, c, null, null, 250f, null, 0f, 0f));
        Assert.Equal((Combat.ShotOrigin(s, input, c), Combat.ShotDirection(input, c, s)), MoveFire.ShotRay(null, s, input, c));

        // No weapon in hand (the weaponless Librarian): no row.
        var unarmed = new SimConfig { Weapons = [], Classes = [new ClassLoadout("test - unarmed", -1, -1, [])] };
        Assert.Null(MuzzleTable.Row(unarmed, Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), unarmed)));

        // Orks have no rows in the measured table (owner 2026-12-13: "skip orks for this work"): the camera-ray rule.
        var orks = new SimConfig { Classes = [new ClassLoadout("ork - boy", 0, -1, []) { Race = Race.Orks }] };
        Assert.Null(MuzzleTable.Row(orks, Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), orks)));
        Assert.DoesNotContain(MuzzleTable.Defaults, r => r.Race == Race.Orks);
        // The Classic autocannon (T2's measurement): hip and aimed rows for both races, no braced row (it has no brace; a braced stance would fall back to aimed).
        foreach (var race in new[] { Race.SpaceMarines, Race.Chaos })
        {
            Assert.Contains(MuzzleTable.Defaults, r => r.Race == race && r.Family == MuzzleTable.Autocannon && r.Stance == MuzzleStance.Hip);
            Assert.Contains(MuzzleTable.Defaults, r => r.Race == race && r.Family == MuzzleTable.Autocannon && r.Stance == MuzzleStance.Aimed);
            Assert.DoesNotContain(MuzzleTable.Defaults, r => r.Race == race && r.Family == MuzzleTable.Autocannon && r.Stance == MuzzleStance.Braced);
        }
        var autocannon = new SimConfig { Weapons = [new SimConfig().Weapons[0] with { Name = "sm_mp_heavy_autocannon" }] };
        var gunner = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), autocannon);
        Assert.Equal(MuzzleTable.Autocannon, MuzzleTable.Row(autocannon, gunner)?.Family);
        Assert.Equal(MuzzleStance.Aimed, MuzzleTable.Row(autocannon, gunner with { Brace = BracePhase.Braced })?.Stance);
        // A race without rows (an Ork when the table has only marines): no row.
        var marinesOnly = new SimConfig { Muzzles = [.. MuzzleTable.Defaults.Where(r => r.Race == Race.SpaceMarines)], Classes = [new ClassLoadout("ork - boy", 0, -1, []) { Race = Race.Orks }] };
        Assert.Null(MuzzleTable.Row(marinesOnly, Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), marinesOnly)));
    }

    // ---------------------------------------------------------------- 14. profiles

    [Fact]
    public void Musou_Mode_alone_keeps_the_camera_ray_and_every_other_profile_has_barrel_shots()
    {
        var c = new SimConfig();
        Assert.True(BarrelShots.Active(c));
        Assert.True(BarrelShots.Active(c with { Extras = ContentExtras.All }));
        Assert.True(BarrelShots.Active(c with { Extras = ContentProfiles.WarfrontProfile }));
        Assert.True(BarrelShots.Active(c with { Extras = ContentExtras.Orks }));
        Assert.False(BarrelShots.Active(c with { Extras = ContentExtras.Musou }));
        Assert.False(BarrelShots.Active(c with { BarrelShots = false }));
        Assert.False(BarrelShots.Active(c with { Extras = ContentProfiles.WarfrontProfile, BarrelShots = false }));

        var musou = Tough(c with { Extras = ContentExtras.Musou });
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), musou);
        var input = Crosshair(s, musou, new Vector3(0f, 20f, 1f));
        Assert.Null(BarrelShots.Ray(s, input, musou, null, null, 250f, null, 0f, 0f));
        Assert.NotNull(BarrelShots.Ray(s, input, Tough(c with { Extras = ContentProfiles.WarfrontProfile }), null, null, 250f, null, 0f, 0f));
    }

    // ---------------------------------------------------------------- 15. the restore switch

    [Fact]
    public void The_restore_switch_resolves_and_hashes_exactly_as_before()
    {
        var c = Tough(new SimConfig { BarrelShots = false });
        var level = Level(WallAcross(12f, -20f, 20f, 5f));
        var world = Make(c, level, Vector3.Zero);
        var s = world.Players[1];
        var input = Crosshair(s, c, new Vector3(0.5f, 12f, 1.4f));
        world.Step(_ => input);
        var shot = Assert.Single(world.LastShots);
        var origin = Combat.ShotOrigin(world.Players[1], input, c, level);
        Assert.Equal(origin, shot.Origin);
        Assert.Equal(level.Weapons.Raycast(origin, Combat.ShotDirection(input, c, world.Players[1]), 250f)!.Value.Point, shot.End);
        Assert.Null(BarrelShots.Ray(s, input, c, level, null, 250f, null, 0f, 0f));

        // The hashes of 3716d6b5 (main before the rule) with the switch: the faithful, extended, Musou, Orks and autocannon default configs (ConfigHashPins' values) and the Warfront one with --old-vent
        // (VentAnywhereTests' value).
        var off = new SimConfig { BarrelShots = false };
        Assert.Equal(0x204E87BE4E1A3A1EUL, off.Hash());
        Assert.Equal(0xDFB70D4FDD183A98UL, (off with { Extras = ContentExtras.All }).Hash());   // melee-1221 M1: the MeleeOverhaul flag (was 0x085C10728CA952FD);  fog-glow-1218 T6: the 5.85 m smoke cloud (equipment v6), previously 0x013503A7B7AECBA2. Smoke v2, 9 m cloud (equipment v5), previously 0x32668CE5C07EA1A3. stims-1213 T5: the overshield (added-equipment block v4) (was 0x5B9F829A25F61198UL); stims-1213 T4: the stealth field's rules (block v3; T3's value before); stims-1213 T3: the smoke grenade's sight rules in the added equipment's hash block (v2; was 0x9C0AB19C504F4B9AUL); stims-1213 T2: the extended one carries the added equipment's hash block since (0x1EAED81BA03ADF43UL, 3716d6b5's, until then)
        Assert.Equal(0x4F982DFE8D7DFB35UL, (off with { Extras = ContentExtras.Musou }).Hash());
        Assert.Equal(0x759E145A11654BFBUL, (off with { Extras = ContentExtras.Orks }).Hash());
        Assert.Equal(0xECE1DF2ECE1F45C7UL, (off with { Extras = ContentExtras.Autocannon }).Hash());
        Assert.Equal(0xDF7BB7B543823D0BUL, (off with { Extras = ContentProfiles.WarfrontProfile, OldVent = true }).Hash());   // melee-1221 M1: the MeleeOverhaul flag (was 0x65752D29DC9E381C)
        // On: the hash moves everywhere but in Musou Mode alone; the table and the version are in it.
        var on = new SimConfig();
        Assert.NotEqual(off.Hash(), on.Hash());
        Assert.NotEqual((off with { Extras = ContentExtras.All }).Hash(), (on with { Extras = ContentExtras.All }).Hash());
        Assert.NotEqual((off with { Extras = ContentProfiles.WarfrontProfile }).Hash(), (on with { Extras = ContentProfiles.WarfrontProfile }).Hash());
        Assert.Equal((off with { Extras = ContentExtras.Musou }).Hash(), (on with { Extras = ContentExtras.Musou }).Hash());
        var moved = on with { Muzzles = [.. MuzzleTable.Defaults.Select(r => r with { PivotHeight = r.PivotHeight + 0.01f })] };
        Assert.NotEqual(on.Hash(), moved.Hash());
    }

    // ---------------------------------------------------------------- 16. prediction = server

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(0.4f, -0.1f)]
    [InlineData(-0.7f, 0.3f)]
    public void The_clients_shot_ray_is_the_ray_the_server_resolves(float yaw, float pitch)
    {
        var c = Tough();
        var level = Level(WallAcross(25f, -80f, 80f, 40f));
        var world = Make(c, level, Vector3.Zero);
        var s = world.Players[1];
        var point = Combat.EyePosition(s, c) + Combat.AimDirection(yaw, pitch) * 20f;
        var input = Crosshair(s, c, point);
        world.Step(_ => input);
        var shot = Assert.Single(world.LastShots);
        var (origin, direction) = MoveFire.ShotRay(null, world.Players[1], input, c, level);
        Assert.True(Vector3.Distance(origin, shot.Origin) < 1e-5f, $"{origin} vs {shot.Origin}");
        Assert.True(Vector3.Distance(direction, Vector3.Normalize(shot.End - shot.Origin)) < 1e-4f, $"{direction} vs {Vector3.Normalize(shot.End - shot.Origin)}");
    }

    // ---------------------------------------------------------------- the parallax rule (owner 2026-12-13: "Crosshair picks who, barrel picks cover")

    [Fact]
    public void Aiming_just_above_a_head_at_a_far_wall_hits_the_wall_not_the_head()
    {
        var c = Tough();
        var level = Level(WallAcross(25f, -50f, 50f, 30f));
        var target = new Vector3(0f, 15f, 0f);
        var world = Make(c, level, Vector3.Zero, target);
        // The crosshair passes 0.15 m over the helmet's top (2.2 m) at the target and meets the wall; the muzzle's line to that point runs through the body.
        var input = Crosshair(world.Players[1], c, new Vector3(0f, 25f, 2.333f));
        var barrel = BarrelShots.HitScan(world.Players[1], input, c, level, null, 250f, null)!.Value;
        Assert.NotEqual(HitZone.None, Combat.HitTest(barrel.Origin, barrel.Direction, target, c, 100f, MathF.PI).Zone);   // the muzzle's line crosses the body (else the test means nothing)
        world.Step(id => id == 1 ? input : Idle());
        Assert.Empty(world.LastHits);
        var shot = Assert.Single(world.LastShots);
        Assert.Equal(ShotHit.World, shot.Hit);
        Assert.Equal(25f, shot.End.Y, 1e-3f);
    }

    [Fact]
    public void Targets_lined_up_along_the_crosshair_are_pierced_from_the_barrel()
    {
        var c = PierceTests.Armed(PierceTests.Lascannon);
        var row = PierceTests.Row(5).Select(p => p + new Vector3(0.4f, 0f, 0f)).ToArray();   // feet at y 3, 5, 7, 9, 11, 0.4 m right of the shooter
        var world = Make(c, PierceTests.Level(), Vector3.Zero, row);
        var input = Crosshair(world.Players[1], c, new Vector3(0.4f, 11f, 0.6f));
        world.Step(id => id == 1 ? input : Idle());
        Assert.Equal([2, 3, 4, 5, 6], world.LastHits.Select(h => h.Target).Order());
        var shot = Assert.Single(world.LastShots);
        Assert.True(Vector3.Distance(BarrelShots.Muzzle(world.Players[1], input.Yaw, input.Pitch, c)!.Value, shot.Origin) < 1e-5f);   // it leaves the muzzle
    }

    [Fact]
    public void A_wall_between_the_barrel_and_the_crosshairs_target_blocks_the_shot()
    {
        var c = Tough();
        // A pillar 1.6 m high at 3 m, from x -0.1 to 0.42: on the muzzle's line to the target, beside the crosshair's.
        var level = Level(WallAcross(3f, -0.1f, 0.42f, 1.6f));
        var target = new Vector3(0.3f, 10f, 0f);
        var world = Make(c, level, Vector3.Zero, target);
        var input = Crosshair(world.Players[1], c, Chest(target, c));
        world.Step(id => id == 1 ? input : Idle());
        Assert.Empty(world.LastHits);
        var shot = Assert.Single(world.LastShots);
        Assert.Equal(ShotHit.World, shot.Hit);
        Assert.Equal(3f, shot.End.Y, 1e-3f);
        var old = Make(c with { BarrelShots = false }, level, Vector3.Zero, target);
        old.Step(id => id == 1 ? input : Idle());
        Assert.Contains(old.LastHits, h => h.Target == 2);
    }

    // ---------------------------------------------------------------- 17. pierce

    [Fact]
    public void A_pierce_weapons_aim_point_passes_props_as_its_trace_does()
    {
        var c = PierceTests.Armed(PierceTests.Lascannon);
        var level = PierceTests.Level(PropTests.Box("crate", new Vector3(-2f, 5f, 0f), new Vector3(2f, 6.2f, 2.5f)));
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), c);
        var input = Crosshair(s, c, new Vector3(0f, 30f, 1.2f));
        var aimOrigin = Combat.ShotOrigin(s, input, c, level);
        var aim = Combat.ShotDirection(input, c);
        var through = BarrelShots.Ray(s, input, c, level, null, 250f, PierceTests.Lascannon, 0f, 0f)!.Value;
        var trace = level.TraceShot(aimOrigin, aim, 250f, PierceTests.Lascannon);
        Assert.NotEmpty(trace.Pierced);
        var expected = trace.Stop is { } stop ? stop.Point : aimOrigin + aim * 250f;
        Assert.True(Vector3.Distance(expected, through.AimPoint) < 1e-3f, $"{through.AimPoint} vs {expected}");
        Assert.True(through.AimPoint.Y > 6.2f);   // past the crate
        // Without penetration the crate ends the aim ray.
        var stopped = BarrelShots.Ray(s, input, c, level, null, 250f, null, 0f, 0f)!.Value;
        Assert.Equal(5f, stopped.AimPoint.Y, 1e-3f);
    }
    // ---------------------------------------------------------------- 18. close range with the orbiting camera (review B2)

    /// <summary>
    /// A human's input with the crosshair on <paramref name="point"/> from the original exploration camera orbiting with the view's yaw (0.644 m right of the feet, 3.384 m behind, 2.382 m up, turned
    /// by the yaw: the camera the client really has; <see cref="Crosshair"/> keeps it at its yaw-0 place, which shrinks the gap at close range).
    /// </summary>
    internal static PlayerInput OrbitCrosshair(PlayerState s, SimConfig c, Vector3 point, uint tick = 0)
    {
        float yaw = 0f;
        Vector3 cam = default, ray = default;
        for (int k = 0; k < 12; k++)
        {
            var right = new Vector3(MathF.Cos(yaw), MathF.Sin(yaw), 0f);
            var forward = new Vector3(-MathF.Sin(yaw), MathF.Cos(yaw), 0f);
            cam = s.Position + right * RigCamera.X + forward * RigCamera.Y + new Vector3(0f, 0f, RigCamera.Z);
            ray = point - cam;
            yaw = MathF.Atan2(-ray.X, ray.Y);
        }
        float pitch = MathF.Atan2(ray.Z, new Vector2(ray.X, ray.Y).Length());
        var eye = Combat.EyePosition(s, c);
        return new PlayerInput(tick, 0, 0, yaw, InputButtons.Fire, pitch).WithShot(NearestOnRay(cam, ray, eye), ray, eye);
    }

    /// <summary>A plasma bolt: no gravity, no splash, its damage on contact only (a direct hit is a hit that is not a splash).</summary>
    static readonly ProjectileSpec Bolt = new("ebps\\test\\bolt", 40f, 3f, "raycast", 0f, [new(0f, 0f)], true, true, false, 0, 0f, 0f, 0, new DamageSpec(10f, 0f, 1f, 1f, 0f, 0f, false), null);

    public static TheoryData<string, float, bool> CloseRangeCases()
    {
        var data = new TheoryData<string, float, bool>();
        foreach (var weapon in new[] { "test_plasma_pistol", "test_plasma_gun", "test_melta" })
            foreach (float d in new[] { 1.0f, 1.5f, 2.0f, 2.5f, 3.0f })
                foreach (bool rule in new[] { true, false })
                    data.Add(weapon, d, rule);
        return data;
    }

    [Theory]
    [MemberData(nameof(CloseRangeCases))]
    public void At_close_range_a_projectile_or_cone_with_the_crosshair_on_the_chest_hits(string weapon, float distance, bool rule)
    {
        var w = weapon == "test_melta" ? MeltaTests.Melta with { Name = weapon } : Launcher(Bolt) with { Name = weapon };
        var c = Tough(new SimConfig { Weapons = [w], Classes = [new ClassLoadout("test", 0, -1, [])], BarrelShots = rule });
        var target = new Vector3(0f, distance, 0f);
        var world = Make(c, null, Vector3.Zero, target);
        var s = world.Players[1];
        Assert.Equal(weapon switch { "test_plasma_pistol" => MuzzleTable.Pistol, "test_plasma_gun" => MuzzleTable.Plasma, _ => MuzzleTable.Melta }, MuzzleTable.Row(c, s)!.Family);
        var chest = Chest(target, c);
        var input = OrbitCrosshair(s, c, chest);
        var hits = new List<HitEvent>();
        world.Step(id => id == 1 ? input : Idle());
        hits.AddRange(world.LastHits);
        if (weapon != "test_melta")
        {
            // Where the bolt's line passes the crosshair point: the crosshair ray's first hit on the body (the launch as the world makes it, from the state after the tick: the projectile's base view).
            var after = world.Players[1];
            var barrel = BarrelShots.Ray(after, input, c, null, (o, d, max) => Combat.HitTest(o, d, target, c, max, MathF.PI) is { Zone: not HitZone.None } h ? h.Distance : null,
                w.MaxRange, null, 0f, 0f, projectileView: true);
            var (from, along, point) = barrel is { } b ? (b.Origin, b.Direction, b.AimPoint) : (Combat.ShotOrigin(after, input, c), Combat.ShotDirection(input with { Yaw = after.Yaw, Pitch = after.Pitch }, c), chest);
            float miss = LineDistance(from, along, point);
            for (int k = 0; k < 20 && !hits.Any(h => h.Target == 2); k++) { world.Step(_ => Idle()); hits.AddRange(world.LastHits); }
            Assert.True(hits.Any(h => h.Target == 2 && !h.Splash), $"{weapon} at {distance} m (rule {rule}): no direct hit; the bolt's line passes {miss:F2} m from the crosshair point, from {from}");
            Assert.True(miss < 0.1f, $"{weapon} at {distance} m (rule {rule}): the bolt's line passes {miss:F2} m from the crosshair point");
        }
        else Assert.True(hits.Any(h => h.Target == 2 && h.Cone && h.HealthDamage > 0f), $"melta at {distance} m (rule {rule}): no cone hit");
    }

    /// <summary>
    /// Recheck N1 (lead 58): at close range the shot leaves the crosshair ray, but the barrel's cover still counts: the end of a wall between the players that the crosshair ray passes to its right
    /// and the line from the muzzle to the aim point meets blocks a plasma pistol bolt (it goes off on the wall); the restore switch's camera ray hits.
    /// </summary>
    [Fact]
    public void At_close_range_cover_in_front_of_the_barrel_still_takes_the_shot()
    {
        var w = Launcher(Bolt) with { Name = "test_plasma_pistol" };
        var c = Tough(new SimConfig { Weapons = [w], Classes = [new ClassLoadout("test", 0, -1, [])] });
        var target = new Vector3(0.6f, 2.5f, 0f);
        var probe = Make(c, null, Vector3.Zero, target);
        var s = probe.Players[1];
        var head = Chest(target, c);
        var input = OrbitCrosshair(s, c, head);
        AimTargets body = (o, d, max) => Combat.HitTest(o, d, target, c, max, MathF.PI) is { Zone: not HitZone.None } h ? h.Distance : null;
        var open = BarrelShots.Ray(s, input, c, null, body, w.MaxRange, null, 0f, 0f, projectileView: true)!.Value;
        Assert.True(open.Fallback);   // the close-range branch
        // A wall across +Y halfway between the muzzle and the aim point, from far left to an end between the muzzle-to-aim-point line (left) and the crosshair ray (right) there.
        var muzzle = BarrelShots.Muzzle(s, input.Yaw, input.Pitch, c)!.Value;
        float y = (muzzle.Y + open.AimPoint.Y) / 2f;
        float At(Vector3 from, Vector3 to) => from.X + (to.X - from.X) * (y - from.Y) / (to.Y - from.Y);
        var aimOrigin = BarrelShots.AimOrigin(s, input, c, null);
        float barrelX = At(muzzle, open.AimPoint), crosshairX = At(aimOrigin, open.AimPoint);
        Assert.True(muzzle.Y < y && barrelX + 0.05f < crosshairX, $"muzzle {muzzle}, barrel line {barrelX:F2} m, crosshair {crosshairX:F2} m at the wall");
        var crate = Level(WallAcross(y, -3f, (barrelX + crosshairX) / 2f, 4f));
        var ray = BarrelShots.Ray(s, input, c, crate, body, w.MaxRange, null, 0f, 0f, projectileView: true)!.Value;
        Assert.True(ray.Blocked);
        Assert.Equal(y, ray.BlockPoint.Y, 1e-3f);

        List<HitEvent> Fire(SimConfig config)
        {
            var world = Make(config, crate, Vector3.Zero, target);
            var hits = new List<HitEvent>();
            world.Step(id => id == 1 ? OrbitCrosshair(world.Players[1], config, head) : Idle());
            hits.AddRange(world.LastHits);
            for (int k = 0; k < 20; k++) { world.Step(_ => Idle()); hits.AddRange(world.LastHits); }
            return hits;
        }
        Assert.DoesNotContain(Fire(c), h => h.Target == 2);
        var old = Fire(c with { BarrelShots = false });
        Assert.True(old.Any(h => h.Target == 2 && !h.Splash), $"old rule: {old.Count} hits; wall at y {y:F2}, end x {(barrelX + crosshairX) / 2f:F2}, crosshair x {crosshairX:F2}, aim point {open.AimPoint}, aim origin {aimOrigin}");
    }
}

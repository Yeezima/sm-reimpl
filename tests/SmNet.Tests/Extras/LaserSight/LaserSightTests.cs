using System.Numerics;
using SmNet.Extras.LaserSight;
using SmSim;
using SmSim.Extras.LaserSight;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.LaserSight;

/// <summary>
/// The lascannon laser sight (barrel-shots-1213 T4; owner 2026-12-13: green, from the barrel centre, always on while held, a thin beam plus a dot where the shot lands, seen by everyone; Classic
/// Extended and Warfront, off in the faithful game): the gate, the held test, where the laser ends (the shot's own barrel rule), the wire section and its client timeline, and the server sending
/// only holders and only under the gate. Synthetic geometry and weapons only (no game data).
/// </summary>
public class LaserSightTests(ITestOutputHelper output)
{
    static readonly WeaponSpec Lascannon = new SimConfig().Weapons[0] with { Name = "sm_mp_exotic_las_cannon", MaxRange = 120f };
    static readonly WeaponSpec Bolter = new SimConfig().Weapons[0] with { Name = "sm_mp_ranged_bolter" };

    /// <summary>A Space Marine heavy class carrying <paramref name="primary"/> (0: the lascannon, 1: the bolter) and the Classic Extended flags.</summary>
    static SimConfig Config(int primary = 0, ContentExtras extras = ContentExtras.None, bool barrel = true) => BarrelShotTests.Tough(new SimConfig
    {
        Weapons = [Lascannon, Bolter],
        Classes = [new ClassLoadout("sm - devastator", primary, -1, []) { Role = "heavy", Side = Team.SpaceMarines }],
        Extras = extras,
        BarrelShots = barrel,
    });

    static PlayerState Holder(SimConfig c, Vector3 at = default) => Combat.Respawned(new PlayerState(1, at, Vector3.Zero, 0f, true) { Class = 0, Team = Team.SpaceMarines }, c);

    // ---------------------------------------------------------------- the gate

    [Fact]
    public void The_laser_shows_in_Classic_Extended_and_Warfront_only()
    {
        bool On(ContentExtras e) => LaserSightRules.On(new SimConfig { Extras = e });
        Assert.False(On(ContentExtras.None));   // the faithful game
        Assert.True(On(ContentExtras.All));   // Classic Extended
        Assert.True(On(ContentExtras.All & ~ContentExtras.Weather));   // the weather bit either way
        Assert.True(On(ContentProfiles.WarfrontProfile));
        Assert.False(On(ContentExtras.Musou));   // Musou Mode alone
        Assert.False(On(ContentExtras.Weather));   // weather only
        Assert.False(On(ContentExtras.Orks));   // a hand-made list
        Assert.False(On(ContentExtras.All & ~ContentExtras.Executions));
    }

    [Fact]
    public void The_laser_is_on_while_the_lascannon_is_in_hand_ready()
    {
        var c = Config();
        var s = Holder(c);
        Assert.True(LaserSightRules.Holds(c, s));
        Assert.True(LaserSightRules.Holds(c, s with { Aiming = true }));   // "always while held": aim mode or not
        Assert.False(LaserSightRules.Holds(c, s with { SwitchLeft = 0.3f }));   // mid-switch
        Assert.False(LaserSightRules.Holds(c, s with { Health = 0f, Alive = false }));   // dead
        var bolter = Config(primary: 1);
        Assert.False(LaserSightRules.Holds(bolter, Holder(bolter)));   // another gun
        Assert.Null(LaserSightRules.End(Holder(bolter), new PlayerInput(0, 0, 0, 0f, InputButtons.None), bolter, null, null));
    }

    // ---------------------------------------------------------------- where it ends

    [Fact]
    public void The_laser_ends_where_the_barrel_rule_puts_the_shot()
    {
        var c = Config();
        var s = Holder(c);

        // Open ground: the point at the lascannon's reach along the crosshair ray.
        var open = BarrelShotTests.Crosshair(s, c, new Vector3(0.3f, 60f, 1.5f));
        var endOpen = LaserSightRules.End(s, open, c, null, null)!.Value;
        var rayOpen = BarrelShots.WeaponRay(s, open, c, null, null, Lascannon)!.Value;
        Assert.Equal(LaserEndKind.None, endOpen.Kind);
        Assert.Equal(rayOpen.AimPoint, endOpen.Point);
        Assert.Equal(Lascannon.MaxRange, Vector3.Distance(endOpen.Point, BarrelShots.AimOrigin(s, open, c, null)), 1e-2f);

        // A wall ahead: the aim point on the wall.
        var wall = BarrelShotTests.Level(BarrelShotTests.WallAcross(20f, -30f, 30f, 10f));
        var endWall = LaserSightRules.End(s, open, c, wall, null)!.Value;
        Assert.Equal(LaserEndKind.World, endWall.Kind);
        Assert.Equal(20f, endWall.Point.Y, 1e-3f);
        Assert.Equal(BarrelShots.WeaponRay(s, open, c, wall, null, Lascannon)!.Value.AimPoint, endWall.Point);

        // Cover between the muzzle and the aim point (chest-high cover, crosshair over it on a far wall): the cover, as the shot.
        var cover = BarrelShotTests.Level(new StaticMesh(
            [new(-30f, 4f, -1f), new(30f, 4f, -1f), new(30f, 4f, 1.8f), new(-30f, 4f, 1.8f), new(-30f, 30f, -1f), new(30f, 30f, -1f), new(30f, 30f, 10f), new(-30f, 30f, 10f)],
            [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7]));
        var over = BarrelShotTests.Crosshair(s, c, new Vector3(0f, 30f, 2.5f));
        var rayCover = BarrelShots.WeaponRay(s, over, c, cover, null, Lascannon)!.Value;
        var endCover = LaserSightRules.End(s, over, c, cover, null)!.Value;
        Assert.True(rayCover.Blocked, "the barrel line meets the cover");
        Assert.Equal((rayCover.BlockPoint, LaserEndKind.World), (endCover.Point, endCover.Kind));
        Assert.Equal(4f, endCover.Point.Y, 1e-3f);

        // A blocked barrel (the muzzle past a wall right in front): the crossing between the eye and the muzzle.
        var hug = BarrelShotTests.Level(BarrelShotTests.WallAcross(0.9f, -30f, 30f, 10f));
        var rayHug = BarrelShots.WeaponRay(s, open, c, hug, null, Lascannon)!.Value;
        var endHug = LaserSightRules.End(s, open, c, hug, null)!.Value;
        Assert.True(rayHug.Blocked);
        Assert.Equal((rayHug.BlockPoint, LaserEndKind.World), (endHug.Point, endHug.Kind));
        output.WriteLine($"open {endOpen.Point}, wall {endWall.Point}, cover {endCover.Point}, blocked {endHug.Point} (muzzle {rayHug.Origin})");
    }

    [Fact]
    public void A_body_on_the_crosshair_ray_takes_the_dot_and_the_world_sees_every_other_player()
    {
        var c = Config(extras: ContentExtras.All);
        var target = new Vector3(0.3f, 15f, 0f);
        var world = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(target, MathF.PI)]);
        world.Spawn(1);
        world.Spawn(2);
        var s = world.Players[1];
        var input = BarrelShotTests.Crosshair(s, c, target + new Vector3(0f, 0f, (c.BodyBottom + c.BodyTop) / 2f));
        var end = world.LaserSightEnd(1, input)!.Value;
        Assert.Equal(LaserEndKind.Body, end.Kind);
        Assert.True(Vector2.Distance(new(end.Point.X, end.Point.Y), new(target.X, target.Y)) < c.BodyRadius + 0.05f, $"end {end.Point}");
        // The same through the rule with the same targets.
        AimTargets targets = (o, d, max) => Combat.HitTest(o, d, target, c.For(0), max, MathF.PI) is { Zone: not HitZone.None } h && h.Distance <= max ? h.Distance : null;
        Assert.Equal(LaserSightRules.End(s, input, c, null, targets)!.Value.Point, end.Point);
    }

    [Theory]
    [InlineData(LaserEndKind.World)]
    [InlineData(LaserEndKind.None)]
    [InlineData(LaserEndKind.Body)]
    public void An_avatar_between_the_drawn_muzzle_and_the_crosshair_endpoint_cannot_take_the_dot(LaserEndKind kind)
    {
        var c = Config();
        var holder = Holder(c);
        var eye = Combat.EyePosition(holder, c);
        var camera = new Vector3(0.644f, -3.384f, 2.382f);
        var muzzle = new Vector3(0.396f, 1.851f, 1.706f);   // standing lascannon marker at the hip
        var foreground = new Vector3(0.48f, 10f, 0f);
        var farBody = new Vector3(camera.X, 25f, 0f);
        var aim = new Vector3(camera.X, farBody.Y, kind == LaserEndKind.Body ? 2.1f : camera.Z);
        var input = BarrelShotTests.Crosshair(holder, c, aim, camera);
        var world = kind == LaserEndKind.World ? BarrelShotTests.Level(BarrelShotTests.WallAcross(25f, -10f, 10f, 10f)) : null;
        AimTargets targets = (origin, direction, max) =>
        {
            Assert.Equal(HitZone.None, Combat.HitTest(origin, direction, foreground, c, max, MathF.PI).Zone);
            var far = Combat.HitTest(origin, direction, farBody, c, max, MathF.PI);
            return kind == LaserEndKind.Body && far.Zone != HitZone.None ? far.Distance : null;
        };
        var selected = LaserSightRules.End(holder, input, c, world, targets)!.Value;
        Assert.Equal(kind, selected.Kind);
        var fromMuzzle = selected.Point - muzzle;
        Assert.NotEqual(HitZone.None, Combat.HitTest(muzzle, Vector3.Normalize(fromMuzzle), foreground, c, fromMuzzle.Length(), MathF.PI).Zone);

        var (beam, dot) = LaserSightRules.Presentation(eye, muzzle, selected, world?.Weapons);
        Assert.Equal(LaserSightRules.DotLift, Vector3.Distance(beam!.Value, selected.Point), 1e-4f);
        if (kind == LaserEndKind.None) Assert.Null(dot);
        else Assert.Equal(beam, dot);

        // Stationary remote or observer: a round-tripped wire endpoint on the interpolation timeline drives the same drawing decision.
        var timeline = new LaserSightTimeline();
        timeline.Add(50, LaserSightCodec.Read(LaserSightCodec.Write([new(holder.PlayerId, selected.Point - holder.Position, selected.Kind)]))!);
        var remote = new List<LaserSightWireEnd>();
        timeline.At(50, remote);
        var replicated = Assert.Single(remote);
        var remoteEnd = new LaserEnd(holder.Position + replicated.Offset, replicated.Kind);
        var (remoteBeam, remoteDot) = LaserSightRules.Presentation(eye, muzzle, remoteEnd, world?.Weapons);
        Assert.InRange(Vector3.Distance(remoteBeam!.Value, selected.Point), 0f, 0.05f);
        if (kind == LaserEndKind.None) Assert.Null(remoteDot);
        else Assert.InRange(Vector3.Distance(remoteDot!.Value, selected.Point), 0f, 0.05f);
    }

    [Fact]
    public void Intervening_level_cover_clips_the_drawn_ribbon_without_moving_the_dot()
    {
        var world = BarrelShotTests.Level(BarrelShotTests.WallAcross(5f, -10f, 10f, 10f));
        var selected = new LaserEnd(new Vector3(0f, 25f, 2f), LaserEndKind.Body);
        var (beam, dot) = LaserSightRules.Presentation(new Vector3(0f, 0f, 2f), new Vector3(0f, 1f, 2f), selected, world.Weapons);
        Assert.Equal(5f - LaserSightRules.DotLift, beam!.Value.Y, 1e-4f);
        Assert.Equal(25f - LaserSightRules.DotLift, dot!.Value.Y, 1e-4f);
    }

    [Fact]
    public void Under_the_restore_switch_the_laser_follows_the_camera_ray_shot()
    {
        var c = Config(barrel: false);
        var s = Holder(c);
        var over = BarrelShotTests.Crosshair(s, c, new Vector3(0f, 30f, 2.5f));
        var cover = BarrelShotTests.Level(BarrelShotTests.WallAcross(4f, -30f, 30f, 1.8f));
        var end = LaserSightRules.End(s, over, c, cover, null)!.Value;
        Assert.Equal(LaserEndKind.None, end.Kind);   // the camera ray passes over the cover
        var o = Combat.ShotOrigin(s, over, c, cover);
        Assert.Equal(Lascannon.MaxRange, Vector3.Distance(o, end.Point), 1e-2f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void After_a_shot_the_dot_stays_on_the_crosshair_not_on_the_last_shots_scatter(bool barrel)
    {
        // Review B1: the spread fields keep the last shot's random turn until the next firing tick; the laser points at the centre of the scatter.
        var c = Config(barrel: barrel);
        var rest = Holder(c);
        var shot = rest with { SpreadYaw = 0.026f, SpreadPitch = -0.017f, SpreadBloom = 0.5f };   // about 1.5 and 1 degrees, as after a hip shot on the move
        var wall = BarrelShotTests.Level(BarrelShotTests.WallAcross(30f, -30f, 30f, 10f));
        var input = BarrelShotTests.Crosshair(rest, c, new Vector3(0.5f, 30f, 1.6f));
        var atRest = LaserSightRules.End(rest, input, c, wall, null)!.Value;
        var afterShot = LaserSightRules.End(shot, input, c, wall, null)!.Value;
        Assert.Equal(atRest, afterShot);
        // And it is on the crosshair ray (the aim point without scatter).
        var origin = barrel ? BarrelShots.AimOrigin(rest, input, c, wall) : Combat.ShotOrigin(rest, input, c, wall);
        var dir = Combat.ShotDirection(input, c);
        var off = afterShot.Point - origin;
        float miss = (off - dir * Vector3.Dot(off, dir)).Length();
        Assert.True(miss < 1e-3f, $"the dot is {miss:F3} m off the crosshair ray");
    }

    [Fact]
    public void A_blocked_barrel_whose_muzzle_is_past_the_cover_puts_the_dot_on_the_near_face()
    {
        // Review F3: eye at y 0, muzzle past a wall at y 0.9: the end lies between them; the dot goes toward the eye.
        var eye = new Vector3(0f, 0f, 1.6f);
        var muzzle = new Vector3(0.3f, 1.3f, 1.4f);
        var end = new Vector3(0.2f, 0.9f, 1.45f);
        var (beam, nearFace) = LaserSightRules.Presentation(eye, muzzle, new LaserEnd(end, LaserEndKind.World), null);
        Assert.Null(beam);
        var dot = nearFace!.Value;
        Assert.True(dot.Y < end.Y, $"the dot {dot} is on the eye's side of the wall at y 0.9");
        Assert.Equal(LaserSightRules.DotLift, Vector3.Distance(dot, end), 1e-4f);
        Assert.Null(LaserSightRules.BehindMuzzle(eye, muzzle, new Vector3(0.5f, 20f, 1.5f)));   // the usual end beyond the muzzle
    }

    // ---------------------------------------------------------------- along the drawn barrel (fog-glow-1218 T4; owner card 2026-12-19 "Laser = barrel, shot unchanged")

    /// <summary>A drawn muzzle at the hip (game space; the holder at the origin facing +Y) and a barrel axis <paramref name="degrees"/> right of the crosshair (straight ahead).</summary>
    static (Vector3 Muzzle, Vector3 Axis) Barrel(float degrees)
    {
        float a = degrees * MathF.PI / 180f;
        return (new Vector3(0.4f, 1.2f, 1.3f), new Vector3(MathF.Sin(a), MathF.Cos(a), 0f));
    }

    static float OffLine(Vector3 point, Vector3 origin, Vector3 axis)
    {
        var off = point - origin;
        return (off - axis * Vector3.Dot(off, axis)).Length();
    }

    [Fact]
    public void The_laser_follows_the_drawn_barrel_axis_not_the_crosshair_ray()
    {
        // FAIL-T4: the gun points 10 degrees right of the crosshair (sprinting, lowered, swaying): the dot is where the barrel points, not where the shot would land.
        var c = Config();
        var s = Holder(c);
        var eye = Combat.EyePosition(s, c);
        var (muzzle, axis) = Barrel(10f);
        var wall = BarrelShotTests.Level(BarrelShotTests.WallAcross(30f, -30f, 30f, 10f));
        var input = BarrelShotTests.Crosshair(s, c, new Vector3(0f, 30f, eye.Z));
        var crosshair = LaserSightRules.End(s, input, c, wall, null)!.Value;
        var barrel = LaserSightRules.AlongBarrel(s, c, eye, muzzle, axis, wall, null)!.Value;
        Assert.Equal(LaserEndKind.World, barrel.Kind);
        Assert.Equal(30f, barrel.Point.Y, 1e-3f);
        Assert.True(OffLine(barrel.Point, muzzle, axis) < 1e-3f, $"the end {barrel.Point} is off the barrel axis");
        Assert.True(Vector3.Distance(barrel.Point, crosshair.Point) > 4f, $"the end {barrel.Point} follows the crosshair's {crosshair.Point}");
        output.WriteLine($"barrel end {barrel.Point}, crosshair end {crosshair.Point}");
    }

    [Fact]
    public void Along_the_barrel_open_ground_ends_at_reach_and_a_body_on_the_axis_takes_the_dot()
    {
        var c = Config();
        var s = Holder(c);
        var eye = Combat.EyePosition(s, c);
        var (muzzle, axis) = Barrel(10f);
        var open = LaserSightRules.AlongBarrel(s, c, eye, muzzle, axis, null, null)!.Value;
        Assert.Equal(LaserEndKind.None, open.Kind);   // the beam's tip, no dot
        Assert.Equal(Lascannon.MaxRange, Vector3.Distance(open.Point, muzzle), 1e-2f);
        Assert.True(OffLine(open.Point, muzzle, axis) < 1e-3f);

        var target = (muzzle + axis * 15f) with { Z = 0f };
        AimTargets bodies = (o, d, max) => Combat.HitTest(o, d, target, c.For(0), max, MathF.PI) is { Zone: not HitZone.None } h && h.Distance <= max ? h.Distance : null;
        var body = LaserSightRules.AlongBarrel(s, c, eye, muzzle, axis, BarrelShotTests.Level(BarrelShotTests.WallAcross(60f, -60f, 60f, 10f)), bodies)!.Value;
        Assert.Equal(LaserEndKind.Body, body.Kind);
        Assert.InRange(Vector3.Distance(body.Point, muzzle), 14f, 15f);
        Assert.True(OffLine(body.Point, muzzle, axis) < 1e-3f);

        // A body behind the wall is not reached: the wall ends it.
        var behind = (muzzle + axis * 40f) with { Z = 0f };
        AimTargets far = (o, d, max) => Combat.HitTest(o, d, behind, c.For(0), max, MathF.PI) is { Zone: not HitZone.None } h && h.Distance <= max ? h.Distance : null;
        var walled = LaserSightRules.AlongBarrel(s, c, eye, muzzle, axis, BarrelShotTests.Level(BarrelShotTests.WallAcross(30f, -60f, 60f, 10f)), far)!.Value;
        Assert.Equal(LaserEndKind.World, walled.Kind);
        Assert.Equal(30f, walled.Point.Y, 1e-3f);
    }

    [Fact]
    public void Along_the_barrel_a_muzzle_past_the_cover_puts_the_dot_on_the_near_face()
    {
        var c = Config();
        var s = Holder(c);
        var eye = Combat.EyePosition(s, c);
        var (muzzle, axis) = Barrel(0f);
        var hug = BarrelShotTests.Level(BarrelShotTests.WallAcross(0.9f, -30f, 30f, 10f));
        var end = LaserSightRules.AlongBarrel(s, c, eye, muzzle, axis, hug, null)!.Value;
        Assert.Equal(LaserEndKind.World, end.Kind);
        Assert.Equal(0.9f, end.Point.Y, 1e-3f);   // the crossing of the eye-to-muzzle line with the wall
        var (beam, dot) = LaserSightRules.Presentation(eye, muzzle, end, hug.Weapons);
        Assert.Null(beam);
        Assert.True(dot!.Value.Y < 0.9f, $"the dot {dot} is on the eye's side");
    }

    [Fact]
    public void Along_the_barrel_nothing_without_the_lascannon_or_a_usable_axis()
    {
        var c = Config();
        var s = Holder(c);
        var eye = Combat.EyePosition(s, c);
        var (muzzle, axis) = Barrel(0f);
        Assert.Null(LaserSightRules.AlongBarrel(s with { SwitchLeft = 0.3f }, c, eye, muzzle, axis, null, null));
        var bolter = Config(primary: 1);
        Assert.Null(LaserSightRules.AlongBarrel(Holder(bolter), bolter, eye, muzzle, axis, null, null));
        Assert.Null(LaserSightRules.AlongBarrel(s, c, eye, muzzle, new Vector3(float.NaN, 1f, 0f), null, null));
        Assert.Null(LaserSightRules.AlongBarrel(s, c, eye, muzzle, Vector3.Zero, null, null));
        Assert.Null(LaserSightRules.AlongBarrel(s, c, eye, new Vector3(float.PositiveInfinity, 0f, 0f), axis, null, null));
        // A scaled locator's axis is normalised.
        var scaled = LaserSightRules.AlongBarrel(s, c, eye, muzzle, axis * 3f, null, null)!.Value;
        Assert.Equal(Lascannon.MaxRange, Vector3.Distance(scaled.Point, muzzle), 1e-2f);
        // --laser-probe's axis-to-crosshair angle.
        Assert.Equal(10f, LaserSightRules.AxisOffDegrees(Barrel(10f).Axis * 2f, Vector3.UnitY), 1e-3f);
        Assert.True(float.IsNaN(LaserSightRules.AxisOffDegrees(Vector3.Zero, Vector3.UnitY)));
    }

    [Fact]
    public void The_client_draws_every_laser_along_its_drawn_barrel_and_still_gates_remotes_on_the_server()
    {
        string view = File.ReadAllText(Path.Combine(HudRedrawTests.RepoRoot(), "client", "Extras", "LaserSight", "NetworkView.LaserSight.cs"));
        Assert.DoesNotContain("LaserSightRules.End(", view);   // not the crosshair ray
        Assert.DoesNotContain("+ e.Offset", view);   // the server's end no longer places a remote laser
        Assert.Contains("LaserSightRules.AlongBarrel(", view);
        Assert.Contains("Axes.Y", view);   // the muzzle locator's +Y, the bore axis
        Assert.Contains("foreach (var e in _laserNow)", view);   // remotes only while the server sends them (stealth, Classic culling)
    }

    // ---------------------------------------------------------------- the wire

    [Fact]
    public void The_section_round_trips_within_its_quantisation_and_skips_what_does_not_fit()
    {
        var ends = new List<LaserSightWireEnd>
        {
            new(3, new Vector3(1.234f, 57.89f, -0.51f), LaserEndKind.World),
            new(9, new Vector3(-1000f, 1000f, 0f), LaserEndKind.Body),
            new(12, new Vector3(0f, 2000f, 0f), LaserEndKind.World),   // past ±1024 m: left out
            new(14, new Vector3(float.NaN, 0f, 0f), LaserEndKind.World),   // not finite: left out
            new(15, new Vector3(0f, 120f, 0f), LaserEndKind.None),
        };
        var bytes = LaserSightCodec.Write(ends);
        Assert.Equal(1 + 3 * LaserSightCodec.RecordBytes, bytes.Length);
        var back = LaserSightCodec.Read(bytes)!;
        Assert.Equal([3, 9, 15], back.Select(e => e.PlayerId));
        Assert.Equal([LaserEndKind.World, LaserEndKind.Body, LaserEndKind.None], back.Select(e => e.Kind));
        foreach (var (a, b) in new[] { (ends[0], back[0]), (ends[1], back[1]), (ends[4], back[2]) })
            Assert.True(Vector3.Distance(a.Offset, b.Offset) <= MathF.Sqrt(3f) * 0.5f / LaserSightCodec.Scale + 1e-5f, $"{a.Offset} vs {b.Offset}");

        Assert.Null(LaserSightCodec.Read([]));
        Assert.Null(LaserSightCodec.Read(bytes.AsSpan(0, bytes.Length - 1)));   // truncated
        Assert.Null(LaserSightCodec.Read([.. bytes, 0]));   // too long
        var badKind = (byte[])bytes.Clone();
        badKind[LaserSightCodec.RecordBytes] = 7;   // the first record's kind byte
        Assert.Null(LaserSightCodec.Read(badKind));
        Assert.Null(LaserSightCodec.Read([LaserSightCodec.MaxHolders + 1]));
        Assert.Equal([0], LaserSightCodec.Write([]));   // the empty trail section
        Assert.Empty(LaserSightCodec.Read([0])!);
        Assert.Equal(LaserSightCodec.MaxHolders, LaserSightCodec.Read(LaserSightCodec.Write([.. Enumerable.Range(0, 40).Select(i => new LaserSightWireEnd(i, Vector3.One, LaserEndKind.World))]))!.Length);
    }

    [Fact]
    public void The_client_timeline_interpolates_holders_and_drops_the_missing_and_the_stale()
    {
        var t = new LaserSightTimeline();
        var into = new List<LaserSightWireEnd>();
        t.At(100, into);
        Assert.Empty(into);
        t.Add(102, [new(1, new Vector3(0, 10, 0), LaserEndKind.World), new(2, new Vector3(5, 0, 0), LaserEndKind.World)]);
        t.Add(100, [new(1, new Vector3(0, 0, 0), LaserEndKind.World)]);   // out of order: put in place
        t.At(101, into);
        var one = Assert.Single(into);   // holder 2 is not in the section at or before the render tick
        Assert.Equal(new Vector3(0, 5, 0), one.Offset);
        t.At(102.5, into);
        Assert.Equal([1, 2], into.Select(e => e.PlayerId));
        t.Add(103, [new(2, new Vector3(5, 0, 0), LaserEndKind.Body)]);   // holder 1 put the lascannon away
        t.At(103, into);
        Assert.Equal(LaserEndKind.Body, Assert.Single(into).Kind);
        t.Add(104, []);
        t.At(104.2, into);
        Assert.Empty(into);
        t.Add(105, [new(2, Vector3.Zero, LaserEndKind.World)]);
        t.At(105 + LaserSightRules.StaleTicks + 1, into);   // nothing new for too long
        Assert.Empty(into);
    }

    [Fact]
    public void A_newer_recipient_omission_hides_a_holder_even_if_the_render_clock_and_snapshot_lag()
    {
        var timeline = new LaserSightTimeline();
        var output = new List<LaserSightWireEnd>();
        var first = new LaserSightWireEnd(1, Vector3.One, LaserEndKind.World);
        var second = new LaserSightWireEnd(2, Vector3.UnitX, LaserEndKind.Body);
        timeline.ObservePlayers(99, [1, 2]);
        timeline.Add(100, [first, second]);
        timeline.Add(102, [first]);
        timeline.Add(101, [first, second]); // late packet before the disappearance
        timeline.At(100.5, output);
        Assert.Equal(first, Assert.Single(output));
        timeline.Add(104, [first, second]);
        timeline.At(100.5, output);
        Assert.Equal(first, Assert.Single(output)); // no return through the old visible interval
        timeline.At(104, output);
        Assert.Equal([first, second], output);
    }

    [Fact]
    public void A_new_snapshot_disappearance_invalidates_older_endpoints_even_if_the_laser_transition_is_lost()
    {
        var timeline = new LaserSightTimeline();
        var output = new List<LaserSightWireEnd>();
        var aimedAtBody = new LaserSightWireEnd(1, Vector3.One, LaserEndKind.Body);
        var open = new LaserSightWireEnd(1, 25 * Vector3.UnitY, LaserEndKind.None);
        timeline.ObservePlayers(99, [1, 2]);
        timeline.Add(100, [aimedAtBody]);
        timeline.ObservePlayers(102, [1]);
        timeline.Add(101, [aimedAtBody]);
        timeline.At(101, output);
        Assert.Empty(output);
        timeline.Add(104, [open]);
        timeline.At(101, output);
        Assert.Equal(open, Assert.Single(output));
        timeline.ObservePlayers(106, [1, 2]);
        timeline.Add(107, [aimedAtBody]);
        timeline.At(107, output);
        Assert.Equal(aimedAtBody, Assert.Single(output));
    }

    [Fact]
    public void A_session_reset_clears_the_visibility_floor_without_accepting_delayed_packets_during_the_session()
    {
        var timeline = new LaserSightTimeline();
        var output = new List<LaserSightWireEnd>();
        var first = new LaserSightWireEnd(1, Vector3.One, LaserEndKind.World);
        var second = new LaserSightWireEnd(2, Vector3.UnitX, LaserEndKind.Body);
        var current = first with { Offset = 10f * Vector3.UnitY };
        timeline.ObservePlayers(5000, [1, 2]);
        timeline.Add(5000, [first, second]);
        timeline.At(5000, output);
        Assert.Equal([first, second], output);

        timeline.ObservePlayers(5001, [1]);
        timeline.Add(5001, [current]);
        timeline.Add(5000, [first, second]);
        timeline.ObservePlayers(10, [1, 2]);
        timeline.Add(10, [first, second]);
        Assert.Equal(5001u, timeline.SnapshotTick);
        Assert.Equal(5001u, timeline.Newest);
        Assert.False(timeline.PlayerVisible(2));
        timeline.At(5000, output);
        Assert.Equal(current, Assert.Single(output));

        timeline.Clear(); // The client calls Clear when the connection or view ends.
        timeline.At(5001, output);
        Assert.Empty(output);
        var next = second with { Offset = 5f * Vector3.UnitZ };
        timeline.ObservePlayers(10, [2]);
        timeline.Add(10, [next]);
        Assert.Equal(10u, timeline.SnapshotTick);
        Assert.Equal(10u, timeline.Newest);
        Assert.False(timeline.PlayerVisible(1));
        timeline.At(10, output);
        Assert.Equal(next, Assert.Single(output));
    }

    [Fact]
    public void The_timeline_forgets_its_sections_when_the_server_clock_restarts()
    {
        // Review F6: a restarted clock (as TfwClientState.RestartTicks): the new sections are kept, the old ones dropped.
        var t = new LaserSightTimeline();
        var into = new List<LaserSightWireEnd>();
        for (uint k = 5000; k < 5032; k++) t.Add(k, [new(1, new Vector3(0, 9, 0), LaserEndKind.World)]);
        t.Add(10, [new(1, new Vector3(0, 3, 0), LaserEndKind.World)]);
        Assert.Equal(1, t.Restarts);
        Assert.Equal(10u, t.Newest);
        t.Add(11, [new(1, new Vector3(0, 3, 0), LaserEndKind.World)]);
        t.At(10.5, into);
        Assert.Equal(new Vector3(0, 3, 0), Assert.Single(into).Offset);
        t.Add(9, [new(1, Vector3.Zero, LaserEndKind.World)]);   // an ordinary late section: put in place, no restart
        Assert.Equal(1, t.Restarts);
    }

    [Fact]
    public void Every_extras_envelope_tag_constant_is_unique()
    {
        // Review F5: two features on one envelope tag lose sections silently (the client hands a section to the first owner it asks). Every literal byte field of SmNet named *Tag, client-to-server
        // command tags (their own channel) and the reserved 0 aside; a declared alias of another feature's tag is the same tag.
        string[] aliases = ["TfwWire.LibrarianTag=LibrarianWire.Tag", "TfwWire.MekTag=MekWire.Tag", "TfwWire.ArmiesTag=TfwArmyWire.Tag", "Protocol.WeatherStateTag=WeatherWire.StateTag"];
        var tags = typeof(LaserSightCodec).Assembly.GetTypes()
            .SelectMany(type => type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(byte) && f.Name.EndsWith("Tag", StringComparison.Ordinal) && !f.Name.Contains("Command") && !f.Name.StartsWith("Reserved"))
                .Select(f => (Name: $"{type.Name}.{f.Name}", Value: (byte)f.GetRawConstantValue()!)))
            .ToList();
        Assert.Contains(tags, x => x.Name == "LaserSightCodec.Tag" && x.Value == 53);
        foreach (var group in tags.GroupBy(x => x.Value).Where(g => g.Count() > 1))
        {
            var names = group.Select(x => x.Name).Order().ToList();
            bool alias = names.Count == 2 && aliases.Any(a => a.Split('=').Order().SequenceEqual(names));
            Assert.True(alias, $"envelope tag {group.Key} is used by {string.Join(", ", names)}");
        }
        output.WriteLine(string.Join(", ", tags.OrderBy(x => x.Value).Select(x => $"{x.Value} {x.Name}")));
    }

    // ---------------------------------------------------------------- the server

    static PlayerInput Ahead(uint tick) => new(tick, 0, 0, 0f, InputButtons.None);

    [Fact]
    public void The_server_sends_holders_only_and_nothing_outside_the_gate()
    {
        // Classic Extended, two lascannon holders.
        var h = new Harness(LinkConditions.Perfect, 31, 2, Config(extras: ContentExtras.All));
        h.Run(TimeSpan.FromSeconds(1.5), (i, t) => Ahead(t));
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));
        h.Clients.ForEach(c => c.TakeExtras());
        h.Run(TimeSpan.FromSeconds(0.5), (i, t) => Ahead(t));
        Assert.True(h.Server.LaserSightSections > 0);
        var sections = h.Clients[1].TakeExtras().Where(s => s.Tag == LaserSightCodec.Tag).ToList();
        Assert.NotEmpty(sections);
        var last = LaserSightCodec.Read(sections[^1].Payload)!;
        Assert.Equal(h.Clients.Select(c => c.PlayerId).Order(), last.Select(e => e.PlayerId).Order());
        // Each end is the rule's end for the input the server applied (no level: the point at the lascannon's reach, or the other holder's body).
        var world = h.Server.World;
        foreach (var e in last)
        {
            var s = world.Players[e.PlayerId];
            var expected = world.LaserSightEnd(e.PlayerId, Ahead(world.Tick))!.Value;
            Assert.True(Vector3.Distance(s.Position + e.Offset, expected.Point) < 0.05f, $"P{e.PlayerId}: {s.Position + e.Offset} vs {expected.Point}");
            Assert.Equal(expected.Kind, e.Kind);
        }
        output.WriteLine($"{h.Server.LaserSightSections} sections, {h.Server.LaserSightHolders} holders, largest envelope {h.Server.LargestExtrasMessage} bytes");

        // The same holders with another gun: no laser section after the trail.
        var bolter = new Harness(LinkConditions.Perfect, 32, 2, Config(primary: 1, extras: ContentExtras.All));
        bolter.Run(TimeSpan.FromSeconds(2), (i, t) => Ahead(t));
        Assert.Equal(0, bolter.Server.LaserSightSections);
        Assert.DoesNotContain(bolter.Clients[0].TakeExtras(), s => s.Tag == LaserSightCodec.Tag);
    }

    [Fact]
    public void A_client_stall_and_recovery_keep_the_last_client_aim_until_the_new_input_is_due()
    {
        const float initialPitch = 0.05f, resumedPitch = -0.04f;
        FutureOnlyRecovery? transport = null;
        var h = new Harness(LinkConditions.Perfect, 34, 2, Config(extras: ContentExtras.All),
            wrapServer: inner => transport = new FutureOnlyRecovery(inner));
        PlayerInput Aimed(int i, uint t) => i == 0 ? Ahead(t) with { Pitch = initialPitch, ShotOriginX = 0.6f, ShotOriginZ = 0.5f } : Ahead(t);
        h.Run(TimeSpan.FromSeconds(1.5), Aimed);
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));
        int holder = h.Clients[0].PlayerId;
        var applied = new Dictionary<uint, PlayerInput>();
        h.Server.AppliedInputHookForTests = (id, input) => { if (id == holder) applied[input.Tick] = input; };
        IEnumerable<(uint Tick, LaserSightWireEnd End)> Sections()
        {
            foreach (var s in h.Clients[1].TakeExtras())
                if (s.Tag == LaserSightCodec.Tag && LaserSightCodec.Read(s.Payload) is { } ends)
                    foreach (var end in ends) if (end.PlayerId == holder) yield return (s.ServerTick, end);
        }
        h.Run(TimeSpan.FromSeconds(0.3), Aimed);
        var before = Sections().Last().End;
        // Client 0 stalls for 0.9 s: the server and client 1 run on.
        for (int ms = 0; ms < 900; ms++)
        {
            h.Clock.Advance(TimeSpan.FromMilliseconds(1));
            h.Server.Update();
            h.Clients[1].Update(t => Ahead(t));
        }
        var during = Sections().ToList();
        Assert.NotEmpty(during);
        Assert.Equal(0f, applied[during[^1].Tick].Pitch);
        var neutral = h.Server.World.LaserSightEnd(holder, applied[during[^1].Tick])!.Value;
        Assert.True(Vector3.Distance(h.Server.World.Players[holder].Position + before.Offset, neutral.Point) > 0.5f, "the test's aim differs from the neutral view");
        Assert.All(during, section => Assert.Equal(before, section.End));

        PlayerInput Resumed(uint tick) => Aimed(0, tick) with { Pitch = resumedPitch };
        transport!.ResumeWith(() => h.Server.World.Tick, Resumed);
        h.Run(TimeSpan.FromSeconds(0.6), (i, t) => i == 0 ? Resumed(t) : Ahead(t));
        var after = Sections().ToDictionary(section => section.Tick, section => section.End);
        uint received = transport.Received!.Value;
        uint due = transport.Due;
        for (uint tick = received + 1; tick < due; tick++)
        {
            Assert.Equal(0f, applied[tick].Pitch);
            Assert.Equal(before, after[tick]);
        }
        Assert.Equal(resumedPitch, applied[due].Pitch, 3);
        var expected = h.Server.World.LaserSightEnd(holder, applied[due])!.Value;
        Assert.InRange(Vector3.Distance(h.Server.World.Players[holder].Position + after[due].Offset, expected.Point), 0f, 0.05f);
        Assert.True(Vector3.Distance(after[due].Offset, before.Offset) > 0.5f);
    }

    // Replace the first resumed batch from harness client 0 with one future input and hold subsequent batches until that input runs.
    sealed class FutureOnlyRecovery(IServerTransport inner) : IServerTransport
    {
        Func<uint>? _serverTick;
        Func<uint, PlayerInput>? _input;
        public uint? Received { get; private set; }
        public uint Due => Received!.Value + 4;

        public void ResumeWith(Func<uint> serverTick, Func<uint, PlayerInput> input) => (_serverTick, _input) = (serverTick, input);

        public bool TryReceive(out int connection, out byte[] packet)
        {
            while (inner.TryReceive(out connection, out packet))
            {
                if (connection != 0 || _serverTick is null || Protocol.Read(packet) is not InputBatch batch) return true;
                if (Received is null)
                {
                    Received = _serverTick();
                    packet = Protocol.Write(batch with { Inputs = [_input!(Due)] });
                    return true;
                }
                if (_serverTick() >= Due) return true;
            }
            return false;
        }

        public void Send(int connection, byte[] packet) => inner.Send(connection, packet);
        public void Disconnect(int connection) => inner.Disconnect(connection);
        public void Pin(int connection) => inner.Pin(connection);
    }

    [Theory]
    [InlineData(ContentExtras.None)]   // the faithful game
    [InlineData(ContentExtras.LoyalistBarks)]   // a hand-made list
    [InlineData(ContentExtras.Weather)]
    [InlineData(ContentExtras.Musou)]   // Musou Mode alone (review F4)
    public void Outside_the_gate_no_laser_section_is_sent(ContentExtras extras)
    {
        var h = new Harness(LinkConditions.Perfect, 33, 2, Config(extras: extras));
        h.Run(TimeSpan.FromSeconds(2), (i, t) => Ahead(t));
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));
        Assert.Equal(0, h.Server.LaserSightSections);
        Assert.All(h.Clients, c => Assert.DoesNotContain(c.TakeExtras(), s => s.Tag == LaserSightCodec.Tag));
    }

    // ---------------------------------------------------------------- the dot's size (owner card 2026-12-14: "Round, smaller in scope")

    /// <summary>Metres per pixel at 1 m for a vertical field of view on a 1080-pixel-high view.</summary>
    static float Pixel(float fov) => 2f * MathF.Tan(fov * MathF.PI / 360f) / 1080f;

    [Fact]
    public void The_dot_is_smaller_in_the_zoomed_scope_and_never_under_its_least_pixels()
    {
        // Hip at 10 m: the plain 0.04 m dot (above 3 px there), the halo 3x.
        var (hip, hipHalo) = LaserSightRules.DotDiameters(65f, Pixel(65f), 10f);
        Assert.Equal(LaserSightRules.DotSize, hip, 5);
        Assert.Equal(hip * LaserSightRules.HaloScale, hipHalo, 5);
        // Scoped (the lascannon's first step, 5.75 degrees): under half the round-1 dot (0.04 m) to 60 m, never over it, and at most 8 px on screen however near the wall.
        foreach (float d in new[] { 1f, 5f, 20f, 60f, 150f })
        {
            float px = Pixel(5.75f) * MathF.Max(0.3f, d);
            var (dot, halo) = LaserSightRules.DotDiameters(5.75f, Pixel(5.75f), d);
            float before = MathF.Max(LaserSightRules.DotSize, LaserSightRules.DotMinPixels * px);   // the round-1 rule (0.04 m, at least 3 px)
            Assert.True(d > 100f ? dot <= before + 1e-6f : dot < before * 0.5f, $"{d} m: {dot} against {before}");
            Assert.InRange(dot / px, LaserSightRules.DotMinPixels - 1e-3f, LaserSightRules.DotMaxPixelsScoped + 1e-3f);
            Assert.Equal(dot * LaserSightRules.HaloScaleScoped, halo, 5);
            output.WriteLine($"scoped 5.75 at {d} m: dot {dot:F4} m = {dot / px:F1} px");
        }
        // The second step (2 degrees) at range: still at least 3 px.
        var (far, _) = LaserSightRules.DotDiameters(2f, Pixel(2f), 400f);
        Assert.True(far / (Pixel(2f) * 400f) >= LaserSightRules.DotMinPixels - 1e-3f);
        // Review F8: the beam in the scope is at most 2 px wide near the camera (0.006 m at 1.5 m was 10-18 px through the reticle), never under 1.2 px; outside the scope unchanged.
        float near = LaserSightRules.BeamWidthAt(5.75f, Pixel(5.75f), 1.5f) / (Pixel(5.75f) * 1.5f);
        Assert.InRange(near, LaserSightRules.BeamMinPixels - 1e-3f, LaserSightRules.BeamMaxPixelsScoped + 1e-3f);
        Assert.Equal(LaserSightRules.BeamWidth, LaserSightRules.BeamWidthAt(65f, Pixel(65f), 1.5f), 6);
        Assert.Equal(LaserSightRules.BeamMinPixels * Pixel(65f) * 100f, LaserSightRules.BeamWidthAt(65f, Pixel(65f), 100f), 5);
        // Hip at range: never under 3 px either.
        var (hipFar, _) = LaserSightRules.DotDiameters(65f, Pixel(65f), 100f);
        Assert.Equal(LaserSightRules.DotMinPixels * Pixel(65f) * 100f, hipFar, 4);
    }
}

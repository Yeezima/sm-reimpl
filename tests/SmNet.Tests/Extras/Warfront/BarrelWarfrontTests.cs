using System.Numerics;
using SmSim;
using SmSim.Extras.Musou;
using SmSim.Extras.Musou.Campaign;
using SmNet.Tests.Extras.Musou;
using SmNet.Tests.Extras.Musou.Campaign;

namespace SmNet.Tests.Extras.Warfront;

/// <summary>
/// barrel-shots-1213 review B1 (lead 58): under barrel shots in Warfront the players' shots at the mode's own enemies follow the owner's "Crosshair picks who, barrel picks cover": a hit-scan shot is
/// tested against the enemies along the crosshair ray (server side, <c>World.ShotWho</c>), the enemies stop the aim ray (<c>ExtrasAimTargets</c>), and a blocked barrel hits no enemy behind the
/// cover. A synthetic walled arena (<see cref="TfwTestArena"/>) with a thin wall added, still Orks, a human camera orbiting with the yaw. No game data.
/// </summary>
public class BarrelWarfrontTests
{
    static readonly DamageSpec Plain = new(0f, 0f, 1f, 1f, 1f, 1f, false);
    static readonly WeaponSpec Bolter = new("sm_mp_ranged_bolter", WeaponSlot.Ranged, TriggerKind.SemiAuto, 20f, 0.12f, 30, 2000, 1.2f, 250f, 45f, 70f, 0.8f, 1f, 1f, 0f, 0f);
    static readonly ProjectileSpec Ball = new("ebps\\test\\plasma", 40f, 5f, "raycast", 0f, [new(0f, 0f)], true, true, false, 0, 0f, 0f, 0, null,
        new SplashSpec(1.5f, Plain with { Damage = 1f }, [new(0f, 1f), new(1.5f, 1f)], false, false, "target_all"));
    static readonly WeaponSpec BallGun = Bolter with { Name = "sm_mp_exotic_plasma_cannon", Delivery = DeliveryKind.Projectile, Projectile = Ball, ShotCooldown = 1f };
    static readonly MeleeStep Light = new(1f, 0.2f, 0.4f, 0.6f, 0.5f, 0.7f, 1f, 10f, 3.5f);
    static readonly MusouRules Still = MusouRules.Default with { PlayerDamageScale = 0f, Types = [.. MusouRules.Default.Types.Select(t => t with { Speed = 0f })] };
    const int Human = 1;
    /// <summary>A thin wall (5 cm) across +Y at y -59.5 from x -5 to 5, 4 m high: the player at y -60 has its muzzle past it.</summary>
    static readonly TfwSolid Thin = new(new Vector3(-5f, -59.5f, 0f), new Vector3(5f, -59.45f, 4f));

    static World War(int primary, Vector3 at, bool barrel = true, bool thinWall = false)
    {
        var c = new ClassLoadout("sm - tactical", primary, -1, [Light]) { PrimaryChoices = [primary], EquipmentChoices = [], Side = Team.SpaceMarines, Role = "tactical" };
        var config = MusouSimTests.Base with
        {
            Weapons = [Bolter, BallGun], Thrown = [], Classes = [c, c with { Name = "csm - tactical", Side = Team.Chaos }], Extras = ContentExtras.Musou | ContentExtras.Warfront, MusouRules = Still,
            RespawnTime = 60f, BarrelShots = barrel, HealthMax = 1e6f,
        };
        var solids = thinWall ? [.. TfwTestArena.Solids, Thin] : TfwTestArena.Solids;
        var corners = solids.SelectMany(TfwMap.Triangles).ToArray();
        var mesh = new StaticMesh(corners, Enumerable.Range(0, corners.Length).ToArray());
        var map = TfwMap.Compose(new CollisionWorld(mesh, mesh), TfwTestArena.Points, TfwTestArena.Areas, [TfwTestArena.LandingZone, TfwTestArena.Hq, .. TfwTestArena.Sources]);
        var w = new World(config, map.Collision, map.Spawns) { Rules = new MatchRules { CountdownTime = 0.1f, TimeLimit = 0f, ScoreLimit = int.MaxValue / 2 } };
        Assert.True(w.StartTfw(null, map.Field));
        w.Tfw!.Idle = true;
        w.Spawn(Human, 0);
        Tick(w);
        for (int k = 0; k < 60 && w.State != MatchState.Playing; k++) Tick(w);
        Assert.Equal(MatchState.Playing, w.State);
        w.TfwRespawnAt(Human, at, 0f);
        Tick(w);
        w.Musou!.Frozen = true;
        Assert.Equal(barrel, BarrelShots.Active(w.Config));
        return w;
    }

    static void Tick(World w, InputButtons buttons = InputButtons.None) => w.Step(id => new PlayerInput(w.Tick, 0f, 0f, w.Players[id].Yaw, buttons));

    /// <summary>Fires the human's crosshair at <paramref name="point"/> until a shot or projectile leaves (at most 20 ticks); the tick's shot events.</summary>
    static IReadOnlyList<ShotEvent> FireAt(World w, Vector3 point)
    {
        for (int k = 0; k < 20; k++)
        {
            var input = BarrelShotTests.OrbitCrosshair(w.Players[Human], w.Config, point, w.Tick);
            w.Step(id => id == Human ? input : new PlayerInput(w.Tick, 0f, 0f, w.Players[id].Yaw, InputButtons.None));
            if (w.LastShots.Count > 0) return w.LastShots.ToList();
        }
        Assert.Fail("no shot left");
        return [];
    }

    static ushort Ork(World w, Vector3 at)
    {
        ushort id = w.Musou!.Spawn(MusouEnemyType.Boy, at, MathF.PI, 1000f);
        Assert.NotEqual(0, id);
        return id;
    }

    static float Lost(World w, ushort id) => 1000f - (w.Musou!.TryGet(id, out var e) ? e.Health : 0f);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_head_shot_at_an_Ork_with_open_ground_behind_is_a_head_hit_along_the_crosshair(bool barrel)
    {
        var w = War(0, new Vector3(0f, -60f, 0f), barrel);
        var feet = new Vector3(0f, -45f, 0f);   // 15 m ahead, the arena's far wall 60 m behind it
        ushort ork = Ork(w, feet);
        var (_, height) = w.Musou!.ShotBody(MusouEnemyType.Boy);
        var shots = FireAt(w, feet + new Vector3(0f, 0f, height - 0.12f));   // the crosshair on the head
        var shot = Assert.Single(shots);
        Assert.True(Lost(w, ork) > 0f, $"the Ork took nothing (rule {barrel}); shot {shot.Origin} -> {shot.End} {shot.Hit}");
        Assert.Equal(ShotHit.Head, shot.Hit);
        Assert.True(MathF.Abs(shot.End.Y - (-45f)) < 1f, $"the tracer ends on the Ork: {shot.End}");
        if (barrel)
        {
            var s = w.Players[Human];
            var muzzle = BarrelShots.Muzzle(s, s.Yaw, s.Pitch, w.Config)!.Value;
            Assert.True(Vector3.Distance(muzzle, shot.Origin) < 0.2f, $"the event leaves the muzzle: {shot.Origin} vs {muzzle}");
        }
    }

    [Fact]
    public void A_blocked_barrel_hits_no_Ork_standing_against_the_far_side_of_a_thin_wall()
    {
        var w = War(0, new Vector3(0f, -60f, 0f), barrel: true, thinWall: true);
        var s = w.Players[Human];
        Assert.True(BarrelShots.Muzzle(s, 0f, 0f, w.Config)!.Value.Y > -59.45f);   // the muzzle is past the wall
        ushort ork = Ork(w, new Vector3(0f, -58.95f, 0f));   // its body reaches back over the muzzle
        var shots = FireAt(w, new Vector3(0f, -40f, 1.2f));
        var shot = Assert.Single(shots);
        Assert.Equal(ShotHit.World, shot.Hit);
        Assert.Equal(0f, Lost(w, ork));
    }

    [Fact]
    public void A_projectile_aims_at_the_Ork_under_the_crosshair_not_at_the_wall_behind_it()
    {
        var w = War(1, new Vector3(0f, -60f, 0f));
        var feet = new Vector3(1f, -50f, 0f);   // 10 m ahead, a little right; the far wall 170 m behind
        Ork(w, feet);
        var chest = feet + new Vector3(0f, 0f, 1.2f);
        var input = BarrelShotTests.OrbitCrosshair(w.Players[Human], w.Config, chest, w.Tick);
        int before = w.Projectiles.Count;
        for (int k = 0; k < 20 && w.Projectiles.Count == before; k++)
        {
            input = BarrelShotTests.OrbitCrosshair(w.Players[Human], w.Config, chest, w.Tick);
            w.Step(id => id == Human ? input : new PlayerInput(w.Tick, 0f, 0f, w.Players[id].Yaw, InputButtons.None));
        }
        var ball = Assert.Single(w.Projectiles);
        // Where the crosshair ray meets the Ork: the ball's line must pass there (the aim point is the Ork, not the far wall).
        var s = w.Players[Human];
        var aimOrigin = BarrelShots.AimOrigin(s, input, w.Config, w.Collision);
        var aim = Combat.ShotDirection(input with { Yaw = s.Yaw, Pitch = s.Pitch }, w.Config);
        Assert.NotEqual((ushort)0, w.Musou!.Raycast(aimOrigin, aim, 100f, out float at, out _));
        var point = aimOrigin + aim * at;
        var d = Vector3.Normalize(ball.Velocity);
        var off = point - ball.Origin;
        float miss = (off - d * Vector3.Dot(off, d)).Length();
        Assert.True(miss < 0.05f, $"the ball's line passes {miss:F2} m from the crosshair's point on the Ork");
    }
}

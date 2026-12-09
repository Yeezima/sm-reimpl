using System.Numerics;
using SmContent;
using SmFormats.Havok;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// bot-slim-1210: a lean bot's collision world shares the level's triangles between its meshes (<see cref="StaticMesh.ForSharing"/>) instead of copying them per side, props and walls.
/// The shared world must give exactly the copying world's answer to every query the simulation, prediction, navigation and aiming make: the same fixed query set is run against both
/// worlds of a synthetic map (a level whose character mesh holds its triangles twice, as a Mapmaker map's does, with props, both sides' spawn-room blockers, a blocker of no side, walls
/// and a kill volume) and every answer is compared bit for bit, then a scripted match is stepped in both and every player state compared each tick. Synthetic geometry only.
/// </summary>
public class SharedCollisionMeshTests
{
    /// <summary>A hilly grid with a raised block, a ramp and an overhang (deterministic), as vertices and indices.</summary>
    static (Vector3[] V, int[] I) Level(int cells = 40, float size = 2f)
    {
        var v = new List<Vector3>();
        var idx = new List<int>();
        float Height(int x, int y) => MathF.Sin(x * 0.37f) * 0.6f + MathF.Cos(y * 0.29f) * 0.5f + (x > 10 && x < 16 && y > 10 && y < 16 ? 2.5f : 0f) + (x >= 20 && x < 30 ? (x - 20) * 0.35f : 0f);
        for (int y = 0; y <= cells; y++)
            for (int x = 0; x <= cells; x++)
                v.Add(new Vector3((x - cells / 2) * size, (y - cells / 2) * size, Height(x, y)));
        for (int y = 0; y < cells; y++)
            for (int x = 0; x < cells; x++)
            {
                int a = y * (cells + 1) + x, b = a + 1, c = a + cells + 1, d = c + 1;
                idx.AddRange([a, b, d, a, d, c]);
            }
        // walls round the edge and an overhang slab
        void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3) { int k = v.Count; v.AddRange([p0, p1, p2, p3]); idx.AddRange([k, k + 1, k + 2, k, k + 2, k + 3]); }
        float e = cells / 2 * size;
        Quad(new(-e, -e, -2), new(e, -e, -2), new(e, -e, 8), new(-e, -e, 8));
        Quad(new(e, -e, -2), new(e, e, -2), new(e, e, 8), new(e, -e, 8));
        Quad(new(-12, 4, 3.2f), new(-4, 4, 3.2f), new(-4, 12, 3.4f), new(-12, 12, 3.4f));
        Quad(new(5, -20, 0), new(5, -10, 0), new(5, -10, 4), new(5, -20, 4));
        // a degenerate triangle (left out, but numbered)
        int z = v.Count; v.AddRange([new(1, 1, 1), new(1, 1, 1), new(2, 2, 2)]); idx.AddRange([z, z + 1, z + 2]);
        return ([.. v], [.. idx]);
    }

    static CollisionProp[] Props() =>
        [PropTests.Box("crate a", new(-2, 3, 0), new(2, 4.2f, 2.5f)), PropTests.Box("crate b", new(6, -6, 0), new(7.5f, -4, 1.5f), 2), PropTests.Box("crate c", new(-20, -20, -1), new(-18, -17, 3))];

    static SpawnBlocker[] Blockers() =>
    [
        new(Team.SpaceMarines, new Vector3(-14, 18, 1.5f), new Vector3(6, 1, 3), 0.3f),
        new(Team.Chaos, new Vector3(14, -18, 1.5f), new Vector3(6, 1, 3), 0f),
        new(Team.Chaos, new Vector3(0, -8, 1.5f), new Vector3(1, 6, 3), 1.1f),
        new(Team.None, new Vector3(30, 30, 1), new Vector3(2, 2, 2), 0f),
    ];

    static WorldBlocker[] Walls() =>
    [
        WorldBlocker.Box("wall box", Matrix4x4.CreateScale(4f, 1f, 3f) * Matrix4x4.CreateRotationZ(0.4f) * Matrix4x4.CreateTranslation(8, 8, 1.5f)),
        WorldBlocker.Cylinder("wall pillar", Matrix4x4.CreateScale(1.5f, 1.5f, 5f) * Matrix4x4.CreateTranslation(-6, -10, 2f)),
    ];

    /// <summary>The world as players and the server build it (copies) or as a lean bot does (shared), from the same data. The character mesh holds the level twice (layers "2" and "8").</summary>
    static CollisionWorld World(bool shared)
    {
        var (v, i) = Level();
        int[] twice = [.. i, .. i.Select(k => k + v.Length)];
        Vector3[] v2 = [.. v, .. v];
        int[] materials = Enumerable.Range(0, i.Length / 3).Select(t => t % 5).ToArray();
        var character = shared ? StaticMesh.ForSharing(v2, twice) : new StaticMesh(v2, twice);
        var weapons = shared ? StaticMesh.ForSharing(v, i, materials) : new StaticMesh(v, i, materials);
        return new CollisionWorld(character, weapons, [new KillVolume(new Vector3(0, 0, -6), new Vector3(60, 60, 1), 0f)], Blockers(), Props(), Walls());
    }

    static IEnumerable<(string Name, Func<CollisionWorld, StaticMesh> Mesh)> Meshes() =>
    [
        ("character", w => w.Character), ("weapons", w => w.Weapons),
        ("marines", w => w.CharacterFor(Team.SpaceMarines)), ("chaos", w => w.CharacterFor(Team.Chaos)), ("none", w => w.CharacterFor(Team.None)),
    ];

    [Fact]
    public void The_shared_world_shares_the_level_and_keeps_its_sums()
    {
        var copied = World(shared: false);
        var shared = World(shared: true);
        Assert.Equal(copied.ContentHash, shared.ContentHash);
        Assert.Equal(copied.Blockers, shared.Blockers);
        Assert.False(copied.Character.Shared);
        // One set of triangle arrays for the character family (level, props, each side's blockers, walls) and one for the shots (level, props).
        Assert.True(shared.Character.SharesTrianglesWith(shared.CharacterFor(Team.SpaceMarines)));
        Assert.True(shared.Character.SharesTrianglesWith(shared.CharacterFor(Team.Chaos)));
        Assert.True(shared.Character.SharesTrianglesWith(shared.CharacterFor(Team.None)));
        Assert.False(copied.Character.SharesTrianglesWith(copied.CharacterFor(Team.Chaos)));
        foreach (var (name, mesh) in Meshes())
        {
            StaticMesh a = mesh(copied), b = mesh(shared);
            Assert.True(b.Shared, name);
            Assert.Equal((a.TriangleCount, a.SourceTriangles, a.ContentHash, a.Min, a.Max, a.HasMaterials), (b.TriangleCount, b.SourceTriangles, b.ContentHash, b.Min, b.Max, b.HasMaterials));
            for (int t = -1; t <= a.SourceTriangles; t++)
                Assert.True(a.MaterialOf(t) == b.MaterialOf(t) && a.IsNoStand(t) == b.IsNoStand(t), $"{name} triangle {t}");
        }
    }

    [Fact]
    public void Every_query_gives_the_copying_worlds_answer()
    {
        var copied = World(shared: false);
        var shared = World(shared: true);
        var rng = new Random(1210);
        float R(float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);
        Vector3 Point() => new(R(-42, 42), R(-42, 42), R(-3, 9));
        Vector3 Dir() { var d = new Vector3(R(-1, 1), R(-1, 1), R(-1, 1)); return d.LengthSquared() < 1e-4f ? Vector3.UnitX : Vector3.Normalize(d); }
        var c = new SimConfig();
        int compared = 0;
        foreach (var (name, mesh) in Meshes())
        {
            StaticMesh a = mesh(copied), b = mesh(shared);
            for (int k = 0; k < 3000; k++)
            {
                var o = Point(); var d = k % 3 == 0 ? -Vector3.UnitZ : Dir(); float range = R(0.5f, 90f);
                Assert.Equal(a.Raycast(o, d, range), b.Raycast(o, d, range));
                float radius = R(0.05f, 1.2f);
                Assert.Equal(a.SweepSphere(o, d, radius, range), b.SweepSphere(o, d, radius, range));
                compared += 2;
            }
            var sa = new List<int>(); var sb = new List<int>();
            for (int k = 0; k < 600; k++)
            {
                var p = Point(); var half = new Vector3(R(0.3f, 4f), R(0.3f, 4f), R(0.5f, 3f));
                sa.Clear(); sb.Clear();
                a.Overlap(p - half, p + half, sa); b.Overlap(p - half, p + half, sb);
                Assert.Equal(sa.Count, sb.Count);
                var top = p + new Vector3(0, 0, R(0.5f, 2f)); float r = R(0.3f, 0.9f);
                for (int s = 0; s < sa.Count; s++)
                {
                    bool ha = a.Contact(sa[s], p, top, r, out var na, out var da, out var pa, out var fa);
                    bool hb = b.Contact(sb[s], p, top, r, out var nb, out var db, out var pb, out var fb);
                    Assert.Equal((ha, na, da, pa, fa), (hb, nb, db, pb, fb));
                    Assert.Equal((a.NoStandSlot(sa[s]), a.WallCentreSlot(sa[s]), a.TriangleCentre(sa[s])), (b.NoStandSlot(sb[s]), b.WallCentreSlot(sb[s]), b.TriangleCentre(sb[s])));
                }
                float maxDrop = R(0.1f, 6f);
                bool la = a.SweepDown(p, r, maxDrop, sa, out var dropA, out var pointA, out var faceA, out int hitA);
                bool lb = b.SweepDown(p, r, maxDrop, sb, out var dropB, out var pointB, out var faceB, out int hitB);
                Assert.Equal((la, dropA, pointA, faceA, hitA < 0 ? -1 : sa.IndexOf(hitA)), (lb, dropB, pointB, faceB, hitB < 0 ? -1 : sb.IndexOf(hitB)));
                compared += sa.Count + 1;
            }
            // The character motor on every side's mesh: walks, jumps and falls from scattered starts.
            for (int k = 0; k < 400; k++)
            {
                var start = new PlayerState(1, Point(), new Vector3(R(-4, 4), R(-4, 4), R(-6, 3)), R(-3.1f, 3.1f), k % 2 == 0) { Alive = true, Health = 100f };
                float yaw = R(-3.1f, 3.1f); var move = new Vector2(R(-7, 7), R(-7, 7)); float vz = k % 5 == 0 ? 6f : start.Velocity.Z;
                PlayerState pa = start, pb = start;
                for (int step = 0; step < 6; step++)
                {
                    pa = CharacterMotor.Step(pa, yaw, move, vz, pa.Grounded, c, a);
                    pb = CharacterMotor.Step(pb, yaw, move, vz, pb.Grounded, c, b);
                    Assert.Equal(pa, pb);
                }
                compared++;
            }
        }
        // Shots through props (the level's weapon mesh without the props, each prop's span), kill volumes and blocker push-outs.
        var pierce = new PierceSpec(10f, 1f, null, true);
        for (int k = 0; k < 3000; k++)
        {
            var o = Point(); var d = Dir(); float range = R(1f, 120f);
            var ta = copied.TraceShot(o, d, range, k % 2 == 0 ? pierce : null);
            var tb = shared.TraceShot(o, d, range, k % 2 == 0 ? pierce : null);
            Assert.Equal((ta.First, ta.Stop), (tb.First, tb.Stop));
            Assert.Equal(ta.Pierced, tb.Pierced);
            var from = Point(); var to = Point();
            Assert.Equal(copied.KillsPlayer(from, to, 1.9f), shared.KillsPlayer(from, to, 1.9f));
            var s = new PlayerState(1, from, Vector3.Zero, 0f, true) { Team = (Team)(k % 3), Alive = true };
            Assert.Equal(copied.OutOfBlockers(s, c), shared.OutOfBlockers(s, c));
        }
        Assert.True(compared > 30000);
    }

    [Fact]
    public void A_scripted_match_steps_the_same_in_both_worlds()
    {
        var c = new SimConfig();
        var spawns = new List<SpawnPoint> { new(new Vector3(-10, 14, 2), 0f), new(new Vector3(10, -14, 2), MathF.PI), new(new Vector3(-16, -4, 2), 1f), new(new Vector3(16, 4, 2), -2f) };
        var wa = new World(c, World(shared: false), spawns);
        var wb = new World(c, World(shared: true), spawns);
        for (int id = 1; id <= 4; id++)
        {
            var team = id % 2 == 1 ? Team.SpaceMarines : Team.Chaos;
            wa.Spawn(id, team: team); wb.Spawn(id, team: team);
        }
        PlayerInput Input(World w, int id)
        {
            uint t = w.Tick;
            float yaw = MathF.Sin(t * 0.013f + id) * 3f;
            var buttons = (t / 23 + (uint)id) % 4 == 0 ? InputButtons.Jump : (t / 31 + (uint)id) % 3 == 0 ? InputButtons.Fire : InputButtons.None;
            return new PlayerInput(t, MathF.Cos(t * 0.02f + id), MathF.Sin(t * 0.017f * id), yaw, buttons);
        }
        var starts = wa.Players.ToDictionary(p => p.Key, p => p.Value.Position);
        int shots = 0, jumps = 0;
        for (int tick = 0; tick < 900; tick++)
        {
            wa.Step(id => Input(wa, id));
            wb.Step(id => Input(wb, id));
            foreach (var (id, s) in wa.Players) { Assert.Equal(s, wb.Players[id]); if (!s.Grounded) jumps++; }
            Assert.Equal(wa.LastShots.Count, wb.LastShots.Count);
            Assert.Equal(wa.LastHits.Count, wb.LastHits.Count);
            shots += wa.LastShots.Count;
        }
        // Not a still match: they walked, left the ground and fired.
        Assert.True(wa.Players.All(p => Vector3.Distance(p.Value.Position, starts[p.Key]) > 1f) && jumps > 0 && shots > 0, $"shots {shots}, airborne ticks {jumps}");
    }

    [Fact]
    public void A_full_store_moves_to_a_bigger_one_and_answers_alike()
    {
        // 6000 added triangles overflow a small mesh's room (an eighth of it plus 4096): the shared path moves the used part to a bigger store.
        var (v, i) = Level(8, 4f);
        var extraV = new List<Vector3>(); var extraI = new List<int>();
        for (int k = 0; k < 6000; k++)
        {
            var at = new Vector3((k % 80) - 40, (k / 80) - 40, 1 + (k % 7) * 0.3f);
            int n = extraV.Count; extraV.AddRange([at, at + new Vector3(0.8f, 0, 0), at + new Vector3(0, 0.8f, 0.2f)]); extraI.AddRange([n, n + 1, n + 2]);
        }
        var copy = new StaticMesh(v, i).With([.. extraV], [.. extraI], addedNoStand: true);
        var baseShared = StaticMesh.ForSharing(v, i);
        var share = baseShared.With([.. extraV], [.. extraI], addedNoStand: true);
        Assert.False(share.SharesTrianglesWith(baseShared));   // moved
        var again = share.With([new(0, 0, 5), new(1, 0, 5), new(0, 1, 5)], [0, 1, 2]);
        Assert.True(again.SharesTrianglesWith(share));   // the bigger store has room again
        var copyAgain = copy.With([new(0, 0, 5), new(1, 0, 5), new(0, 1, 5)], [0, 1, 2]);
        var rng = new Random(7);
        foreach (var (a, b) in new[] { (copy, share), (copyAgain, again), (new StaticMesh(v, i), baseShared) })
        {
            Assert.Equal((a.TriangleCount, a.ContentHash, a.Min, a.Max), (b.TriangleCount, b.ContentHash, b.Min, b.Max));
            for (int k = 0; k < 2000; k++)
            {
                var o = new Vector3((float)rng.NextDouble() * 90 - 45, (float)rng.NextDouble() * 90 - 45, (float)rng.NextDouble() * 8 - 1);
                var d = Vector3.Normalize(new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.7f));
                Assert.Equal(a.Raycast(o, d, 60f), b.Raycast(o, d, 60f));
                Assert.Equal(a.SweepSphere(o, d, 0.4f, 60f), b.SweepSphere(o, d, 0.4f, 60f));
            }
        }
    }

    [Fact]
    public void A_maps_shared_collision_world_has_the_same_hash_and_answers()
    {
        // The MapContent path a lean bot takes (ToCollisionWorld(shareMeshes: true)), on a map whose two layers are the same triangles (a Mapmaker map's).
        var (v, i) = Level(20, 3f);
        var content = new MapContent("cm_synthetic", "custom", [new HavokCollisionLayer(MapContent.CharacterLayer, v, i), new HavokCollisionLayer(MapContent.WeaponLayer, v, i)],
            [new MapSpawn("cm_spawn_a", new Vector3(0, 0, 1), 0f)], 42UL);
        var a = content.ToCollisionWorld();
        int between = 0;
        var b = content.ToCollisionWorld(shareMeshes: true, betweenMeshes: () => between++);
        Assert.Equal(1, between);   // the lean bot's compaction point between the two meshes
        Assert.True(b.Character.Shared && b.Weapons.Shared);
        Assert.False(a.Character.Shared);
        Assert.Equal(a.ContentHash, b.ContentHash);
        var rng = new Random(3);
        for (int k = 0; k < 2000; k++)
        {
            var o = new Vector3((float)rng.NextDouble() * 60 - 30, (float)rng.NextDouble() * 60 - 30, (float)rng.NextDouble() * 6);
            var d = Vector3.Normalize(new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.6f));
            Assert.Equal(a.Character.Raycast(o, d, 50f), b.Character.Raycast(o, d, 50f));
            Assert.Equal(a.Weapons.Raycast(o, d, 50f), b.Weapons.Raycast(o, d, 50f));
            Assert.Equal(a.CharacterFor(Team.Chaos).SweepSphere(o, d, 0.5f, 50f), b.CharacterFor(Team.Chaos).SweepSphere(o, d, 0.5f, 50f));
        }
    }
}

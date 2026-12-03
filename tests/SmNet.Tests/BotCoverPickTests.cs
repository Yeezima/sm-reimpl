using System.Numerics;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// Bot tactics M1 (test aids, ours): the cover cells (<see cref="BotCoverMap"/>) and the overwatch and bound picks (<see cref="BotCoverPick"/>) on a synthetic yard: the enemy at
/// the origin, two 6 m blocks north of it (at 20 m and 35 m), open floor around them.
/// </summary>
public class BotCoverPickTests
{
    static readonly SimConfig Config = new();
    static readonly Lazy<(NavGraph Graph, CollisionWorld World, BotCoverMap Map)> Yard = new(() =>
    {
        var level = new NavigationTests.Level().Floor(-40, -10, 40, 60).Wall(-3, 20, 3, 20).Wall(-3, 35, 3, 35);
        var mesh = level.Mesh();
        var world = new CollisionWorld(mesh, mesh, null, []);
        var graph = NavGraph.Build(world.CharacterFor(Team.SpaceMarines), null, NavSettings.From(Config));
        return (graph, world, BotCoverMap.Build(graph, world));
    });

    static readonly Vector3 Threat = Vector3.Zero;
    static Vector3 Eye(Vector3 feet) => feet + new Vector3(0, 0, Config.EyeHeight);
    static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Y - b.Y).Length();

    static BotCoverPick.Request Ask(Vector3 me, BotCoverPick.Purpose purpose = BotCoverPick.Purpose.Overwatch, IReadOnlyList<Vector3>? enemies = null, IReadOnlyList<Vector3>? mates = null,
        Func<Vector3, bool>? excluded = null, float bandMin = 15f, float bandMax = 40f) =>
        new(me, Threat, [Eye(Threat)], enemies ?? [Threat], mates ?? [], purpose, bandMin, bandMax, Config.EyeHeight, excluded);

    [Fact]
    public void The_cover_map_holds_cells_beside_walls_only_one_per_square()
    {
        var (_, world, map) = Yard.Value;
        Assert.NotEmpty(map.Cells);
        Assert.All(map.Cells, c => Assert.True(BotCoverMap.NextToWall(world, c)));
        Assert.All(map.Cells, c => Assert.True(MathF.Abs(c.Y - 20f) < 2f || MathF.Abs(c.Y - 35f) < 2f, $"{c}"));   // only beside the two blocks
        var squares = map.Cells.GroupBy(c => ((int)MathF.Floor(c.X / BotCoverMap.CellSize), (int)MathF.Floor(c.Y / BotCoverMap.CellSize))).ToList();
        Assert.All(squares, g => Assert.Single(g));
        var near = map.Near(new Vector3(0, 21, 0), 5f, 2f).ToList();
        Assert.NotEmpty(near);
        Assert.All(near, c => Assert.True(Flat(c, new Vector3(0, 21, 0)) <= 5f));
        Assert.True(near.Count < map.Cells.Count);
    }

    /// <summary>M1 fix pass: every cover cell and every fire cell leaves a body room to stand (bots got stuck walking to cells hugging a wall); a spot against a wall fails.</summary>
    [Fact]
    public void Cover_and_fire_cells_keep_room_from_walls()
    {
        var (graph, world, map) = Yard.Value;
        Assert.All(map.Cells, c => Assert.True(BotCoverMap.Clear(world, c), $"{c}"));
        Assert.False(BotCoverMap.Clear(world, new Vector3(0, 19.6f, 0)));   // 0.3 m from the block's face (y 19.9)
        Assert.True(BotCoverMap.Clear(world, new Vector3(0, 10f, 0)));
        foreach (var c in map.Cells.Where(c => c.Y > 20.5f && c.Y < 23f))
            if (BotCoverPick.FireCell(graph, world, c, Eye(Threat)) is { } fire && fire != c) Assert.True(BotCoverMap.Clear(world, fire), $"{fire}");
    }

    [Fact]
    public void An_overwatch_cell_is_hidden_with_a_fire_cell_within_3_m_that_sees_the_enemy()
    {
        var (graph, world, map) = Yard.Value;
        var pick = BotCoverPick.Find(map, graph, world, Ask(new Vector3(15, 25, 0)));
        Assert.NotNull(pick);
        Assert.True(BotCover.Hidden(world, [Eye(Threat)], pick!.Hide), $"hide {pick.Hide}");
        Assert.True(BotApproach.Seen(world, Eye(Threat), pick.Fire), $"fire {pick.Fire}");
        Assert.True(Flat(pick.Hide, pick.Fire) <= BotCoverPick.FireReach + 0.3f);
        Assert.True(pick.Hide.Y > 20f && pick.Hide.Y < 23f, $"behind the near block: {pick.Hide}");
    }

    [Fact]
    public void The_spread_the_enemy_clearance_and_the_no_loiter_zone_filter_cells()
    {
        var (graph, world, map) = Yard.Value;
        var me = new Vector3(15, 25, 0);
        var first = BotCoverPick.Find(map, graph, world, Ask(me))!;
        // A stationary teammate on that cell: nothing within 6 m of him.
        var spread = BotCoverPick.Find(map, graph, world, Ask(me, mates: [first.Hide]));
        Assert.True(spread is null || Flat(spread.Hide, first.Hide) >= BotCoverPick.SpreadHard, $"{spread?.Hide}");
        // An enemy beside the near block: nothing within 8 m of it.
        var enemy = new Vector3(0, 24, 0);
        var clear = BotCoverPick.Find(map, graph, world, Ask(me, enemies: [Threat, enemy]));
        Assert.True(clear is null || Flat(clear.Hide, enemy) >= BotCoverPick.EnemyClearance, $"{clear?.Hide}");
        // The zone (here everything north of y 15) is never chosen.
        var zoned = BotCoverPick.Find(map, graph, world, Ask(me, excluded: p => p.Y > 15f));
        Assert.True(zoned is null || zoned.Hide.Y <= 15f, $"{zoned?.Hide}");
    }

    [Fact]
    public void A_bound_goes_6_to_18_m_toward_the_enemy()
    {
        var (graph, world, map) = Yard.Value;
        var me = new Vector3(0, 50, 0);
        var pick = BotCoverPick.Find(map, graph, world, Ask(me, BotCoverPick.Purpose.Bound, bandMin: 10f, bandMax: 25f));
        Assert.NotNull(pick);
        float d = Flat(pick!.Hide, me);
        Assert.InRange(d, BotBound.BoundMin, BotBound.BoundMax);
        Assert.True(Flat(pick.Hide, Threat) <= Flat(me, Threat) - BotCoverPick.MinProgress);
        Assert.True(pick.Hide.Y > 35f && pick.Hide.Y < 38f, $"behind the far block: {pick.Hide}");
        // From beside the far block the near block is 14 m on: the next bound.
        var next = BotCoverPick.Find(map, graph, world, Ask(pick.Hide, BotCoverPick.Purpose.Bound, bandMin: 10f, bandMax: 25f));
        Assert.NotNull(next);
        Assert.True(next!.Hide.Y > 20f && next.Hide.Y < 23f, $"{next.Hide}");
    }

    [Fact]
    public void The_score_weighs_exposure_progress_rise_crowding_and_the_band()
    {
        var me = new Vector3(0, 40, 0); var threat = Vector3.Zero;
        var cell = new Vector3(0, 30, 0);
        float baseScore = BotCoverPick.Score(me, cell, threat, 10f, 0f, [], BotCoverPick.Purpose.Overwatch, 15f, 40f);
        Assert.Equal(10f - BotCoverPick.ProgressWeight * 10f, baseScore, 3);
        Assert.Equal(baseScore + BotCoverPick.ExposureWeight * 4f, BotCoverPick.Score(me, cell, threat, 10f, 4f, [], BotCoverPick.Purpose.Overwatch, 15f, 40f), 3);
        Assert.Equal(baseScore - BotCoverPick.RiseWeight * BotCoverPick.RiseCap, BotCoverPick.Score(me, cell with { Z = 6f }, threat, 10f, 0f, [], BotCoverPick.Purpose.Overwatch, 15f, 40f), 3);   // the rise is capped
        Assert.Equal(baseScore + 6f, BotCoverPick.Score(me, cell, threat, 10f, 0f, [new Vector3(4, 30, 0)], BotCoverPick.Purpose.Overwatch, 15f, 40f), 3);   // 10 - 4
        Assert.Equal(baseScore + BotCoverPick.BandWeight * 5f, BotCoverPick.Score(me, cell, threat, 10f, 0f, [], BotCoverPick.Purpose.Overwatch, 35f, 60f), 3);   // 5 m short of the band
        Assert.Equal(baseScore + BotCoverPick.BandWeight * 10f, BotCoverPick.Score(me, cell, threat, 10f, 0f, [], BotCoverPick.Purpose.Overwatch, 5f, 20f), 3);   // 10 m beyond it
        Assert.Equal(baseScore, BotCoverPick.Score(me, cell, threat, 10f, 0f, [], BotCoverPick.Purpose.Bound, 5f, 20f), 3);                                     // a bound: only the near edge counts
    }

    [Fact]
    public void The_cover_map_cache_reads_back_the_same_cells_and_rejects_another_key()
    {
        var (graph, world, built) = Yard.Value;
        string dir = Path.Combine(Path.GetTempPath(), "sm-reimpl-cover-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = BotCoverMap.LoadOrBuild(dir, "mp_cover_test", graph, world, out string note1);
            Assert.StartsWith("built; cached", note1);
            var second = BotCoverMap.LoadOrBuild(dir, "mp_cover_test", graph, world, out string note2);
            Assert.Equal("read from the cache", note2);
            Assert.Equal(built.Cells, first.Cells);
            Assert.Equal(built.Cells, second.Cells);
            Assert.Equal(built.Near(new Vector3(0, 20, 0), 10f, 3f).ToList(), second.Near(new Vector3(0, 20, 0), 10f, 3f).ToList());
            ulong key = BotCoverMap.KeyFor(graph, world);
            string file = BotCoverMap.FileFor(dir, "mp_cover_test", key);
            using (var s = File.OpenRead(file)) Assert.Null(BotCoverMap.Read(s, key + 1));   // another key
            var bytes = File.ReadAllBytes(file);
            using (var s = new MemoryStream(bytes, 0, bytes.Length - 5)) Assert.Null(BotCoverMap.Read(s, key));   // a cut file
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Fire_directions_are_tried_toward_the_threat_first_then_either_side_and_all_eight_once()
    {
        Assert.Equal(2, BotCoverPick.FireTowards(Vector3.Zero, new Vector3(0, 10, 0)));     // north: 90 degrees
        Assert.Equal(4, BotCoverPick.FireTowards(Vector3.Zero, new Vector3(-10, 0.5f, 0)));  // west
        Assert.Equal(7, BotCoverPick.FireTowards(Vector3.Zero, new Vector3(10, -9, 0)));     // south-east
        Assert.Equal([2, 3, 1, 4, 0, 5, 7, 6], Enumerable.Range(0, 8).Select(i => BotCoverPick.FireOrder(2, i)).ToArray());
        for (int t = 0; t < 8; t++) Assert.Equal(8, Enumerable.Range(0, 8).Select(i => BotCoverPick.FireOrder(t, i)).Distinct().Count());
        Assert.Equal(8, BotCoverPick.Tested);   // M1 pass 4 (lead 46 ruling 2026-12-03)
        Assert.Equal(4, BotCoverPick.Passed);
    }
}

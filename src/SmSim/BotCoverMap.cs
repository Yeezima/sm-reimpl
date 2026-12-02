using System.Numerics;

namespace SmSim;

/// <summary>
/// The static cover cells of one side's navigation graph for the Classic PvP fireteams (bot tactics plan M1, "Cover-point selection"; test script, **ours**): graph cells next
/// to a wall or prop by the map plan's own cover test (1 to 4 of 8 directions blocked within <see cref="WallReach"/> m at knee-to-chest height,
/// <see cref="NextToWall"/>) with <see cref="WallClear"/> m of room around them (<see cref="Clear"/>; M1 fix pass), at most one per <see cref="CellSize"/> m square and floor band, kept in a <see cref="Bucket"/> m grid for the per-decision search
/// (<see cref="BotCoverPick"/>). Built once per side on the thread pool; positions only, so a graph with jump links added later uses the same set.
/// </summary>
public sealed class BotCoverMap
{
    /// <summary>One cover cell per this many metres square (and <see cref="FloorBand"/> m of height), and the query grid's bucket (m; plan 3 / 10 m).</summary>
    public const float CellSize = 3f, Bucket = 10f, FloorBand = 2.5f;
    /// <summary>The cover test's reach (m) and probe height above the feet (m): the map plan's (<c>BotMapPlan.Cover</c>).</summary>
    public const float WallReach = 1.5f, ProbeHeight = 1.0f;
    /// <summary>M1 fix pass (ours): the least room (m) between a cell and a wall or prop, and the knee height (m above the feet) of the character-collision clearance test.</summary>
    public const float WallClear = 0.5f, KneeHeight = 0.4f;
    /// <summary>Graph cells tried per square before the square is given up (ours: bounds the build's rays).</summary>
    public const int TriesPerSquare = 3;

    readonly List<Vector3> _cells = [];
    readonly Dictionary<(int, int), List<int>> _buckets = [];

    /// <summary>Every cover cell.</summary>
    public IReadOnlyList<Vector3> Cells => _cells;
    /// <summary>The build's wall clock time (ms), for the log.</summary>
    public double BuildMilliseconds { get; private set; }

    static (int, int) BucketOf(Vector3 p) => ((int)MathF.Floor(p.X / Bucket), (int)MathF.Floor(p.Y / Bucket));

    /// <summary>
    /// Whether a body standing at <paramref name="p"/> is next to a wall or prop and not boxed in: 1 to 4 of 8 horizontal rays from <see cref="ProbeHeight"/> m above the feet hit
    /// the shot collision within <see cref="WallReach"/> m (the map plan's cover test: 2 points there).
    /// </summary>
    public static bool NextToWall(CollisionWorld world, Vector3 p)
    {
        int blocked = 0;
        for (int k = 0; k < 8; k++)
        {
            float a = k * MathF.PI / 4f;
            if (world.Weapons.Raycast(p + new Vector3(0, 0, ProbeHeight), new Vector3(MathF.Cos(a), MathF.Sin(a), 0), WallReach) is { } hit)
            {
                if (hit.Distance < WallClear) return false;   // M1 fix pass: hugging the wall (bots got stuck walking to such cells)
                if (++blocked > 4) return false;
            }
        }
        return blocked >= 1 && Clear(world, p);
    }

    /// <summary>
    /// M1 fix pass: whether a body standing at <paramref name="p"/> has <see cref="WallClear"/> m of room in all 8 directions at <see cref="KneeHeight"/> m above the feet
    /// against the character collision, so a bot walking to the cell can stand on it (cover and fire cells).
    /// </summary>
    public static bool Clear(CollisionWorld world, Vector3 p)
    {
        for (int k = 0; k < 8; k++)
        {
            float a = k * MathF.PI / 4f;
            if (world.Character.Raycast(p + new Vector3(0, 0, KneeHeight), new Vector3(MathF.Cos(a), MathF.Sin(a), 0), WallClear) is not null) return false;
        }
        return true;
    }

    /// <summary>Adds a cell (the build and tests).</summary>
    public void Add(Vector3 cell)
    {
        _buckets.TryGetValue(BucketOf(cell), out var list);
        if (list is null) _buckets[BucketOf(cell)] = list = [];
        list.Add(_cells.Count);
        _cells.Add(cell);
    }

    /// <summary>The cover cells of <paramref name="graph"/> against <paramref name="world"/> (<paramref name="cancel"/> polled).</summary>
    public static BotCoverMap Build(NavGraph graph, CollisionWorld world, CancellationToken cancel = default)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        var map = new BotCoverMap();
        var tries = new Dictionary<(int, int, int), int>();
        for (int n = 0; n < graph.NodeCount; n++)
        {
            if ((n & 4095) == 0) cancel.ThrowIfCancellationRequested();
            var p = graph.Position(n);
            var key = ((int)MathF.Floor(p.X / CellSize), (int)MathF.Floor(p.Y / CellSize), (int)MathF.Floor(p.Z / FloorBand));
            tries.TryGetValue(key, out int tried);
            if (tried < 0 || tried >= TriesPerSquare) continue;   // -1: the square has its cell
            if (NextToWall(world, p)) { map.Add(p); tries[key] = -1; }
            else tries[key] = tried + 1;
        }
        map.BuildMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return map;
    }

    /// <summary>The cells within <paramref name="radius"/> m (flat) and <paramref name="maxDz"/> m of height of <paramref name="p"/>.</summary>
    public IEnumerable<Vector3> Near(Vector3 p, float radius, float maxDz)
    {
        var (bx, by) = BucketOf(p);
        int r = (int)MathF.Ceiling(radius / Bucket);
        float r2 = radius * radius;
        for (int y = by - r; y <= by + r; y++)
            for (int x = bx - r; x <= bx + r; x++)
            {
                if (!_buckets.TryGetValue((x, y), out var list)) continue;
                foreach (int i in list)
                {
                    var c = _cells[i];
                    float dx = c.X - p.X, dy = c.Y - p.Y;
                    if (dx * dx + dy * dy <= r2 && MathF.Abs(c.Z - p.Z) <= maxDz) yield return c;
                }
            }
    }
}

using System.Collections.Concurrent;
using System.Numerics;

namespace SmSim.Extras.Weather;

/// <summary>
/// Weather to the real ground (weather-ground-1213; client presentation only, **ours**; pure, no engine types): the weather's <b>canopy</b> is, for each horizontal column of the map, the height of the top-most collision surface a ray
/// dropped straight down from above the map hits first (game space, Z up, metres). Rain, ash and embers exist in a column only above its canopy and land on it; the ground layers (splashes, mist, Low Fog, the squall's dust) lie on it.
/// So on a ledge the column beside it reaches the street below (the weather falls all the way down), and under a roof the column is the roof (none falls under it) while the open column beside it still rains (seen from cover).
/// Grates and catwalks are solid in the collision and count as roofs (the owner, 2026-12-13).
/// <para>The map is cut into <see cref="TileM"/> m tiles of <see cref="CellM"/> m cells. A tile casts one ray at each cell corner (65 x 65 rays) and a cell takes the highest of its four corners, so at a roof's edge the cell
/// counts as roofed (the rain stops at the eave, never under it). A ray that hits nothing gives <see cref="Floor"/> (the weather falls to the bottom of the map). Tiles are built on a worker thread, nearest first, when
/// <see cref="Request"/> asks for the neighbourhood round a point; <see cref="Version"/> counts finished tiles so a reader knows when to look again. The ray is injected (production: the sim's weapon collision, whose
/// <see cref="StaticMesh.Raycast"/> reads only readonly arrays and a stack buffer, so it is safe from several threads at once).</para>
/// </summary>
public sealed class WeatherCanopy : IDisposable
{
    /// <summary>A tile's side (m), a cell's side (m) and the cells per tile side.</summary>
    public const float TileM = 32f, CellM = 0.5f;
    public const int Cells = 64;
    /// <summary>The tiles built round a requested point on each side (2: a 5 x 5 neighbourhood, 160 m, wider than the far rain's 80 m box).</summary>
    public const int Reach = 2;

    /// <summary>Distance to the first hit along a ray from an origin in a direction within a reach (m), or null.</summary>
    readonly Func<Vector3, Vector3, float, float?> _ray;
    readonly float _top, _floor;
    readonly ConcurrentDictionary<(int X, int Y), float[]> _tiles = new();
    readonly object _gate = new();
    readonly List<(int X, int Y)> _queue = new();
    readonly HashSet<(int X, int Y)> _queued = new();
    readonly HashSet<(int X, int Y)> _failed = new();   // review N2: a tile whose build threw is not asked for again
    bool _working;
    volatile bool _disposed;
    int _version;
    long _buildTicks;
    int _built;

    /// <summary>The canopy of a collision mesh (the sim's weapon mesh: what shots and rain stop at).</summary>
    public WeatherCanopy(StaticMesh mesh) : this((o, d, r) => mesh.Raycast(o, d, r)?.Distance, mesh.Min.Z, mesh.Max.Z) { }

    /// <param name="ray">The ray test (thread-safe).</param>
    /// <param name="minZ">The lowest point of the collision (m).</param>
    /// <param name="maxZ">The highest point of the collision (m).</param>
    public WeatherCanopy(Func<Vector3, Vector3, float, float?> ray, float minZ, float maxZ)
    {
        _ray = ray ?? throw new ArgumentNullException(nameof(ray));
        if (!float.IsFinite(minZ) || !float.IsFinite(maxZ) || maxZ < minZ) { minZ = 0f; maxZ = 0f; }
        _top = maxZ + 1f;
        _floor = minZ - 1f;
    }

    /// <summary>The canopy of a column no ray hit (m): under the whole map.</summary>
    public float Floor => _floor;
    /// <summary>Counts the tiles finished so far (a reader re-reads when it moves).</summary>
    public int Version => Volatile.Read(ref _version);
    /// <summary>Tiles built, and the mean build time of one (ms; the cost log).</summary>
    public int Built => Volatile.Read(ref _built);
    public double MeanTileMs => Built > 0 ? TimeSpan.FromTicks(Interlocked.Read(ref _buildTicks)).TotalMilliseconds / Built : 0;
    /// <summary>Tiles waiting or being built.</summary>
    public bool Busy { get { lock (_gate) return _working || _queue.Count > 0; } }

    /// <summary>The tile holding game point (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public static (int X, int Y) TileOf(float x, float y) => ((int)MathF.Floor(x / TileM), (int)MathF.Floor(y / TileM));

    /// <summary>
    /// The heights of one tile (row-major, <see cref="Cells"/> x <see cref="Cells"/>, index y x 64 + x; game Z, m), built now on the calling thread: a ray down at every cell corner from 1 m over the top of the collision,
    /// each cell the highest of its four corners. Pure on the ray.
    /// </summary>
    public static float[] BuildTile(Func<Vector3, Vector3, float, float?> ray, float minZ, float maxZ, int tx, int ty, Func<bool>? cancelled = null)
    {
        float top = maxZ + 1f, floor = minZ - 1f, reach = top - floor + 1f;
        var down = new Vector3(0f, 0f, -1f);
        const int n = Cells + 1;
        var corner = new float[n * n];
        float x0 = tx * TileM, y0 = ty * TileM;
        for (int j = 0; j < n; j++)
        {
            if (cancelled?.Invoke() == true) return [];
            for (int i = 0; i < n; i++)
            {
                var o = new Vector3(x0 + i * CellM, y0 + j * CellM, top);
                float? d = ray(o, down, reach);
                corner[j * n + i] = d is { } hit && float.IsFinite(hit) ? top - hit : floor;
            }
        }
        var cells = new float[Cells * Cells];
        for (int j = 0; j < Cells; j++)
            for (int i = 0; i < Cells; i++)
                cells[j * Cells + i] = MathF.Max(MathF.Max(corner[j * n + i], corner[j * n + i + 1]), MathF.Max(corner[(j + 1) * n + i], corner[(j + 1) * n + i + 1]));
        return cells;
    }

    /// <summary>The canopy height at game point (<paramref name="x"/>, <paramref name="y"/>) when its tile is built.</summary>
    public bool TryHeight(float x, float y, out float height)
    {
        height = _floor;
        if (!float.IsFinite(x) || !float.IsFinite(y)) return false;
        var t = TileOf(x, y);
        if (!_tiles.TryGetValue(t, out var cells) || cells.Length == 0) return false;
        height = cells[CellIndex(x, y, t)];
        return true;
    }

    /// <summary>The index in its tile's heights of the cell holding game point (<paramref name="x"/>, <paramref name="y"/>) of tile <paramref name="t"/>.</summary>
    public static int CellIndex(float x, float y, (int X, int Y) t)
    {
        int i = Math.Clamp((int)MathF.Floor((x - t.X * TileM) / CellM), 0, Cells - 1);
        int j = Math.Clamp((int)MathF.Floor((y - t.Y * TileM) / CellM), 0, Cells - 1);
        return j * Cells + i;
    }

    /// <summary>A built tile's heights (null while it is not built). Never written after it is published.</summary>
    public float[]? Tile(int tx, int ty) => _tiles.TryGetValue((tx, ty), out var c) && c.Length > 0 ? c : null;

    /// <summary>Asks for the <see cref="Reach"/> neighbourhood of tiles round game point (<paramref name="x"/>, <paramref name="y"/>), nearest first; the ones not built or queued yet go to the worker.</summary>
    public void Request(float x, float y)
    {
        if (_disposed || !float.IsFinite(x) || !float.IsFinite(y)) return;
        var c = TileOf(x, y);
        bool start = false;
        lock (_gate)
        {
            for (int ring = 0; ring <= Reach; ring++)
                for (int dy = -ring; dy <= ring; dy++)
                    for (int dx = -ring; dx <= ring; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring) continue;
                        var t = (c.X + dx, c.Y + dy);
                        if (_tiles.ContainsKey(t) || _failed.Contains(t) || !_queued.Add(t)) continue;
                        _queue.Add(t);
                    }
            if (_queue.Count > 0)
            {
                // nearest the asking point first (the camera moved: its own tile jumps the queue)
                _queue.Sort((a, b) => Math.Max(Math.Abs(a.X - c.X), Math.Abs(a.Y - c.Y)).CompareTo(Math.Max(Math.Abs(b.X - c.X), Math.Abs(b.Y - c.Y))));
                if (!_working) { _working = true; start = true; }
            }
        }
        if (start) Task.Run(Work);
    }

    void Work()
    {
        while (!_disposed)
        {
            (int X, int Y) t;
            lock (_gate)
            {
                if (_queue.Count == 0) { _working = false; return; }
                t = _queue[0];
                _queue.RemoveAt(0);
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            float[] cells;
            try { cells = BuildTile(_ray, _floor + 1f, _top - 1f, t.X, t.Y, () => _disposed); }
            catch (Exception) { cells = []; }   // a failed tile stays unbuilt and is not asked for again (review N2): its fields draw unculled there, its ground layers are hidden
            if (_disposed) break;
            if (cells.Length > 0)
            {
                _tiles[t] = cells;
                Interlocked.Add(ref _buildTicks, System.Diagnostics.Stopwatch.GetElapsedTime(t0).Ticks);
                Interlocked.Increment(ref _built);
                Interlocked.Increment(ref _version);
            }
            lock (_gate) { _queued.Remove(t); if (cells.Length == 0) _failed.Add(t); }
        }
        lock (_gate) _working = false;
    }

    /// <summary>Test seam: waits (up to <paramref name="timeout"/>) until no tile is waiting or being built.</summary>
    public bool WaitIdle(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (Busy) { if (DateTime.UtcNow > until) return false; Thread.Sleep(5); }
        return true;
    }

    /// <summary>Stops the worker after its current row; nothing more is built (a map change, a disconnect).</summary>
    public void Dispose()
    {
        _disposed = true;
        lock (_gate) { _queue.Clear(); _queued.Clear(); }
    }
}

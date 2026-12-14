using System;
using System.Collections.Generic;
using System.Numerics;

namespace SmContent.Extras.Visuals;

/// <summary>
/// visuals-overhaul-1213 A1 (ported from the A0 spike): the map's playable footprint for the far haze (client/Extras/Visuals/FarHaze.cs), engine-free.
/// Derived at map load from the install's collision (nothing is stored). Game space (Z up, metres).
/// <list type="number">
/// <item>Every collision triangle of the character layers is clipped against each grid column (<see cref="Cell"/> m) it covers. A triangle whose
/// normal is within 45 deg of vertical (|n.z| &gt;= 0.7) adds a floor height to the column; any other adds a wall interval (z min..max).</item>
/// <item>A flood fill over (column, floor) from the spawn points and control points: a move to one of the 4 neighbours goes up at most
/// <see cref="MaxUp"/>, down at most <see cref="MaxDrop"/>, and is refused when a wall interval of either column crosses the body
/// (0.5 to 1.8 m over the higher floor). Floors inside a kill volume are not entered.</item>
/// <item>The reached columns are the footprint. A two-pass chamfer distance gives each column its distance (m) to the footprint (0 inside)
/// and the highest reached floor of the nearest footprint column (the far haze's vertical reference).</item>
/// </list>
/// Every threshold is ours (provisional approximation; spec/behavior.md "Visuals: far haze").
/// </summary>
public sealed class PlayableFootprint
{
    public float Cell { get; }
    public float MaxUp { get; init; } = 2.1f;
    public float MaxDrop { get; init; } = 12f;
    /// <summary>
    /// a1c (review S3): a move between two columns is refused only by a wall that crosses the line between the two column centres (or comes within
    /// <see cref="Clearance"/> m of it at more than 30 deg) at body height, so a doorway about 2.8 m wide or wider is always passable on a 2 m grid.
    /// False: the first rule (a wall interval anywhere in either column refuses the move; a 3 m doorway was shut at most grid offsets).
    /// </summary>
    public bool EdgeWalls { get; init; } = true;
    /// <summary>The body's half width for <see cref="EdgeWalls"/> (m).</summary>
    public float Clearance { get; init; } = 0.4f;
    public Vector2 Origin { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>Distance (m) from each column to the nearest footprint column; 0 inside.</summary>
    public float[] Distance { get; private set; } = [];
    /// <summary>The highest reached floor of the nearest footprint column.</summary>
    public float[] RefHeight { get; private set; } = [];
    /// <summary>Whether the column was reached.</summary>
    public bool[] Reached { get; private set; } = [];
    /// <summary>
    /// The map's outer shell (owner 2026-12-13, "Boundary walls + sky"; brief visuals-overhaul-1213 v2). Unreached columns connected to the grid's border through unreached
    /// columns; the flood marks a column that touches the footprint but does not spread from it, so a thin inner wall joined to the outer wall
    /// is not swallowed. Inner holes (crates, inner buildings) stay false.
    /// </summary>
    public bool[] Exterior { get; private set; } = [];
    public int ExteriorCount { get; private set; }
    /// <summary>The highest floor of the column (any, reached or not; NaN: none), for the top-down picture.</summary>
    public float[] TopFloor { get; private set; } = [];
    public int ReachedCount { get; private set; }
    public int SeedCount { get; private set; }
    public string Note { get; private set; } = "";

    public PlayableFootprint(float cell = 2f) { Cell = cell; }

    /// <summary>Builds the footprint. <paramref name="layers"/>: (vertices, indices) triangle lists; <paramref name="kill"/>: true for a point inside a kill volume.</summary>
    public void Build(IReadOnlyList<(Vector3[] Vertices, int[] Indices)> layers, IReadOnlyList<Vector3> seeds, Func<Vector3, bool>? kill, float margin = 160f)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // Grid: the seeds' box widened by the margin, clipped to the collision's box (plus a cell).
        Vector2 cmin = new(float.MaxValue), cmax = new(float.MinValue);
        foreach (var (v, _) in layers) foreach (var p in v) { cmin = Vector2.Min(cmin, new(p.X, p.Y)); cmax = Vector2.Max(cmax, new(p.X, p.Y)); }
        Vector2 smin = new(float.MaxValue), smax = new(float.MinValue);
        foreach (var s in seeds) { smin = Vector2.Min(smin, new(s.X, s.Y)); smax = Vector2.Max(smax, new(s.X, s.Y)); }
        if (seeds.Count == 0 || cmin.X > cmax.X) { Note = "no seeds or no collision"; return; }
        var lo = Vector2.Max(smin - new Vector2(margin), cmin - new Vector2(Cell));
        var hi = Vector2.Min(smax + new Vector2(margin), cmax + new Vector2(Cell));
        Origin = lo;
        Width = Math.Max(1, (int)MathF.Ceiling((hi.X - lo.X) / Cell));
        Height = Math.Max(1, (int)MathF.Ceiling((hi.Y - lo.Y) / Cell));
        int n = Width * Height;
        var floors = new List<float>?[n];
        var walls = new List<(float A, float B)>?[n];
        var wallTris = new List<int>?[n];
        var wallList = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        Span<Vector3> poly = stackalloc Vector3[16];
        Span<Vector3> tmp = stackalloc Vector3[16];
        long tris = 0;
        foreach (var (v, idx) in layers)
        {
            for (int t = 0; t + 2 < idx.Length; t += 3)
            {
                var a = v[idx[t]]; var b = v[idx[t + 1]]; var c = v[idx[t + 2]];
                var nrm = Vector3.Cross(b - a, c - a);
                float len = nrm.Length();
                if (!(len > 1e-8f)) continue;
                tris++;
                bool floor = MathF.Abs(nrm.Z / len) >= 0.7f;
                int wallId = -1;
                if (!floor && EdgeWalls)
                {
                    // listed in every column its plan box (widened by the clearance) touches: a wall lying exactly on a column edge clips to nothing
                    wallId = wallList.Count; wallList.Add((a, b, c));
                    float mx0 = MathF.Min(a.X, MathF.Min(b.X, c.X)) - Clearance, mx1 = MathF.Max(a.X, MathF.Max(b.X, c.X)) + Clearance;
                    float my0 = MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - Clearance, my1 = MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) + Clearance;
                    int wx0 = Math.Max(0, (int)MathF.Floor((mx0 - lo.X) / Cell)), wx1 = Math.Min(Width - 1, (int)MathF.Floor((mx1 - lo.X) / Cell));
                    int wy0 = Math.Max(0, (int)MathF.Floor((my0 - lo.Y) / Cell)), wy1 = Math.Min(Height - 1, (int)MathF.Floor((my1 - lo.Y) / Cell));
                    for (int y = wy0; y <= wy1; y++) for (int x = wx0; x <= wx1; x++) (wallTris[y * Width + x] ??= new List<int>(2)).Add(wallId);
                }
                float minX = MathF.Min(a.X, MathF.Min(b.X, c.X)), maxX = MathF.Max(a.X, MathF.Max(b.X, c.X));
                float minY = MathF.Min(a.Y, MathF.Min(b.Y, c.Y)), maxY = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
                int x0 = Math.Max(0, (int)MathF.Floor((minX - lo.X) / Cell)), x1 = Math.Min(Width - 1, (int)MathF.Floor((maxX - lo.X) / Cell));
                int y0 = Math.Max(0, (int)MathF.Floor((minY - lo.Y) / Cell)), y1 = Math.Min(Height - 1, (int)MathF.Floor((maxY - lo.Y) / Cell));
                if (x0 > x1 || y0 > y1) continue;
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float bx0 = lo.X + x * Cell, by0 = lo.Y + y * Cell;
                    poly[0] = a; poly[1] = b; poly[2] = c;
                    int m = Clip(poly, 3, tmp, bx0, by0, bx0 + Cell, by0 + Cell);
                    if (m == 0) continue;
                    float zmin = float.MaxValue, zmax = float.MinValue;
                    for (int i = 0; i < m; i++) { zmin = MathF.Min(zmin, poly[i].Z); zmax = MathF.Max(zmax, poly[i].Z); }
                    int k = y * Width + x;
                    if (floor)
                    {
                        // The plane's height at the column centre, kept inside the clipped piece's range.
                        float cx = bx0 + Cell * 0.5f, cy = by0 + Cell * 0.5f;
                        float z = MathF.Abs(nrm.Z) > 1e-6f ? a.Z - (nrm.X * (cx - a.X) + nrm.Y * (cy - a.Y)) / nrm.Z : (zmin + zmax) * 0.5f;
                        z = Math.Clamp(z, zmin, zmax);
                        var list = floors[k] ??= new List<float>(2);
                        bool merged = false;
                        for (int i = 0; i < list.Count; i++) if (MathF.Abs(list[i] - z) < 0.5f) { list[i] = MathF.Max(list[i], z); merged = true; break; }
                        if (!merged && list.Count < 24) list.Add(z);
                    }
                    else
                    {
                        var list = walls[k] ??= new List<(float, float)>(2);
                        bool merged = false;
                        for (int i = 0; i < list.Count; i++)
                            if (zmin <= list[i].B + 0.05f && zmax >= list[i].A - 0.05f) { list[i] = (MathF.Min(list[i].A, zmin), MathF.Max(list[i].B, zmax)); merged = true; break; }
                        if (!merged && list.Count < 32) list.Add((zmin, zmax));
                    }
                }
            }
        }
        long rasterMs = watch.ElapsedMilliseconds;

        TopFloor = new float[n];
        for (int k = 0; k < n; k++)
        {
            float top = float.NaN;
            if (floors[k] is { } l) foreach (var z in l) top = float.IsNaN(top) ? z : MathF.Max(top, z);
            TopFloor[k] = top;
        }

        // Flood fill over (column, floor index).
        var reachedFloor = new Dictionary<long, bool>();
        var queue = new Queue<(int K, float Z)>();
        Reached = new bool[n];
        var refH = new float[n];
        for (int k = 0; k < n; k++) refH[k] = float.NaN;
        int seeded = 0;
        foreach (var s in seeds)
        {
            int x = (int)MathF.Floor((s.X - lo.X) / Cell), y = (int)MathF.Floor((s.Y - lo.Y) / Cell);
            // The seed's own column or the nearest within 3 columns that has a floor near the seed's height.
            bool found = false;
            for (int r = 0; r <= 3 && !found; r++)
            for (int dy = -r; dy <= r && !found; dy++)
            for (int dx = -r; dx <= r && !found; dx++)
            {
                int xx = x + dx, yy = y + dy;
                if (xx < 0 || yy < 0 || xx >= Width || yy >= Height) continue;
                int k = yy * Width + xx;
                if (floors[k] is not { } l) continue;
                foreach (var z in l)
                    if (z <= s.Z + 2.5f && z >= s.Z - 4f) { Push(k, z); found = true; break; }
            }
            if (found) seeded++;
        }
        SeedCount = seeded;
        void Push(int k, float z)
        {
            long key = ((long)k << 20) | (uint)(int)MathF.Round((z + 2000f) * 4f);
            if (reachedFloor.ContainsKey(key)) return;
            reachedFloor[key] = true;
            if (!Reached[k]) { Reached[k] = true; ReachedCount++; }
            refH[k] = float.IsNaN(refH[k]) ? z : MathF.Max(refH[k], z);
            queue.Enqueue((k, z));
        }
        bool Blocked(int k, float body)
        {
            if (walls[k] is not { } l) return false;
            foreach (var (wa, wb) in l) if (wa < body + 1.8f && wb > body + 0.5f) return true;
            return false;
        }
        var stamp = new int[wallList.Count];
        int stampNow = 0;
        bool EdgeBlocked(int k, int k2, float body)
        {
            stampNow++;
            var c1 = new Vector2(Origin.X + (k % Width + 0.5f) * Cell, Origin.Y + (k / Width + 0.5f) * Cell);
            var c2 = new Vector2(Origin.X + (k2 % Width + 0.5f) * Cell, Origin.Y + (k2 / Width + 0.5f) * Cell);
            float lo2 = body + 0.5f, hi2 = body + 1.8f;
            for (int pass = 0; pass < 2; pass++)
            {
                if ((pass == 0 ? wallTris[k] : wallTris[k2]) is not { } ids) continue;
                foreach (int id in ids)
                {
                    if (stamp[id] == stampNow) continue;
                    stamp[id] = stampNow;
                    if (WallCrosses(wallList[id], c1, c2, lo2, hi2, Clearance)) return true;
                }
            }
            return false;
        }
        ReadOnlySpan<(int, int)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        while (queue.Count > 0)
        {
            var (k, z) = queue.Dequeue();
            int x = k % Width, y = k / Width;
            foreach (var (dx, dy) in dirs)
            {
                int xx = x + dx, yy = y + dy;
                if (xx < 0 || yy < 0 || xx >= Width || yy >= Height) continue;
                int k2 = yy * Width + xx;
                if (floors[k2] is not { } l) continue;
                foreach (var z2 in l)
                {
                    if (z2 - z > MaxUp || z - z2 > MaxDrop) continue;
                    float body = MathF.Max(z, z2);
                    if (EdgeWalls ? EdgeBlocked(k, k2, body) : Blocked(k2, body) || Blocked(k, body)) continue;
                    if (kill is not null && kill(new Vector3(Origin.X + (xx + 0.5f) * Cell, Origin.Y + (yy + 0.5f) * Cell, z2 + 0.9f))) continue;
                    Push(k2, z2);
                }
            }
        }
        long floodMs = watch.ElapsedMilliseconds - rasterMs;

        // Chamfer distance to the footprint, carrying the nearest footprint column's reference height.
        var dist = new float[n];
        for (int k = 0; k < n; k++) dist[k] = Reached[k] ? 0f : float.MaxValue;
        float d1 = Cell, d2 = Cell * 1.41421356f;
        for (int pass = 0; pass < 2; pass++)
        {
            bool fwd = pass == 0;
            for (int yi = 0; yi < Height; yi++)
            {
                int y = fwd ? yi : Height - 1 - yi;
                for (int xi = 0; xi < Width; xi++)
                {
                    int x = fwd ? xi : Width - 1 - xi;
                    int k = y * Width + x;
                    int sy = fwd ? -1 : 1, sx = fwd ? -1 : 1;
                    Relax(k, x + sx, y, d1); Relax(k, x, y + sy, d1); Relax(k, x + sx, y + sy, d2); Relax(k, x - sx, y + sy, d2);
                }
            }
        }
        void Relax(int k, int x, int y, float step)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            int j = y * Width + x;
            if (dist[j] == float.MaxValue) return;
            float d = dist[j] + step;
            if (d < dist[k]) { dist[k] = d; refH[k] = refH[j]; }
        }
        for (int k = 0; k < n; k++) if (dist[k] == float.MaxValue) { dist[k] = 1e4f; refH[k] = 0f; }
        Distance = dist;
        var ext = new bool[n];
        var q = new Queue<int>();
        bool Touches(int k) { int x = k % Width, y = k / Width; return (x > 0 && Reached[k - 1]) || (x < Width - 1 && Reached[k + 1]) || (y > 0 && Reached[k - Width]) || (y < Height - 1 && Reached[k + Width]); }
        for (int x = 0; x < Width; x++) { Seed(x); Seed((Height - 1) * Width + x); }
        for (int y = 0; y < Height; y++) { Seed(y * Width); Seed(y * Width + Width - 1); }
        void Seed(int k) { if (!Reached[k] && !ext[k]) { ext[k] = true; q.Enqueue(k); } }
        while (q.Count > 0)
        {
            int k = q.Dequeue();
            if (Touches(k)) continue;   // marked, but no spreading from a column next to the footprint
            int x = k % Width, y = k / Width;
            if (x > 0) Seed(k - 1);
            if (x < Width - 1) Seed(k + 1);
            if (y > 0) Seed(k - Width);
            if (y < Height - 1) Seed(k + Width);
        }
        Exterior = ext;
        foreach (var e in ext) if (e) ExteriorCount++;
        RefHeight = refH;
        Note = $"grid {Width}x{Height} at {Cell:0.#} m from ({Origin.X:0},{Origin.Y:0}), {tris:N0} triangles, seeds {seeded}/{seeds.Count}, "
               + $"reached {ReachedCount:N0} columns ({ReachedCount * Cell * Cell:N0} m2), shell {ExteriorCount:N0} columns; raster {rasterMs} ms, flood {floodMs} ms, total {watch.ElapsedMilliseconds} ms";
    }

    /// <summary>
    /// Whether a wall triangle stands across the move <paramref name="c1"/> to <paramref name="c2"/> within the body's height band: its plan (the segment between its two
    /// farthest-apart plan points) crosses the move's line, or comes within <paramref name="clear"/> of it at more than 30 deg, and its vertical slice there overlaps
    /// <paramref name="lo"/>..<paramref name="hi"/>. A wall along the move (a corridor side) never blocks.
    /// </summary>
    public static bool WallCrosses((Vector3 A, Vector3 B, Vector3 C) tri, Vector2 c1, Vector2 c2, float lo, float hi, float clear)
    {
        var (a, b, c) = tri;
        float zmin = MathF.Min(a.Z, MathF.Min(b.Z, c.Z)), zmax = MathF.Max(a.Z, MathF.Max(b.Z, c.Z));
        if (zmin >= hi || zmax <= lo) return false;
        Vector2 pa = new(a.X, a.Y), pb = new(b.X, b.Y), pc = new(c.X, c.Y);
        // the plan segment: the farthest-apart pair of plan points
        float dab = Vector2.DistanceSquared(pa, pb), dbc = Vector2.DistanceSquared(pb, pc), dca = Vector2.DistanceSquared(pc, pa);
        Vector2 p, q;
        if (dab >= dbc && dab >= dca) { p = pa; q = pb; } else if (dbc >= dca) { p = pb; q = pc; } else { p = pc; q = pa; }
        var move = c2 - c1;
        float moveLen = move.Length();
        var wall = q - p;
        float wallLen = wall.Length();
        Vector2 w;   // the point of the wall's plan nearest the move
        if (wallLen < 1e-3f)
        {
            w = p;
            if (SegmentDistance(c1, c2, p, p, out _, out _) > clear) return false;
        }
        else
        {
            float sin = MathF.Abs(move.X * wall.Y - move.Y * wall.X) / (moveLen * wallLen);
            float d = SegmentDistance(c1, c2, p, q, out _, out w);
            if (d > 1e-4f && (d > clear || sin < 0.5f)) return false;
            if (d <= 1e-4f && sin < 0.05f) return false;   // lying along the move
        }
        // the triangle's vertical slice at w: along the plan direction u, each edge spanning u(w) gives a height
        if (wallLen < 1e-3f) return true;
        var dir = wall / wallLen;
        float uw = Vector2.Dot(w - p, dir);
        float smin = float.MaxValue, smax = float.MinValue;
        Span<Vector3> v = [a, b, c];
        for (int i = 0; i < 3; i++)
        {
            var e0 = v[i]; var e1 = v[(i + 1) % 3];
            float u0 = Vector2.Dot(new Vector2(e0.X, e0.Y) - p, dir), u1 = Vector2.Dot(new Vector2(e1.X, e1.Y) - p, dir);
            float ulo = MathF.Min(u0, u1) - 0.05f, uhi = MathF.Max(u0, u1) + 0.05f;
            if (uw < ulo || uw > uhi) continue;
            float z = MathF.Abs(u1 - u0) < 1e-4f ? e0.Z : e0.Z + (e1.Z - e0.Z) * Math.Clamp((uw - u0) / (u1 - u0), 0f, 1f);
            if (MathF.Abs(u1 - u0) < 1e-4f) { smin = MathF.Min(smin, MathF.Min(e0.Z, e1.Z)); smax = MathF.Max(smax, MathF.Max(e0.Z, e1.Z)); }
            else { smin = MathF.Min(smin, z); smax = MathF.Max(smax, z); }
        }
        if (smin > smax) { smin = zmin; smax = zmax; }
        return smin < hi && smax > lo;
    }

    /// <summary>The distance between plan segments ab and cd, with the nearest points.</summary>
    static float SegmentDistance(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 onAb, out Vector2 onCd)
    {
        var r = b - a; var s = d - c;
        float rr = Vector2.Dot(r, r), ss = Vector2.Dot(s, s), rs = Vector2.Dot(r, s);
        var ca = a - c;
        float den = rr * ss - rs * rs;
        float t = 0f, u;
        if (rr > 1e-9f && den > 1e-9f) t = Math.Clamp((rs * Vector2.Dot(ca, s) - ss * Vector2.Dot(ca, r)) / den, 0f, 1f);
        u = ss > 1e-9f ? Math.Clamp((Vector2.Dot(ca, s) + t * rs) / ss, 0f, 1f) : 0f;
        if (rr > 1e-9f) t = Math.Clamp((u * rs - Vector2.Dot(ca, r)) / rr, 0f, 1f);
        onAb = a + r * t; onCd = c + s * u;
        return Vector2.Distance(onAb, onCd);
    }

    /// <summary>Sutherland-Hodgman clip of a polygon (in <paramref name="poly"/>, <paramref name="count"/> points) to an xy box; the result is left in <paramref name="poly"/>.</summary>
    static int Clip(Span<Vector3> poly, int count, Span<Vector3> tmp, float x0, float y0, float x1, float y1)
    {
        count = ClipEdge(poly, count, tmp, 0, x0, true); if (count == 0) return 0;
        count = ClipEdge(tmp, count, poly, 0, x1, false); if (count == 0) return 0;
        count = ClipEdge(poly, count, tmp, 1, y0, true); if (count == 0) return 0;
        count = ClipEdge(tmp, count, poly, 1, y1, false);
        return count;
    }

    static int ClipEdge(Span<Vector3> src, int count, Span<Vector3> dst, int axis, float bound, bool keepAbove)
    {
        int m = 0;
        for (int i = 0; i < count; i++)
        {
            var p = src[i]; var q = src[(i + 1) % count];
            float pv = axis == 0 ? p.X : p.Y, qv = axis == 0 ? q.X : q.Y;
            bool pin = keepAbove ? pv >= bound : pv <= bound, qin = keepAbove ? qv >= bound : qv <= bound;
            if (pin && m < dst.Length) dst[m++] = p;
            if (pin != qin && m < dst.Length)
            {
                float t = (bound - pv) / (qv - pv);
                dst[m++] = p + (q - p) * t;
            }
        }
        return m;
    }
}

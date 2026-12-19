using System;
using System.Collections.Generic;
using System.Numerics;

namespace SmContent.Extras.LowPoly;

/// <summary>
/// The simplifier's settings: stop at or under <paramref name="TargetIndices"/> indices; no collapse whose deviation bound passes <paramref name="MaxError"/>
/// (mesh units); <paramref name="Protect"/> keeps the open boundary, the seams between surfaces and the creases (sharper than <paramref name="CreaseDegrees"/>,
/// at least <paramref name="CreaseMinLength"/> long) as feature lines (off only in the tests, to reproduce the unprotected setting before lowpoly-shapes-1218).
/// </summary>
public readonly record struct LowPolySimplifyOptions(int TargetIndices, float MaxError, bool Protect = true, float CreaseMinLength = 0f, float CreaseDegrees = LowPolyRules.CreaseDegrees);

/// <summary>
/// The low-poly look's protected simplifier (lowpoly-shapes-1218 T1; engine-free, tested in LowPolyShapeTests). Written for this project (no code taken from
/// another simplifier); the method is the published one: quadric error metrics (Garland and Heckbert, 1997) ordering half-edge collapses, so it is a
/// vertex-subset simplifier: every output index is an input vertex, and a vertex's skin weights, colours and UVs stay its own (<see cref="LowPolyJoin"/>).
/// <para>
/// What it keeps (the owner's defects of 2026-12-18: a tunnel entrance drawn as a wall, an arch's corners moved): an edge on the open boundary (one triangle),
/// a seam (its triangles on different surfaces) and a long crease (its triangles' normals more than the crease angle apart, the edge at least the crease length)
/// are feature edges. A vertex on no feature edge may collapse onto any neighbour; a vertex on exactly two may only slide along them onto one of those two
/// neighbours, and only where the line runs straight (within the error cap of the segment that replaces it); a vertex on one or three or more (a corner, an end,
/// a junction) and any vertex on an edge with more than two triangles never moves. Every collapse keeps the topology (the link condition: the two vertices share
/// exactly the neighbours of the edge's own triangles, so no tunnel closes and no sheet forms; two boundary vertices are never joined across the inside), turns
/// no triangle over (normals within about 78 degrees) and stays under the error cap: a bound on the surface's movement both ways (the removed vertex from the
/// new triangles; the new triangles' centres and edge middles from the old ones), added to the bound each old triangle already carried. The shape check
/// (<see cref="LowPolyShapeCheck"/>) then measures the result against the source.
/// </para>
/// </summary>
public static class LowPolySimplifier
{
    /// <summary>
    /// Simplifies the triangle list <paramref name="indices"/> over <paramref name="positions"/> (welded: a shared position is one vertex);
    /// <paramref name="triangleSurfaces"/> gives each triangle's surface (null: one surface). Returns the kept triangles (indices into the same positions),
    /// in source order. Deterministic.
    /// </summary>
    public static int[] Simplify(Vector3[] positions, int[] indices, int[]? triangleSurfaces, LowPolySimplifyOptions options)
    {
        int tc = indices.Length / 3;
        if (tc == 0 || indices.Length <= options.TargetIndices) return (int[])indices.Clone();
        var w = new Work(positions, indices, triangleSurfaces, options);
        w.Run();
        return w.Result();
    }

    /// <summary>Edge keys (two vertex ids in one long) hashed with a multiplicative mix: <c>long.GetHashCode</c> folds them to <c>a ^ b</c>, which collides on grids.</summary>
    sealed class EdgeKeys : IEqualityComparer<long>
    {
        public static readonly EdgeKeys Instance = new();
        public bool Equals(long x, long y) => x == y;
        public int GetHashCode(long k) => (int)(((ulong)k * 0x9E3779B97F4A7C15UL) >> 32);
    }

    /// <summary>A quadric: the sum of squared plane distances (area-weighted), and the weight.</summary>
    struct Quadric
    {
        public double A2, AB, AC, AD, B2, BC, BD, C2, CD, D2, W;

        public static Quadric Plane(double a, double b, double c, double d, double w) => new()
        {
            A2 = a * a * w, AB = a * b * w, AC = a * c * w, AD = a * d * w, B2 = b * b * w, BC = b * c * w, BD = b * d * w,
            C2 = c * c * w, CD = c * d * w, D2 = d * d * w, W = w,
        };

        public void Add(in Quadric q)
        {
            A2 += q.A2; AB += q.AB; AC += q.AC; AD += q.AD; B2 += q.B2; BC += q.BC; BD += q.BD; C2 += q.C2; CD += q.CD; D2 += q.D2; W += q.W;
        }

        public readonly double Eval(Vector3 p)
        {
            double x = p.X, y = p.Y, z = p.Z;
            return A2 * x * x + 2 * AB * x * y + 2 * AC * x * z + 2 * AD * x + B2 * y * y + 2 * BC * y * z + 2 * BD * y + C2 * z * z + 2 * CD * z + D2;
        }
    }

    sealed class Work
    {
        readonly Vector3[] _p;
        readonly int[] _tri;          // live triangle corners (rewritten by collapses)
        readonly bool[] _dead;        // removed triangles
        readonly float[] _te;         // each live triangle's bound on how far the source surface it stands for lies from it (mesh units)
        float _lastBound;             // the bound of the collapse CostA last allowed
        readonly List<int>[] _vt;     // vertex -> incident triangles (may hold dead ones; filtered when read)
        readonly bool[] _gone;        // collapsed vertices
        readonly bool[] _pinned;      // vertices that never move (non-manifold edges)
        readonly Quadric[] _q;
        readonly int[] _stamp;
        readonly HashSet<long> _features = new(EdgeKeys.Instance);
        readonly LowPolySimplifyOptions _o;
        readonly PriorityQueue<(int U, int V, int Stamp), (double Cost, int U)> _heap = new();
        int _live;

        // scratch: the neighbourhood of the vertex being looked at (A) and of a candidate target (B), as generation-marked arrays (no allocation per look)
        readonly int[] _markA, _cntA, _markB, _cntB;
        int _tokA, _tokB;
        readonly List<int> _nbrA = new(), _nbrB = new(), _fe = new(), _cand = new(), _ring = new();
        bool _boundaryA;

        public Work(Vector3[] p, int[] indices, int[]? surfaces, LowPolySimplifyOptions o)
        {
            _p = p; _o = o;
            int n = p.Length, tc = indices.Length / 3;
            _tri = (int[])indices.Clone();
            _tri = _tri.Length == tc * 3 ? _tri : _tri[..(tc * 3)];
            _dead = new bool[tc];
            _te = new float[tc];
            _vt = new List<int>[n];
            _gone = new bool[n];
            _pinned = new bool[n];
            _q = new Quadric[n];
            _stamp = new int[n];
            _markA = new int[n]; _cntA = new int[n]; _markB = new int[n]; _cntB = new int[n];
            var normals = new Vector3[tc];
            for (int v = 0; v < n; v++) _vt[v] = new List<int>(6);
            for (int t = 0; t < tc; t++)
            {
                int a = _tri[3 * t], b = _tri[3 * t + 1], c = _tri[3 * t + 2];
                if ((uint)a >= (uint)n || (uint)b >= (uint)n || (uint)c >= (uint)n || a == b || b == c || a == c) { _dead[t] = true; continue; }
                _live++;
                _vt[a].Add(t); _vt[b].Add(t); _vt[c].Add(t);
                var cross = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
                double len = cross.Length();
                if (len <= 1e-12) continue;   // a sliver: no plane, no crease
                var nn = cross / (float)len;
                normals[t] = nn;
                var q = Quadric.Plane(nn.X, nn.Y, nn.Z, -Vector3.Dot(nn, p[a]), len * 0.5);
                _q[a].Add(q); _q[b].Add(q); _q[c].Add(q);
            }
            // the feature edges, from each edge's triangles
            var edges = new Dictionary<long, (int Count, int T0, int T1)>(EdgeKeys.Instance);
            for (int t = 0; t < tc; t++)
            {
                if (_dead[t]) continue;
                for (int k = 0; k < 3; k++)
                {
                    long key = Key(_tri[3 * t + k], _tri[3 * t + (k + 1) % 3]);
                    edges[key] = edges.TryGetValue(key, out var e) ? (e.Count + 1, e.T0, t) : (1, t, -1);
                }
            }
            float cosCrease = MathF.Cos(o.CreaseDegrees * MathF.PI / 180f);
            foreach (var (key, e) in edges)
            {
                int a = (int)(key >> 32), b = (int)(key & 0xffffffff);
                if (e.Count > 2) { _pinned[a] = _pinned[b] = true; continue; }   // non-manifold: never touched
                if (!o.Protect) continue;
                bool feature = e.Count == 1
                    || (surfaces is not null && surfaces[e.T0] != surfaces[e.T1])
                    || (normals[e.T0] != Vector3.Zero && normals[e.T1] != Vector3.Zero && Vector3.Dot(normals[e.T0], normals[e.T1]) < cosCrease
                        && Vector3.Distance(p[a], p[b]) >= o.CreaseMinLength);
                if (feature) _features.Add(key);
            }
        }

        static long Key(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

        /// <summary>Gathers the neighbours of <paramref name="u"/> (A) with the number of live triangles each shares with it, its feature neighbours and whether it lies on the open boundary.</summary>
        void GatherA(int u)
        {
            _tokA++; _nbrA.Clear(); _fe.Clear(); _boundaryA = false;
            foreach (int t in _vt[u])
            {
                if (_dead[t]) continue;
                for (int k = 0; k < 3; k++)
                {
                    int x = _tri[3 * t + k];
                    if (x == u) continue;
                    if (_markA[x] != _tokA) { _markA[x] = _tokA; _cntA[x] = 0; _nbrA.Add(x); }
                    _cntA[x]++;
                }
            }
            foreach (int x in _nbrA)
            {
                if (_cntA[x] == 1) _boundaryA = true;
                if (_o.Protect && _features.Contains(Key(u, x))) _fe.Add(x);
            }
        }

        /// <summary>Gathers the neighbours of <paramref name="v"/> (B); returns whether it lies on the open boundary.</summary>
        bool GatherB(int v)
        {
            _tokB++; _nbrB.Clear();
            foreach (int t in _vt[v])
            {
                if (_dead[t]) continue;
                for (int k = 0; k < 3; k++)
                {
                    int x = _tri[3 * t + k];
                    if (x == v) continue;
                    if (_markB[x] != _tokB) { _markB[x] = _tokB; _cntB[x] = 0; _nbrB.Add(x); }
                    _cntB[x]++;
                }
            }
            foreach (int x in _nbrB) if (_cntB[x] == 1) return true;
            return false;
        }

        public void Run()
        {
            for (int u = 0; u < _p.Length; u++) Evaluate(u);
            int target = _o.TargetIndices / 3;
            while (_live > target && _heap.TryDequeue(out var c, out _))
            {
                if (_gone[c.U] || _gone[c.V] || c.Stamp != _stamp[c.U]) continue;
                // the candidate's surroundings two rings out may have changed: check again before collapsing
                GatherA(c.U);
                if (CostA(c.U, c.V) is null) { _stamp[c.U]++; Evaluate(c.U); continue; }
                Collapse(c.U, c.V);
            }
        }

        /// <summary>Pushes <paramref name="u"/>'s cheapest valid collapse (none when it may not move).</summary>
        void Evaluate(int u)
        {
            if (_gone[u] || _pinned[u] || _vt[u].Count == 0) return;
            GatherA(u);
            if (_nbrA.Count == 0 || _fe.Count is not (0 or 2)) return;   // a feature corner, an end or a junction never moves
            _cand.Clear();
            _cand.AddRange(_fe.Count == 2 ? _fe : _nbrA);
            int best = -1; double bestCost = double.MaxValue;
            foreach (int v in _cand)
                if (CostA(u, v) is { } cost && (cost < bestCost || (cost == bestCost && v < best))) { bestCost = cost; best = v; }
            if (best >= 0) _heap.Enqueue((u, best, _stamp[u]), (bestCost, u));
        }

        /// <summary>The error of collapsing <paramref name="u"/> onto <paramref name="v"/> (A must hold u's neighbourhood), or null when the collapse is not allowed.</summary>
        double? CostA(int u, int v)
        {
            if (_gone[v] || _pinned[u] || u == v || _markA[v] != _tokA) return null;
            int shared = _cntA[v];
            if (shared is not (1 or 2)) return null;
            if (_o.Protect)
            {
                // u's feature edges decide where it may go: along one of its two, and only where the line runs straight
                if (_fe.Count is not (0 or 2)) return null;
                if (_fe.Count == 2)
                {
                    int other = _fe[0] == v ? _fe[1] : _fe[1] == v ? _fe[0] : -1;
                    if (other < 0) return null;
                    if (DistanceToSegment(_p[u], _p[other], _p[v]) > _o.MaxError) return null;
                }
            }
            // the link condition: u and v share exactly the opposite vertices of their shared triangles
            bool boundaryB = GatherB(v);
            int common = 0;
            foreach (int x in _nbrB) if (x != u && _markA[x] == _tokA) common++;
            if (common != shared) return null;
            // two boundary vertices joined across the inside would pinch the surface
            if (shared == 2 && _boundaryA && boundaryB) return null;
            // no triangle turned over or flattened to nothing; the bound: the old fan's worst plus how far u lies from the new fan
            var pv = _p[v];
            var pu = _p[u];
            float worst = 0f, near = float.MaxValue, reach = 0f;
            foreach (int t in _vt[u])
            {
                if (_dead[t]) continue;
                worst = MathF.Max(worst, _te[t]);
                int a = _tri[3 * t], b = _tri[3 * t + 1], c = _tri[3 * t + 2];
                if (a == v || b == v || c == v) continue;
                var before = Vector3.Cross(_p[b] - _p[a], _p[c] - _p[a]);
                Vector3 pa = a == u ? pv : _p[a], pb = b == u ? pv : _p[b], pc = c == u ? pv : _p[c];
                var after = Vector3.Cross(pb - pa, pc - pa);
                float la = after.Length(), lb = before.Length();
                if (la <= 1e-12f) return null;
                if (lb > 1e-12f && Vector3.Dot(before, after) < 0.2f * la * lb) return null;
                near = MathF.Min(near, Vector3.Distance(pu, Closest(pu, pa, pb, pc)));
                // the other way: the new triangle's centre and edge middles must lie near u's old fan (no new triangle reaching over a gap)
                reach = MathF.Max(reach, FromOldFan(u, (pa + pb + pc) / 3f));
                reach = MathF.Max(reach, FromOldFan(u, (pa + pb) * 0.5f));
                reach = MathF.Max(reach, FromOldFan(u, (pb + pc) * 0.5f));
                reach = MathF.Max(reach, FromOldFan(u, (pc + pa) * 0.5f));
                if (worst + reach > _o.MaxError) return null;
            }
            float bound = worst + MathF.Max(reach, near == float.MaxValue ? Vector3.Distance(pu, pv) : near);
            if (bound > _o.MaxError) return null;
            _lastBound = bound;
            var q = _q[u]; q.Add(_q[v]);
            return q.W > 0 ? Math.Sqrt(Math.Max(0.0, q.Eval(pv)) / q.W) : 0.0;   // the order: cheapest quadric error first
        }

        /// <summary>The distance of <paramref name="q"/> from <paramref name="u"/>'s live triangles as they are now (before its collapse).</summary>
        float FromOldFan(int u, Vector3 q)
        {
            float best = float.MaxValue;
            foreach (int t in _vt[u])
            {
                if (_dead[t]) continue;
                Vector3 a = _p[_tri[3 * t]], b = _p[_tri[3 * t + 1]], c = _p[_tri[3 * t + 2]];
                best = MathF.Min(best, Vector3.DistanceSquared(q, Closest(q, a, b, c)));
                if (best == 0f) return 0f;
            }
            return best == float.MaxValue ? 0f : MathF.Sqrt(best);
        }

        /// <summary>The closest point of triangle abc to q (Ericson, Real-Time Collision Detection 5.1.5).</summary>
        static Vector3 Closest(Vector3 q, Vector3 a, Vector3 b, Vector3 c)
        {
            var ab = b - a; var ac = c - a; var ap = q - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            var bp = q - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + d1 / (d1 - d3) * ab;
            var cp = q - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + d2 / (d2 - d6) * ac;
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (d4 - d3) / (d4 - d3 + (d5 - d6)) * (c - b);
            float denom = 1f / (va + vb + vc);
            return a + ab * (vb * denom) + ac * (vc * denom);
        }

        static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            float len2 = ab.LengthSquared();
            float t = len2 > 0f ? Math.Clamp(Vector3.Dot(p - a, ab) / len2, 0f, 1f) : 0f;
            return Vector3.Distance(p, a + t * ab);
        }

        void Collapse(int u, int v)
        {
            // u's feature edges pass to v (the line it slid along stays a line); read before its triangles are rewritten
            List<int>? moved = null;
            if (_features.Count > 0)
            {
                GatherA(u);
                foreach (int x in _nbrA)
                {
                    if (!_features.Remove(Key(u, x))) continue;
                    if (x != v) (moved ??= new List<int>()).Add(x);
                }
            }
            foreach (int t in _vt[u])
            {
                if (_dead[t]) continue;
                int i = 3 * t;
                if (_tri[i] == v || _tri[i + 1] == v || _tri[i + 2] == v) { _dead[t] = true; _live--; continue; }
                for (int k = 0; k < 3; k++) if (_tri[i + k] == u) _tri[i + k] = v;
                _te[t] = _lastBound;
                _vt[v].Add(t);
            }
            _vt[u].Clear();
            _vt[v].RemoveAll(t => _dead[t]);
            _gone[u] = true;
            _q[v].Add(_q[u]);
            if (moved is not null) foreach (int x in moved) _features.Add(Key(v, x));
            // v and its neighbours have new surroundings
            _stamp[v]++;
            GatherB(v);
            _ring.Clear();
            _ring.AddRange(_nbrB);
            _ring.Sort();
            Evaluate(v);
            foreach (int x in _ring) { _stamp[x]++; Evaluate(x); }
        }

        public int[] Result()
        {
            var o = new List<int>(_live * 3);
            for (int t = 0; t < _dead.Length; t++)
                if (!_dead[t]) { o.Add(_tri[3 * t]); o.Add(_tri[3 * t + 1]); o.Add(_tri[3 * t + 2]); }
            return o.ToArray();
        }
    }
}

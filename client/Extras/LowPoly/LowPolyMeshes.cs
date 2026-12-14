using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using SmContent.Extras.LowPoly;
using Num = System.Numerics;

namespace SmClient.Extras.LowPoly;

/// <summary>
/// The low-poly look's meshes (lowpoly-mode-1213 B1): one simplified, flat-coloured twin per source <see cref="ArrayMesh"/>, made once and shared by every
/// node that draws the source. The surfaces are welded into one soup (<see cref="LowPolyJoin"/>: no cracks where material ranges meet), simplified by Godot's
/// meshoptimizer (<see cref="ImporterMesh.GenerateLods"/>, the coarsest level at or under the target; vertex subset, so skin weights stay each vertex's own),
/// split back per surface and cached by a hash of the source (<see cref="LowPolyCache"/>, the private cache only). A mesh with blend shapes, an alpha cut-out
/// surface or too few triangles keeps its triangles and only gets flat materials.
/// </summary>
public static class LowPolyMeshes
{
    static readonly Dictionary<ulong, ArrayMesh?> Twins = new();
    static string? _folder;
    static string? _refusal;
    static bool _folderChecked;

    // the log's numbers since the last report
    public static long TrianglesBefore, TrianglesAfter;
    public static int Simplified, CacheHits, CacheWrites, KeptExact, Skipped, LimitedByError, Missed;
    public static double SimplifyMs, BuildMs;

    /// <summary>The game install (the cache may not lie inside it); set by the view before the first mesh.</summary>
    public static string? GameDir { get; set; }

    /// <summary>Test aid <c>--low-poly-debug</c>: the simplifier's levels of the larger meshes in the log.</summary>
    static readonly bool Debug = Array.IndexOf(OS.GetCmdlineUserArgs(), "--low-poly-debug") >= 0;
    static int _debugLines;

    /// <summary>Forgets the twins (a new map).</summary>
    public static void Clear() => Twins.Clear();

    /// <summary>The cache folder, checked once (null when refused or unknown; the refusal is logged once).</summary>
    static string? Folder()
    {
        if (_folderChecked) return _folder;
        _folderChecked = true;
        string folder = LowPolyCache.FolderIn(SmContent.GameInstall.DataRoot);
        _refusal = LowPolyCache.Refusal(folder, GameDir);
        if (_refusal is not null) { GD.Print($"low poly: cache off ({_refusal})"); return null; }
        return _folder = folder;
    }

    /// <summary>
    /// The twin of <paramref name="source"/> (made once): simplified when <paramref name="simplify"/> and the mesh allows it, with flat materials when
    /// <paramref name="flat"/>. Null when nothing changes (no recognised material and nothing simplified) or the mesh cannot be read.
    /// </summary>
    /// <param name="overrides">The node's per-surface materials (a painted character piece carries its material there), or null.</param>
    public static ArrayMesh? TwinOf(ArrayMesh source, bool skinned, bool simplify, bool flat, Material?[]? overrides = null)
    {
        ulong key = source.GetInstanceId();
        if (Twins.TryGetValue(key, out var done)) return done;
        ArrayMesh? twin = null;
        try { twin = Make(source, skinned, simplify, flat, overrides); }
        catch (Exception ex) { GD.Print($"low poly: mesh '{source.ResourceName}' left as it is ({ex.GetType().Name}: {ex.Message})"); }
        Twins[key] = twin;
        if (twin is not null) Twins[twin.GetInstanceId()] = null;   // a twin is never converted again
        return twin;
    }

    static ArrayMesh? Make(ArrayMesh src, bool skinned, bool simplify, bool flat, Material?[]? overrides)
    {
        if (src.HasMeta(LowPolyMaterials.OursMeta)) return null;
        int sc = src.GetSurfaceCount();
        if (sc == 0) return null;
        var arrays = new Godot.Collections.Array[sc];
        var inputs = new List<LowPolySurfaceIn>(sc);
        var counts = new List<int>(sc);
        bool cutOut = false, anyLit = false;
        int triangles = 0;
        for (int s = 0; s < sc; s++)
        {
            if (src.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) return null;
            var a = src.SurfaceGetArrays(s);
            arrays[s] = a;
            var verts = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            int[] idx = a[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? Sequence(verts.Length) : a[(int)Mesh.ArrayType.Index].AsInt32Array();
            var pos = new Num.Vector3[verts.Length];
            for (int v = 0; v < verts.Length; v++) pos[v] = new Num.Vector3(verts[v].X, verts[v].Y, verts[v].Z);
            inputs.Add(new LowPolySurfaceIn(pos, idx));
            counts.Add(verts.Length);
            triangles += idx.Length / 3;
            var mat = overrides is not null && s < overrides.Length && overrides[s] is { } o ? o : src.SurfaceGetMaterial(s);
            cutOut |= LowPolyMaterials.IsCutOut(mat);
            anyLit |= LowPolyMaterials.Recognised(mat);
        }
        // only meshes drawn with a lit material the look knows (map pieces, characters, weapons, pickups): effects, beams, the laser sight, vista cards and the sky keep their shape
        if (!anyLit) { Skipped++; return null; }
        bool reduce = simplify && LowPolyRules.Simplifies(triangles, cutOut, src.GetBlendShapeCount() > 0);
        if (!reduce && !flat) { Skipped++; return null; }
        if (!reduce && src.GetBlendShapeCount() > 0) { Skipped++; return null; }   // a blend-shape mesh cannot be rebuilt here: left as it is
        var watch = Stopwatch.StartNew();
        LowPolySurfaceOut[] outs;
        if (reduce)
        {
            float ratio = skinned ? LowPolyRules.SkinnedTargetRatio : LowPolyRules.MapTargetRatio;
            string hash = LowPolyCache.Key(inputs, ratio, skinned);
            var folder = Folder();
            var cached = folder is null ? null : LowPolyCache.TryRead(folder, hash, counts);
            if (cached is not null) { outs = cached; CacheHits++; }
            else
            {
                Missed++;
                var join = LowPolyJoin.Build(inputs);
                var simplified = Importer(join, LowPolyRules.TargetIndices(join.Indices.Length, skinned), skinned);
                outs = join.Split(simplified);
                if (folder is not null && LowPolyCache.TryWrite(folder, hash, outs)) CacheWrites++;
            }
            SimplifyMs += watch.Elapsed.TotalMilliseconds;
            Simplified++;
        }
        else
        {
            var exact = new LowPolySurfaceOut[sc];
            for (int s = 0; s < sc; s++) exact[s] = new LowPolySurfaceOut(inputs[s].Indices, []);
            outs = exact;
            KeptExact++;
        }
        watch.Restart();
        var twin = new ArrayMesh { ResourceName = src.ResourceName };
        twin.SetMeta(LowPolyMaterials.OursMeta, true);
        for (int s = 0; s < sc; s++)
        {
            var a = arrays[s];
            var o = outs[s];
            if (o.Extra.Length > 0) Append(a, arrays, o.Extra, counts[s]);
            a[(int)Mesh.ArrayType.Index] = o.Indices.Length >= 3 ? o.Indices : new[] { 0, 0, 0 };   // an emptied surface stays (its index keeps the nodes' per-surface materials in place), drawn as one degenerate triangle
            TrianglesBefore += inputs[s].Indices.Length / 3;
            TrianglesAfter += o.Indices.Length / 3;
            ulong format = (ulong)src.SurfaceGetFormat(s);
            var flags = (Mesh.ArrayFormat)(format & (ulong)Mesh.ArrayFormat.FlagUse8BoneWeights);
            twin.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, a, null, null, flags);
            var mat = src.SurfaceGetMaterial(s);
            var surfaceMat = flat ? LowPolyMaterials.FlatFor(mat) ?? mat : mat;
            if (surfaceMat is not null) twin.SurfaceSetMaterial(s, surfaceMat);
            twin.SurfaceSetName(s, src.SurfaceGetName(s));
        }
        BuildMs += watch.Elapsed.TotalMilliseconds;
        return twin;
    }

    static int[] Sequence(int n) { var r = new int[n - n % 3]; for (int i = 0; i < r.Length; i++) r[i] = i; return r; }

    /// <summary>Appends borrowed vertices (all per-vertex arrays) to surface <paramref name="own"/>'s arrays <paramref name="a"/>.</summary>
    static void Append(Godot.Collections.Array a, Godot.Collections.Array[] all, (int Surface, int Vertex)[] extra, int ownCount)
    {
        for (int t = 0; t < (int)Mesh.ArrayType.Max; t++)
        {
            if (t == (int)Mesh.ArrayType.Index || a[t].VariantType == Variant.Type.Nil) continue;
            switch (a[t].VariantType)
            {
                case Variant.Type.PackedVector3Array:
                {
                    var list = new List<Vector3>(a[t].AsVector3Array());
                    foreach (var (s, v) in extra) list.Add(At(all[s][t].AsVector3Array(), v));
                    a[t] = list.ToArray();
                    break;
                }
                case Variant.Type.PackedVector2Array:
                {
                    var list = new List<Vector2>(a[t].AsVector2Array());
                    foreach (var (s, v) in extra) list.Add(At(all[s][t].AsVector2Array(), v));
                    a[t] = list.ToArray();
                    break;
                }
                case Variant.Type.PackedColorArray:
                {
                    var list = new List<Color>(a[t].AsColorArray());
                    foreach (var (s, v) in extra) list.Add(At(all[s][t].AsColorArray(), v));
                    a[t] = list.ToArray();
                    break;
                }
                case Variant.Type.PackedFloat32Array:
                {
                    var own = a[t].AsFloat32Array();
                    int stride = ownCount > 0 ? own.Length / ownCount : 0;
                    var list = new List<float>(own);
                    foreach (var (s, v) in extra) { var src = all[s][t].AsFloat32Array(); for (int k = 0; k < stride; k++) list.Add(v * stride + k < src.Length ? src[v * stride + k] : 0f); }
                    a[t] = list.ToArray();
                    break;
                }
                case Variant.Type.PackedInt32Array:
                {
                    var own = a[t].AsInt32Array();
                    int stride = ownCount > 0 ? own.Length / ownCount : 0;
                    var list = new List<int>(own);
                    foreach (var (s, v) in extra) { var src = all[s][t].AsInt32Array(); for (int k = 0; k < stride; k++) list.Add(v * stride + k < src.Length ? src[v * stride + k] : 0); }
                    a[t] = list.ToArray();
                    break;
                }
                case Variant.Type.PackedByteArray:
                {
                    var own = a[t].AsByteArray();
                    int stride = ownCount > 0 ? own.Length / ownCount : 0;
                    var list = new List<byte>(own);
                    foreach (var (s, v) in extra) { var src = all[s][t].AsByteArray(); for (int k = 0; k < stride; k++) list.Add(v * stride + k < src.Length ? src[v * stride + k] : (byte)0); }
                    a[t] = list.ToArray();
                    break;
                }
                default:
                    throw new InvalidOperationException($"vertex array {t} of type {a[t].VariantType} cannot be extended");
            }
        }
    }

    static T At<T>(T[] array, int i) where T : struct => i < array.Length ? array[i] : default;

    /// <summary>
    /// Godot's meshoptimizer through <see cref="ImporterMesh.GenerateLods"/> on the welded soup (smooth normals averaged per welded vertex); the coarsest level
    /// at or under <paramref name="target"/> indices, else the coarsest. Falls back to the soup itself when the importer changed the vertex array (its indices
    /// would not be ours).
    /// </summary>
    static int[] Importer(LowPolyJoin join, int target, bool skinned)
    {
        var p = join.Positions;
        var ix = join.Indices;
        var verts = new Vector3[p.Length];
        var normals = new Vector3[p.Length];
        for (int v = 0; v < p.Length; v++) verts[v] = new Vector3(p[v].X, p[v].Y, p[v].Z);
        for (int i = 0; i + 2 < ix.Length; i += 3)
        {
            var n = (verts[ix[i + 1]] - verts[ix[i]]).Cross(verts[ix[i + 2]] - verts[ix[i]]);
            normals[ix[i]] += n; normals[ix[i + 1]] += n; normals[ix[i + 2]] += n;
        }
        for (int v = 0; v < normals.Length; v++) normals[v] = normals[v].LengthSquared() > 1e-20f ? normals[v].Normalized() : Vector3.Up;
        var im = new ImporterMesh();
        var a = new Godot.Collections.Array();
        a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Vertex] = verts;
        a[(int)Mesh.ArrayType.Normal] = normals;
        a[(int)Mesh.ArrayType.Index] = ix;
        im.AddSurface(Mesh.PrimitiveType.Triangles, a);
        im.GenerateLods(60f, 60f, new Godot.Collections.Array());
        if (im.GetSurfaceArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length != verts.Length) return ix;
        int lods = im.GetSurfaceLodCount(0);
        var levels = new List<(int, float)>(lods);
        var indices = new int[lods][];
        for (int l = 0; l < lods; l++) { indices[l] = im.GetSurfaceLodIndices(0, l); levels.Add((indices[l].Length, im.GetSurfaceLodSize(0, l))); }   // the level's size: the simplifier's error in mesh units
        var bounds = new Aabb(verts.Length > 0 ? verts[0] : Vector3.Zero, Vector3.Zero);
        foreach (var v in verts) bounds = bounds.Expand(v);
        float maxError = LowPolyRules.MaxError(Mathf.Max(bounds.Size.X, Mathf.Max(bounds.Size.Y, bounds.Size.Z)), skinned);
        int pick = LowPolyRules.PickLevel(levels, target, maxError);
        if (Debug && _debugLines < 40 && ix.Length > 3000)
        {
            _debugLines++;
            var box = bounds;
            GD.Print($"low poly debug: {ix.Length / 3} triangles, box {box.Size.X:F1} x {box.Size.Y:F1} x {box.Size.Z:F1}, target {target / 3}; levels {string.Join(" ", levels.ConvertAll(l => $"{l.Item1 / 3}@{l.Item2:G3}"))}; pick {pick}");
        }
        if (pick < 0) { LimitedByError++; return ix; }
        if (indices[pick].Length > target) LimitedByError++;
        return indices[pick];
    }
}

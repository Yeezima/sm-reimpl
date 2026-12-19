using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using SmContent.Extras.LowPoly;
using Num = System.Numerics;

namespace SmClient.Extras.LowPoly;

/// <summary>
/// The low-poly look's meshes (lowpoly-mode-1213 B1): nodes share a twin per source <see cref="ArrayMesh"/> and effective surface treatment.
/// The surfaces are welded into one soup (<see cref="LowPolyJoin"/>: no cracks where material ranges meet), reduced by the protected simplifier with the
/// two-way shape check and its per-mesh fallback (<see cref="LowPolyReduce"/>, lowpoly-shapes-1218: open edges, corners and seams kept; a mesh whose result
/// strays from its source takes the next, higher target and in the end its exact triangles; vertex subset, so skin weights stay each vertex's own),
/// split back per surface and cached by a hash of the source (<see cref="LowPolyCache"/>, the private cache only). A mesh with blend shapes, an alpha cut-out
/// surface or too few triangles keeps its triangles and only gets flat materials. <see cref="Audit"/> runs the same decisions without the cache (<c>--low-poly-audit</c>).
/// </summary>
public static class LowPolyMeshes
{
    static readonly Dictionary<LowPolyMeshVariant, ArrayMesh?> Twins = new();
    static string? _folder;
    static string? _refusal;
    static bool _folderChecked;

    // the log's numbers since the last report
    public static long TrianglesBefore, TrianglesAfter;
    public static int Simplified, CacheHits, CacheWrites, KeptExact, Skipped, LimitedByError, Missed;

    /// <summary>lowpoly-shapes-1218: meshes that failed the shape check at the first target and took a later step (<see cref="Fallbacks"/>) or their exact triangles (<see cref="ExactFallbacks"/>).</summary>
    public static int Fallbacks, ExactFallbacks;

    const int FallbackLines = 30;
    static int _fallbackLines;
    public static double SimplifyMs, BuildMs;

    /// <summary>The game install (the cache may not lie inside it); set by the view before the first mesh.</summary>
    public static string? GameDir { get; set; }

    /// <summary>Test aid <c>--low-poly-debug</c>: the simplifier's levels of the larger meshes in the log.</summary>
    static readonly bool Debug = Array.IndexOf(OS.GetCmdlineUserArgs(), "--low-poly-debug") >= 0;
    static int _debugLines;

    /// <summary>What <see cref="Audit"/> found for one mesh.</summary>
    public readonly record struct AuditMesh(string Outcome, int Before, int After, int Step, bool Exact, string? Failure, LowPolyShapeResult? Check);

    /// <summary>Forgets the twins (a new map).</summary>
    public static void Clear() { Twins.Clear(); _fallbackLines = 0; }

    /// <summary>The cache folder, checked once (null when refused or unknown; the refusal is logged once).</summary>
    static string? Folder()
    {
        if (_folderChecked) return _folder;
        _folderChecked = true;
        string folder = LowPolyCache.FolderIn(SmContent.GameInstall.DataRoot);
        _refusal = LowPolyCache.Refusal(folder, GameDir);
        if (_refusal is not null) { GD.Print($"low poly: cache off ({_refusal})"); return null; }
        int old = LowPolyCache.RemoveOldVersions(folder);   // review 1, R12: earlier algorithm versions are misses for good
        if (old > 0) GD.Print($"low poly: removed {old} cache files of earlier versions");
        return _folder = folder;
    }

    /// <summary>
    /// The twin of <paramref name="source"/> (made once): simplified when <paramref name="simplify"/> and the mesh allows it, with flat materials when
    /// <paramref name="flat"/>. Null when nothing changes (no recognised material and nothing simplified) or the mesh cannot be read.
    /// </summary>
    /// <param name="overrides">The node's per-surface materials (a painted character piece carries its material there), or null.</param>
    public static ArrayMesh? TwinOf(ArrayMesh source, bool skinned, bool simplify, bool flat, Material?[]? overrides = null)
    {
        if (source.HasMeta(LowPolyMaterials.OursMeta)) return null;
        bool anyLit = false, cutOut = false;
        for (int s = 0; s < source.GetSurfaceCount(); s++)
        {
            var material = overrides is not null && s < overrides.Length ? overrides[s] ?? source.SurfaceGetMaterial(s) : source.SurfaceGetMaterial(s);
            anyLit |= LowPolyMaterials.Recognised(material);
            cutOut |= LowPolyMaterials.IsCutOut(material);
        }
        var key = new LowPolyMeshVariant(source.GetInstanceId(), skinned, simplify, flat, anyLit, cutOut);
        if (Twins.TryGetValue(key, out var done)) return done;
        ArrayMesh? twin = null;
        // Unshaded overrides, such as a stealth ghost, have a different key from the restored lit instance.
        try { if (anyLit) twin = Make(source, skinned, simplify, flat, cutOut); else Skipped++; }
        catch (Exception ex) { GD.Print($"low poly: mesh '{source.ResourceName}' left as it is ({ex.GetType().Name}: {ex.Message})"); }
        Twins[key] = twin;
        return twin;
    }

    /// <summary>The source's surfaces as the simplifier sees them (null: not a triangle mesh).</summary>
    static (Godot.Collections.Array[] Arrays, List<LowPolySurfaceIn> Inputs, List<int> Counts, int Triangles)? Read(ArrayMesh src)
    {
        int sc = src.GetSurfaceCount();
        if (sc == 0) return null;
        var arrays = new Godot.Collections.Array[sc];
        var inputs = new List<LowPolySurfaceIn>(sc);
        var counts = new List<int>(sc);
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
        }
        return (arrays, inputs, counts, triangles);
    }

    /// <summary>The welded soup reduced (<see cref="LowPolyReduce"/>), split back per surface; counts the steps and logs each fallback (the first ones).</summary>
    static (LowPolySurfaceOut[] Outs, LowPolyReduction Reduction) Reduce(string name, List<LowPolySurfaceIn> inputs, bool skinned)
    {
        var join = LowPolyJoin.Build(inputs);
        var red = LowPolyReduce.Run(join, skinned);
        int target = LowPolyRules.TargetIndices(join.Indices.Length, skinned);
        if (red.Step == 0 && red.Indices.Length > target) LimitedByError++;   // held above the target by its corners, edges and seams or the error cap
        if (Debug && _debugLines < 40 && join.Indices.Length > 3000)
        {
            _debugLines++;
            GD.Print($"low poly debug: '{name}' {join.Indices.Length / 3} triangles, target {target / 3}: step {red.Step}{(red.Exact ? " (exact)" : "")}, {red.Indices.Length / 3} triangles, {red.Tried} tried; check {red.Check?.ToString() ?? "none needed"}");
        }
        return (join.Split(red.Indices), red);
    }

    static void CountFallback(string name, LowPolyReduction red, bool skinned)
    {
        if (red.Step == 0) return;
        if (red.Exact) ExactFallbacks++; else Fallbacks++;
        if (_fallbackLines++ < FallbackLines)
            GD.Print($"low poly: mesh '{name}' {(skinned ? "(skinned) " : "")}failed the shape check at {red.Step} target{(red.Step == 1 ? "" : "s")}: {(red.Exact ? "exact triangles" : $"step {red.Step} ({LowPolyRules.StepRatios(skinned)[red.Step]:0.##} of its triangles)")} ({red.Check})");
    }

    static ArrayMesh? Make(ArrayMesh src, bool skinned, bool simplify, bool flat, bool cutOut)
    {
        if (Read(src) is not { } read) return null;
        var (arrays, inputs, counts, triangles) = read;
        int sc = arrays.Length;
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
            int cachedStep = 0;
            var cached = folder is null ? null : LowPolyCache.TryRead(folder, hash, counts, out cachedStep);
            if (cached is not null)
            {
                outs = cached; CacheHits++;
                if (cachedStep > 0) { if (cachedStep >= LowPolyRules.StepRatios(skinned).Length) ExactFallbacks++; else Fallbacks++; }
            }
            else
            {
                Missed++;
                var (fresh, red) = Reduce(src.ResourceName, inputs, skinned);
                outs = fresh;
                CountFallback(src.ResourceName, red, skinned);
                if (folder is not null && LowPolyCache.TryWrite(folder, hash, outs, red.Step)) CacheWrites++;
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
    /// The audit (<c>--low-poly-audit</c>, lowpoly-shapes-1218): what <see cref="TwinOf"/> would make of <paramref name="source"/>, worked out afresh (no cache
    /// read or written, no twin built): skipped, kept exact (flat only) or simplified with its fallback step; the split result is checked for valid indices. A
    /// thrown exception is a failure.
    /// </summary>
    public static AuditMesh Audit(ArrayMesh source, bool skinned, bool simplify, Material?[]? overrides = null)
    {
        try
        {
            if (source.HasMeta(LowPolyMaterials.OursMeta)) return new("ours", 0, 0, 0, false, null, null);
            bool anyLit = false, cutOut = false;
            for (int s = 0; s < source.GetSurfaceCount(); s++)
            {
                var material = overrides is not null && s < overrides.Length ? overrides[s] ?? source.SurfaceGetMaterial(s) : source.SurfaceGetMaterial(s);
                anyLit |= LowPolyMaterials.Recognised(material);
                cutOut |= LowPolyMaterials.IsCutOut(material);
            }
            if (!anyLit) return new("left", 0, 0, 0, false, null, null);
            if (Read(source) is not { } read) return new("left", 0, 0, 0, false, null, null);
            bool reduce = simplify && LowPolyRules.Simplifies(read.Triangles, cutOut, source.GetBlendShapeCount() > 0);
            if (!reduce) return new(source.GetBlendShapeCount() > 0 ? "left" : "exact", read.Triangles, read.Triangles, 0, false, null, null);
            var (outs, red) = Reduce(source.ResourceName, read.Inputs, skinned);
            int after = 0;
            for (int s = 0; s < outs.Length; s++)
            {
                int limit = read.Counts[s] + outs[s].Extra.Length;
                foreach (int i in outs[s].Indices) if ((uint)i >= (uint)limit) return new("simplified", read.Triangles, 0, red.Step, red.Exact, $"surface {s}: index {i} past its {limit} vertices", red.Check);
                after += outs[s].Indices.Length / 3;
            }
            string? failure = red.Check is { Pass: false } check && !red.Exact ? $"kept a result that failed the check ({check})" : null;
            return new("simplified", read.Triangles, after, red.Step, red.Exact, failure, red.Check);
        }
        catch (Exception ex)
        {
            return new("error", 0, 0, 0, false, $"{ex.GetType().Name}: {ex.Message}", null);
        }
    }
}

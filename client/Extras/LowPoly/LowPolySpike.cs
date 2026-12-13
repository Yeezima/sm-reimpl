using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using SmContent;

namespace SmClient;

/// <summary>
/// lowpoly-mode-1213 spike B0 (NEVER merged; pictures and feasibility only). <c>--lowpoly-spike 1|2|3</c> draws the three candidate strengths:
/// 1 = the data's own lowest LODs of map objects (textures and lighting as today); 2 = 1 + Godot's meshoptimizer simplification (welded positions,
/// vertex-subset indices) + flat colours (players flat in their paint colours) + reduced lighting and an effect allow-list; 3 = a blockout: vertex
/// clustering to about 5 % of the triangles, flat colours, no sky texture. <c>--lowpoly-perf</c> logs GPU time, primitives and draw calls per camera place
/// (<c>LOWPOLYSEG</c>). Simplified index buffers are written only under the private cache (<c>%LOCALAPPDATA%\sm-reimpl\cache\lowpoly</c>) to measure size.
/// </summary>
public static class LowPolySpike
{
    static readonly string[] Args = OS.GetCmdlineUserArgs();
    public static readonly int Tier = ReadTier();
    public static readonly bool Perf = Array.IndexOf(Args, "--lowpoly-perf") >= 0;
    /// <summary>Tier-2 simplifier: meshopt (SurfaceTool.GenerateLod, border locked), importer (ImporterMesh.GenerateLods, coarsest LOD at or above the target) or cluster.</summary>
    public static readonly string Algo = Array.IndexOf(Args, "--lowpoly-algo") is int ai && ai >= 0 && ai + 1 < Args.Length ? Args[ai + 1] : "importer";
    static float ArgF(string name, float d) => Array.IndexOf(Args, name) is int i && i >= 0 && i + 1 < Args.Length && float.TryParse(Args[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : d;
    static readonly float RatioMap = ArgF("--lowpoly-ratio", 0.20f), RatioSkinned = ArgF("--lowpoly-ratio-skinned", 0.35f), RatioBlock = ArgF("--lowpoly-ratio-blockout", 0.05f);
    static int ReadTier()
    {
        int i = Array.IndexOf(Args, "--lowpoly-spike");
        return i >= 0 && i + 1 < Args.Length && int.TryParse(Args[i + 1], out var t) ? Math.Clamp(t, 0, 3) : 0;
    }

    // ---- tier 1: the data's lowest LOD (map objects) ----

    /// <summary>The farthest LOD set of a definition: parts whose mask holds the highest LOD bit any part carries (-1 = all levels), then the worst-ranked member of each LOD-suffix family.</summary>
    public static IReadOnlyList<VisualPart> LowestLod(ObjectDefinition d)
    {
        int top = -1;
        foreach (var v in d.Visuals) if (v.LodLevel > 0) top = Math.Max(top, 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)v.LodLevel));
        var parts = d.Visuals.Where(v => v.LodLevel == -1 || top < 0 || ((v.LodLevel >> top) & 1) != 0).ToList();
        if (parts.Count == 0) parts = d.Visuals.ToList();
        var worst = new Dictionary<string, int>();
        foreach (var v in parts)
            if (ObjectDefinition.LodFamily(v.RefNode) is { } f) worst[f.Stem] = worst.TryGetValue(f.Stem, out var r) ? Math.Max(r, f.Rank) : f.Rank;
        return parts.Where(v => ObjectDefinition.LodFamily(v.RefNode) is not { } f || f.Rank == worst[f.Stem]).ToList();
    }

    public static long Tier1PartsBefore, Tier1PartsAfter;

    // ---- effects allow-list (tiers 2 and 3) ----

    static readonly string[] FxOff = { "smoke", "debris", "blood", "gore", "shell", "casing", "dust", "decal", "spark", "steam", "drip", "ember", "ash", "chunk", "rubble", "mist", "puff", "glow_eye", "eye" };
    public static readonly Dictionary<string, int> FxAllowedNames = new(), FxRefusedNames = new();

    /// <summary>Spike rule: ambient map effects off; names with a decorative keyword off; everything else (muzzle flashes, tracers, explosions, grenades, plasma, melta, flamer, jump thrust) kept.</summary>
    public static bool FxAllowed(string name, bool ambient)
    {
        if (Tier < 2) return true;
        string n = name.ToLowerInvariant();
        bool off = ambient || FxOff.Any(k => n.Contains(k, StringComparison.Ordinal));
        var d = off ? FxRefusedNames : FxAllowedNames;
        d[name] = d.GetValueOrDefault(name) + 1;
        return !off;
    }

    // ---- scene walk (tiers 2 and 3) ----

    static double _scanClock, _logClock;
    static readonly Dictionary<ulong, ArrayMesh?> _meshCache = new();
    static readonly Dictionary<ulong, Material> _matCache = new();
    static readonly Dictionary<ulong, Color> _texMean = new();
    static Shader? _flatShader;
    static long _trisBefore, _trisAfter, _meshesSimplified, _cacheBytes;
    static double _simplifyMs, _materialMs;
    static int _skinnedChecked, _skinnedBadIndex, _weldGroupsMixedWeights;
    static bool _probeDone;
    static string _map = "map";

    public static void SetMap(string map) => _map = map;

    /// <summary>Called every frame by the map view (spike hook).</summary>
    public static void Tick(Node any, double delta)
    {
        if (Tier == 0 && !Perf) return;
        if (!_probeDone) { _probeDone = true; Probe(); }
        if (Perf) PerfFrame(any);
        _countClock += delta;
        if ((_countClock > 15 && _counts == 0) || (_countClock > 45 && _counts == 1)) { _counts++; Count(any.GetTree().Root); }
        if (Tier < 2) return;
        _scanClock += delta;
        if (_scanClock < 0.5) return;
        _scanClock = 0;
        var root = any.GetTree().Root;
        Walk(root);
        _logClock += 0.5;
        if (_logClock >= 10) { _logClock = 0; Report(); }
    }

    static double _countClock; static int _counts;

    /// <summary>LOWPOLYTRIS: the scene's triangles over every instance (map MultiMeshes and other meshes), as built (not culled).</summary>
    static void Count(Node root)
    {
        long map = 0, other = 0; int mmCount = 0, miCount = 0;
        void Rec(Node n)
        {
            foreach (var c in n.GetChildren())
            {
                if (c is MultiMeshInstance3D mmi && mmi.Visible && mmi.Multimesh?.Mesh is Mesh m) { map += Tris(m) * (long)mmi.Multimesh.InstanceCount; mmCount++; }
                else if (c is MeshInstance3D mi && mi.Visible && mi.Mesh is Mesh m2) { other += Tris(m2); miCount++; }
                Rec(c);
            }
        }
        Rec(root);
        GD.Print($"LOWPOLYTRIS tier {Tier} map {_map} at {_countClock:F0} s: map multimeshes {mmCount} triangles {map}; other mesh instances {miCount} triangles {other}; tier-1 parts {Tier1PartsBefore} -> {Tier1PartsAfter}");
    }

    static long Tris(Mesh m)
    {
        long t = 0;
        if (m is ArrayMesh am) for (int s = 0; s < am.GetSurfaceCount(); s++) { int i = am.SurfaceGetArrayIndexLen(s); t += (i > 0 ? i : am.SurfaceGetArrayLen(s)) / 3; }
        return t;
    }

    static void Report()
    {
        GD.Print($"LOWPOLY tier {Tier} map {_map}: meshes simplified {_meshesSimplified}, triangles {_trisBefore} -> {_trisAfter} ({(_trisBefore > 0 ? 100.0 * _trisAfter / _trisBefore : 0):F1} %, per mesh, not per instance), "
                 + $"simplify {_simplifyMs:F0} ms, materials {_materialMs:F0} ms, cache bytes {_cacheBytes}, algo {(Tier >= 3 ? "blockout" : Algo)} (importer vertex arrays changed {_importerVertexChanged}), skinned surfaces checked {_skinnedChecked} (indices outside the vertex array {_skinnedBadIndex}, weld groups with differing weights {_weldGroupsMixedWeights})");
        GD.Print("LOWPOLYFX kept: " + string.Join(", ", FxAllowedNames.OrderByDescending(p => p.Value).Take(40).Select(p => $"{p.Key} x{p.Value}")));
        GD.Print("LOWPOLYFX off: " + string.Join(", ", FxRefusedNames.OrderByDescending(p => p.Value).Take(40).Select(p => $"{p.Key} x{p.Value}")));
    }

    static void Walk(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is CanvasItem) continue;   // 2D (HUD) untouched
            switch (child)
            {
                case MultiMeshInstance3D mmi when mmi.Multimesh?.Mesh is ArrayMesh am:
                    if (Flatten(am, null, out var replaced, isSkinned: false) && replaced is not null) mmi.Multimesh.Mesh = replaced;
                    break;
                case MeshInstance3D mi when mi.Mesh is ArrayMesh am2:
                    ProcessInstance(mi, am2);
                    break;
                case OmniLight3D or SpotLight3D:
                    ((Light3D)child).Visible = false;   // placed lamps and effect lights off
                    break;
                case DirectionalLight3D sun:
                    sun.ShadowEnabled = false;
                    break;
                case WorldEnvironment we when we.Environment is { } env:
                    Reduce(env);
                    break;
                case Camera3D cam when cam.Environment is { } cenv:
                    Reduce(cenv);
                    break;
            }
            Walk(child);
        }
    }

    static void Reduce(Godot.Environment env)
    {
        // Lighting extras off; the depth and volumetric fog stay (vision blockers: fairness, owner question B1).
        env.SsaoEnabled = false; env.SsilEnabled = false; env.SsrEnabled = false; env.GlowEnabled = false; env.SdfgiEnabled = false;
        if (Tier >= 3 && env.BackgroundMode == Godot.Environment.BGMode.Sky)
        {
            env.BackgroundMode = Godot.Environment.BGMode.Color;
            env.BackgroundColor = env.FogEnabled ? env.FogLightColor : new Color(0.45f, 0.47f, 0.5f);
        }
    }

    static void ProcessInstance(MeshInstance3D mi, ArrayMesh am)
    {
        int surfaces = am.GetSurfaceCount();
        if (!am.HasMeta("lowpoly_out"))
        {
            var overrides = new Material?[surfaces];
            for (int s = 0; s < surfaces; s++) overrides[s] = mi.GetSurfaceOverrideMaterial(s);
            if (!Flatten(am, overrides, out var replaced, mi.Skin is not null) || replaced is null) return;
            mi.Mesh = replaced;
            for (int s = 0; s < surfaces; s++) if (overrides[s] is { } o) mi.SetSurfaceOverrideMaterial(s, o);
        }
        for (int s = 0; s < mi.GetSurfaceOverrideMaterialCount(); s++)
            if (mi.GetSurfaceOverrideMaterial(s) is { } o && !o.HasMeta("lowpoly_out") && FlatFor(o) is { } f) mi.SetSurfaceOverrideMaterial(s, f);
        if (mi.MaterialOverride is { } mo && !mo.HasMeta("lowpoly_out") && FlatFor(mo) is { } fo) mi.MaterialOverride = fo;
        mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
    }

    /// <summary>Builds (once per source mesh) the simplified mesh with flat surface materials; false when the mesh has no material we recognise (effects, sky, HUD in 3D).</summary>
    static bool Flatten(ArrayMesh src, Material?[]? overrides, out ArrayMesh? result, bool isSkinned)
    {
        ulong key = src.GetInstanceId();
        if (_meshCache.TryGetValue(key, out result)) return result is not null;
        if (src.HasMeta("lowpoly_out")) { result = null; return false; }   // already one of ours
        int surfaces = src.GetSurfaceCount();
        bool any = false;
        for (int s = 0; s < surfaces; s++)
            if (Recognised(src.SurfaceGetMaterial(s)) || (overrides is not null && s < overrides.Length && Recognised(overrides[s]))) any = true;
        if (!any || src.GetBlendShapeCount() > 0) { _meshCache[key] = null; result = null; return false; }

        var watch = Stopwatch.StartNew();
        var outMesh = new ArrayMesh();
        outMesh.SetMeta("lowpoly_out", true);
        var bytes = new List<byte>();
        // Tier 3: one grid for the whole mesh (cells shared by its surfaces, so neighbouring material ranges pick the same corners).
        Aabb box = src.GetAabb();
        for (int s = 0; s < surfaces; s++)
        {
            var arrays = src.SurfaceGetArrays(s);
            var mat = src.SurfaceGetMaterial(s);
            var prim = src.SurfaceGetPrimitiveType(s);
            int[] idx = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? Array.Empty<int>() : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            int[] newIdx = idx;
            if (prim == Mesh.PrimitiveType.Triangles && idx.Length >= 3 * (Tier >= 3 ? 4 : 12))
            {
                float ratio = Tier >= 3 ? RatioBlock : isSkinned ? RatioSkinned : RatioMap;
                int target = Math.Max(3, (int)(idx.Length / 3 * ratio)) * 3;
                string algo = Tier >= 3 ? "blockout" : Algo;
                newIdx = algo switch
                {
                    "cluster" => Cluster(verts, idx, target, box),
                    "blockout" => Blockout(verts, arrays[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil ? null : arrays[(int)Mesh.ArrayType.Normal].AsVector3Array(), idx, target, box),
                    "meshopt" => MeshOpt(verts, idx, target),
                    _ => Importer(verts, arrays[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil ? null : arrays[(int)Mesh.ArrayType.Normal].AsVector3Array(), idx, target),
                };
                if (newIdx.Length < 3) newIdx = idx;
                if (isSkinned)
                {
                    _skinnedChecked++;
                    if (newIdx.Any(i => i < 0 || i >= verts.Length)) _skinnedBadIndex++;
                    _weldGroupsMixedWeights += MixedWeights(arrays, verts);
                }
            }
            _trisBefore += idx.Length / 3; _trisAfter += newIdx.Length / 3;
            arrays[(int)Mesh.ArrayType.Index] = newIdx;
            var buf = new byte[newIdx.Length * 4]; Buffer.BlockCopy(newIdx, 0, buf, 0, buf.Length); bytes.AddRange(buf);
            outMesh.AddSurfaceFromArrays(prim, arrays);
            var mw = Stopwatch.StartNew();
            outMesh.SurfaceSetMaterial(s, mat is not null && FlatFor(mat) is { } flat ? flat : mat!);
            _materialMs += mw.Elapsed.TotalMilliseconds;
        }
        _simplifyMs += watch.Elapsed.TotalMilliseconds;
        _meshesSimplified++;
        WriteCache(key, src.ResourceName, bytes);
        _meshCache[key] = outMesh;
        result = outMesh;
        return true;
    }

    static void WriteCache(ulong key, string name, List<byte> bytes)
    {
        try
        {
            string dir = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "cache", "lowpoly", _map, $"tier{Tier}");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"{key:x16}.bin"), bytes.ToArray());
            _cacheBytes += bytes.Count;
        }
        catch (Exception ex) { GD.Print($"LOWPOLY cache write failed: {ex.Message}"); }
    }

    /// <summary>Same-position vertices whose bones or weights differ (welding picks one of them: a skinning error where this is not zero).</summary>
    static int MixedWeights(Godot.Collections.Array arrays, Vector3[] verts)
    {
        if (arrays[(int)Mesh.ArrayType.Bones].VariantType == Variant.Type.Nil || arrays[(int)Mesh.ArrayType.Weights].VariantType == Variant.Type.Nil) return 0;
        var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        if (bones.Length != verts.Length * 4 || weights.Length != verts.Length * 4) return 0;
        var first = new Dictionary<Vector3, int>();
        int mixed = 0;
        for (int v = 0; v < verts.Length; v++)
        {
            if (!first.TryGetValue(verts[v], out var f)) { first[verts[v]] = v; continue; }
            for (int k = 0; k < 4; k++)
                if (bones[4 * v + k] != bones[4 * f + k] || Math.Abs(weights[4 * v + k] - weights[4 * f + k]) > 0.02f) { mixed++; break; }
        }
        return mixed;
    }

    static int[] Weld(Vector3[] verts, int[] idx)
    {
        var rep = new Dictionary<Vector3, int>();
        var map = new int[verts.Length];
        for (int v = 0; v < verts.Length; v++) { if (!rep.TryGetValue(verts[v], out var r)) rep[verts[v]] = r = v; map[v] = r; }
        var w = new int[idx.Length];
        for (int i = 0; i < idx.Length; i++) w[i] = map[idx[i]];
        return w;
    }

    /// <summary>Godot's meshoptimizer (SurfaceTool.GenerateLod) on the position-welded indices: every output index is an original vertex (the welded representative).</summary>
    static int[] MeshOpt(Vector3[] verts, int[] idx, int targetIndices)
    {
        var welded = Weld(verts, idx);
        var st = new SurfaceTool();
        var a = new Godot.Collections.Array(); a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Vertex] = verts;
        a[(int)Mesh.ArrayType.Index] = welded;
        st.CreateFromArrays(a);
        var lod = st.GenerateLod(1.0f, targetIndices);
        return lod.Length >= 3 ? lod : idx;
    }

    /// <summary>ImporterMesh.GenerateLods (Godot's import-time LOD generator, meshoptimizer inside) on the welded indices; the coarsest LOD with at least the target, else the coarsest. Indices refer to the vertex array given.</summary>
    static int[] Importer(Vector3[] verts, Vector3[]? normals, int[] idx, int targetIndices)
    {
        var welded = Weld(verts, idx);
        var im = new ImporterMesh();
        var a = new Godot.Collections.Array(); a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Vertex] = verts;
        if (normals is not null && normals.Length == verts.Length) a[(int)Mesh.ArrayType.Normal] = normals;
        a[(int)Mesh.ArrayType.Index] = welded;
        im.AddSurface(Mesh.PrimitiveType.Triangles, a);
        im.GenerateLods(60f, 60f, new Godot.Collections.Array());
        int n = im.GetSurfaceLodCount(0);
        if (im.GetSurfaceArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length != verts.Length) { _importerVertexChanged++; return idx; }
        int[] best = idx;
        for (int l = 0; l < n; l++)
        {
            var li = im.GetSurfaceLodIndices(0, l);
            if (li.Length < 3) continue;
            best = li;
            if (li.Length <= targetIndices) break;
        }
        return best;
    }
    static int _importerVertexChanged;

    /// <summary>Tier 3: the importer's coarsest LOD at the target, then grid clustering of what is left when it is still over 1.5 x the target (both keep original vertices).</summary>
    static int[] Blockout(Vector3[] verts, Vector3[]? normals, int[] idx, int targetIndices, Aabb box)
    {
        var a = Importer(verts, normals, idx, targetIndices);
        if (a.Length > targetIndices * 3 / 2) { var c = Cluster(verts, a, targetIndices, box); if (c.Length >= 3) a = c; }
        return a;
    }

    /// <summary>Vertex clustering on a grid (the cell's vertex nearest the cell mean represents it): reaches any target; every index is an original vertex.</summary>
    static int[] Cluster(Vector3[] verts, int[] idx, int targetIndices, Aabb box)
    {
        float ext = Math.Max(box.Size.X, Math.Max(box.Size.Y, box.Size.Z));
        if (ext <= 0) return idx;
        int[] best = idx;
        int lo = 1, hi = 256;
        while (lo <= hi)
        {
            int k = (lo + hi) / 2;
            var r = ClusterAt(verts, idx, ext / k, box.Position);
            if (r.Length <= targetIndices) { best = r; lo = k + 1; } else hi = k - 1;
        }
        if (best == idx) best = ClusterAt(verts, idx, ext, box.Position);
        return best.Length >= 3 ? best : idx;
    }

    static int[] ClusterAt(Vector3[] verts, int[] idx, float cell, Vector3 origin)
    {
        var used = new HashSet<int>(idx);
        var sum = new Dictionary<(int, int, int), (Vector3 S, int N)>();
        (int, int, int) Key(Vector3 p) => ((int)MathF.Floor((p.X - origin.X) / cell), (int)MathF.Floor((p.Y - origin.Y) / cell), (int)MathF.Floor((p.Z - origin.Z) / cell));
        foreach (var v in used) { var k = Key(verts[v]); var e = sum.GetValueOrDefault(k); sum[k] = (e.S + verts[v], e.N + 1); }
        var rep = new Dictionary<(int, int, int), (int V, float D)>();
        foreach (var v in used)
        {
            var k = Key(verts[v]); var m = sum[k].S / sum[k].N; float d = verts[v].DistanceSquaredTo(m);
            if (!rep.TryGetValue(k, out var e) || d < e.D) rep[k] = (v, d);
        }
        var seen = new HashSet<(int, int, int)>();
        var o = new List<int>(idx.Length / 4);
        for (int i = 0; i + 2 < idx.Length; i += 3)
        {
            int a = rep[Key(verts[idx[i]])].V, b = rep[Key(verts[idx[i + 1]])].V, c = rep[Key(verts[idx[i + 2]])].V;
            if (a == b || b == c || a == c) continue;
            var s = new[] { a, b, c }; Array.Sort(s);
            if (!seen.Add((s[0], s[1], s[2]))) continue;
            o.Add(a); o.Add(b); o.Add(c);
        }
        return o.ToArray();
    }

    // ---- flat materials ----

    static bool Recognised(Material? m) => m switch
    {
        StandardMaterial3D sm => sm.ShadingMode != BaseMaterial3D.ShadingModeEnum.Unshaded && sm.Transparency is BaseMaterial3D.TransparencyEnum.Disabled or BaseMaterial3D.TransparencyEnum.AlphaScissor or BaseMaterial3D.TransparencyEnum.AlphaHash or BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass,
        ShaderMaterial shm => shm.GetShaderParameter("albedo1").VariantType != Variant.Type.Nil || shm.GetShaderParameter("albedo_tex").VariantType != Variant.Type.Nil,
        _ => false,
    };

    static Material? FlatFor(Material m)
    {
        if (!Recognised(m)) return null;
        ulong key = m.GetInstanceId();
        if (_matCache.TryGetValue(key, out var done)) return done;
        _flatShader ??= new Shader { Code = FlatCode };
        var f = new ShaderMaterial { Shader = _flatShader };
        Color baseColour = new(0.5f, 0.5f, 0.5f);
        switch (m)
        {
            case StandardMaterial3D sm:
                baseColour = sm.AlbedoColor * (sm.AlbedoTexture is { } t ? Mean(t) : Colors.White);
                f.SetShaderParameter("use_vcol", sm.VertexColorUseAsAlbedo);
                if (sm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled && sm.AlbedoTexture is { } at) { f.SetShaderParameter("use_alpha", true); f.SetShaderParameter("alpha_tex", at); }
                if (sm.CullMode == BaseMaterial3D.CullModeEnum.Disabled) f.SetShaderParameter("two_sided", true);
                break;
            case ShaderMaterial shm:
                if (shm.GetShaderParameter("albedo1").Obj is Texture2D a1) baseColour = Mean(a1);
                else if (shm.GetShaderParameter("albedo_tex").Obj is Texture2D at2) baseColour = Mean(at2);
                if (shm.GetShaderParameter("use_tint").VariantType == Variant.Type.Bool && shm.GetShaderParameter("use_tint").AsBool()) f.SetShaderParameter("use_vcol", true);
                if (shm.GetShaderParameter("paint_mask").Obj is Texture2D mask)
                {
                    f.SetShaderParameter("use_mask", true);
                    f.SetShaderParameter("paint_mask", mask);
                    foreach (var p in new[] { "primary", "secondary", "tertiary" }) f.SetShaderParameter(p, shm.GetShaderParameter(p));
                }
                break;
        }
        baseColour.A = 1f;
        f.SetShaderParameter("base_colour", baseColour);
        f.SetMeta("lowpoly_out", true);
        _matCache[key] = f;
        _matCache[f.GetInstanceId()] = f;
        return f;
    }

    /// <summary>The texture's mean colour from a small mip (decompressed on the CPU once per texture).</summary>
    static Color Mean(Texture2D t)
    {
        ulong key = t.GetInstanceId();
        if (_texMean.TryGetValue(key, out var c)) return c;
        c = new Color(0.5f, 0.5f, 0.5f);
        try
        {
            var img = t.GetImage();
            if (img is not null && !img.IsEmpty())
            {
                img = (Image)img.Duplicate();
                if (img.IsCompressed()) img.Decompress();
                img.Convert(Image.Format.Rgba8);
                img.Resize(4, 4, Image.Interpolation.Bilinear);
                float r = 0, g = 0, b = 0; int n = 0;
                for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) { var p = img.GetPixel(x, y); r += p.R; g += p.G; b += p.B; n++; }
                c = new Color(r / n, g / n, b / n);
            }
        }
        catch (Exception ex) { GD.Print($"LOWPOLY mean colour failed: {ex.Message}"); }
        _texMean[key] = c;
        return c;
    }

    const string FlatCode = """
        shader_type spatial;
        render_mode diffuse_lambert, specular_disabled, cull_back;
        uniform vec3 base_colour : source_color = vec3(0.5);
        uniform bool use_vcol = false;
        uniform bool use_mask = false;
        uniform sampler2D paint_mask : filter_nearest, repeat_enable, hint_default_black;
        uniform vec3 primary : source_color = vec3(0.5);
        uniform vec3 secondary : source_color = vec3(0.5);
        uniform vec3 tertiary : source_color = vec3(0.5);
        uniform bool use_alpha = false;
        uniform sampler2D alpha_tex : filter_linear_mipmap, repeat_enable;
        uniform bool two_sided = false;
        void fragment() {
            vec3 c = base_colour;
            if (use_vcol) c *= COLOR.rgb;
            if (use_mask) {
                vec4 m = textureLod(paint_mask, UV, 3.0);
                if (m.r + m.g + m.b > 0.5) c = (m.r >= m.g && m.r >= m.b) ? primary : (m.g >= m.b ? secondary : tertiary);
            }
            ALBEDO = c;
            vec3 n = normalize(cross(dFdx(VERTEX), dFdy(VERTEX)));
            if (dot(n, VERTEX) > 0.0) n = -n;
            NORMAL = n;
            ROUGHNESS = 1.0;
            METALLIC = 0.0;
            if (use_alpha) { ALPHA = texture(alpha_tex, UV).a; ALPHA_SCISSOR_THRESHOLD = 0.5; }
        }
        """;

    // ---- feasibility probe ----

    /// <summary>Runs Godot's simplifiers on synthetic grids once (meshoptimizer present in this runtime?) and prints LOWPOLYPROBE lines.</summary>
    static void Probe()
    {
        try
        {
            int n = 64;
            var verts = new List<Vector3>(); var idx = new List<int>();
            for (int y = 0; y <= n; y++) for (int x = 0; x <= n; x++) verts.Add(new Vector3(x, y, MathF.Sin(x * 0.3f) * MathF.Cos(y * 0.2f) * 2f));
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { int a = y * (n + 1) + x; idx.AddRange(new[] { a, a + 1, a + n + 1, a + 1, a + n + 2, a + n + 1 }); }
            var w = Stopwatch.StartNew();
            var lod = MeshOpt(verts.ToArray(), idx.ToArray(), idx.Count / 10);
            GD.Print($"LOWPOLYPROBE SurfaceTool.GenerateLod: {idx.Count / 3} -> {lod.Length / 3} triangles ({w.Elapsed.TotalMilliseconds:F1} ms), max index {lod.DefaultIfEmpty(-1).Max()} of {verts.Count} vertices, meshoptimizer {(lod.Length < idx.Count ? "PRESENT" : "ABSENT or no reduction")}");
            // ImporterMesh.GenerateLods with a skinned grid (bones/weights): LOD indices must reference the original vertex array.
            var im = new ImporterMesh();
            var arr = new Godot.Collections.Array(); arr.Resize((int)Mesh.ArrayType.Max);
            arr[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
            arr[(int)Mesh.ArrayType.Normal] = verts.Select(_ => Vector3.Back).ToArray();
            arr[(int)Mesh.ArrayType.Bones] = verts.SelectMany(v => new[] { v.X < n / 2 ? 0 : 1, 0, 0, 0 }).ToArray();
            arr[(int)Mesh.ArrayType.Weights] = verts.SelectMany(_ => new[] { 1f, 0f, 0f, 0f }).ToArray();
            arr[(int)Mesh.ArrayType.Index] = idx.ToArray();
            im.AddSurface(Mesh.PrimitiveType.Triangles, arr);
            w.Restart();
            im.GenerateLods(25f, 60f, new Godot.Collections.Array());
            int lods = im.GetSurfaceLodCount(0);
            var sizes = Enumerable.Range(0, lods).Select(l => im.GetSurfaceLodIndices(0, l).Length / 3).ToList();
            int maxIdx = lods > 0 ? im.GetSurfaceLodIndices(0, lods - 1).Max() : -1;
            int vcount = im.GetSurfaceArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
            GD.Print($"LOWPOLYPROBE ImporterMesh.GenerateLods (skinned grid): {lods} LODs, triangles {string.Join(" / ", sizes)} of {idx.Count / 3} ({w.Elapsed.TotalMilliseconds:F1} ms); coarsest max index {maxIdx}, vertices after {vcount} (before {verts.Count})");
        }
        catch (Exception ex) { GD.Print($"LOWPOLYPROBE failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    // ---- perf ----

    static Vector3 _lastCam; static bool _measureOn; static int _seg, _segFrames; static double _segAge;
    static readonly List<double> _gpu = new(), _cpu = new(); static readonly List<long> _prims = new(), _draws = new();

    static void PerfFrame(Node any)
    {
        var vp = any.GetViewport();
        var rid = vp.GetViewportRid();
        if (!_measureOn) { RenderingServer.ViewportSetMeasureRenderTime(rid, true); _measureOn = true; }
        var cam = vp.GetCamera3D();
        if (cam is null) return;
        var p = cam.GlobalPosition;
        if (p.DistanceTo(_lastCam) > 2f) { FlushSeg(vp); _seg++; _segAge = 0; }
        _lastCam = p;
        _segAge += any.GetProcessDeltaTime();
        if (_segAge < 0.8) return;   // settle after a jump
        _gpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid));
        _cpu.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid));
        _prims.Add((long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame));
        _draws.Add((long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame));
    }

    static void FlushSeg(Viewport vp)
    {
        if (_gpu.Count > 5)
        {
            var g = _gpu.OrderBy(x => x).ToList();
            GD.Print($"LOWPOLYSEG tier {Tier} seg {_seg} frames {_gpu.Count} gpu_mean {_gpu.Average():F3} gpu_med {g[g.Count / 2]:F3} gpu_p95 {g[(int)(g.Count * 0.95)]:F3} cpu_mean {_cpu.Average():F3} prims {(long)_prims.Average()} draws {(long)_draws.Average()} size {vp.GetVisibleRect().Size.X}x{vp.GetVisibleRect().Size.Y} cam ({_lastCam.X:F1},{_lastCam.Y:F1},{_lastCam.Z:F1})");
        }
        _gpu.Clear(); _cpu.Clear(); _prims.Clear(); _draws.Clear();
    }
}

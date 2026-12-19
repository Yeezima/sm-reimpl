using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using SmContent.Extras.LowPoly;

namespace SmClient.Extras.LowPoly;

/// <summary>
/// lowpoly-mode-1213 B1: the low-poly look on a loaded map. Built by <c>NetworkView.LowPolyMapLooked</c> after the map's look and lighting; freed with the next
/// map or the view. At the start it queues the map's meshes and turns them into their twins (<see cref="LowPolyMeshes"/>) a few milliseconds a frame (a cached
/// map takes a few frames; an uncached one about a second of work spread over frames, the full meshes drawn meanwhile). Twice a second it walks the view for
/// what came later (characters, weapons, pickups, grenades): their meshes and painted materials get twins too; and it holds the lighting rules (shadows, SSAO,
/// SSIL, SSR, glow, SDFGI and volumetric fog off; placed lamps without shadows, faded out past <see cref="LowPolyRules.LampFadeBegin"/> m; level decals and
/// projector lights hidden). The depth fog stays. Every 10 s one log line with the numbers and the effects kept and dropped.
/// </summary>
public sealed partial class LowPolyRig : Node
{
    /// <summary>Milliseconds of mesh work a frame at most.</summary>
    const double FrameBudgetMs = 6.0;
    internal const string KeepAuthoredGeometryMeta = "sm_lowpoly_keep_authored_geometry";

    readonly Node _view;
    readonly Godot.Environment? _environment;
    readonly string _map;
    readonly Action<bool>? _tick;
    readonly Action _showFirstColdFrame;
    readonly LowPolyLoadingProgress _loadingProgress = new();
    readonly Queue<MultiMeshInstance3D> _pending = new();
    readonly HashSet<ulong> _queued = new();
    readonly Queue<MeshInstance3D> _instances = new();
    readonly HashSet<ulong> _instanceIds = new();
    readonly Stopwatch _since = Stopwatch.StartNew();
    double _walkClock = 1.0, _reportClock;
    bool _firstWalk = true;
    long _mapBefore, _mapAfter;
    double _walkMs, _firstWalkMs, _walkWorst;
    int _visited, _visitedLast;
    double _convertWorst;
    int _walks;

    /// <summary>The loading screen holds for the conversion (the view sets it): the frame budget is <see cref="HoldBudgetMs"/>.</summary>
    public bool Holding { get; set; }

    /// <summary>Milliseconds of mesh work a frame while the loading screen covers the view.</summary>
    const double HoldBudgetMs = 40.0;

    /// <summary>A mesh of this map was simplified afresh (not found in the cache): the first load of this map with LOW POLY on.</summary>
    bool BuiltUncached => LowPolyMeshes.CacheWrites > _writesAtStart || LowPolyMeshes.Missed > _missedAtStart;

    readonly int _writesAtStart = LowPolyMeshes.CacheWrites, _missedAtStart = LowPolyMeshes.Missed;

    /// <summary>The map's meshes are all converted (the first walk's queue is empty).</summary>
    public bool MapDone => _loadingProgress.MapDone;

    internal bool ShowLoadingCaption => _loadingProgress.ShowCaption;

    /// <param name="view">The networked view (the walk's root).</param>
    /// <param name="environment">The view's environment (the camera's or the world's).</param>
    /// <param name="tick">Called once a frame with whether the map is done (the perf probe's restart aid).</param>
    /// <param name="showFirstColdFrame">Updates the existing loading caption when the first cache miss is seen, before that frame is drawn.</param>
    public LowPolyRig(Node view, Godot.Environment? environment, string map, Action<bool>? tick, Action showFirstColdFrame)
    {
        Name = "LowPolyRig";
        _view = view;
        _environment = environment;
        _map = map;
        _tick = tick;
        _showFirstColdFrame = showFirstColdFrame;
    }

    public override void _Process(double delta)
    {
        _tick?.Invoke(MapDone);
        if (!LowPolyState.On) return;
        if ((_walkClock += delta) >= 0.5)
        {
            _walkClock = 0;
            var w = Stopwatch.StartNew();
            _visited = 0;
            Walk(_view);
            _visitedLast = _visited;
            ApplyEnvironment();
            if (_firstWalk) _firstWalkMs = w.Elapsed.TotalMilliseconds;
            else { _walkMs += w.Elapsed.TotalMilliseconds; _walks++; _walkWorst = Math.Max(_walkWorst, w.Elapsed.TotalMilliseconds); }
            _firstWalk = false;
        }
        var budget = Stopwatch.StartNew();
        double frameBudget = Holding ? HoldBudgetMs : FrameBudgetMs;
        while (_pending.Count > 0 && budget.Elapsed.TotalMilliseconds < frameBudget)
        {
            var mmi = _pending.Dequeue();
            if (GodotObject.IsInstanceValid(mmi)) Convert(mmi);
        }
        while (_instances.Count > 0 && budget.Elapsed.TotalMilliseconds < frameBudget)
        {
            var mi = _instances.Dequeue();
            if (!GodotObject.IsInstanceValid(mi)) continue;
            _instanceIds.Remove(mi.GetInstanceId());
            var c = Stopwatch.StartNew();
            ConvertInstance(mi);
            _convertWorst = Math.Max(_convertWorst, c.Elapsed.TotalMilliseconds);
        }
        bool wasDone = MapDone;
        if (_loadingProgress.FinishFrame(BuiltUncached, !_firstWalk && _pending.Count == 0)) _showFirstColdFrame();
        if (!wasDone && MapDone)
        {
            GD.Print($"low poly: map {_map} done in {_since.ElapsedMilliseconds} ms ({(BuiltUncached ? $"first build: {LowPolyMeshes.Missed - _missedAtStart} meshes simplified afresh" : "all from the cache")}{(Holding ? ", under the loading screen" : "")}): map triangles over every placement {_mapBefore} -> {_mapAfter}"
                     + $" ({(_mapBefore > 0 ? 100.0 * _mapAfter / _mapBefore : 0):F1} %); {Numbers()}");
        }
        if ((_reportClock += delta) >= 10.0)
        {
            _reportClock = 0;
            var (kept, dropped) = LowPolyState.TakeFxReport();
            GD.Print($"low poly: {Numbers()}; walk: first {_firstWalkMs:F1} ms, then {(_walks > 0 ? _walkMs / _walks : 0):F2} ms on average, worst {_walkWorst:F2} ms, {_visitedLast} nodes; slowest single mesh conversion {_convertWorst:F1} ms");
            if (LowPolyState.Has(LowPolyParts.Fx)) GD.Print($"low poly fx kept: {kept}\nlow poly fx dropped: {dropped}");
        }
    }

    static string Numbers() =>
        $"meshes simplified {LowPolyMeshes.Simplified} (cache hits {LowPolyMeshes.CacheHits}, written {LowPolyMeshes.CacheWrites}; held above the target by the error cap {LowPolyMeshes.LimitedByError}), kept exact {LowPolyMeshes.KeptExact}, left {LowPolyMeshes.Skipped}; "
        + $"triangles per mesh {LowPolyMeshes.TrianglesBefore} -> {LowPolyMeshes.TrianglesAfter} ({(LowPolyMeshes.TrianglesBefore > 0 ? 100.0 * LowPolyMeshes.TrianglesAfter / LowPolyMeshes.TrianglesBefore : 0):F1} %); "
        + $"simplify {LowPolyMeshes.SimplifyMs:F0} ms, build {LowPolyMeshes.BuildMs:F0} ms; flat materials {LowPolyMaterials.Made} (mean colours {LowPolyMaterials.MeanMs:F0} ms)";

    /// <summary>The map's own subtrees (pieces, look, lamps, collision, spawn shields): converted by the first walk, skipped by the later ones (they do not change).</summary>
    static readonly string[] StaticRoots = ["MapVisuals", "MapLook", "MapDecoration", "PlacedLights", "MapCollision", "SpawnShields"];

    static bool IsStatic(Node n)
    {
        if (n is MapView) return true;
        string name = n.Name;
        foreach (var r in StaticRoots) if (name.StartsWith(r, StringComparison.Ordinal)) return true;
        return false;
    }

    void Walk(Node node)
    {
        int count = node.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            var child = node.GetChild(i);
            _visited++;
            if (!_firstWalk && IsStatic(child)) continue;
            switch (child)
            {
                case CanvasItem: continue;                        // 2D: the HUD, menus, the blind white-out
                case FxPlayer: continue;                          // effects: the allow-list decides (FxPlayer.LowPoly.cs)
                case LowPolyRig: continue;
                case StaticBody3D: continue;                      // the ragdoll world's collision chunks: nothing drawn
                case MultiMeshInstance3D mmi:
                    if (!_queued.Contains(mmi.GetInstanceId()) && mmi.Multimesh?.Mesh is ArrayMesh am && !am.HasMeta(LowPolyMaterials.OursMeta) && !IsSky(mmi))
                    {
                        _queued.Add(mmi.GetInstanceId());
                        _pending.Enqueue(mmi);
                    }
                    break;
                case MeshInstance3D mi:
                    if (_instanceIds.Add(mi.GetInstanceId())) _instances.Enqueue(mi);   // converted under the frame budget (a new model's first meshes take tens of milliseconds)
                    break;
                case DirectionalLight3D sun:
                    if (LowPolyState.Has(LowPolyParts.Light) && sun.ShadowEnabled) sun.ShadowEnabled = false;
                    break;
                case Light3D lamp when lamp is OmniLight3D or SpotLight3D:
                    if (LowPolyState.Has(LowPolyParts.Light)) Lamp(lamp);
                    break;
                case FogVolume fog:
                    if (LowPolyState.Has(LowPolyParts.Light) && fog.Visible) fog.Visible = false;   // the volumetric ground smog (volumetric fog is off)
                    break;
                case WorldEnvironment we when we.Environment is { } env:
                    if (LowPolyState.Has(LowPolyParts.Light)) Reduce(env);
                    break;
                case Camera3D cam when cam.Environment is { } cenv:
                    if (LowPolyState.Has(LowPolyParts.Light)) Reduce(cenv);
                    break;
            }
            if (child is Node3D n3 && LowPolyState.Has(LowPolyParts.Fx) && (string)n3.Name is "MapDecals" or "MapOrthoLights") { if (n3.Visible) n3.Visible = false; continue; }   // level decals and projector lights
            Walk(child);
        }
    }

    /// <summary>The sky box: drawn round the camera with a huge box (MapView), never simplified or flattened.</summary>
    static bool IsSky(GeometryInstance3D g) => g.CustomAabb.Size.X > 1e5f;

    void Convert(MultiMeshInstance3D mmi)
    {
        if (mmi.Multimesh is not { Mesh: ArrayMesh am } mm) return;
        long before = Triangles(am) * mm.InstanceCount;
        bool simplify = LowPolyState.Has(LowPolyParts.Mesh) && !mmi.HasMeta(KeepAuthoredGeometryMeta);
        var twin = LowPolyMeshes.TwinOf(am, skinned: false, simplify, LowPolyState.Has(LowPolyParts.Flat));
        if (twin is not null) mm.Mesh = twin;
        if (!MapDone) { _mapBefore += before; _mapAfter += Triangles(twin ?? am) * mm.InstanceCount; }
        if (LowPolyState.Has(LowPolyParts.Light)) mmi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
    }

    static void ConvertInstance(MeshInstance3D mi)
    {
        if (IsSky(mi)) return;
        bool flat = LowPolyState.Has(LowPolyParts.Flat);
        if (mi.Mesh is ArrayMesh am && !am.HasMeta(LowPolyMaterials.OursMeta))
        {
            int surfaces = am.GetSurfaceCount();
            var overrides = new Material?[surfaces];
            for (int s = 0; s < surfaces; s++)
            {
                overrides[s] = mi.GetSurfaceOverrideMaterial(s);
                if (overrides[s]?.HasMeta(StealthGhost.MaterialMeta) == true) return;   // retry at the next walk after the original materials are restored
            }
            if (flat) PaintedFirst(mi, am, overrides);
            bool skinned = mi.Skin is not null || mi.GetParent() is Skeleton3D;
            if (LowPolyMeshes.TwinOf(am, skinned, LowPolyState.Has(LowPolyParts.Mesh), flat, overrides) is { } twin)
            {
                mi.Mesh = twin;
                for (int s = 0; s < surfaces; s++) if (overrides[s] is { } o) mi.SetSurfaceOverrideMaterial(s, o);   // the player's painted pieces: converted below
            }
        }
        if (flat)
        {
            int n = mi.GetSurfaceOverrideMaterialCount();
            for (int s = 0; s < n; s++)
                if (mi.GetSurfaceOverrideMaterial(s) is { } o && !o.HasMeta(LowPolyMaterials.OursMeta) && LowPolyMaterials.FlatFor(o) is { } f) mi.SetSurfaceOverrideMaterial(s, f);
            if (mi.MaterialOverride is { } mo && !mo.HasMeta(LowPolyMaterials.OursMeta) && LowPolyMaterials.FlatFor(mo) is { } fo) mi.MaterialOverride = fo;
            LowPolyPaintProbe.Log(mi);
        }
        if (LowPolyState.Has(LowPolyParts.Light) && mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;   // setters only on a change: each one is a rendering server call
    }

    /// <summary>
    /// The painted pieces' flat twins, made before the mesh's (review 1 R3): each with the share of its 16 x 16 sample the surface's UVs use
    /// (<see cref="LowPolyPaint.Coverage"/>), so a texture atlas's unused padding does not darken its unpainted colour. Once per material.
    /// </summary>
    static void PaintedFirst(MeshInstance3D mi, ArrayMesh am, Material?[] overrides)
    {
        for (int s = 0; s < overrides.Length; s++)
        {
            if (overrides[s] is not ShaderMaterial pm || !LowPolyMaterials.IsPainted(pm) || LowPolyMaterials.HasFlat(pm)) continue;
            float[]? coverage = null;
            try
            {
                var arrays = am.SurfaceGetArrays(s);
                var uv = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
                var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                if (uv.Length > 0)
                {
                    var flatUv = new float[uv.Length * 2];
                    for (int i = 0; i < uv.Length; i++) { flatUv[i * 2] = uv[i].X; flatUv[i * 2 + 1] = uv[i].Y; }
                    if (index.Length == 0) { index = new int[uv.Length]; for (int i = 0; i < index.Length; i++) index[i] = i; }
                    coverage = LowPolyPaint.Coverage(flatUv, index);
                }
            }
            catch (Exception ex) { GD.Print($"low poly: UV coverage failed: {ex.Message}"); }
            LowPolyMaterials.FlatFor(pm, coverage);
            if (LowPolyMaterials.DebugLog) GD.Print($"low poly debug: painted {mi.Name} #{s} primary {pm.GetShaderParameter("primary")} secondary {pm.GetShaderParameter("secondary")} tertiary {pm.GetShaderParameter("tertiary")}");
        }
    }

    static long Triangles(ArrayMesh m)
    {
        long t = 0;
        for (int s = 0; s < m.GetSurfaceCount(); s++) { int i = m.SurfaceGetArrayIndexLen(s); t += (i > 0 ? i : m.SurfaceGetArrayLen(s)) / 3; }
        return t;
    }

    /// <summary>A placed lamp: no shadows, full strength to <see cref="LowPolyRules.LampFadeBegin"/> m from the camera, off past the fade (Godot culls it there).</summary>
    static void Lamp(Light3D lamp)
    {
        string name = lamp.Name;
        if (name.StartsWith("FxLight", StringComparison.Ordinal)) return;   // the effects' pool: FxPlayer.LowPoly.cs keeps them dark
        if (lamp.ShadowEnabled) lamp.ShadowEnabled = false;
        if (lamp.LightVolumetricFogEnergy != 0f) lamp.LightVolumetricFogEnergy = 0f;
        if (!lamp.DistanceFadeEnabled || lamp.DistanceFadeBegin > LowPolyRules.LampFadeBegin)
        {
            lamp.DistanceFadeEnabled = true;
            lamp.DistanceFadeBegin = LowPolyRules.LampFadeBegin;
            lamp.DistanceFadeLength = LowPolyRules.LampFadeLength;
        }
    }

    void ApplyEnvironment()
    {
        if (!LowPolyState.Has(LowPolyParts.Light) || _environment is null) return;
        Reduce(_environment);
    }

    /// <summary>The screen-space and volumetric lighting off (the costliest passes; owner: "drop what costs most even if visibility changes"). The depth fog stays.</summary>
    static void Reduce(Godot.Environment env)
    {
        if (env.SsaoEnabled) env.SsaoEnabled = false;
        if (env.SsilEnabled) env.SsilEnabled = false;
        if (env.SsrEnabled) env.SsrEnabled = false;
        if (env.GlowEnabled) env.GlowEnabled = false;
        if (env.SdfgiEnabled) env.SdfgiEnabled = false;
        if (env.VolumetricFogEnabled) env.VolumetricFogEnabled = false;
    }
}

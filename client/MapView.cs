using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmContent;
using SmFormats.Dcm;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// M8: draws a multiplayer map with its original meshes and textures from <see cref="MapScene"/>. One Godot mesh
/// per distinct (mesh, block) used by a placed object's nearest LOD, one surface per material range, and one
/// <see cref="MultiMeshInstance3D"/> per mesh holding every placement. Lives in game space (Z up, metres): the parent
/// converts to Godot's Y up. Placements with a mirroring transform would get their own MultiMesh with reversed triangles
/// (assumption: Godot does not flip face culling per MultiMesh instance; no multiplayer map has a mirrored placement).
/// Parts the definition marks as not casting shadows get their own MultiMesh with shadows off.
/// perf-1221 P4: with batching on (the networked map load; <c>--old-map-batching</c> turns it off), the groups <see cref="MapBatching.Plan"/>
/// chooses are baked into one merged mesh per <see cref="MapBatching.CellSize"/> cell and shadow setting, one surface per material (<see cref="MapBatching"/>).
/// Materials follow <see cref="MapMaterials"/>: original diffuse, normal, specular and emissive maps, the vertex-blended
/// second layer, vertex tint and alpha cut-outs, with provisional roughness, specular and blend rules (**provisional
/// approximation**: the original shaders are not reproduced). The map's own lighting is applied by <see cref="MapLightingView"/>.
/// </summary>
public partial class MapView : Node3D
{
    /// <summary>Placements with at least one part drawn.</summary>
    public int Objects { get; private set; }
    /// <summary>Distinct (mesh, block) pairs drawn.</summary>
    public int Meshes { get; private set; }
    public int Instances { get; private set; }
    public int Surfaces { get; private set; }
    public int TexturedSurfaces { get; private set; }
    public int Mirrored { get; private set; }
    /// <summary>Static level decals built (<see cref="MapDecalView"/>).</summary>
    public int LevelDecals { get; private set; }
    /// <summary>Orthographic projector lights built (<see cref="MapOrthoLightView"/>).</summary>
    public int OrthoLights { get; private set; }

    /// <summary>Builds the materials (diffuse, normal, specular, emissive maps); its counters say how many used each.</summary>
    public MapMaterials Materials { get; } = new();
    readonly Dictionary<(string, bool), Material> _materials = new();
    StandardMaterial3D? _neutral;
    readonly List<(MultiMeshInstance3D Node, Vector3 Pivot, float DegreesPerSecond)> _spinners = new();   // classic-maps-fidelity round 2, fix 3: BezierCurve-turned fan blades
    double _spinClock;
    /// <summary>Spinning objects built (the ceiling fans' blades).</summary>
    public int Spinners => _spinners.Count;

    public override void _Process(double delta)
    {
        _spinClock += delta;
        if (MapDecor.MovingParts) foreach (var (material, su, sv) in Materials.Scrolling) material.Uv1Offset = new Vector3((float)((_spinClock * su) % 1.0), (float)((_spinClock * sv) % 1.0), 0f);
        if (_spinners.Count == 0) return;
        foreach (var (node, pivot, rate) in _spinners)
            node.Transform = new Transform3D(Basis.Identity, pivot) * new Transform3D(new Basis(Vector3.Back, Mathf.DegToRad((float)(_spinClock * rate) % 360f)), Vector3.Zero) * new Transform3D(Basis.Identity, -pivot);
    }

    bool _skyOnly;          // BuildLook (a custom map's original look): only the sky surfaces are drawn, never the source map's geometry
    float? _voidFloorZ;     // BuildLook: where the void floor goes (the custom map's lowest solid), as the source geometry is not drawn

    /// <summary>Builds the map's visuals under a new node. Problems are added to <paramref name="notes"/>; nothing throws for one bad part.</summary>
    /// <param name="batched">perf-1221 P4: bake the groups <see cref="MapBatching"/> allows into per-cell merged meshes (<see cref="Begin"/>); false draws every group instanced, as before.</param>
    public static MapView Build(MapScene scene, List<string> notes, bool batched = false)
    {
        var builder = Begin(scene, notes, batched);
        try { while (!builder.Step(double.PositiveInfinity)) { } }
        catch { builder.View.Free(); throw; }   // not in the tree yet: free it (and the meshes built so far) here
        return builder.View;
    }

    /// <summary>
    /// perf-1221 P4: the build of <see cref="Build"/> split into steps (<see cref="Builder.Step"/>), so the asynchronous map load spreads it over frames behind the loading screen
    /// (it held one frame for 0.6 to 1.1 s, perf-1221 P0). The result is the same view, built in the same order. The caller frees <see cref="Builder.View"/> if a step throws.
    /// </summary>
    public static Builder Begin(MapScene scene, List<string> notes, bool batched)
    {
        var view = new MapView { Name = "MapVisuals", _batched = batched };
        try { return new Builder(view, scene, notes); }
        catch { view.Free(); throw; }
    }

    /// <summary>
    /// Mapmaker (docs/mapmaker.md "Look in play"): the non-geometry look of <paramref name="source"/> for a custom map drawn with it: the sky, the void floor at <paramref name="voidFloorZ"/> (none when null), the level decals and
    /// the ortho lights, exactly as the Classic view builds them (the same code: <see cref="Builder"/>'s last steps); the source map's own geometry is not drawn (the custom map's pieces are the geometry).
    /// </summary>
    public static MapView BuildLook(MapScene source, float? voidFloorZ, List<string> notes)
    {
        var view = new MapView { Name = "MapLook", _skyOnly = true, _voidFloorZ = voidFloorZ };
        try { var builder = new Builder(view, source, notes); while (!builder.Step(double.PositiveInfinity)) { } }
        catch { view.Free(); throw; }
        return view;
    }

    /// <summary>The void floor of <paramref name="scene"/> (shared by the Classic view and a custom map's look); <paramref name="minZ"/> is the lowest drawn point (float.MaxValue: none).</summary>
    void AddVoidFloor(MapScene scene, float minZ)
    {
        if (MapDecor.HasVoidFloor(scene.Map) && minZ < float.MaxValue)
        {
            // maps-visual-qa: a dark unlit plane just under the lowest drawn geometry (see MapDecorLists.VoidFloorMaps); ours.
            AddChild(new MeshInstance3D
            {
                Name = "VoidFloor", Mesh = new QuadMesh { Size = new Vector2(6000f, 6000f) }, Position = new Vector3(0f, 0f, minZ - 1.5f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.012f, 0.010f, 0.009f), CullMode = BaseMaterial3D.CullModeEnum.Disabled },
            });
        }
    }

    void AddLevelDecals(MapScene scene, List<string> notes)
    {
        if (MapDecor.DrawsLevelDecals(scene.Map) && MapDecalView.Build(scene, notes) is { } decals) { AddChild(decals); LevelDecals = decals.Count; }
    }

    void AddOrthoLights(MapScene scene, List<string> notes)
    {
        if (MapDecor.DrawsOrthoLights(scene.Map) && MapOrthoLightView.Build(scene, notes) is { } ortho) { AddChild(ortho); OrthoLights = ortho.Count; }
    }

    bool _batched;
    /// <summary>perf-1221 P4: placements baked into the merged cell meshes (the rest are drawn instanced).</summary>
    public int Baked { get; private set; }
    /// <summary>perf-1221 P4: merged cell meshes built (one node per cell and shadow setting).</summary>
    public int BatchNodes { get; private set; }
    /// <summary>perf-1221 P4: surfaces of the merged cell meshes (one per material in a cell node).</summary>
    public int BatchSurfaces { get; private set; }

    /// <summary>One surface of a (mesh, block) as built from the file, before it becomes a Godot surface (instanced) or is baked into a cell (batched).</summary>
    sealed class SurfaceData
    {
        public required Vector3[] Vertices, Normals;
        public required float[] Tangents;
        public required Vector2[] Uv, Uv2;
        public required Color[] Colours;
        public required int[] Indices;
        public required Material Material;
    }

    /// <summary>A built (mesh, block): its surfaces, whether one is the sky box, its box, and the Godot mesh once the instanced path asks for it.</summary>
    sealed class MeshData
    {
        public required List<SurfaceData> Surfaces;
        public bool Sky;
        public Aabb Box;
        public ArrayMesh? Mesh;
    }

    /// <summary>One merged surface of a cell: the baked vertices of every surface with this material in the cell.</summary>
    sealed class BatchSurface
    {
        public readonly List<Vector3> Vertices = new(), Normals = new();
        public readonly List<float> Tangents = new();
        public readonly List<Vector2> Uv = new(), Uv2 = new();
        public readonly List<Color> Colours = new();
        public readonly List<int> Indices = new();
    }

    /// <summary>The merged surfaces of one cell and shadow setting, in the order their materials were first met.</summary>
    sealed class BatchCell
    {
        public readonly List<(Material Material, BatchSurface Surface)> Surfaces = new();
        public BatchSurface For(Material material)
        {
            foreach (var (m, s) in Surfaces) if (ReferenceEquals(m, material)) return s;
            var surface = new BatchSurface();
            Surfaces.Add((material, surface));
            return surface;
        }
    }

    /// <summary>
    /// The map view's build in steps. Each <see cref="Step"/> call does work until <c>budgetMs</c> has been used (at least one item): first the mesh of every (mesh, block,
    /// mirrored, shadows, spinning) group in the order <see cref="Build"/> always used, then (batched only) the plan of which groups are baked (<see cref="MapBatching.Plan"/>),
    /// then each group's node or its baked pieces in the same order, then (batched only) one merged mesh per cell, then the void floor, the level decals and the ortho lights,
    /// then the closing notes. <see cref="Build"/> runs every step at once.
    /// </summary>
    public sealed class Builder
    {
        public MapView View { get; }
        readonly MapScene _scene;
        readonly List<string> _notes;
        readonly List<((string Mesh, int Block, bool Mirrored, bool Shadows, int Spin) Key, List<(Transform3D Transform, Num.Matrix4x4 World, int Object)> Placements)> _groups;
        readonly Dictionary<(string, int, bool), MeshData?> _meshCache = new();
        readonly HashSet<(string, int)> _drawn = new();
        readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<int> _drawnObjects = new();
        readonly Dictionary<((int, int, int) Cell, bool Shadows), BatchCell> _cells = new();
        List<((int, int, int) Cell, bool Shadows)>? _cellOrder;
        readonly List<MeshData?> _data = new();
        bool[]? _plan;
        float _minZ = float.MaxValue;
        int _next, _emit, _cellNext, _stage;
        bool _done;

        internal Builder(MapView view, MapScene scene, List<string> notes)
        {
            View = view; _scene = scene; _notes = notes;
            _groups = view.Group(scene, notes);
        }

        /// <summary>Does the next items of the build until <paramref name="budgetMs"/> is used; true once the view is complete.</summary>
        public bool Step(double budgetMs)
        {
            if (_done) return true;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            bool Spent() => System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds >= budgetMs;
            while (true)
            {
                if (_next < _groups.Count)
                {
                    var (key, placements) = _groups[_next++];
                    _data.Add(View.PrepareGroup(_scene, _notes, key, placements, _meshCache, _drawn, _missing, _drawnObjects, ref _minZ));
                }
                else if (_plan is null) _plan = View.PlanBatches(_groups, _data);
                else if (_emit < _groups.Count)
                {
                    var (key, placements) = _groups[_emit];
                    if (_data[_emit] is { } data) View.EmitGroup(_scene, data, key, placements, _plan[_emit], _cells);
                    _emit++;
                }
                else if (_stage == 0)
                {
                    _cellOrder ??= _cells.Keys.OrderBy(k => k.Cell.Item1).ThenBy(k => k.Cell.Item2).ThenBy(k => k.Cell.Item3).ThenBy(k => k.Shadows).ToList();
                    if (_cellNext < _cellOrder.Count) { var k = _cellOrder[_cellNext++]; View.AddCell(k.Cell, k.Shadows, _cells[k]); _cells.Remove(k); }
                    else _stage = 1;
                }
                else if (_stage == 1) { View.AddVoidFloor(_scene, View._skyOnly ? View._voidFloorZ ?? float.MaxValue : _minZ); _stage = 2; }
                else if (_stage == 2) { View.AddLevelDecals(_scene, _notes); _stage = 3; }
                else if (_stage == 3) { View.AddOrthoLights(_scene, _notes); _stage = 4; }
                else
                {
                    View.CloseNotes(_notes, _drawn, _drawnObjects, _missing);
                    _done = true;
                    return true;
                }
                if (Spent()) return false;
            }
        }
    }

    /// <summary>Groups world transforms by (mesh, block, mirrored, casts shadows, spinning object), remembering which placements each group draws; in the order the groups are drawn.</summary>
    List<((string Mesh, int Block, bool Mirrored, bool Shadows, int Spin) Key, List<(Transform3D Transform, Num.Matrix4x4 World, int Object)> Placements)> Group(MapScene scene, List<string> notes)
    {
        Materials.NewMapRules = MapDecorLists.IsNewClassicMap(scene.Map);
        var groups = new Dictionary<(string Mesh, int Block, bool Mirrored, bool Shadows, int Spin), List<(Transform3D Transform, Num.Matrix4x4 World, int Object)>>();
        var decorHidden = MapDecor.Hidden(scene);   // fix/manufactorum-fluorescent: the olive boards and salmon fittings are not drawn
        if (decorHidden.Count > 0 && !_skyOnly) notes.Add($"{decorHidden.Count} placements of Manufactorum's wall stations and salmon fittings are not drawn (owner's requests 2026-11-04, 2026-11-07, 2026-11-14; --old-armoury-racks draws them)");
        int layerHidden = 0;
        for (int o = 0; o < scene.Objects.Count; o++)
        {
            if (decorHidden.Contains(o)) continue;
            var placed = scene.Objects[o];
            if (MapDecor.HiddenLayers.Count > 0 && MapDecor.HiddenLayers.Contains(placed.Layer)) { layerHidden++; continue; }   // pass 2 test aid (--hide-layer)
            if (!scene.TryGetDefinition(placed, out var definition)) continue;
            if (!MapDecor.MovingParts && scene.Spinning.ContainsKey(o)) continue;   // --no-moving-parts: the turned blades were not drawn before
            foreach (var part in scene.DrawnParts(definition, MapDecor.OldLodRule, MapDecorLists.KeepsUncoveredLodMembers(scene.Map, MapDecor.OldLodCover)))   // classic-maps-fidelity: one member per LOD-suffix family (--old-lod-rule: the old rule)
            {
                var world = part.NodeTransform * placed.Transform;
                bool mirrored = world.GetDeterminant() < 0f;
                var key = (part.MeshName.ToLowerInvariant(), part.MeshId, mirrored, part.CastShadows, scene.Spinning.ContainsKey(o) ? o : -1);   // a spinning object is a group of its own (its node turns)
                if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<(Transform3D, Num.Matrix4x4, int)>();
                list.Add((ToGodot(world), world, o));
            }
        }
        if (layerHidden > 0) notes.Add($"test aid --hide-layer: {layerHidden} placements of {string.Join(",", MapDecor.HiddenLayers)} not drawn");
        if (!MapDecor.OldLodRule && !_skyOnly) notes.Add("LOD rule: one member per LOD-suffix family is drawn (--old-lod-rule restores the earlier rule)");
        return groups.OrderBy(g => g.Key.Mesh, StringComparer.Ordinal).ThenBy(g => g.Key.Block).ThenBy(g => g.Key.Mirrored).ThenBy(g => g.Key.Shadows).ThenBy(g => g.Key.Spin)
            .Select(g => (g.Key, g.Value)).ToList();
    }

    /// <summary>The mesh of one group (built once per mesh block and mirroring) and its counters; null when nothing of it can be drawn.</summary>
    MeshData? PrepareGroup(MapScene scene, List<string> notes, (string Mesh, int Block, bool Mirrored, bool Shadows, int Spin) key, List<(Transform3D Transform, Num.Matrix4x4 World, int Object)> placements,
        Dictionary<(string, int, bool), MeshData?> meshCache, HashSet<(string, int)> drawn, HashSet<string> missing, HashSet<int> drawnObjects, ref float minZ)
    {
        var (meshName, block, mirrored, _, _) = key;
        if (!scene.Meshes.TryGetValue(meshName, out var dcm)) { missing.Add(meshName); return null; }
        if (block < 0 || block >= dcm.Blocks.Count)
        {
            notes.Add($"mesh '{meshName}' has no block {block} ({dcm.Blocks.Count} blocks); {placements.Count} placements not drawn");
            return null;
        }
        if (!meshCache.TryGetValue((meshName, block, mirrored), out var data))
            meshCache[(meshName, block, mirrored)] = data = BuildMesh(scene, meshName, dcm.Blocks[block], mirrored, countSurfaces: !drawn.Contains((meshName, block)), notes);
        if (data is null) return null;
        drawn.Add((meshName, block));
        foreach (var p in placements) drawnObjects.Add(p.Object);
        if (!_skyOnly) foreach (var p in placements) minZ = Mathf.Min(minZ, (p.Transform * data.Box).Position.Z);   // the lowest drawn point (game Z), for the void floor
        Instances += placements.Count;
        if (mirrored) Mirrored += placements.Count;
        return data;
    }

    /// <summary>
    /// Which groups are baked (<see cref="MapBatching.Plan"/>; none when batching is off). A group may be baked when it is not the sky (drawn round the camera), not a turning
    /// fan (its node moves), not mirrored, every surface is drawn by the opaque pipeline (an alpha-blended surface is sorted per node by distance, so it keeps its node) and
    /// every placement is a rotation with a uniform scale.
    /// </summary>
    bool[] PlanBatches(List<((string Mesh, int Block, bool Mirrored, bool Shadows, int Spin) Key, List<(Transform3D Transform, Num.Matrix4x4 World, int Object)> Placements)> groups, List<MeshData?> data)
    {
        if (!_batched || _skyOnly) return new bool[groups.Count];
        var ids = new Dictionary<Material, int>(ReferenceEqualityComparer.Instance);
        var plan = new List<MapBatching.Group>(groups.Count);
        for (int i = 0; i < groups.Count; i++)
        {
            var (key, placements) = groups[i];
            if (data[i] is not { } d) { plan.Add(new MapBatching.Group(false, [], [], key.Shadows)); continue; }
            var cells = MapBatching.Cells(placements.Select(p => p.World).ToList(), out bool rigid);
            bool eligible = rigid && !d.Sky && key.Spin < 0 && !key.Mirrored && d.Surfaces.All(s => Opaque(s.Material));
            var materials = d.Surfaces.Select(s => ids.TryGetValue(s.Material, out int id) ? id : ids[s.Material] = ids.Count).ToList();
            plan.Add(new MapBatching.Group(eligible, cells, materials, key.Shadows));
        }
        return MapBatching.Plan(plan);
    }

    /// <summary>One group's drawing: its pieces baked into their cells, or one <see cref="MultiMeshInstance3D"/> for all its placements as always.</summary>
    void EmitGroup(MapScene scene, MeshData data, (string Mesh, int Block, bool Mirrored, bool Shadows, int Spin) key, List<(Transform3D Transform, Num.Matrix4x4 World, int Object)> placements,
        bool baked, Dictionary<((int, int, int) Cell, bool Shadows), BatchCell> cells)
    {
        var (meshName, block, mirrored, shadows, spinObject) = key;
        if (baked)
        {
            foreach (var (transform, world, _) in placements)
            {
                var cell = MapBatching.CellOf(world);
                var batch = cells.TryGetValue((cell, shadows), out var c) ? c : cells[(cell, shadows)] = new BatchCell();
                foreach (var surface in data.Surfaces) Bake(batch.For(surface.Material), surface, transform);
            }
            Baked += placements.Count;
            return;
        }
        var mesh = data.Mesh ??= ToArrayMesh(data);
        var multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = mesh,
            InstanceCount = placements.Count,
        };
        for (int i = 0; i < placements.Count; i++) multimesh.SetInstanceTransform(i, placements[i].Transform);
        var instance = new MultiMeshInstance3D
        {
            Name = $"{meshName}_{block}{(mirrored ? "_mirrored" : "")}{(shadows ? "" : "_noshadow")}", Multimesh = multimesh,
            CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        };
        if (data.Sky) { instance.CustomAabb = new Aabb(new Vector3(-1e6f, -1e6f, -1e6f), new Vector3(2e6f, 2e6f, 2e6f)); instance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off; }
        ExtrasConfigureMapMesh(instance, scene.Map, meshName, block);   // EXTRAS-HOOK: low-poly can retain a specific authored block using its original source identity
        AddChild(instance);
        if (spinObject >= 0)
        {
            var at = scene.Objects[spinObject].Transform.Translation;
            _spinners.Add((instance, new Vector3(at.X, at.Y, at.Z), scene.Spinning[spinObject]));
        }
    }

    static bool Opaque(Material material) => material switch
    {
        BaseMaterial3D b => b.Transparency is BaseMaterial3D.TransparencyEnum.Disabled or BaseMaterial3D.TransparencyEnum.AlphaScissor,
        ShaderMaterial => true,   // the two-layer shader (MapMaterials.LayeredShader): opaque or an alpha cut-out, never blended
        _ => false,
    };

    /// <summary>
    /// Appends <paramref name="surface"/> moved by <paramref name="t"/> to <paramref name="into"/>: positions by the whole transform, normals and tangents by its basis without
    /// renormalising (what the vertex shader did per instance; the renderer normalises later either way), the tangent's handedness, UVs and colours as they are.
    /// </summary>
    static void Bake(BatchSurface into, SurfaceData surface, Transform3D t)
    {
        int first = into.Vertices.Count;
        var basis = t.Basis;
        for (int v = 0; v < surface.Vertices.Length; v++)
        {
            into.Vertices.Add(t * surface.Vertices[v]);
            into.Normals.Add(basis * surface.Normals[v]);
            var tangent = basis * new Vector3(surface.Tangents[4 * v], surface.Tangents[4 * v + 1], surface.Tangents[4 * v + 2]);
            into.Tangents.Add(tangent.X); into.Tangents.Add(tangent.Y); into.Tangents.Add(tangent.Z); into.Tangents.Add(surface.Tangents[4 * v + 3]);
        }
        into.Uv.AddRange(surface.Uv);
        into.Uv2.AddRange(surface.Uv2);
        into.Colours.AddRange(surface.Colours);
        foreach (int i in surface.Indices) into.Indices.Add(first + i);
    }

    /// <summary>One cell's merged mesh: a node with one surface per material, the cell's shadow setting, the identity transform (the vertices are already in place).</summary>
    void AddCell((int X, int Y, int Z) cell, bool shadows, BatchCell batch)
    {
        var mesh = new ArrayMesh();
        foreach (var (material, s) in batch.Surfaces)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = s.Vertices.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = s.Normals.ToArray();
            arrays[(int)Mesh.ArrayType.Tangent] = s.Tangents.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = s.Uv.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV2] = s.Uv2.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = s.Colours.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = s.Indices.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
            BatchSurfaces++;
        }
        AddChild(new MeshInstance3D
        {
            Name = $"Batch_{cell.X}_{cell.Y}_{cell.Z}{(shadows ? "" : "_noshadow")}", Mesh = mesh,
            CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
        });
        BatchNodes++;
    }

    void CloseNotes(List<string> notes, HashSet<(string, int)> drawn, HashSet<int> drawnObjects, HashSet<string> missing)
    {
        if (Materials.Scrolling.Count > 0) notes.Add($"{Materials.Scrolling.Count} scrolling materials (ScrollSpeedU/V of the data; provisional approximation)");
        if (_spinners.Count > 0) notes.Add($"{_spinners.Count} fan blades turned by their BezierCurve (provisional approximation)");
        if (_batched && !_skyOnly) notes.Add($"draw batching: {Baked} of {Instances} placements baked into {BatchNodes} cell meshes ({BatchSurfaces} surfaces, {MapBatching.CellSize:0} m cells); the rest instanced (--old-map-batching draws all instanced)");
        Meshes = drawn.Count;
        Objects = drawnObjects.Count;
        foreach (var m in missing.Order(StringComparer.Ordinal)) notes.Add($"mesh '{m}' not loaded; its placements are not drawn");
    }

    partial void ExtrasConfigureMapMesh(MultiMeshInstance3D instance, string sourceMap, string meshName, int block);

    /// <summary>The Godot mesh of a built (mesh, block) for the instanced path: one surface per <see cref="SurfaceData"/>, in order, with its material.</summary>
    static ArrayMesh ToArrayMesh(MeshData data)
    {
        var mesh = new ArrayMesh();
        foreach (var s in data.Surfaces)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = s.Vertices;
            arrays[(int)Mesh.ArrayType.Normal] = s.Normals;
            arrays[(int)Mesh.ArrayType.Tangent] = s.Tangents;
            arrays[(int)Mesh.ArrayType.TexUV] = s.Uv;
            arrays[(int)Mesh.ArrayType.TexUV2] = s.Uv2;
            arrays[(int)Mesh.ArrayType.Color] = s.Colours;
            arrays[(int)Mesh.ArrayType.Index] = s.Indices;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, s.Material);
        }
        return mesh;
    }

    /// <summary>
    /// One surface per material range, each with only the vertices it uses (indices are rebased). Triangles stay
    /// clockwise from the front as in the files, which is Godot's front face; <paramref name="mirrored"/> reverses them.
    /// </summary>
    MeshData? BuildMesh(MapScene scene, string meshName, DcmBlock block, bool mirrored, bool countSurfaces, List<string> notes)
    {
        var surfaces = new List<SurfaceData>();
        bool hasSky = false;
        Vector3 lo = default, hi = default;
        int vertexCount = block.Positions.Length;
        foreach (var range in block.Materials)
        {
            if (MapDecor.HidesSurface(scene.Map, meshName, range.Name)) continue;
            // classic-maps-all: the engine's sky boxes (seq_NN_sky; shader sky_ycocg_bloomcontrol, YCoCg textures, no DiffuseMap) are drawn by the engine around the camera. Read as map geometry they
            // got the grey placeholder and stood in the level as big flat lit boxes (tan sides, violet top on Shattered Bridge). Not drawn on the new maps (never on Manufactorum, whose drawing stays as it was: MapDecorLists.SkipsSkyBoxes); the lighting's sky shows (MapLightingView).
            bool isSky = false;
            if (MapDecor.SkipsSkyBoxes(scene.Map) && scene.Materials.TryGetValue(range.Name, out var skyMaterial) && MapDecorLists.IsSkyShader(skyMaterial.ShaderName))
            {
                // maps-visual-qa: drawn as a sky around the camera from its YCoCg texture (MapSky) unless --no-sky-textures or the texture does not decode; else not drawn at all.
                if (!MapDecor.DrawsSkyTextures(scene.Map)) continue;
                isSky = true;
            }
            if (_skyOnly && !isSky) continue;   // BuildLook: the sky only
            int count = range.IndexCount - range.IndexCount % 3;
            if (count < 3 || range.StartIndex < 0 || range.StartIndex + count > block.Indices.Length) continue;
            // Vertex window of this range; fall back to the whole block if an index falls outside the declared window.
            int first = range.FirstVertex, last = range.FirstVertex + range.VertexCount;
            for (int i = range.StartIndex; i < range.StartIndex + count; i++)
            {
                int index = block.Indices[i];
                if (index < first || index >= last) { first = 0; last = vertexCount; break; }
            }
            if (first < 0 || last > vertexCount || last <= first) continue;
            int n = last - first;
            var vertices = new Vector3[n];
            var normals = new Vector3[n];
            var tangents = new float[4 * n];
            var uv = new Vector2[n];
            var uv2 = new Vector2[n];
            var colours = new Color[n];
            for (int v = 0; v < n; v++)
            {
                // The DCM vertex colour u32: bytes B, G, R, A (D3DCOLOR order; the alpha byte is the layer blend weight of two-layer materials).
                var c4 = VertexColour.Unpack(block.Colors.Length == vertexCount ? block.Colors[first + v] : VertexColour.None);
                colours[v] = new Color(c4.X, c4.Y, c4.Z, c4.W);
                var p = block.Positions[first + v];
                vertices[v] = new Vector3(p.X, p.Y, p.Z);
                if (block.Normals.Length == vertexCount) { var q = block.Normals[first + v]; normals[v] = new Vector3(q.X, q.Y, q.Z); }
                if (block.Tangents.Length == vertexCount)
                {
                    var t = block.Tangents[first + v];
                    (tangents[4 * v], tangents[4 * v + 1], tangents[4 * v + 2], tangents[4 * v + 3]) = (t.X, t.Y, t.Z, t.W);
                }
                if (block.Uv0.Length == vertexCount) uv[v] = new Vector2(block.Uv0[first + v].X, block.Uv0[first + v].Y);
                if (block.Uv1.Length == vertexCount) uv2[v] = new Vector2(block.Uv1[first + v].X, block.Uv1[first + v].Y);
            }
            // maps-visual-qa: shaders named diffuv1_* map their base maps through the second UV set (MapDecorLists.UsesSecondUvSet); --old-uv-sets restores the first-set reading.
            if (!MapDecor.OldUvSets && MapDecorLists.IsNewClassicMap(scene.Map) && block.Uv1.Length == vertexCount && scene.Materials.TryGetValue(range.Name, out var uvMaterial) && MapDecorLists.UsesSecondUvSet(uvMaterial.ShaderName)) uv = (Vector2[])uv2.Clone();
            var indices = new int[count];
            for (int i = 0; i < count; i += 3)
            {
                int a = block.Indices[range.StartIndex + i] - first, b = block.Indices[range.StartIndex + i + 1] - first, c = block.Indices[range.StartIndex + i + 2] - first;
                (indices[i], indices[i + 1], indices[i + 2]) = mirrored ? (a, c, b) : (a, b, c);
            }
            Material? skyDrawn = null;
            if (isSky)
            {
                skyDrawn = SkyMaterialFor(scene, range.Name, vertices);
                if (skyDrawn is null) continue;   // no texture: the surface is not drawn at all (never the lit grey placeholder in the level)
                hasSky = true;
            }
            var (material, textured) = skyDrawn is not null ? (skyDrawn, true) : MaterialFor(scene, range.Name, notes, block.Tangents.Length == vertexCount && block.Normals.Length == vertexCount);
            // The surface's box from the positions it holds (what Godot computes for the surface's AABB).
            for (int v = 0; v < n; v++)
            {
                if (surfaces.Count == 0 && v == 0) lo = hi = vertices[0];
                else { lo = lo.Min(vertices[v]); hi = hi.Max(vertices[v]); }
            }
            surfaces.Add(new SurfaceData { Vertices = vertices, Normals = normals, Tangents = tangents, Uv = uv, Uv2 = uv2, Colours = colours, Indices = indices, Material = material });
            if (countSurfaces) { Surfaces++; if (textured) TexturedSurfaces++; }
        }
        if (surfaces.Count == 0) { if (!_skyOnly) notes.Add($"mesh '{meshName}': no drawable range"); return null; }
        return new MeshData { Surfaces = surfaces, Sky = hasSky, Box = new Aabb(lo, hi - lo) };   // a sky-box mesh is drawn round the camera, so never frustum-culled by its world box (EmitGroup)
    }

    /// <summary>The sky-box surface's material (<see cref="MapSky"/>: the box's own centre as the draw centre); null when its texture is missing or does not decode.</summary>
    Material? SkyMaterialFor(MapScene scene, string materialName, Vector3[] vertices)
    {
        Vector3 lo = vertices[0], hi = vertices[0];
        foreach (var v in vertices) { lo = lo.Min(v); hi = hi.Max(v); }
        return scene.Materials.TryGetValue(materialName, out var bmat) ? MapSky.Build(bmat, scene.Textures, (lo + hi) / 2f) : null;
    }

    /// <param name="tangents">The block has normals and tangents for every vertex; without them a normal map would shade wrongly, so it is left off.</param>
    (Material Material, bool Textured) MaterialFor(MapScene scene, string materialName, List<string> notes, bool tangents)
    {
        var key = (materialName.ToLowerInvariant(), tangents);
        if (_materials.TryGetValue(key, out var cached)) return (cached, cached != _neutral);
        Material? built = scene.Materials.TryGetValue(materialName, out var bmat)
            ? Materials.Build(bmat, scene.Textures, notes, vertexColours: true, normalMaps: tangents) : null;
        // Untextured surfaces (no material, no DiffuseMap, or texture missing): a neutral placeholder grey.
        Material material = built ?? (_neutral ??= new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.55f, 0.55f) });
        _materials[key] = material;
        return (material, built is not null);
    }

    /// <summary>System.Numerics matrices are row-vector (p' = p·M): rows 1–3 are the images of the axes, row 4 the translation.</summary>
    static Transform3D ToGodot(Num.Matrix4x4 m) => new(
        new Basis(new Vector3(m.M11, m.M12, m.M13), new Vector3(m.M21, m.M22, m.M23), new Vector3(m.M31, m.M32, m.M33)),
        new Vector3(m.M41, m.M42, m.M43));
}

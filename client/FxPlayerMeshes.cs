using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmContent;

namespace SmClient;

/// <summary>
/// M25b: the one effect mesh the weapons use, the ejected shell casing (<c>shell_casing</c> in <c>master_fx.oppc</c>, with its original diffuse texture):
/// a pool of mesh instances placed by the effects' <c>FXMeshDescription</c> elements each frame. Other effect meshes (chunk debris from another package) are not drawn.
/// </summary>
public sealed partial class FxPlayer
{
    const int MaxCasings = 24;
    /// <summary>The ejected casing falls this many times faster than its particle's data gravity (ours; the owner found casings too floaty).</summary>
    public const float CasingGravityScale = 2.5f;
    ArrayMesh? _casing;
    float _casingUnit = 1f;
    readonly MeshInstance3D[] _casingNodes = new MeshInstance3D[MaxCasings];
    int _casingsUsed;
    public string MeshStatus { get; private set; } = "none";

    /// <summary>Reads the casing model from the effects package: inflates the package up to it (seconds on a busy machine), so a frame loop gives it to <see cref="Initialize"/> instead.</summary>
    public static StaticModel ReadCasing(string gameDir, List<string> notes) =>
        StaticModel.Load(global::System.IO.Path.Combine(gameDir, FxLibrary.Package), "shell_casing", notes);

    void LoadCasing(string gameDir, StaticModel? preloaded, string? preloadError)
    {
        var notes = new List<string>();
        try
        {
            if (preloadError is not null) { MeshStatus = "casing mesh not loaded: " + preloadError; return; }
            var model = preloaded ?? ReadCasing(gameDir, notes);
            var mesh = new ArrayMesh();
            var textures = new Dictionary<string, Texture2D?>(StringComparer.OrdinalIgnoreCase);
            Aabb? bounds = null;
            foreach (var surface in model.Surfaces)
            {
                var block = model.Mesh.Blocks[surface.BlockIndex];
                if (block.Positions.Length == 0 || surface.Range.IndexCount < 3) continue;
                var arrays = ModelViewer.BlockArrays(block);
                var indices = new int[surface.Range.IndexCount - surface.Range.IndexCount % 3];
                for (int i = 0; i < indices.Length; i++) indices[i] = block.Indices[surface.Range.StartIndex + i];
                arrays[(int)Mesh.ArrayType.Index] = indices;
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, ModelViewer.MaterialFor(surface, textures, notes));
                foreach (var p in arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array()) bounds = bounds is { } b ? b.Expand(p) : new Aabb(p, Vector3.Zero);
            }
            if (mesh.GetSurfaceCount() == 0 || bounds is not { } box) { MeshStatus = "casing mesh empty"; return; }
            // The mesh's unit is not documented: a casing is a few centimetres, so a model longer than half a metre is taken to be in centimetres.
            float extent = MathF.Max(box.Size.X, MathF.Max(box.Size.Y, box.Size.Z));
            _casingUnit = extent > 0.5f ? 0.01f : 1f;
            _casing = mesh;
            for (int i = 0; i < MaxCasings; i++)
            {
                _casingNodes[i] = new MeshInstance3D { Name = "Casing" + i, Mesh = mesh, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = FxBatch.FxRenderLayer };
                AddChild(_casingNodes[i]);
            }
            MeshStatus = $"shell casing mesh {extent:F2} long (read as {(extent > 0.5f ? "centimetres" : "metres")})";
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            MeshStatus = "casing mesh not loaded: " + ex.Message;
        }
    }

    void DrawMesh(FxEffect e, CMesh n, in Ctx c, double age, uint seed)
    {
        if (_casing is null || !n.Mesh.Equals("shell_casing", StringComparison.OrdinalIgnoreCase) || _casingsUsed >= MaxCasings) return;
        if (!LeafTime(n, age, seed, out float t, out float dur)) return;
        float scale = c.S * At(n.Scale, t, 1f) * _casingUnit;
        if (scale <= 1e-5f) return;
        // Tumbling about a random axis while it flies (rad/s: ours).
        var axis = new Vector3(R(seed, 21) - 0.5f, R(seed, 22) - 0.5f, R(seed, 23) - 0.5f);
        axis = axis.LengthSquared() < 1e-4f ? Vector3.Right : axis.Normalized();
        var basis = c.B * new Basis(axis, R(seed, 24) * MathF.Tau + (float)age * (6f + 10f * R(seed, 25))) * Basis.FromScale(Vector3.One * scale);
        // The owner (2026-11-01): spent casings "should fall to the ground faster. they are far too floaty": the casing alone falls with its particle's
        // gravity times CasingGravityScale (ours); the smoke and sparks of the same spray keep the data's gravity.
        var pos = c.InParticle ? c.Pos - new Vector3(0f, (CasingGravityScale - 1f) * Drop(c.Gravity, c.Drag, c.Tau), 0f) : c.Pos;
        int slot = _casingsUsed++;
        var node = _casingNodes[slot];
        node.Transform = new Transform3D(basis, pos);
        // perf-fx-sound churn: shown only when it was hidden (the engine's Visible kept in a managed flag, the only writer is here); --old-fx-frame sets it every frame.
        if (OldFrame || !_casingShown[slot]) node.Visible = true;
        _casingShown[slot] = true;
    }

    void BeginMeshes() => _casingsUsed = 0;

    void FlushMeshes()
    {
        for (int i = _casingsUsed; i < MaxCasings; i++)
            if (_casingNodes[i] is { } node && (OldFrame ? node.Visible : _casingShown[i])) { node.Visible = false; _casingShown[i] = false; }
    }

    /// <summary>perf-fx-sound churn: whether each casing node is visible (what the engine holds; set only here and in <see cref="LoadCasing"/>, hidden).</summary>
    readonly bool[] _casingShown = new bool[MaxCasings];
}

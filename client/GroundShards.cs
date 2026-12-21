using System;
using System.Collections.Generic;
using Godot;

namespace SmClient;

/// <summary>
/// Chunks of the ground thrown up and outward by a ground pound (M41). Each is a <see cref="RigidBody3D"/> with a small convex stone-like chunk (a jittered box, four shapes) that
/// flies out of the impact, falls and bounces on the level (the static world the ragdolls and the dropped magazines use, <see cref="Ragdoll.WorldLayer"/>), then shrinks away.
/// **Ours**, all of it: the install's effects package has no debris mesh (its mesh elements are a shell casing and an alarm light; the effect's own debris is sprites), so the chunks
/// are procedural, tinted by the surface the pound hit. <see cref="MinCount"/> to <see cref="MaxCount"/> per impact (M44, the owner's request for a much heavier impact: 20 to 35, a few of them
/// big flat slabs, thrown faster and spinning), at most <see cref="MaxLive"/> at once (the oldest go first). They live on render layer 2 with the characters, so decals do not paint them
/// (<c>NetworkView.SetUpDecalLayers</c>). After <see cref="LifetimeSeconds"/> a chunk stops and sinks into the ground while it shrinks (<see cref="ShrinkSeconds"/>).
/// </summary>
public sealed partial class GroundShards : Node3D
{
    public const int MinCount = 28, MaxCount = 45, MaxLive = 120;   // feel/jump-pack (the owner: "intensify the effect"): 20 to 35, 90 live in M44
    /// <summary>Seconds a chunk lies about before it sinks and shrinks away (over <see cref="ShrinkSeconds"/>, <see cref="SinkDepth"/> m down).</summary>
    public const float LifetimeSeconds = 4f, ShrinkSeconds = 1.2f, SinkDepth = 0.35f;
    /// <summary>Half-sizes of a chunk (m), launch speed along the surface and away from it (m/s), spin (rad/s), and where around the centre they start (m).</summary>
    public const float MinSize = 0.06f, MaxSize = 0.22f, MinOut = 3.5f, MaxOut = 10f, MinUp = 5f, MaxUp = 13f, MaxSpin = 12f, MinRadius = 0.3f, MaxRadius = 2.0f;
    /// <summary>A slab: this share of the chunks is big and flat (half-size <see cref="MinSlab"/> to <see cref="MaxSlab"/> m, a third as thick), thrown at <see cref="SlabSpeed"/> of the speed.</summary>
    public const float SlabShare = 0.15f, MinSlab = 0.3f, MaxSlab = 0.5f, SlabThickness = 0.35f, SlabSpeed = 0.6f;
    /// <summary>Render layer of the chunks: layer 2 with the characters, so that decals (layer 1 only) do not paint them.</summary>
    public const uint CharacterRenderLayer = 2;
    public const float Mass = 1.5f, Friction = 0.8f, Bounce = 0.28f;

    /// <summary>One physics material for every chunk.</summary>
    static readonly PhysicsMaterial Physics = new() { Friction = Friction, Bounce = Bounce };
    readonly List<(RigidBody3D Body, MeshInstance3D Mesh, float Age, Vector3 Size)> _live = new();
    static ArrayMesh[]? _meshes;
    static Vector3[][]? _points;
    readonly Dictionary<string, StandardMaterial3D[]> _materials = new();
    int _seed = 31;
    /// <summary>musou/autocannon-dust: the most chunks this node keeps at once (the oldest go first); <see cref="MaxLive"/> unless a smaller node (the autocannon blasts') sets less.</summary>
    public int Cap { get; set; } = MaxLive;
    public int Live => _live.Count;
    public int Spawned { get; private set; }
    public int Removed { get; private set; }

    /// <summary>Throws a handful of chunks from the ground at <paramref name="point"/> (Godot space) whose surface faces <paramref name="normal"/>; <paramref name="surface"/> picks the tint.</summary>
    /// <param name="counts">feel/jump-pack: another count range (the sword slash's smaller burst), else <see cref="MinCount"/> to <see cref="MaxCount"/>.</param>
    /// <param name="speedScale">feel/jump-pack: scales every launch speed (the slash's chunks fly lower).</param>
    /// <param name="forward">feel/jump-pack: a horizontal direction (Godot space) the chunks are thrown along within ±70 degrees (the slash's cone), else all around.</param>
    /// <param name="sizeScale">musou/autocannon-dust: scales every chunk's size (a smaller blast's smaller chunks).</param>
    /// <param name="spreadScale">musou/autocannon-dust: scales how far around the centre the chunks start.</param>
    public int Spawn(Vector3 point, Vector3 normal, string surface, int seed, (int Min, int Max)? counts = null, float speedScale = 1f, Vector3? forward = null, float sizeScale = 1f, float spreadScale = 1f)
    {
        EnsureShapes();
        var rng = new Random(seed * 7919 + _seed++);
        var (min, max) = counts ?? (MinCount, MaxCount);
        int count = min + rng.Next(Math.Max(0, max - min) + 1);
        var up = normal.LengthSquared() < 1e-6f ? Vector3.Up : normal.Normalized();
        var t1 = (MathF.Abs(up.Y) > 0.99f ? Vector3.Right : Vector3.Up).Cross(up).Normalized();
        var t2 = up.Cross(t1);
        var tints = Tints(surface);
        float R() => (float)rng.NextDouble();
        for (int i = 0; i < count; i++)
        {
            while (_live.Count >= Math.Max(1, Cap)) Remove(0);
            bool slab = R() < SlabShare;
            float size = (slab ? Mathf.Lerp(MinSlab, MaxSlab, R()) : Mathf.Lerp(MinSize, MaxSize, R() * R())) * sizeScale;
            var extent = slab ? new Vector3(size, size * SlabThickness, size) : Vector3.One * size;
            float speed = (slab ? SlabSpeed : 1f) * speedScale;
            int variant = rng.Next(_meshes!.Length);
            float angle = (i + R() * 0.8f) / count * MathF.Tau;
            var around = t1 * MathF.Cos(angle) + t2 * MathF.Sin(angle);
            if (forward is { } f && (f - up * f.Dot(up)) is var flat && flat.LengthSquared() > 1e-6f)
            {
                // The slash's cone: spread within ±70 degrees of the swing's heading.
                var ahead = flat.Normalized();
                float turn = Mathf.DegToRad(((i + R() * 0.8f) / Math.Max(1, count) - 0.5f) * 140f);
                around = (ahead * MathF.Cos(turn) + up.Cross(ahead) * MathF.Sin(turn)).Normalized();
            }
            var (body, mesh) = NewChunk("Shard" + Spawned, variant, extent, tints[rng.Next(tints.Length)]);
            AddChild(body);
            float radius = Mathf.Lerp(MinRadius, MaxRadius, R()) * spreadScale;
            body.GlobalTransform = new Transform3D(new Basis(new Vector3(R() - 0.5f, R() - 0.5f, R() - 0.5f).Normalized(), R() * MathF.Tau), point + up * (extent.Y + 0.08f) + around * radius);
            body.LinearVelocity = (around * Mathf.Lerp(MinOut, MaxOut, R()) + up * Mathf.Lerp(MinUp, MaxUp, R())) * speed;
            body.AngularVelocity = new Vector3(R() * 2f - 1f, R() * 2f - 1f, R() * 2f - 1f) * MaxSpin * speed;
            _live.Add((body, mesh, 0f, extent));
            Spawned++;
        }
        return count;
    }

    /// <summary>One chunk's nodes (not yet in the tree): the body, its mesh of shape <paramref name="variant"/> scaled to <paramref name="extent"/> in <paramref name="material"/>, and its hull.</summary>
    static (RigidBody3D Body, MeshInstance3D Mesh) NewChunk(string name, int variant, Vector3 extent, Material material)
    {
        var body = new RigidBody3D
        {
            Name = name, Mass = Mass * (extent.X * extent.Y * extent.Z / (MaxSize * MaxSize * MaxSize)), CollisionLayer = 0, CollisionMask = Ragdoll.WorldLayer, ContinuousCd = true, CanSleep = true,
            LinearDamp = 0.05f, AngularDamp = 0.5f, PhysicsMaterialOverride = Physics,
        };
        var mesh = new MeshInstance3D { Name = "Mesh", Mesh = _meshes![variant], Scale = extent, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = CharacterRenderLayer };
        body.AddChild(mesh);
        var points = new Vector3[_points![variant].Length];
        for (int k = 0; k < points.Length; k++) points[k] = _points[variant][k] * extent;
        body.AddChild(new CollisionShape3D { Name = "Hull", Shape = new ConvexPolygonShape3D { Points = points } });
        return (body, mesh);
    }

    /// <summary>
    /// perf-variants-1130, variant 2 (performance only): what the first pound near the camera made on first use, made once beforehand for the map load's warm-up (<c>NetworkView.PrewarmShards</c>):
    /// the four chunk shapes, the floor look's noise texture (its pixels are made on a thread), materials exactly like the chunks' (same shader, so the same pipelines) and one throw-away
    /// chunk built by the same code as <see cref="Spawn"/> (frozen and colliding with nothing). The returned node shows one mesh of each shape; it is meant to be drawn for a frame or two
    /// behind the loading screen (<see cref="ShardWarm"/>) so the engine compiles the chunks' pipelines then, not in the pound's frame (the lighting-1130 trace: five surface pipeline
    /// compilations and 111 new nodes in a 130 ms frame). No live node's state is touched: <see cref="Spawn"/>'s seeds, counts and materials per surface are as before.
    /// </summary>
    public static Node3D PrewarmNodes()
    {
        EnsureShapes();
        var root = new Node3D { Name = "ShardWarm" };
        // Kept for the session: a material's shader (and with it the pipelines compiled for it) is freed by the engine once no material of its kind is left, so without
        // these the first pound would make and compile it again.
        var tints = _warmTints ??= [NewTint(0), NewTint(1), NewTint(2)];
        for (int v = 0; v < _meshes!.Length; v++)
        {
            var size = Vector3.One * MaxSize;
            var shown = new MeshInstance3D
            {
                Name = "Mesh" + v, Mesh = _meshes[v], Scale = size, MaterialOverride = tints[v % tints.Length], CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = CharacterRenderLayer,
                Position = new Vector3((v - 1.5f) * 0.5f, 0f, 0f),
            };
            root.AddChild(shown);
        }
        var (body, _) = NewChunk("ShardWarmChunk", 0, Vector3.One * MaxSize, tints[0]);
        body.Freeze = true; body.FreezeMode = RigidBody3D.FreezeModeEnum.Static; body.CollisionMask = 0;
        body.Position = new Vector3(0f, -0.5f, 0f);
        root.AddChild(body);
        return root;
    }

    static StandardMaterial3D[]? _warmTints;

    void Remove(int index)
    {
        var body = _live[index].Body;
        _live.RemoveAt(index);
        Removed++;
        if (IsInstanceValid(body)) { RemoveChild(body); body.QueueFree(); }
    }

    public override void _Process(double delta)
    {
        for (int i = _live.Count - 1; i >= 0; i--)
        {
            var (body, mesh, age, size) = _live[i];
            age += (float)delta;
            _live[i] = (body, mesh, age, size);
            if (!IsInstanceValid(body) || age >= LifetimeSeconds + ShrinkSeconds || body.GlobalPosition.Y < Ragdoll.LostBelowY) { Remove(i); continue; }
            if (age > LifetimeSeconds && IsInstanceValid(mesh))
            {
                // Settled: stop the body and sink it while it shrinks (M44: the chunks stay a few seconds, then go into the ground).
                float k = Math.Clamp((age - LifetimeSeconds) / ShrinkSeconds, 0f, 1f);
                if (!body.Freeze) { body.Freeze = true; body.FreezeMode = RigidBody3D.FreezeModeEnum.Kinematic; SmClient.Physics.PhysicsRate.HandOver(body); }   // perf-1221 P6 g2: sunk below by the client, drawn where it is put
                mesh.Scale = size * (1f - 0.7f * k);
                body.GlobalPosition += Vector3.Down * (SinkDepth / ShrinkSeconds * (float)delta);
                if (k >= 1f) { Remove(i); continue; }
            }
        }
    }

    /// <summary>Removes every chunk (the view is torn down).</summary>
    public void Clear() { while (_live.Count > 0) Remove(_live.Count - 1); }

    // ---- the chunk shapes ----

    /// <summary>Four jittered boxes (a different non-uniform squash and corner jitter each), as meshes of flat-shaded triangles and as the hull points of their corners (unit size).</summary>
    static void EnsureShapes()
    {
        if (_meshes is not null) return;
        var rng = new Random(4242);
        _meshes = new ArrayMesh[4]; _points = new Vector3[4][];
        int[][] quads = [[0, 1, 3, 2], [4, 6, 7, 5], [0, 4, 5, 1], [2, 3, 7, 6], [0, 2, 6, 4], [1, 5, 7, 3]];   // corner bits: x = 1, y = 2, z = 4 (outward windings checked by GenerateNormals + CullDisabled)
        for (int m = 0; m < 4; m++)
        {
            var corners = new Vector3[8];
            var squash = new Vector3(0.7f + (float)rng.NextDouble() * 0.6f, 0.5f + (float)rng.NextDouble() * 0.6f, 0.7f + (float)rng.NextDouble() * 0.6f);
            for (int c = 0; c < 8; c++)
            {
                var corner = new Vector3((c & 1) != 0 ? 1f : -1f, (c & 2) != 0 ? 1f : -1f, (c & 4) != 0 ? 1f : -1f);
                var jitter = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 0.55f;
                corners[c] = (corner + jitter) * squash;
            }
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            foreach (var q in quads)
            {
                // Two triangles per face; wound so that the normal faces away from the centre.
                Vector3 a = corners[q[0]], b = corners[q[1]], c = corners[q[2]], d = corners[q[3]];
                var centre = (a + b + c + d) * 0.25f;
                var normal = (b - a).Cross(c - a);
                bool flip = normal.Dot(centre) < 0f;
                foreach (var tri in new[] { new[] { a, b, c }, new[] { a, c, d } })
                {
                    var wound = flip ? new[] { tri[0], tri[2], tri[1] } : tri;
                    var n = (wound[1] - wound[0]).Cross(wound[2] - wound[0]).Normalized();
                    foreach (var v in wound) { st.SetNormal(n); st.AddVertex(v); }
                }
            }
            _meshes[m] = st.Commit();
            _points[m] = corners;
        }
    }

    /// <summary>Greys, browns and tans by the surface the pound hit (ours: a few shades of one colour each; the level's own texture is not sampled).</summary>
    static NoiseTexture2D? _floorLook;

    /// <summary>
    /// Ours, generated (no original bytes): Manufactorum's floor as the owner's reference shows it: gritty grey-brown stone with tan flecks and dark oily stains, from one fractal noise through a colour ramp.
    /// </summary>
    static NoiseTexture2D FloorLook() => _floorLook ??= new NoiseTexture2D
    {
        Width = 512, Height = 512, Seamless = true,
        Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin, Frequency = 0.012f, FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 7, FractalLacunarity = 2.4f, FractalGain = 0.62f, Seed = 31 },
        ColorRamp = new Gradient
        {
            Offsets = [0.30f, 0.40f, 0.46f, 0.55f, 0.66f, 0.76f],
            Colors = [new Color(0.075f, 0.058f, 0.045f), new Color(0.11f, 0.085f, 0.06f), new Color(0.27f, 0.22f, 0.17f), new Color(0.235f, 0.22f, 0.235f), new Color(0.33f, 0.27f, 0.2f), new Color(0.46f, 0.37f, 0.27f)],
        },
    };

    StandardMaterial3D[] Tints(string surface)
    {
        if (_materials.TryGetValue(surface, out var made)) return made;
        // The owner (2026-11-02): the look of Manufactorum's floor on every surface; three brightnesses, as before.
        var list = new StandardMaterial3D[3];
        for (int i = 0; i < list.Length; i++) list[i] = NewTint(i);
        return _materials[surface] = list;
    }

    /// <summary>The chunks' material at brightness <paramref name="i"/> (0 to 2).</summary>
    static StandardMaterial3D NewTint(int i)
    {
        float k = 0.85f + 0.2f * i;
        return new StandardMaterial3D
        {
            AlbedoColor = new Color(k, k, k), AlbedoTexture = FloorLook(), Uv1Triplanar = true, Uv1WorldTriplanar = false, Uv1Scale = Vector3.One * 0.6f, Roughness = 0.92f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
    }
}

/// <summary>
/// perf-variants-1130: the chunks' warm-up set (<see cref="GroundShards.PrewarmNodes"/>) on the camera while the loading screen is up. It runs after every other node's frame
/// (<see cref="Node.ProcessPriority"/> at the maximum, so after the loading screen's update) and goes as soon as the loading screen is down, in the same frame: it is never drawn
/// over the match. <see cref="Drawn"/> counts the frames it stood in front of the camera.
/// </summary>
public sealed partial class ShardWarm : Node3D
{
    readonly Func<bool> _keep;
    readonly Action<ShardWarm>? _done;
    public int Drawn { get; private set; }

    public ShardWarm() { _keep = () => false; }

    public ShardWarm(Func<bool> keep, Action<ShardWarm>? done)
    {
        _keep = keep; _done = done;
        Name = "ShardWarmHolder";
        Visible = keep();   // review finding 2: never shown, not even for the frame before its first _Process, unless the loading screen is up
        ProcessPriority = int.MaxValue;
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Process(double delta)
    {
        if (_keep()) { Drawn++; return; }
        Visible = false;
        _done?.Invoke(this);
        QueueFree();
    }
}

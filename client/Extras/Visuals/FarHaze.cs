using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using SmContent;
using SmContent.Extras.Visuals;

namespace SmClient.Extras.Visuals;

/// <summary>
/// visuals-overhaul-1213 (ported from the A0 spike, haze2 rule): the far-only haze of the enhanced look. One full-screen quad on the camera, drawn after
/// the vista cards, alongside water and before player cut-outs, transparent effects and HUD. It reads the opaque depth,
/// rebuilds the world point and looks up the <see cref="PlayableFootprint"/>'s texture (metres outside the footprint, the nearest footprint column's
/// top floor, the outer shell). The rule is <see cref="FarHazeMath.Amount"/> (the same formula, pinned by tests): far outside the footprint on open
/// maps, and on the outer boundary walls and sky of enclosed maps ("boundary light"). Nothing inside the footprint, no floor and no player is ever
/// hazed: a point within <c>haze.player</c> m of a player's capsule (feet to 3 m up) gets none. With MSAA, characters' alpha-to-coverage surfaces also
/// draw after the haze, so their covered samples stay clear and their gaps show the hazed background. Colour: the environment's own fog colour x <c>haze.lift</c>, plus the sun's
/// colour toward the sun. Settings: <c>haze.*</c> look keys (<c>--look-set</c> wins).
/// </summary>
public sealed partial class FarHaze : MeshInstance3D
{
    const string Code = """
        shader_type spatial;
        render_mode unshaded, blend_mix, depth_draw_never, DEPTH_TEST_MODE cull_disabled, fog_disabled, shadows_disabled;
        uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
        uniform sampler2D fp_tex : filter_linear, repeat_disable;
        uniform vec2 fp_origin;
        uniform vec2 fp_size = vec2(1.0);
        uniform float fp_cell = 2.0;
        uniform float fp_ready = 0.0;
        uniform vec3 haze_color : source_color = vec3(0.5);
        uniform vec3 sun_color : source_color = vec3(1.0);
        uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);
        uniform float max_alpha = 0.8;
        uniform float d0 = 10.0;
        uniform float d1 = 80.0;
        uniform float near0 = 30.0;
        uniform float near1 = 70.0;
        uniform float h_margin = 30.0;
        uniform float sky_amount = 0.5;
        uniform float sun_amount = 0.4;
        uniform float lift = 1.0;
        uniform float debug_view = 0.0;
        uniform float shell_on = 0.0;
        uniform float shell_max = 0.5;
        uniform float s0 = 15.0;
        uniform float s1 = 90.0;
        uniform float shell_h = 2.5;
        uniform float shell_feather_height;
        uniform float horizon_amt = 0.0;
        uniform vec4 players[16];
        uniform int player_count = 0;
        uniform float player_radius = 1.3;
        uniform float cut_near = 12.0;
        void vertex() {
            POSITION = vec4(VERTEX.xy, 0.5, 1.0);
        }
        void fragment() {
            float depth = texture(depth_tex, SCREEN_UV).r;
            bool sky = depth <= 1e-7;
            vec4 v = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, sky ? 1.0 : depth, 1.0);
            vec3 view_pos = v.xyz / v.w;
            float dist = sky ? 1e5 : length(view_pos);
            vec3 world = (INV_VIEW_MATRIX * vec4(view_pos, 1.0)).xyz;
            vec3 dir = normalize(world - CAMERA_POSITION_WORLD);
            float h;
            vec3 dbg = vec3(-1.0);
            if (sky) {
                // a1c S2: no sky haze until the footprint is up (during the build, a failed build, a map with no seeds), as for geometry
                h = fp_ready * max(sky_amount, shell_on * horizon_amt * (1.0 - smoothstep(0.0, 0.35, dir.y)) / max(max_alpha, 0.01));
            } else {
                vec2 g = vec2(world.x, -world.z);
                vec2 uv = (g - fp_origin) / fp_size;
                vec2 cl = clamp(uv, vec2(0.0), vec2(1.0));
                float over = length((uv - cl) * fp_size);
                vec3 s = texture(fp_tex, cl).rgb;
                float outside = s.r + over;
                float above = shell_on > 0.5 ? 0.0 : max(world.y - (s.g + h_margin), 0.0);
                float d = fp_ready > 0.5 ? max(outside, above) : 0.0;
                h = smoothstep(d0, d1, d) * smoothstep(near0, near1, dist);
                // Feather the exterior share and height above the floor clearance using the same weights as FarHazeMath.
                float edge = smoothstep(0.25, 0.5, s.b);
                float core = smoothstep(0.75, 1.0, s.b);
                float height = smoothstep(0.0, shell_feather_height, world.y - (s.g + shell_h));
                float on_shell = mix(edge * height, 1.0, core);
                on_shell = mix(on_shell, 1.0, smoothstep(0.0, fp_cell, over));
                h = max(h, fp_ready * shell_on * on_shell * smoothstep(s0, s1, dist) * shell_max / max(max_alpha, 0.01));
                if (debug_view > 0.5) dbg = vec3(clamp(outside / 100.0, 0.0, 1.0), clamp(above / 50.0, 0.0, 1.0), d < 0.5 ? 1.0 : 0.0);
                // Players, their weapons and what they hold are never hazed: no haze within player_radius of a capsule from the feet to 3 m up.
                if (h > 0.0) {
                    for (int i = 0; i < player_count; i++) {
                        vec3 f = players[i].xyz;
                        vec3 q = vec3(f.x, f.y + clamp(world.y - f.y, 0.0, 3.0), f.z);
                        if (distance(world, q) < player_radius) { h = 0.0; break; }
                    }
                }
            }
            CUTOUT_DEPTH
            float sunf = pow(max(dot(dir, sun_dir), 0.0), 8.0);
            ALBEDO = dbg.x >= 0.0 ? dbg : haze_color * lift + sun_color * sunf * sun_amount;
            ALPHA = dbg.x >= 0.0 ? 0.6 : clamp(h * max_alpha, 0.0, 1.0);
        }
        """;

    // Map cut-outs still draw before haze with live depth writes. Those within cut_near hide the haze, and far cut-outs
    // can blend into the backdrop. On a player ray, bias just off the opaque depth in device space. A percentage of the
    // camera distance can move haze in front of a covered MSAA sample when the resolved depth comes from a nearby wall.
    // Character cut-outs draw after haze separately, so their samples need no player or wall distance estimate.
    // haze.cutout 0 restores the old pass (test aid, before/after).
    const string CutoutDepth = """
            {
                vec3 vdir = normalize(view_pos);
                float t_block = min(sky ? 1e5 : dist * 0.97, cut_near);
                bool player_ray = false;
                for (int i = 0; i < player_count; i++) {
                    // closest approach of the view ray (CAMERA_POSITION_WORLD + t dir) to the capsule's axis (feet .. feet + 3 m up)
                    vec3 p0 = players[i].xyz;
                    vec3 w0 = CAMERA_POSITION_WORLD - p0;
                    float b = dir.y;
                    float dd = dot(dir, w0), e = w0.y;
                    float den = 1.0 - b * b;
                    float tc = den > 1e-5 ? (b * e - dd) / den : -dd;
                    float sc = clamp(e + tc * b, 0.0, 3.0);
                    tc = max(dot(p0 + vec3(0.0, sc, 0.0) - CAMERA_POSITION_WORLD, dir), 0.0);
                    vec3 cp = CAMERA_POSITION_WORLD + dir * tc;
                    vec3 ap = p0 + vec3(0.0, clamp(cp.y - p0.y, 0.0, 3.0), 0.0);
                    if (distance(cp, ap) < player_radius) {
                        player_ray = true;
                        t_block = max(t_block, min(tc + player_radius, dist));
                    }
                }
                vec4 clip = PROJECTION_MATRIX * vec4(vdir * t_block, 1.0);
                float block_depth = clip.z / clip.w;
                // Round toward the camera by about two 24-bit depth steps so the backdrop still receives haze.
                DEPTH = player_ray && !sky ? min(1.0, max(block_depth, depth + 0.00000012)) : block_depth;
            }
""";

    static string CodeFor(bool cutout) => Code
        .Replace("DEPTH_TEST_MODE ", cutout ? "" : "depth_test_disabled, ")
        .Replace("CUTOUT_DEPTH", cutout ? CutoutDepth : "");

    static readonly Shader?[] _shaders = new Shader?[2];
    readonly ShaderMaterial _material;
    readonly bool _protectCutouts;
    readonly HashSet<Material> _raisedCutouts = new();
    readonly Godot.Environment? _environment;
    readonly DirectionalLight3D? _sun;
    Task<PlayableFootprint>? _build;
    readonly string _mapName;

    static float K(string key, float value) => MapLightingView.V(key, value, value);

    public FarHaze(Godot.Environment? environment, DirectionalLight3D? sun, string mapName)
    {
        Name = "FarHaze";
        _environment = environment;
        _sun = sun;
        _mapName = mapName;
        _protectCutouts = K("haze.cutout", 1f) > 0.5f;
        int shaderIndex = _protectCutouts ? 1 : 0;
        _material = new ShaderMaterial { Shader = _shaders[shaderIndex] ??= new Shader { Code = CodeFor(_protectCutouts) }, RenderPriority = RenderQuality.WaterAndHazePriority };
        Mesh = new QuadMesh { Size = new Vector2(2f, 2f) };
        MaterialOverride = _material;
        CastShadow = ShadowCastingSetting.Off;
        CustomAabb = new Aabb(new Vector3(-1e5f, -1e5f, -1e5f), new Vector3(2e5f, 2e5f, 2e5f));
        _material.SetShaderParameter("max_alpha", K("haze.max", 0.8f));
        _material.SetShaderParameter("d0", K("haze.d0", 10f));
        _material.SetShaderParameter("d1", K("haze.d1", 80f));
        _material.SetShaderParameter("near0", K("haze.near0", 30f));
        _material.SetShaderParameter("near1", K("haze.near1", 70f));
        _material.SetShaderParameter("h_margin", K("haze.hmargin", 30f));
        _material.SetShaderParameter("sky_amount", K("haze.sky", 0.5f));
        _material.SetShaderParameter("sun_amount", K("haze.sun", 0.4f));
        _material.SetShaderParameter("lift", K("haze.lift", 1f));
        _material.SetShaderParameter("debug_view", K("haze.debug", 0f));
        _material.SetShaderParameter("shell_on", K("haze.shell", 0f));
        _material.SetShaderParameter("shell_max", K("haze.shellmax", 0.5f));
        _material.SetShaderParameter("s0", K("haze.s0", 15f));
        _material.SetShaderParameter("s1", K("haze.s1", 90f));
        _material.SetShaderParameter("shell_h", K("haze.shellh", 2.5f));
        _material.SetShaderParameter("shell_feather_height", FarHazeMath.ShellFeatherHeight);
        _material.SetShaderParameter("horizon_amt", K("haze.horizon", 0f));
        _material.SetShaderParameter("player_radius", K("haze.player", 1.3f));
        _material.SetShaderParameter("cut_near", K("haze.cutnear", 12f));
    }

    readonly float[] _players = new float[MaxPlayers * 4];   // a vec4 array as packed floats (x, y, z, 1)
    int _playerCount = -1;
    public const int MaxPlayers = 16;

    /// <summary>The players' feet (Godot world space) this frame; at most <see cref="MaxPlayers"/>.</summary>
    public void SetPlayers(ReadOnlySpan<Vector3> feet)
    {
        int n = Math.Min(feet.Length, MaxPlayers);
        bool same = n == _playerCount;
        for (int i = 0; i < n; i++)
        {
            int j = i * 4;
            if (_players[j] != feet[i].X || _players[j + 1] != feet[i].Y || _players[j + 2] != feet[i].Z || _players[j + 3] != 1f)
            {
                _players[j] = feet[i].X; _players[j + 1] = feet[i].Y; _players[j + 2] = feet[i].Z; _players[j + 3] = 1f;
                same = false;
            }
        }
        if (same) return;
        _playerCount = n;
        _material.SetShaderParameter("players", _players);
        _material.SetShaderParameter("player_count", n);
    }

    // Character and weapon caches supply these materials. Keep their alpha-to-coverage and depth behaviour
    // intact, and move only the draw order so the covered samples replace haze while the holes retain it.
    internal void KeepCharacterCutoutsClear(CharacterViewer model)
    {
        if (_protectCutouts && Visible && RenderQuality.AlphaToCoverage && model.Skeleton is { } skeleton && GodotObject.IsInstanceValid(skeleton))
            RaiseCharacterCutouts(skeleton);
    }

    void RaiseCharacterCutouts(Node node)
    {
        if (node is MeshInstance3D { Mesh: { } mesh } display)
        {
            if (display.MaterialOverride is { } material) RaiseCutout(material);
            else
                for (int i = 0; i < mesh.GetSurfaceCount(); i++)
                    if (display.GetActiveMaterial(i) is { } surface) RaiseCutout(surface);
        }
        int children = node.GetChildCount();
        for (int i = 0; i < children; i++)
        {
            var child = node.GetChild(i);
            if (!child.IsQueuedForDeletion() && (child is not Node3D spatial || spatial.Visible)) RaiseCharacterCutouts(child);
        }
    }

    void RaiseCutout(Material material)
    {
        if (material.RenderPriority != RenderQuality.CutOutPriority || !_raisedCutouts.Add(material)) return;
        material.RenderPriority = RenderQuality.CharacterCutOutPriority;
    }

    internal void RestoreCharacterCutouts()
    {
        foreach (var material in _raisedCutouts)
            if (GodotObject.IsInstanceValid(material) && material.RenderPriority == RenderQuality.CharacterCutOutPriority)
                material.RenderPriority = RenderQuality.CutOutPriority;
        _raisedCutouts.Clear();
    }

    public override void _ExitTree() => RestoreCharacterCutouts();

    /// <summary>Starts the footprint build on a worker (map layers, seeds: spawns and control points, kill volumes); the haze shows once it is uploaded.</summary>
    public void Begin(MapContent map, SmSim.CollisionWorld? world)
    {
        var layers = new List<(System.Numerics.Vector3[], int[])>();
        foreach (var name in MapContent.CharacterLayers)
            if (map.Layer(name) is { } l) layers.Add((l.Vertices, l.Indices));
        var seeds = new List<System.Numerics.Vector3>();
        foreach (var s in map.Spawns) seeds.Add(s.Position);
        foreach (var p in map.ControlPoints) seeds.Add(p.Position);
        var kills = world?.KillVolumes;
        float cell = K("haze.cell", 2f);
        bool edgeWalls = K("haze.edgewalls", 1f) > 0.5f;   // a1c S3: 0 = the first wall rule (before/after test aid)
        _build = Task.Run(() =>
        {
            var fp = new PlayableFootprint(cell) { EdgeWalls = edgeWalls };
            fp.Build(layers, seeds, kills is { Count: > 0 } ? p => { foreach (var k in kills) if (k.Contains(p)) return true; return false; } : null);
            return fp;
        });
    }

    public override void _Process(double delta)
    {
        if (_build is { IsCompleted: true } build)
        {
            _build = null;
            if (build.IsFaulted) GD.PrintErr($"visuals footprint: {_mapName}: failed: {build.Exception?.GetBaseException().Message}");
            else Upload(build.Result);
        }
        if (_environment is not null)
        {
            var c = _environment.FogLightColor;
            _material.SetShaderParameter("haze_color", new Color(c.R, c.G, c.B));
        }
        if (_sun is not null)
        {
            var sc = _sun.LightColor;
            _material.SetShaderParameter("sun_color", new Color(sc.R, sc.G, sc.B));
            _material.SetShaderParameter("sun_dir", _sun.GlobalTransform.Basis.Z.Normalized());   // a directional light shines along -Z: toward the sun is +Z
        }
    }

    void Upload(PlayableFootprint fp)
    {
        GD.Print($"visuals footprint: {_mapName}: {fp.Note}");
        if (fp.Width == 0 || fp.ReachedCount == 0) return;
        var bytes = new byte[fp.Width * fp.Height * 12];
        for (int k = 0; k < fp.Width * fp.Height; k++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(k * 12), fp.Distance[k]);
            BitConverter.TryWriteBytes(bytes.AsSpan(k * 12 + 4), fp.RefHeight[k]);
            BitConverter.TryWriteBytes(bytes.AsSpan(k * 12 + 8), fp.Exterior[k] ? 1f : 0f);
        }
        var image = Image.CreateFromData(fp.Width, fp.Height, false, Image.Format.Rgbf, bytes);
        _material.SetShaderParameter("fp_tex", ImageTexture.CreateFromImage(image));
        // Texel centres: column (x, y) covers origin + (x .. x+1) * cell, so the texture spans exactly the grid.
        _material.SetShaderParameter("fp_origin", new Vector2(fp.Origin.X, fp.Origin.Y));
        _material.SetShaderParameter("fp_size", new Vector2(fp.Width * fp.Cell, fp.Height * fp.Cell));
        _material.SetShaderParameter("fp_cell", fp.Cell);
        _material.SetShaderParameter("fp_ready", 1f);
        if (Arg("haze-footprint-png") is { } dir) SavePicture(fp, dir);
    }

    static string? Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, "--" + name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    /// <summary>Test aid <c>--haze-footprint-png &lt;dir&gt;</c>: a top-down picture (north up = game +Y up): grey = the highest floor of each column, green = the footprint, a red wash = the haze's horizontal term.</summary>
    void SavePicture(PlayableFootprint fp, string dir)
    {
        try
        {
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var z in fp.TopFloor) if (!float.IsNaN(z)) { lo = MathF.Min(lo, z); hi = MathF.Max(hi, z); }
            float d0 = K("haze.d0", 10f), d1 = K("haze.d1", 80f);
            const int S = 3;
            var image = Image.CreateEmpty(fp.Width * S, fp.Height * S, false, Image.Format.Rgb8);
            for (int y = 0; y < fp.Height; y++)
            for (int x = 0; x < fp.Width; x++)
            {
                int k = y * fp.Width + x;
                float z = fp.TopFloor[k];
                float g = float.IsNaN(z) ? 0.05f : 0.2f + 0.6f * (z - lo) / MathF.Max(hi - lo, 1f);
                var c = new Color(g, g, g);
                if (fp.Reached[k]) c = new Color(g * 0.5f, 0.35f + g * 0.6f, g * 0.5f);
                else if (fp.Exterior[k] && K("haze.shell", 0f) > 0.5f) c = c.Lerp(new Color(0.25f, 0.45f, 0.95f), 0.55f);
                else
                {
                    float t = Math.Clamp((fp.Distance[k] - d0) / MathF.Max(d1 - d0, 1f), 0f, 1f);
                    t = t * t * (3f - 2f * t);
                    c = c.Lerp(new Color(0.85f, 0.25f, 0.2f), t * 0.6f);
                }
                for (int sy = 0; sy < S; sy++) for (int sx = 0; sx < S; sx++) image.SetPixel(x * S + sx, (fp.Height - 1 - y) * S + sy, c);
            }
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, $"footprint-{_mapName}.png");
            image.SavePng(path);
            GD.Print($"visuals footprint: picture -> {path}");
        }
        catch (Exception e) { GD.PrintErr($"visuals footprint picture: {e.Message}"); }
    }
}

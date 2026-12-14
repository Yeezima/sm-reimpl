using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmNet;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// The smoke grenade in the networked view (stims-1213 T3; docs/added-content.md section 21; Classic Extended only, reached from the added equipment's frame and hooks). Every look and sound is
/// **ours** (no install smoke texture or sound is used yet: a *placeholder demonstration* of the owner's "obscuring cloud"):
/// <list type="bullet">
/// <item>The cloud list (envelope tag 54, kind 2) replaces the last one; each cloud is drawn at the server tick the others are shown at (the newest snapshot less the interpolation delay) with
/// <see cref="SmokeRules"/>' size and opacity: an inside-out noisy sphere shell (soft at its rim, near opaque through its middle) and <see cref="SmokePuffs"/> soft billboard puffs round it, so
/// players inside or behind it cannot be seen; a camera inside a cloud gets a grey screen as deep as it is inside (renderer-independent: Forward+ and Compatibility; no FogVolume).</item>
/// <item>The detonation: no frag blast, sound or placeholder sphere (<c>ExtrasDetonationFx</c>), but a generated pop and hiss at the point.</item>
/// <item>An enemy under the crosshair whose head the camera sees only through a cloud's core gets no red crosshair, name or bar (<c>ExtrasFoeHidden</c>; allies keep their markers).</item>
/// <item>Bots: <c>IBotWorldView.SightBlocked</c> answers from the clouds (<c>ExtrasSightBlocked</c>), so a bot neither sees nor shoots at an enemy it cannot see.</item>
/// </list>
/// A lean (headless) bot builds no visual and plays no sound; it keeps the list for its sight.
/// </summary>
public partial class NetworkView
{
    /// <summary>Billboard puffs round each cloud.</summary>
    const int SmokePuffs = 28;
    /// <summary>The smoke's grey (lit; ours).</summary>
    static readonly Color SmokeTint = new(0.53f, 0.53f, 0.51f);
    /// <summary>The camera-inside screen's grey at full depth (ours).</summary>
    static readonly Color SmokeScreen = new(0.46f, 0.46f, 0.45f);

    SmokeCloud[] _smokeClouds = [];
    readonly Dictionary<ushort, SmokeLook> _smokeLooks = new();
    readonly HashSet<ushort> _smokeBlockedLogged = new();
    Node3D? _smokeRoot;
    CanvasLayer? _smokeScreenLayer;
    ColorRect? _smokeScreen;
    Shader? _smokeShellShader;
    StandardMaterial3D? _smokePuffMaterial;
    AudioStreamWav? _smokePop;

    /// <summary>Cloud lists taken, detonations drawn as smoke, enemies hidden at the crosshair and bot sight lines blocked (counters for the log and the tests).</summary>
    public int SmokeListsHeard { get; private set; }
    public int SmokeDetonationsDrawn { get; private set; }
    public int SmokeFoesHidden { get; private set; }
    public int SmokeSightBlocks { get; private set; }

    sealed class SmokeLook
    {
        public required Node3D Root;
        public required MeshInstance3D Shell;
        public required ShaderMaterial ShellMaterial;
        public required MultiMesh Puffs;
        public required Num.Vector3[] PuffDirections;
        public required float[] PuffReach, PuffSize, PuffPhase;
    }

    /// <summary>The server tick the clouds are evaluated at: the newest snapshot's, less the interpolation delay (the time the other players are shown at).</summary>
    double SmokeTick() => _othersTick;

    partial void SmokeSection(ExtrasSection section)
    {
        if (!AddedEquipmentWire.TryDecode(section.Payload, out SmokeCloud[] clouds)) { AddedEquipmentUnknownKinds++; return; }
        if (!_equipmentTimeline.AcceptList(AddedEquipmentWire.SmokeKind, section.ServerTick)) return;
        SmokeListsHeard++;
        bool changed = clouds.Length != _smokeClouds.Length || !clouds.Select(c => c.Id).SequenceEqual(_smokeClouds.Select(c => c.Id));
        _smokeClouds = clouds;
        if (changed && _bot)
            GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} smoke: {clouds.Length} cloud(s) {string.Join(", ", clouds.Select(c => $"#{c.Id} at {c.Centre.X:0.0},{c.Centre.Y:0.0},{c.Centre.Z:0.0} ticks {c.StartTick}-{c.EndTick}"))} " +
                     $"(lists heard {SmokeListsHeard}, sight blocks {SmokeSightBlocks})");
    }

    partial void SmokeDetonationFx(ProjectileView detonation, ref bool handled)
    {
        if (_config is null || !detonation.Thrown || detonation.Weapon < 0 || detonation.Weapon >= _config.Thrown.Count || !AddedEquipmentRules.IsSmoke(_config.Thrown[detonation.Weapon])) return;
        handled = true;
        SmokeDetonationsDrawn++;
        if (_bot) GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} smoke: detonation of #{detonation.Id} at {detonation.Position.X:0.0},{detonation.Position.Y:0.0},{detonation.Position.Z:0.0} drawn as smoke (no blast)");
        if (Lean || _gameSpace is null) return;
        _smokePop ??= MakeSmokePop();
        var player = new AudioStreamPlayer3D
        {
            Name = "SmokePop", Stream = _smokePop, Bus = SoundSystem.BusName, UnitSize = 8f, MaxDistance = 70f, VolumeDb = -3f + (_sound?.GlobalGainDb ?? 0f),
            DopplerTracking = AudioStreamPlayer3D.DopplerTrackingEnum.Disabled,
        };
        AddChild(player);
        player.GlobalPosition = ToGodot(detonation.Position);
        player.Finished += player.QueueFree;
        player.Play();
    }

    partial void SmokeFoeHidden(PlayerState foe, ref bool hidden)
    {
        if (hidden || _smokeClouds.Length == 0 || _camera is null || _gameSpace is null || _config is null) return;
        var cam = _gameSpace.ToLocal(_camera.GlobalPosition);
        var from = new Num.Vector3(cam.X, cam.Y, cam.Z);
        var head = foe.Position + new Num.Vector3(0f, 0f, _config.EyeHeight);
        if (!SmokeRules.SightBlocked(_smokeClouds, from, head, SmokeTick(), _config.TickRate)) return;
        hidden = true;
        SmokeFoesHidden++;
    }

    partial void SmokeSightBlocked(Num.Vector3 from, Num.Vector3 to, ref bool blocked)
    {
        if (blocked || _smokeClouds.Length == 0 || _config is null) return;
        double tick = SmokeTick();
        foreach (var cloud in _smokeClouds)
        {
            if (!SmokeRules.Blocks(cloud, from, to, tick, _config.TickRate)) continue;
            blocked = true;
            SmokeSightBlocks++;
            if (_bot && _smokeBlockedLogged.Add(cloud.Id)) GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} smoke: cloud #{cloud.Id} blocks the bot's sight (sight blocks {SmokeSightBlocks})");
            return;
        }
    }

    partial void SmokeFrame()
    {
        if (_config is null) return;
        if (Lean || _gameSpace is null) { _smokeClouds = DropEnded(_smokeClouds); return; }
        double tick = SmokeTick();
        int rate = _config.TickRate;
        _smokeClouds = DropEnded(_smokeClouds);
        // Looks for the clouds of the list; the others go.
        foreach (var id in _smokeLooks.Keys.ToList())
            if (!_smokeClouds.Any(c => c.Id == id)) { _smokeLooks[id].Root.QueueFree(); _smokeLooks.Remove(id); }
        float screen = 0f;
        Num.Vector3? camera = null;
        if (_camera is not null) { var g = _gameSpace.ToLocal(_camera.GlobalPosition); camera = new Num.Vector3(g.X, g.Y, g.Z); }
        foreach (var cloud in _smokeClouds)
        {
            if (!_smokeLooks.TryGetValue(cloud.Id, out var look)) _smokeLooks[cloud.Id] = look = NewSmokeLook(cloud);
            float age = SmokeRules.Age(cloud, tick, rate);
            float radius = SmokeRules.Radius(age), opacity = SmokeRules.Opacity(age);
            look.Root.Visible = radius > 0.01f && opacity > 0.001f;
            if (!look.Root.Visible) continue;
            look.Shell.Scale = Vector3.One * radius;
            look.ShellMaterial.SetShaderParameter("opacity", opacity);
            for (int i = 0; i < SmokePuffs; i++)
            {
                float bob = 0.12f * MathF.Sin((float)_connectedFor * 0.35f + look.PuffPhase[i]);
                var at = look.PuffDirections[i] * (look.PuffReach[i] * radius) + new Num.Vector3(0f, 0f, bob);
                float size = look.PuffSize[i] * radius;
                look.Puffs.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * size), new Vector3(at.X, at.Y, at.Z)));
                look.Puffs.SetInstanceColor(i, new Color(SmokeTint, opacity * (0.75f + 0.25f * MathF.Sin(look.PuffPhase[i]))));
            }
            if (camera is { } c) screen = MathF.Max(screen, SmokeRules.Inside(cloud, c, tick, rate));
        }
        SmokeScreenFrame(screen);
    }

    /// <summary>The list without the clouds whose end has passed (the server's next list says so too; this keeps the look from waiting for it).</summary>
    SmokeCloud[] DropEnded(SmokeCloud[] clouds)
    {
        if (clouds.Length == 0 || _config is null) return clouds;
        return clouds.All(_equipmentTimeline.SmokeActive) ? clouds : clouds.Where(_equipmentTimeline.SmokeActive).ToArray();
    }

    partial void ResetSmoke()
    {
        _smokeClouds = [];
        foreach (var look in _smokeLooks.Values)
            if (GodotObject.IsInstanceValid(look.Root)) look.Root.QueueFree();
        _smokeLooks.Clear();
        _smokeBlockedLogged.Clear();
        SmokeScreenFrame(0f);
    }

    void SmokeScreenFrame(float depth)
    {
        if (depth <= 0.001f) { if (_smokeScreenLayer is not null) _smokeScreenLayer.Visible = false; return; }
        if (_smokeScreenLayer is null)
        {
            _smokeScreenLayer = new CanvasLayer { Name = "SmokeScreen", Layer = 0 };   // over the 3D view, under the HUD (layer 1)
            _smokeScreen = new ColorRect { Name = "SmokeScreenRect", MouseFilter = Control.MouseFilterEnum.Ignore };
            _smokeScreen.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _smokeScreenLayer.AddChild(_smokeScreen);
            AddChild(_smokeScreenLayer);
        }
        _smokeScreenLayer.Visible = true;
        _smokeScreen!.Color = new Color(SmokeScreen, 0.97f * depth);
    }

    SmokeLook NewSmokeLook(SmokeCloud cloud)
    {
        if (_smokeRoot is null) { _smokeRoot = new Node3D { Name = "SmokeClouds" }; _gameSpace!.AddChild(_smokeRoot); }
        _smokeShellShader ??= new Shader { Code = SmokeShellCode };
        var shellMaterial = new ShaderMaterial { Shader = _smokeShellShader };
        shellMaterial.SetShaderParameter("tint", SmokeTint);
        shellMaterial.SetShaderParameter("seed", (cloud.Id * 7.31f) % 97f);
        var root = new Node3D { Name = $"Smoke{cloud.Id}", Position = new Vector3(cloud.Centre.X, cloud.Centre.Y, cloud.Centre.Z) };   // game space (the parent turns it)
        var shell = new MeshInstance3D
        {
            Name = "Shell", Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 32, Rings = 16 }, MaterialOverride = shellMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(shell);
        _smokePuffMaterial ??= new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, BillboardKeepScale = true,
            VertexColorUseAsAlbedo = true, AlbedoTexture = MakeSmokePuffTexture(), Roughness = 1f, SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        };
        var puffs = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true,
            Mesh = new QuadMesh { Size = Vector2.One, Material = _smokePuffMaterial },
        };
        puffs.InstanceCount = SmokePuffs;
        root.AddChild(new MultiMeshInstance3D { Name = "Puffs", Multimesh = puffs, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        // The puffs' places from the cloud's id (the same on every client): round the shell, more on its sides and top than under it.
        var rng = new Random(cloud.Id * 7919 + 17);
        var directions = new Num.Vector3[SmokePuffs];
        float[] reach = new float[SmokePuffs], size = new float[SmokePuffs], phase = new float[SmokePuffs];
        for (int i = 0; i < SmokePuffs; i++)
        {
            float z = (float)(rng.NextDouble() * 1.6 - 0.6), a = (float)(rng.NextDouble() * Math.Tau);
            float ring = MathF.Sqrt(MathF.Max(0f, 1f - z * z));
            directions[i] = new Num.Vector3(ring * MathF.Cos(a), ring * MathF.Sin(a), z);
            reach[i] = 0.55f + 0.4f * (float)rng.NextDouble();
            size[i] = 0.75f + 0.5f * (float)rng.NextDouble();
            phase[i] = (float)(rng.NextDouble() * Math.Tau);
        }
        _smokeRoot.AddChild(root);
        return new SmokeLook { Root = root, Shell = shell, ShellMaterial = shellMaterial, Puffs = puffs, PuffDirections = directions, PuffReach = reach, PuffSize = size, PuffPhase = phase };
    }

    /// <summary>The shell's shader (ours): lit grey, value noise drifting slowly, alpha falling off toward the silhouette so the sphere reads as a cloud; both faces (a camera inside sees it).</summary>
    const string SmokeShellCode = @"shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, specular_disabled;
uniform vec3 tint : source_color = vec3(0.53, 0.53, 0.51);
uniform float opacity = 1.0;
uniform float seed = 0.0;
varying vec3 local_pos;
float hash3(vec3 p) { p = fract(p * 0.3183099 + 0.1); p *= 17.0; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }
float noise3(vec3 x) {
    vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
    return mix(mix(mix(hash3(i), hash3(i + vec3(1.0, 0.0, 0.0)), f.x), mix(hash3(i + vec3(0.0, 1.0, 0.0)), hash3(i + vec3(1.0, 1.0, 0.0)), f.x), f.y),
               mix(mix(hash3(i + vec3(0.0, 0.0, 1.0)), hash3(i + vec3(1.0, 0.0, 1.0)), f.x), mix(hash3(i + vec3(0.0, 1.0, 1.0)), hash3(i + vec3(1.0, 1.0, 1.0)), f.x), f.y), f.z);
}
void vertex() { local_pos = VERTEX; }
void fragment() {
    float n = 0.6 * noise3(local_pos * 2.6 + vec3(seed, TIME * 0.10, seed * 0.5)) + 0.4 * noise3(local_pos * 5.3 + vec3(TIME * 0.17, seed, 0.0));
    float facing = abs(dot(normalize(NORMAL), normalize(VIEW)));
    float edge = smoothstep(0.04, 0.5, facing + (n - 0.5) * 0.35);
    ALBEDO = tint * (0.8 + 0.32 * n);
    ROUGHNESS = 1.0;
    ALPHA = clamp(opacity * edge * (0.9 + 0.1 * n), 0.0, 1.0);
}";

    /// <summary>A soft puff (ours): a white disc whose alpha falls off smoothly from the middle, broken up by value noise; 64 x 64.</summary>
    static ImageTexture MakeSmokePuffTexture()
    {
        const int n = 64;
        var image = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        var rng = new Random(4242);
        var grid = new float[9, 9];
        for (int y = 0; y < 9; y++) for (int x = 0; x < 9; x++) grid[x, y] = (float)rng.NextDouble();
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float r = MathF.Sqrt(u * u + v * v);
                float fall = MathF.Max(0f, 1f - r);
                fall = fall * fall * (3f - 2f * fall);
                float gx = (x + 0.5f) / n * 8f, gy = (y + 0.5f) / n * 8f;
                int ix = Math.Min(7, (int)gx), iy = Math.Min(7, (int)gy);
                float fx = gx - ix, fy = gy - iy;
                float noise = grid[ix, iy] * (1 - fx) * (1 - fy) + grid[ix + 1, iy] * fx * (1 - fy) + grid[ix, iy + 1] * (1 - fx) * fy + grid[ix + 1, iy + 1] * fx * fy;
                image.SetPixel(x, y, new Color(1f, 1f, 1f, Math.Clamp(fall * (0.65f + 0.5f * noise), 0f, 1f)));
            }
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>The detonation's pop and hiss (ours, generated: a short low thump with a noise crack, then a high-passed hiss that swells and fades over about 2.5 s); 22.05 kHz mono.</summary>
    static AudioStreamWav MakeSmokePop()
    {
        const int rate = 22050;
        int samples = (int)(rate * 2.8);
        var raw = new float[samples];
        var rng = new Random(1213);
        float lastNoise = 0f, hp = 0f, lp = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / rate;
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            hp = 0.92f * (hp + white - lastNoise);   // a one-pole high-pass: the hiss
            lastNoise = white;
            lp += 0.25f * (white - lp);   // a low-passed copy: the pop's body
            float pop = (MathF.Sin(MathF.Tau * 95f * t) * 0.9f + lp * 0.8f) * MathF.Exp(-t / 0.035f);
            float swell = t < 0.08f ? t / 0.08f : MathF.Exp(-(t - 0.08f) / 0.9f);
            float hiss = hp * 0.55f * swell * MathF.Min(1f, (2.8f - t) / 0.2f);
            raw[i] = pop + hiss;
        }
        float peak = raw.Max(MathF.Abs);
        float gain = peak > 0f ? 0.8f / peak : 1f;
        var data = new byte[samples * 2];
        for (int i = 0; i < samples; i++)
        {
            short s = (short)Math.Clamp(raw[i] * gain * 32767f, -32768f, 32767f);
            data[2 * i] = (byte)s; data[2 * i + 1] = (byte)(s >> 8);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Stereo = false, Data = data };
    }
}

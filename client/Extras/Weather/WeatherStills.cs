using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Extras.Weather;
using SmNet.Extras.Weather;
using SmSim.Extras.Weather;

namespace SmClient;

/// <summary>
/// Weather W2 stills aid (windowed, on the private hidden desktop: <c>godot.cmd --windowed res://Extras/Weather/WeatherStills.tscn -- --weather-stills &lt;dir&gt;</c>): a **placeholder demonstration**, not a Warfront battle. A plain test
/// stage (a street of boxes, stand-in marines, a sun, fog and a sky) lit by <see cref="LightingGradeView"/> with the real <see cref="WeatherGrade"/> and drawn with the real <see cref="WeatherRig"/> at chosen moments of each
/// preset: a player's view and a third-person view of each. Saves one PNG per view and prints one STILL line per file. Test aid only (client only, nothing shipped depends on it).
/// </summary>
public sealed partial class WeatherStills : Node
{
    MeshInstance3D? _roof;

    static readonly (string Name, WeatherId Id, double At)[] Moments =
    [
        ("none", WeatherId.None, 0),
        ("clear", WeatherId.Clear, 0.5),   // the weather finish: the map's own look, exactly
        ("clear-after-rain", WeatherId.Clear, 0.5),   // Clear entered from a running Rain: the rain, its sky and its sound are gone
        ("lowfog-start", WeatherId.LowFog, 0.5),   // the ground fog, full at once
        ("lowfog-peak", WeatherId.LowFog, 150),
        ("rain-start", WeatherId.Rain, 0.5),   // full at once
        ("rain-lull", WeatherId.Rain, 45),   // the opening's end: the lightest the rain gets
        ("rain-fast-nolead", WeatherId.Rain, 130),   // the camera moving sideways at 20 m/s with the lead held at 0 (the old emitter): the dry gap
        ("rain-fast-lead", WeatherId.Rain, 130),   // the same move with the lead: covered
        ("thunderstorm-buildup", WeatherId.Thunderstorm, 100),
        ("thunderstorm-peak-glow", WeatherId.Thunderstorm, -1),   // the first strike's flash at the peak
        ("thunderstorm-peak-between", WeatherId.Thunderstorm, -2),   // a moment between strikes
        ("rain-peak", WeatherId.Rain, 130),
        ("rain-under-roof", WeatherId.Rain, 130),   // W4: the same rain with a roof overhead: the shelter is set by hand (the stage has no sim collision world; the client's detection is its own code)
        ("thunderstorm-under-roof", WeatherId.Thunderstorm, 135),
        ("thunderstorm-rain-peak", WeatherId.Thunderstorm, 135),
        ("thunderstorm-full-flash", WeatherId.Thunderstorm, -3),   // the full-flash setting at a strike
        ("squall-warning", WeatherId.AshSquall, 60 + 45 - 20),
        ("squall-peak", WeatherId.AshSquall, 60 + 45 + 40),
        ("squall-recovery", WeatherId.AshSquall, 60 + 45 + 90 + 55),
        ("embers", WeatherId.EmberWind, 150),
    ];

    public override void _Ready() => _ = RunAsync();

    async Task RunAsync()
    {
        string dir = "";
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--weather-stills") dir = args[i + 1];
        if (dir.Length == 0 && Array.IndexOf(args, "--weather-perf") < 0) { GD.Print("WEATHER STILLS: no output folder (--weather-stills <dir>)"); GetTree().Quit(1); return; }
        if (dir.Length > 0) Directory.CreateDirectory(dir);
        GetWindow().Size = new Vector2I(960, 540);
        if (Array.IndexOf(args, "--weather-perf") < 0) Engine.MaxFps = 60;   // stills: real-time pacing, so the sky blend and the 20 m/s move are what they say
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial { SkyTopColor = new Color(0.30f, 0.34f, 0.42f), SkyHorizonColor = new Color(0.55f, 0.50f, 0.45f), GroundHorizonColor = new Color(0.30f, 0.27f, 0.24f), GroundBottomColor = new Color(0.12f, 0.11f, 0.10f) } },
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.55f, 0.52f, 0.50f), AmbientLightEnergy = 1.1f,
            FogEnabled = true, FogMode = Godot.Environment.FogModeEnum.Exponential, FogDensity = 0.0036f, FogLightColor = new Color(0.56f, 0.50f, 0.44f),
            TonemapMode = Godot.Environment.ToneMapper.Aces, TonemapExposure = 0.95f, AdjustmentEnabled = true, AdjustmentSaturation = 0.85f, GlowEnabled = true,
        };
        AddChild(new WorldEnvironment { Environment = env });
        var sun = new DirectionalLight3D { LightEnergy = 0.9f, LightColor = new Color(1f, 0.88f, 0.74f), Rotation = new Vector3(-0.9f, 0.6f, 0f), ShadowEnabled = true };
        AddChild(sun);
        BuildStage();
        var cam = new Camera3D { Current = true, Fov = 75f, Far = 600f };
        AddChild(cam);
        if (Array.IndexOf(args, "--weather-perf") >= 0) { await RunPerf(env, sun, cam, args); return; }
        if (Array.IndexOf(args, "--weather-stills-ground") >= 0) { await RunGround(env, sun, cam, dir, args); return; }

        var grade = new LightingGradeView();
        var model = new WeatherClientModel();
        WeatherClientLink.Model = model;
        WeatherRig? rig = null;

        double strike = WeatherPlan.StrikesIn(120, 400)[0].Time;
        double between = 120; while (WeatherPlan.CloudGlow(between) > 0f) between += 0.5;
        float fog0 = env.FogDensity, exp0 = env.TonemapExposure, amb0 = env.AmbientLightEnergy, sun0 = sun.LightEnergy;
        foreach (var (name, id, at0) in Moments)
        {
            double at = at0 == -1 || at0 == -3 ? strike : at0 == -2 ? between : at0;
            bool full = at0 == -3;
            bool roofed = name.EndsWith("under-roof");
            if (_roof is not null) _roof.Visible = roofed;
            rig?.QueueFree();   // a fresh rig for each moment: nothing of the last look is left in the air
            rig = new WeatherRig { FullFlash = full };
            AddChild(rig);
            var d = new WeatherDirector(id); d.Advance(at);
            model.FullFlash = full;
            model.Receive(WeatherWire.Encode(WeatherWire.Of(d)));
            // two views: a player's (1.7 m, looking down the street) and a third person (behind and above the marine)
            bool fast = name.StartsWith("rain-fast");
            if (name == "clear-after-rain")
            {
                var wet = new WeatherDirector(WeatherId.Rain); wet.Advance(130);
                model.Receive(WeatherWire.Encode(WeatherWire.Of(wet)));
                cam.GlobalPosition = new Vector3(0f, 1.7f, 18f); cam.LookAt(new Vector3(0f, 1.6f, -20f), Vector3.Up);
                for (int f = 0; f < 240; f++) { var ws = model.State; grade.Frame(env, sun); rig.Update(ws, model.EffectiveIntensity, cam.GlobalPosition, 0f); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
                model.Receive(WeatherWire.Encode(WeatherWire.Of(d)));
            }
            foreach (var (view, pos, look) in fast
                ? new[] { ("player", new Vector3(-6f, 1.7f, 26f), new Vector3(20f, 1.6f, 26f)) }   // looking across the street while moving down it: a sideways move
                : new[] { ("player", new Vector3(0f, 1.7f, 18f), new Vector3(0f, 1.6f, -20f)), ("third", new Vector3(2.2f, 2.6f, 24f), new Vector3(0f, 1.2f, 16f)) })
            {
                cam.GlobalPosition = pos; cam.LookAt(look, Vector3.Up);
                // let the particles fill the air (real time) with the clock running at the chosen moment
                var st = model.State;
                if (fast) rig!.ForceLeadVelocity(name.EndsWith("nolead") ? Vector3.Zero : new Vector3(0f, 0f, -20f));
                for (int f = 0; f < 240; f++)
                {
                    if (fast && f >= 120) { cam.GlobalPosition += new Vector3(0f, 0f, -20f * (float)GetProcessDeltaTime()); cam.LookAt(cam.GlobalPosition + new Vector3(20f, -0.1f, 0f), Vector3.Up); }   // 20 m/s for the last two seconds (an estimate of the top practical sideways speed: a jump-pack boost)
                    grade.Frame(env, sun);
                    rig!.SetShelter(roofed ? 1f : 0f, false); rig!.Update(WeatherClock.At(st.Id, st.Elapsed), model.EffectiveIntensity, cam.GlobalPosition, 0f);
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                grade.Frame(env, sun);
                if (fast) cam.GlobalPosition += new Vector3(0f, 0f, -20f * (float)GetProcessDeltaTime());
                rig!.SetShelter(roofed ? 1f : 0f, false); rig!.Update(WeatherClock.At(st.Id, st.Elapsed), model.EffectiveIntensity, cam.GlobalPosition, 0f);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var img = GetViewport().GetTexture().GetImage();
                string file = Path.Combine(dir, $"{name}-{view}.png");
                var err = img.SavePng(file);
                GD.Print($"STILL {name} {view} {st.Id} {st.Phase} t={st.Elapsed:F1}s intensity {st.Intensity:F2} glow {rig!.GlowAlpha:F3} sky {rig!.SkyCover:F2} fogcards {(rig!.Fogging ? "on" : "off")} rain {(rig!.Raining ? "on" : "off")} lead {rig!.RainEmitterOffset.X:F1},{rig!.RainEmitterOffset.Z:F1} fog x{env.FogDensity / fog0:F2} sun x{sun.LightEnergy / sun0:F2} exposure x{env.TonemapExposure / exp0:F2} ambient x{env.AmbientLightEnergy / amb0:F2} -> {file} ({err})");
            }
        }
        WeatherClientLink.Model = null;
        GD.Print("WEATHER STILLS DONE");
        GetTree().Quit(0);
    }

    /// <summary>
    /// Weather W4 perf aid (<c>--weather-perf &lt;file&gt;</c> on the stills scene; run windowed on the hidden desktop with <c>--lighting off|low|medium|high</c> to pick the preset): the stage with no weather, then each
    /// preset at its peak (and the Thunderstorm under a roof), vsync off, 90 warm-up frames and 400 measured; prints one PERF line per case (mean and 95th percentile wall frame, the engine's own CPU and GPU render time, the weather's
    /// per-frame script cost) and writes the same lines to the file. No trim runs here: this is the full cost. The wall time includes everything the machine does that moment, so the delta over the none row is what counts.
    /// </summary>
    async Task RunPerf(Godot.Environment env, DirectionalLight3D sun, Camera3D cam, string[] args)
    {
        string file = "";
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--weather-perf") file = args[i + 1];
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var vp = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(vp, true);
        var grade = new LightingGradeView(); var model = new WeatherClientModel(); WeatherClientLink.Model = model;
        cam.GlobalPosition = new Vector3(0f, 1.7f, 18f); cam.LookAt(new Vector3(0f, 1.6f, -20f), Vector3.Up);
        var cases = new (string Name, WeatherId Id, double At, bool Roof)[]
        {
            ("none", WeatherId.None, 0, false), ("none-again", WeatherId.None, 0, false),
            ("rain-peak", WeatherId.Rain, 130, false), ("thunderstorm-peak", WeatherId.Thunderstorm, 135, false),
            ("thunderstorm-under-roof", WeatherId.Thunderstorm, 135, true),
            ("squall-peak", WeatherId.AshSquall, 60 + 45 + 40, false), ("embers", WeatherId.EmberWind, 150, false),
            ("lowfog-peak", WeatherId.LowFog, 150, false), ("clear", WeatherId.Clear, 150, false),   // the weather finish: the ground fog cards, and Clear (nothing added)
        };
        // weather-ground-1213: the canopy of the stage's collision (the street's ground and buildings; GroundStageBoxes), as a real map has one; --no-canopy measures without it
        bool useCanopy = Array.IndexOf(args, "--no-canopy") < 0;
        var gameSpace = new Node3D { Transform = new Transform3D(GameToGodot, Vector3.Zero) }; AddChild(gameSpace);
        var canopy = new WeatherCanopy(GroundStageCollision()); var canopyTex = new WeatherCanopyTexture();
        if (useCanopy)
        {
            var g = gameSpace.Transform.AffineInverse() * cam.GlobalPosition; canopy.Request(g.X, g.Y);
            var cw = Stopwatch.StartNew();
            while (canopy.Busy && cw.Elapsed.TotalSeconds < 60) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            canopyTex.Update(canopy, gameSpace.GlobalTransform, cam.GlobalPosition, 1.0);
        }
        var lines = new System.Collections.Generic.List<string>();
        string header = $"PERF canopy {(useCanopy ? $"on ({canopy.Built} tiles, mean {canopy.MeanTileMs:F1} ms a tile on the worker)" : "off")} preset {MapLightingView.Preset} safe {SafeMode.Active} scale {WeatherRig.QualityScale():F2} renderer {RenderingServer.GetCurrentRenderingMethod()} window {GetWindow().Size.X}x{GetWindow().Size.Y} frames 400";
        lines.Add(header); GD.Print(header);
        foreach (var (name, id, at, roof) in cases)
        {
            var rig = new WeatherRig { Canopy = useCanopy ? canopyTex : null }; AddChild(rig);
            if (_roof is not null) _roof.Visible = roof;
            var d = new WeatherDirector(id); d.Advance(at); model.Receive(WeatherWire.Encode(WeatherWire.Of(d)));
            var times = new System.Collections.Generic.List<double>(400); double cpu = 0, gpu = 0, script = 0;
            var sw = new Stopwatch();
            for (int f = 0; f < 490; f++)
            {
                var st = model.State;
                sw.Restart();
                grade.Frame(env, sun);
                rig.SetShelter(roof ? 1f : 0f, false);
                if (useCanopy) canopyTex.Update(canopy, gameSpace.GlobalTransform, cam.GlobalPosition, GetProcessDeltaTime());
                rig.Update(WeatherClock.At(st.Id, st.Elapsed), model.EffectiveIntensity, cam.GlobalPosition);
                sw.Stop();
                double t0 = Time.GetTicksUsec();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (f >= 90) { times.Add(Time.GetTicksUsec() - t0); cpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(vp); gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp); script += sw.Elapsed.TotalMilliseconds; }
            }
            var sorted = times.OrderBy(x => x).ToArray();
            string line = $"PERF {name,-24} particles {rig.ParticleTotal,5} frame mean {times.Average() / 1000:F3} ms p95 {sorted[(int)(sorted.Length * 0.95)] / 1000:F3} ms | render cpu {cpu / times.Count:F3} ms gpu {gpu / times.Count:F3} ms | weather script {script / times.Count:F4} ms";
            lines.Add(line); GD.Print(line);
            rig.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        canopy.Dispose();
        WeatherClientLink.Model = null;
        if (file.Length > 0) { try { File.WriteAllLines(file, lines); } catch (Exception e) { GD.Print("perf file not written: " + e.Message); } }
        GD.Print("WEATHER PERF DONE");
        GetTree().Quit(0);
    }

    void BuildStage()
    {
        var ground = new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(400f, 400f) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.29f, 0.26f), Roughness = 1f } };
        AddChild(ground);
        var wall = new StandardMaterial3D { AlbedoColor = new Color(0.42f, 0.38f, 0.34f), Roughness = 0.95f };
        for (int i = 0; i < 12; i++)
        {
            float z = 30f - i * 14f, h = 9f + (i % 3) * 4f;
            AddBox(new Vector3(-11f, h / 2, z), new Vector3(8f, h, 11f), wall);
            AddBox(new Vector3(11f, h / 2, z - 3f), new Vector3(8f, h + 2f, 11f), wall);
        }
        // stand-in marines (capsules): friendly blue, the objective beacon amber
        var blue = new StandardMaterial3D { AlbedoColor = new Color(0.15f, 0.30f, 0.75f), Roughness = 0.6f };
        foreach (var p in new[] { new Vector3(0f, 1f, 16f), new Vector3(-2f, 1f, 5f), new Vector3(2.5f, 1f, -4f) })
            AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.45f, Height = 1.9f }, MaterialOverride = blue, Position = p });
        _roof = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(14f, 0.3f, 24f) }, MaterialOverride = wall, Position = new Vector3(0f, 3.4f, 14f), Visible = false };
        AddChild(_roof);
        AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.15f, BottomRadius = 0.15f, Height = 30f }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(1f, 0.7f, 0.1f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded }, Position = new Vector3(0f, 15f, -30f) });
    }

    void AddBox(Vector3 at, Vector3 size, Material m) => AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = m, Position = at });

    // ---- weather-ground-1213: the ground stage (a ledge, a roof with open sides, a stair) and its synthetic collision, so the real canopy code runs ----

    /// <summary>Game space (Z up) to the stage's Godot space (Y up): game x is x, game y is -z, game z is y.</summary>
    public static readonly Basis GameToGodot = new(new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, -1f), new Vector3(0f, 1f, 0f));

    /// <summary>
    /// The ground stage's solid boxes in Godot space (min, max): the street's slab, a 6 m platform (x 40..50, z -10..10), a 0.3 m roof at 3.4 m on four posts with open sides (x 56..70, z -12..12), a 15-step stair up
    /// to the platform's height beside it (x 30..40, z 11..15), and the first street's buildings. A placeholder demonstration.
    /// </summary>
    public static System.Collections.Generic.List<(Vector3 Lo, Vector3 Hi)> GroundStageBoxes()
    {
        var b = new System.Collections.Generic.List<(Vector3, Vector3)>
        {
            (new Vector3(-200f, -0.5f, -200f), new Vector3(200f, 0f, 200f)),
            (new Vector3(40f, 0f, -10f), new Vector3(50f, 6f, 10f)),
            (new Vector3(56f, 3.4f, -12f), new Vector3(70f, 3.7f, 12f)),
        };
        foreach (var (x, z) in new[] { (56f, -12f), (69.8f, -12f), (56f, 11.8f), (69.8f, 11.8f) }) b.Add((new Vector3(x, 0f, z), new Vector3(x + 0.2f, 3.4f, z + 0.2f)));
        for (int k = 0; k < 15; k++) b.Add((new Vector3(30f + k * (10f / 15f), 0f, 11f), new Vector3(30f + (k + 1) * (10f / 15f), 0.4f * (k + 1), 15f)));
        for (int i = 0; i < 12; i++)
        {
            float z = 30f - i * 14f, h = 9f + (i % 3) * 4f;
            b.Add((new Vector3(-15f, 0f, z - 5.5f), new Vector3(-7f, h, z + 5.5f)));
            b.Add((new Vector3(7f, 0f, z - 3f - 5.5f), new Vector3(15f, h + 1f, z - 3f + 5.5f)));   // BuildStage's box: h + 2 tall centred at h / 2
        }
        return b;
    }

    /// <summary>The ground stage's collision (game space): the boxes of <see cref="GroundStageBoxes"/>, 12 triangles each.</summary>
    public static SmSim.StaticMesh GroundStageCollision()
    {
        var v = new System.Collections.Generic.List<System.Numerics.Vector3>(); var idx = new System.Collections.Generic.List<int>();
        int[] f = [0, 1, 3, 0, 3, 2, 4, 6, 7, 4, 7, 5, 0, 4, 5, 0, 5, 1, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 5, 7, 1, 7, 3];
        var toGame = new Transform3D(GameToGodot, Vector3.Zero).AffineInverse();
        foreach (var (lo, hi) in GroundStageBoxes())
        {
            var a = toGame * lo; var c = toGame * hi;
            var gl = new System.Numerics.Vector3(MathF.Min(a.X, c.X), MathF.Min(a.Y, c.Y), MathF.Min(a.Z, c.Z));
            var gh = new System.Numerics.Vector3(MathF.Max(a.X, c.X), MathF.Max(a.Y, c.Y), MathF.Max(a.Z, c.Z));
            int b0 = v.Count;
            for (int k = 0; k < 8; k++) v.Add(new System.Numerics.Vector3((k & 1) == 0 ? gl.X : gh.X, (k & 2) == 0 ? gl.Y : gh.Y, (k & 4) == 0 ? gl.Z : gh.Z));
            foreach (int i in f) idx.Add(b0 + i);
        }
        return new SmSim.StaticMesh(v.ToArray(), idx.ToArray());
    }

    static readonly (string Name, WeatherId Id, double At, bool Full)[] GroundMoments =
    [
        ("rain", WeatherId.Rain, 130, false),
        ("thunderstorm-strike", WeatherId.Thunderstorm, -1, false),        // a strike's flash at its peak, the reduced setting (the default)
        ("thunderstorm-strike-full", WeatherId.Thunderstorm, -1, true),    // the same with the full setting
        ("thunderstorm-between", WeatherId.Thunderstorm, -2, false),
        ("lowfog", WeatherId.LowFog, 150, false),
        ("squall", WeatherId.AshSquall, 60 + 45 + 40, false),
        ("embers", WeatherId.EmberWind, 150, false),
    ];

    /// <summary>
    /// Review B1 evidence (<c>--weather-stills-ground --walk --moments lowfog|squall [--no-canopy]</c>, recorded with Godot's <c>--write-movie</c> and <c>--fixed-fps 30</c>): the camera walks the street, climbs the stair, crosses to
    /// the platform, drops 6 m off its edge and walks on (about 17 s), the floor under it from the canopy each frame, so a ground layer that followed the player's floor would visibly sink or float.
    /// </summary>
    async Task RunWalk(Godot.Environment env, DirectionalLight3D sun, Camera3D cam, WeatherCanopy canopy, WeatherCanopyTexture texture, Node3D gameSpace, bool noCanopy, string? only, LightingGradeView grade, WeatherClientModel model)
    {
        var moment = Array.Find(GroundMoments, m => only is null || only.Contains("," + m.Name + ","));
        var d = new WeatherDirector(moment.Id); d.Advance(moment.At < 0 ? 130 : moment.At);
        model.Receive(WeatherWire.Encode(WeatherWire.Of(d)));
        var rig = new WeatherRig(); AddChild(rig);
        (Vector3 P, float T)[] path = [(new Vector3(22f, 1.7f, 13f), 0f), (new Vector3(29.5f, 1.7f, 13f), 2.5f), (new Vector3(40f, 7.7f, 13f), 6.5f), (new Vector3(45f, 7.7f, 6f), 8.5f), (new Vector3(41f, 7.7f, 0f), 10.5f),
            (new Vector3(38.5f, 7.7f, 0f), 11.3f), (new Vector3(37.5f, 1.7f, 0f), 11.9f), (new Vector3(28f, 1.7f, -6f), 15.5f), (new Vector3(26f, 1.7f, -8f), 17f)];
        int frames = (int)(17.5 * 30);
        var st = model.State;
        for (int f = 0; f < frames; f++)
        {
            float t = f / 30f;
            int k = 0; while (k + 2 < path.Length && path[k + 1].T < t) k++;
            float u = Math.Clamp((t - path[k].T) / Math.Max(0.01f, path[k + 1].T - path[k].T), 0f, 1f);
            var pos = path[k].P.Lerp(path[k + 1].P, u);
            var ahead = path[Math.Min(path.Length - 1, k + 1)].P;
            cam.GlobalPosition = pos;
            var look = new Vector3(ahead.X - pos.X, 0f, ahead.Z - pos.Z);
            if (look.LengthSquared() < 0.01f) look = new Vector3(-1f, 0f, 0f);
            cam.LookAt(pos + look.Normalized() * 10f + new Vector3(0f, -2.5f, 0f), Vector3.Up);
            texture.Update(canopy, gameSpace.GlobalTransform, pos, 1.0 / 30);
            rig.Canopy = noCanopy ? null : texture;
            float h = texture.HeightAt(pos.X, pos.Z);
            float ground = h > WeatherFieldWrap.CanopyUnknown && h < pos.Y ? h : pos.Y - 1.7f;
            grade.Frame(env, sun);
            rig.SetShelter(0f, false);
            rig.Update(WeatherClock.At(st.Id, st.Elapsed), model.EffectiveIntensity, pos, ground);
            if (f % 30 == 0) GD.Print($"WALK t={t:F1}s cam ({pos.X:F1}, {pos.Y:F1}, {pos.Z:F1}) floor {ground:F1} layout ref {rig.GroundLayoutRef:F1} canopy {(rig.CanopyActive ? "on" : "off")}");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        canopy.Dispose();
        WeatherClientLink.Model = null;
        GD.Print("WEATHER STILLS DONE");
        GetTree().Quit(0);
    }

    /// <summary>The ground stills' views: on the ledge looking out and down, mid-stair, under the roof looking out, outside looking in under the roof (camera, look-at, the shelter W4 would have).</summary>
    static readonly (string Name, Vector3 Pos, Vector3 Look, float Shelter)[] GroundViews =
    [
        ("ledge", new Vector3(41f, 7.7f, 2f), new Vector3(24f, 0.3f, -4f), 0f),   // 1 m from the edge, looking out and down over the street
        ("stairs", new Vector3(35.2f, 3.2f + 1.7f, 13f), new Vector3(24f, 0.4f, 6f), 0f),
        ("roof-out", new Vector3(64f, 1.7f, 2f), new Vector3(80f, 2.2f, -14f), 1f),
        ("roof-in", new Vector3(80f, 1.7f, 10f), new Vector3(62f, 1.4f, 0f), 0f),
    ];

    /// <summary>
    /// Weather-ground-1213 stills (<c>--weather-stills &lt;dir&gt; --weather-stills-ground [--no-canopy] [--moments a,b]</c>): the ground stage (<see cref="GroundStageBoxes"/>) with the canopy built from its synthetic collision by the real
    /// <see cref="WeatherCanopy"/>, each moment from each view; <c>--no-canopy</c> draws the same with the per-viewer shelter instead (the "before": the shelter set by hand under the roof, the ground the floor under the camera).
    /// One STILL line per PNG with the canopy's state.
    /// </summary>
    async Task RunGround(Godot.Environment env, DirectionalLight3D sun, Camera3D cam, string dir, string[] args)
    {
        bool noCanopy = Array.IndexOf(args, "--no-canopy") >= 0;
        string? only = null;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--moments") only = "," + args[i + 1] + ",";
        var stone = new StandardMaterial3D { AlbedoColor = new Color(0.66f, 0.64f, 0.60f), Roughness = 0.95f };   // lighter than the street, so a ledge's edge reads
        foreach (var (lo, hi) in GroundStageBoxes()) if (lo.X >= 29f) AddBox((lo + hi) * 0.5f, hi - lo, stone);   // the new pieces (the street's buildings are drawn by BuildStage)
        var gameSpace = new Node3D { Name = "GameSpace", Transform = new Transform3D(GameToGodot, Vector3.Zero) };
        AddChild(gameSpace);
        var canopy = new WeatherCanopy(GroundStageCollision());
        var texture = new WeatherCanopyTexture();
        var sw = Stopwatch.StartNew();
        foreach (var v in GroundViews) { var g = new Transform3D(GameToGodot, Vector3.Zero).AffineInverse() * v.Pos; canopy.Request(g.X, g.Y); }
        while (canopy.Busy && sw.Elapsed.TotalSeconds < 60) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"STILLS canopy: {canopy.Built} tiles in {sw.Elapsed.TotalMilliseconds:F0} ms (mean {canopy.MeanTileMs:F1} ms a tile){(noCanopy ? "; not used (--no-canopy)" : "")}");
        var grade = new LightingGradeView();
        var model = new WeatherClientModel();
        WeatherClientLink.Model = model;
        double strike = WeatherPlan.StrikesIn(120, 400)[0].Time;
        double between = 120; while (WeatherPlan.CloudGlow(between) > 0f || WeatherPlan.ReducedFlash(between) > 0f) between += 0.5;
        if (Array.IndexOf(args, "--walk") >= 0) { await RunWalk(env, sun, cam, canopy, texture, gameSpace, noCanopy, only, grade, model); return; }
        foreach (var (name, id, at0, full) in GroundMoments)
        {
            if (only is not null && !only.Contains("," + name + ",")) continue;
            double at = at0 == -1 ? strike : at0 == -2 ? between : at0;
            var d = new WeatherDirector(id); d.Advance(at);
            model.FullFlash = full;
            model.Receive(WeatherWire.Encode(WeatherWire.Of(d)));
            foreach (var (view, pos, look, shelter) in GroundViews)
            {
                var rig = new WeatherRig { FullFlash = full };
                AddChild(rig);
                cam.GlobalPosition = pos; cam.LookAt(look, Vector3.Up);
                var st = model.State;
                float ground = 0f;
                for (int f = 0; f < 242; f++)
                {
                    texture.Update(canopy, gameSpace.GlobalTransform, cam.GlobalPosition, GetProcessDeltaTime());
                    rig.Canopy = noCanopy ? null : texture;
                    float h = texture.HeightAt(pos.X, pos.Z);
                    ground = h > WeatherFieldWrap.CanopyUnknown && h < pos.Y ? h : 0f;   // the floor under the camera (what the view's down-ray finds); under the roof the street
                    if (view == "roof-out") ground = 0f;
                    grade.Frame(env, sun);
                    rig.SetShelter(shelter, false);   // the audio's shelter is the same either way; with the canopy it no longer switches the layers
                    rig.Update(WeatherClock.At(st.Id, st.Elapsed), model.EffectiveIntensity, cam.GlobalPosition, ground);
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                var img = GetViewport().GetTexture().GetImage();
                string file = Path.Combine(dir, $"ground-{name}-{view}{(noCanopy ? "-nocanopy" : "")}.png");
                var err = img.SavePng(file);
                GD.Print($"STILL ground {name} {view} {st.Id} {st.Phase} t={st.Elapsed:F1}s canopy {(rig.CanopyActive ? $"on ({texture.KnownShare * 100:F0} % known)" : "off")} ground {ground:F1} shelter {shelter:F0} bottoms near {rig.BoxBottoms.Near:F1} far {rig.BoxBottoms.Far:F1} glow {rig.GlowAlpha:F3} bolt {rig.BoltEnergy:F2} rain {(rig.Raining ? "on" : "off")} fog {(rig.Fogging ? "on" : "off")} dust {(rig.Dusting ? "on" : "off")} embers {(rig.Embering ? "on" : "off")} {RenderingServer.GetCurrentRenderingMethod()} -> {file} ({err})");
                rig.QueueFree();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
        }
        canopy.Dispose();
        WeatherClientLink.Model = null;
        GD.Print("WEATHER STILLS DONE");
        GetTree().Quit(0);
    }
}

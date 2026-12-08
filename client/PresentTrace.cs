using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Godot;

namespace SmClient;

/// <summary>
/// lighting-1130 timing harness, test aid (<c>--present-trace &lt;file.csv&gt;</c>; never shipped as it is): the raw application-present interval of every frame of
/// the run, from the game's own counter. A time stamp (the high-resolution clock) is taken in <c>RenderingServer.FramePostDraw</c>, which the engine raises on
/// the main thread right after the frame was submitted and presented (the swap-buffers call has returned), so the difference of two stamps is the time
/// between two presents as the application sees it: the same quantity as PresentMon's time between presents. What it does not see: when a frame reached the
/// display, dropped or torn presents, the compositor, and the GPU's busy time (the companion run's <c>--perf-probe</c> has the renderer's own GPU time).
/// Each frame carries its phase: <c>menu</c> (no networked view), <c>loading</c> (the networked view's loading screen is up) or <c>gameplay</c>
/// (everything else of a networked view), so menu and loading time are recorded apart from the gameplay window. The file starts with the frozen setup
/// (build, adapter, driver, CPU, refresh rate, renderer, anti-aliasing, lighting preset, resolution, vsync, frame cap) as <c># key=value</c> lines, written
/// again at the end as they were then. Nothing in the game is changed; per frame it costs one clock read and one array store.
/// </summary>
public sealed partial class PresentTrace : Node
{
    const int Capacity = 4_000_000;   // frames (16 MB each array): over three hours at 300 frames a second
    readonly long[] _stamps = new long[Capacity];
    readonly byte[] _phases = new byte[Capacity];
    int _count;
    byte _phase;   // 0 menu, 1 loading, 2 gameplay
    static readonly string[] PhaseNames = ["menu", "loading", "gameplay"];
    readonly string _path;
    readonly long _start = Stopwatch.GetTimestamp();
    readonly List<(int Frame, string Name)> _marks = new();
    NetworkView? _view;
    double _lookAgain;
    string _setupAtGameplay = "";
    bool _written;
    static PresentTrace? _current;
    bool _everView;            // a networked view has existed: a moment without one is a stage change (loading), not the menu
    bool _hold;                // LoadingHold: added content says its own loading is still drawing (Warfront: the band's drawing steps)
    bool _events;              // --present-trace-events: per-frame counters for the frames that matter (never in a timing run)
    readonly double[] _evPrev = new double[7];
    int _evGc0, _evGc1, _evGc2;
    long _evAlloc, _evLastStamp;
    static readonly Performance.Monitor[] EvMonitors =
    [
        Performance.Monitor.PipelineCompilationsCanvas, Performance.Monitor.PipelineCompilationsMesh, Performance.Monitor.PipelineCompilationsSurface,
        Performance.Monitor.PipelineCompilationsDraw, Performance.Monitor.PipelineCompilationsSpecialization, Performance.Monitor.ObjectNodeCount, Performance.Monitor.ObjectResourceCount,
    ];
    static readonly string[] EvNames = ["pipelines canvas", "mesh", "surface", "draw", "specialization", "nodes", "resources"];
    // --present-trace-sound (lead ruling 3, 2026-11-30; diagnosis runs only): the main-thread time SoundSystem spends in each frame, by part, and what it
    // did in it, as extra columns of the trace. Off by default: SoundSystem then reads one static bool per part and nothing else changes.
    /// <summary>True only with <c>--present-trace-sound</c>: <see cref="SoundSystem"/> times its parts and reports them through <see cref="SoundAdd"/>.</summary>
    public static bool SoundOn;
    public const int SndPost = 0, SndLoad = 1, SndControl = 2, SndStart = 3, SndActive = 4, SndPlay = 5, SndFree = 6, SndPosts = 7, SndLoads = 8, SndStarts = 9, SndPlayers = 10, SndNewPlayers = 11, SndSlots = 12;
    static readonly string[] SndNames = ["snd_post_us", "snd_load_us", "snd_control_us", "snd_start_us", "snd_active_us", "snd_play_us", "snd_free_us", "snd_posts", "snd_loads", "snd_starts", "snd_players", "snd_new_players"];
    const int SndCapacity = 400_000;   // frames with sound columns (over twenty minutes at 300 frames a second); later frames carry zeros
    static readonly long[] SndAcc = new long[SndSlots];
    int[]? _snd;        // SndCapacity x SndSlots: ticks for the time slots (written as microseconds), plain counts for the others
    byte[]? _sndPhys;   // physics ticks the engine ran in the frame
    ulong _sndPhysPrev;
    /// <summary>With <c>--present-trace-events</c>: a frame at least this long (ms) gets an event line even when no pipeline was compiled in it.</summary>
    const double EventFrameMs = 20.0;

    PresentTrace(string path) { _path = path; Name = "PresentTrace"; ProcessMode = ProcessModeEnum.Always; }

    /// <summary>Starts the trace when <c>--present-trace</c> names a file outside the repository (the caller's forbidden folders are checked by path prefix).</summary>
    public static void Start(Node host, Dictionary<string, string?> args, IEnumerable<string> forbidden)
    {
        if (args.GetValueOrDefault("present-trace") is not { Length: > 0 } file) return;
        string full = Path.GetFullPath(file);
        foreach (var dir in forbidden)
            if (full.StartsWith(Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            { GD.PrintErr($"present trace: {full} is inside the repository; give a path outside it"); return; }
        var trace = new PresentTrace(full);
        trace._events = args.ContainsKey("present-trace-events");
        if (args.ContainsKey("present-trace-sound")) { trace._snd = new int[SndCapacity * SndSlots]; trace._sndPhys = new byte[SndCapacity]; SoundOn = true; }
        _current = trace;
        trace.StartExtra(host, args);   // --present-trace-split / -crowd / -dump-at (PresentTrace.Extra.cs)
        host.AddChild(trace);
        RenderingServer.FramePostDraw += trace.Presented;
        GD.Print($"present trace: on, {full}");
    }

    /// <summary>A named mark at the current frame (written as a <c># mark</c> line).</summary>
    public static void Mark(string name) { if (_current is { } t) t._marks.Add((t._count, name)); }

    /// <summary>
    /// Added content's own loading (Warfront: the band's drawing steps, during which the Identify is held) begins or ends: while it is held the frames
    /// are tagged <c>loading</c>, not gameplay. Does nothing without <c>--present-trace</c>.
    /// </summary>
    public static void LoadingHold(bool on, string what) { if (_current is { } t && t._hold != on) { t._hold = on; t._marks.Add((t._count, (on ? "hold " : "release ") + what)); } }

    /// <summary><see cref="SoundSystem"/>'s report for the frame being made (only called while <see cref="SoundOn"/>): ticks for a time slot, a count for the others.</summary>
    public static void SoundAdd(int slot, long value) => SndAcc[slot] += value;

    void Presented()
    {
        if (_count >= Capacity) return;
        _stamps[_count] = Stopwatch.GetTimestamp();
        _phases[_count] = _phase;
        if (_snd is not null)
        {
            if (_count < SndCapacity)
            {
                for (int i = 0; i < SndSlots; i++) _snd[_count * SndSlots + i] = (int)Math.Min(int.MaxValue, SndAcc[i]);
                ulong phys = Engine.GetPhysicsFrames();
                _sndPhys![_count] = (byte)Math.Min(255UL, phys - _sndPhysPrev);
                _sndPhysPrev = phys;
            }
            Array.Clear(SndAcc);
        }
        CommitExtra(_count, _stamps[_count]);
        _count++;
        if (_events) Events();
    }

    /// <summary>
    /// <c>--present-trace-events</c> (diagnosis runs only: several counter reads a frame): a mark for every frame in which the engine compiled a pipeline
    /// or that took <see cref="EventFrameMs"/> or longer, with what changed in it: pipeline compilations by kind, nodes, resources, garbage collections
    /// and the bytes the runtime allocated. It answers "what was built in this hitch frame".
    /// </summary>
    void Events()
    {
        long now = _stamps[_count - 1];
        double ms = _evLastStamp == 0 ? 0 : Stopwatch.GetElapsedTime(_evLastStamp, now).TotalMilliseconds;
        _evLastStamp = now;
        bool compiled = false;
        StringBuilder? sb = null;
        for (int i = 0; i < EvMonitors.Length; i++)
        {
            double v = Performance.GetMonitor(EvMonitors[i]), d = v - _evPrev[i];
            _evPrev[i] = v;
            if (d == 0) continue;
            if (i < 5 && d > 0) compiled = true;
            (sb ??= new StringBuilder()).Append(' ').Append(EvNames[i]).Append(d > 0 ? " +" : " ").Append(d.ToString("0", CultureInfo.InvariantCulture)).Append(';');
        }
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long alloc = GC.GetTotalAllocatedBytes(precise: false);
        if ((compiled || ms >= EventFrameMs) && _count > 1)
            _marks.Add((_count - 1, $"event {Inv(ms, "0.0")} ms:{sb} gc +{g0 - _evGc0}/+{g1 - _evGc1}/+{g2 - _evGc2}; allocated {Inv((alloc - _evAlloc) / 1024.0, "0")} KB"));
        _evGc0 = g0; _evGc1 = g1; _evGc2 = g2; _evAlloc = alloc;
    }

    public override void _Process(double delta)
    {
        if (_view is null || !IsInstanceValid(_view) || !_view.IsInsideTree())
        {
            _view = null;
            _lookAgain -= delta;
            if (_lookAgain <= 0)
            {
                _lookAgain = 0.1;
                _view = GetParent()?.GetChildren().OfType<NetworkView>().FirstOrDefault();
                if (_view is not null) { _everView = true; _hold = false; }
            }
        }
        // Loading: the loading screen is up, or the view is not connected yet (a bot client shows no loading screen), or added content holds its own
        // loading, or a view has existed and there is none right now (a stage change builds a new one). The menu is only "no view has existed yet".
        byte phase = _view is null ? (_everView ? (byte)1 : (byte)0) : (!_view.PerfInWorld || _hold) ? (byte)1 : (byte)2;
        if (phase != _phase)
        {
            _phase = phase;
            _marks.Add((_count, "phase " + PhaseNames[phase]));
            if (phase == 2 && _setupAtGameplay.Length == 0) _setupAtGameplay = Setup();
        }
        ExtraProcess(delta, phase == 2);
    }

    public override void _ExitTree() => Write();

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest || what == NotificationPredelete) Write();
    }

    static string Inv(double v, string f = "0.###") => v.ToString(f, CultureInfo.InvariantCulture);

    /// <summary>The frozen setup as <c># key=value</c> lines.</summary>
    string Setup()
    {
        var sb = new StringBuilder();
        void Line(string k, string v) => sb.Append("# ").Append(k).Append('=').Append(v.Replace('\n', ' ').Replace('\r', ' ')).Append('\n');
        var viewport = GetViewport();
        Line("build", $"{BuildInfo.Version} built {BuildInfo.BuildDate} protocol {BuildInfo.Protocol}");
        Line("build_sha_env", System.Environment.GetEnvironmentVariable("SM_PERF_BUILD_SHA") ?? "");
#if DEBUG
        Line("csharp_configuration", "Debug");
#else
        Line("csharp_configuration", "Release");
#endif
        Line("engine", $"{Engine.GetVersionInfo()["string"]} debug_build={OS.IsDebugBuild()} template={(OS.HasFeature("template") ? "export" : "editor")} standalone={OS.HasFeature("standalone")}");
        Line("adapter", $"{RenderingServer.GetVideoAdapterName()} ({RenderingServer.GetVideoAdapterVendor()}), type {RenderingServer.GetVideoAdapterType()}, api {RenderingServer.GetVideoAdapterApiVersion()}");
        Line("driver", string.Join(" ", OS.GetVideoAdapterDriverInfo()));
        Line("cpu", $"{OS.GetProcessorName()} ({OS.GetProcessorCount()} logical)");
        Line("os", $"{OS.GetName()} {OS.GetVersion()}");
        Line("renderer", $"{RenderingServer.GetCurrentRenderingMethod()} on {RenderingServer.GetCurrentRenderingDriverName()}; {SafeMode.Describe()}");
        int screen = DisplayServer.WindowGetCurrentScreen();
        Line("display", $"screen {screen} {DisplayServer.ScreenGetSize(screen)} at {Inv(DisplayServer.ScreenGetRefreshRate(screen))} Hz, display server {DisplayServer.GetName()}");
        Line("window", $"size {DisplayServer.WindowGetSize()} mode {DisplayServer.WindowGetMode()} position {DisplayServer.WindowGetPosition()} test_window={ModelViewer.TestWindow}");
        var size = viewport.GetVisibleRect().Size;
        Line("resolution", $"viewport {size.X:F0}x{size.Y:F0}, render target {viewport.GetTexture().GetSize()}, 3d scaling {viewport.Scaling3DMode} x{Inv(viewport.Scaling3DScale)}");
        Line("vsync", $"{DisplayServer.WindowGetVsyncMode()}");
        Line("max_fps", $"{Engine.MaxFps}");
        Line("physics_ticks", $"{Engine.PhysicsTicksPerSecond}");
        Line("aa", $"msaa3d {viewport.Msaa3D}, screen space {viewport.ScreenSpaceAA}, taa {viewport.UseTaa}, debanding {viewport.UseDebanding}, mesh lod threshold {Inv(viewport.MeshLodThreshold)}");
        Line("lighting_preset", $"{MapLightingView.Preset} ({MapLightingView.PresetNote})");
        Line("user_dir", Scrub(OS.GetUserDataDir()));   // Godot gives it with forward slashes: Scrub compares both spellings
        Line("args_engine", string.Join(" ", OS.GetCmdlineArgs().TakeWhile(a => a != "--").Select(Scrub)));
        Line("args_client", string.Join(" ", OS.GetCmdlineUserArgs().Select(Scrub)));
        return sb.ToString();
    }

    /// <summary>
    /// No local account path in the trace's header (the files stay private, but they may be quoted). The profile folder is replaced in both
    /// spellings: with backslashes (command-line arguments) and with forward slashes (the engine's own paths, such as the user folder: the first
    /// traces of 2026-11-30 still carry it there, so quote those headers only without their <c>user_dir</c> line).
    /// </summary>
    static string Scrub(string arg)
    {
        string profile = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        if (profile.Length == 0) return arg;
        return arg.Replace(profile, "<profile>", StringComparison.OrdinalIgnoreCase)
                  .Replace(profile.Replace('\\', '/'), "<profile>", StringComparison.OrdinalIgnoreCase);
    }

    void Write()
    {
        if (_written) return;
        _written = true;
        RenderingServer.FramePostDraw -= Presented;
        StopExtra();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using var w = new StreamWriter(_path, false, new UTF8Encoding(false), 1 << 20);
            w.Write("# present-trace 1: application-present intervals from RenderingServer.FramePostDraw (the stamp follows the present call's return)\n");
            w.Write($"# written_utc={DateTime.UtcNow:O}\n");
            w.Write("# --- setup at the first gameplay frame ---\n");
            w.Write(_setupAtGameplay.Length > 0 ? _setupAtGameplay : "# (no gameplay phase was reached)\n");
            w.Write("# --- setup at the end ---\n");
            w.Write(IsInsideTree() ? Setup() : "# (the tree was gone)\n");
            w.Write($"# frames={_count} capacity={Capacity}\n");
            foreach (var (frame, name) in _marks)
            {
                double at = frame < _count ? Stopwatch.GetElapsedTime(_start, _stamps[frame]).TotalMilliseconds : frame > 0 ? Stopwatch.GetElapsedTime(_start, _stamps[_count - 1]).TotalMilliseconds : 0;
                w.Write($"# mark frame={frame} t_ms={Inv(at)} {name}\n");
            }
            w.Write("frame,t_ms,interval_us,phase");
            if (_snd is not null) { w.Write(",physics_ticks,"); w.Write(string.Join(",", SndNames)); }
            WriteExtraHeader(w);
            w.Write('\n');
            double tickUs = 1_000_000.0 / Stopwatch.Frequency;
            for (int i = 0; i < _count; i++)
            {
                double t = Stopwatch.GetElapsedTime(_start, _stamps[i]).TotalMilliseconds;
                long us = i == 0 ? 0 : (long)Math.Round(Stopwatch.GetElapsedTime(_stamps[i - 1], _stamps[i]).TotalMilliseconds * 1000.0);
                w.Write(i); w.Write(','); w.Write(Inv(t)); w.Write(','); w.Write(us); w.Write(','); w.Write(PhaseNames[_phases[i]]);
                if (_snd is not null)
                {
                    bool has = i < SndCapacity;
                    w.Write(','); w.Write(has ? _sndPhys![i] : 0);
                    for (int k = 0; k < SndSlots; k++)
                    {
                        int v = has ? _snd[i * SndSlots + k] : 0;
                        w.Write(',');
                        if (k < SndPosts) w.Write(Inv(v * tickUs, "0.#")); else w.Write(v);
                    }
                }
                WriteExtraRow(w, i, tickUs);
                w.Write('\n');
            }
            GD.Print($"present trace: {_count} frames written to {Scrub(_path)}");
        }
        catch (Exception e) { GD.PrintErr($"present trace: not written: {e.Message}"); }
    }
}

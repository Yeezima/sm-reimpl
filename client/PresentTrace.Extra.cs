using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Godot;

namespace SmClient;

/// <summary>
/// lighting-1130 timing harness, test aids for diagnosis runs (harness branch only, never shipped; all off by default, each needs <c>--present-trace</c>):
/// <list type="bullet">
/// <item><c>--present-trace-split</c>: where a frame's time goes between two presents, as extra columns. Two stamp nodes (<see cref="PresentTraceStamp"/>) run first
/// and last in the engine's process order and in its physics order, and the engine's <c>FramePreDraw</c> gives a fifth stamp:
/// <c>sp_pre_us</c> from the present to the frame's first stamp (when a physics tick runs this includes the engine writing the bodies' transforms back to
/// their nodes), <c>sp_phys_cb_us</c> every node's <c>_PhysicsProcess</c>, <c>sp_phys_step_us</c> from the last physics callback to the next stamp (the physics
/// server's step), <c>sp_proc_us</c> every node's <c>_Process</c> (the networked view's among them), <c>sp_flush_us</c> from the last <c>_Process</c> to
/// <c>FramePreDraw</c> (timers and tweens, the deferred calls, among them the skeletons' updates, freed nodes), <c>sp_draw_us</c> from <c>FramePreDraw</c> to
/// the present (culling, draw lists, submission, the present call), <c>sp_ticks</c> the physics ticks of the frame. The six times add up to the interval.</item>
/// <item><c>--present-trace-crowd</c>: the crowd views' (client/Extras/Musou <c>CrowdView</c>) main-thread time by part and what they did, as extra columns
/// (see <see cref="XNames"/>): the Ork crowd in detail, any other crowd view (the allied guardsmen) as one time and one count.</item>
/// <item><c>--present-trace-dump-at N</c>: once per gameplay stretch, N seconds into it, a <c>TRACE-DUMP</c> block in the log: what registered sources report
/// (the crowd views: far batches per look, empty ones, skinned members by kind), the visible lights and the particle nodes by where they sit in the tree.</item>
/// </list>
/// Off: one static bool read at each hook and nothing else.
/// </summary>
public sealed partial class PresentTrace
{
    /// <summary>True only with <c>--present-trace-split</c> / <c>--present-trace-crowd</c>.</summary>
    public static bool SplitOn, CrowdOn;
    public const int XPre = 0, XPhysCb = 1, XPhysStep = 2, XProc = 3, XFlush = 4, XDraw = 5,
        XcLoop = 6, XcBodies = 7, XcSort = 8, XcDraw = 9, XcUpload = 10, XcOther = 11, XHud = 12, XTimeSlots = 13,
        XTicks = 13, XcItems = 14, XcSkinned = 15, XcPosed = 16, XcPosedBody = 17, XcPosedSame = 18, XcBoneCalls = 19, XcBatches = 20, XcBatchesUsed = 21, XcFloats = 22, XcOtherItems = 23, XHudDraws = 24, XSlots = 25;
    static readonly string[] XNames =
    [
        "sp_pre_us", "sp_phys_cb_us", "sp_phys_step_us", "sp_proc_us", "sp_flush_us", "sp_draw_us",
        "cr_loop_us", "cr_bodies_us", "cr_sort_us", "cr_draw_us", "cr_upload_us", "cr_other_us", "hud_us",
        "sp_ticks", "cr_items", "cr_skinned", "cr_posed", "cr_posed_body", "cr_posed_same", "cr_bone_calls", "cr_batches", "cr_batches_used", "cr_floats", "cr_other_items", "hud_draws",
    ];
    const int XCapacity = 400_000;   // frames with extra columns; later frames carry zeros
    static readonly long[] XAcc = new long[XSlots];
    int[]? _x;
    static long _spLast;
    static int _spTicks;
    double _dumpAt = -1, _stretch;
    bool _dumped;
    /// <summary>What a <c>TRACE-DUMP</c> also prints: a source registers itself while <see cref="DumpWanted"/>.</summary>
    public static readonly List<Func<string>> DumpSources = new();
    public static bool DumpWanted;

    /// <summary>A hook's report for the frame being made: ticks for a time slot, a count for the others.</summary>
    public static void XAdd(int slot, long value) => XAcc[slot] += value;
    /// <summary>Adds the time since <paramref name="since"/> to a time slot and returns now.</summary>
    public static long XLap(int slot, long since) { long now = Stopwatch.GetTimestamp(); XAcc[slot] += now - since; return now; }
    // perf-baseline-1209 (diag only): the HUD canvas items' draw and record time (hud_us) and how many ran (hud_draws), with --present-trace-split.
    public static long HudT0() => SplitOn ? Stopwatch.GetTimestamp() : 0;
    public static void HudLap(long t0) { if (t0 != 0) { XAcc[XHud] += Stopwatch.GetTimestamp() - t0; XAcc[XHudDraws]++; } }

    void StartExtra(Node host, Dictionary<string, string?> args)
    {
        SplitOn = args.ContainsKey("present-trace-split");
        CrowdOn = args.ContainsKey("present-trace-crowd");
        if (args.GetValueOrDefault("present-trace-dump-at") is { Length: > 0 } at && double.TryParse(at, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double seconds) && seconds > 0)
        { _dumpAt = seconds; DumpWanted = true; }
        if (SplitOn || CrowdOn) _x = new int[XCapacity * XSlots];
        if (SplitOn)
        {
            _spLast = Stopwatch.GetTimestamp();
            host.AddChild(new PresentTraceStamp(true));
            host.AddChild(new PresentTraceStamp(false));
            RenderingServer.FramePreDraw += SplitPreDraw;
        }
        if (SplitOn || CrowdOn || _dumpAt > 0) GD.Print($"present trace: extra columns split {SplitOn}, crowd {CrowdOn}; dump at {(_dumpAt > 0 ? Inv(_dumpAt) + " s of a gameplay stretch" : "off")}");
    }

    internal static void SplitPhysics(bool first)
    {
        long now = Stopwatch.GetTimestamp();
        if (first) XAcc[_spTicks == 0 ? XPre : XPhysStep] += now - _spLast;
        else { XAcc[XPhysCb] += now - _spLast; _spTicks++; XAcc[XTicks]++; }
        _spLast = now;
    }

    internal static void SplitProcess(bool first)
    {
        long now = Stopwatch.GetTimestamp();
        if (first) XAcc[_spTicks == 0 ? XPre : XPhysStep] += now - _spLast; else XAcc[XProc] += now - _spLast;
        _spLast = now;
    }

    void SplitPreDraw()
    {
        long now = Stopwatch.GetTimestamp();
        XAcc[XFlush] += now - _spLast;
        _spLast = now;
    }

    /// <summary>At the present: the frame's extra columns are stored and the accumulators cleared (<paramref name="frame"/> is the frame just stamped).</summary>
    void CommitExtra(int frame, long stamp)
    {
        if (_x is null) return;
        if (SplitOn) { XAcc[XDraw] += stamp - _spLast; _spLast = stamp; _spTicks = 0; }
        if (frame < XCapacity) for (int i = 0; i < XSlots; i++) _x[frame * XSlots + i] = (int)Math.Min(int.MaxValue, XAcc[i]);
        Array.Clear(XAcc);
    }

    void WriteExtraHeader(StreamWriter w) { if (_x is not null) { w.Write(','); w.Write(string.Join(",", XNames)); } }

    void WriteExtraRow(StreamWriter w, int i, double tickUs)
    {
        if (_x is null) return;
        bool has = i < XCapacity;
        for (int k = 0; k < XSlots; k++)
        {
            int v = has ? _x[i * XSlots + k] : 0;
            w.Write(',');
            if (k < XTimeSlots) w.Write(Inv(v * tickUs, "0.#")); else w.Write(v);
        }
    }

    void StopExtra() { if (SplitOn) RenderingServer.FramePreDraw -= SplitPreDraw; }

    /// <summary>Each frame: the dump, once per gameplay stretch, <c>--present-trace-dump-at</c> seconds into it.</summary>
    void ExtraProcess(double delta, bool gameplay)
    {
        if (_dumpAt <= 0) return;
        if (!gameplay) { _stretch = 0; _dumped = false; return; }
        _stretch += delta;
        if (_dumped || _stretch < _dumpAt) return;
        _dumped = true;
        try { Dump(); } catch (Exception e) { GD.PrintErr($"TRACE-DUMP failed: {e.GetType().Name}: {e.Message}"); }
    }

    static string Where(Node n, int levels)
    {
        // The node's place: its ancestors' names (digits dropped, so pooled siblings group), nearest last.
        var parts = new List<string>();
        for (Node? p = n.GetParent(); p is not null && parts.Count < levels; p = p.GetParent())
        {
            string name = new string(((string)p.Name).Where(c => !char.IsDigit(c) && c != '@').ToArray());
            parts.Add(name.Length > 0 ? name : p.GetType().Name);
        }
        parts.Reverse();
        return string.Join("/", parts);
    }

    void Dump()
    {
        var sb = new StringBuilder();
        sb.Append($"TRACE-DUMP at {Inv(_stretch, "0.0")} s of the gameplay stretch (frame {_count}):\n");
        foreach (var source in DumpSources)
        {
            string text;
            try { text = source(); } catch (Exception e) { text = $"(a source failed: {e.Message})"; }
            if (text.Length > 0) sb.Append(text.TrimEnd('\n')).Append('\n');
        }
        var lights = new Dictionary<string, (int All, int Visible, int Shadow)>();
        var particles = new Dictionary<string, (int All, int Emitting, int Visible)>();
        int nodes = 0, meshes = 0, meshesVisible = 0, multimeshes = 0, multimeshesVisible = 0, skeletons = 0, players3D = 0;
        var stack = new Stack<Node>();
        stack.Push(GetTree().Root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            nodes++;
            switch (n)
            {
                case Light3D l:
                {
                    string key = $"{l.GetType().Name} under {Where(l, 2)}";
                    var c = lights.GetValueOrDefault(key);
                    bool vis = l.IsVisibleInTree();
                    lights[key] = (c.All + 1, c.Visible + (vis ? 1 : 0), c.Shadow + (vis && l.ShadowEnabled ? 1 : 0));
                    break;
                }
                case GpuParticles3D g:
                {
                    string key = $"GpuParticles3D under {Where(g, 3)}";
                    var c = particles.GetValueOrDefault(key);
                    particles[key] = (c.All + 1, c.Emitting + (g.Emitting ? 1 : 0), c.Visible + (g.IsVisibleInTree() ? 1 : 0));
                    break;
                }
                case CpuParticles3D p:
                {
                    string key = $"CpuParticles3D under {Where(p, 3)}";
                    var c = particles.GetValueOrDefault(key);
                    particles[key] = (c.All + 1, c.Emitting + (p.Emitting ? 1 : 0), c.Visible + (p.IsVisibleInTree() ? 1 : 0));
                    break;
                }
                case MultiMeshInstance3D mm: multimeshes++; if (mm.IsVisibleInTree()) multimeshesVisible++; break;
                case MeshInstance3D mi: meshes++; if (mi.IsVisibleInTree()) meshesVisible++; break;
                case Skeleton3D: skeletons++; break;
                case AudioStreamPlayer3D: players3D++; break;
            }
            foreach (var child in n.GetChildren()) stack.Push(child);
        }
        sb.Append($"  tree: {nodes} nodes; mesh instances {meshes} ({meshesVisible} visible in tree), multimesh instances {multimeshes} ({multimeshesVisible} visible), skeletons {skeletons}, 3D audio players {players3D}\n");
        sb.Append($"  lights: {lights.Values.Sum(v => v.All)} nodes, {lights.Values.Sum(v => v.Visible)} visible in tree, {lights.Values.Sum(v => v.Shadow)} of those with shadows\n");
        foreach (var (key, v) in lights.OrderByDescending(kv => kv.Value.Visible).ThenByDescending(kv => kv.Value.All).Take(20))
            sb.Append($"    {v.Visible,4} visible of {v.All,4} ({v.Shadow} shadowed): {key}\n");
        sb.Append($"  particle nodes: {particles.Values.Sum(v => v.All)}, emitting {particles.Values.Sum(v => v.Emitting)}, visible in tree {particles.Values.Sum(v => v.Visible)}\n");
        foreach (var (key, v) in particles.OrderByDescending(kv => kv.Value.Emitting).ThenByDescending(kv => kv.Value.All).Take(20))
            sb.Append($"    {v.Emitting,4} emitting of {v.All,4} ({v.Visible} visible): {key}\n");
        GD.Print(sb.ToString().TrimEnd('\n'));
    }
}

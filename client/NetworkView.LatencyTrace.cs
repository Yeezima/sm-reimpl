using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;

namespace SmClient;

/// <summary>
/// DIAG ONLY (branch diag/latency-baseline-1209, never merged; test aid, ours): <c>--latency-trace &lt;file prefix&gt;</c> writes the per-frame CPU timeline
/// (<c>&lt;prefix&gt;.frames.csv</c>: frame start, after the client update (input sample, prediction), after the camera is placed (drawn state), process end,
/// the RenderingServer's frame_post_draw (render submit returned), the viewport's measured CPU and GPU render times) and, with <c>--latency-probe</c>, one row
/// per probe trial (<c>&lt;prefix&gt;.trials.csv</c>, frame numbers to join). Also prints an <c>LTRACE settings</c> line (vsync, frame queue, swapchain images,
/// thread model, accumulated input, refresh rate, renderer). <c>--diag-vsync off|on|mailbox|adaptive</c> sets the window's vsync mode at the first frame.
/// Env <c>SM_DIAG_DELAY_MS=&lt;one-way ms&gt;</c> delays every datagram in both directions (DiagDelayTransport) for VM-like links on 127.0.0.1.
/// </summary>
public partial class NetworkView
{
    static readonly string? TracePrefix = ProbeArg("--latency-trace");
    static readonly string? DiagVsync = ProbeArg("--diag-vsync");
    StreamWriter? _traceFrames;
    bool _traceInit;
    long _traceStartUs, _traceAfterUpdateUs, _traceAfterCameraUs, _tracePostDrawUs = -1;
    ulong _traceFrame;
    readonly List<string> _traceRows = new();

    static long NowUs() => (long)Time.GetTicksUsec();

    void TraceFrameStart()
    {
        if (TracePrefix is null && DiagVsync is null) return;
        if (!_traceInit)
        {
            _traceInit = true;
            if (DiagVsync is { } v)
                DisplayServer.WindowSetVsyncMode(v switch { "off" => DisplayServer.VSyncMode.Disabled, "mailbox" => DisplayServer.VSyncMode.Mailbox, "adaptive" => DisplayServer.VSyncMode.Adaptive, _ => DisplayServer.VSyncMode.Enabled });
            if (TracePrefix is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(TracePrefix))!);
                _traceFrames = new StreamWriter(TracePrefix + ".frames.csv", false) { AutoFlush = false };
                _traceFrames.WriteLine("frame,start_us,after_update_us,after_camera_us,proc_end_us,prev_post_draw_us,cpu_render_ms,gpu_render_ms,delta_ms,ticks_run,early_ticks");
                RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
                RenderingServer.FramePostDraw += () => _tracePostDrawUs = NowUs();
            }
            TraceSettings();
        }
        _traceFrame = Engine.GetProcessFrames();
        _traceStartUs = NowUs();
        _traceAfterUpdateUs = _traceAfterCameraUs = -1;
    }

    void TraceSettings()
    {
        static string S(string key) => ProjectSettings.HasSetting(key) ? ProjectSettings.GetSetting(key).ToString() : "(unset)";
        var keys = new[] { "display/window/vsync/vsync_mode", "rendering/rendering_device/vsync/frame_queue_size", "rendering/rendering_device/vsync/swapchain_image_count",
            "rendering/driver/threads/thread_model", "input_devices/buffering/agile_event_flushing", "application/run/max_fps", "rendering/renderer/rendering_method",
            "physics/common/physics_ticks_per_second", "physics/common/max_physics_steps_per_frame", "application/run/low_processor_mode", "rendering/rendering_device/driver" };
        GD.Print("LTRACE settings " + string.Join("; ", keys.Select(k => k + "=" + S(k))) +
            $"; runtime vsync={DisplayServer.WindowGetVsyncMode()} maxfps={Engine.MaxFps} refresh={DisplayServer.ScreenGetRefreshRate():F2} accumulated_input={Input.UseAccumulatedInput}" +
            $" driver={RenderingServer.GetCurrentRenderingDriverName()} method={RenderingServer.GetCurrentRenderingMethod()} adapter='{RenderingServer.GetVideoAdapterName()}' window={DisplayServer.WindowGetSize()} mode={DisplayServer.WindowGetMode()}");
        var extra = ProjectSettings.Singleton.GetPropertyList().Select(p => (string)p["name"]).Where(n => n.Contains("latency", StringComparison.OrdinalIgnoreCase) || n.Contains("frame_queue") || n.Contains("swapchain") || n.Contains("vsync") || n.Contains("frame_pacing")).ToList();
        GD.Print("LTRACE related settings " + string.Join("; ", extra.Select(k => k + "=" + S(k))));
    }

    void TraceAfterUpdate() { if (_traceFrames is not null) _traceAfterUpdateUs = NowUs(); }
    void TraceAfterCamera() { if (_traceFrames is not null) _traceAfterCameraUs = NowUs(); }

    int _traceTicksBefore, _traceEarlyBefore;
    void TraceBeforeUpdate() { if (_traceFrames is not null && _client is not null) { _traceTicksBefore = (int)_client.Tick; _traceEarlyBefore = _client.EarlyTicks; } }

    void TraceFrameEnd(double delta)
    {
        if (_traceFrames is null) return;
        var vp = GetViewport().GetViewportRid();
        int ticks = _client is null ? 0 : (int)_client.Tick - _traceTicksBefore;
        int early = _client is null ? 0 : _client.EarlyTicks - _traceEarlyBefore;
        _traceFrames.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{_traceFrame},{_traceStartUs},{_traceAfterUpdateUs},{_traceAfterCameraUs},{NowUs()},{_tracePostDrawUs},{RenderingServer.ViewportGetMeasuredRenderTimeCpu(vp):F3},{RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp):F3},{delta * 1000:F3},{ticks},{early}"));
    }

    /// <summary>One probe trial as a CSV row (frame numbers are Godot's process frames).</summary>
    void TraceTrial(string kind, ulong deliveredFrame, double? delivered, double? sim, double? feedback, ulong feedbackFrame)
    {
        if (TracePrefix is null) return;
        _traceRows.Add(string.Create(CultureInfo.InvariantCulture, $"{kind},{deliveredFrame},{delivered:F3},{sim:F3},{feedback:F3},{feedbackFrame}"));
    }

    void TraceClose()
    {
        _traceFrames?.Flush(); _traceFrames?.Dispose(); _traceFrames = null;
        if (TracePrefix is not null && _traceRows.Count > 0)
            File.WriteAllLines(TracePrefix + ".trials.csv", new[] { "kind,delivered_frame,delivered_ms,sim_ms,feedback_ms,feedback_frame" }.Concat(_traceRows));
    }
}

/// <summary>DIAG ONLY: delays each datagram by a fixed one-way time in both directions on a background thread (precise to about 1 ms).</summary>
sealed class DiagDelayTransport : SmNet.IClientTransport, IDisposable
{
    readonly SmNet.IClientTransport _inner;
    readonly double _oneWayMs;
    readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    readonly Queue<(double Due, byte[] Packet)> _out = new(), _in = new();
    readonly object _lock = new();
    readonly System.Threading.Thread _thread;
    volatile bool _stop;

    public DiagDelayTransport(SmNet.IClientTransport inner, double oneWayMs)
    {
        _inner = inner; _oneWayMs = oneWayMs;
        _thread = new System.Threading.Thread(Run) { IsBackground = true, Name = "diag-delay", Priority = System.Threading.ThreadPriority.AboveNormal };
        _thread.Start();
    }

    double Now => _clock.Elapsed.TotalMilliseconds;

    public void Send(byte[] packet) { lock (_lock) _out.Enqueue((Now + _oneWayMs, packet)); }

    public bool TryReceive(out byte[] packet)
    {
        lock (_lock)
        {
            if (_in.Count > 0 && _in.Peek().Due <= Now) { packet = _in.Dequeue().Packet; return true; }
        }
        packet = Array.Empty<byte>();
        return false;
    }

    void Run()
    {
        while (!_stop)
        {
            double now = Now;
            while (_inner.TryReceive(out var p)) lock (_lock) _in.Enqueue((now + _oneWayMs, p.ToArray()));
            while (true)
            {
                byte[]? send = null;
                lock (_lock) if (_out.Count > 0 && _out.Peek().Due <= now) send = _out.Dequeue().Packet;
                if (send is null) break;
                _inner.Send(send);
            }
            System.Threading.Thread.Sleep(1);
        }
    }

    public void Dispose() { _stop = true; _thread.Join(200); (_inner as IDisposable)?.Dispose(); }
}

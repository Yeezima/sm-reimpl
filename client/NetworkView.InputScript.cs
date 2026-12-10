using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// TEST AID (QA input script; first written for the pistol hop arm QA, 2026-12-06; kept as a classified test aid by the owner, 2026-12-08 item 8; off by default; docs/commands.md
/// "Input script"). <c>--input-script "t:op;t:op;..."</c> (a human client, windowed or headless): a scripted own-player route played through Godot's own input queue
/// (<see cref="Input.ParseInputEvent"/>, the path of <c>--latency-probe</c>: the real human input path with latch, early tick and prediction), so a
/// capture shows the LOCAL player's own predicted view with real inputs. The script is read by <see cref="InputScriptPlan"/> (engine-free, tested). Times are seconds from the
/// script start (<c>--input-script-start s</c> after connecting alive, default 3). Ops: <c>+KEY</c> / <c>-KEY</c> (a Godot key name: W A S D Shift Ctrl Space X R F G E 1 ...),
/// <c>+LMB</c> / <c>-LMB</c> / <c>+RMB</c> / <c>-RMB</c>, <c>tapLMB</c> / <c>tapRMB</c> (press now, release 0.06 s later; <c>tapLMB0</c>: press and
/// release in the same frame), <c>turn=px</c> (one relative mouse motion), <c>pan=deg_per_s</c> (continuous yaw, 0 stops), <c>mark=name</c> (a log line), <c>quit</c>.
/// Every op is logged as <c>INSCRIPT t=.. frame=.. ms=.. tick=.. op=..</c> (the frame is the process frame, the video frame at --fixed-fps in Movie Maker;
/// ms is Godot's uptime); <c>INSFIRE</c> (each own predicted shot) and <c>INSSAMPLE</c> (each sampled tick with a button; every tick with <c>--input-script-ticks</c>) lines follow,
/// <c>--input-script-fps</c> prints <c>INSFPS</c> lines (frames and seconds over each 2 s) and a total at the end, and <c>--grab-frames &lt;dir&gt;</c> saves the own view as JPEGs.
/// The mouse counts as captured while a script runs (a test window never captures it). Nothing of it runs without <c>--input-script</c>. Test aid, ours.
/// </summary>
public partial class NetworkView
{
    static readonly bool InputScriptOn = OS.GetCmdlineUserArgs().Contains(InputScriptPlan.Flag);   // (own args read: not ProbeArgs, whose partial-file initializer may run later)

    readonly List<InputScriptPlan.Step> _insOps = new();
    int _insIndex;
    double _insStart = -1;
    float _insPanRate;
    long _insFpsFrames, _insTotalFrames; double _insFpsSeconds, _insTotalSeconds; bool _insFps;
    long _insFirstFrame;

    void InputScriptBeforeUpdate(double delta)
    {
        if (!InputScriptOn || _client is null) return;
        if (_insStart < 0)
        {
            double start = double.TryParse(ProbeArg("--input-script-start"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : InputScriptPlan.DefaultStartSeconds;
            if (_client.Status != ClientStatus.Connected || !_client.Predicted.Alive || _connectedFor < start) return;
            _insStart = _connectedFor; _insFps = ProbeArgs.Contains("--input-script-fps"); _insFirstFrame = Engine.GetFramesDrawn();
            var (steps, errors) = InputScriptPlan.Parse(ProbeArg(InputScriptPlan.Flag));   // in time order, equal times as written
            foreach (var error in errors) GD.PrintErr($"INSCRIPT: {error}");
            _insOps.AddRange(steps);
            InputScriptGrabStart();
            GD.Print($"INSCRIPT start: {_insOps.Count} steps at tick {_client.Tick}, frame {Engine.GetFramesDrawn()}, ms {Time.GetTicksMsec()}, early tick {(NoEarlyTick ? "off" : "on")}");
        }
        double t = _connectedFor - _insStart;
        if (_insFps)
        {
            _insFpsFrames++; _insFpsSeconds += delta; _insTotalFrames++; _insTotalSeconds += delta;
            if (_insFpsSeconds >= 2.0) { GD.Print($"INSFPS {_insFpsFrames / _insFpsSeconds:F1} fps over {_insFpsSeconds:F2} s ({_insFpsFrames} frames; total {_insTotalFrames / _insTotalSeconds:F1} fps over {_insTotalSeconds:F1} s)"); _insFpsFrames = 0; _insFpsSeconds = 0; }
        }
        while (_insIndex < _insOps.Count && _insOps[_insIndex].At <= t) InputScriptRun(t, _insOps[_insIndex++]);
        if (_insPanRate != 0f && _camera is not null)
        {
            float px = _insPanRate * (float)delta / (MouseYawPerPixel * MathF.Max(MouseLook, 1e-3f));
            Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(px, 0f) });
        }
    }

    void InputScriptRun(double t, InputScriptPlan.Step step)
    {
        GD.Print($"INSCRIPT t={t:F3} frame={Engine.GetFramesDrawn()} ms={Time.GetTicksMsec()} tick={_client!.Tick} pos={_client.Predicted.Position.X:F2},{_client.Predicted.Position.Y:F2},{_client.Predicted.Position.Z:F2} op={step.Op}");
        static MouseButton Button(InputScriptPlan.Mouse m) => m == InputScriptPlan.Mouse.Left ? MouseButton.Left : MouseButton.Right;
        switch (step.Kind)
        {
            case InputScriptPlan.Kind.Mark: return;
            case InputScriptPlan.Kind.Quit: GetTree().Quit(); return;
            case InputScriptPlan.Kind.Turn: Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(step.Value, 0f) }); return;
            case InputScriptPlan.Kind.Pan: _insPanRate = step.Value * MathF.PI / 180f; return;
            case InputScriptPlan.Kind.Tap:
                var b = Button(step.Button);
                ProbeMouse(b, true);
                if (step.SameFrame) ProbeMouse(b, false);
                else GetTree().CreateTimer(InputScriptPlan.TapSeconds).Timeout += () => ProbeMouse(b, false);
                return;
            case InputScriptPlan.Kind.Press or InputScriptPlan.Kind.Release:
                bool down = step.Kind == InputScriptPlan.Kind.Press;
                if (step.Button != InputScriptPlan.Mouse.None) { ProbeMouse(Button(step.Button), down); return; }
                if (Enum.TryParse<Key>(step.KeyName, true, out var key)) { ProbeKey(key, down); return; }
                break;
        }
        GD.PrintErr($"INSCRIPT: unknown op '{step.Op}'");
    }

    /// <summary>One <c>INSFIRE</c> line per own predicted shot: the sim tick it fired on, the process frame and uptime it was drawn in, the client's current tick, clip and heat.</summary>
    void InputScriptOwnEvents(PlayerState me)
    {
        if (!InputScriptOn || _insStart < 0) return;
        foreach (var (tick, ev) in _frameOwnEvents)
            if (ev.Fired) GD.Print($"INSFIRE shot_tick={tick} frame={Engine.GetFramesDrawn()} ms={Time.GetTicksMsec()} client_tick={_client!.Tick} clip={me.Clip} stage={ev.ShotStage} heat={me.Heat:F2} pos={me.Position.X:F2},{me.Position.Y:F2}");
    }

    /// <summary>One <c>INSSAMPLE</c> line per sampled tick that carries a button (live or replayed): the tick, the buttons, the frame and uptime, the client's tick and whether it was an early tick.</summary>
    void InputScriptSampled(PlayerInput input)
    {
        if (!InputScriptOn || _insStart < 0 || (input.Buttons == InputButtons.None && !ProbeArgs.Contains("--input-script-ticks"))) return;   // --input-script-ticks: every sampled tick, not only those with a button
        GD.Print($"INSSAMPLE tick={input.Tick} buttons={input.Buttons} move={input.MoveX:F1},{input.MoveY:F1} frame={Engine.GetFramesDrawn()} ms={Time.GetTicksMsec()} early={_client!.EarlyTicks} pos={_client.Predicted.Position.X:F2},{_client.Predicted.Position.Y:F2}");
    }

    // ---- --grab-frames <dir> [--grab-fps 30] [--grab-quality 0.9]: live own-view capture (frames named f<n>_<uptime ms>_<process frame>.jpg) ----

    static string? GrabDir => ProbeArg("--grab-frames");   // a property: static field initializers of partial files run in no fixed order (ProbeArgs may not exist yet)
    System.Collections.Concurrent.BlockingCollection<(string Path, Image Img)>? _grabQueue;
    System.Threading.Thread? _grabThread;
    ulong _grabNextMs; int _grabCount, _grabDropped; double _grabCostMs; double _grabPeriodMs = 1000.0 / 30.0;
    volatile int _grabSaved;

    void InputScriptGrabStart()
    {
        if (GrabDir is null || _grabQueue is not null) return;
        System.IO.Directory.CreateDirectory(GrabDir);
        if (double.TryParse(ProbeArg("--grab-fps"), NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) && fps > 0) _grabPeriodMs = 1000.0 / fps;
        float quality = float.TryParse(ProbeArg("--grab-quality"), NumberStyles.Float, CultureInfo.InvariantCulture, out var q) ? q : 0.9f;
        _grabQueue = new(64);
        var queue = _grabQueue;
        _grabThread = new System.Threading.Thread(() =>
        {
            foreach (var (path, img) in queue.GetConsumingEnumerable())
            {
                if (img.GetFormat() != Image.Format.Rgb8) img.Convert(Image.Format.Rgb8);
                img.SaveJpg(path, quality); _grabSaved++;
            }
        }) { IsBackground = true, Name = "grab-writer" };
        _grabThread.Start();
        _grabNextMs = Time.GetTicksMsec();
        RenderingServer.FramePostDraw += GrabPostDraw;
        GD.Print($"INSGRAB start: {GrabDir}, {1000.0 / _grabPeriodMs:F0} fps wanted, jpeg quality {quality}, viewport {GetViewport().GetVisibleRect().Size}, ms {Time.GetTicksMsec()}, frame {Engine.GetFramesDrawn()}");
    }

    void GrabPostDraw()
    {
        if (_grabQueue is null || GrabDir is null) return;
        ulong now = Time.GetTicksMsec();
        if (now < _grabNextMs) return;
        _grabNextMs = Math.Max(_grabNextMs + (ulong)_grabPeriodMs, now - (ulong)_grabPeriodMs);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var img = GetViewport().GetTexture().GetImage();
        _grabCostMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        string path = System.IO.Path.Combine(GrabDir, $"f{_grabCount:D5}_{now}_{Engine.GetFramesDrawn()}.jpg");
        if (_grabQueue.TryAdd((path, img))) _grabCount++; else _grabDropped++;
    }

    void InputScriptGrabEnd()
    {
        if (_grabQueue is null) return;
        RenderingServer.FramePostDraw -= GrabPostDraw;
        _grabQueue.CompleteAdding();
        _grabThread?.Join(20000);
        GD.Print($"INSGRAB end: {_grabCount} frames queued, {_grabSaved} written, {_grabDropped} dropped, mean readback {_grabCostMs / Math.Max(1, _grabCount):F1} ms");
        _grabQueue = null;
    }

    void InputScriptEnd()
    {
        InputScriptGrabEnd();
        if (InputScriptOn && _insFps && _insTotalSeconds > 0) GD.Print($"INSFPS total {_insTotalFrames / _insTotalSeconds:F1} fps over {_insTotalSeconds:F1} s ({_insTotalFrames} frames, first script frame {_insFirstFrame})");
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// DIAGNOSIS INSTRUMENT (player-feel batch, Phase 1, branch diag/capture-audio-1129; never merged as it is).
/// <c>--input-script "t:op;t:op;..."</c> (a human client, windowed or headless): a scripted own-player route played through Godot's own input queue
/// (<see cref="Input.ParseInputEvent"/>, the path of <c>--latency-probe</c>: the real human input path with latch, early tick and prediction), so a
/// capture shows the LOCAL player's own predicted view with real inputs. Times are seconds from the script start (<c>--input-script-start s</c>
/// after connecting alive, default 3). Ops: <c>+KEY</c> / <c>-KEY</c> (a Godot key name: W A S D Shift Ctrl Space X R F G E 1 ...),
/// <c>+LMB</c> / <c>-LMB</c> / <c>+RMB</c> / <c>-RMB</c>, <c>tapLMB</c> / <c>tapRMB</c> (press now, release 0.06 s later; <c>tapLMB0</c>: press and
/// release in the same frame), <c>turn=px</c> (one relative mouse motion), <c>pan=deg_per_s</c> (continuous yaw, 0 stops), <c>mark=name</c> (a log line).
/// Every op is logged as <c>INSCRIPT t=.. frame=.. ms=.. tick=.. op=..</c> (the frame is the process frame, the video frame at --fixed-fps in Movie Maker;
/// ms is Godot's uptime), and <c>--input-script-fps</c> prints <c>INSFPS</c> lines (frames and seconds over each 2 s) and a total at the end. The mouse
/// counts as captured while a script runs (a test window never captures it). Test aid, ours.
/// </summary>
public partial class NetworkView
{
    static readonly bool InputScriptOn = OS.GetCmdlineUserArgs().Contains("--input-script");   // (own args read: not ProbeArgs, whose partial-file initializer may run later)

    readonly List<(double At, string Op)> _insOps = new();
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
            double start = double.TryParse(ProbeArg("--input-script-start"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 3.0;
            if (_client.Status != ClientStatus.Connected || !_client.Predicted.Alive || _connectedFor < start) return;
            _insStart = _connectedFor; _insFps = ProbeArgs.Contains("--input-script-fps"); _insFirstFrame = Engine.GetFramesDrawn();
            foreach (var part in (ProbeArg("--input-script") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int colon = part.IndexOf(':');
                if (colon > 0 && double.TryParse(part[..colon], NumberStyles.Float, CultureInfo.InvariantCulture, out var at)) _insOps.Add((at, part[(colon + 1)..].Trim()));
                else GD.PrintErr($"INSCRIPT: cannot read step '{part}'");
            }
            var ordered = _insOps.OrderBy(x => x.At).ToList(); _insOps.Clear(); _insOps.AddRange(ordered);   // stable: equal times keep their order
            InputScriptGrabStart();
            GD.Print($"INSCRIPT start: {_insOps.Count} steps at tick {_client.Tick}, frame {Engine.GetFramesDrawn()}, ms {Time.GetTicksMsec()}, early tick {(NoEarlyTick ? "off" : "on")}");
        }
        double t = _connectedFor - _insStart;
        if (_insFps)
        {
            _insFpsFrames++; _insFpsSeconds += delta; _insTotalFrames++; _insTotalSeconds += delta;
            if (_insFpsSeconds >= 2.0) { GD.Print($"INSFPS {_insFpsFrames / _insFpsSeconds:F1} fps over {_insFpsSeconds:F2} s ({_insFpsFrames} frames; total {_insTotalFrames / _insTotalSeconds:F1} fps over {_insTotalSeconds:F1} s)"); _insFpsFrames = 0; _insFpsSeconds = 0; }
        }
        while (_insIndex < _insOps.Count && _insOps[_insIndex].At <= t) InputScriptRun(t, _insOps[_insIndex++].Op);
        if (_insPanRate != 0f && _camera is not null)
        {
            float px = _insPanRate * (float)delta / (MouseYawPerPixel * MathF.Max(MouseLook, 1e-3f));
            Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(px, 0f) });
        }
    }

    void InputScriptRun(double t, string op)
    {
        GD.Print($"INSCRIPT t={t:F3} frame={Engine.GetFramesDrawn()} ms={Time.GetTicksMsec()} tick={_client!.Tick} pos={_client.Predicted.Position.X:F2},{_client.Predicted.Position.Y:F2},{_client.Predicted.Position.Z:F2} op={op}");
        string o = op.ToLowerInvariant();
        if (o.StartsWith("mark=")) return;
        if (o == "quit") { GetTree().Quit(); return; }
        if (o.StartsWith("tp="))
        {
            // QA aid (hit-signatures, qa branch only): the dev-tools teleport to another player (needs a --dev-tools loopback server). tp=<id>, or tp=other: the first other player alive.
            int id = o[3..] == "other" ? _lastOthers.FirstOrDefault(p => p.Alive).PlayerId : int.TryParse(o[3..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
            bool sent = id > 0 && _client.SendDevCommand(DevCommandKind.Teleport, (byte)DevTeleportKind.Player, true, id);
            GD.Print($"INSCRIPT tp to P{id}: {(sent ? "sent" : "not sent (no player, or not connected)")}");
            return;
        }
        if (o == "face=other")
        {
            // QA aid: one mouse motion that turns the own yaw toward the first other player alive.
            var me = _client.Predicted;
            if (_lastOthers.FirstOrDefault(p => p.Alive) is { PlayerId: > 0 } target)
            {
                float want = MathF.Atan2(-(target.Position.X - me.Position.X), target.Position.Y - me.Position.Y);
                float delta = MathF.IEEERemainder(want - me.Yaw, MathF.Tau);
                float px = -delta / (MouseYawPerPixel * MathF.Max(MouseLook, 1e-3f));
                Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(px, 0f) });
                GD.Print($"INSCRIPT face P{target.PlayerId}: yaw {me.Yaw:F3} -> {want:F3} ({px:F0} px), distance {System.Numerics.Vector3.Distance(me.Position, target.Position):F2} m");
            }
            return;
        }
        if (o.StartsWith("turn=")) { if (float.TryParse(o[5..], NumberStyles.Float, CultureInfo.InvariantCulture, out var px)) Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(px, 0f) }); return; }
        if (o.StartsWith("pan=")) { if (float.TryParse(o[4..], NumberStyles.Float, CultureInfo.InvariantCulture, out var dps)) _insPanRate = dps * MathF.PI / 180f; return; }
        if (o.StartsWith("tap") && (o[3..] is "lmb" or "rmb" or "lmb0" or "rmb0"))
        {
            var b = o[3] == 'l' ? MouseButton.Left : MouseButton.Right;
            ProbeMouse(b, true);
            if (o.EndsWith('0')) ProbeMouse(b, false);
            else GetTree().CreateTimer(0.06).Timeout += () => ProbeMouse(b, false);
            return;
        }
        if (o.Length > 1 && (o[0] is '+' or '-'))
        {
            bool down = o[0] == '+';
            string name = o[1..];
            if (name is "lmb" or "rmb") { ProbeMouse(name == "lmb" ? MouseButton.Left : MouseButton.Right, down); return; }
            if (Enum.TryParse<Key>(name, true, out var key)) { ProbeKey(key, down); return; }
        }
        GD.PrintErr($"INSCRIPT: unknown op '{op}'");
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

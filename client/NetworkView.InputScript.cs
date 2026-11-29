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
    string _insMap = "";        // DIAG first-tap-1130: the map the running script started on (--input-script-restart-on-join)
    double? _insJoinedAt;       // when the script's start delay began counting

    void InputScriptBeforeUpdate(double delta)
    {
        if (!InputScriptOn || _client is null) return;
        // DIAG first-tap-1130 (Warfront lanes): --input-script-restart-on-join starts the script over whenever the joined map changes (a stage change rejoins, the hub's clock is no use in the
        // lane battle); --input-script-map <prefix> holds the script until a map whose name starts with the prefix (e.g. wf_a). Both off by default.
        string map = _client.MapName ?? "";
        if (_insStart >= 0 && ProbeArgs.Contains("--input-script-restart-on-join") && _client.Status == ClientStatus.Connected && map != _insMap)
        {
            GD.Print($"INSCRIPT restart: map '{_insMap}' -> '{map}' at tick {_client.Tick} (--input-script-restart-on-join), {_insIndex}/{_insOps.Count} steps had run");
            _insStart = -1; _insIndex = 0; _insOps.Clear(); _insPanRate = 0f;
        }
        if (_insStart < 0)
        {
            double start = double.TryParse(ProbeArg("--input-script-start"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 3.0;
            if (_client.Status != ClientStatus.Connected || !_client.Predicted.Alive) return;
            string? wanted = ProbeArg("--input-script-map");
            if (wanted is { Length: > 0 } && !map.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)) return;
            // With either aid the start delay counts from the first living frame on this map (a restart after a stage change waits its own delay); without them from the connect, as before.
            bool joinRelative = wanted is { Length: > 0 } || ProbeArgs.Contains("--input-script-restart-on-join");
            _insJoinedAt ??= joinRelative ? _connectedFor : 0.0;
            if (_connectedFor - _insJoinedAt.Value < start) return;
            _insMap = map; _insJoinedAt = null;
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
        // DIAG first-tap-1130: pad ops through Godot's input queue (the --pad-test path): +PAD:<JoyButton> / -PAD:<JoyButton> (A, B, X, Y, LeftStick, ...), axis:<JoyAxis>=<value> (LeftX, LeftY, TriggerRight, ...; RT and LT alias the triggers).
        if (o.Length > 5 && (o[0] is '+' or '-') && o[1..].StartsWith("pad:"))
        {
            if (Enum.TryParse<JoyButton>(op.Trim()[5..], true, out var button)) { Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = button, Pressed = o[0] == '+', Pressure = o[0] == '+' ? 1f : 0f }); return; }
            GD.PrintErr($"INSCRIPT: unknown pad button in '{op}'"); return;
        }
        if (o.StartsWith("axis:") && o.IndexOf('=') is var eq and > 5)
        {
            string axisName = op.Trim()[5..eq] switch { var a when a.Equals("RT", StringComparison.OrdinalIgnoreCase) => "TriggerRight", var a when a.Equals("LT", StringComparison.OrdinalIgnoreCase) => "TriggerLeft", var a => a };
            if (Enum.TryParse<JoyAxis>(axisName, true, out var axis) && float.TryParse(o[(eq + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            { Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = axis, AxisValue = value }); return; }
            GD.PrintErr($"INSCRIPT: cannot read axis op '{op}'"); return;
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
    // DIAG first-tap-1130: the frame's own shots wait until the characters are placed (InputScriptAfterPlace), so INSFIRE can name the pose, the recoil and the barrel's error on the fire frame.
    readonly List<(uint Tick, SelfEvents Ev, bool MeleeBefore)> _insFirePending = new();

    void InputScriptOwnEvents(PlayerState me)
    {
        if (!InputScriptOn || _insStart < 0) return;
        foreach (var (tick, ev) in _frameOwnEvents)
            if (ev.Fired) _insFirePending.Add((tick, ev, _meleeMode.Active));
    }

    /// <summary>
    /// DIAG first-tap-1130: once a frame after the characters are placed: one <c>INSFIRE</c> line per own predicted shot of this frame (the sim tick it fired on, the frame and uptime it was drawn in,
    /// the client's tick, clip, stage, heat), plus <c>recoil</c> (the recoil layer restarted this frame), <c>pose</c> (hip, aim, clip or other after placement), <c>melee_mode</c> (before -> after),
    /// <c>muzzle_err</c> (barrel against the aim, degrees), <c>ready</c> (ReadyTicks) and <c>sprint</c> (above run speed).
    /// </summary>
    void InputScriptAfterPlace(PlayerState me)
    {
        if (_insFirePending.Count == 0 || _client is null) return;
        var own = HipOf(_client.PlayerId);
        string pose = _local?.StanceKey is null ? "clip" : me.Aiming || own.Kind == PoseKind.Aim ? "aim" : own.Kind == PoseKind.Hip ? "hip" : "other";
        string muzzle = "-";
        if (_gameSpace is not null && MuzzleWorld(_client.PlayerId) is { } m)
        {
            var aim = Combat.AimDirection(me.Yaw, me.Pitch);
            muzzle = Mathf.RadToDeg(m.Direction.AngleTo((_gameSpace.Basis * new Vector3(aim.X, aim.Y, aim.Z)).Normalized())).ToString("F1", CultureInfo.InvariantCulture);
        }
        float speed = MathF.Sqrt(me.Velocity.X * me.Velocity.X + me.Velocity.Y * me.Velocity.Y);
        int sprint = _config is not null && speed > _config.RunSpeed + 0.25f ? 1 : 0;
        // The melee mode is stepped when the input is sampled (MeleeOrbitInput), before the shot is predicted: read it per sampled tick (the tick before the shot's against the shot's own),
        // not at the drain, which already sees the mode the fire edge left (QA 2026-11-30 saw 0->0 on every block J shot from that).
        string ModeAt(uint k) => _insModeByTick.TryGetValue(k, out var on) ? (on ? "1" : "0") : "?";
        foreach (var (tick, ev, _) in _insFirePending)
            GD.Print($"INSFIRE shot_tick={tick} frame={Engine.GetFramesDrawn()} ms={Time.GetTicksMsec()} client_tick={_client.Tick} clip={me.Clip} stage={ev.ShotStage} heat={me.Heat:F2} pos={me.Position.X:F2},{me.Position.Y:F2}"
                + $" recoil={(own.RecoilAt == _connectedFor ? 1 : 0)} pose={pose} melee_mode={ModeAt(tick - 1)}->{ModeAt(tick)} muzzle_err={muzzle} ready={me.ReadyTicks} sprint={sprint}");
        _insFirePending.Clear();
    }

    PlayerState? _insLastSampled;
    readonly Dictionary<uint, bool> _insModeByTick = new();

    /// <summary>
    /// One <c>INSSAMPLE</c> line per sampled tick that carries a button (live or replayed): the tick, the buttons, the frame and uptime, the client's tick and whether it was an early tick; DIAG
    /// first-tap-1130 adds <c>evade jump grounded speed</c> of the predicted state, and one <c>INSWALL</c> line when an evade ends before its clip's end (a wall hit, or a cut).
    /// </summary>
    void InputScriptSampled(PlayerInput input)
    {
        if (!InputScriptOn || _insStart < 0 || _client is null) return;
        _insModeByTick[input.Tick] = _meleeMode.Active;   // the mode after this sampled tick's step (read by INSFIRE)
        if (_insModeByTick.Count > 600) foreach (var old in _insModeByTick.Keys.Where(k => k + 300 < input.Tick).ToList()) _insModeByTick.Remove(old);
        var p = _client.Predicted;
        if (_insLastSampled is { EvadeTicks: > 0 } last && p.EvadeTicks == 0 && _config is not null && Evade.Move(last, _config) is { } move
            && Evade.Time(last, _config) + _config.TickSeconds + 1e-4f < move.Duration)
            GD.Print($"INSWALL tick={input.Tick} evade_ticks={last.EvadeTicks} at={Evade.Time(last, _config):F3}s of {move.Duration:F3}s grounded={(p.Grounded ? 1 : 0)} jump={p.Jump} pos={p.Position.X:F2},{p.Position.Y:F2},{p.Position.Z:F2}");
        _insLastSampled = p;
        if (input.Buttons == InputButtons.None && !ProbeArgs.Contains("--input-script-ticks")) return;   // --input-script-ticks: every sampled tick, not only those with a button
        float speed = MathF.Sqrt(p.Velocity.X * p.Velocity.X + p.Velocity.Y * p.Velocity.Y);
        GD.Print($"INSSAMPLE tick={input.Tick} buttons={input.Buttons} move={input.MoveX:F1},{input.MoveY:F1} frame={Engine.GetFramesDrawn()} ms={Time.GetTicksMsec()} early={_client.EarlyTicks} pos={p.Position.X:F2},{p.Position.Y:F2}"
            + $" evade={p.EvadeTicks} jump={p.Jump} grounded={(p.Grounded ? 1 : 0)} speed={speed:F2}");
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

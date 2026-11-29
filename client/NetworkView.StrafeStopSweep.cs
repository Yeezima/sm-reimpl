using System;
using Godot;
using SmSim;

namespace SmClient;

/// <summary>
/// Test aid (player feel item 2; off by default): <c>--strafe-stop-sweep</c> with <c>--bot --bot-gait</c>. The own bot alternates left-right-left (or right-left-right) strafes
/// at a fixed view and releases the stick, with the last segment's length varied so the stop lands on either foot, first relaxed, then with Aim held, then in the ready run (a trigger
/// tap). Each input tick is printed as an SSIN line (tick, leg, stick, buttons) for the per-frame <c>--feel-trace</c>. No effect on the simulation or the protocol.
/// </summary>
public partial class NetworkView
{
    static readonly bool StrafeStopSweepOn = OS.GetCmdlineUserArgs().Contains("--strafe-stop-sweep");

    static TransitionLeg StrafeLeg(string name, float first, float last, InputButtons hold, InputButtons press, float seg, float lastSeg) =>
        new(name, [Seg(seg, first, 0, hold, press), Seg(seg, -first, 0, hold), Seg(lastSeg, first, 0, hold), Seg(2.2f, 0, 0, hold)]);

    static readonly TransitionLeg[] StrafeStopLegs = BuildStrafeStopLegs();

    /// <summary>
    /// The legs: per pass (<c>--strafe-stop-repeat n</c>, default 1) the modes relaxed, aim and ready, per mode the last strafe's lengths (<c>--strafe-stop-lasts a:b:step</c> seconds, default
    /// 0.50:0.95:0.05, ten lengths) and per length both directions. One pass of the default is 60 stops; <c>0.5:0.8:0.1</c> gives the transitions diagnosis's 24 legs in its order.
    /// </summary>
    static TransitionLeg[] BuildStrafeStopLegs()
    {
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var lasts = new System.Collections.Generic.List<float>();
        float a = 0.50f, b = 0.95f, step = 0.05f;
        if (Arg("--strafe-stop-lasts") is { } spec && spec.Split(':') is { Length: 3 } p
            && float.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float pa)
            && float.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float pb)
            && float.TryParse(p[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float ps) && ps > 0f && pb >= pa && pa > 0f)
        { a = pa; b = pb; step = ps; }
        for (int i = 0; i < 100 && a + i * step <= b + 1e-4f; i++) lasts.Add(MathF.Round((a + i * step) * 1000f) / 1000f);
        int repeat = Arg("--strafe-stop-repeat") is { } r && int.TryParse(r, out int n) ? Math.Clamp(n, 1, 20) : 1;
        var legs = new System.Collections.Generic.List<TransitionLeg>();
        for (int pass = 0; pass < repeat; pass++)
            foreach (var (mode, hold, press) in new[] { ("relaxed", InputButtons.None, InputButtons.None), ("aim", InputButtons.Aim, InputButtons.None), ("ready", InputButtons.None, InputButtons.Fire) })
                foreach (float last in lasts)
                {
                    legs.Add(StrafeLeg($"{mode} L-R-L last {last:F2}", -1f, -1f, hold, press, 0.6f, last));
                    legs.Add(StrafeLeg($"{mode} R-L-R last {last:F2}", 1f, 1f, hold, press, 0.6f, last));
                }
        return legs.ToArray();
    }

    int _ssLeg = -1, _ssSegment, _ssPhase = 2;
    bool _ssStarted;   // _ssPhase: 0 the leg, 1 back to the start, 2 rest
    uint _ssTick;
    public static string StrafeSweepLeg = "";

    PlayerInput BotStrafeStopInput(uint tick)
    {
        var me = _client!.Predicted;
        float dt = _config!.TickSeconds;
        if (_gaitHome is null && me.Alive)
        {
            _gaitHome = new System.Numerics.Vector2(me.Position.X, me.Position.Y);
            GD.Print($"SSWEEP home {me.Position.X:F2},{me.Position.Y:F2} facing yaw {me.Yaw:F2}");
        }
        if (!_ssStarted && me.Alive) { _ssStarted = true; _ssPhase = 2; _ssTick = tick; }   // 1.5 s of standing first
        var leg = StrafeStopLegs[Math.Max(0, _ssLeg) % StrafeStopLegs.Length];
        double inSeg = (tick - _ssTick) * (double)dt;
        float x = 0f, y = 0f;
        var buttons = InputButtons.None;
        string phase = "rest";
        switch (_ssPhase)
        {
            case 0:
            {
                var seg = leg.Segments[_ssSegment];
                x = seg.X; y = seg.Y; buttons = seg.Hold;
                if (inSeg < dt * 1.5) buttons |= seg.Press;
                phase = "seg" + _ssSegment;
                if (inSeg + dt * 0.5 >= seg.Seconds)
                {
                    _ssTick = tick + 1;
                    if (++_ssSegment >= leg.Segments.Length) { _ssSegment = 0; _ssPhase = 1; }
                }
                break;
            }
            case 1:
            {
                phase = "home";
                bool home = true;
                if (_gaitHome is { } h)
                {
                    var off = new System.Numerics.Vector2(h.X - me.Position.X, h.Y - me.Position.Y);
                    home = off.LengthSquared() < 0.4f * 0.4f;
                    if (!home)
                    {
                        var forward = new System.Numerics.Vector2(-MathF.Sin(_yaw), MathF.Cos(_yaw));
                        var right = new System.Numerics.Vector2(forward.Y, -forward.X);
                        var d = System.Numerics.Vector2.Normalize(off);
                        x = System.Numerics.Vector2.Dot(d, right) * 0.5f; y = System.Numerics.Vector2.Dot(d, forward) * 0.5f;
                    }
                }
                if ((home && inSeg > 0.3) || inSeg > 6.0) { _ssPhase = 2; _ssTick = tick; }
                break;
            }
            default:
                if (inSeg >= 1.5)
                {
                    _ssLeg++;
                    if (_ssLeg >= StrafeStopLegs.Length) { GD.Print($"SSWEEP done at t {_connectedFor:F2}"); GetTree().Quit(0); _ssLeg = StrafeStopLegs.Length - 1; _ssPhase = 2; _ssTick = tick; return new PlayerInput(tick, 0f, 0f, _yaw, InputButtons.None, 0f); }
                    _ssPhase = 0; _ssTick = tick; _ssSegment = 0;
                    leg = StrafeStopLegs[_ssLeg];
                    GD.Print($"SSWEEP leg {_ssLeg} {leg.Name} at t {_connectedFor:F3} tick {tick}");
                }
                break;
        }
        if (!me.Alive) { x = 0f; y = 0f; buttons = InputButtons.None; }
        StrafeSweepLeg = _ssLeg < 0 ? "pre" : $"{_ssLeg}:{phase}";
        if (FeelTrace.Enabled) FeelTrace.Input(tick, StrafeSweepLeg, x, y, buttons);
        return new PlayerInput(tick, x, y, _yaw, buttons, 0f);
    }
}

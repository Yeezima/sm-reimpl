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
    /// <c>--strafe-stop-legs base|extra|all</c> (default base): extra adds per mode the review's legs, a re-press inside the settle after a 0.10, 0.20 or 0.35 s gap (same key or the other key,
    /// both sides: 12) and a forward run of 0.8, 1.2 or 1.6 s (3); one pass of extra alone is 45 legs.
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
        string which = Arg("--strafe-stop-legs") ?? "base";
        bool baseLegs = which is "base" or "all", extraLegs = which is "extra" or "all", startLegs = which is "starts";
        var legs = new System.Collections.Generic.List<TransitionLeg>();
        for (int pass = 0; pass < repeat; pass++)
            foreach (var (mode, hold, press) in new[] { ("relaxed", InputButtons.None, InputButtons.None), ("aim", InputButtons.Aim, InputButtons.None), ("ready", InputButtons.None, InputButtons.Fire) })
            {
                if (baseLegs)
                    foreach (float last in lasts)
                    {
                        legs.Add(StrafeLeg($"{mode} L-R-L last {last:F2}", -1f, -1f, hold, press, 0.6f, last));
                        legs.Add(StrafeLeg($"{mode} R-L-R last {last:F2}", 1f, 1f, hold, press, 0.6f, last));
                    }
                // strafe-legs-1206 L2 (--strafe-stop-legs starts): a start from standing in each of the eight directions, held 0.5 or 0.9 s, then the stop. seg0's first 0.8 s is the start the leg gate
                // measures, seg3 the stop; forward and back are the unchanged starts and stops to compare (SL-04).
                if (startLegs)
                    foreach (float run in new[] { 0.5f, 0.9f })
                        foreach (var (name, dx, dy) in new[] { ("L", -1f, 0f), ("R", 1f, 0f), ("FL", -0.7071f, 0.7071f), ("FR", 0.7071f, 0.7071f), ("BL", -0.7071f, -0.7071f), ("BR", 0.7071f, -0.7071f), ("F", 0f, 1f), ("B", 0f, -1f) })
                            legs.Add(new($"{mode} start {name} run {run:F2}", [Seg(run, dx, dy, hold, press), Seg(0.02f, dx, dy, hold), Seg(0.02f, dx, dy, hold), Seg(2.2f, 0, 0, hold)]));
                if (!extraLegs) continue;
                // Review B1 (2026-12-01): a re-press inside the settle (the same key again, or the other key after a gap): the stick is let go for the gap (a settle begins), pressed again
                // (the settle lets go: a 0.15 s slide onto the run), then let go for the leg's stop. Segments keep the base legs' shape: seg3 is the stop the gate measures.
                foreach (float gap in new[] { 0.10f, 0.20f, 0.35f })
                    foreach (var (name, a1, a2) in new[] { ("L-gap-L", -1f, -1f), ("L-gap-R", -1f, 1f), ("R-gap-R", 1f, 1f), ("R-gap-L", 1f, -1f) })
                        legs.Add(new($"{mode} {name} gap {gap:F2}", [Seg(0.8f, a1, 0, hold, press), Seg(gap, 0, 0, hold), Seg(0.6f, a2, 0, hold), Seg(2.2f, 0, 0, hold)]));
                // Review I1: a forward run's stop (the drawn root's lead over the prediction is largest running forward).
                foreach (float run in new[] { 0.8f, 1.2f, 1.6f })
                    legs.Add(new($"{mode} forward run {run:F2}", [Seg(run / 3f, 0, 1f, hold, press), Seg(run / 3f, 0, 1f, hold), Seg(run / 3f, 0, 1f, hold), Seg(2.2f, 0, 0, hold)]));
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

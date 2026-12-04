using System;
using Godot;
using SmSim;

namespace SmClient;

/// <summary>
/// Test aid (player feel item 2; off by default): <c>--feel-seq tactical|assault|assault-stick|reload|devastator|sprint-stop|moving|repress|sprint-settle|standing-edges|stand</c> with <c>--bot --bot-gait</c> and <c>--feel-trace</c>. Scripted own-player
/// sequences of the player feel brief item 2, repeated 5 times with a walk home and a rest between; every input tick goes to the trace's input file. Presses that test the first
/// eligible tick are repeated on every other tick until the simulation takes them (the trace shows the first tick that changes state).
/// <list type="bullet">
/// <item><b>tactical</b>: sprint forward 1.3 s, let go into a sideways step (stick right), Aim 0.2 s into the step, Fire taps from 0.3 s after the Aim press, then let go.</item>
/// <item><b>assault</b>: a jump-pack hop forward (Jump held 0.25 s), stick left held through the landing, Melee pressed from the first grounded tick, then the stick right and Jump
/// pressed every other tick from 0.1 s after the strike began (the first tick they take is the recovery's end for that input).</item>
/// <item><b>devastator</b>: walk forward 1 s, Reload (brace) pressed after the stop, the view swept 40 degrees right and back while braced, Reload again (unbrace), then the stick
/// forward held at once (the first moving tick is the exit's end).</item>
/// <item><b>sprint-stop</b>: sprint forward 1.3 s, then let everything go: the simulation's own sprint stop (the full stop clip must play, player feel item 2 F3).</item>
/// <item><b>repress</b> (review B1): strafe left 0.8 s, let go for 0.1 s, left again held 2 s, then let go. <b>sprint-settle</b> (review M5): the same with a sprint forward 1 s after the gap. <b>standing-edges</b> (review Q1): from standing still a hop, a melee strike, a brace and an unbrace, each followed by standing. <b>stand</b>: stand still (the observer of <c>--feel-trace-remote</c>).</item>
/// <item><b>moving</b>: strafe left 1.6 s with a Reload press 0.3 s in; strafe right 1.6 s with a Switch press 0.3 s in; forward 1.6 s with a SlotPrimary press 0.3 s in.</item>
/// </list>
/// No effect on the simulation or the protocol.
/// </summary>
public partial class NetworkView
{
    static readonly string? FeelSeq = FeelSeqArg();
    static string? FeelSeqArg() { var a = OS.GetCmdlineUserArgs(); int i = Array.IndexOf(a, "--feel-seq"); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    int _fsRep = -1, _fsPhase;   // phase 0: rest, 1: the sequence, 2: home
    uint _fsTick, _fsMark;
    bool _fsStarted, _fsWasAir, _fsLanded;
    float _fsYaw0;

    PlayerInput BotFeelSeqInput(uint tick)
    {
        var me = _client!.Predicted;
        float dt = _config!.TickSeconds;
        if (_gaitHome is null && me.Alive) { _gaitHome = new System.Numerics.Vector2(me.Position.X, me.Position.Y); _fsYaw0 = _yaw; GD.Print($"FSEQ {FeelSeq} home {me.Position.X:F2},{me.Position.Y:F2}"); }
        if (!_fsStarted && me.Alive) { _fsStarted = true; _fsTick = tick; _fsPhase = 0; }
        double at = (tick - _fsTick) * (double)dt;
        float x = 0f, y = 0f;
        var b = InputButtons.None;
        string leg = "rest";
        bool odd = (tick & 1) == 0;
        switch (_fsPhase)
        {
            case 0:
                _yaw = _fsYaw0;
                if (at >= 1.5)
                {
                    if (++_fsRep >= 5) { GD.Print($"FSEQ done at t {_connectedFor:F2}"); GetTree().Quit(0); }
                    _fsPhase = 1; _fsTick = tick; _fsWasAir = false; _fsLanded = false; _fsMark = 0;
                    GD.Print($"FSEQ {FeelSeq} rep {_fsRep} at t {_connectedFor:F3} tick {tick}");
                }
                break;
            case 1:
                leg = "seq";
                bool done = false;
                switch (FeelSeq)
                {
                    case "tactical":
                        if (at < 1.3) { y = 1f; b = InputButtons.Sprint; leg = "sprint"; }
                        else if (at < 2.3)
                        {
                            x = 1f; leg = "side";
                            if (at >= 1.5) { b |= InputButtons.Aim; leg = "side+aim"; }
                            if (at >= 1.8 && at < 1.8 + dt * 1.5) { b |= InputButtons.Fire; leg = "side+aim+fire"; }
                        }
                        else if (at < 4.0) { leg = "settle"; }
                        else done = true;
                        break;
                    case "assault":
                        if (at < 0.25) { y = 1f; b = InputButtons.Jump; leg = "hop"; }
                        else if (!_fsLanded && at < 4.0)
                        {
                            x = -1f; leg = "air-left";
                            if (!me.Grounded) _fsWasAir = true;
                            else if (_fsWasAir) { _fsLanded = true; _fsMark = tick; }
                        }
                        if (_fsLanded)
                        {
                            double since = (tick - _fsMark) * (double)dt;
                            x = -1f;
                            if (since < 0.1) { b = InputButtons.Melee; leg = "land+melee"; }
                            else if (since < 2.0) { x = 1f; leg = "recover-right"; if (odd) b = InputButtons.Jump; }
                            else if (since < 3.5) { x = 0f; leg = "settle"; }
                            else done = true;
                        }
                        else if (at >= 4.0) done = true;
                        break;
                    case "assault-stick":   // (a) no Jump: the stick-only recovery after the strike
                        if (at < 0.25) { y = 1f; b = InputButtons.Jump; leg = "hop"; }
                        else if (!_fsLanded && at < 4.0)
                        {
                            x = -1f; leg = "air-left";
                            if (!me.Grounded) _fsWasAir = true;
                            else if (_fsWasAir) { _fsLanded = true; _fsMark = tick; }
                        }
                        if (_fsLanded)
                        {
                            double since = (tick - _fsMark) * (double)dt;
                            if (since < 0.1) { b = InputButtons.Melee; leg = "land+melee"; }
                            else if (since < 2.0) { x = 1f; leg = "recover-right"; }
                            else if (since < 3.5) { leg = "settle"; }
                            else done = true;
                        }
                        else if (at >= 4.0) done = true;
                        break;
                    case "reload":   // (b) + (c): three standing taps (recoil from rest), then a strafe with a Reload press on a partly empty clip
                        if (at < 1.2) { leg = "stand-taps"; if (at % 0.4 < dt * 1.5) { b = InputButtons.Fire; leg = "stand-tap"; } }
                        else if (at < 2.0) { leg = "wait"; }
                        else if (at < 4.0) { x = -1f; leg = "left"; if (at >= 2.3 && at < 2.3 + dt * 1.5) { b = InputButtons.Reload; leg = "left+reload"; } }
                        else if (at < 5.5) { leg = "settle"; }
                        else done = true;
                        break;
                    case "stand":   // review B1 (2026-12-01): the observer of the remote stop-go gate stands still (with --feel-trace-remote)
                        if (at < 60.0) leg = "stand"; else done = true;
                        break;
                    case "repress":   // review B1: strafe left 0.8 s, let go 0.1 s (a settle begins), left again held 2 s (the settle lets go), then let go
                        if (at < 0.8) { x = -1f; leg = "left"; }
                        else if (at < 0.9) { leg = "gap"; }
                        else if (at < 2.9) { x = -1f; leg = "repress"; }
                        else if (at < 4.5) { leg = "settle"; }
                        else done = true;
                        break;
                    case "sprint-settle":   // review M5: strafe left 0.8 s, let go 0.1 s (a settle begins), sprint forward 1 s (the sprint takes over from the settle), then let go
                        if (at < 0.8) { x = -1f; leg = "left"; }
                        else if (at < 0.9) { leg = "gap"; }
                        else if (at < 1.9) { y = 1f; b = InputButtons.Sprint; leg = "sprint"; }
                        else if (at < 3.9) { leg = "settle"; }
                        else done = true;
                        break;
                    case "standing-edges":   // review Q1: the M40-T5 trigger's other standing edges, each from standing still: a hop (Jump + forward 0.25 s), a melee strike, a Reload (brace) and a Reload (unbrace)
                        if (at < 0.25) { y = 1f; b = InputButtons.Jump; leg = "hop"; }
                        else if (at < 2.0) { leg = "land"; }
                        else if (at < 2.0 + dt * 1.5) { b = InputButtons.Melee; leg = "melee"; }
                        else if (at < 3.5) { leg = "melee-end"; }
                        else if (at < 3.5 + dt * 1.5) { b = InputButtons.Reload; leg = "brace"; }
                        else if (at < 4.5) { leg = "braced"; }
                        else if (at < 4.5 + dt * 1.5) { b = InputButtons.Reload; leg = "unbrace"; }
                        else if (at < 6.0) { leg = "unbraced"; }
                        else done = true;
                        break;
                    case "sprint-stop":   // player feel item 2 (F3's positive control): sprint forward 1.3 s, then let everything go (the simulation's sprint stop)
                        if (at < 1.3) { y = 1f; b = InputButtons.Sprint; leg = "sprint"; }
                        else if (at < 3.3) { leg = "settle"; }
                        else done = true;
                        break;
                    case "devastator":
                        if (at < 1.0) { y = 1f; leg = "walk"; }
                        else if (at < 1.6) { leg = "stop"; }
                        else if (at < 1.6 + dt * 1.5) { b = InputButtons.Reload; leg = "brace"; }
                        else if (at < 3.2) { leg = "braced"; }
                        else if (at < 4.2) { leg = "track"; _yaw = _fsYaw0 - 40f * MathF.PI / 180f * MathF.Sin((float)((at - 3.2) * Math.PI)); }
                        else if (at < 4.7) { leg = "braced2"; _yaw = _fsYaw0; }
                        else if (at < 4.7 + dt * 1.5) { b = InputButtons.Reload; leg = "unbrace"; }
                        else if (at < 6.7) { y = 1f; leg = "unbrace+walk"; }
                        else if (at < 8.0) { leg = "settle"; }
                        else done = true;
                        break;
                    default:   // moving
                        if (at < 1.6) { x = -1f; leg = "left"; if (at >= 0.3 && at < 0.3 + dt * 1.5) { b = InputButtons.Reload; leg = "left+reload"; } }
                        else if (at < 3.2) { x = 1f; leg = "right"; if (at >= 1.9 && at < 1.9 + dt * 1.5) { b = InputButtons.Switch; leg = "right+switch"; } }
                        else if (at < 4.8) { y = 1f; leg = "forward"; if (at >= 3.5 && at < 3.5 + dt * 1.5) { b = InputButtons.Switch; leg = "forward+switch"; } }
                        else if (at < 6.0) { leg = "settle"; }
                        else done = true;
                        break;
                }
                if (done) { _fsPhase = 2; _fsTick = tick; }
                break;
            default:
            {
                leg = "home";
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
                        x = System.Numerics.Vector2.Dot(d, right) * 0.6f; y = System.Numerics.Vector2.Dot(d, forward) * 0.6f;
                    }
                }
                if ((home && at > 0.3) || at > 8.0) { _fsPhase = 0; _fsTick = tick; }
                break;
            }
        }
        if (!me.Alive) { x = 0f; y = 0f; b = InputButtons.None; }
        StrafeSweepLeg = $"{Math.Max(0, _fsRep)}:{leg}";
        if (FeelTrace.Enabled) FeelTrace.Input(tick, StrafeSweepLeg, x, y, b);
        return new PlayerInput(tick, x, y, _yaw, b, 0f);
    }
}

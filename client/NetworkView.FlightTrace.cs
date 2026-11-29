using System;
using System.Globalization;
using System.Linq;
using Godot;
using SmSim;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// diag/flight-camera-1129 (DIAGNOSIS INSTRUMENT, never merged as it is): <c>--flight-trace [file]</c> writes one <c>FLT</c> line per client frame with every layer of the own
/// marine's drawing, so the first layer that jumps can be named (player feel batch items 3 and 4):
/// the sim tick and the newest snapshot tick; the server's own record (position, jump phase) and what was predicted for that tick; the newest predicted position; the
/// draw pair's interpolated position, the ahead-draw blend and the reconciliation fade offset; the drawn character root; the visible pelvis bone (world, read after
/// every character is posed: a node at process priority 1000); the rig's wanted camera and the four boom fractions; the final camera (after shakes) and its forward; a fixed
/// world landmark projected to the screen; the jump-pack state (phase, ticks, power, grounded, evade/dash), the client jump view, aim/evade/switch blends, melee mode.
/// <c>--flight-landmark x,y,z</c> fixes the landmark (game space); default: 12 m ahead of the first living position, 1 m up. All positions in game space (metres).
/// </summary>
public partial class NetworkView
{
    static readonly string? FlightTraceArg = OS.GetCmdlineUserArgs().Contains("--flight-trace") ? (CmdArg("flight-trace") ?? "") : null;
    static bool FlightTraceOn => FlightTraceArg is not null;

    System.IO.StreamWriter? _fltOut;
    Num.Vector3? _fltLandmark;
    int _fltCorrSerial = -1;
    long _fltFrame;
    string _fltHead = "";
    Vector3 _fltRigCam;
    bool _fltPending;
    FlightTraceEnd? _fltEndNode;

    static string FltF(float v) => v.ToString("F4", CultureInfo.InvariantCulture);
    static string FltV(Num.Vector3 v) => $"{FltF(v.X)},{FltF(v.Y)},{FltF(v.Z)}";
    static string FltV(Vector3 v) => $"{FltF(v.X)},{FltF(v.Y)},{FltF(v.Z)}";

    Num.Vector3 FltGame(Vector3 world)
    {
        var g = _gameSpace!.Transform.AffineInverse() * world;
        return new Num.Vector3(g.X, g.Y, g.Z);
    }

    /// <summary>Called after <c>FollowCamera</c> (before the camera probe): the layers known in the networked view's frame.</summary>
    void FlightTraceFrame(PlayerState me, PlayerState shown, double delta)
    {
        if (!FlightTraceOn || _client is null || _camera is null || _gameSpace is null || _config is null) return;
        if (_fltEndNode is null)
        {
            _fltEndNode = new FlightTraceEnd { Name = "FlightTraceEnd", ProcessPriority = 1000, View = this };
            GetTree().Root.CallDeferred(Node.MethodName.AddChild, _fltEndNode);
            if (FlightTraceArg is { Length: > 0 } path)
            {
                try { _fltOut = new System.IO.StreamWriter(path, append: false) { AutoFlush = false }; }
                catch (Exception ex) { GD.PrintErr("--flight-trace: " + ex.Message); }
            }
            InputScriptGrabStart();   // D0's --grab-frames starts only with --input-script; the trace starts it for the bot routes too (diag)
            GD.Print("flight trace on" +(_fltOut is not null ? " -> " + FlightTraceArg : " (stdout)"));
        }
        if (_fltLandmark is null && me.Alive)
        {
            var arg = CmdArg("flight-landmark")?.Split(',');
            if (arg is { Length: 3 } && arg.All(a => float.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                _fltLandmark = new Num.Vector3(float.Parse(arg[0], CultureInfo.InvariantCulture), float.Parse(arg[1], CultureInfo.InvariantCulture), float.Parse(arg[2], CultureInfo.InvariantCulture));
            else _fltLandmark = me.Position + new Num.Vector3(-MathF.Sin(me.Yaw), MathF.Cos(me.Yaw), 0f) * 12f + new Num.Vector3(0, 0, 1f);
            GD.Print($"flight trace landmark {FltV(_fltLandmark.Value)}");
        }
        var c = _client;
        var (from, to, frac) = c.DrawPair();
        var interp = SmNet.ViewSmoothing.Interpolate(from.Position, to.Position, frac);
        var blend = c.DrawBlendOffset();
        bool corrected = c.CorrectionSerial != _fltCorrSerial;
        _fltCorrSerial = c.CorrectionSerial;
        var srv = c.DiagServerSelf;
        var predAt = c.DiagPredictedAtServerTick;
        var predState = c.DiagPredictedStateAtServerTick;
        var err = predAt is { } pa ? srv.Position - pa : new Num.Vector3(float.NaN);
        string view = _jumpTracks.TryGetValue(c.PlayerId, out var jt) ? jt.View.ToString() : "-";
        string k = JumpTest && _jumpTestCycle >= 0 ? $"{_jumpTestCycle}:{c.Tick - _jumpTestStart}" : CameraTest ? $"ct{_ctPhase}" : "-";
        var root = _local is not null ? new Num.Vector3(_local.Transform.Origin.X, _local.Transform.Origin.Y, _local.Transform.Origin.Z) : new Num.Vector3(float.NaN);
        _fltRigCam = _camera.GlobalPosition;
        _fltHead =
            $"FLT f {_fltFrame++} t {_connectedFor.ToString("F4", CultureInfo.InvariantCulture)} dt {(delta * 1000).ToString("F2", CultureInfo.InvariantCulture)} tick {c.Tick} snap {c.LatestSnapshotTick} srvtick {c.DiagServerSelfTick} k {k}" +
            $" srv {FltV(srv.Position)} srvph {srv.Jump}/{srv.JumpTicks} srvgr {(srv.Grounded ? 1 : 0)} prdat {(predAt is { } p ? FltV(p) : "nan,nan,nan")} prdph {(predState is { } ps ? $"{ps.Jump}/{ps.JumpTicks}" : "-")} err {FltV(err)} rep {c.DiagReplayed}" +
            $" pred {FltV(me.Position)} prev {FltV(c.PreviousPredicted.Position)} pair {FltV(from.Position)}>{FltV(to.Position)}@{FltF(frac)} interp {FltV(interp)} blend {FltV(blend)}" +
            $" corr {(corrected ? 1 : 0)} lastcorr {FltV(c.LastCorrection)} fade {FltV(_correction.Offset)} shown {FltV(shown.Position)} root {FltV(root)}" +
            $" vel {FltV(me.Velocity)} ph {me.Jump}/{me.JumpTicks} pow {FltF(me.JumpPower)} gr {(me.Grounded ? 1 : 0)} ev {me.EvadeTicks} jview {view}" +
            $" wanted {(_camProbeWanted is { } w ? FltV(FltGame(w)) : "nan,nan,nan")} rig {FltV(FltGame(_fltRigCam))} boom {FltF(_rigFractionU.Fraction)},{FltF(_rigFractionS.Fraction)},{FltF(_rigFractionA.Fraction)},{FltF(_rigFraction.Fraction)},{FltF(_rigGuard.Fraction)}" +
            $" aim {FltF(_aimBlend)} aiming {(me.Aiming ? 1 : 0)} evb {FltF(_evadeBlend)} sw {FltF(_switchT)} melee {(_meleeMode.Active ? 1 : 0)} yaw {FltF(_yaw)} pitch {FltF(_pitch)} src {_camProbeSource}" +
            $" wall {(Time.GetTicksUsec() / 1e6).ToString("F5", CultureInfo.InvariantCulture)} sched {c.DiagSchedule.Replace(' ', ',')} legs {FltLegsText()} {_fltGuard} gcut {FltF(_rigGuardCut)}";
        _fltPending = true;
    }

    /// <summary>At process priority 1000 (after every character is posed and every camera shake): the visible pelvis, the final camera and the landmark on screen.</summary>
    internal void FlightTraceFinish()
    {
        if (!_fltPending || _camera is null || _gameSpace is null) return;
        _fltPending = false;
        string hips = "nan,nan,nan";
        if (_local?.Skeleton is { } sk)
        {
            int pelvis = sk.FindBone("RIG_Pelvis");
            if (pelvis < 0) { int thigh = sk.FindBone("RIG_L_Thigh"); pelvis = thigh >= 0 ? sk.GetBoneParent(thigh) : -1; }
            if (pelvis >= 0) hips = FltV(FltGame(sk.GlobalTransform * sk.GetBoneGlobalPose(pelvis).Origin));
        }
        var cam = _camera.GlobalPosition;
        var fwd = -_camera.GlobalBasis.Z;
        var fwdGame = _gameSpace.Transform.AffineInverse().Basis * fwd;
        string lm = "nan,nan,nan,nan";
        if (_fltLandmark is { } l)
        {
            // Resolution-free: the landmark's angles off the camera's axis (degrees right, up), then pixels at 1920x1080 for the camera's vertical field of view.
            var world = _gameSpace.Transform * new Vector3(l.X, l.Y, l.Z);
            var local = _camera.GlobalTransform.AffineInverse() * world;
            if (local.Z < -0.05f)
            {
                float ax = Mathf.RadToDeg(MathF.Atan2(local.X, -local.Z)), ay = Mathf.RadToDeg(MathF.Atan2(local.Y, -local.Z));
                float half = MathF.Tan(Mathf.DegToRad(_camera.Fov) * 0.5f);
                lm = $"{FltF(ax)},{FltF(ay)},{FltF(960f + local.X / -local.Z / half * 540f)},{FltF(540f - local.Y / -local.Z / half * 540f)}";
            }
        }
        var size = _camera.GetViewport().GetVisibleRect().Size;
        string line = _fltHead + $" hips {hips} cam {FltV(FltGame(cam))} shake {FltV(FltGame(cam) - FltGame(_fltRigCam))} fwd {FltV(fwdGame.Normalized())} fov {FltF(_camera.Fov)} lm {lm} vp {size.X:F0}x{size.Y:F0}";
        if (_fltOut is not null) _fltOut.WriteLine(line); else GD.Print(line);
        if (_fltFrame % 120 == 0) _fltOut?.Flush();
    }

    // Per boom leg this frame: soft free fraction now, soft with the lookahead, hard, leg length (m), lookahead count. Legs U, S, A, outer, and (feel/flight-camera) the guard G.
    readonly System.Collections.Generic.Dictionary<SmNet.CameraBoom, string> _fltLegs = new();
    void FltNoteLeg(SmNet.CameraBoom boom, float softNow, float soft, float hard, float length, int ahead)
    {
        if (FlightTraceOn) _fltLegs[boom] = $"{FltF(softNow)}/{FltF(soft)}/{FltF(hard)}/{FltF(length)}/{ahead}";
    }
    string FltLegsText()
    {
        string L(SmNet.CameraBoom b) => _fltLegs.TryGetValue(b, out var s) ? s : "-";
        var t = $"{L(_rigFractionU)};{L(_rigFractionS)};{L(_rigFractionA)};{L(_rigFraction)};{L(_rigGuard)}";
        _fltLegs.Clear();
        return t;
    }

    // F4-0 probe: the head-to-wanted hard cast's free fraction (gwant), its length (gwd, m) and the boom's camera distance from the head (gcd, m), before the body and wall pushes.
    string _fltGuard = "gwant nan gwd nan gcd nan";
    void FltNoteGuard(Vector3 head, Vector3 wanted, Vector3 damped)
    {
        if (!FlightTraceOn) return;
        float d = head.DistanceTo(wanted);
        float g = d > 1e-3f ? Math.Clamp(CastClear(head, wanted, CameraHardRadius) / d, 0f, 1f) : 1f;
        _fltGuard = $"gwant {FltF(g)} gwd {FltF(d)} gcd {FltF(head.DistanceTo(damped))}";
    }

    void FlightTraceClose() { _fltOut?.Flush(); _fltOut?.Dispose(); _fltOut = null; }
}

/// <summary>diag/flight-camera-1129: runs after every character's pose and the networked view's frame (priority 1000) and finishes the <c>FLT</c> line.</summary>
public partial class FlightTraceEnd : Node
{
    internal NetworkView? View;
    public override void _Process(double delta) { if (View is not null && GodotObject.IsInstanceValid(View)) View.FlightTraceFinish(); }
    public override void _ExitTree() { View?.FlightTraceCloseNow(); }
}

public partial class NetworkView
{
    internal void FlightTraceCloseNow() => FlightTraceClose();
}

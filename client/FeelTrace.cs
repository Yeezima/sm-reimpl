using System;
using System.IO;
using Godot;
using SmSim;

namespace SmClient;

/// <summary>
/// Test aid (player feel item 2; off by default, no effect without the flag): <c>--feel-trace &lt;csv&gt;</c>. One row per drawn frame for the OWN character, written after every character is posed
/// (process priority 1002, after the transition probe): engine frame, connected time, the client's sim tick, the predicted position and velocity, the drawn root, the body and aim
/// yaw, both ankles and toes in world space, the pelvis, the right hand (weapon), the settle (foot pin) state, the stance key, the dominant clip and time, and the blend layers
/// (weights, cadence, phase), and the legs' measures (batch strafe-legs-1206: lateral ankle separation, leg-to-leg distance, knee flexion / hinge deviation / bend direction, the leg rules' acts;
/// <see cref="CharacterViewer.LegTraceColumns"/>). Input ticks from the scripted bot go to a second file (<c>&lt;csv&gt;.input.csv</c>).
/// </summary>
public partial class FeelTrace : Node
{
    public static readonly bool Enabled = OS.GetCmdlineUserArgs().Contains("--feel-trace");
    /// <summary><c>--feel-trace-remote</c> (with <c>--feel-trace</c>; review B1, 2026-12-01): the rows follow the first remote marine shown instead of the own one (its shown state in the
    /// predicted columns; the leg column is the observer's own). For the remote stop-go gate: one client runs the sweep, a second one (<c>--feel-seq stand</c>) traces it.</summary>
    public static readonly bool Remote = OS.GetCmdlineUserArgs().Contains("--feel-trace-remote");
    static int _remoteId = -1;

    /// <summary>Whether the trace follows this marine: the own one, or with <see cref="Remote"/> the first remote marine it is offered (kept until it leaves).</summary>
    public static bool Follows(int playerId, bool own)
    {
        if (!Enabled) return false;
        if (!Remote) return own;
        if (own) return false;
        if (_remoteId < 0 || Own is null || !GodotObject.IsInstanceValid(Own)) _remoteId = playerId;
        return playerId == _remoteId;
    }
    static FeelTrace? _instance;
    static StreamWriter? _csv, _inputs;
    public static CharacterViewer? Own;
    public static uint Tick;
    public static double Time;
    public static Vector3 PredPos, PredVel, ShownPos;
    public static float BodyYaw, AimYaw;
    public static string State = "", Gait = "";

    public static void EnsureStarted(Node from)
    {
        if (!Enabled || _instance is not null || !GodotObject.IsInstanceValid(from)) return;
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--feel-trace");
        string path = i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : "feel-trace.csv";
        try
        {
            _csv = new StreamWriter(path) { AutoFlush = true };
            _csv.WriteLine("frame,t,tick,leg,state,pred_x,pred_y,pred_z,vel_x,vel_y,shown_x,shown_y,root_x,root_y,root_z,body_yaw,aim_yaw," +
                           "la_x,la_y,la_z,lt_x,lt_y,lt_z,ra_x,ra_y,ra_z,rt_x,rt_y,rt_z,pel_x,pel_y,pel_z,hand_x,hand_y,hand_z," +
                           "settle,clock,hold,l_phase,l_stepat,l_steplen,l_pinned,r_phase,r_stepat,r_steplen,r_pinned," +
                           "stop_mode,rest_clock,blend,l_state,l_u,l_steps,r_state,r_u,r_steps,resid_max_cm,reach_early,early_lands,correction_cm,pin_err_before_cm,pin_err_after_cm,releases,corr_releases,released,stance,clip,clip_t,gait,layers," +
                           "sep_cm,legdist_cm,l_flex,l_hinge,l_kfwd,r_flex,r_hinge,r_kfwd,hinge_acts,apart_acts");
            _inputs = new StreamWriter(path + ".input.csv") { AutoFlush = true };
            _inputs.WriteLine("tick,t,leg,x,y,buttons");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PrintErr("feel trace: " + e.Message); return; }
        _instance = new FeelTrace { Name = "FeelTrace", ProcessPriority = 1002 };
        from.GetTree().Root.CallDeferred(Node.MethodName.AddChild, _instance);
        GD.Print("feel trace on: " + path);
    }

    public static void Input(uint tick, string leg, float x, float y, InputButtons buttons) =>
        _inputs?.WriteLine($"{tick},{Time:F4},{leg},{x:F2},{y:F2},{buttons}");

    static string V(Vector3 v) => $"{v.X:F4},{v.Y:F4},{v.Z:F4}";

    public override void _Process(double delta)
    {
        if (_csv is null || Own is not { } c || !GodotObject.IsInstanceValid(c) || c.Skeleton is not { } sk) return;
        var g = sk.GlobalTransform;
        Vector3 B(string name) { int b = sk.FindBone(name); return b < 0 ? new Vector3(float.NaN, float.NaN, float.NaN) : g * sk.GetBoneGlobalPose(b).Origin; }
        var root = c.GlobalPosition;
        var ct = c.ClipTime;
        string layers = c.LayerDebug().Replace(',', ';');
        _csv.WriteLine($"{Engine.GetProcessFrames()},{Time:F4},{Tick},{NetworkView.StrafeSweepLeg},{State},{V(PredPos)},{PredVel.X:F3},{PredVel.Y:F3},{ShownPos.X:F4},{ShownPos.Y:F4},{V(root)},{BodyYaw:F4},{AimYaw:F4}," +
                       $"{V(B("RIG_L_Foot"))},{V(B("RIG_L_Toe"))},{V(B("RIG_R_Foot"))},{V(B("RIG_R_Toe"))},{V(B("RIG_Pelvis"))},{V(B("RIG_R_Hand"))}," +
                       $"{c.PinDebug()},{c.StanceKey ?? "-"},{c.Playing ?? "-"},{(ct?.Time ?? -1f):F3},{Gait.Replace(',', ';')},{layers},{c.LegTraceColumns()}");
    }

    public override void _ExitTree()
    {
        // Review I1 (2026-12-01): the run's settle counters (every marine this client drew; releases are counted once per settle, not per frame).
        if (_csv is not null)
            GD.Print($"FEELTRACE summary: stop settles begun {CharacterViewer.StopSettlesBegun}, releases {NetworkView.StopReleases} (prediction corrections {NetworkView.StopCorrectionReleases}), begins held for the drawn body {NetworkView.StopHeldBegins}, " +
                     $"viewer backstops before rest {CharacterViewer.StopViewerBackstops}, end residuals over 2 mm {CharacterViewer.StopResiduals} (largest {CharacterViewer.StopResidualMax * 100f:F1} cm), " +
                     $"reach clamps {CharacterViewer.StopReachClamps}, teleport drops {CharacterViewer.PinsDroppedTeleport}, degenerate-turn ends {CharacterViewer.StopDegenerateEnds}; " +
                     $"strafe-legs L2: strafe starts {NetworkView.StrafeStartsBegun} (per-layer frames {CharacterViewer.StrafeStartFrames}), strafe stops {NetworkView.StrafeStopsBegun} (bowed step frames {CharacterViewer.StrafeArcFrames}, order changes {CharacterViewer.StrafeOrderChanges}), non-finite leg solves {CharacterViewer.LegSolvesNotFinite}");
        _csv?.Flush(); _csv?.Dispose(); _inputs?.Flush(); _inputs?.Dispose(); _csv = null; _inputs = null;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest || what == NotificationPredelete) { _csv?.Flush(); _inputs?.Flush(); }
    }
}

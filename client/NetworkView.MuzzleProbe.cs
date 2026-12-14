using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using SmSim;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// TEST AID (barrel-shots-1213 T0, ours; off by default; docs/commands.md "Muzzle probe"). <c>--muzzle-probe</c> samples the DRAWN muzzle (the weapon in hand's
/// <c>fx_Muzzle</c> locator, <see cref="MuzzleWorld"/>) of the own player and of every drawn other player, so a muzzle table for the simulation (a rigid offset per race,
/// weapon family and stance, turned by the view's yaw and pitch about a pivot above the feet) can be fitted and its error measured. Nothing it does reaches the server
/// except the optional pitch sweep's view (a human's mouse would do the same).
/// <para>
/// Every <c>--muzzle-probe-every s</c> seconds (default 0.05) one CSV row per player with a drawn muzzle: the time, id, own/other, race, class, the weapon in hand and its
/// family (pistol, rifle, heavy, plasma, plasmacannon, melta, lascannon, launcher), the stance (hip = the ready posture, aim, brace, relaxed = weapon down), the motion
/// (still, walk, run, sprint, evade, air), the activity flags (melee, throw, switch, reload, react, charge), the horizontal speed, the view yaw and pitch (radians; the
/// own player's drawn view pitch, an other's interpolated state pitch), the feet (game space, the state's position), the drawn character root against the feet, the muzzle
/// against the eye (feet + <see cref="SimConfig.EyeHeight"/>) in game space and in the view frame (right, forward, up), the angle between the barrel and the aim, and the seconds since that player's last shot seen (the recoil clip's clock; empty when none).
/// Rows go to <c>--muzzle-probe-out &lt;file&gt;</c> (CSV with a header), else to the log as <c>MUZZLE</c> lines.
/// </para>
/// <para>
/// <c>--muzzle-probe-sweep [deg/s]</c> (a human client, e.g. headless with <c>--input-script</c> for the buttons): the own view pitch runs a triangle wave from
/// <c>--muzzle-probe-pitch-min</c> (default -60 degrees) to <c>--muzzle-probe-pitch-max</c> (default +80), within the camera's limits, at the given rate (default 20 degrees/s);
/// the yaw is left alone.
/// </para>
/// </summary>
public partial class NetworkView
{
    static readonly bool MuzzleProbeOn = CmdFlag("muzzle-probe");
    static readonly float MuzzleProbeEvery = FloatArg("muzzle-probe-every") ?? 0.05f;
    static readonly bool MuzzleSweepOn = CmdFlag("muzzle-probe-sweep");
    static readonly float MuzzleSweepRate = FloatArg("muzzle-probe-sweep") ?? 20f;
    static readonly float MuzzleSweepMin = FloatArg("muzzle-probe-pitch-min") ?? -60f;
    static readonly float MuzzleSweepMax = FloatArg("muzzle-probe-pitch-max") ?? 80f;

    double _muzzleProbeAt = -1;
    double _muzzleSweepPhase;
    StreamWriter? _muzzleOut;
    bool _muzzleOutTried;
    long _muzzleRows;

    const string MuzzleHeader = "t,id,own,race,class,weapon,family,stance,brace,motion,flags,speed,yaw,pitch,feet_x,feet_y,feet_z,root_dx,root_dy,root_dz,eye_dx,eye_dy,eye_dz,view_r,view_f,view_u,barrel_deg,since_shot";

    /// <summary>Per frame, after every character's weapons are placed (<see cref="WeaponFrame"/>): the sweep's view and the samples.</summary>
    void MuzzleProbeFrame(double delta)
    {
        if (!MuzzleProbeOn || _client is null || _config is null || _gameSpace is null) return;
        MuzzleSweep(delta);
        if (_muzzleProbeAt >= 0 && _connectedFor - _muzzleProbeAt < MuzzleProbeEvery) return;
        _muzzleProbeAt = _connectedFor;
        if (!Observe && _local is not null && _client.Predicted is { Alive: true } me)
        {
            var feet = me.Position;
            if (_local.IsInsideTree()) feet = ToGame(_local.GlobalPosition);   // the drawn own position (between ticks): the state the frame shows
            MuzzleSample(me, _client.PlayerId, own: true, me.Yaw, _pitch, feet, _local);
        }
        foreach (var s in _lastOthers)
        {
            if (!s.Alive || !_remotes.TryGetValue(s.PlayerId, out var c) || c is null || !c.Visible) continue;
            MuzzleSample(s, s.PlayerId, own: false, s.Yaw, s.Pitch, s.Position, c);
        }
    }

    void MuzzleSample(PlayerState s, int id, bool own, float yaw, float pitch, Num.Vector3 feet, CharacterViewer character)
    {
        if (MuzzleWorld(id) is not { } m || Loadouts.InHand(_config!, s) is not { } weapon) return;
        var muzzle = ToGame(m.Position);
        var root = character.IsInsideTree() ? ToGame(character.GlobalPosition) - feet : Num.Vector3.Zero;
        var eye = feet + new Num.Vector3(0, 0, _config!.EyeHeight);
        var d = muzzle - eye;
        var fwd = Combat.AimDirection(yaw, pitch);
        var right = new Num.Vector3(MathF.Cos(yaw), MathF.Sin(yaw), 0f);
        var up = Num.Vector3.Cross(right, fwd);
        var barrel = ToGame(m.Position + m.Direction) - muzzle;
        float barrelDeg = barrel.LengthSquared() > 1e-8f ? MathF.Acos(Math.Clamp(Num.Vector3.Dot(Num.Vector3.Normalize(barrel), fwd), -1f, 1f)) * 180f / MathF.PI : float.NaN;
        string stance = s.Brace != BracePhase.None ? "brace" : s.Aiming ? "aim" : HipReady(s) ? "hip" : "relaxed";
        float speed = MathF.Sqrt(s.Velocity.X * s.Velocity.X + s.Velocity.Y * s.Velocity.Y);
        string motion = s.EvadeTicks > 0 ? "evade" : !s.Grounded || s.Jump != JumpPhase.None ? "air" : speed < 0.2f ? "still" : speed < 3.25f ? "walk" : speed < 6.5f ? "run" : "sprint";
        var flags = new List<string>(4);
        if (s.MeleeStep > 0) flags.Add("melee");
        if (s.Throwing) flags.Add("throw");
        if (s.SwitchLeft > 0f) flags.Add("switch");
        if (s.ReloadLeft > 0f) flags.Add("reload");
        if (s.Reaction != ReactionKind.None) flags.Add("react");
        if (s.Charging) flags.Add("charge");
        var race = Races.Of(_config, s.Class, s.Team);
        var ci = CultureInfo.InvariantCulture;
        string row = string.Join(",",
            _connectedFor.ToString("F3", ci), id.ToString(ci), own ? "1" : "0", race.ToString(), s.Class.ToString(ci), weapon.Name, MuzzleFamily(weapon, s), stance, s.Brace.ToString(),
            motion, flags.Count == 0 ? "-" : string.Join("+", flags), speed.ToString("F2", ci), yaw.ToString("F4", ci), pitch.ToString("F4", ci),
            feet.X.ToString("F3", ci), feet.Y.ToString("F3", ci), feet.Z.ToString("F3", ci), root.X.ToString("F3", ci), root.Y.ToString("F3", ci), root.Z.ToString("F3", ci),
            d.X.ToString("F4", ci), d.Y.ToString("F4", ci), d.Z.ToString("F4", ci),
            Num.Vector3.Dot(d, right).ToString("F4", ci), Num.Vector3.Dot(d, fwd).ToString("F4", ci), Num.Vector3.Dot(d, up).ToString("F4", ci), barrelDeg.ToString("F1", ci),
            _hip.TryGetValue(id, out var hip) && double.IsFinite(hip.RecoilAt) ? (_connectedFor - hip.RecoilAt).ToString("F3", ci) : "");
        MuzzleWrite(row);
    }

    /// <summary>The weapon family the probe groups by (from the wargear name; finer than the simulation's table may use).</summary>
    static string MuzzleFamily(WeaponSpec w, PlayerState s)
    {
        string n = w.Name.ToLowerInvariant();
        if (LascannonTapTuning.IsLascannon(w)) return "lascannon";
        if (n.Contains("pistol") || n.Contains("slugga") || s.Slot == WeaponSlot.Pistol) return "pistol";
        if (n.Contains("heavy_bolter") || n.Contains("heavybolter")) return "heavy";
        if (n.Contains("plasma_cannon") || n.Contains("plasmacannon")) return "plasmacannon";
        if (n.Contains("plasma")) return "plasma";
        if (n.Contains("melta")) return "melta";
        if (n.Contains("launcher") || n.Contains("rokkit")) return "launcher";
        return "rifle";
    }

    void MuzzleWrite(string row)
    {
        if (!_muzzleOutTried)
        {
            _muzzleOutTried = true;
            if (CmdArg("muzzle-probe-out") is { Length: > 0 } path)
            {
                try
                {
                    // Review S2: never inside the game install (read-only, as --bot-trace refuses it); the rows go to the log instead.
                    string full = Path.GetFullPath(path);
                    if (!string.IsNullOrEmpty(_gameDir) && full.StartsWith(Path.GetFullPath(_gameDir), StringComparison.OrdinalIgnoreCase))
                        GD.PrintErr("MUZZLE probe: refusing to write inside the game install; rows go to the log");
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                        _muzzleOut = new StreamWriter(full, append: false) { AutoFlush = true };
                        _muzzleOut.WriteLine(MuzzleHeader);
                        GD.Print($"MUZZLE probe: rows to {path}");
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    _muzzleOut = null;
                    GD.PrintErr($"MUZZLE probe: cannot write {path}: {ex.Message}; rows go to the log");
                }
            }
            if (_muzzleOut is null) GD.Print("MUZZLE " + MuzzleHeader);
        }
        _muzzleRows++;
        if (_muzzleOut is not null) _muzzleOut.WriteLine(row);
        else GD.Print("MUZZLE " + row);
        if (_muzzleRows % 2000 == 0) GD.Print($"MUZZLE probe: {_muzzleRows} rows at t {_connectedFor:F0} s");
    }

    /// <summary><c>--muzzle-probe-sweep</c>: the own view pitch, a triangle wave between the sweep's limits (a human client; nothing while dead).</summary>
    void MuzzleSweep(double delta)
    {
        if (!MuzzleSweepOn || _bot || Observe || _client is null || !_client.Predicted.Alive) return;
        float lo = MuzzleSweepMin * MathF.PI / 180f, hi = MuzzleSweepMax * MathF.PI / 180f;
        if (hi <= lo) return;
        double period = 2.0 * (hi - lo) / (MathF.Max(MuzzleSweepRate, 1f) * MathF.PI / 180f);
        _muzzleSweepPhase = (_muzzleSweepPhase + delta / period) % 1.0;
        double p = _muzzleSweepPhase < 0.5 ? _muzzleSweepPhase * 2.0 : 2.0 - _muzzleSweepPhase * 2.0;   // 0 .. 1 .. 0
        _pitch = Math.Clamp(lo + (float)p * (hi - lo), _pitchMin, _pitchMax);
    }
}

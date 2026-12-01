using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmNet.Extras.Musou;
using SmSim.Extras.Musou;

namespace SmClient;

/// <summary>
/// DIAGNOSIS ONLY (diag/ork-reactions-1129, player feel item 7; never merged as it is). <c>--musou-crowd-test --kinds Boy,ShootaBoy,Nob --react-trace light|heavy|auto|two|stagger|run [--far]</c>:
/// two Orks of a kind side by side doing the same thing at the same clip time; one is hit on a script, the other is the control. Every frame (30 fps fixed step) prints an RT line: the state, the
/// flinch displacement (the track), the clip and weight laid, the tier, and the hit Ork's bones minus the control's in skeleton space times the look's scale (m): head, pelvis, right hand, the
/// worse ankle, plus the chest's and pelvis's turn about the vertical (degrees). The baked (far) tier prints its whole-body lean (degrees) and root shift (m) instead. Headless; nothing written.
/// </summary>
public partial class MusouCrowdTestView
{
    int _rtFrame;
    float _rtPrevT;
    int _rtBones = -2, _rtHead, _rtPelvis, _rtHand, _rtChest, _rtFootL, _rtFootR;
    string _rtLastClip = "";
    int _rtSwitches, _rtReversals;
    float _rtPrevHeadX, _rtPrevHeadY, _rtPrevVel;
    float _rtWorstAnkle, _rtWorstChest, _rtWorstPelvis, _rtWorstHand;
    Label? _rtLabel; int _rtHitFrames; string _rtHitText = "";

    void ReactTraceFrame(MusouEnemyType kind, MusouLooks.Look look, float dt)
    {
        MusouOrkReactClips.Measure = true;
        string mode = _args.GetValueOrDefault("react-trace") ?? "light";
        float t = _t += dt;
        _shown.Clear();
        ushort hit = (ushort)(10 + _kind * 2), ctl = (ushort)(11 + _kind * 2);
        const float yaw = -MathF.PI / 2f;   // faces +X
        var front = new System.Numerics.Vector2(-1f, 0f);   // hit from +X (in front), pushed to -X
        var fromLeft = new System.Numerics.Vector2(0f, -1f);   // the Ork's left is +Y: pushed to -Y
        var behind = new System.Numerics.Vector2(1f, 0f);
        var fromRight = new System.Numerics.Vector2(0f, 1f);
        float seconds = mode switch { "light" => 5f, "heavy" => 5.5f, "auto" => 5.5f, "two" => 4.5f, "stagger" => 4f, "run" => 4f, _ => 5f };
        var state = MusouEnemyState.Seek; float stateSeconds = t; float x = 0f;
        void Hit(float at, System.Numerics.Vector2 away, float strength) { if (_rtPrevT < at && t >= at) { _crowd!.Hit(hit, away, strength, kind); GD.Print($"RT {kind} {mode} HIT t {t:F3} away ({away.X:F0},{away.Y:F0}) strength {strength:F2}"); _rtHitFrames = 4; _rtHitText = $"HIT from {(away.X < -0.5f ? "front" : away.X > 0.5f ? "behind" : away.Y < -0.5f ? "left" : "right")} x{strength:F1}"; } }
        bool ranged = kind is MusouEnemyType.ShootaBoy or MusouEnemyType.BigShootaNob;
        switch (mode)
        {
            case "light":
                Hit(1.0f, front, MusouOrkFlinchRules.ShotStrength("sm_mp_ranged_bolter"));
                Hit(2.0f, fromLeft, 1f); Hit(3.0f, behind, 1f); Hit(4.0f, fromRight, 1f);
                break;
            case "heavy":
                Hit(1.0f, front, MusouOrkFlinchRules.MeleeStrength("sm_mp_melee_power_sword", true, false));
                Hit(2.5f, fromLeft, MusouOrkFlinchRules.MeleeStrength("sm_mp_melee_2hand_thunder_hammer", true, false));
                Hit(4.0f, behind, MusouOrkFlinchRules.MeleeStrength("sm_mp_melee_power_sword", false, true));
                break;
            case "auto":
                for (float k = 1f; k < 3f; k += 1f / 12f) Hit(k, front, 1f);   // bolter, 12 a second
                for (float k = 3.5f; k < 5f; k += 1f / 8f) Hit(k, fromLeft, MusouOrkFlinchRules.ShotStrength("sm_mp_heavy_heavy_bolter"));   // heavy bolter, 8 a second
                break;
            case "two":   // the sim's Boy cadence: wind-up 15 ticks (0.5 s), strike 1 tick, recover to a 43-tick period; two attackers (front and left) alternate every 50 ms through each wind-up
            {
                float period = kind == MusouEnemyType.Nob ? 61f / 30f : 43f / 30f, c = t % period;
                if (!ranged)
                {
                    state = c < 0.5f ? MusouEnemyState.WindUp : c < 0.5f + 1f / 30f ? MusouEnemyState.Strike : MusouEnemyState.Recover;
                    stateSeconds = state == MusouEnemyState.WindUp ? c : c - 0.5f;   // the crowd's attack clip spans wind-up, strike and recovery from the wind-up's start (ClipTime): the trace uses the wind-up's clock
                    stateSeconds = c;
                }
                else if ((int)(t * 10f) % 3 == 0) { _crowd!.Fired(hit); _crowd.Fired(ctl); }   // a Shoota in its burst: aim stance
                for (int w = 0; w < 3; w++)
                    for (float k = 0f; k < 0.5f; k += 0.1f)
                    {
                        float at = w * period + 0.2f + k;
                        Hit(at, front, 1f);
                        Hit(at + 0.05f, fromLeft, MusouOrkFlinchRules.MeleeStrength("sm_mp_melee_chainsword", false, false));
                    }
                break;
            }
            case "stagger":   // the sim's hitstun: Stagger for 0.6 s from t 1.0 (a heavy blow from the left), Seek before and after
                if (t >= 1f && t < 1.6f) { state = MusouEnemyState.Stagger; stateSeconds = t - 1f; }
                Hit(1.0f, fromLeft, MusouOrkFlinchRules.MeleeStrength("sm_mp_melee_power_sword", true, false));
                break;
            case "run":
                x = SpeedOf(kind) * t;
                for (float k = 1.5f; k < 3f; k += 1f / 12f) Hit(k, front, 1f);
                break;
        }
        _rtPrevT = t;
        float dist = _far ? 40f : 7f;
        _shown.Add(new MusouShown(hit, new System.Numerics.Vector3(x, 0f, 0f), yaw, kind, state, stateSeconds));
        _shown.Add(new MusouShown(ctl, new System.Numerics.Vector3(x, 4f, 0f), yaw, kind, state, stateSeconds));
        var eye = new Vector3(x, -dist, 1.8f);
        _camera!.Position = GameToGodot * eye;
        _camera.LookAt(GameToGodot * new Vector3(x, 2f, 1f), Vector3.Up);
        if (_args.ContainsKey("rt-shots"))
        {
            // capture: from the front-left quarter, so the hit Ork (nearer, on the left) and the control (on the right) stand side by side; the far pair framed as large as the near
            var at = new Vector3(x, 2f, 1f);
            eye = at + new Vector3(0.768f, -0.640f, 0f) * dist + new Vector3(0f, 0f, 0.8f);
            _camera.Position = GameToGodot * eye;
            _camera.LookAt(GameToGodot * at, Vector3.Up);
            _camera.Fov = _far ? 11f : 50f;
        }   // capture: the far pair framed as large as the near (the tier still by distance)
        MusouOrkReactClips.LastClip = ""; MusouOrkReactClips.LastWeight = 0f;
        _crowd!.Frame(_shown, eye, dt);

        var kick = _crowd.DiagKick(hit);
        float size = kick.Length();
        var skH = _crowd.DiagSkeleton(hit); var skC = _crowd.DiagSkeleton(ctl);
        string line = $"RT {kind} {mode} f {_rtFrame} t {t:F3} st {state} kick ({kick.X:+0.00;-0.00},{kick.Y:+0.00;-0.00}) |{size:F2}|";
        if (skH is not null && skC is not null)
        {
            if (_rtBones == -2) ResolveTraceBones(skH);
            Vector3 D(int b) => b < 0 ? Vector3.Zero : (skH.GetBoneGlobalPose(b).Origin - skC.GetBoneGlobalPose(b).Origin) * look.Scale;
            float Yaw(int b) => b < 0 ? 0f : Turn(skH.GetBoneGlobalPose(b), skC.GetBoneGlobalPose(b));
            var head = D(_rtHead); var pelvis = D(_rtPelvis); var hand = D(_rtHand);
            float ankle = MathF.Max(D(_rtFootL).Length(), D(_rtFootR).Length());
            float chest = Yaw(_rtChest), pel = Yaw(_rtPelvis);
            float vel = (head.X - _rtPrevHeadX) * 30f;   // the head's sideways speed against the control (m/s)
            if (MathF.Sign(vel) != MathF.Sign(_rtPrevVel) && MathF.Abs(vel) > 0.05f && MathF.Abs(_rtPrevVel) > 0.05f) _rtReversals++;
            float step = new Vector2(head.X - _rtPrevHeadX, head.Y - _rtPrevHeadY).Length();
            _rtPrevVel = vel; _rtPrevHeadX = head.X; _rtPrevHeadY = head.Y;
            if (MusouOrkReactClips.LastClip.Length > 0 && _rtLastClip.Length > 0 && MusouOrkReactClips.LastClip != _rtLastClip) { _rtSwitches++; line += " CLIPSWITCH"; }
            if (MusouOrkReactClips.LastClip.Length > 0) _rtLastClip = MusouOrkReactClips.LastClip;
            _rtWorstAnkle = MathF.Max(_rtWorstAnkle, ankle); _rtWorstChest = MathF.Max(_rtWorstChest, MathF.Abs(chest)); _rtWorstPelvis = MathF.Max(_rtWorstPelvis, MathF.Abs(pel)); _rtWorstHand = MathF.Max(_rtWorstHand, hand.Length());
            var root = _crowd.DiagRoot(hit)!;
            line += $" tier skinned clip {(MusouOrkReactClips.LastClip.Length > 0 ? MusouOrkReactClips.LastClip.Replace("BOY_", "") : "-")} w {MusouOrkReactClips.LastWeight:+0.00;-0.00}"
                + $" head ({head.X:+0.000;-0.000},{head.Y:+0.000;-0.000},{head.Z:+0.000;-0.000}) step {step * 1000f:F0}mm pelvis ({pelvis.X:+0.000;-0.000},{pelvis.Y:+0.000;-0.000},{pelvis.Z:+0.000;-0.000}) hand |{hand.Length():F3}| ankle {ankle * 1000f:F1}mm chestYaw {chest:+0.0;-0.0} pelvisYaw {pel:+0.0;-0.0}"
                + $" rootYaw {Mathf.RadToDeg(root.Transform.Basis.GetEuler().Z):F1}";
            if (mode == "stagger") line += $" | ABS pelvisTurn {Turn(skH.GetBoneGlobalPose(_rtPelvis), Transform3D.Identity):+0;-0} chestTurn {Turn(skH.GetBoneGlobalPose(_rtChest), Transform3D.Identity):+0;-0} ankleL ({skH.GetBoneGlobalPose(_rtFootL).Origin.X * look.Scale:+0.00;-0.00},{skH.GetBoneGlobalPose(_rtFootL).Origin.Y * look.Scale:+0.00;-0.00})";
        }
        else
        {
            var (lean, shift) = MusouOrkFlinchPose.WholeBody(new Vector3(kick.X, kick.Y, 0f), CrowdView.FarStrength);
            float deg = Mathf.RadToDeg(lean.GetRotationQuaternion().GetAngle());
            float applied = CrowdView.OldFarShift ? shift.Length() : 0f;   // item 7 P5: the shift is drawn only with --musou-old-ork-far
            line += $" tier {(skH is null ? "baked" : "skinned-ctl-baked")} wholeBodyLean {deg:F1}deg rootShift {applied:F3}m (feet move with the root)";
            _rtWorstAnkle = MathF.Max(_rtWorstAnkle, applied);
        }
        line += $" {_crowd.DiagReaction(hit)} {_crowd.DiagStagger(hit)}";
        GD.Print(line);
        if (_args.ContainsKey("rt-shots"))
        {
            if (_rtLabel is null) { var layer = new CanvasLayer(); AddChild(layer); _rtLabel = new Label { Position = new Vector2(16, 12) }; _rtLabel.AddThemeFontSizeOverride("font_size", 26); _rtLabel.AddThemeColorOverride("font_outline_color", Colors.Black); _rtLabel.AddThemeConstantOverride("outline_size", 6); layer.AddChild(_rtLabel); }
            string who = _args.GetValueOrDefault("rt-label") ?? "";
            _rtLabel.Text = $"{who}  {kind} {mode} {(_far ? "far 40 m" : "near 7 m")}  t {t:F2} s  f {_rtFrame}  {state}\nleft: hit Ork   right: control" + (_rtHitFrames > 0 ? $"\n{_rtHitText}" : "");
            _rtLabel.AddThemeColorOverride("font_color", _rtHitFrames > 0 ? Colors.Yellow : Colors.White);
            if (_rtHitFrames > 0) _rtHitFrames--;
            System.IO.Directory.CreateDirectory(_outDir);
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(_outDir, $"{_name}-{kind}-{mode}-{_rtFrame:0000}.png"));
        }
        _rtFrame++;
        if (t >= seconds)
        {
            GD.Print($"RTSUM {kind} {mode} {(_far ? "far" : "near")}: frames {_rtFrame}, clip switches {_rtSwitches}, head sideways reversals {_rtReversals}, worst ankle/root move {_rtWorstAnkle * 1000f:F1} mm, worst chest turn {_rtWorstChest:F1} deg, worst pelvis turn {_rtWorstPelvis:F1} deg, worst hand move {_rtWorstHand:F3} m, kicks {_crowd.Kicks}");
            _rtFrame = 0; _rtPrevT = 0f; _rtSwitches = 0; _rtReversals = 0; _rtLastClip = ""; _rtWorstAnkle = _rtWorstChest = _rtWorstPelvis = _rtWorstHand = 0f; _rtBones = -2;
            if (++_kind >= _kinds.Length) { GD.Print("RT done"); GetTree().Quit(0); return; }
            _t = 0f;
        }
    }

    void ResolveTraceBones(Skeleton3D sk)
    {
        _rtHead = sk.FindBone("RIG_Head"); _rtPelvis = sk.FindBone("RIG_Pelvis"); _rtChest = sk.FindBone("RIG_Spine3");
        _rtFootL = sk.FindBone("RIG_LLeg_Foot"); _rtFootR = sk.FindBone("RIG_RLeg_Foot");
        _rtHand = -1;
        var names = Enumerable.Range(0, sk.GetBoneCount()).Select(i => sk.GetBoneName(i)).ToList();
        foreach (var n in names) if (n.Contains("Hand", StringComparison.OrdinalIgnoreCase) && (n.Contains("RArm", StringComparison.OrdinalIgnoreCase) || n.StartsWith("RIG_R", StringComparison.OrdinalIgnoreCase))) { _rtHand = sk.FindBone(n); break; }
        GD.Print($"RT bones: head {_rtHead} pelvis {_rtPelvis} chest {_rtChest} hand {(_rtHand >= 0 ? names[_rtHand] : "none")} feet {_rtFootL},{_rtFootR}; rig {string.Join(" ", names)}");
        _rtBones = 0;
    }
}

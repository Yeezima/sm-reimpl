using System;
using Godot;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// camera/hop-and-walls capture aid <c>--camera-test hop|wall|corner|pillar|front|side|pass|angled</c> (with <c>--bot</c>; not original behaviour): the bot has the human follow camera, its view
/// pitch is <c>--camera-test-pitch</c> (radians, default -1.4 for hop, -0.1 for the rest; the sets' lower limit still applies) and it runs a fixed script:
/// <list type="bullet">
/// <item><c>hop</c>: Space for 0.1 s every 3 s, S and W in turn: backwards and forwards evades (a Devastator or Havoc with <c>--class</c>: the hop).</item>
/// <item><c>wall</c>: backs up until a wall stops it, stands, walks 2 m out, backs in again.</item>
/// <item><c>corner</c>: backs up to a wall, turns the view 90 degrees, backs up to the next one, then turns the view left and right.</item>
/// <item><c>pillar</c>: finds the nearest narrow obstacle by a ray scan at chest height, walks up to it, stands with it behind and strafes left and right across it.</item>
/// <item><c>front</c> (playtest-fixes-1221): finds the obstacle the same way, walks straight into it and keeps pushing for 3 s, backs off for 1 s and walks in again.</item>
/// <item><c>side</c> (playtest-fixes-1221): finds it, turns so it is at the right shoulder, strafes right into it, stands, steps left and strafes in again.</item>
/// <item><c>angled</c> (pf-int g2): backs up to a wall, then holds the view 25, 10 and 0 degrees off square with the wall nearer on the camera's side, 2 s each.</item>
/// <item><c>pass</c> (playtest-fixes-1221, the owner's clip): finds it and walks past it with it 0.9 m right of the path (beside the shoulder), on for 3 m, then walks back to the start.</item>
/// </list>
/// A <c>CAMTEST</c> line twice a second and a <c>CAMSUM</c> line every 5 s: the camera's distance from the head, how far the character's chest lies off the view axis, the camera's
/// largest step per frame not explained by the rig's own move, how often the pull-in changed its mind, and how far the crosshair's world point lay from the uncollided rig's.
/// playtest-fixes-1221: also the pull-in (the uncollided rig camera's distance from the head less the camera's) and, in the summary, its largest value and the largest step of the camera's
/// distance from the head in one frame (the per-frame pull-in or release).
/// pf-int g3: whether the head is seen (a thin line from the head reaches the camera) on each CAMTEST line, and the frames with it hidden in the summary.
/// </summary>
public partial class NetworkView
{
    static readonly string? CameraTestMode = CmdArg("camera-test");
    static readonly float CameraTestPitchArg = CmdFloat("camera-test-pitch");
    static bool CameraTest => CameraTestMode is not null;
    /// <summary>playtest-fixes-1221: metres a frame at 60 fps the rear pull-in may move the camera toward the head (the hard guard's capped cut, <see cref="RearPullRig.GuardCutMaxSpeed"/>, and 2 cm for the rig's own move).</summary>
    static readonly float CameraTestPullStepLimit = RearPullRig.GuardCutMaxSpeed / 60f + 0.02f;
    float CameraTestPitch => float.IsFinite(CameraTestPitchArg) ? CameraTestPitchArg : CameraTestMode == "hop" ? -1.4f : -0.1f;

    double _ctStart = -1, _ctLogAt, _ctSumAt, _ctBlockAt, _ctPhaseStart;
    int _ctPhase, _ctCycle = -1, _ctPressTicks;
    float _ctYaw, _ctSide = 1f, _ctAngleBase;
    System.Numerics.Vector3 _ctLast, _ctTarget, _ctFrom, _ctPass;
    bool _ctHasTarget;

    PlayerInput? CameraTestInput(PlayerState me, uint tick)
    {
        if (!CameraTest || !me.Alive) { _ctStart = -1; return null; }
        if (_ctStart < 0) { _ctStart = _connectedFor + 1.5; _ctYaw = _yaw; _ctPhase = 0; _ctHasTarget = false; _ctBlockAt = _ctStart; _ctLast = me.Position; }
        double t = _connectedFor - _ctStart;
        float x = 0f, y = 0f;
        var buttons = InputButtons.None;
        if (t >= 0)
        {
            // Blocked: a stick held but no ground covered over the last half second.
            bool blocked = false;
            if (_connectedFor - _ctBlockAt >= 0.5)
            {
                blocked = System.Numerics.Vector3.Distance(me.Position, _ctLast) < 0.15f;
                _ctLast = me.Position; _ctBlockAt = _connectedFor;
            }
            switch (CameraTestMode)
            {
                case "hop":
                    {
                        int cycle = (int)(t / 3.0);   // by the cycle, not a time window: a slow capture frame must not skip the press
                        if (cycle != _ctCycle) { _ctCycle = cycle; _ctPressTicks = 3; }
                        if (_ctPressTicks > 0) { _ctPressTicks--; y = cycle % 2 == 0 ? -1f : 1f; buttons = InputButtons.Jump; }   // back, then forward again so the back hops stay off the wall
                    }
                    break;
                case "wall":
                    if (_ctPhase == 0) { y = -1f; if (blocked) CtNext(); }
                    else if (_ctPhase == 1) { if (CtElapsed(2.0)) CtNext(); }
                    else if (_ctPhase == 2) { y = 1f; if (CtElapsed(0.9)) CtNext(); }
                    else if (CtElapsed(0.8)) _ctPhase = 0;
                    break;
                case "angled":
                    // pf-int g2 (review-1 C1-B1): backs up to a wall, then turns the view so the wall is 25, 10 and 0 degrees off square, nearer on the camera's side (2 s each), and back in
                    if (_ctPhase == 0) { y = -1f; if (blocked) { _ctAngleBase = _ctYaw; CtNext(); } }
                    else
                    {
                        float[] turns = [-25f, -10f, 0f, -25f];
                        int k = Math.Min(_ctPhase - 1, turns.Length - 1);
                        _ctYaw = _ctAngleBase + turns[k] * MathF.PI / 180f;
                        if (CtElapsed(2.0)) { if (_ctPhase >= turns.Length) { _ctYaw = _ctAngleBase; _ctPhase = 0; } else CtNext(); }
                    }
                    break;
                case "corner":
                    if (_ctPhase == 0) { y = -1f; if (blocked) { _ctYaw += MathF.PI / 2f; CtNext(); } }
                    else if (_ctPhase == 1) { y = -1f; if (blocked) CtNext(); }
                    else _ctYaw += MathF.Sin((float)(t * 0.8)) * 0.012f;
                    break;
                case "front" or "side":
                    if (!_ctHasTarget)
                    {
                        _ctHasTarget = CtFindPillar(me, out _ctTarget); _ctPhase = 0;
                        if (!_ctHasTarget) { _pitch = CameraTestPitch; return null; }
                        GD.Print($"t {_connectedFor:F2} s: CAMTEST {CameraTestMode} obstacle found at {_ctTarget.X:F1},{_ctTarget.Y:F1}, from {me.Position.X:F1},{me.Position.Y:F1}");
                    }
                    {
                        var to = _ctTarget - me.Position; to.Z = 0f;
                        bool side = CameraTestMode == "side";
                        // front: face it (forward is (-sin yaw, cos yaw)); side: the right (cos yaw, sin yaw) toward it
                        if (_ctPhase == 0 && to.Length() > 1.5f) _ctYaw = side ? MathF.Atan2(to.Y, to.X) : MathF.Atan2(-to.X, to.Y);   // aimed while still away from it: pressed against it the aim would swing
                        if (_ctPhase == 0) { if (side) x = 1f; else y = 1f; if (blocked) { CtNext(); GD.Print($"t {_connectedFor:F2} s: CAMTEST {CameraTestMode} at the obstacle, {to.Length():F1} m from its centre"); } }
                        else if (_ctPhase == 1) { if (side) x = 1f; else y = 1f; if (CtElapsed(3.0)) CtNext(); }   // pushing into it
                        else if (_ctPhase == 2) { if (CtElapsed(1.0)) CtNext(); }   // standing
                        else if (_ctPhase == 3) { if (side) x = -1f; else y = -1f; if (CtElapsed(side ? 0.4 : 1.0)) _ctPhase = 0; }   // away, then in again
                    }
                    break;
                case "pass":
                    if (!_ctHasTarget)
                    {
                        _ctHasTarget = CtFindPillar(me, out _ctTarget); _ctPhase = 0;
                        if (!_ctHasTarget) { _pitch = CameraTestPitch; return null; }
                        _ctFrom = me.Position;
                        var f0 = _ctTarget - _ctFrom; f0.Z = 0f; f0 = System.Numerics.Vector3.Normalize(f0);
                        _ctPass = _ctTarget + new System.Numerics.Vector3(-f0.Y, f0.X, 0f) * 0.9f;   // left of it: it passes at the right shoulder
                        GD.Print($"t {_connectedFor:F2} s: CAMTEST pass obstacle found at {_ctTarget.X:F1},{_ctTarget.Y:F1}, from {me.Position.X:F1},{me.Position.Y:F1}");
                    }
                    {
                        var goal = _ctPhase == 0 ? _ctPass : _ctFrom;
                        var to = goal - me.Position; to.Z = 0f;
                        if (to.Length() > 0.3f) _ctYaw = MathF.Atan2(-to.X, to.Y);
                        y = 1f;
                        if (_ctPhase == 0 && to.Length() < 0.5f) { _ctPhase = 1; _ctPhaseStart = _connectedFor; GD.Print($"t {_connectedFor:F2} s: CAMTEST pass beside the obstacle"); }
                        else if (_ctPhase == 1) { var a = _ctPass - _ctFrom; a.Z = 0f; _ctYaw = MathF.Atan2(-a.X, a.Y); if (CtElapsed(0.8) || blocked) _ctPhase = 2; }   // on past it
                        else if (_ctPhase == 2 && (to.Length() < 0.8f || blocked)) _ctPhase = 0;
                    }
                    break;
                case "pillar":
                    if (!_ctHasTarget)
                    {
                        _ctHasTarget = CtFindPillar(me, out _ctTarget); _ctPhase = 0;
                        if (!_ctHasTarget) { _pitch = CameraTestPitch; return null; }   // the normal bot walks on until one is near
                        GD.Print($"t {_connectedFor:F2} s: CAMTEST pillar found at {_ctTarget.X:F1},{_ctTarget.Y:F1}, from {me.Position.X:F1},{me.Position.Y:F1}");
                    }
                    if (_ctHasTarget)
                    {
                        var to = _ctTarget - me.Position; to.Z = 0f;
                        if (_ctPhase == 0)
                        {
                            _ctYaw = MathF.Atan2(-to.X, to.Y);
                            y = 1f;
                            if (to.Length() < 2.2f || blocked)
                            {
                                _ctYaw += MathF.PI; CtNext();
                                GD.Print($"t {_connectedFor:F2} s: CAMTEST at the pillar {_ctTarget.X:F1},{_ctTarget.Y:F1}, {to.Length():F1} m from it");
                            }
                        }
                        else
                        {
                            x = _ctSide;
                            if (CtElapsed(1.6)) { _ctSide = -_ctSide; CtNext(); }
                        }
                    }
                    break;
            }
        }
        _yaw = _ctYaw; _pitch = CameraTestPitch;
        return new PlayerInput(tick, x, y, _yaw, buttons, _pitch);
    }

    void CtNext() { _ctPhase++; _ctPhaseStart = _connectedFor; }
    bool CtElapsed(double s) => _connectedFor - _ctPhaseStart >= s;

    /// <summary>The nearest narrow obstacle around the player: a ray fan at chest height where a run of 2 to 6 rays (of 180) ends well in front of its neighbours.</summary>
    bool CtFindPillar(PlayerState me, out System.Numerics.Vector3 found)
    {
        found = default;
        if (_client?.Collision is not { } world) return false;
        const int N = 180;
        Span<float> d = stackalloc float[N];
        var eye = me.Position + new System.Numerics.Vector3(0f, 0f, 1.4f);
        for (int i = 0; i < N; i++)
        {
            float a = i * MathF.Tau / N;
            d[i] = world.Character.Raycast(eye, new System.Numerics.Vector3(MathF.Cos(a), MathF.Sin(a), 0f), 40f)?.Distance ?? 40f;
        }
        float best = float.MaxValue;
        for (int i = 0; i < N; i++)
            for (int w = 2; w <= 6; w++)
            {
                float near = 0f;
                for (int k = 0; k < w; k++) near = MathF.Max(near, d[(i + k) % N]);
                float side = MathF.Min(d[(i + N - 2) % N], d[(i + w + 1) % N]);
                if (near < 2.5f || near > 10f || side < near + 2f || near >= best) continue;
                float a = (i + (w - 1) * 0.5f) * MathF.Tau / N;
                best = near;
                found = me.Position + new System.Numerics.Vector3(MathF.Cos(a), MathF.Sin(a), 0f) * near;
            }
        return best < float.MaxValue;
    }

    // ---- the measurements ----
    float _ctMaxOff, _ctMaxStep, _ctMinDist = float.MaxValue, _ctMaxDist, _ctMaxAimShift, _ctPrevDist = -1f, _ctPrevSign, _ctMaxPull, _ctMaxDistStep, _ctMaxPullStep60, _ctMaxGuard, _ctMaxStepChange60, _ctPrevStep60 = float.NaN;
    int _ctPullStepsOver, _ctGuardInstant, _ctGuardCapped, _ctHeadHidden;
    Vector3 _ctPrevPos, _ctPrevWanted;
    bool _ctPrevValid;
    int _ctReversals, _ctFrames;
    long _ctCostTotal, _ctCostMax;

    /// <summary>The frame's collision work in <see cref="RigCamera"/>, in stopwatch ticks.</summary>
    void CameraTestCost(long ticks) { _ctCostTotal += ticks; _ctCostMax = Math.Max(_ctCostMax, ticks); }

    /// <summary>Per frame from <see cref="RigCamera"/> (with <c>--camera-test</c>); see the class comment. <paramref name="aimShift"/>: metres between the crosshair's world point and the uncollided rig's.</summary>
    void CameraTestNote(PlayerState me, Vector3 position, Vector3 wanted, Vector3 look, float aimShift)
    {
        if (!CameraTest || _config is null || _gameSpace is null) return;
        var feet = _gameSpace.Transform * new Vector3(me.Position.X, me.Position.Y, me.Position.Z);
        var chest = feet + Vector3.Up * 1.3f;
        float off = Mathf.RadToDeg((chest - position).Normalized().AngleTo(look));
        float dist = position.DistanceTo(feet + Vector3.Up * _config.EyeHeight);
        float pull = wanted.DistanceTo(feet + Vector3.Up * _config.EyeHeight) - dist;   // playtest-fixes-1221: how far the camera is pulled in from the uncollided rig's distance
        _ctMaxPull = MathF.Max(_ctMaxPull, pull);
        // pf-int g3 (review-2 R2-B1): whether a thin line from the head reaches the camera (no level geometry between them: the player is seen)
        var eye = feet + Vector3.Up * _config.EyeHeight;
        bool seen = CastClear(eye, position, 0.01f) >= eye.DistanceTo(position) - 2e-3f;
        if (!seen) _ctHeadHidden++;
        _ctFrames++;
        _ctMaxOff = MathF.Max(_ctMaxOff, off);
        _ctMinDist = MathF.Min(_ctMinDist, dist); _ctMaxDist = MathF.Max(_ctMaxDist, dist);
        _ctMaxAimShift = MathF.Max(_ctMaxAimShift, aimShift);
        if (_ctPrevValid)
        {
            _ctMaxStep = MathF.Max(_ctMaxStep, ((position - _ctPrevPos) - (wanted - _ctPrevWanted)).Length());
            float change = dist - _ctPrevDist;
            _ctMaxDistStep = MathF.Max(_ctMaxDistStep, MathF.Abs(change));
            // playtest-fixes-1221: a pull-in step (the head distance shrinking) at 60 fps (frame hitches of 60 to 150 ms on the loaded test machine make raw steps larger)
            float frame = (float)GetProcessDeltaTime();
            float to60 = (1f / 60f) / MathF.Max(frame, 1f / 240f);
            bool viewTurn = (wanted - _ctPrevWanted).Length() * to60 > 0.25f;   // the rig itself moved over 0.25 m a frame at 60 fps (a bot's instant turn): not counted, as in --camera-probe
            float pullStep60 = change < 0f && !viewTurn ? -change * to60 : 0f;
            _ctMaxPullStep60 = MathF.Max(_ctMaxPullStep60, pullStep60);
            if (pullStep60 > CameraTestPullStepLimit) _ctPullStepsOver++;
            // pf-int g2 (review-1 C1-S1): the camera's step outside view turns at 60 fps and its change from the last frame (the camera's acceleration), and the hard guard's moves
            float step60 = viewTurn ? float.NaN : ((position - _ctPrevPos) - (wanted - _ctPrevWanted)).Length() * to60;
            if (float.IsFinite(step60) && float.IsFinite(_ctPrevStep60)) _ctMaxStepChange60 = MathF.Max(_ctMaxStepChange60, MathF.Abs(step60 - _ctPrevStep60));
            _ctPrevStep60 = step60;
            if (RearPull && _rearRig is { } rig && rig.GuardMove > 0f)
            {
                _ctMaxGuard = MathF.Max(_ctMaxGuard, rig.GuardMove);
                if (rig.GuardInstant) _ctGuardInstant++; else _ctGuardCapped++;
            }
            if (MathF.Abs(change) > 0.01f)
            {
                float sign = MathF.Sign(change);
                if (_ctPrevSign != 0f && sign != _ctPrevSign) _ctReversals++;
                _ctPrevSign = sign;
            }
        }
        _ctPrevPos = position; _ctPrevWanted = wanted; _ctPrevDist = dist; _ctPrevValid = true;
        if (_connectedFor - _ctLogAt >= 0.5)
        {
            _ctLogAt = _connectedFor;
            GD.Print($"t {_connectedFor:F2} s: CAMTEST {CameraTestMode} pitch {_pitch:F2} evading {Evade.Evading(me)} head {dist:F2} m, chest {off:F1} deg off axis, cam up {position.Y - feet.Y:F2}, hidden {_ownHidden}, aim shift {aimShift:F2} m, pull {pull:F2} m{(RearPull ? $" (route {(_rearRig?.ShoulderFirst == true ? "shoulder" : "rear")} first, back {_rigFractionA.Fraction:F2} of soft {_rigFractionA.LastSoft:F2}, lateral {_rigFraction.Fraction:F2} of soft {_rigFraction.LastSoft:F2})" : "")}, head seen {(seen ? "yes" : "no")}, at {me.Position.X:F1},{me.Position.Y:F1},{me.Position.Z:F1}");
        }
        if (_connectedFor - _ctSumAt >= 5.0)
        {
            _ctSumAt = _connectedFor;
            GD.Print($"t {_connectedFor:F2} s: CAMSUM {CameraTestMode} {_ctFrames} frames: chest off axis at most {_ctMaxOff:F1} deg, collision step at most {_ctMaxStep:F3} m, head distance {_ctMinDist:F2}..{_ctMaxDist:F2} m, {_ctReversals} reversals, aim shift at most {_ctMaxAimShift:F2} m, pull-in at most {_ctMaxPull:F2} m, head distance step at most {_ctMaxDistStep:F3} m, pull-in step at 60 fps at most {_ctMaxPullStep60:F3} m ({_ctPullStepsOver} frames over {CameraTestPullStepLimit:F2} m), step change at 60 fps at most {_ctMaxStepChange60 * 100f:F2} cm, guard moves {_ctGuardCapped} capped and {_ctGuardInstant} instant (largest {_ctMaxGuard:F3} m), {_ctHeadHidden} frames with the head hidden, casts {_ctCostTotal * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(_ctFrames, 1):F3} ms a frame, at most {_ctCostMax * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F2} ms");
            _ctMaxOff = _ctMaxStep = _ctMaxDist = _ctMaxAimShift = _ctMaxPull = _ctMaxDistStep = _ctMaxPullStep60 = _ctMaxGuard = _ctMaxStepChange60 = 0f; _ctPullStepsOver = _ctGuardInstant = _ctGuardCapped = _ctHeadHidden = 0; _ctMinDist = float.MaxValue; _ctReversals = 0; _ctFrames = 0; _ctCostTotal = 0; _ctCostMax = 0;
        }
    }
}

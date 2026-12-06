using System;
using Godot;
using SmFormats.Havok;
using SmNet;

namespace SmClient;

/// <summary>
/// Foot pins for a marine that is stopping (M40-T5; the M40 audit's D9: "no start / stop clips; the run cycle continues through the fade"; ours).
/// <para>
/// When a marine stops, the run (or sprint, or any moving pose) cross-fades into the idle over the graph's blend (0.333 s relaxed, 0.15 s ready), and the blend space's idle share
/// takes over in the last metre a second of speed. The cross-fade blends the joints, so the foot that is on the ground slides from where it landed to where the idle pose puts it
/// (up to 70 cm in 0.1 s at the end of the run-down), and the foot in the air lands somewhere else and slides the last few centimetres: measured on the install, 22 to 27 cm of
/// planted-foot slide in the first 1.2 s after a stop. A sprint stop plays its own clip since animation pass 3 (<c>NetworkView.SprintEdges.cs</c>, posed by the body's speed over the
/// simulation's sprint stop); the pins cover the run's stops and the stop clip's hand-over to the idle.
/// </para>
/// <para>
/// Instead <see cref="BeginSettle"/> pins each foot that is on the ground at that moment (toe lower than <see cref="PlantedToe"/> above the marine's feet) at its world
/// position and orientation: two-bone IK (<see cref="SolveLeg"/>) holds the ankle there while the pose cross-fades to the idle. The foot in the air is pinned where it lands
/// (toe lower than <see cref="LandedToe"/>). After the hold a pinned foot steps to where the pose puts it (an arc, <see cref="StepLift"/>, so it is off the ground while it
/// moves) and its pin ends. A pin ends at once when the marine moves again (<see cref="CancelSettle"/>) or another pose takes over. Hold and step times come from the
/// caller (the graph's blend into the idle and a step duration of ours).
/// </para>
/// </summary>
public partial class CharacterViewer
{
    enum PinPhase : byte { Off, Pinned }

    struct FootPinState
    {
        public PinPhase Phase;
        public Vector3 World;          // the pinned ankle, world space
        public Quaternion WorldRotation;   // the pinned foot's orientation, world space (the sole stays as flat as it was)
        public float StepAt, StepLength;   // clock time the step starts and how long it takes
        public bool NoLift;                // animation pass 3: a release (ReleaseSettle) slides the foot onto the moving pose without the step's arc
    }

    readonly FootPinState[] _pins = new FootPinState[2];
    readonly bool[] _pinned = new bool[2];   // the foot has been pinned in this settle (it is not pinned again once its step is over)
    int[] _toeBones = [-1, -1];
    float _settleClock, _holdSeconds, _stepSeconds;
    bool _settleActive;

    /// <summary>A foot is on the ground when its toe is lower than this above the marine's feet when the settle begins (m; the probe's flat-foot test uses 0.02 to enter and 0.03 to leave; ours, a little looser so a foot just lifting is held).</summary>
    public const float PlantedToe = 0.045f;
    /// <summary>A foot in the air is pinned where it lands: its toe lower than this (m; the probe's entry height).</summary>
    public const float LandedToe = 0.02f;
    /// <summary>How far above the ground the stepping foot's ankle is raised at the middle of its step (m; ours).</summary>
    public const float StepLift = 0.07f;
    /// <summary><c>--no-foot-pins</c> (test aid, M40-T5): the stop is the plain cross-fade, as before.</summary>
    public static readonly bool NoFootPins = OS.GetCmdlineUserArgs().Contains("--no-foot-pins");

    /// <summary>Test aid counters (<c>--anim-probe</c>): settles begun, feet pinned.</summary>
    public static int SettlesBegun, FeetPinned, PinsDroppedReach, PinsDroppedTeleport, PinsSteppedEarly;

    Vector3 _lastSkeletonOrigin;
    bool _haveSkeletonOrigin;

    /// <summary>True while a settle is under way (a foot is pinned or may still land): the M40-T5 settle or the stop settle (player feel item 2).</summary>
    public bool Settling => _settleActive || _stopActive;

    /// <summary>
    /// Starts a settle from the pose shown last: pins the feet that are on the ground now and schedules their steps for <paramref name="holdSeconds"/> from now (the one farther from
    /// the marine's feet position first, the other <paramref name="stepSeconds"/> x 0.8 later); each step takes <paramref name="stepSeconds"/>. A foot that is in the air is pinned when it lands.
    /// Returns the number of feet pinned now (a settle with none still starts when a foot is in the air; 0 and no settle when pins are off, the legs are not resolved or the stances
    /// are not driving the pose).
    /// </summary>
    public int BeginSettle(float holdSeconds, float stepSeconds)
    {
        CancelSettle();
        if (NoFootPins || NoLegIk || _skeleton is null || !_stanceMode) return 0;
        ResolveLegs();
        if (_legs is null || _legs.Length != 2) return 0;
        _toeBones = [_skeleton.FindBone("RIG_L_Toe"), _skeleton.FindBone("RIG_R_Toe")];
        if (_toeBones[0] < 0 || _toeBones[1] < 0) return 0;
        _holdSeconds = holdSeconds; _stepSeconds = stepSeconds;
        var heights = new float[2];
        var horizontal = new float[2];
        for (int i = 0; i < 2; i++)
        {
            heights[i] = _skeleton.GetBoneGlobalPose(_toeBones[i]).Origin.Z;   // skeleton space: Z up, the feet's plane at 0
            var ankle = _skeleton.GetBoneGlobalPose(_legs[i].Foot).Origin;
            horizontal[i] = new Vector2(ankle.X, ankle.Y).Length();
        }
        bool[] planted = [heights[0] < PlantedToe, heights[1] < PlantedToe];
        if (!planted[0] && !planted[1])
        {
            int lower = heights[0] <= heights[1] ? 0 : 1;   // neither is flat: the lower one if it is nearly down
            if (heights[lower] < PlantedToe * 3f) planted[lower] = true;
        }
        // The foot farther from the feet's centre steps first.
        int first = planted[0] && planted[1] ? (horizontal[0] >= horizontal[1] ? 0 : 1) : planted[0] ? 0 : 1;
        int count = 0;
        for (int i = 0; i < 2; i++)
        {
            if (!planted[i]) continue;
            Pin(i, holdSeconds + (i == first ? 0f : stepSeconds * 0.8f));
            count++;
        }
        _settleActive = true; _settleClock = 0f;
        SettlesBegun++; FeetPinned += count;
        return count;
    }

    /// <summary>Pins foot <paramref name="i"/> at its place in the pose shown now, to step at <paramref name="stepAt"/> seconds on the settle's clock.</summary>
    void Pin(int i, float stepAt)
    {
        var footPose = _skeleton!.GetBoneGlobalPose(_legs![i].Foot);
        _pins[i] = new FootPinState
        {
            Phase = PinPhase.Pinned, StepLength = _stepSeconds, StepAt = stepAt,
            World = _skeleton.GlobalTransform * footPose.Origin,
            WorldRotation = _skeleton.GlobalTransform.Basis.GetRotationQuaternion() * footPose.Basis.GetRotationQuaternion(),
        };
        _pinned[i] = true;
    }

    /// <summary>
    /// Animation pass 3: lets the pins go over <paramref name="seconds"/> instead of at once (the marine moves on while its feet are held: dropping the pins snapped a foot to the
    /// moving pose in one frame, 40 to 95 cm per frame per frame in the transition probe). Each held foot starts its step now (no lift: the moving pose carries the foot itself) and
    /// no foot is pinned again in this settle. <c>--no-p3</c>: <see cref="CancelSettle"/>.
    /// </summary>
    /// <returns>True when a stop settle accepted the release (re-review M-e: the test aid counter counts only those); false for the M40-T5 settle and an ignored second release.</returns>
    public bool ReleaseSettle(float seconds, bool correction = false)
    {
        if (_stopActive) return ReleaseStopSettle(seconds, correction);   // player feel item 2: the stop settle's boots slide onto the pose (once, review B1)
        if (StopJustEnded)
        {
            // B3-TR-02 fix: the settle ended outright in this frame's pose; its boots slide from where they ended (the pose's own ankles, within 0.3 mm) onto the moving pose, as a release does.
            _stopEndedFrame = ulong.MaxValue;
            _stop[0].State = StopBoot.Landed; _stop[1].State = StopBoot.Landed;
            _stopActive = true; _stopReleased = false;
            if (ReleaseStopSettle(seconds, correction)) return true;
            CancelSettle();
            return false;
        }
        if (NoP3 || !_settleActive) { CancelSettle(); return false; }
        for (int i = 0; i < 2; i++)
        {
            _pinned[i] = true;   // no new pin for a foot that lands from now on
            ref var pin = ref _pins[i];
            if (pin.Phase == PinPhase.Off) continue;
            if (_settleClock < pin.StepAt) { pin.StepAt = _settleClock; pin.StepLength = seconds; pin.NoLift = true; }   // a step under way goes on as it was
        }
        return false;
    }

    /// <summary>Drops every pin (the marine moves again, or another pose takes over).</summary>
    public void CancelSettle()
    {
        _stopEndedFrame = ulong.MaxValue;   // B3-TR-02 fix
        if (_stopActive || _stop[0].State != StopBoot.Off || _stop[1].State != StopBoot.Off) { _stop[0] = default; _stop[1] = default; _stopActive = false; }
        if (!_settleActive && _pins[0].Phase == PinPhase.Off && _pins[1].Phase == PinPhase.Off) return;
        _pins[0] = default; _pins[1] = default;
        _pinned[0] = _pinned[1] = false;
        _settleActive = false;
    }

    void StepSettle(float dt)
    {
        if (_stopActive) { _settleClock += dt; _stopDt = dt; return; }   // player feel item 2: the stop settle moves its boots in ApplyStopPins
        if (!_settleActive) return;
        _settleClock += dt;
        for (int i = 0; i < 2; i++)
            if (_pins[i].Phase != PinPhase.Off && _settleClock >= _pins[i].StepAt + _pins[i].StepLength) _pins[i] = default;   // the step is over: the pose's own foot
        // Over when both feet have been pinned and have stepped, or when nothing can land any more (the hold and two steps have passed).
        bool anyPin = _pins[0].Phase != PinPhase.Off || _pins[1].Phase != PinPhase.Off;
        if (!anyPin && ((_pinned[0] && _pinned[1]) || _settleClock > _holdSeconds + 2f * _stepSeconds)) { _settleActive = false; _pinned[0] = _pinned[1] = false; }
    }

    /// <summary>Test aid (player feel item 2, <c>--feel-trace</c>): the settle's state for --feel-trace: active, clock, hold, and per foot the phase, the step start and length, and whether it was pinned.</summary>
    /// The stop settle's columns follow (appended, so older traces keep their columns): the mode (0 none, 1 the stop settle, 2 the M40-T5 settle), the clock at rest (-1: not yet), the stop blend,
    /// per boot the state (0 off, 1 held, 2 moving, 3 landed, 4 nudge, 5 an M40-T5 pin), its move's progress and its moves so far, the largest end residual (cm) and the reach clamps of this settle.
    /// Review B1 / I1 (appended): this character's stop settle releases so far, those a prediction correction caused, and whether the running settle is released (its boots sliding onto the pose).
    public string PinDebug() =>
        $"{(Settling ? 1 : 0)},{_settleClock:F3},{_holdSeconds:F3},{(int)_pins[0].Phase},{_pins[0].StepAt:F3},{_pins[0].StepLength:F3},{(_pinned[0] ? 1 : 0)},{(int)_pins[1].Phase},{_pins[1].StepAt:F3},{_pins[1].StepLength:F3},{(_pinned[1] ? 1 : 0)}," +
        $"{(_stopActive ? 1 : _settleActive ? 2 : 0)},{_stopRestClock:F3},{_stopBlend:F3},{BootState(0)},{_stop[0].U:F3},{_stop[0].Steps},{BootState(1)},{_stop[1].U:F3},{_stop[1].Steps},{_stopResidMax * 100f:F2},{_stopReachEarly},{_stopEarly},{_stopCorrection * 100f:F2},{_pinErrBefore * 100f:F2},{_pinErrAfter * 100f:F2}," +
        $"{_stopReleaseCount},{_stopCorrectionReleaseCount},{(_stopActive && _stopReleased ? 1 : 0)}";

    int BootState(int i) => _stopActive ? (int)_stop[i].State : _settleActive && _pins[i].Phase != PinPhase.Off ? 5 : 0;

    // ---- Player feel item 2 (movement transitions, owner approval 2026-11-30; ours): the stop settle. --------------------------------------------------------------------------------------------
    // The M40-T5 settle above holds the strafe's footprint through the cross-fade and then steps each boot on a fixed timer, after the hips and the weapon have settled (two late
    // steps, 0.35 to 0.4 s after the body). The stop settle pins the boots on the stop and moves each at most once, straight to its spot in the idle (the rest footprint), one after the
    // other: the planted boot holds until the other has landed, a boot in the air goes straight to its spot, nothing lands before the body is at rest, and both are settled within
    // the stop blend plus FootPinRules.StopSettleBudget. NetworkView.StopSettle.cs decides when it begins, comes to rest and lets go (FootPinRules.StopSettle).

    /// <summary>A stop settle's boot: 0 off, 1 held where it was, 2 moving to its spot, 3 landed on its spot, 4 a no-lift nudge (onto the spot, or onto the pose: a release or an end residual).</summary>
    enum StopBoot : byte { Off, Held, Moving, Landed, Nudge }

    struct StopFootState
    {
        public StopBoot State;
        public Vector3 HoldWorld;          // where it is held, or where its move started (world)
        public Quaternion HoldRotWorld;
        public Vector3 RestSkel;           // its spot in the idle (skeleton space) and the foot's turn there
        public Quaternion RestRot;
        public float U;                    // the move's progress, 0 to 1
        public float Start, Plan, Land;    // the move's start and planned seconds on the settle clock; its landing time once the body is at rest (NaN before)
        public float Lift;
        public float ArcSide;              // strafe-legs-1206 review M4: the side a strafe stop's step bows to (+1 / -1), latched on the step's first bowed frame; 0 until then
        public int Steps;                  // moves begun in this settle (the gate expects at most one)
        public bool Waiting;               // held until the other boot has landed
        public bool ToPose;                // a nudge onto the pose's own ankle (a release or a residual) rather than onto the spot; it ends the boot's pin
        public bool ForceLand;             // the other boot's held ankle went out of reach: land now, before the body is at rest
        public bool ReachCounted;          // this boot's reach clamp was counted in this settle
        public bool Early;                 // lead ruling: landing early (the other boot's held ankle neared its reach) on EarlySkel, the ground under the point of its path
        public bool EarlyLanded;           // it landed early, EarlyOffset off its idle spot; corrected by one step after the other has landed when over StopStepMin
        public Vector3 EarlySkel;
        public float EarlyOffset;
        public bool NoEarly;               // an early landing would still need a correction: the held boot keeps the reach clamp
    }

    /// <summary>What <see cref="BeginStopSettle"/> needs: the idle the stop ends in (up to six clips and weights), its cross-fade, whether the body is at rest already and the expected time to rest.</summary>
    /// <param name="Blended">The rest pose is a blend layer (<see cref="BlendStance"/>: the aim-offset idle): its ankles are the leg correction's target, forward kinematics with the reference pose
    /// for the bones a clip does not drive (<see cref="IkAdd"/>); else (a stance of one clip or a pitch triple) the drawn ankles keep those bones as posed.</param>
    /// <param name="RootOffset">Where the own drawn body will come to rest against where it is drawn (game space, m; <see cref="StopSettleBody(bool, float, Vector3)"/>), so the first moves are planned to
    /// the spot they end on (re-review minor 3); zero for remote marines.</param>
    /// <param name="Strafe">strafe-legs-1206 L2: the stop ends a strafe (<see cref="SmContent.StrafeEdges.IsStrafe"/>): the steps bow around the other boot and the boot that would cross steps first (CharacterViewer.StrafeEdges.cs).</param>
public sealed record StopSettleRequest((string Clip, float Weight)[] RestPose, float BlendSeconds, bool AtRest, float ExpectedRestSeconds, bool Blended = false, Vector3 RootOffset = default, bool Strafe = false);

    readonly StopFootState[] _stop = new StopFootState[2];
    bool _stopActive, _stopAtRest, _stopReleased;
    float _stopBlend, _stopRestClock = -1f, _stopExpect, _stopResidMax, _stopDt;
    int _stopFirst, _stopReachEarly;
    bool _stopBothAir;
    HavokTransform[] _restSample = Array.Empty<HavokTransform>();

    /// <summary>True while a stop settle (player feel item 2) is under way.</summary>
    public bool StopSettling => _stopActive;

    /// <summary>The process frame in which the settle's end dropped every boot at once (no hand-off blend); <see cref="ulong.MaxValue"/>: none.</summary>
    ulong _stopEndedFrame = ulong.MaxValue;

    /// <summary>
    /// B3-TR-02 fix (2026-12-05): the stop settle ended outright in this frame's pose (every boot within <see cref="FootPinRules.StopHandOffDrop"/> of the pose, dropped at once). The characters
    /// pose before the networked view reads this frame's input, so a re-press on the end's frame finds the settle already over; the view still asks for the release
    /// (<see cref="FootPinRules.StopSettle"/>'s <c>endedThisFrame</c>) and <see cref="ReleaseSettle"/> slides the boots from where they ended onto the moving pose.
    /// </summary>
    public bool StopJustEnded => !_stopActive && _stopEndedFrame == Engine.GetProcessFrames();

    /// <summary>Test aid counters: stop settles begun, boots that went straight from the air, steps, nudges, reach clamps, end residuals over 2 mm and the largest (m), viewer backstops before rest.</summary>
    public static int StopSettlesBegun, StopAirMoves, StopSteps, StopNudges, StopReachClamps, StopResiduals, StopViewerBackstops;
    public static float StopResidualMax;

    /// <summary>The settle ends at the latest this long after the body came to rest, beyond the stop blend (s; ours).</summary>
    public const float StopBackstopSeconds = 0.25f;

    /// <summary>
    /// The ankle position and the foot's turn of each leg in the pose <paramref name="pose"/> (skeleton space): forward kinematics of each clip at time 0 over the leg's chain (as
    /// <see cref="IkAdd"/>), the positions weighted, the turn of the heaviest clip. False when a clip with weight is not in the rig or no clip has weight.
    /// </summary>
    bool RestFootprint((string Clip, float Weight)[] pose, Vector3[] position, Quaternion[] rotation, float[]? times = null, bool blended = false)
    {
        if (_assets is null || _legs is null || _legs.Length != 2) return false;
        var sk = _assets.Model.Rig.Skeleton;
        position[0] = position[1] = Vector3.Zero;
        float total = 0f, best = -1f;
        for (int e = 0; e < pose.Length; e++)
        {
            var (name, weight) = pose[e];
            if (!(weight > 1e-4f)) continue;
            if (_assets.Animation(name) is not { } clip) return false;
            if (!TrackOfBone.TryGetValue(clip, out var trackOf))
            {
                trackOf = new int[sk.BoneNames.Count];
                Array.Fill(trackOf, -1);
                for (int t = 0; t < clip.TrackToBone.Length; t++) if ((uint)clip.TrackToBone[t] < (uint)trackOf.Length) trackOf[clip.TrackToBone[t]] = t;
                TrackOfBone.Add(clip, trackOf);
            }
            int tracks = clip.Animation.TrackCount;
            if (_restSample.Length < tracks) _restSample = new HavokTransform[tracks];
            clip.Animation.SampleInto(times is not null && e < times.Length ? Math.Clamp(times[e], 0f, clip.Animation.Duration) : 0f, _restSample);
            for (int l = 0; l < 2; l++)
            {
                System.Numerics.Matrix4x4 model = System.Numerics.Matrix4x4.Identity;
                foreach (int b in _legs[l].Chain)
                {
                    // A bone the clip does not drive keeps the pose it has (ApplyStances leaves it), not the reference pose.
                    // A bone the clip does not drive: a blend layer's leg correction aims at the reference pose for it (IkAdd); a plain stance leaves it as posed (ApplyStances).
                    var local = trackOf[b] >= 0 ? _restSample[trackOf[b]] : blended ? sk.ReferencePose[b] : CurrentLocal(b) ?? sk.ReferencePose[b];
                    model = local.ToMatrix() * model;   // row-vector convention: child * parent
                }
                position[l] += new Vector3(model.M41, model.M42, model.M43) * weight;
                if (weight > best)
                {
                    var q = System.Numerics.Quaternion.Normalize(System.Numerics.Quaternion.CreateFromRotationMatrix(model));
                    rotation[l] = new Quaternion(q.X, q.Y, q.Z, q.W);
                }
            }
            if (weight > best) best = weight;
            total += weight;
        }
        if (total <= 1e-4f) return false;
        position[0] /= total; position[1] /= total;
        return true;
    }

    /// <summary>The skeleton's current local pose of bone <paramref name="b"/> as a Havok transform (null without a skeleton or for a bone out of range).</summary>
    HavokTransform? CurrentLocal(int b)
    {
        if (_skeleton is null || b < 0 || b >= _skeleton.GetBoneCount()) return null;
        var p = _skeleton.GetBonePosePosition(b); var q = _skeleton.GetBonePoseRotation(b); var s = _skeleton.GetBonePoseScale(b);
        return new HavokTransform(new System.Numerics.Vector3(p.X, p.Y, p.Z), new System.Numerics.Quaternion(q.X, q.Y, q.Z, q.W), new System.Numerics.Vector3(s.X, s.Y, s.Z));
    }

    /// <summary>
    /// Begins a stop settle from the pose shown last (player feel item 2): each boot on the ground (toe under <see cref="PlantedToe"/>) is pinned where it is; the first boot
    /// (<see cref="FootPinRules.StopFirstFoot"/>) starts its move to its spot in <paramref name="r"/>'s rest pose now, the other holds until it has landed (both in the air: they move together and land
    /// <see cref="FootPinRules.StopLandGap"/> apart). Returns the boots it holds or moves (2), or 0 and no settle when pins are off, the legs are not resolved, the stances are not driving the pose or the
    /// rest footprint cannot be computed.
    /// </summary>
    public int BeginStopSettle(StopSettleRequest r)
    {
        CancelSettle();
        if (NoFootPins || NoLegIk || _skeleton is null || !_stanceMode) return 0;
        ResolveLegs();
        if (_legs is null || _legs.Length != 2) return 0;
        _toeBones = [_skeleton.FindBone("RIG_L_Toe"), _skeleton.FindBone("RIG_R_Toe")];
        if (_toeBones[0] < 0 || _toeBones[1] < 0) return 0;
        var restPos = new Vector3[2];
        var restRot = new Quaternion[2];
        if (!RestFootprint(r.RestPose, restPos, restRot, null, r.Blended)) return 0;
        if (r.RestPose.Length > 0 && FootprintCalibration.TryGetValue(HeaviestOf(r.RestPose), out var calibration)) { restPos[0] += calibration[0]; restPos[1] += calibration[1]; }
        float blend = float.IsFinite(r.BlendSeconds) && r.BlendSeconds > 0f ? r.BlendSeconds : StanceFadeSeconds;
        var toe = new float[2];
        var distance = new float[2];
        var planted = new bool[2];
        var g = _skeleton.GlobalTransform;
        var gRot = g.Basis.GetRotationQuaternion();
        // Re-review minor 3: the moves end on the spot for the body at rest (RestSkel plus the root offset, StopWanted), so they are planned with the distance to it.
        _stopRootOffset = r.RootOffset.IsFinite() && FootPinRules.RootOffsetCompensated(r.RootOffset.Length()) ? r.RootOffset : Vector3.Zero;
        var offsetSkel = g.AffineInverse().Basis * StopRootOffsetWorld();
        for (int i = 0; i < 2; i++)
        {
            toe[i] = _skeleton.GetBoneGlobalPose(_toeBones[i]).Origin.Z;   // skeleton space: Z up, the feet's plane at 0
            var foot = _skeleton.GetBoneGlobalPose(_legs[i].Foot);
            distance[i] = new Vector2(foot.Origin.X - restPos[i].X - offsetSkel.X, foot.Origin.Y - restPos[i].Y - offsetSkel.Y).Length();
            planted[i] = toe[i] < PlantedToe;
            _stop[i] = new StopFootState
            {
                State = StopBoot.Held, HoldWorld = g * foot.Origin, HoldRotWorld = StopUnit(gRot * foot.Basis.GetRotationQuaternion()),
                RestSkel = restPos[i], RestRot = StopUnit(restRot[i]), Land = float.NaN,
            };
        }
        if (_stopDegenerate) { _stopDegenerate = false; StopDegenerateEnds++; return 0; }   // a foot turn of the pose was not finite (QA re-gate): no settle
        _stopActive = true; _settleClock = 0f; _stopDt = 0f; _stopReleased = false;
        _stopPoseTransform = g;   // re-review M-c: the transform this frame was posed with, so LateFootPins' teleport check covers the first frame too
        _stopBlend = blend; _stopAtRest = r.AtRest; _stopRestClock = r.AtRest ? 0f : -1f;
        _stopExpect = float.IsFinite(r.ExpectedRestSeconds) ? MathF.Max(0f, r.ExpectedRestSeconds) : 0f;
        _stopRestClip = null; float heaviest = -1f;
        foreach (var (clip, weight) in r.RestPose) if (weight > heaviest) { heaviest = weight; _stopRestClip = clip; }
        _stopResidMax = 0f; _stopReachEarly = 0; _stopEarly = 0; _stopCorrection = 0f;
        _stopStrafe = r.Strafe && _legRules && !NoStrafeStop;   // strafe-legs-1206 L2
        int first = StrafeFirstStep(FootPinRules.StopFirstFoot(planted[0], planted[1], toe[0], toe[1], distance[0], distance[1]), planted[0], planted[1], offsetSkel);
        _stopFirst = first;
        _stopBothAir = !planted[0] && !planted[1];
        StartStopMove(first, distance[first], airborne: !planted[first], first: true);
        if (_stopBothAir)
        {
            StartStopMove(1 - first, distance[1 - first], airborne: true, first: true);
            // the second lands at least the gap after the first
            ref var second = ref _stop[1 - first];
            second.Plan = MathF.Max(second.Plan, _stop[first].Plan + FootPinRules.StopLandGap);
        }
        else _stop[1 - first].Waiting = true;
        StopSettlesBegun++;
        FootPinLatePass.EnsureStarted(this);
        return 2;
    }

    /// <summary>Starts boot <paramref name="i"/>'s one move to its spot, <paramref name="distance"/> metres away: a boot in the air without a lift, a planted one as a step (<see cref="FootPinRules.StopStep"/>).</summary>
    void StartStopMove(int i, float distance, bool airborne, bool first)
    {
        ref var b = ref _stop[i];
        var plan = FootPinRules.StopStep(distance, _stopBlend);
        float seconds = plan.Seconds > 0f ? plan.Seconds : FootPinRules.StopNudgeSeconds;
        if (first && !_stopAtRest) seconds = MathF.Max(seconds, _stopExpect);   // the first boot does not land before the body is at rest
        b.State = plan.IsStep || airborne ? StopBoot.Moving : StopBoot.Nudge;
        b.Lift = airborne ? 0f : plan.Lift;
        b.U = 0f; b.Start = _settleClock; b.Plan = seconds; b.Land = _stopAtRest ? _settleClock + seconds : float.NaN;
        b.Waiting = false; b.ToPose = false; b.ArcSide = 0f;
        b.Steps++;
        if (airborne) StopAirMoves++; else if (plan.IsStep) StopSteps++; else StopNudges++;
    }

    /// <summary>
    /// The caller's word on the body each frame of a stop settle: <paramref name="atRest"/> once its speed is at rest, else the expected seconds to rest (the first boot's move is stretched to it, so it
    /// does not hover at <see cref="FootPinRules.StopHoverFraction"/>).
    /// </summary>
    public void StopSettleBody(bool atRest, float secondsToRest) => StopSettleBody(atRest, secondsToRest, Vector3.Zero);

    /// <summary>As above, with <paramref name="rootOffset"/>: where the drawn body will come to rest against where it is drawn now (game space, metres; the own marine's drawn root overshoots
    /// the predicted stop and creeps back, M36 / <c>OwnShownState</c>): the idle spots and the landed pins are placed for the body at rest, so the boots stay put while the root creeps back.</summary>
    public void StopSettleBody(bool atRest, float secondsToRest, Vector3 rootOffset)
    {
        if (!_stopActive) return;
        _stopRootOffset = rootOffset.IsFinite() && FootPinRules.RootOffsetCompensated(rootOffset.Length()) ? rootOffset : Vector3.Zero;   // re-review I-1: the release's bound
        if (_stopAtRest) return;
        if (!atRest) { if (float.IsFinite(secondsToRest)) _stopExpect = MathF.Max(0f, secondsToRest); return; }
        _stopAtRest = true; _stopRestClock = _settleClock;
        // Each boot under way lands at its own pace from where it is (the rest of its planned time, not sooner); both from the air: the second at least the gap after the first.
        for (int i = 0; i < 2; i++)
        {
            ref var b = ref _stop[i];
            if (b.State is StopBoot.Moving or StopBoot.Nudge && !b.ToPose)
                b.Land = MathF.Max(b.Start + b.Plan, _settleClock + (1f - b.U) * b.Plan);
        }
        if (_stopBothAir)
        {
            ref var a = ref _stop[_stopFirst];
            ref var c = ref _stop[1 - _stopFirst];
            if (a.State is StopBoot.Moving or StopBoot.Nudge && c.State is StopBoot.Moving or StopBoot.Nudge) c.Land = MathF.Max(c.Land, a.Land + FootPinRules.StopLandGap);
        }
    }

    /// <summary>
    /// A release (the marine moves on, or no rest came): every boot slides from where it is drawn onto the pose over <paramref name="seconds"/>, no lift; nothing is pinned again in this settle.
    /// Review B1 (2026-12-01): once per settle. A released settle (also the end's hand-off, which blends onto the pose itself) ignores a further release: restarting the slide every frame from where
    /// the boot was drawn (its start, its progress and its landing reset) moved it about 3 % of the way a frame, dragged at the reach clamp for as long as the marine moved.
    /// </summary>
    bool ReleaseStopSettle(float seconds, bool correction = false)
    {
        if (_stopReleased) return false;
        if (_skeleton is null || _legs is null) { CancelSettle(); return false; }
        _stopReleaseCount++;
        if (correction) _stopCorrectionReleaseCount++;
        var g = _skeleton.GlobalTransform;
        var gRot = g.Basis.GetRotationQuaternion();
        for (int i = 0; i < 2; i++)
        {
            ref var b = ref _stop[i];
            if (b.State == StopBoot.Off) continue;
            var foot = _skeleton.GetBoneGlobalPose(_legs[i].Foot);   // the pose shown last, with the pin
            b.HoldWorld = g * foot.Origin; b.HoldRotWorld = StopUnit(gRot * foot.Basis.GetRotationQuaternion());
            b.State = StopBoot.Nudge; b.ToPose = true; b.Lift = 0f; b.U = 0f; b.Start = _settleClock;
            b.Plan = MathF.Max(seconds, 1e-3f); b.Land = _settleClock + b.Plan; b.Waiting = false;
        }
        _stopReleased = true;
        return true;
    }

    /// <summary>The stances show one layer at its full fade and no snapshot: the cross-fade into the standing stance is over.</summary>
    bool StanceSettled()
    {
        if (!_stanceMode || _snapActive || _layers.Count != 1 || _layers[0].Fade < 1f || _layers[0].Target < 1f) return false;
        if (_stopRestClip is not { } rest) return true;
        var l = _layers[0];   // the one layer must be the idle the settle aims at (a run blend at rest is not)
        bool Is(HavokBoundAnimation? a) => a is not null && string.Equals(a.Name, rest, StringComparison.OrdinalIgnoreCase);
        if (l.Blend is not null) return BlendLeadIs(l, rest);
        return Is(l.Mid) || Is(l.Low) || Is(l.High);
    }

    /// <summary>
    /// Whether a blend layer's heaviest clip is <paramref name="clip"/>: the layer is the rest idle itself. A run's blend space holds the same standing clip as its idle share (the heavy bolter's and the pistol's
    /// families: <c>SM_NAV_TB_Idle_S_AimFoward_01</c>, <c>SM_NAV_IdleL_CS_01</c>), so containing it is not enough: the footprint was read from the running pose and the boots landed 25 to 100 cm off.
    /// </summary>
    static bool BlendLeadIs(Layer l, string clip)
    {
        int best = -1; float w = 0f;
        for (int i = 0; i < l.BlendWeights.Length; i++) if (l.BlendAnims[i] is not null && l.BlendWeights[i] > w) { w = l.BlendWeights[i]; best = i; }
        return best >= 0 && string.Equals(l.Blend![best].Clip, clip, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The rest footprint from the idle layer as it plays (once the stances have it): its clips at their own times and weights, so the spots follow where the idle really puts the ankles
    /// (the time-0 estimate of <see cref="BeginStopSettle"/> was a few millimetres off by the time the cross-fade ended). False while no layer is the rest idle.
    /// </summary>
    bool LiveRestFootprint(Vector3[] position, Quaternion[] rotation)
    {
        if (_stopRestClip is not { } rest) return false;
        foreach (var l in _layers)
        {
            if (l.Target < 1f) continue;
            if (l.Blend is not null)
            {
                if (!BlendLeadIs(l, rest)) continue;
                int n = 0;
                for (int i = 0; i < l.BlendAnims.Length; i++) if (l.BlendAnims[i] is not null && l.BlendWeights[i] > 1e-3f) n++;
                if (_livePose.Length < n) { _livePose = new (string, float)[n]; _liveTimes = new float[n]; }
                n = 0;
                for (int i = 0; i < l.BlendAnims.Length; i++)
                    if (l.BlendAnims[i] is { } a && l.BlendWeights[i] > 1e-3f) { _livePose[n] = (a.Name, l.BlendWeights[i]); _liveTimes[n] = BlendTime(l, i); n++; }
                for (int i = n; i < _livePose.Length; i++) _livePose[i].Weight = 0f;
                return RestFootprint(_livePose, position, rotation, _liveTimes, blended: true);
            }
            bool Is(HavokBoundAnimation? a) => a is not null && string.Equals(a.Name, rest, StringComparison.OrdinalIgnoreCase);
            if (!(Is(l.Mid) || Is(l.Low) || Is(l.High))) continue;
            int k = 0;
            _livePose[k++] = (l.Mid!.Name, l.WMid);
            if (l.Low is not null && l.WLow > 0f) _livePose[k++] = (l.Low.Name, l.WLow);
            if (l.High is not null && l.WHigh > 0f) _livePose[k++] = (l.High.Name, l.WHigh);
            for (int i = k; i < _livePose.Length; i++) _livePose[i].Weight = 0f;
            Array.Fill(_liveTimes, l.Time);
            return RestFootprint(_livePose, position, rotation, _liveTimes);
        }
        return false;
    }

    readonly Vector3[] _livePos = new Vector3[2];
    readonly Quaternion[] _liveRot = new Quaternion[2];
    readonly Vector3[] _calibration = new Vector3[2];
    // Review M7: LiveRestFootprint's pose and clip times, reused (a layer holds a few clips); unused slots weigh nothing.
    (string Clip, float Weight)[] _livePose = new (string, float)[8];
    float[] _liveTimes = new float[8];
    int _stopReleaseCount, _stopCorrectionReleaseCount;

    static int _stopFkDebug;

    /// <summary>Per rest idle (its heaviest clip): the drawn ankles less the forward kinematics, skeleton space, measured at the end of the last settle into it (see ApplyStopPins).</summary>
    static readonly System.Collections.Generic.Dictionary<string, Vector3[]> FootprintCalibration = new(StringComparer.OrdinalIgnoreCase);

    static string HeaviestOf((string Clip, float Weight)[] pose)
    {
        string best = pose[0].Clip; float w = -1f;
        foreach (var (c, x) in pose) if (x > w) { w = x; best = c; }
        return best;
    }

    /// <summary>Test aid (<c>--feel-trace</c>, the first six settles): per chain bone of the left leg, whether the rest layer's dominant clip drives it and where forward kinematics and the drawn pose put it.</summary>
    void StopFkDebug()
    {
        if (_assets is null || _skeleton is null || _legs is null || _stopRestClip is null) return;
        var sk = _assets.Model.Rig.Skeleton;
        var layer = _layers.Count > 0 ? _layers[0] : null;
        if (_assets.Animation(_stopRestClip) is not { } clip) return;
        if (!TrackOfBone.TryGetValue(clip, out var trackOf)) return;
        if (_restSample.Length < clip.Animation.TrackCount) _restSample = new HavokTransform[clip.Animation.TrackCount];
        clip.Animation.SampleInto(0f, _restSample);
        var sb = new System.Text.StringBuilder($"STOPFK {_stopRestClip} layer {layer?.Key} blend {layer?.Blend is not null}:");
        System.Numerics.Matrix4x4 model = System.Numerics.Matrix4x4.Identity;
        foreach (int b in _legs[0].Chain)
        {
            var local = trackOf[b] >= 0 ? _restSample[trackOf[b]] : sk.ReferencePose[b];
            model = local.ToMatrix() * model;
            var drawn = _skeleton.GetBoneGlobalPose(b).Origin;
            sb.Append($" {sk.BoneNames[b]}{(trackOf[b] >= 0 ? "" : "(undriven)")} fk {model.M41:F3}/{model.M42:F3}/{model.M43:F3} drawn {drawn.X:F3}/{drawn.Y:F3}/{drawn.Z:F3};");
        }
        GD.Print(sb.ToString());
    }

    string? _stopRestClip;
    Vector3 _stopRootOffset;   // game space (the character's parent), see StopSettleBody

    /// <summary>The root offset in world space (the character's parent turns game space into the scene's).</summary>
    Vector3 StopRootOffsetWorld() => _stopRootOffset == Vector3.Zero ? Vector3.Zero : (GetParentOrNull<Node3D>()?.GlobalTransform.Basis ?? Basis.Identity) * _stopRootOffset;

    /// <summary>Moves, holds and ends the stop settle's boots after the pose is built (<see cref="ApplyFootPins"/>).</summary>
    void ApplyStopPins()
    {
        var sk = _skeleton!;
        var legs = _legs!;
        var g = sk.GlobalTransform;
        _stopPoseTransform = g;   // LateFootPins solves the held boots again when the view has moved the character since
        var toSkeleton = g.AffineInverse();
        var gRot = g.Basis.GetRotationQuaternion();
        var skeletonRotationInverse = gRot.Inverse();
        float dt = _stopDt;
        _stopDt = 0f;
        // Once the stances play the rest idle: its live footprint replaces the estimate; boots under way aim at it, landed ones creep onto it (at most FootPinRules.StopConvergeSpeed).
        // Once the stances show only the rest idle at its full fade, the pose's own ankles (before the pins) are the footprint itself; their difference from the forward kinematics is kept per
        // idle (FootprintCalibration) for the next settle into it (the heavy bolter's and the pistol's idles: other layers move their legs after the stance, so the kinematics alone missed by up to 90 cm).
        bool settled = !_stopReleased && StanceSettled();
        bool live = !_stopReleased && LiveRestFootprint(_livePos, _liveRot);
        if (live && _stopRestClip is { } key)
        {
            if (settled)
            {
                for (int i = 0; i < 2; i++) { var own = sk.GetBoneGlobalPose(legs[i].Foot); _calibration[i] = own.Origin - _livePos[i]; _livePos[i] = own.Origin; _liveRot[i] = own.Basis.GetRotationQuaternion(); }
                // Review M4: the calibration is shared by every marine (keyed by the idle clip), so a pose whose legs a turn-in-place clip moves is not written into it (the spine twist turns
                // only the spine, which is not on the legs' chains).
                if (TurnLayerState is null)
                {
                    if (!FootprintCalibration.TryGetValue(key, out var stored)) FootprintCalibration[key] = stored = new Vector3[2];
                    stored[0] = _calibration[0]; stored[1] = _calibration[1];
                }
            }
            else if (FootprintCalibration.TryGetValue(key, out var cal)) { _livePos[0] += cal[0]; _livePos[1] += cal[1]; }
        }
        if (live)
        {
            var offset = StopRootOffsetWorld();
            for (int i = 0; i < 2; i++)
            {
                ref var b = ref _stop[i];
                b.RestSkel = _livePos[i]; b.RestRot = StopUnit(_liveRot[i]);
                if (b.State != StopBoot.Landed || !_stopAtRest || b.EarlyLanded) continue;
                var target = g * _livePos[i] + offset;
                var gap = target - b.HoldWorld;
                float len = gap.Length();
                float frame = dt > 0f ? dt : 1f / 60f;
                float most = FootPinRules.StopConvergeStep(frame);   // review M1: by the frame's time (0.5 mm and a fifth of the turn at 60 fps, as before)
                b.HoldWorld = len <= most ? target : b.HoldWorld + gap / len * most;
                b.HoldRotWorld = StopSlerp(b.HoldRotWorld, gRot * _liveRot[i], FootPinRules.StopConvergeTurn(frame));   // QA re-gate: the per-frame slerp of its own last value drifted off unit
            }
        }
        // Review M3: a settle whose body has not come to rest by the viewer's backstop (the caller stopped stepping it) lets go as a release does.
        if (!_stopReleased && !_stopAtRest && _settleClock > FootPinRules.StopViewerBackstopSeconds) { ReleaseStopSettle(FootPinRules.StopReleaseSeconds); StopViewerBackstops++; }
        // The end: both boots landed, the body at rest and the cross-fade into the standing stance over (or the backstop): drop the pins, nudging any residual over 2 mm onto the pose.
        bool backstop = _stopAtRest && _settleClock > _stopRestClock + _stopBlend + StopBackstopSeconds;
        bool landed = _stop[0].State is StopBoot.Landed && _stop[1].State is StopBoot.Landed;
        if (!_stopReleased && _stopAtRest && ((landed && StanceSettled()) || backstop))
        {
            if (FeelTrace.Enabled && _stopFkDebug++ < 6) StopFkDebug();   // test aid: where the footprint's forward kinematics part from the drawn pose
            for (int i = 0; i < 2; i++)
            {
                ref var b = ref _stop[i];
                if (b.State == StopBoot.Off || b.ToPose) continue;
                var pose = sk.GetBoneGlobalPose(legs[i].Foot);
                Vector3 drawn;
                Quaternion drawnRotation;
                if (b.State is StopBoot.Held or StopBoot.Landed) { drawn = toSkeleton * b.HoldWorld; drawnRotation = skeletonRotationInverse * b.HoldRotWorld; }
                else drawn = StopWanted(ref b, toSkeleton, skeletonRotationInverse, pose.Origin, pose.Basis.GetRotationQuaternion(), out drawnRotation, i);
                float residual = drawn.DistanceTo(pose.Origin);
                // QA fix (fourth rulings, the settle-end pop): FootPinRules.StopHandOff drops a residual of at most 0.3 mm at once and blends anything larger onto the pose over StopNudgeSeconds
                // (a 2 to 4 mm hand-off moved the boot in one frame); over 2 mm it still counts as a residual (gate T4).
                var handOff = FootPinRules.StopHandOff(residual);
                if (!handOff.Blend) { b.State = StopBoot.Off; continue; }
                if (handOff.CountsAsResidual) { _stopResidMax = MathF.Max(_stopResidMax, residual); StopResiduals++; StopResidualMax = MathF.Max(StopResidualMax, residual); }
                b.HoldWorld = g * drawn; b.HoldRotWorld = StopUnit(gRot * drawnRotation);
                b.State = StopBoot.Nudge; b.ToPose = true; b.Lift = 0f; b.U = 0f; b.Start = _settleClock; b.Plan = handOff.Seconds; b.Land = _settleClock + b.Plan;
            }
            _stopReleased = true;
            // B3-TR-02 fix: every boot dropped at once (the settle ends below, before this frame's input): a release on this frame still slides them (StopJustEnded, ReleaseSettle).
            if (_stop[0].State == StopBoot.Off && _stop[1].State == StopBoot.Off) _stopEndedFrame = Engine.GetProcessFrames();
        }
        for (int i = 0; i < 2; i++)
        {
            ref var b = ref _stop[i];
            if (b.State == StopBoot.Off) continue;
            var ownPose = sk.GetBoneGlobalPose(legs[i].Foot);   // where the pose puts the ankle, and how it turns the foot
            // Progress: toward the landing time once the body is at rest; while it brakes toward the expected rest, never past the hover share.
            if (b.State is StopBoot.Moving or StopBoot.Nudge && dt > 0f)
            {
                float target = float.IsFinite(b.Land) ? b.Land : MathF.Max(b.Start + b.Plan, _settleClock + _stopExpect);
                float left = target - (_settleClock - dt);
                b.U = left <= dt ? 1f : b.U + (1f - b.U) * dt / left;
                if (!_stopAtRest && !b.ToPose && !b.ForceLand) b.U = MathF.Min(b.U, FootPinRules.StopHoverFraction);
                b.U = Math.Clamp(b.U, 0f, 1f);
            }
            Vector3 wanted;
            Quaternion wantedRotation;
            if (b.State is StopBoot.Held or StopBoot.Landed) { wanted = toSkeleton * b.HoldWorld; wantedRotation = skeletonRotationInverse * b.HoldRotWorld; }
            else wanted = StopWanted(ref b, toSkeleton, skeletonRotationInverse, ownPose.Origin, ownPose.Basis.GetRotationQuaternion(), out wantedRotation, i);
            // The reach guard (review S1, kept): a held ankle the leg cannot reach is held on the edge of the reach; a waiting boot then lets the other land at once and steps itself.
            var hip = sk.GetBoneGlobalPose(legs[i].Thigh).Origin;
            var knee = sk.GetBoneGlobalPose(legs[i].Calf).Origin;
            float legLength = hip.DistanceTo(knee) + knee.DistanceTo(ownPose.Origin);
            if (b.State == StopBoot.Held && b.Waiting && FootPinRules.NearReach(hip.DistanceTo(wanted), legLength))
            {
                ref var other = ref _stop[1 - i];
                if (StopEarlyLand && other.State is StopBoot.Moving or StopBoot.Nudge && !other.ToPose && !other.Early && !other.NoEarly) EarlyLand(ref other, 1 - i, toSkeleton, skeletonRotationInverse, g);
            }
            if (FootPinRules.OutOfReach(hip.DistanceTo(wanted), legLength))
            {
                if (b.State is StopBoot.Held or StopBoot.Landed)
                {
                    if (!b.ReachCounted) { b.ReachCounted = true; _stopReachEarly++; PinsSteppedEarly++; StopReachClamps++; }
                    if (b.Waiting)
                    {
                        ref var other = ref _stop[1 - i];
                        if (other.State is StopBoot.Moving or StopBoot.Nudge && !other.ToPose) { other.U = 1f; other.Land = _settleClock; other.ForceLand = true; }
                    }
                }
                var reach = wanted - hip;
                if (reach.LengthSquared() > 1e-8f) wanted = hip + reach.Normalized() * legLength * 0.999f;
            }
            SolveLeg(legs[i], wanted);
            var calfRotation = sk.GetBoneGlobalPose(legs[i].Calf).Basis.GetRotationQuaternion();
            sk.SetBonePoseRotation(legs[i].Foot, (calfRotation.Inverse() * wantedRotation).Normalized());
            if (b.State is StopBoot.Moving or StopBoot.Nudge && b.U >= 1f)
            {
                if (b.ToPose) { b.State = StopBoot.Off; continue; }
                // Landed on its spot: pinned there in world space; the boot waiting for it starts its own move.
                if (b.Early)
                {
                    b.State = StopBoot.Landed; b.HoldWorld = g * b.EarlySkel; b.HoldRotWorld = StopUnit(gRot * b.RestRot);
                    b.Early = false; b.EarlyLanded = true; b.ForceLand = false;
                    b.EarlyOffset = new Vector2(b.EarlySkel.X - b.RestSkel.X, b.EarlySkel.Y - b.RestSkel.Y).Length();
                    StopEarlyLandings++; _stopEarly++;
                }
                else { b.State = StopBoot.Landed; b.HoldWorld = g * b.RestSkel + StopRootOffsetWorld(); b.HoldRotWorld = StopUnit(gRot * b.RestRot); b.EarlyLanded = false; }
                ref var other = ref _stop[1 - i];
                if (other.Waiting && other.State == StopBoot.Held)
                {
                    var otherHeld = toSkeleton * other.HoldWorld;
                    var spot = other.RestSkel + toSkeleton.Basis * StopRootOffsetWorld();   // re-review minor 3: the spot the move ends on
                    StartStopMove(1 - i, new Vector2(otherHeld.X - spot.X, otherHeld.Y - spot.Y).Length(), airborne: false, first: false);
                }
                else if (!b.EarlyLanded && other.EarlyLanded && other.State == StopBoot.Landed)
                {
                    // The boot that landed early: one correction step when it is more than StopStepMin off its spot; under it, it stays where it is (the creep and the IK keep it).
                    var otherHeld = toSkeleton * other.HoldWorld;
                    var spot = other.RestSkel + toSkeleton.Basis * StopRootOffsetWorld();
                    float off = new Vector2(otherHeld.X - spot.X, otherHeld.Y - spot.Y).Length();
                    other.EarlyLanded = false;
                    if (FootPinRules.EarlyLandCorrects(off))
                    {
                        StartStopMove(1 - i, off, airborne: false, first: false);
                        StopCorrections++; _stopCorrection = MathF.Max(_stopCorrection, off); StopCorrectionMax = MathF.Max(StopCorrectionMax, off);
                    }
                }
            }
        }
        KeepLegsApart(StopShare(0), StopShare(1));   // strafe-legs-1206: a stepping boot goes around the planted leg, not through it
        if (_stop[0].State == StopBoot.Off && _stop[1].State == StopBoot.Off) _stopActive = false;
        // QA re-gate (2026-12-02): a turn that was not finite or had no length ends the settle this frame (the pose's own feet next frame) instead of failing every frame after it.
        if (_stopDegenerate) { _stopDegenerate = false; CancelSettle(); StopDegenerateEnds++; }
    }

    /// <summary>
    /// After the character is placed for this frame (<see cref="FootPinLatePass"/>): the held and landed boots of a stop settle are solved again against the transform it is drawn with (the pose
    /// ran against the last frame's). Nothing when no stop settle runs or the character has not moved since the pose.
    /// </summary>
    public void LateFootPins()
    {
        _pinErrBefore = _pinErrAfter = 0f;
        if (!_stopActive || _skeleton is null || _legs is null || _legs.Length != 2 || !_stanceMode) return;
        var g = _skeleton.GlobalTransform;
        if (g.IsEqualApprox(_stopPoseTransform)) return;
        // Review M2: a body placed more than a metre from where it was posed this frame (a respawn, a teleport) drops the pins, as ApplyFootPins does between frames. BeginStopSettle keeps the
        // transform the settle begins with (it begins during the placement, after the frame's pose; without it a first build compared an older settle's and dropped 73 of 78 settles here).
        var moved = g.Origin - _stopPoseTransform.Origin;
        if (FootPinRules.Teleported(moved.X, moved.Y, moved.Z)) { CancelSettle(); PinsDroppedTeleport++; return; }
        var toSkeleton = g.AffineInverse();
        var skeletonRotationInverse = g.Basis.GetRotationQuaternion().Inverse();
        for (int i = 0; i < 2; i++)
        {
            ref var b = ref _stop[i];
            if (b.State is not (StopBoot.Held or StopBoot.Landed)) continue;
            var wanted = toSkeleton * b.HoldWorld;
            var hip = _skeleton.GetBoneGlobalPose(_legs[i].Thigh).Origin;
            var knee = _skeleton.GetBoneGlobalPose(_legs[i].Calf).Origin;
            var ankle = _skeleton.GetBoneGlobalPose(_legs[i].Foot).Origin;
            float legLength = hip.DistanceTo(knee) + knee.DistanceTo(ankle);
            if (FootPinRules.OutOfReach(hip.DistanceTo(wanted), legLength))
            {
                var reach = wanted - hip;
                if (reach.LengthSquared() > 1e-8f) wanted = hip + reach.Normalized() * legLength * 0.999f;
            }
            _pinErrBefore = MathF.Max(_pinErrBefore, (g * ankle).DistanceTo(b.HoldWorld));   // where the pin would be drawn without this pass
            SolveLeg(_legs[i], wanted);
            var calfRotation = _skeleton.GetBoneGlobalPose(_legs[i].Calf).Basis.GetRotationQuaternion();
            _skeleton.SetBonePoseRotation(_legs[i].Foot, (calfRotation.Inverse() * (skeletonRotationInverse * b.HoldRotWorld)).Normalized());
            _pinErrAfter = MathF.Max(_pinErrAfter, (g * _skeleton.GetBoneGlobalPose(_legs[i].Foot).Origin).DistanceTo(b.HoldWorld));
        }
        KeepLegsApart(StopShare(0), StopShare(1));   // strafe-legs-1206
    }

    /// <summary>strafe-legs-1206: a stop boot's share of the leg separation's push (a held or landed boot stays where it is pinned).</summary>
    float StopShare(int i) => _stop[i].State is StopBoot.Held or StopBoot.Landed ? 0f : 1f;

    Transform3D _stopPoseTransform;
    int _stopEarly;
    float _stopCorrection, _pinErrBefore, _pinErrAfter;
    /// <summary>Test aid counters: early landings (lead ruling, reach) and correction steps, the largest correction (m).</summary>
    public static int StopEarlyLandings, StopCorrections, StopEarlySkipped;

    /// <summary>
    /// <c>--stop-early-land</c> (test aid, off by default): the early landing at the reach of the lead's rulings. Off since the final gate (2026-11-30): aimed at the idle spot and clamped, it still
    /// left a correction step after 11 to 22 % of the relaxed and ready stops (up to 32 cm; the limit was 5 %, 20 cm), so by the second ruling's last step the held boot keeps the reach clamp.
    /// </summary>
    public static readonly bool StopEarlyLand = OS.GetCmdlineUserArgs().Contains("--stop-early-land");
    public static float StopCorrectionMax;

    /// <summary>
    /// Lead rulings 2026-11-30 (reach): the boot in the air lands at once. Second ruling: the ground under the point of its path left corrections over 20 cm in 15 to 30 % of the heavy bolter's and the
    /// pistol's ready stops, so it lands on its idle spot, clamped to its leg's reach from the hip (the time of a step that long, no lift, no hover); a boot the clamp leaves more than 4 cm off is
    /// corrected after the other has landed as before. <paramref name="leg"/> is the boot's own leg.
    /// </summary>
    void EarlyLand(ref StopFootState o, int leg, Transform3D toSkeleton, Quaternion skeletonRotationInverse, Transform3D g)
    {
        var start = toSkeleton * o.HoldWorld;
        float u = Math.Clamp(o.U, 0f, 1f), ease = u * u * (3f - 2f * u);
        var rest = o.RestSkel + toSkeleton.Basis * StopRootOffsetWorld();
        // strafe-legs-1206 review M1: where the boot is drawn now, with a strafe stop's bow (StopWanted's point): the early landing starts from there, not from the straight line.
        var drawn = start.Lerp(rest, ease) + new Vector3(0f, 0f, o.Lift * MathF.Sin(MathF.PI * u)) + StrafeArc(leg, start, rest, ease, toSkeleton);
        var startRotation = skeletonRotationInverse * o.HoldRotWorld;
        var target = rest;
        if (_skeleton is not null && _legs is not null)
        {
            var hip = _skeleton.GetBoneGlobalPose(_legs[leg].Thigh).Origin;
            var knee = _skeleton.GetBoneGlobalPose(_legs[leg].Calf).Origin;
            float reach = (hip.DistanceTo(knee) + knee.DistanceTo(_skeleton.GetBoneGlobalPose(_legs[leg].Foot).Origin)) * 0.999f;
            var d = target - hip;
            if (d.Length() > reach && d.LengthSquared() > 1e-8f) target = hip + d.Normalized() * reach;
        }
        // Second ruling, last step: when even the clamped spot is more than StopStepMin off the idle spot (a correction step would follow), the boot does not land early; the held boot keeps the
        // reach clamp instead (a long step at a stop is the visible fault the owner asked to remove).
        if (FootPinRules.EarlyLandCorrects(new Vector2(target.X - rest.X, target.Y - rest.Y).Length())) { o.NoEarly = true; StopEarlySkipped++; return; }
        o.EarlySkel = target;
        o.HoldWorld = g * drawn; o.HoldRotWorld = StopUnit(g.Basis.GetRotationQuaternion() * StopSlerp(startRotation, o.RestRot, ease));
        float distance = new Vector2(drawn.X - target.X, drawn.Y - target.Y).Length();
        o.Early = true; o.ForceLand = true; o.Lift = 0f; o.U = 0f; o.Start = _settleClock;
        o.Plan = MathF.Max(FootPinRules.StopNudgeSeconds, FootPinRules.StopStep(distance, _stopBlend).Seconds); o.Land = _settleClock + o.Plan;
    }

    static System.Numerics.Quaternion ToNumerics(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    static Quaternion ToGodot(System.Numerics.Quaternion q) => new(q.X, q.Y, q.Z, q.W);

    /// <summary>QA re-gate (2026-12-02): the stored foot turns stay unit (<see cref="FootPinRules.TryUnitQuaternion"/>); a turn that is not finite or has no length marks the settle degenerate (ended this frame).</summary>
    Quaternion StopUnit(Quaternion q)
    {
        if (FootPinRules.TryUnitQuaternion(ToNumerics(q), out var u)) return ToGodot(u);
        _stopDegenerate = true;
        return Quaternion.Identity;
    }

    /// <summary>The stop settle's slerp (<see cref="FootPinRules.TrySlerpUnit"/>: unit ends, unit result, never throws); a degenerate end marks the settle degenerate.</summary>
    Quaternion StopSlerp(Quaternion a, Quaternion b, float t)
    {
        if (FootPinRules.TrySlerpUnit(ToNumerics(a), ToNumerics(b), t, out var r)) return ToGodot(r);
        _stopDegenerate = true;
        return ToGodot(r);
    }

    bool _stopDegenerate;
    /// <summary>Test aid counter: stop settles ended because a foot turn was not finite or had no length (QA re-gate 2026-12-02; expected 0).</summary>
    public static int StopDegenerateEnds;

    /// <summary>Where a moving or nudged boot is this frame (skeleton space) and how the foot turns: from its start to its spot (or onto the pose for a release or residual), smoothstep, with the step's arc.</summary>
    Vector3 StopWanted(ref StopFootState b, Transform3D toSkeleton, Quaternion skeletonRotationInverse, Vector3 poseAnkle, Quaternion poseRotation, out Quaternion rotation, int leg = -1)
    {
        var start = toSkeleton * b.HoldWorld;
        var startRotation = skeletonRotationInverse * b.HoldRotWorld;
        var end = b.ToPose ? poseAnkle : b.Early ? b.EarlySkel : b.RestSkel + toSkeleton.Basis * StopRootOffsetWorld();
        var endRotation = b.ToPose ? poseRotation : b.RestRot;
        float u = Math.Clamp(b.U, 0f, 1f);
        float ease = u * u * (3f - 2f * u);
        rotation = StopSlerp(startRotation, endRotation, ease);
        return start.Lerp(end, ease) + new Vector3(0f, 0f, b.Lift * MathF.Sin(MathF.PI * u)) + (leg >= 0 ? StrafeArc(leg, start, end, ease, toSkeleton) : Vector3.Zero);   // strafe-legs-1206 L2: around the other boot
    }

    bool _entryFootLock;

    /// <summary>The thigh, calf, foot and toe bones of both legs (not the pelvis): what a locked clip entry takes from the clip without a fade.</summary>
    bool IsLegBelowPelvis(int bone)
    {
        if (_legs is null) ResolveLegs();
        if (_legs is null) return false;
        foreach (var leg in _legs)
        {
            if (bone == leg.Thigh || bone == leg.Calf || bone == leg.Foot) return true;
            if (_skeleton is not null) for (int b = bone; b >= 0; b = _skeleton.GetBoneParent(b)) if (b == leg.Foot) return true;   // toe, knee pad
        }
        return false;
    }

    /// <summary>A clip foot with its toe lower than this (m, model space) is planted in the clip (the probe's entry height with a little margin).</summary>
    public const float ClipPlantedToe = 0.03f;

    /// <summary>
    /// While a clip that was entered with <c>lockFeet</c> fades in from the pose shown before (<see cref="Pose"/>), the feet that are planted in the clip itself go to the
    /// clip's own ankle positions and orientations at once instead of fading from the old pose: a cross-fade between poses on a body that is already moving drags a planted foot
    /// along with the body for the length of the fade (measured: 25 to 40 cm at the start of a run). Used for the run start, whose first pose is the idle stance (the clip's feet are
    /// where the idle's were), so the feet do not jump. <paramref name="local"/> is the clip's sampled pose.
    /// </summary>
    void EntryFootLock(HavokTransform[] local)
    {
        if (NoFootPins || NoLegIk || _animation is null || _skeleton is null || _assets is null) return;
        ResolveLegs();
        if (_legs is null || _legs.Length != 2) return;
        var sk = _assets.Model.Rig.Skeleton;
        if (!TrackOfBone.TryGetValue(_animation, out var trackOf))
        {
            trackOf = new int[sk.BoneNames.Count];
            Array.Fill(trackOf, -1);
            for (int t = 0; t < _animation.TrackToBone.Length; t++) if ((uint)_animation.TrackToBone[t] < (uint)trackOf.Length) trackOf[_animation.TrackToBone[t]] = t;
            TrackOfBone.Add(_animation, trackOf);
        }
        if (_toeBones[0] < 0 || _toeBones[1] < 0) _toeBones = [_skeleton.FindBone("RIG_L_Toe"), _skeleton.FindBone("RIG_R_Toe")];
        for (int l = 0; l < 2; l++)
        {
            System.Numerics.Matrix4x4 model = System.Numerics.Matrix4x4.Identity;
            foreach (int b in _legs[l].Chain)
            {
                var transform = trackOf[b] >= 0 ? local[trackOf[b]] : sk.ReferencePose[b];
                model = transform.ToMatrix() * model;
            }
            int toe = _toeBones[l];
            if (toe < 0) continue;
            var toeTransform = trackOf[toe] >= 0 ? local[trackOf[toe]] : sk.ReferencePose[toe];
            float toeHeight = (toeTransform.ToMatrix() * model).M43;
            if (toeHeight > ClipPlantedToe) continue;
            SolveLeg(_legs[l], new Vector3(model.M41, model.M42, model.M43));
            var q = System.Numerics.Quaternion.Normalize(System.Numerics.Quaternion.CreateFromRotationMatrix(model));
            var footRotation = new Quaternion(q.X, q.Y, q.Z, q.W);
            var calfRotation = _skeleton.GetBoneGlobalPose(_legs[l].Calf).Basis.GetRotationQuaternion();
            _skeleton.SetBonePoseRotation(_legs[l].Foot, (calfRotation.Inverse() * footRotation).Normalized());
        }
    }

    /// <summary>Holds or steps the pinned ankles after the pose is built (stance layers only); pins a foot in the air once it lands.</summary>
    void ApplyFootPins()
    {
        if (_skeleton is null) return;
        // Review S2: a body that jumps more than a metre in a frame (respawn, round restart, any alive-to-alive teleport) drops every pin: the held world positions are of the old place.
        var origin = _skeleton.GlobalTransform.Origin;
        bool jumped = _haveSkeletonOrigin && FootPinRules.Teleported(origin.X - _lastSkeletonOrigin.X, origin.Y - _lastSkeletonOrigin.Y, origin.Z - _lastSkeletonOrigin.Z);
        _lastSkeletonOrigin = origin; _haveSkeletonOrigin = true;
        if (jumped && Settling) { CancelSettle(); PinsDroppedTeleport++; }
        if (_stopActive) { if (_legs is not null) ApplyStopPins(); return; }   // player feel item 2
        if (!_settleActive || _legs is null) return;
        var toSkeleton = _skeleton.GlobalTransform.AffineInverse();
        var skeletonRotationInverse = _skeleton.GlobalTransform.Basis.GetRotationQuaternion().Inverse();
        for (int i = 0; i < 2; i++)
        {
            if (_pins[i].Phase == PinPhase.Off && !_pinned[i] && _toeBones[i] >= 0 && _skeleton.GetBoneGlobalPose(_toeBones[i]).Origin.Z < LandedToe)
            {
                // The foot that was in the air has landed: it stays where it landed and steps to the pose after the other one.
                bool otherPinned = _pins[1 - i].Phase != PinPhase.Off;
                Pin(i, MathF.Max(_settleClock + 0.01f, _holdSeconds + (otherPinned ? _stepSeconds * 0.8f : 0f)));
                FeetPinned++;
            }
            ref var pin = ref _pins[i];
            if (pin.Phase == PinPhase.Off) continue;
            var held = toSkeleton * pin.World;
            var heldRotation = skeletonRotationInverse * pin.WorldRotation;
            var ownPose = _skeleton.GetBoneGlobalPose(_legs[i].Foot);   // where the pose puts the ankle, and how it turns the foot
            Vector3 wanted;
            Quaternion wantedRotation;
            if (_settleClock < pin.StepAt) { wanted = held; wantedRotation = heldRotation; }
            else
            {
                float u = Math.Clamp((_settleClock - pin.StepAt) / MathF.Max(pin.StepLength, 1e-3f), 0f, 1f);
                float ease = u * u * (3f - 2f * u);
                wanted = held.Lerp(ownPose.Origin, ease) + new Vector3(0f, 0f, pin.NoLift ? 0f : StepLift * MathF.Sin(MathF.PI * u));
                wantedRotation = heldRotation.Slerp(ownPose.Basis.GetRotationQuaternion(), ease);
            }
            // Review S1: a pin the leg cannot reach (aim-walk, a push, anything the teleport test missed) is dropped, not stretched to (the foot is not pinned again in this settle).
            var hip = _skeleton.GetBoneGlobalPose(_legs[i].Thigh).Origin;
            var knee = _skeleton.GetBoneGlobalPose(_legs[i].Calf).Origin;
            float legLength = hip.DistanceTo(knee) + knee.DistanceTo(ownPose.Origin);
            if (FootPinRules.OutOfReach(hip.DistanceTo(wanted), legLength))
            {
                // Animation pass 3: dropping the pin snapped the foot to the pose in one frame (the transition probe: 35 to 45 cm at the end of the sprint stop). Now a pin the leg
                // cannot reach starts its step at once and the ankle is held on the edge of the leg's reach until the step brings it within (ours). --no-p3: dropped, as before.
                if (NoP3) { pin = default; PinsDroppedReach++; continue; }
                if (_settleClock < pin.StepAt) { pin.StepAt = _settleClock; PinsSteppedEarly++; }
                var reach = wanted - hip;
                if (reach.LengthSquared() > 1e-8f) wanted = hip + reach.Normalized() * legLength * 0.999f;
            }
            SolveLeg(_legs[i], wanted);
            // The foot keeps its pinned orientation too: a foot whose heel lifts while the ankle is held swings the toe along the ground.
            var calfRotation = _skeleton.GetBoneGlobalPose(_legs[i].Calf).Basis.GetRotationQuaternion();
            _skeleton.SetBonePoseRotation(_legs[i].Foot, (calfRotation.Inverse() * wantedRotation).Normalized());
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer.Model;
using SmContent;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// The original third-person camera in the networked view (protocol 12), converged shots and the aim button.
/// <para>
/// Camera (<see cref="RigCamera"/>): the weapon in hand names an exploration and an aim <see cref="CameraSet"/>
/// (<see cref="CameraTuning.For"/>); each names a curve of the original camera rig (<see cref="CameraRig"/>) that gives the
/// camera's and its collision pivot's place relative to the feet for the view's pitch. The camera is the yaw-rotated offset
/// from the feet, pulled in by sphere casts along head to shoulder, to pivot, to camera with a damped pull-in (M40-T6, camera/hop-and-walls: <see cref="CastClear"/>,
/// <see cref="DampFraction"/>; the rig's pivot is an interpretation: the inner bone; since playtest-fixes-1221 only under <c>--old-camera-pullin</c>: by default the camera pulls in only for
/// what is behind the player, <see cref="RearPullPlace"/>), and looks along the view direction; exploration and aim are blended over the aim set's <c>blend_in_time</c>
/// (position and field of view; the aim blend follows <see cref="PlayerState.Aiming"/> of the predicted state), the view's
/// pitch is clamped to the sets' lower limit and to 89.9 degrees up (sim/roll-fire-pitch; above a set's upper limit the camera keeps that limit's place), and the mouse look is scaled by the sets' <c>speed_mouse</c> / 100 (aim 0.6, sniper
/// zoom 0.2). Field of view is taken as vertical (interpretation). Relax delay and speed, aim blend speed and distance and
/// aim assist are not implemented. Every weapon but the sniper rifle and lascannon uses the rifle's two camera sets (see <see cref="CameraFor"/>). If the rig or tuning fails to load, the placeholder camera stays (said in the info overlay).
/// </para>
/// <para>
/// Converged shots (<see cref="CenterRayTarget"/>): the ray through the screen centre, starting past the own character, is
/// tested against the map's shot collision and the other players' hit shapes (<see cref="Combat.HitShapes"/>, the
/// simulation's) for the red crosshair. The shot itself is sent along that ray, starting where it crosses the eye's plane
/// (<see cref="PlayerInput.WithShot"/>; the server limits the origin offset and falls back to the eye behind a wall), so it
/// goes where the crosshair is, close targets included. Bots send no offsets.
/// </para>
/// Placeholder demonstration around original camera data; Left Ctrl as the aim key is from the user's knowledge of the original.
/// </summary>
public partial class NetworkView
{
    const float DefaultFov = 65f;
    /// <summary>The exploration camera's distance behind the character as a multiple of the data rig's (ours, owner decision 2026-10-30); <c>--camera-back f</c> (1 = the data's) tests other values.</summary>
    static readonly float CameraBackScale = OS.GetCmdlineUserArgs() is { } a && Array.IndexOf(a, "--camera-back") is int i and >= 0 && i + 1 < a.Length && float.TryParse(a[i + 1], System.Globalization.CultureInfo.InvariantCulture, out float f) && f > 0f ? f : 1.3f;
    /// <summary><c>--fov deg</c> (test aid, ui/fov-slider): the horizontal field of view to use instead of the saved choice (a direct <c>--connect</c> run has no front end to load it); 0 = the data's look.</summary>
    /// <summary>camera-flip-1213 test aid <c>--fov-shift f</c>: the FOV CAMERA SHIFT factor (0 to 3) instead of the saved one.</summary>
    static readonly float? FovShiftOverride = OS.GetCmdlineUserArgs() is { } sa && Array.IndexOf(sa, "--fov-shift") is int si and >= 0 && si + 1 < sa.Length && float.TryParse(sa[si + 1], System.Globalization.CultureInfo.InvariantCulture, out float sv) ? FovMath.ClampShiftFactor(sv) : null;
    /// <summary>camera-flip-1213 test aid <c>--shoulder left</c>: the match starts on the left shoulder (as after one press of the flip in Toggle mode; a press flips it back).</summary>
    static readonly bool ShoulderLeftAtStart = OS.GetCmdlineUserArgs() is { } la && Array.IndexOf(la, "--shoulder") is int li and >= 0 && li + 1 < la.Length && la[li + 1].Equals("left", StringComparison.OrdinalIgnoreCase);
    static readonly float? FovOverride = OS.GetCmdlineUserArgs() is { } fa && Array.IndexOf(fa, "--fov") is int fi and >= 0 && fi + 1 < fa.Length && float.TryParse(fa[fi + 1], System.Globalization.CultureInfo.InvariantCulture, out float fv) ? fv : null;
    const string FallbackWeapon = "sm_mp_ranged_bolter";

    /// <summary><c>--aim-test</c> (test aid): the bot uses the follow camera of a human player and holds aim mode every other 5 s (so screenshots show both cameras).</summary>
    public bool AimTest { get; init; }

    /// <summary><c>--bot-slot pistol|primary</c> (test aid): the bot presses that weapon slot key once, about 3 s after joining.</summary>
    public string? BotSlot { get; init; }

    /// <summary><c>--bot-stand</c> (test aid, with <c>--aim-test</c>): the bot holds aim mode and alternates standing, walking forward and strafing (8 s cycle).</summary>
    public bool BotStand { get; init; }

    /// <summary><c>--old-hop-camera</c> (test aid, camera/hop-and-walls): the evade sets' curves clamped at the sets' lower limit too, for before captures of the hop looking down.</summary>
    static readonly bool OldHopCamera = CmdFlag("old-hop-camera");

    /// <summary>
    /// <c>--old-zoom-steps</c> (restore switch, zoom-steps-1201): the scope zoom as before the second step: the steps are the wargear's <c>fov_1</c> .. <c>fov_n</c> as read (the stalker bolter's
    /// 10 / 10), only the pad's R3 cycles (the keyboard Zoom cycle does nothing), the step resets only when aim ends, a change uses the weapon-switch blend and the mouse keeps the aim set's scale.
    /// </summary>
    static readonly bool OldZoomSteps = CmdFlag("old-zoom-steps");

    /// <summary>The zoom step of the scoped weapons and its blend (zoom-steps-1201, <see cref="ZoomStepRules"/>).</summary>
    readonly ZoomStepState _zoomStep = new() { Old = OldZoomSteps };
    readonly Dictionary<WeaponCamera, IReadOnlyList<float>?> _zoomSteps = new(ReferenceEqualityComparer.Instance);
    bool? _zoomSpareFor;   // the match's ZoomStepRules.SpareStepOn the cache was built for

    /// <summary>
    /// The zoom steps of a weapon's camera (null: no zoom levels), cached per camera record and rebuilt when the match's profile changes (the Stalker's spare step: Extended and Warfront only,
    /// owner 2026-12-03).
    /// </summary>
    IReadOnlyList<float>? ZoomStepsOf(WeaponCamera wc)
    {
        bool spare = ZoomStepRules.SpareStepOn(MatchExtras);
        if (_zoomSpareFor != spare) { _zoomSteps.Clear(); _zoomSpareFor = spare; }
        if (!_zoomSteps.TryGetValue(wc, out var steps)) _zoomSteps[wc] = steps = ZoomStepRules.Steps(wc.ZoomFovs, wc.ZoomSpareFovs, OldZoomSteps, spare);
        return steps;
    }

    /// <summary>A press of the Zoom cycle action (the pad's R3 by default, middle mouse on the keyboard): the next zoom step while aiming a scoped weapon.</summary>
    void ZoomCyclePressed()
    {
        if (_client is null || _config is null || _cameraTuning is null) return;
        var me = _client.Predicted;
        var steps = CameraFor(me) is { } wc ? ZoomStepsOf(wc) : null;
        if (_zoomStep.Cycle(me.Alive, me.Aiming, steps?.Count ?? 0) && steps is { Count: > 0 })
            GD.Print($"zoom step {_zoomStep.Index % steps.Count + 1}/{steps.Count}: {_zoomStep.Target(steps).ToString(System.Globalization.CultureInfo.InvariantCulture)} degrees");
    }

    /// <summary>From <c>_UnhandledInput</c>: a press of a keyboard or mouse input bound to Zoom cycle, with the mouse captured and alive (not with <c>--old-zoom-steps</c>: the pad alone cycled).</summary>
    void ZoomCycleEvent(InputEvent e)
    {
        if (OldZoomSteps || OwnDead || PickerBusy || !MouseCaptured) return;
        if (e is InputEventKey { Echo: true } || e is not (InputEventKey or InputEventMouseButton) || !e.IsPressed()) return;
        if (ControlsInput.Is(e, GameAction.ZoomCycle)) ZoomCyclePressed();
    }

    CameraTuning? _cameraTuning;
    CameraRig? _cameraRig;
    string _cameraNote = "camera: placeholder (not loaded)";
    string _cameraInfo = "";
    readonly Dictionary<string, WeaponCamera?> _weaponCameras = new(StringComparer.OrdinalIgnoreCase);
    float _aimBlend;                       // 0 exploration .. 1 aim
    // Weapon switch (fix/camera-zoom-misc, owner item 24): the camera of the new weapon (pistol <-> primary: other rig curve and field of view) is eased in from the last placed one.
    string _switchKey = "";
    System.Numerics.Vector3 _switchCam, _switchPivot, _lastCam, _lastPivot;
    float _switchFov, _lastFov, _switchT = 1f, _switchTime = 0.25f;
    float _switchFovRef, _lastFovRef, _reticleFovScale = 1f;   // ui/crosshair-fov-scale (ReticleFovScale)
    float _evadeBlend;                     // 0 .. 1 toward the evade roll's camera set
    string _evadeCameraNote = "";
    bool _evadeCurveNoted;
    CameraSet? _lastEvadeSet;
    bool _evadeCamLogged;
    /// <summary>The mouse look scale: the camera tuning's speed_mouse / 100 times the player's sensitivity option (ui/mouse-sensitivity; 1 = the original feel).</summary>
    float MouseLook => SmClient.Customizer.Model.MouseSensitivity.Look(_mouseScale) * SmClient.Customizer.Model.LiveOptions.MouseAim(_client?.Predicted.Aiming == true);
    float _mouseScale = 1f;                // speed_mouse / 100 of the current camera
    float _pitchMin = -MaxPitchDown, _pitchMax = MaxPitchUp;
    readonly CameraBoom _rigFraction = new();   // how much of the way from the pivot to the wanted eye the camera is (wall pull-in, smoothed outward)
    readonly CameraBoom _rigGuard = new();      // feel/flight-camera: the single wall guard, head to the damped camera (the only instant pull-in left in the rig camera)
    /// <summary>feel/flight-camera: metres the single wall guard's instant clamp moved the camera this frame (0 when it did not clamp). Nothing on this branch reads it: it is kept for the
    /// flight-trace test aid (QA branch only), which logs it as <c>gcut</c>.</summary>
    float _rigGuardCut;
    float _rigGuardLength;   // feel/flight-camera: the guard's line length last frame (its held place is kept in metres, CameraBoom.HoldLength)
    /// <summary>
    /// feel/flight-camera test aid <c>--guard-legs</c>: the single guard casts along the legs' own path (head, the height leg's end, the shoulder, the pivot, the camera) instead of the
    /// straight line from the head, so it cuts only when the camera is really in geometry (the straight line clips corners the legs go round). Still one hard-radius guard: instant in,
    /// held, eased out; the camera is placed back along that path.
    /// </summary>
    static readonly bool GuardLegs = CmdFlag("guard-legs");
    /// <summary>feel/flight-camera test aid <c>--guard-hold-always</c>: the straight-line guard keeps its held place in metres on every frame, also when the line is blocked short of it
    /// (review fix 1 as first made; measured: a run of per-frame re-clamps where an edge closes on the head). Default: only while the line is clear up to the held place.</summary>
    static readonly bool GuardHoldAlways = CmdFlag("guard-hold-always");
    /// <summary>feel/flight-camera fix 6 restore switch <c>--old-guard-cut</c>: the straight-line guard cuts at once whenever its line from the head is blocked short of the camera (fix 5).
    /// Default: while the rig's pivot still sees the camera's capped place, the cut moves at most <see cref="CameraBoom.GuardCutMaxSpeed"/> a second (<see cref="CameraBoom.CappedCutPlace"/>).</summary>
    static readonly bool OldGuardCut = CmdFlag("old-guard-cut");
    readonly Vector3[] _guardPath = new Vector3[5];

    /// <summary>The point <paramref name="distance"/> metres along the polyline <see cref="_guardPath"/> (clamped to its ends).</summary>
    Vector3 GuardPathPoint(float distance)
    {
        for (int k = 0; k < _guardPath.Length - 1; k++)
        {
            float seg = _guardPath[k].DistanceTo(_guardPath[k + 1]);
            if (distance <= seg || k == _guardPath.Length - 2) return seg > 1e-6f ? _guardPath[k] + (_guardPath[k + 1] - _guardPath[k]) * Math.Clamp(distance / seg, 0f, 1f) : _guardPath[k + 1];
            distance -= seg;
        }
        return _guardPath[^1];
    }
    /// <summary>
    /// feel/flight-camera test aid <c>--boom-pull-accel &lt;m/s²&gt;</c>: the rig legs' pull-in acceleration limit (default <see cref="CameraBoom.PullAccel"/>; 0: no limit, the instant
    /// pull with the other parts of the fix kept). For the before/after measurement of the limit alone.
    /// </summary>
    static readonly float RigPullAccel = CmdArg("boom-pull-accel") is { } a && float.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) && v >= 0f
        ? (v == 0f ? float.PositiveInfinity : v) : CameraBoom.PullAccel;
    bool _rigLogged;
    // Last hit report (TakeHits), for the aimed enemy's health bar.
    int _lastVictim = -1;
    float _lastVictimHealth, _lastVictimShield;
    double _lastHitAt = double.NegativeInfinity;

    /// <summary>feel/flight-camera: a boom leg still falling toward its soft target (the chain coupling).</summary>
    static bool Falling(CameraBoom boom) => boom.LastSoft < boom.Fraction - 0.01f;

    /// <summary>Loads the camera tuning and rig from the install; a failure keeps the placeholder camera and says so.</summary>
    void LoadCameraRig()
    {
        try
        {
            _cameraTuning = CameraTuning.Load(_gameDir);
            _cameraRig = CameraRig.Load(_gameDir);
            _cameraNote = $"camera: original rig ({_cameraRig.CurveNames.Count} curves) and camera sets ({_cameraTuning.Sets.Count}, {_cameraTuning.Weapons.Count} weapons) from the install; blending, pitch range and mouse speed applied, relax and aim assist not implemented; every weapon but the sniper rifle and lascannon uses the rifle's two camera sets (user's knowledge of the original, not the wargear data)";
            foreach (var n in _cameraTuning.Notes.Take(5)) GD.Print("  camera note: " + n);
        }
        catch (Exception ex) when (ex is not (StackOverflowException or AccessViolationException))
        {
            _cameraTuning = null; _cameraRig = null;
            _cameraNote = "camera: placeholder (the original rig failed to load: " + ex.Message + ")";
            GD.PrintErr("camera rig: " + ex.Message);
        }
        GD.Print("  " + _cameraNote);
    }

    /// <summary>
    /// The camera data of the weapon in hand (a missing weapon or unknown name: the bolter's). Every weapon except the sniper
    /// rifle and the lascannon uses the rifle's camera sets (exploration <c>exploration_default_mp</c>, aim <c>aim_sm_rifle_mp</c>:
    /// field of view 40 / 20, the rifle rig curves), so unzoomed and aimed views are the same for the bolter, the pistols, the
    /// heavy weapons and the rest. The wargear data gives the pistols (<c>exploration_pistol</c>, <c>aim_sm_pistol_mp</c>, fov 25),
    /// the heavy bolter, plasma cannon, grenade launcher and melta their own sets; this is **the user's knowledge of the original**
    /// (a playtest finding), not the data read. The sniper rifle (<c>*_sniper_rifle</c>, "stalker bolter") and lascannon
    /// (<c>*_las_cannon</c>) keep their own sets (zoom fov 15). The look-speed tuning stays per weapon: it is the same for the
    /// bolter and the pistols (aim 60), and differs only for the heavy weapons and the storm bolter.
    /// </summary>
    WeaponCamera? CameraFor(PlayerState me)
    {
        string name = Loadouts.InHand(_config!, me)?.Name ?? FallbackWeapon;
        if (name == "default") name = FallbackWeapon;
        if (!_weaponCameras.TryGetValue(name, out var wc))
        {
            wc = _cameraTuning!.For(name);
            bool own = name.EndsWith("_sniper_rifle", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_las_cannon", StringComparison.OrdinalIgnoreCase)
                       || name.Contains("lascannon", StringComparison.OrdinalIgnoreCase);
            if (wc is not null && !own && _cameraTuning.For(FallbackWeapon) is { } rifle)
                wc = wc with { Exploration = rifle.Exploration, Aim = rifle.Aim, ZoomFovs = rifle.ZoomFovs, ZoomSpareFovs = rifle.ZoomSpareFovs,
                               Evidence = $"{rifle.Exploration.Name} / {rifle.Aim.Name} (the rifle's sets for every weapon but the sniper rifle and lascannon: user's knowledge of the original; wargear {name} names {wc.Exploration.Name} / {wc.Aim.Name}); input {wc.ExplorationInput.Name} / {wc.AimInput.Name} from the wargear" };
            _weaponCameras[name] = wc;
        }
        return wc;
    }

    /// <summary>Whether the follow camera is the rig's: human views (and the bot's with <c>--aim-test</c>), not the spectator cameras.</summary>
    bool RigCameraWanted => Spectate is null && BraceTestCameraView() is null && (!_bot || AimTest || GrenadeDemo || CmdFlag("bot-human-camera") || SlashTest && float.IsFinite(SlashViewPitch) || StompMoveTest || SwingTest || CarryTest || CameraTest || TransitionSweep && FeelShotsDir is not null) && _cameraRig is not null && _cameraTuning is not null;   // anim/air-slash-character: --slash-view-pitch gives the slash test the human camera; anim/stomp-to-move: --stomp-move-test too; anim/relic-bolter-idle: --carry-test too

    /// <summary>Hook for added content: the rig's camera offset, pivot and field of view for this frame (<paramref name="aimBlend"/>: 0 hip, 1 aimed) may be changed (Musou: the Dreadnought's data fields of view and a camera scaled to his size).</summary>
    partial void ExtrasRigCamera(PlayerState me, float aimBlend, float delta, ref System.Numerics.Vector3 cam, ref System.Numerics.Vector3 pivot, ref float fov, ref float fovRef);

    /// <summary>Hook for added content (camera-flip-1213): set <paramref name="orbitalOwnsShared"/> when the orbital strike takes the pad inputs it shares with the shoulder flip (Warfront's war).</summary>
    partial void ExtrasFlipPadShared(ref bool orbitalOwnsShared);

    // ---- camera-flip-1213: the shoulder flip (owner 2026-12-13) ----

    readonly ShoulderFlip _shoulder = new();
    bool _shoulderStarted;
    readonly List<string> _shoulderPadTaps = new();

    /// <summary>From the pad's button events (<c>PadInputChanged</c>): a press of an input bound to the flip, read by the next <see cref="ShoulderFrame"/>.</summary>
    void ShoulderPadPress(string code) { if (_shoulderPadTaps.Count < 8) _shoulderPadTaps.Add(code); }

    /// <summary>
    /// Once a frame, dead or alive (from <c>FollowCamera</c>; review S2): the Flip camera shoulder action (default C and D-pad left; Toggle or Hold, KEYBINDS) moves the camera to the other shoulder over <see cref="ShoulderFlip.BlendSeconds"/>.
    /// Read while alive, with the mouse captured (keyboard) or the pad in play (controller). The side carries through death and respawn and goes back to the right at a new match (a match that
    /// ended and starts again). In Warfront's war the pad inputs the orbital strike shares (D-pad left by default) are the strike's (<see cref="ExtrasFlipPadShared"/>).
    /// </summary>
    void ShoulderFrame(PlayerState me, float delta)
    {
        if (_client is null) return;
        if (!_shoulderStarted)
        {
            _shoulderStarted = true;
            if (ShoulderLeftAtStart) { _shoulder.Update(true, false, ShoulderFlip.BlendSeconds); _shoulder.Update(false, false, 0f); }
        }
        _shoulder.NoteMatch(_client.Match.State == MatchState.Ended, _client.Match.State == MatchState.None);
        bool down = false;
        if (!_bot && me.Alive && !PickerBusy)
        {
            if (MouseCaptured) down = ControlsInput.Held(GameAction.FlipShoulder) || ControlsInput.JustPressed(GameAction.FlipShoulder);
            if (!down && _pad is { } pad && PadLive)
            {
                bool orbitalOwns = false;
                ExtrasFlipPadShared(ref orbitalOwns);   // EXTRAS-HOOK: Warfront's war gives the shared pad inputs (D-pad left by default) to the orbital strike
                var orbital = orbitalOwns ? ControlsInput.Bindings.Inputs(BindDevice.Controller, GameAction.OrbitalStrike).ToHashSet() : null;
                down = ControlsInput.PadHeld(pad, GameAction.FlipShoulder, orbital is null ? null : orbital.Contains)
                    || _shoulderPadTaps.Exists(code => orbital is null || !orbital.Contains(code));   // a tap pressed and released within one frame
            }
        }
        _shoulderPadTaps.Clear();
        _shoulder.Update(down, ControlsInput.Bindings.Mode(GameAction.FlipShoulder) == ActionMode.Hold, delta);
    }

    static float Finite(float v, float fallback) => float.IsFinite(v) ? v : fallback;

    /// <summary>
    /// Places the camera by the original rig (see the class comment); false when this frame's curves are missing (the caller
    /// then uses the placeholder camera). Also updates the pitch range and mouse scale.
    /// </summary>
    FovMath.OriginLimitHold _originLimitHold;   // barrel-shots-1213 review S10: the camera's held shot origin limit (FovMath.HoldOriginLimit)

    bool RigCamera(PlayerState me, float delta)
    {
        _lascannonScope = 0f;   // sim/lascannon-steady-zoom: recomputed below; never left stale when the rig returns early
        _cameraPlacedValid = false;   // feel/controls: set again by NoteCameraPlaced when the rig places the camera this frame
        if (_camera is null || _gameSpace is null || _config is null || _cameraRig is null || CameraFor(me) is not { } wc) return false;
        var ex = wc.Exploration; var aim = wc.Aim;
        // Blend between the sets; the weight follows the predicted aim mode (so it matches the simulation).
        float target = me.Alive && me.Aiming ? 1f : 0f;
        float time = Finite(target > _aimBlend ? aim.BlendInTime : ex.BlendInTime, 0.2f);
        _aimBlend = Mathf.MoveToward(_aimBlend, target, time > 0.01f ? delta / time : 1f);
        float w = _aimBlend * _aimBlend * (3f - 2f * _aimBlend);

        // Pitch range of the blended sets (file degrees -> simulation radians), and the mouse speed. sim/roll-fire-pitch (the owner 2026-11-01: "all classes
        // should be able to zoom directly upwards into the sky"): the sets' upper limits (exploration 70, rifle aim 85, heavy 55 degrees) no longer bound the
        // view, which goes up to MaxPitchUp (89.9 degrees) in hip fire and aim mode alike; above a set's limit the camera keeps the rig's place for that
        // limit (lookupPitch) and only turns. The lower limit is the sets' as before.
        _pitchMin = MathF.Max(-MaxPitchDown, Mathf.Lerp(CameraRig.SimRadians(ex.PitchMinimum), CameraRig.SimRadians(aim.PitchMinimum), w));
        float setsMax = MathF.Min(MaxPitchDown, Mathf.Lerp(CameraRig.SimRadians(ex.PitchMaximum), CameraRig.SimRadians(aim.PitchMaximum), w));
        _pitchMax = MaxPitchUp;
        _mouseScale = Mathf.Lerp(Finite(wc.ExplorationInput.SpeedMouse, 100f), Finite(wc.AimInput.SpeedMouse, 100f), w) / 100f;
        // zoom-steps-1201: the scoped weapons' step (1 on pressing aim; back to 1 when aim ends, on death and on a weapon change).
        var zoomSteps = ZoomStepsOf(wc);
        _zoomStep.Update(me.Alive, me.Alive && me.Aiming, Loadouts.InHand(_config, me)?.Name);
        _pitch = Math.Clamp(_pitch, _pitchMin, _pitchMax);
        float pitch = Math.Clamp(_pitch, _pitchMin, _pitchMax);
        float lookupPitch = MathF.Min(pitch, MathF.Max(setsMax, _pitchMin));   // the rig curves' place: as before up to the sets' old limit

        if (_cameraRig.OffsetAtPitch(ex.AnimationCurve, lookupPitch) is not { } o0 || _cameraRig.OffsetAtPitch(aim.AnimationCurve, lookupPitch) is not { } o1) return false;
        if (!_rigLogged)
        {
            _rigLogged = true;
            // Diagnostic: does the rig's outer-bone elevation (LookPitch) equal the view pitch?
            string looks = string.Join(", ", new[] { -0.6f, 0f, 0.6f }.Select(p => _cameraRig.OffsetAtPitch(ex.AnimationCurve, p) is { } o ? $"pitch {p:F2} -> look {o.LookPitch:F2}" : "none"));
            GD.Print($"camera back: data {o0.Back:F2} m exploration / {o1.Back:F2} m aim at pitch {pitch:F2}; exploration used x{CameraBackScale:F2} = {o0.Back * CameraBackScale:F2} m");
            GD.Print($"camera rig: {ex.Name} / {aim.Name} for {wc.Weapon}; {wc.Evidence}; exploration LookPitch vs view pitch: {looks}");
        }
        // ui/hud-camera-2 (owner, 2026-10-30: "too close to the character"): the exploration camera sits CameraBackScale times as far behind the feet as the data's rig puts it (ours; the aim set is unchanged).
        var explore = o0.Camera; explore.Y *= CameraBackScale;
        var cam = System.Numerics.Vector3.Lerp(explore, o1.Camera, w);
        var pivot = System.Numerics.Vector3.Lerp(o0.Pivot, o1.Pivot, w);
        // The scoped weapons (stalker bolter, lascannon): the wargear's zoom_levels fov_1 is the zoomed view (spec "Zoom levels"), not the aim set's field_of_view; the rest of the weapons use the set's.
        // zoom-steps-1201: Zoom cycle (middle mouse, the pad's R3) flips between the steps while aiming; a change blends over the aim set's blend_in_time with the smoothstep (ZoomStepState.Shown).
        float aimFov = zoomSteps is { Count: > 0 } ? (OldZoomSteps ? _zoomStep.Target(zoomSteps) : _zoomStep.Shown(zoomSteps, delta, Finite(aim.BlendInTime, 0.05f))) : aim.FieldOfView;
        // The mouse turns by the shown step's tan(fov / 2) against step 1's, so a pixel moves the zoomed picture as far at step 2 as at step 1 (ours; ZoomStepRules.MouseFactor).
        if (!OldZoomSteps && zoomSteps is { Count: > 1 }) _mouseScale *= Mathf.Lerp(1f, ZoomStepRules.MouseFactor(aimFov, zoomSteps[0]), w);
        // ui/fov-slider (ours): the player's wider field of view scales the exploration and aim cameras; a scope's zoom level stays exactly the data's.
        var viewSize = GetViewport().GetVisibleRect().Size;
        float fovScale = FovMath.Scale(FovOverride ?? FovMath.Selected, FovMath.Aspect(viewSize.X, viewSize.Y));   // the configured scale: the camera shift below keeps it (no sideways jump when melee widens the view)
        float viewScale = MeleeFovScale(FovOverride ?? FovMath.Selected, FovMath.Aspect(viewSize.X, viewSize.Y));   // camera/melee-fov-widen (owner 2026-11-15): the configured scale widened in melee
        bool scoped = zoomSteps is { Count: > 0 };
        float fov = Mathf.Lerp(FovMath.Apply(Finite(ex.FieldOfView, DefaultFov), viewScale), scoped ? Finite(aimFov, DefaultFov) : FovMath.Apply(Finite(aimFov, DefaultFov), viewScale), w);
        // ui/crosshair-fov-scale: the same camera state at the default setting, tracked beside fov (the crosshair's reference angle).
        float fovRef = Mathf.Lerp(Finite(ex.FieldOfView, DefaultFov), Finite(aimFov, DefaultFov), w);

        // Evade roll (M21): blend to the roll's camera set (the ability's camera_curve, e.g. evade_default_mp) over its blend-in
        // time (back out over the exploration set's). Position from the set's rig curve (pitch clamped to the set's range for the
        // lookup; the view's pitch itself is not limited); a set whose curve the rig lacks changes only the field of view.
        var evadeSet = me.Alive && Evade.Evading(me) && Loadouts.Evade(_config, me) is { Camera.Length: > 0 } evadeSpec
            && _cameraTuning!.Sets.TryGetValue(evadeSpec.Camera, out var found) ? found : null;
        float evadeTarget = evadeSet is null ? 0f : 1f;
        float evadeTime = Finite(evadeSet is not null ? evadeSet.BlendInTime : ex.BlendInTime, 0.2f);
        _evadeBlend = Mathf.MoveToward(_evadeBlend, evadeTarget, evadeTime > 0.01f ? delta / evadeTime : 1f);
        if (_evadeBlend > 0f)
        {
            var set = evadeSet ?? _lastEvadeSet;
            if (set is not null)
            {
                _lastEvadeSet = set;
                float we = _evadeBlend * _evadeBlend * (3f - 2f * _evadeBlend);
                float evadeLookup = OldHopCamera ? Math.Clamp(pitch, CameraRig.SimRadians(set.PitchMinimum), CameraRig.SimRadians(set.PitchMaximum)) : CameraRig.SetPlacePitch(pitch, set);   // camera/hop-and-walls: the curve follows the view down
                if (_cameraRig.OffsetAtPitch(set.AnimationCurve, evadeLookup) is { } oe)
                {
                    cam = System.Numerics.Vector3.Lerp(cam, oe.Camera, we);
                    pivot = System.Numerics.Vector3.Lerp(pivot, oe.Pivot, we);
                    _evadeCameraNote = $"{set.Name} blend {we:F2} (rig curve {set.AnimationCurve})";
                }
                else
                {
                    _evadeCameraNote = $"{set.Name} blend {we:F2}: curve '{set.AnimationCurve}' not in the camera rig, exploration offset kept, field of view only";
                    if (!_evadeCurveNoted) { _evadeCurveNoted = true; _notes.Add(_evadeCameraNote); GD.Print("  camera note: " + _evadeCameraNote); }
                }
                fov = Mathf.Lerp(fov, float.IsFinite(set.FieldOfView) ? FovMath.Apply(set.FieldOfView, viewScale) : fov, we);
                fovRef = Mathf.Lerp(fovRef, float.IsFinite(set.FieldOfView) ? set.FieldOfView : fovRef, we);
                if (_bot && !_evadeCamLogged && we > 0.5f)
                {
                    _evadeCamLogged = true;
                    GD.Print($"t {_connectedFor:F1} s: id {_client!.PlayerId} evade camera: {_evadeCameraNote}; fov {fov:F0}; camera {cam.X:F2},{-cam.Y:F2} back,{cam.Z:F2} up (blend-in {set.BlendInTime:F2} s)");
                }
            }
        }
        else { _lastEvadeSet = null; _evadeCamLogged = false; }

        ExtrasRigCamera(me, w, delta, ref cam, ref pivot, ref fov, ref fovRef);   // EXTRAS-HOOK: added content's own camera for a body of another size (Musou: the Dreadnought)

        // Weapon switch: when the weapon's camera sets change (bolt pistol <-> primary), the rig offsets and the field of view blend from the last placed camera to the new one over the new
        // exploration set's blend_in_time (data: 0.25 s for exploration_default_mp and exploration_pistol), smoothstep, instead of jumping.
        string switchKey = OldZoomSteps ? $"{ex.Name}/{aim.Name}/{aimFov}" : $"{ex.Name}/{aim.Name}/{(zoomSteps is { Count: > 0 } ? zoomSteps[0] : aimFov)}";   // zoom-steps-1201: a step change has its own blend
        if (_switchKey.Length > 0 && switchKey != _switchKey && me.Alive && _cameraPlaced)
        {
            _switchCam = _lastCam; _switchPivot = _lastPivot; _switchFov = _lastFov; _switchFovRef = _lastFovRef; _switchT = 0f;
            _switchTime = Finite(ex.BlendInTime, 0.25f);
        }
        _switchKey = switchKey;
        if (_switchT < 1f)
        {
            _switchT = _switchTime > 0.01f ? MathF.Min(1f, _switchT + delta / _switchTime) : 1f;
            float ws = _switchT * _switchT * (3f - 2f * _switchT);
            cam = System.Numerics.Vector3.Lerp(_switchCam, cam, ws);
            pivot = System.Numerics.Vector3.Lerp(_switchPivot, pivot, ws);
            fov = Mathf.Lerp(_switchFov, fov, ws);
            fovRef = Mathf.Lerp(_switchFovRef, fovRef, ws);
        }
        _reticleFovScale = ReticleFovScale.Between(fovRef, fov);   // ui/crosshair-fov-scale: read by FillHud
        _lastCam = cam; _lastPivot = pivot; _lastFov = fov; _lastFovRef = fovRef;   // what was placed (a switch during a blend continues from here)

        // camera/right-shoulder-fov (ours, owner 2026-11-02): a wider field of view draws the character nearer the crosshair, so the camera and its pivot sit further right (FovMath.CameraShift).
        // The view stays parallel, so the crosshair's ray moves with the camera and the converged shot (Converged) with it. A scope's zoom is not widened: no shift there.
        // The rig's place changes with the pitch and the evade curves, so the shift gives way where the ray would pass the server's shot origin limit.
        // camera-flip-1213 (owner 2026-12-13): FOV CAMERA SHIFT scales the shift and its cap (1.00x: exactly the shift of before), and the Flip camera shoulder action mirrors the rig's sideways
        // offsets to the left shoulder (ShoulderFrame); the shift then moves the camera further left, limited the same way on that side (FovMath.LimitShift's direction), so the crosshair's ray
        // stays within the shot origin limit on both shoulders. During the 0.15 s blend the camera passes behind the head.
        // barrel-shots-1213: the limit is the aim ray's (BarrelShots.AimOriginLimit: 2.0 m where the weapon in hand has a muzzle row, owner "Raise the limit"; else the body's 1.5 m), held over a
        // moment without a row (a weapon switch, an empty hand) so the camera does not pop (review S10, FovMath.HoldOriginLimit).
        float shoulder = _shoulder.Side, shoulderDir = shoulder < 0f ? -1f : 1f;
        bool rowUnderRule = BarrelShots.Active(_config) && MuzzleTable.Row(_config, me) is not null;
        float originLimit = FovMath.HoldOriginLimit(FovMath.CameraOriginLimit(rowUnderRule, BarrelShots.AimOriginLimit(me, _config), _config.MaxShotOriginOffset),
            rowUnderRule || !BarrelShots.Active(_config), HashCode.Combine(me.Alive, me.Class, me.Team), ref _originLimitHold);
        float fovShift = FovMath.LimitShift(FovMath.CameraShift(fovScale, FovShiftOverride ?? FovMath.ShiftFactor) * (scoped ? 1f - w : 1f), shoulderDir * cam.X, cam.Y * MathF.Sin(pitch) - (cam.Z - _config.EyeHeight) * MathF.Cos(pitch), originLimit - FovMath.OriginMargin, shoulderDir);
        if (shoulder == 1f) { cam.X += fovShift; pivot.X += fovShift; }   // the right shoulder: the camera of before, to the bit
        else { cam.X = shoulder * (cam.X + fovShift); pivot.X = shoulder * (pivot.X + fovShift); }

        // Character frame (X right, Y forward, Z up) rotated by the view's yaw about the feet, into Godot space.
        float sin = MathF.Sin(_yaw), cos = MathF.Cos(_yaw);
        Vector3 ToWorld(System.Numerics.Vector3 v)
        {
            var g = me.Position + new System.Numerics.Vector3(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos, v.Z);
            return _gameSpace.Transform * new Vector3(g.X, g.Y, g.Z);
        }
        var wanted = ToWorld(cam);
        CamProbeNote("rig", wanted);
        var pivotWorld = ToWorld(pivot);
        // Walls (M40-T6): a sphere cast along the rig's two legs, head to pivot (a wall beside the player would put the pivot
        // inside it) and from that pivot to the camera. Each leg's place is a fraction that is pulled in fast but continuously
        // and grows back out slowly, clamped by a hard cast of the near plane's size (NetworkView.Spectate.cs).
        // The wall casts start from the simulation's position (M36: me is the drawn one, up to a tick behind).
        // feel/controls: from the drawn head (the camera is placed from the drawn position, which after an early tick can be two ticks behind
        // the simulation's: 0.67 m sprinting), unless the way from the simulation's head to it is blocked (a drawn position across a corner).
        long castsFrom = CameraTest ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var simHead = _gameSpace.Transform * new Vector3(_simPosition.X, _simPosition.Y, _simPosition.Z + _config.EyeHeight);
        var drawnHead = _gameSpace.Transform * new Vector3(me.Position.X, me.Position.Y, me.Position.Z + _config.EyeHeight);
        // feel/flight-camera: the test uses the hard radius (a head within the soft radius of a ceiling read every cast short and fell back to the simulation's head, which moves in
        // tick steps: the camera shook about 40 cm per frame² under a ceiling in flight); --old-head-radius (or --old-flight-draw, --old-boom-pull): the soft radius as before.
        // Fix 6: a blocked way stops the head where it is blocked (CameraBoom.BlockedHead) instead of switching to the simulation's head, which moves in tick steps: under lag the drawn
        // position pressed into the ceiling at the hang and the camera jumped 66 to 83 cm in a frame between the two heads. --old-head-fallback (or --old-flight-draw, --old-boom-pull): the switch.
        float headRadius = NewBoomPull && !OldHeadRadius ? CameraHardRadius : CameraSoftRadius;
        Vector3 head;
        if (NoDrawnCameraCast) head = simHead;
        else if (!NewBoomPull || OldHeadFallback) head = CastClear(simHead, drawnHead, headRadius) < simHead.DistanceTo(drawnHead) - 1e-3f ? simHead : drawnHead;
        else
        {
            float way = simHead.DistanceTo(drawnHead);
            var blocked = CameraBoom.BlockedHead(new System.Numerics.Vector3(simHead.X, simHead.Y, simHead.Z), new System.Numerics.Vector3(drawnHead.X, drawnHead.Y, drawnHead.Z),
                way > 1e-3f ? CastClear(simHead, drawnHead, headRadius) : float.NaN);
            head = new Vector3(blocked.X, blocked.Y, blocked.Z);
        }
        if (!_cameraPlaced) CamProbeCut();
        // The view's turn rate (both pulls' lookahead).
        float yawStep = _rigYawInit ? Mathf.Wrap(_yaw - _rigYaw, -MathF.PI, MathF.PI) : 0f;
        _rigYaw = _yaw; _rigYawInit = true;
        _rigYawRate = Mathf.Lerp(_rigYawRate, delta > 1e-4f ? Math.Clamp(yawStep / delta, -4f, 4f) : 0f, 1f - MathF.Exp(-15f * delta));
        Vector3 damped;
        if (RearPull) damped = RearPullPlace(me, cam, head, wanted, sin, cos, delta, out pivotWorld);   // playtest-fixes-1221: the rear-only pull-in (NetworkView.Camera.cs, CameraBoom.cs RearPullRig)
        else
        {
            // --old-camera-pullin (and --old-boom-pull, --old-camera-collision): the legs as before playtest-fixes-1221.
            // Lookahead: the same two legs cast for where the player will be in 0.12 s and 0.25 s (its velocity, stopped by walls) and
            // looking where the view is turning, so a wall corner that is about to cross the camera's line starts the pull-in early
            // instead of meeting the hard cast all at once.
            // camera/hop-and-walls: a shoulder leg first. The rig's pivot is beside, above and behind the head; a single leg from the head to it shrank all three together, so a wall behind
            // the character took the camera into the head and across the view (0.07 m from it, the world sliding sideways and down). Now the side and height come first (head to shoulder) and
            // only the way back meets the wall behind. The shoulder is the pivot's place without its distance along the facing.
            // Review pass: the height comes before the side (a pillar at the right shoulder took the height too). camera/right-shoulder-fov (owner 2026-11-02): the camera stays on the right shoulder, a blocked side only pulls it in.
            var shoulderRig = new System.Numerics.Vector3(pivot.X, 0f, pivot.Z);
            var legStart = head;
            Vector3 raisedAt = head, sideRight = Vector3.Zero;   // feel/flight-camera: the chain coupling's inputs
            if (!OldCameraCollision)
            {
                if (!_cameraPlaced) _rigFocus = 0f;   // a respawn or first frame: nothing carries over
                var heightRig = new System.Numerics.Vector3(0f, 0f, pivot.Z);
                // feel/flight-camera: the legs pull in with an acceleration limit and without their own instant hard clamp (the single guard below keeps the camera out of walls).
                bool hc = !NewBoomPull; float pa = NewBoomPull ? RigPullAccel : float.PositiveInfinity;
                var raised = DampFraction(_rigFractionU, _cameraPlaced, head, head + (ToWorld(heightRig) - drawnHead), delta, hardClamp: hc, pullAccel: pa);
                sideRight = ToWorld(shoulderRig) - ToWorld(heightRig);
                raisedAt = raised;
                // No lookahead on these short legs: a head foreseen against a wall starts inside the soft radius, and its leg read 0 for the frames of every wall contact.
                legStart = DampFraction(_rigFractionS, _cameraPlaced, raised, raised + sideRight, delta, hardClamp: hc, pullAccel: pa);
            }
            int ahead = 0;
            if (_client?.Collision is not null && me.Alive)
            {
                var velocity = new Vector3(me.Velocity.X, me.Velocity.Y, me.Velocity.Z);
                foreach (float t in RigLookAheadSeconds)
                {
                    var step = _gameSpace.Basis * (velocity * t);
                    float stepLength = step.Length();
                    if (stepLength > 0.05f) step *= CastClear(head, head + step, CameraSoftRadius) / stepLength;
                    float turned = _yaw + _rigYawRate * t;
                    float s2 = MathF.Sin(turned), c2 = MathF.Cos(turned);
                    Vector3 AtAhead(System.Numerics.Vector3 v)
                    {
                        var g = me.Position + new System.Numerics.Vector3(v.X * c2 - v.Y * s2, v.X * s2 + v.Y * c2, v.Z);
                        return _gameSpace.Transform * new Vector3(g.X, g.Y, g.Z) + step;
                    }
                    _aheadHead[ahead] = head + step; _aheadShoulder[ahead] = AtAhead(shoulderRig); _aheadPivot[ahead] = AtAhead(pivot); _aheadEye[ahead] = AtAhead(cam);
                    ahead++;
                }
            }
            if (!OldCameraCollision)
                for (int i = 0; i < ahead; i++) _aheadHead[i] += (_aheadShoulder[i] - _aheadHead[i]) * _rigFractionS.Fraction;
            _aheadFrom.Clear(); _aheadTo.Clear();
            for (int i = 0; i < ahead; i++) { _aheadFrom.Add(_aheadHead[i]); _aheadTo.Add(_aheadPivot[i]); }
            var pivotWanted = pivotWorld;   // feel/flight-camera: before the pivot leg's damping (the chain coupling)
            bool newPull = NewBoomPull;
            float legAccel = newPull ? RigPullAccel : float.PositiveInfinity;
            pivotWorld = DampFraction(_rigFractionA, _cameraPlaced, legStart, pivotWorld, delta, _aheadFrom, _aheadTo, hardClamp: !newPull, pullAccel: legAccel);
            _aheadFrom.Clear(); _aheadTo.Clear();
            for (int i = 0; i < ahead; i++)
            {
                _aheadFrom.Add(_aheadHead[i] + (_aheadPivot[i] - _aheadHead[i]) * _rigFractionA.Fraction);
                _aheadTo.Add(_aheadEye[i]);
            }
            // feel/flight-camera, the chain coupling: while the side or the pivot leg is still falling, the outer leg's soft target also takes the cast from where the pivot is heading,
            // so it starts in on the frame they begin to fall instead of after the pivot has arrived (one extra cast, only on those frames).
            float softCap = 1f;
            if (newPull && _cameraPlaced && (Falling(_rigFractionS) || Falling(_rigFractionA)))
            {
                var settledStart = raisedAt + sideRight * _rigFractionS.LastSoft;
                var settledPivot = settledStart + (pivotWanted - settledStart) * _rigFractionA.LastSoft;
                float d = settledPivot.DistanceTo(wanted);
                if (d > 1e-3f) softCap = CastClear(settledPivot, wanted, CameraSoftRadius) / d;
            }
            damped = DampFraction(_rigFraction, _cameraPlaced, pivotWorld, wanted, delta, _aheadFrom, _aheadTo, hardClamp: !newPull, pullAccel: legAccel, softCap: softCap);
            // feel/flight-camera, the single guard: one swept sphere of the hard radius from the head to the damped camera; instant in, held and eased back out as every boom releases.
            // The only instant move left in the rig camera; the legs can leave the camera inside a wall's soft radius for a few frames, never inside the hard one (with Depenetrate).
            _rigGuardCut = 0f;
            if (newPull && GuardLegs)
            {
                // The legs' path: the first point a hard sphere cannot pass is the guard's soft (and hard) place, as a fraction of the path's length.
                _guardPath[0] = head; _guardPath[1] = raisedAt; _guardPath[2] = legStart; _guardPath[3] = pivotWorld; _guardPath[4] = damped;
                float total = 0f, free = -1f;
                for (int k = 0; k < _guardPath.Length - 1; k++)
                {
                    float seg = _guardPath[k].DistanceTo(_guardPath[k + 1]);
                    if (seg < 1e-4f) continue;
                    if (free < 0f && _client?.Collision is not null)
                    {
                        float c = CastClear(_guardPath[k], _guardPath[k + 1], CameraHardRadius);
                        if (c < seg - 1e-3f) free = total + MathF.Max(c, 0f);
                    }
                    total += seg;
                }
                if (total > 1e-3f)
                {
                    if (_cameraPlaced) _rigGuard.HoldLength(_rigGuardLength, total);   // held in metres on every frame (review fix 1 as first made; this test aid keeps it)
                    _rigGuardLength = total;
                    float before = _rigGuard.Fraction;
                    float frac = free < 0f ? 1f : Math.Clamp(free / total, 0f, 1f);
                    _rigGuard.Step(frac, frac, total, delta, _cameraPlaced);
                    _rigGuard.ClearResidual(total);   // as the straight-line guard: no stalled residual held into a growing path
                    if (_cameraPlaced && frac < before - 1e-4f && _rigGuard.Fraction < before) _rigGuardCut = (before - _rigGuard.Fraction) * total;
                    damped = GuardPathPoint(_rigGuard.Fraction * total);
                }
                else _rigGuard.Reset();
            }
            else if (newPull)
            {
                float before = _rigGuard.Fraction;
                float previousPlace = _rigGuard.Fraction * _rigGuardLength;   // fix 6: last frame's place in metres (the capped cut moves on from it)
                float guardLength = head.DistanceTo(damped);
                // The held place stays in metres: while the guard holds, the legs keep pulling the camera in, and a fraction of the shrinking line would sink it toward the head.
                // Only while the way from the head is clear up to that place (fix 4): when the clear distance is short of it, the fraction rides the legs, so the camera is not held against an
                // edge that closes on the head (route 2: a run of per-frame re-clamps). Riding ends at the clear place only when the ridden place is beyond it (the step then cuts); when the
                // ridden place is already nearer, the camera dips below the clear place by at most this frame's legs' share, once (CameraBoom.HoldLengthIfClear). --guard-hold-always: every frame.
                // The one hard cast of this line serves both the hold test and the guard's step (DampFraction's knownClear).
                float guardClear = _client?.Collision is not null && guardLength >= 1e-3f ? CastClear(head, damped, CameraHardRadius) : float.NaN;
                if (_cameraPlaced && _rigGuard.Fraction < 1f)
                {
                    if (GuardHoldAlways) _rigGuard.HoldLength(_rigGuardLength, guardLength);
                    else _rigGuard.HoldLengthIfClear(_rigGuardLength, guardLength, float.IsNaN(guardClear) ? float.PositiveInfinity : guardClear, delta);
                    before = _rigGuard.Fraction;
                }
                _rigGuardLength = guardLength;
                var guarded = DampFraction(_rigGuard, _cameraPlaced, head, damped, delta, softRadius: CameraHardRadius, knownClear: guardClear);
                // Fix 6, the capped cut: a cut deeper than this frame's share of the legs' pull (20 /s, at most GuardCutMaxSpeed) stops at that share while the rig's pivot sees the capped place (one
                // hard cast, only on such frames): the line from the head is blocked by an edge the camera itself is clear of (route 2's spawn-wall dash cut 3 m in one frame, then held 0.5 m inside
                // where the legs settled). Behind geometry as the pivot sees it (the old camera's own hard clamp), the cut is instant but stops at the farthest place on the line the pivot still sees
                // (CameraBoom.FarthestSeen: 4 more casts, only on such frames), never nearer than the line's free distance. --old-guard-cut: always instant to the free distance (fix 5).
                // Review fix M1: only with a validated pivot (hard casts along the legs, head -> height leg -> shoulder -> pivot, clear; 3 casts, only on such frames): a swept sphere that starts
                // overlapping shrinks to almost a ray, so a pivot flicked past a wall plane would see through the wall and hold the camera behind it. Otherwise the instant cut stands.
                if (_cameraPlaced && !OldGuardCut)
                {
                    var lineFrom = head; var lineTo = damped; float lineLength = guardLength; var pivotAt = pivotWorld; var heightAt = raisedAt; var shoulderAt = legStart;
                    bool Clear(Vector3 a, Vector3 b) { float d = a.DistanceTo(b); return d < 1e-3f || CastClear(a, b, CameraHardRadius) >= d - 1e-3f; }
                    bool PivotValid() => Clear(lineFrom, heightAt) && Clear(heightAt, shoulderAt) && Clear(shoulderAt, pivotAt);
                    bool PivotSees(float at) => Clear(pivotAt, lineFrom + (lineTo - lineFrom) * (at / lineLength));
                    if (_rigGuard.CapGuardCut(before, previousPlace, guardClear, guardLength, delta, PivotValid, PivotSees, out float place)) guarded = head + (damped - head) * (place / guardLength);
                }
                if (_cameraPlaced && _rigGuard.LastSoft < before - 1e-4f && _rigGuard.Fraction < before) _rigGuardCut = (before - _rigGuard.Fraction) * guardLength;
                // A released guard's stalled residual (under 1 mm) is cleared, so a later growing line (an aim release) is not held back by HoldLength.
                if (_rigGuard.Fraction < 1f) { _rigGuard.ClearResidual(guardLength); if (_rigGuard.Fraction >= 1f) guarded = damped; }
                damped = guarded;
            }
        }
        var position = Depenetrate(ClearOfBodies(damped, me, includeOwn: false, pivotWorld, delta));   // an enemy in melee range is not in the lens
        _cameraPlaced = true;

        var aimGame = Combat.AimDirection(_yaw, pitch);
        var look = (_gameSpace.Basis * new Vector3(aimGame.X, aimGame.Y, aimGame.Z)).Normalized();
        // camera/hop-and-walls: the crosshair stays on the world point the uncollided rig camera looks at while the boom is short (CameraBoom.StableLook, NetworkView.CameraAim.cs).
        var plainLook = look;
        var focusPoint = OldCameraCollision && !CameraTest ? position : RigFocusPoint(wanted, look, head, delta);   // the extra cast only where it is used
        // sim/lascannon-steady-zoom (owner 2026-11-15: "no bob when zoomed in - just a steady stable crosshair"): the scoped weapons' (lascannon, stalker bolter: the one ZoomFovs switch) zoomed view looks
        // exactly along the view (yaw, pitch): the focus-point turn (StableLook) re-aims the camera as the walking body moves it and the boom's wall casts re-place it, which at the scope's narrow field of view
        // shows as the crosshair swaying. The turn fades out with the scope's blend (w).
        // The lascannon only (owner asked for it alone): the scoped look is the plain view, whatever --old-camera-collision says (the stable look below is skipped under it, and then the old camera's own look stays).
        _lascannonScope = scoped && Loadouts.InHand(_config, me) is { } inHand && LascannonTapTuning.IsLascannon(inHand) ? w : 0f;
        if (!OldCameraCollision)
        {
            var stable = StableLookOf(wanted, position, look);
            look = new Vector3(stable.X, stable.Y, stable.Z);
        }
        if (_lascannonScope > 0f)
        {
            var scopedLook = CameraBoom.ScopedLook(new System.Numerics.Vector3(look.X, look.Y, look.Z), new System.Numerics.Vector3(plainLook.X, plainLook.Y, plainLook.Z), _lascannonScope);
            look = new Vector3(scopedLook.X, scopedLook.Y, scopedLook.Z);
        }
        look = look.Normalized();
        _camera.GlobalTransform = new Transform3D(Basis.LookingAt(look, Vector3.Up), position);
        if (CameraTest) CameraTestCost(System.Diagnostics.Stopwatch.GetTimestamp() - castsFrom);
        CameraTestNote(me, position, wanted, look, (focusPoint - position).Cross(look).Length());   // --camera-test (NetworkView.CameraTest.cs)
        NoteCameraPlaced(_yaw, pitch, me.Position);   // feel/controls: the view the converged shot's ray is turned from (FreshCenterRay)
        _camera.Fov = fov;
        var feet = _gameSpace.Transform * new Vector3(me.Position.X, me.Position.Y, me.Position.Z);
        _cameraOffset = position - feet;
        // Too close to the head (the sniper zoom, a wall behind): hide the whole own character, pack effects included (NetworkView.CameraHide.cs).
        if (_local is not null) UpdateOwnHidden(position.DistanceTo(feet + Vector3.Up * _config.EyeHeight));
        _cameraInfo = (_evadeBlend > 0f ? $"evade {_evadeCameraNote}; " : "") + $"{ex.Name} / {aim.Name} blend {w:F2} fov {fov:F0}{(zoomSteps is { Count: > 1 } ? $" zoom step {_zoomStep.Index % zoomSteps.Count + 1}/{zoomSteps.Count}" : "")} mouse x{_mouseScale:F2} pitch {_pitchMin:F2}..{_pitchMax:F2} camera {cam.X:F2},{-cam.Y:F2} back,{cam.Z:F2} up";
        return true;
    }

    /// <summary>
    /// playtest-fixes-1221 restore switch <c>--old-camera-pullin</c> (owner 2026-12-21, every mode): the rig camera's four legs, their lookahead and the single wall guard as before
    /// (feel/flight-camera), so a crate or pillar in front of or beside the player pulls the camera in again. <c>--old-boom-pull</c> and <c>--old-camera-collision</c> imply it.
    /// </summary>
    static readonly bool OldCameraPullin = CmdFlag("old-camera-pullin");
    /// <summary>playtest-fixes-1221: the rig camera pulls in only for what is behind the player (<see cref="RearPullPlace"/>).</summary>
    static bool RearPull => NewBoomPull && !OldCameraPullin;
    /// <summary>playtest-fixes-1221 (ours): metres the foreseen head of the rear lookahead stops short of where a soft sphere meets geometry.</summary>
    const float RearLookAheadMargin = 0.1f;
    RearPullRig? _rearRig;
    RearPullRig.Cast? _rearCast;
    readonly System.Numerics.Vector3[] _rearAheadFrom = new System.Numerics.Vector3[2], _rearAheadTo = new System.Numerics.Vector3[2];

    /// <summary>
    /// playtest-fixes-1221 (owner 2026-12-21: "remove the zoom for objects from the front or side. also when the camera does pull in for rear obstruction, make the pull in smoother"):
    /// the rig camera's place from <see cref="RearPullRig"/>: a rear line from the head straight back to the point behind the drawn head at the camera's distance (head height), then the
    /// camera's side and height offset from there, or (pf-int g2) out to that offset first and back from there when that keeps more of the offset (a wall not square to the view, an
    /// overhang, a corner); the hard guard's move is capped while the camera is behind no surface (<see cref="RearPullRig"/>). Its booms are the pivot leg's (<c>_rigFractionA</c>, the rear line) and the outer leg's (<c>_rigFraction</c>, the lateral line), so every
    /// reset of the rig (respawn, death, execution) resets them too; the height and side legs and the wall guard rest at their wanted place. The rear line's soft target also takes the
    /// same line for the player 0.12 s and 0.25 s ahead (its velocity, stopped 0.1 m short of where a soft sphere meets geometry; the view turned by its turn rate): a wall the player backs toward starts the pull early;
    /// a crate the player walks into crosses no rear line. Returns the camera (Godot space); <paramref name="rearAt"/> is where it sits on the rear line (the body push's "away from").
    /// </summary>
    Vector3 RearPullPlace(PlayerState me, System.Numerics.Vector3 cam, Vector3 head, Vector3 wanted, float sin, float cos, float delta, out Vector3 rearAt)
    {
        _rearRig ??= new RearPullRig(_rigFractionA, _rigFraction) { Up = System.Numerics.Vector3.UnitY };   // Godot space: +Y up (pf-int g5: the guard's early move takes the vertical move only)
        _rearCast ??= (a, b, r) => CastClear(new Vector3(a.X, a.Y, a.Z), new Vector3(b.X, b.Y, b.Z), r);
        if (!_cameraPlaced) _rigFocus = 0f;   // a respawn or first frame: nothing carries over (as on the legs path)
        _rigFractionU.Reset(); _rigFractionS.Reset(); _rigGuard.Reset(); _rigGuardCut = 0f; _rigGuardLength = 0f;
        static System.Numerics.Vector3 N(Vector3 v) => new(v.X, v.Y, v.Z);
        var rearLocal = new System.Numerics.Vector3(0f, cam.Y, _config!.EyeHeight);
        var feet = me.Position;
        Vector3 At(System.Numerics.Vector3 v, float s, float c)
        {
            var g = feet + new System.Numerics.Vector3(v.X * c - v.Y * s, v.X * s + v.Y * c, v.Z);
            return _gameSpace!.Transform * new Vector3(g.X, g.Y, g.Z);
        }
        var rear = At(rearLocal, sin, cos);
        int ahead = 0;
        if (_client?.Collision is not null && me.Alive)
        {
            // The foreseen head stops RearLookAheadMargin short of where a soft sphere meets geometry, so its rear line does not start against a face it runs along (a pillar at the
            // shoulder); an obstacle that reaches back behind the shoulder still crosses the foreseen line, and the pull starts early (live probe, strafing into one: without the sideways
            // move the soft target fell faster than the braked pull and the hard clamp cut up to 2.7 m a frame at 60 fps).
            var velocity = _gameSpace!.Basis * new Vector3(me.Velocity.X, me.Velocity.Y, me.Velocity.Z);
            foreach (float t in RigLookAheadSeconds)
            {
                var step = velocity * t;
                float stepLength = step.Length();
                if (stepLength > 0.05f) step *= MathF.Max(0f, CastClear(head, head + step, CameraSoftRadius) - RearLookAheadMargin) / stepLength;
                float turned = _yaw + _rigYawRate * t;
                _rearAheadFrom[ahead] = N(head + step);
                _rearAheadTo[ahead] = N(At(rearLocal, MathF.Sin(turned), MathF.Cos(turned)) + step);
                ahead++;
            }
        }
        var placed = _rearRig.Place(N(head), N(rear), N(wanted), _rearAheadFrom.AsSpan(0, ahead), _rearAheadTo.AsSpan(0, ahead), _rearCast, CameraSoftRadius, CameraHardRadius,
            delta, _cameraPlaced, out var rearAtNum);
        rearAt = new Vector3(rearAtNum.X, rearAtNum.Y, rearAtNum.Z);
        return new Vector3(placed.X, placed.Y, placed.Z);
    }

    /// <summary>
    /// Where the ray through the screen centre ends (game space) and the player it hits first, if any: the ray starts
    /// past the own character (at the head's plane across the ray), stops at the first shot-collision surface and at the
    /// first hit shape (<see cref="Combat.HitShapes"/>) of another living player within the weapon's range, and without a hit
    /// ends at that range.
    /// </summary>
    (System.Numerics.Vector3 Point, PlayerState? Hit, System.Numerics.Vector3 Start, System.Numerics.Vector3 Direction) CenterRayTarget(PlayerState me, SimConfig c,
        (System.Numerics.Vector3 Origin, System.Numerics.Vector3 Direction)? ray = null)
    {
        var inverse = _gameSpace!.Transform.AffineInverse();
        var o3 = inverse * _camera!.GlobalPosition;
        var d3 = (inverse.Basis * (-_camera.GlobalBasis.Z)).Normalized();
        var o = new System.Numerics.Vector3(o3.X, o3.Y, o3.Z);
        var d = new System.Numerics.Vector3(d3.X, d3.Y, d3.Z);
        if (ray is { } fresh) { o = fresh.Origin; d = fresh.Direction; }   // feel/controls: the ray at the view of this moment (FreshCenterRay)
        float t0 = MathF.Max(0f, System.Numerics.Vector3.Dot(Combat.EyePosition(me, c) - o, d));
        var start = o + d * t0;
        var inHand = Loadouts.InHand(c, me);
        float range = inHand?.MaxRange is { } r and > 0f ? r : 100f;
        // M39: with a piercing weapon the crosshair names the first player the shot would damage, through props too (NetworkView.Pierce.cs).
        if (inHand is { Delivery: DeliveryKind.Raycast } held && Pierces.Of(held, 0, upgrade => Pierces.HasUpgrade(c, me, upgrade)) is { } pierce)
        {
            var picture = PictureShot(start, d, range, pierce, c);
            float shown = picture.FirstVictim is null ? picture.EndDistance
                : Combat.HitShapes(start, d, picture.FirstVictim.Value.Position, HitBodyAsDrawn(picture.FirstVictim.Value), range, picture.FirstVictim.Value.Yaw).Distance is var fd && fd <= range ? fd : picture.EndDistance;
            return (start + d * shown, picture.FirstVictim, start, d);
        }
        float best = range;
        PlayerState? hit = null;
        if (_client?.Collision is { } world && world.Weapons.Raycast(start, d, range) is { } wall) best = MathF.Min(best, wall.Distance);
        foreach (var other in _lastOthers)
        {
            if (!other.Alive) continue;
            var (zone, distance) = Combat.HitShapes(start, d, other.Position, HitBodyAsDrawn(other), best, other.Yaw);   // fix/hitboxes: as drawn
            if (zone != HitZone.None && distance < best) { best = distance; hit = other; }
        }
        return (start + d * best, hit, start, d);
    }

    /// <summary>The input with its shot aimed at the point under the screen-centre crosshair (human players only; see the class comment).</summary>
    PlayerInput Converged(PlayerInput input)
    {
        if ((_bot && !BulletProbe) || _camera is null || _gameSpace is null || _config is null || _client is null || _client.Status != ClientStatus.Connected) return input;
        var me = _client.Predicted;
        if (!me.Alive) return input;
        // The shot leaves along the camera ray, from where that ray crosses the eye's plane (the server keeps the origin within
        // 1.5 m of the eye and falls back to the eye if the way to it is blocked), so close targets are hit too.
        // feel/controls: the ray turned to the view this input carries (the camera was placed last frame, before this frame's mouse movement).
        var (_, _, start, direction) = CenterRayTarget(me, _config, FreshCenterRay());
        LatencyProbeShot(direction);   // feel/controls test aid (--latency-probe)
        return input.WithShot(start, direction, Combat.EyePosition(me, _config));
    }

    double _convergenceLogAt = double.NegativeInfinity;

    /// <summary>
    /// <c>--aim-test</c> diagnostic: every 2 s prints what a human's shot would be from the bot's input: the point under the
    /// crosshair, its distance from the camera and the resulting shot offsets (the bot itself sends none).
    /// </summary>
    void LogConvergence(PlayerInput input)
    {
        if (_camera is null || _gameSpace is null || _config is null || _client is null || _connectedFor - _convergenceLogAt < 2.0) return;
        var me = _client.Predicted;
        if (!me.Alive) return;
        _convergenceLogAt = _connectedFor;
        var (point, hit, start, direction) = CenterRayTarget(me, _config);
        var shot = input.WithShot(start, direction, Combat.EyePosition(me, _config));
        var cam = _gameSpace.Transform.AffineInverse() * _camera.GlobalPosition;
        float distance = System.Numerics.Vector3.Distance(point, new System.Numerics.Vector3(cam.X, cam.Y, cam.Z));
        GD.Print($"t {_connectedFor:F1} s: id {_client.PlayerId} converged shot (not sent): point {point.X:F1},{point.Y:F1},{point.Z:F1} {distance:F1} m from the camera" +
                 $"{(hit is { } h ? $" on P{h.PlayerId}" : "")}, offsets yaw {shot.ShotYawOffset * 57.2958f:F1} deg pitch {shot.ShotPitchOffset * 57.2958f:F1} deg, origin offset {shot.ShotOrigin.Length():F2} m; aiming {me.Aiming}; camera {_cameraInfo}");
    }

    /// <summary>Per hit report of the local player (<see cref="GameClient.TakeHits"/>): the hit marker and the target's health for the bar.</summary>
    void UpdateHits()
    {
        PredictedHitsLife();   // net/responsive: the predictions are forgotten on a respawn or a new connection
        if (_client?.TakeHits() is not { } hits || _config is null) return;
        // net/responsive: hits a prediction already showed (NetworkView.Responsive.cs) show no second marker and play no second confirmation; a kill or an
        // unpredicted headshot still shows its marker but plays no second confirmation (review M1).
        var feedback = ReportFeedbackOf(hits);
        if (feedback.Marker) { _hudView?.ShowHitMarker(hits.Kills > 0 || hits.LastKilled, hits.LastHead); _client.NoteHitMarker(predicted: false); }
        BotNoteHits(hits);   // M44a: the bot's hit statistics
        FlinchNoteOwnHit(hits);   // animation pass 2: the victim flinches
        OwnHitReportGlow(hits);   // onhit-range-intensity: the glow and sparks of the own melee or blast damage the server confirmed
        SoundHits(hits, rangedConfirm: feedback.Sound);   // M26b
        if (hits.ShieldDamage > 0f && hits.VictimShield <= 0f && !hits.LastKilled)
        {
            if (hits.LastMelee) NoteMeleeBreak(hits.LastVictim);   // classic-no-player-hit-fx: a melee break keeps the break effect (NetworkView.ClassicHitFx.cs)
            CharacterFlashBroke(hits.LastVictim);   // the armour just went: its red ring at once
        }
        _lastVictim = hits.LastVictim; _lastVictimHealth = hits.VictimHealth; _lastVictimShield = hits.VictimShield;
        _lastHitAt = _connectedFor;
        if (_bot) GD.Print($"t {_connectedFor:F1} s: id {_client.PlayerId} hit report: {hits.Hits} hit(s), shield {hits.ShieldDamage:F1} health {hits.HealthDamage:F1}, kills {hits.Kills}, last P{hits.LastVictim}{(hits.LastHead ? " head" : "")}{(hits.LastKilled ? " killed" : "")}{(hits.LastMelee ? " melee" : "")}{(hits.LastSplash ? " splash" : "")}, victim {hits.VictimHealth:F0}/{hits.VictimShield:F0}");
    }
}

public partial class NetworkView
{
    /// <summary>The evade part of the F1 text: the own class's roll and counts.</summary>
    string EvadeInfo()
    {
        if (_client?.Status != ClientStatus.Connected || _config is null) return "";
        var me = _client.Predicted;
        return Loadouts.Evade(_config, me) is { } spec
            ? $"Own roll: {spec.Name} (camera {spec.Camera}{(Evade.Evading(me) ? $", now {me.EvadeDirection} {Evade.Time(me, _config):F2} s" : "")}); rolls {_evadesOwn}, seen {_evadesSeen}; Space rolls (sideways with A / D)."
            : "This class has no roll (Space is its jump pack).";
    }
}

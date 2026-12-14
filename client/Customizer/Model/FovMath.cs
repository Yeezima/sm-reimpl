using System;

namespace SmClient.Customizer.Model;

/// <summary>
/// The field-of-view option (ui/fov-slider, an added option: ours): the slider shows a HORIZONTAL angle at the window's aspect ratio (the usual
/// convention), from the data's look (the exploration camera sets' <c>field_of_view</c>, 40 degrees, read as vertical) up to 120. Godot's Camera3D takes a
/// vertical angle, so the camera multiplies <c>tan(v / 2)</c> of the normal third-person and the aim cameras by <see cref="Scale"/>; scope zoom levels are
/// not scaled. Engine-free.
/// </summary>
public static class FovMath
{
    /// <summary>The exploration camera sets' <c>field_of_view</c> (vertical: interpretation), the slider's minimum.</summary>
    public const float DataVertical = 40f;
    public const float Maximum = 120f;

    /// <summary>The saved choice (horizontal degrees; 0 = the data's look), set by <c>CustomizerServices</c> and read by the camera every frame.</summary>
    public static float Selected { get; set; }

    public static float Aspect(float width, float height) => height > 1f && width > 1f ? Math.Clamp(width / height, 0.5f, 6f) : 16f / 9f;

    public static float ToHorizontal(float verticalDegrees, float aspect) => Deg(2f * MathF.Atan(MathF.Tan(Rad(verticalDegrees) / 2f) * aspect));
    public static float ToVertical(float horizontalDegrees, float aspect) => Deg(2f * MathF.Atan(MathF.Tan(Rad(horizontalDegrees) / 2f) / aspect));

    /// <summary>The slider's minimum at this aspect: the data's vertical angle as a horizontal one, rounded up to a whole degree.</summary>
    public static float MinimumHorizontal(float aspect) => MathF.Min(MathF.Ceiling(ToHorizontal(DataVertical, aspect)), Maximum - 1f);

    /// <summary>The saved value limited to the slider's range at this aspect; 0 (unset) is the minimum.</summary>
    public static float Clamp(float horizontalDegrees, float aspect) => float.IsFinite(horizontalDegrees) && horizontalDegrees > 0f
        ? Math.Clamp(horizontalDegrees, MinimumHorizontal(aspect), Maximum) : MinimumHorizontal(aspect);

    /// <summary>The factor on <c>tan(vertical / 2)</c> of the data's camera angles; 1 at the minimum (and for an unset choice).</summary>
    public static float Scale(float selectedHorizontal, float aspect)
    {
        if (!float.IsFinite(selectedHorizontal) || selectedHorizontal <= 0f) return 1f;
        float h = Clamp(selectedHorizontal, aspect);
        float scale = MathF.Tan(Rad(ToVertical(h, aspect)) / 2f) / MathF.Tan(Rad(DataVertical) / 2f);
        return h <= MinimumHorizontal(aspect) ? 1f : MathF.Max(1f, scale);
    }

    /// <summary>
    /// Ours (estimate, camera/right-shoulder-fov, owner 2026-11-02): metres the camera moves right per unit of <see cref="Scale"/> over 1. Holding the character where the default view draws
    /// it would take the rig's whole 0.64 m per unit; this modest part keeps the crosshair's surroundings clearer without leaving the shoulder (0.34 m at 120 degrees at 16:9).
    /// </summary>
    public const float ShiftPerScale = 0.2f;
    /// <summary>Ours (estimate): the most the camera moves right; a narrower window has a larger <see cref="Scale"/> at the same slider value.</summary>
    public const float MaxShift = 0.35f;
    /// <summary>Ours: metres kept inside the server's shot origin limit by <see cref="LimitShift"/> (the drawn player and the predicted one differ a little).</summary>
    public const float OriginMargin = 0.1f;

    /// <summary>Metres to the right of the rig's place for this <see cref="Scale"/>: 0 at the default view, growing with the slider up to <see cref="MaxShift"/>. The view stays parallel, so the crosshair and the shot move with it.</summary>
    public static float CameraShift(float scale) => float.IsFinite(scale) ? MathF.Min(MaxShift, ShiftPerScale * MathF.Max(0f, scale - 1f)) : 0f;

    /// <summary>
    /// camera-flip-1213 (owner 2026-12-13: "just put a slider that allows the player to adjust it to be what they want it to be, the right camera step shift"): <see cref="CameraShift(float)"/> times the
    /// player's FOV CAMERA SHIFT factor; the cap scales with it ("Scale the cap"), so 3.00x asks for about 1.0 m at 120 degrees (16:9); <see cref="LimitShift"/> with the server's <c>SimConfig.MaxShotOriginOffset</c> (read by the camera, never a fixed number) caps what fits. 1.00x is exactly <see cref="CameraShift(float)"/>; 0 or a bad factor is no shift.
    /// </summary>
    public static float CameraShift(float scale, float factor) =>
        float.IsFinite(scale) && float.IsFinite(factor) && factor > 0f ? MathF.Min(MaxShift * factor, ShiftPerScale * factor * MathF.Max(0f, scale - 1f)) : 0f;

    /// <summary>The FOV CAMERA SHIFT slider (camera-flip-1213, ours): 0.00x to 3.00x in steps of 0.05; 1.00x is the shift of before (the default).</summary>
    public const float ShiftFactorMinimum = 0f, ShiftFactorMaximum = 3f, ShiftFactorStep = 0.05f, ShiftFactorDefault = 1f;

    /// <summary>The saved FOV CAMERA SHIFT factor, set by <c>CustomizerServices</c> and read by the camera every frame.</summary>
    public static float ShiftFactor { get; set; } = ShiftFactorDefault;

    /// <summary>A factor limited to the slider's range and snapped to its step; a missing or non-finite value is the default (1.00x).</summary>
    public static float ClampShiftFactor(float factor) =>
        float.IsFinite(factor) ? MathF.Round(Math.Clamp(factor, ShiftFactorMinimum, ShiftFactorMaximum) / ShiftFactorStep) * ShiftFactorStep : ShiftFactorDefault;

    /// <summary>
    /// <paramref name="shift"/> cut so the crosshair's ray stays within <paramref name="limit"/> metres of the eye: the server shortens a farther shot origin, which would put the shot beside the
    /// crosshair. <paramref name="side"/> and <paramref name="across"/> are the unshifted ray's offsets from the eye to the right (negative: to the left) and across the view in the vertical plane.
    /// <paramref name="direction"/> is the way the shift moves the camera: +1 to the right (the right shoulder, as before), -1 to the left (camera-flip-1213: the flipped shoulder, where the shift
    /// moves the camera further left and <paramref name="side"/> is the mirrored, negative offset). Never below 0.
    /// </summary>
    public static float LimitShift(float shift, float side, float across, float limit, float direction = 1f) =>
        MathF.Max(0f, MathF.Min(shift, MathF.Sqrt(MathF.Max(0f, limit * limit - across * across)) - (direction < 0f ? -side : side)));

    /// <summary>
    /// barrel-shots-1213 (recheck N2, lead 58): the origin limit the camera's shift keeps to: the aim ray's (<paramref name="aimLimit"/>, <c>BarrelShots.AimOriginLimit</c>) only where the rule is on
    /// and the weapon in hand has a muzzle row (<paramref name="rowUnderRule"/>); everywhere else the config's shot origin limit (<paramref name="configLimit"/>, 1.5 m) as before the rule, never a
    /// body's own cut (the Musou Dreadnought's 8 m would let his camera shift at any field of view, a Musou Mode change).
    /// </summary>
    public static float CameraOriginLimit(bool rowUnderRule, float aimLimit, float configLimit) => rowUnderRule ? aimLimit : configLimit;

    /// <summary>The camera's held shot origin limit (<see cref="HoldOriginLimit"/>): the last limit while a muzzle row applied, for the body it was taken for.</summary>
    public struct OriginLimitHold
    {
        public float Held;
        public int Body;
        public bool Set;
    }

    /// <summary>
    /// barrel-shots-1213 (review S10, lead 58): the limit <see cref="LimitShift"/> keeps the crosshair's ray within. Under barrel shots it is the aim ray's (<c>BarrelShots.AimOriginLimit</c>, 2.0 m)
    /// while the weapon in hand has a muzzle row and the body's (1.5 m) without one, so a weapon switch or an empty hand would make the camera pop sideways for a moment. While no row applies
    /// (<paramref name="rowApplies"/> false) the larger of <paramref name="limit"/> and the last limit with a row is used; a new body (<paramref name="body"/>: life, class and side) starts afresh, so an
    /// Ork or a new life never inherits a Marine's wider limit. Rule off: every frame applies (the body's limit as before).
    /// </summary>
    public static float HoldOriginLimit(float limit, bool rowApplies, int body, ref OriginLimitHold hold)
    {
        if (!float.IsFinite(limit)) limit = 0f;
        if (!hold.Set || hold.Body != body) { hold = new OriginLimitHold { Held = limit, Body = body, Set = true }; return limit; }
        if (rowApplies) { hold.Held = limit; return limit; }
        return MathF.Max(limit, hold.Held);
    }

    /// <summary>A data vertical angle widened by <paramref name="scale"/>.</summary>
    public static float Apply(float verticalDegrees, float scale) => scale == 1f ? verticalDegrees : Deg(2f * MathF.Atan(MathF.Tan(Rad(verticalDegrees) / 2f) * scale));

    static float Rad(float d) => d * MathF.PI / 180f;
    static float Deg(float r) => r * 180f / MathF.PI;
}

/// <summary>
/// camera-flip-1213 (owner 2026-12-13: "add a rebindable button action that flips the camera from right to left and vice versa when pressed. it can also be configured to only flip the camera while held"):
/// the camera's shoulder. Toggle: each press flips right and left; Hold: the left shoulder only while the input is down. The side blends over <see cref="BlendSeconds"/> with a smoothstep. The chosen
/// side carries through death and respawn; <see cref="Reset"/> (a new match) puts it back on the right at once (lead 57 ruling). Engine-free.
/// </summary>
public sealed class ShoulderFlip
{
    /// <summary>Ours (lead 57 ruling, spec "Camera shoulder flip"): seconds from one shoulder to the other.</summary>
    public const float BlendSeconds = 0.15f;

    bool _toggled, _held;
    float _t;   // 0 the right shoulder, 1 the left

    /// <summary>Whether the camera is heading for (or on) the left shoulder.</summary>
    public bool Left { get; private set; }

    /// <summary>The factor on the rig's sideways offsets: +1 the right shoulder (exactly the camera of before), -1 the left, between them during the blend.</summary>
    public float Side { get { float w = _t * _t * (3f - 2f * _t); return 1f - 2f * w; } }

    /// <summary>One frame: <paramref name="down"/> is whether a bound input of the flip is down (false while the action is not live: dead, a menu open); <paramref name="hold"/> the Hold mode.</summary>
    public void Update(bool down, bool hold, float delta)
    {
        if (hold) { _toggled = false; Left = down; }
        else { if (down && !_held) _toggled = !_toggled; Left = _toggled; }
        _held = down;
        float step = float.IsFinite(delta) && delta > 0f ? delta / BlendSeconds : 0f;
        _t = Math.Clamp(_t + (Left ? step : -step), 0f, 1f);
    }

    /// <summary>A new match: the right shoulder at once, no toggle kept.</summary>
    public void Reset() { _toggled = false; _held = false; Left = false; _t = 0f; }

    bool _endSeen;

    /// <summary>
    /// Every frame, dead or alive (review S2): the match's state. Once a match has ended (<paramref name="ended"/>), the next state that is neither ended nor unknown (<paramref name="unknown"/>: no
    /// match yet) is a new match on the same view, and the side goes back to the right. Returns true on that reset.
    /// </summary>
    public bool NoteMatch(bool ended, bool unknown)
    {
        if (ended) { _endSeen = true; return false; }
        if (!_endSeen || unknown) return false;
        _endSeen = false;
        Reset();
        return true;
    }
}

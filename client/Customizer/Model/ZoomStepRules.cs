using System;
using System.Collections.Generic;
using SmSim;

namespace SmClient;

/// <summary>
/// The scoped weapons' zoom steps (zoom-steps-1201, owner 2026-12-01: "Second zoom step"; owner 2026-12-03 via lead 44: the Stalker's 5 degree step in Extended and Warfront only;
/// spec "Zoom levels of the scoped weapons"). Engine-free so the rules have unit tests (<c>ZoomStepRulesTests</c>). Client only: the camera's field of view and the mouse scale; nothing
/// simulated, nothing on the wire.
/// <list type="bullet">
/// <item>The steps are the distinct values of the wargear's <c>fov_1</c> .. <c>fov_&lt;num_zoom_levels&gt;</c>: the Lascannon's 5.75 and 2 in every profile (the original's data,
/// <c>num_zoom_levels</c> 2).</item>
/// <item>Where those collapse to one value (the Stalker Bolter's 10 / 10) the weapon has one step in the faithful game and every other profile; only in Classic PvP Extended and
/// Warfront (<see cref="SpareStepOn"/>, a profile check, no flag of its own) the first spare field after the count that differs (its <c>fov_3</c>, 5) is a second step (ours, owner decision).</item>
/// <item>A step is at least 1 degree (<see cref="MinFov"/>), so an odd value in the data never makes a needle-thin view or a frozen mouse.</item>
/// <item>The step is 1 on pressing aim. It returns to 1 when aim ends, on death (<c>NetworkView.FollowCamera</c> resets it on every dead frame) and when the weapon in hand changes.</item>
/// <item>A change of step blends over the aim set's <c>blend_in_time</c> (0.05 s for both scoped sets) with the same smoothstep as the aim blend.</item>
/// <item>The mouse turns by tan(shown / 2) / tan(step 1 / 2) of the aim speed, so a step-2 pixel moves the picture as far as a step-1 pixel did (ours).</item>
/// </list>
/// <c>--old-zoom-steps</c> restores the previous behaviour exactly: the steps are <c>fov_1</c> .. <c>fov_n</c> as read (the stalker's two 10s), only the pad's R3 cycles, the step resets only
/// when aim ends, a change uses the weapon-switch blend and the mouse scale is the aim set's alone.
/// </summary>
public static class ZoomStepRules
{
    const float Same = 1e-3f;

    /// <summary>The narrowest step and the narrowest field of view the mouse factor reads, in degrees (lead 44 ruling L3).</summary>
    public const float MinFov = 1f;

    /// <summary>
    /// Whether a weapon whose levels collapse to one value takes its spare field as a second step: Classic PvP Extended (every flag of <see cref="ContentExtrasInfo.All"/>, exactly) and
    /// Warfront (owner 2026-12-03). Not the faithful game, Musou Mode alone or a hand-made flag list.
    /// </summary>
    public static bool SpareStepOn(ContentExtras extras) => extras == ContentExtras.All || extras.HasFlag(ContentExtras.Warfront);

    /// <summary>
    /// The zoom steps of a weapon (null or empty: the weapon has no zoom levels; the aim set's own field of view is the zoom). <paramref name="spareStep"/>: <see cref="SpareStepOn"/> of the match.
    /// </summary>
    public static IReadOnlyList<float>? Steps(IReadOnlyList<float>? levels, IReadOnlyList<float>? spare, bool old, bool spareStep)
    {
        if (levels is null || levels.Count == 0 || old) return levels;
        var steps = new List<float>();
        foreach (var level in levels)
        {
            float f = Plausible(level) ? MathF.Max(MinFov, level) : float.NaN;
            if (float.IsFinite(f) && !Contains(steps, f)) steps.Add(f);
        }
        if (steps.Count == 0) return null;   // nothing plausible: the aim set's own field of view
        if (steps.Count == 1 && spareStep && spare is not null)
            foreach (var level in spare)
            {
                if (!Plausible(level)) continue;
                float f = MathF.Max(MinFov, level);
                if (!Contains(steps, f)) { steps.Add(f); break; }
            }
        return steps;
    }

    static bool Plausible(float f) => float.IsFinite(f) && f > 0f && f < 180f;

    static bool Contains(List<float> list, float f)
    {
        foreach (var x in list) if (MathF.Abs(x - f) < Same) return true;
        return false;
    }

    /// <summary>
    /// The mouse factor at a shown zoom of <paramref name="shownFov"/> degrees against the first step's <paramref name="firstFov"/>: tan(shown / 2) / tan(first / 2), both read as at least
    /// <see cref="MinFov"/>; at most 1 (a step never turns faster than step 1) and 1 for a missing or implausible value.
    /// </summary>
    public static float MouseFactor(float shownFov, float firstFov)
    {
        if (!(Plausible(shownFov) && Plausible(firstFov))) return 1f;
        shownFov = MathF.Max(MinFov, shownFov); firstFov = MathF.Max(MinFov, firstFov);
        float r = MathF.Tan(shownFov * MathF.PI / 360f) / MathF.Tan(firstFov * MathF.PI / 360f);
        return float.IsFinite(r) ? Math.Clamp(r, 0.01f, 1f) : 1f;
    }

    public static float Smoothstep(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}

/// <summary>
/// The zoom step one player is on, and the blend between steps (see <see cref="ZoomStepRules"/>). <see cref="Update"/> once per frame, <see cref="Cycle"/> on a press of the Zoom cycle action.
/// </summary>
public sealed class ZoomStepState
{
    string? _weapon;
    float _from = float.NaN, _t = 1f;
    int _shownFor = -1;
    float[] _steps = [];

    /// <summary>The step (0 = step 1). Old mode only grows it (taken modulo the step count when read), as the pad's R3 did.</summary>
    public int Index { get; private set; }

    /// <summary>The restore switch <c>--old-zoom-steps</c>.</summary>
    public bool Old { get; init; }

    /// <summary>The frame's state: back to step 1 when aim ends; and (not in old mode) on death and when the weapon in hand changes.</summary>
    public void Update(bool alive, bool aiming, string? weapon)
    {
        bool swapped = _weapon is not null && weapon != _weapon;
        _weapon = weapon;
        if (!aiming || (!Old && (!alive || swapped))) Reset();
    }

    /// <summary>A press of Zoom cycle: the next step, only while alive and aiming with a weapon of two or more steps. Returns whether the step changed.</summary>
    public bool Cycle(bool alive, bool aiming, int stepCount)
    {
        if (Old) { if (aiming) Index++; return aiming; }   // the pad's R3 before: counted while aiming, whatever the weapon
        if (!alive || !aiming || stepCount < 2) return false;
        Index = (Index + 1) % stepCount;
        return true;
    }

    /// <summary>The step the camera aims for, given the weapon's steps.</summary>
    public float Target(IReadOnlyList<float> steps) => steps[Index % steps.Count];

    /// <summary>
    /// The field of view shown this frame: a step change blends from what was shown to the new step over <paramref name="blendTime"/> seconds (the aim set's <c>blend_in_time</c>) with the
    /// smoothstep. In old mode the target at once (the weapon-switch blend of the camera took the change there).
    /// </summary>
    public float Shown(IReadOnlyList<float> steps, float delta, float blendTime)
    {
        float target = Target(steps);
        int index = Index % steps.Count;
        if (Old) { _shownFor = index; _from = target; _t = 1f; return target; }
        if (_shownFor < 0 || float.IsNaN(_from) || !SameSteps(steps)) { _steps = [.. steps]; _shownFor = index; _from = target; _t = 1f; return target; }   // first frame or other steps (a weapon change): no blend of ours
        if (index != _shownFor)
        {
            _from = Current(steps);
            _shownFor = index;
            _t = 0f;
        }
        _t = blendTime > 0.001f && float.IsFinite(blendTime) ? MathF.Min(1f, _t + MathF.Max(0f, delta) / blendTime) : 1f;
        float shown = _from + (target - _from) * ZoomStepRules.Smoothstep(_t);
        if (_t >= 1f) _from = target;
        return shown;
    }

    bool SameSteps(IReadOnlyList<float> steps)
    {
        if (steps.Count != _steps.Length) return false;
        for (int i = 0; i < _steps.Length; i++) if (steps[i] != _steps[i]) return false;
        return true;
    }

    float Current(IReadOnlyList<float> steps)
    {
        float last = steps[_shownFor % steps.Count];
        return _from + (last - _from) * ZoomStepRules.Smoothstep(_t);
    }

    /// <summary>Back to step 1 (the blend continues from what was shown).</summary>
    public void Reset() => Index = 0;
}

using System;
using Godot;
using SmContent.Extras.MeleeOverhaul;

namespace SmClient;

/// <summary>
/// Melee overhaul M0 spike 3 (test aid; ours; no gameplay change): plays an authored full-body clip (<see cref="AuthoredBodyClip"/>, our keyframes from Blender) on this character with
/// its own timing. Every bone the clip names takes its bind rotation times the clip's delta and its bind position; the root also takes the clip's travel and an optional view yaw (about the
/// model's up axis, so a capture can see the strike from the side while the camera stays behind the player). The clip plays from its start every <c>period</c> seconds and holds
/// its last frame until the next start; its clock is the game's frame time (scaled by the developer tools' time scale, fixed in a movie capture). Nothing of the simulation, the network or the shown state changes: only the bones drawn for this character.
/// </summary>
public partial class CharacterViewer
{
    AuthoredBodyClip? _authoredClip;
    int[] _authoredBones = [];
    string[] _authoredNames = [];
    Quaternion[] _authoredBind = [];
    Vector3[] _authoredBindPos = [];
    int _authoredRoot = -1;
    float _authoredElapsed;
    float _authoredPeriod, _authoredYaw;

    /// <summary>The clip on this character (null: none).</summary>
    public AuthoredBodyClip? AuthoredClip => _authoredClip;

    /// <summary>Seconds into the current play of the authored clip (clamped to its length), or -1 without one.</summary>
    public float AuthoredClipTime => _authoredClip is { } c ? Math.Min(AuthoredCycleTime(), c.Length) : -1f;

    /// <summary>Starts <paramref name="clip"/> on this character, again every <paramref name="period"/> s (at least the clip's length), turned by <paramref name="yawDegrees"/> about the model's up axis.
    /// Returns the number of the clip's bones found in this skeleton (0: nothing plays).</summary>
    public int PlayAuthoredClip(AuthoredBodyClip clip, float period, float yawDegrees)
    {
        if (_skeleton is null) return 0;
        var bones = new System.Collections.Generic.List<int>();
        var names = new System.Collections.Generic.List<string>();
        foreach (var name in clip.Bones)
        {
            int b = _skeleton.FindBone(name);
            if (b < 0) continue;
            bones.Add(b); names.Add(name);
        }
        _authoredBones = bones.ToArray();
        _authoredNames = names.ToArray();
        _authoredBind = new Quaternion[_authoredBones.Length];
        _authoredBindPos = new Vector3[_authoredBones.Length];
        _authoredRoot = -1;
        for (int i = 0; i < _authoredBones.Length; i++)
        {
            var rest = _skeleton.GetBoneRest(_authoredBones[i]);
            _authoredBind[i] = rest.Basis.GetRotationQuaternion().Normalized();
            _authoredBindPos[i] = rest.Origin;
            if (_skeleton.GetBoneParent(_authoredBones[i]) < 0) _authoredRoot = i;
        }
        _authoredClip = _authoredBones.Length > 0 ? clip : null;
        _authoredPeriod = float.IsFinite(period) ? Math.Max(period, clip.Length) : clip.Length;
        _authoredYaw = float.IsFinite(yawDegrees) ? Mathf.DegToRad(yawDegrees) : 0f;
        _authoredElapsed = 0f;
        return _authoredBones.Length;
    }

    /// <summary>Stops the authored clip; the game's own pose returns at the next application.</summary>
    public void StopAuthoredClip() { _authoredClip = null; _layersDirty = true; }

    /// <summary>Advances the authored clip's clock by the frame's (game, so time-scaled and movie-fixed) delta; the networked view calls it once a frame.</summary>
    public void AdvanceAuthoredClip(double delta)
    {
        if (_authoredClip is not null && double.IsFinite(delta) && delta > 0) _authoredElapsed += (float)delta;
    }

    float AuthoredCycleTime() => _authoredPeriod > 1e-3f ? _authoredElapsed % _authoredPeriod : _authoredElapsed;

    partial void ExtrasAuthoredClipOverlay()
    {
        if (_authoredClip is not { } clip || _skeleton is null) return;
        float t = Math.Min(AuthoredCycleTime(), clip.Length);
        var yaw = new Quaternion(Vector3.Back, _authoredYaw);   // Godot's Back is +Z: the model's up axis in the skeleton's (game) space
        for (int i = 0; i < _authoredBones.Length; i++)
        {
            var d = clip.Delta(_authoredNames[i], t);
            var local = (_authoredBind[i] * new Quaternion(d.X, d.Y, d.Z, d.W)).Normalized();
            var pos = _authoredBindPos[i];
            if (i == _authoredRoot)
            {
                var travel = clip.Root(t);
                pos = yaw * (pos + new Vector3(travel.X, travel.Y, travel.Z));
                local = (yaw * local).Normalized();
            }
            _skeleton.SetBonePosePosition(_authoredBones[i], pos);
            _skeleton.SetBonePoseRotation(_authoredBones[i], local);
            _skeleton.SetBonePoseScale(_authoredBones[i], Vector3.One);
        }
    }
}

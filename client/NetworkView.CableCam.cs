using System;
using Godot;

namespace SmClient;

/// <summary>
/// heavy-cables-1210 capture aid: <c>--spectate cam:cable-back</c>, <c>cam:cable-side</c> and <c>cam:cable-plug</c> (<c>cam:cable-tour</c>: each in turn for 5 s of frames; round 2: <c>cam:cable-plug-back</c> low behind the pack, <c>cam:cable-tour2</c> both plug views in turn; round 1: <c>cam:cable-far</c> 40 m behind him and <c>cam:cable-away</c> looking away from him, for the culling's cost line) follow the own marine exactly (the "cam:" path: no springs, cast or
/// push-out), framed from his own bones each frame: behind him, from the side of the backpack plug, and a close crop of the plug (the bent cable's pack end). For the cable footage and
/// stills (live or in a <c>--play-demo</c> replay). Nothing else reads it.
/// </summary>
public partial class NetworkView
{
    int _cableCamPelvis = -2, _cableCamChest, _cableCamSpine;

    /// <summary>The cable camera's eye and target this frame (and the "cam:" fixed pose set to it), or null when <c>--spectate</c> is not a cable view or the own marine is not drawn.</summary>
    (Vector3 Eye, Vector3 Target)? CableCamView()
    {
        if (Spectate is null || !Spectate.StartsWith("cam:cable", StringComparison.OrdinalIgnoreCase) || _local?.Skeleton is not { } skeleton) return null;
        if (_cableCamPelvis == -2)
        {
            _cableCamPelvis = skeleton.FindBone("RIG_Pelvis");
            _cableCamChest = skeleton.FindBone("RIG_Prop_M_Chest");
            _cableCamSpine = skeleton.FindBone("RIG_SpineD");
        }
        if (_cableCamPelvis < 0 || _cableCamChest < 0 || _cableCamSpine < 0) return null;
        var world = skeleton.GlobalTransform;
        var spine = world * skeleton.GetBoneGlobalPose(_cableCamSpine).Origin;
        var forward = world * skeleton.GetBoneGlobalPose(_cableCamChest).Origin - spine;   // the weapon prop is in front of the chest
        forward.Y = 0f;
        forward = forward.LengthSquared() > 1e-6f ? forward.Normalized() : Vector3.Forward;
        var right = forward.Cross(Vector3.Up);
        var focus = spine + Vector3.Down * 0.15f;
        Vector3 eye, target;
        string view = Spectate[4..].ToLowerInvariant();
        if (view == "cable-tour") view = (Engine.GetProcessFrames() / 150 % 3) switch { 0 => "cable-back", 1 => "cable-side", _ => "cable-plug" };   // 5 s each at Movie Maker's 30 fps
        if (view == "cable-tour2") view = (Engine.GetProcessFrames() / 150 % 2) switch { 0 => "cable-plug-back", _ => "cable-plug" };   // round 2: both plug views in turn
        var plug = focus;
        if (_local.Weapons is { } rig && rig.TryCableEnds(out _, out var packEnd, out _, out _)) plug = packEnd;
        float side = Math.Sign((plug - spine).Dot(right)); if (side == 0f) side = 1f;
        if (view == "cable-side") { eye = focus + right * (side * 2.6f) + forward * 0.3f + Vector3.Up * 0.35f; target = focus + forward * 0.25f; }
        else if (view == "cable-plug") { eye = plug + right * (side * 0.55f) - forward * 0.6f + Vector3.Up * 0.25f; target = plug; }
        else if (view == "cable-plug-back") { eye = plug + right * (side * 0.2f) - forward * 0.75f - Vector3.Up * 0.05f; target = plug; }   // round 2: low behind the pack (the belt's pack end is behind the shoulder pad from the side)
        else if (view == "cable-far") { eye = focus - forward * 40f + Vector3.Up * 3f; target = focus; }   // round 1: beyond the 30 m of CableCulling (thinned)
        else if (view == "cable-away") { eye = focus + forward * 8f + Vector3.Up * 0.7f; target = eye + forward; }   // round 1: the marine behind the camera (culled)
        else { eye = focus - forward * 2.8f + right * (side * 0.6f) + Vector3.Up * 0.7f; target = focus + forward * 0.3f; }
        _spectateMode = Spectate.ToLowerInvariant();
        _spectateFixedParsed = true;
        _spectateFixed = (eye, target);
        return (eye, target);
    }
}

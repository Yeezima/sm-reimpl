using System;
using System.Collections.Generic;
using Godot;
using SmClient.Extras.FirstShot;
using SmSim;

namespace SmClient;

/// <summary>
/// Move fire, client pose layers (player feel item 1b, milestone M5; plan section C; Extended and Warfront, <see cref="SimConfig.MoveFire"/>). The simulation lets a pistol fire inside the roll,
/// the heavy hop, the jump-pack dash and its landing, and every weapon at a charge cut and on the tick a roll ends; the client showed those shots from the move's own clip, so the flash and
/// tracer left a gun pointing anywhere (QA report 5: 80 to 134 degrees inside a roll or dash, 50 to 60 at a charge cut, 90 and 40 for a rifle's first two shots after a roll). Now:
/// <list type="bullet">
/// <item><b>A pistol inside a move</b> (roll, hops, dash, landing; and in jump-pack flight) while it fires (a shot within <see cref="MoveFireAim.FireWindowSeconds"/>, or a charge held): the pistol's
/// standing aim pose (<c>SM_1HR_NAV_IdleL_S_Aim_*</c>, the triple's clip nearest the pitch) over the arm that holds it, the shot's recoil, and the shoulder turn
/// (<see cref="CharacterViewer.MoveFireArm"/>) that lays the barrel along the aim within 100 degrees of the torso's front. Full weight on the fire frame, a 0.2 s fade at the window's end.</item>
/// <item><b>Every weapon's shot after a move or at a charge cut</b>: the ready posture wins over a sprint stop clip while firing, and is posed at once on the fire frame when it was not shown
/// in the frame before (item 1's entry snap, also when the track's pose kind was left over from before the move): <see cref="ExtrasMoveFireRaise"/>.</item>
/// <item><b>Jump-pack take-off</b>: the shot's recoil, which the flight already had (C.1).</item>
/// <item><b>Others</b> get the same from their shot records and Charging bit; the arm aims at the last shot's end point while the shot is fresh (an evading record's yaw is the body's, C.3),
/// else along the record's yaw and pitch.</item>
/// <item><b>The slugga</b> (Ork): no pose change this pass (C.4; the Ork's own placement path is not touched): the flash and tracer as before.</item>
/// </list>
/// The pose is laid before the effects of the frame read the muzzle; the camera and the damaging ray do not change. <c>--old-move-fire-pose</c> (client look aid) shows the moves as before M5.
/// The faithful game, <c>--old-move-fire</c>, <c>--old-first-shot</c> and Musou Mode alone are unchanged (<see cref="SimConfig.MoveFire"/> is false there).
/// </summary>
public partial class NetworkView
{
    /// <summary><c>--old-move-fire-pose</c> (client look aid, before/after captures): no firing arm over the moves and no raise at a move's end (the M4 picture; the simulation is unchanged).</summary>
    static readonly bool OldMoveFirePoseArg = OS.GetCmdlineUserArgs().Contains("--old-move-fire-pose");

    /// <summary>Per player: the end point of the last shot record (game space) and when it was seen, for the remote arm's aim.</summary>
    readonly Dictionary<int, (System.Numerics.Vector3 End, double At)> _mfShotEnds = new();

    bool MoveFirePoseOn => _config is { MoveFire: true } && !OldMoveFirePoseArg && !NoHipFire;

    /// <summary>The firing arm's weight for a player now (0 when not firing).</summary>
    float MoveFireWeight(PlayerState s) => s.Alive ? MoveFireAim.Weight(_connectedFor - HipOf(s.PlayerId).ShotAt, s.Charging || s.PendingShot > 0) : 0f;

    /// <summary>
    /// After a move's clip is posed (the roll, hops, dash and landing; jump-pack flight after its own layers): a pistol that fires gets its aim pose, recoil and the shoulder turn, and the pose is
    /// applied again now so the muzzle the effects read this frame is the raised one. Take-off: the recoil.
    /// </summary>
    partial void ExtrasMoveFireLayers(CharacterViewer character, PlayerState state, bool own)
    {
        if (!MoveFirePoseOn || _hipAnims is null || !state.Alive) return;
        var t = HipOf(state.PlayerId);
        float weight = MoveFireWeight(state);
        if (weight <= 1e-3f) return;
        bool takeOff = _jumpTracks.TryGetValue(state.PlayerId, out var jt) && jt.View == JumpView.Air && _connectedFor - jt.PressAt < TakeOffBranch;
        if (takeOff && character.PoseLayerClip is null) HipRecoil(character, state, t);   // C.1: the take-off had no layers; the flight has the recoil already
        if (_config is not { } c || HipFamilyOf(state) is not { } family) { character.MoveFireApplyNow(); return; }
        bool pistol = MoveFire.PistolInHand(state, Loadouts.InHand(c, state)) && family == SmContent.HipFireWeaponClass.Pistol;
        // The weapon's standing aim pose over the arm that holds a pistol (it rides the left hand, docs/discovery.md), or over the whole upper body for a two-handed weapon (a shot during
        // the charge: the rush clip owns the body); the clip of the triple nearest the pitch, first frame.
        var mask = pistol ? character.MoveFireArmMask(left: true) : ActionMask();
        if (mask is not null && _aimStances.TryGetValue(AimKeys[(int)family][0], out var triple))
        {
            float pitchT = Math.Clamp(state.Pitch / AimPitchRange, -1f, 1f);
            string clip = pitchT < -0.5f && triple.Down is { } down ? down : pitchT > 0.5f && triple.Up is { } up ? up : triple.Level;
            character.SetLayer(PoseSlots.FirstFree, clip, 0f, weight, additive: false, mask);
        }
        if (character.PoseLayerClip is null) HipRecoil(character, state, t);   // the shot's kick (whole body, additive, as standing); the aim pose above takes the arm
        character.MoveFireArm ??= new CharacterViewer.MoveFireArmRequest();
        character.MoveFireArm.Aim = MoveFireAimWorld(state, own);
        character.MoveFireArm.Weight = weight;
        character.MoveFireArm.Spine = !pistol;
        character.MoveFireArm.Tolerance = 0f;   // a two-handed weapon turns the upper body at the top of the spine, so both hands stay on it
        character.MoveFireArm.Frame = Engine.GetProcessFrames();
        character.MoveFireApplyNow();
    }

    /// <summary>The aim the firing arm turns to (Godot world space): the own view, or another player's last shot end while fresh, else its record's yaw and pitch.</summary>
    Vector3 MoveFireAimWorld(PlayerState s, bool own)
    {
        var me = own && _client is not null ? _client.Predicted : s;
        var aim = Combat.AimDirection(me.Yaw, me.Pitch);
        if (!own)
        {
            foreach (var shot in _frameShots)
                if (shot.Shooter == s.PlayerId) _mfShotEnds[s.PlayerId] = (shot.End, _connectedFor);
            if (_mfShotEnds.TryGetValue(s.PlayerId, out var last) && _connectedFor - last.At < MoveFireAim.FireWindowSeconds)
            {
                var d = last.End - Combat.EyePosition(s, _config!);
                if (d.LengthSquared() > 0.25f) aim = System.Numerics.Vector3.Normalize(d);
            }
        }
        var basis = _gameSpace?.Basis ?? Basis.Identity;
        return (basis * new Vector3(aim.X, aim.Y, aim.Z)).Normalized();
    }

    /// <summary>
    /// Whether the ready posture must win now (a shot or charge of this player inside the fire window, the weapon up): the sprint stop clip gives way to it, and it is posed at once on the fire
    /// frame when it was not shown in the frame before, even when the track's pose kind was left over from before a move (item 1's entry snap missed those frames: the rifle's first shots out of
    /// a roll, the charge cut).
    /// </summary>
    partial void ExtrasMoveFireRaise(PlayerState s, HipTrack t, ref bool raise)
    {
        if (!MoveFirePoseOn || !HipReady(s) || MoveFireWeight(s) <= 1e-3f) return;
        raise = true;
        // The ready posture's own clips can still leave the barrel far off on the first frames out of a move (measured: a rifle's first shot on the tick a roll ends, in the moving ready blend at
        // the roll's exit speed, 90 degrees off): a barrel more than MoveFireAim.StanceToleranceDegrees off is brought back to that edge (the spine turns for a two-handed weapon, the arm for a
        // pistol); an ordinary hip-fire frame is left as the clips pose it.
        if (_config is not { } c || (s.PlayerId == _client?.PlayerId ? _local : _remotes.GetValueOrDefault(s.PlayerId)) is not { } character) return;
        bool pistol = MoveFire.PistolInHand(s, Loadouts.InHand(c, s)) && HipFamilyOf(s) == SmContent.HipFireWeaponClass.Pistol;
        character.MoveFireArm ??= new CharacterViewer.MoveFireArmRequest();
        character.MoveFireArm.Aim = MoveFireAimWorld(s, s.PlayerId == _client?.PlayerId);
        character.MoveFireArm.Weight = MoveFireWeight(s);
        character.MoveFireArm.Spine = !pistol;
        character.MoveFireArm.Tolerance = MoveFireAim.StanceToleranceDegrees;
        character.MoveFireArm.Frame = Engine.GetProcessFrames();
    }
}

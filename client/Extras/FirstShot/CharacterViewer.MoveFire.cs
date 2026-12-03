using System;
using Godot;
using SmClient.Extras.FirstShot;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// Move fire, the firing arm's shoulder turn (player feel item 1b M5, plan C.2; Extended and Warfront only). The networked view (<c>NetworkView.MoveFire.cs</c>) asks for it in the frame a
/// pistol fires inside a move, any weapon in the rush, or a raised weapon is far off just after a move (<see cref="MoveFireArm"/>, with the frame and pose it was set on); after every pose layer
/// this turns the arm that holds a pistol at its upper arm (or the top of the spine for a two-handed weapon) so the barrel lies along the aim (<see cref="MoveFireAim.Correction"/>, kept within
/// <see cref="MoveFireAim.MaxFromTorsoDegrees"/> of the reach axis: the torso's front tilted toward its head), blended by the weight. It is written onto a freshly applied pose
/// each time the pose is applied, so it never adds up from frame to frame. The arm is the one whose hand is nearer the muzzle (the pistol is in the left hand, docs/discovery.md). Ours.
/// </summary>
public partial class CharacterViewer
{
    /// <summary>What the networked view asked of the firing arm, and in which process frame (that frame's and the next frame's pose applications lay it).</summary>
    public sealed class MoveFireArmRequest
    {
        /// <summary>The aim direction (Godot world space).</summary>
        public Vector3 Aim;
        /// <summary>The weight, 0 to 1 (<see cref="MoveFireAim.Weight"/>).</summary>
        public float Weight;
        /// <summary>True: the whole upper body turns at the top of the spine (a two-handed weapon); false: the arm whose hand holds the weapon turns at the shoulder (a pistol).</summary>
        public bool Spine;
        /// <summary>The barrel is turned only by what lies beyond this angle from the aim (degrees; 0: all the way; <see cref="MoveFireAim.StanceToleranceDegrees"/> on a stance).</summary>
        public float Tolerance;
        /// <summary>The process frame the request was made in (<see cref="Engine.GetProcessFrames"/>); it is laid in that frame and in the next one's first pose application (a stance is applied before the view places it).</summary>
        public ulong Frame;
        /// <summary>The pose the request was made on (<see cref="MoveFirePoseKey"/>): a clip change drops it.</summary>
        public string? Key;
        /// <summary>Written by the overlay: the barrel's angle to the aim before and after the turn (degrees), for the test aids.</summary>
        public float ErrorBefore = -1f, ErrorAfter = -1f;
    }

    /// <summary>The firing arm request (null on a character that never fired inside a move).</summary>
    public MoveFireArmRequest? MoveFireArm { get; set; }

    int _mfSpineD = -1, _mfSpineA = -2, _mfLeftUpper = -1, _mfRightUpper = -1, _mfLeftHand = -1, _mfRightHand = -1;

    partial void ExtrasMoveFireOverlay()
    {
        if (MoveFireArm is not { } request) return;
        ulong now = Engine.GetProcessFrames();
        if (!MoveFireAim.RequestLive(request.Frame, now, request.Key, MoveFirePoseKey))
        {
            if (request.Frame + 1 < now || request.Key != MoveFirePoseKey) MoveFireArm = null;   // stale, or the pose it was made on is gone (a clip change)
            return;
        }
        if (request.Weight <= 1e-3f || _skeleton is null || Weapons is null) return;
        var s = _skeleton;
        if (_mfSpineA == -2)
        {
            _mfSpineA = s.FindBone("RIG_SpineA"); _mfSpineD = s.FindBone("RIG_SpineD");
            _mfLeftUpper = s.FindBone("RIG_L_UpperArm"); _mfRightUpper = s.FindBone("RIG_R_UpperArm");
            _mfLeftHand = s.FindBone("RIG_L_Hand"); _mfRightHand = s.FindBone("RIG_R_Hand");
        }
        if (_mfSpineA < 0 || _mfLeftUpper < 0 || _mfRightUpper < 0 || _mfLeftHand < 0 || _mfRightHand < 0) return;
        if (!Weapons.TryMuzzle(out var muzzle, out var barrelWorld)) return;
        var toSkeleton = s.GlobalTransform.AffineInverse();
        var muzzleLocal = toSkeleton * muzzle;
        // The arm whose hand holds the weapon: the hand nearer the muzzle.
        bool left = s.GetBoneGlobalPose(_mfLeftHand).Origin.DistanceSquaredTo(muzzleLocal) <= s.GetBoneGlobalPose(_mfRightHand).Origin.DistanceSquaredTo(muzzleLocal);
        int upper = request.Spine ? _mfSpineD : left ? _mfLeftUpper : _mfRightUpper;
        if (upper < 0) return;
        var basisInverse = toSkeleton.Basis;
        var aim = (basisInverse * request.Aim).Normalized();
        if (MoveFireAim.TorsoFrame(MfN(s.GetBoneGlobalPose(_mfLeftUpper).Origin), MfN(s.GetBoneGlobalPose(_mfRightUpper).Origin), MfN(s.GetBoneGlobalPose(_mfSpineA).Origin)) is not { } torso) return;
        var reach = MoveFireAim.ReachAxis(torso.Forward, torso.Up);   // the cone the arm can point into: the torso's front tilted toward its head
        float weight = Math.Clamp(request.Weight, 0f, 1f);
        var barrel = (basisInverse * barrelWorld).Normalized();
        request.ErrorBefore = MoveFireAim.AngleDegrees(MfN(barrel), MfN(aim));
        // Two passes: a rigid turn of the arm turns the barrel by the same rotation; the second takes up what the skeleton's own scale or the bones' order left.
        for (int pass = 0; pass < (weight >= 0.999f ? 2 : 1); pass++)
        {
            var q = MoveFireAim.Correction(MfN(barrel), MfN(aim), reach, weight, MoveFireAim.MaxFromTorsoDegrees, request.Tolerance);
            if (q.IsIdentity) break;
            TurnBoneInSkeleton(upper, new Quaternion(q.X, q.Y, q.Z, q.W));
            if (!Weapons.TryMuzzle(out _, out barrelWorld)) break;
            barrel = (basisInverse * barrelWorld).Normalized();
        }
        request.ErrorAfter = MoveFireAim.AngleDegrees(MfN(barrel), MfN(aim));
    }

    /// <summary>Turns a bone by a rotation given in skeleton space, about its own origin (its parent's pose is final).</summary>
    void TurnBoneInSkeleton(int bone, Quaternion turn)
    {
        var s = _skeleton!;
        int parent = s.GetBoneParent(bone);
        var parentRot = parent >= 0 ? s.GetBoneGlobalPose(parent).Basis.Orthonormalized().GetRotationQuaternion() : Quaternion.Identity;
        s.SetBonePoseRotation(bone, (parentRot.Inverse() * turn * parentRot * s.GetBonePoseRotation(bone)).Normalized());
    }

    /// <summary>A left-arm bone mask for <see cref="SetLayer"/> (the left clavicle and everything under it 1, every other bone 0), built once from the rig; null when the rig has no left clavicle.</summary>
    public System.Collections.Generic.IReadOnlyDictionary<string, float>? MoveFireArmMask(bool left)
    {
        if (_skeleton is null) return null;
        ref var cached = ref (left ? ref _mfMaskLeft : ref _mfMaskRight);
        if (cached is not null) return cached;
        int root = _skeleton.FindBone(left ? "RIG_L_Clavicle" : "RIG_R_Clavicle");
        if (root < 0) return null;
        var mask = new System.Collections.Generic.Dictionary<string, float>(StringComparer.Ordinal);
        int n = _skeleton.GetBoneCount();
        for (int b = 0; b < n; b++)
        {
            bool under = false;
            for (int p = b; p >= 0; p = _skeleton.GetBoneParent(p)) if (p == root) { under = true; break; }
            mask[_skeleton.GetBoneName(b)] = under ? 1f : 0f;
        }
        cached = mask;
        return cached;
    }

    System.Collections.Generic.Dictionary<string, float>? _mfMaskLeft, _mfMaskRight;

    /// <summary>The pose applied again now when a layer was laid or removed since it was last applied (a clip held by <see cref="Pose"/>), so a muzzle read later in this frame sees it.</summary>
    public void MoveFireApplyNow()
    {
        if (_stanceMode || !_layersDirty) return;
        ApplyPose();
    }

    /// <summary>The pose a firing request belongs to: the stances (any of them), or the clip shown by <see cref="Pose"/>.</summary>
    public string? MoveFirePoseKey => _stanceMode ? "stances" : _animation?.Name;

    static Num.Vector3 MfN(Vector3 v) => new(v.X, v.Y, v.Z);
}

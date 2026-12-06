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
/// (<see cref="CharacterViewer.MoveFireArm"/>) that lays the barrel along the aim within <see cref="MoveFireAim.MaxFromTorsoDegrees"/> of the reach axis (the torso's front tilted toward the head). Full weight on the fire frame, a 0.2 s fade at the window's end.</item>
/// <item><b>Any weapon in the bull rush</b> (or its stop): its family's standing aim pose over the upper body and the top of the spine turned onto the aim. Two-handed weapons in a roll, hop or
/// flight keep the move's clip (plan C.1).</item>
/// <item><b>Every weapon's shot after a move or at a charge cut</b>: the ready posture (which already wins over a sprint stop clip, <c>SprintStopTracker</c>) is posed at once while firing when
/// it was not shown in the frame before (item 1's entry snap, also when the track's pose kind was left over from before the move) or on a shot frame within
/// <see cref="MoveFireAim.AfterMoveSeconds"/> of a move's clip (MF-05: the roll's cross-fade no longer runs on under the first shots), and for <see cref="MoveFireAim.AfterMoveSeconds"/> after a
/// move's clip a barrel more than <see cref="MoveFireAim.StanceToleranceDegrees"/> off the aim is turned back to that edge; such a frame applies the pose once more at the end of placement,
/// after the late layers: <see cref="ExtrasMoveFireRaise"/>.</item>
/// <item><b>The hop hold</b> (batch pistol-hop-arm-1206, the owner 2026-12-06): a pistol shot in the jump-pack hop's flight keeps the arm raised for <see cref="MoveFireAim.HopHoldSeconds"/>
/// after the last shot (a further shot restarts it), through the landing and over the movement after it (<see cref="ExtrasMoveFireHold"/>), then the usual fade; an action that takes the
/// arm ends it. A thunder hammer or daemon maul carrier keeps the pistol in the raised hand while it lasts (<see cref="ExtrasMoveFireHoldPistol"/>). Another player's held arm keeps the
/// last shot's direction while the shooter still evades, then follows the current aim. <c>--old-hop-arm-hold</c> gives back the plain window.</item>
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

    /// <summary>
    /// <c>--old-post-move-yaw</c> (client look aid, batch 4 before/after): the picture after a move as batch 2 left it: the body follows the aim at the turn's follow rate on the first shot
    /// after a move, the stance correction's edge is 8 degrees, and a held charge counts as a shot frame for the snap on every frame.
    /// </summary>
    static readonly bool OldPostMoveYawArg = OS.GetCmdlineUserArgs().Contains("--old-post-move-yaw");

    /// <summary>Per player: the end point of the last shot record (game space) and when it was seen, for the remote arm's aim.</summary>
    readonly Dictionary<int, (System.Numerics.Vector3 End, double At)> _mfShotEnds = new();

    bool MoveFirePoseOn => _config is { MoveFire: true } && !OldMoveFirePoseArg && !NoHipFire;

    /// <summary>
    /// <c>--old-hop-arm-hold</c> (client look aid, batch pistol-hop-arm-1206 before/after): no hop hold; a pistol shot in the jump-pack hop raises the arm for
    /// <see cref="MoveFireAim.FireWindowSeconds"/> only, as before.
    /// </summary>
    static readonly bool OldHopArmHoldArg = OS.GetCmdlineUserArgs().Contains("--old-hop-arm-hold");

    /// <summary>
    /// The fire window's weight for a player now (0 when not firing), without the hop hold: the ready posture's raise and its correction after a move read this (review P1: with the hold
    /// they kept "raised" for 2.2 s instead of 0.311 s).
    /// </summary>
    float MoveFireWeight(PlayerState s) => s.Alive ? MoveFireAim.Weight(_connectedFor - HipOf(s.PlayerId).ShotAt, s.Charging || s.PendingShot > 0) : 0f;

    /// <summary>
    /// The firing arm's weight inside a move (0 when not firing): the fire window's, or the hop hold's while it lasts (<see cref="MoveFireAim.ArmWeight"/>). <paramref name="locomotion"/>: the
    /// caller is the locomotion path (<see cref="MoveFireAim.HoldSprinting"/>).
    /// </summary>
    float MoveFireArmWeight(PlayerState s, bool locomotion) =>
        s.Alive ? MoveFireAim.ArmWeight(_connectedFor - HipOf(s.PlayerId).ShotAt, s.Charging || s.PendingShot > 0, _connectedFor - MoveFireHoldAt(s, locomotion)) : 0f;

    /// <summary>Per player: the time of the hop hold's last shot (absent: none) and the process frame it was last reckoned in.</summary>
    readonly Dictionary<int, (double At, ulong Frame)> _mfHold = new();
    /// <summary>Per player: the last process frame the hold was drawn over the locomotion (its first frame applies the pose once more).</summary>
    readonly Dictionary<int, ulong> _mfHoldDrawn = new();
    /// <summary>Per player: the last process frame the locomotion path reached the hold's hook (<see cref="ExtrasMoveFireHold"/>), for the hammer's draw after the hold.</summary>
    readonly Dictionary<int, ulong> _mfLocoFrame = new();
    /// <summary>Per player: the last process frame the hold kept a hammer carrier's pistol in hand (<see cref="ExtrasMoveFireHoldPistol"/>).</summary>
    readonly Dictionary<int, ulong> _mfPistolKept = new();
    /// <summary>Per player (others): the direction of the last shot the arm aimed at (game space), kept for the rest of a hold while the shooter still evades (review S1).</summary>
    readonly Dictionary<int, System.Numerics.Vector3> _mfHeldShotDir = new();

    /// <summary>Whether the player is in the jump-pack hop's flight (the dash evade, <c>EvadeSpec.Dash</c>, before its landing part).</summary>
    bool InHopFlight(PlayerState s) => s.EvadeTicks > 0 && !s.EvadeLanded && _config is { } c && Loadouts.Evade(c, s) is { Dash: true };

    /// <summary>
    /// The time of the hop hold's last shot for a player (<see cref="double.NegativeInfinity"/>: none), reckoned once a frame (<see cref="MoveFireAim.HoldNext"/>): a pistol shot seen this frame
    /// (<c>HipTrack.RecoilAt</c>, the own prediction's or the others' shot records) in the hop's flight starts it, one while it lasts restarts it, an action that takes the arm ends it.
    /// Off under <c>--old-hop-arm-hold</c> and wherever move fire's poses are off (the faithful game, Musou Mode alone). Only the hold's own paths reckon it (<see cref="ExtrasMoveFireLayers"/>
    /// in a move, <paramref name="locomotion"/> false; <see cref="ExtrasMoveFireHold"/> over the movement, true), so a frame another pose path draws leaves a gap that ends it.
    /// </summary>
    double MoveFireHoldAt(PlayerState s, bool locomotion)
    {
        if (!MoveFirePoseOn || OldHopArmHoldArg || _config is not { } c) return double.NegativeInfinity;
        ulong frame = Engine.GetProcessFrames();
        var prior = _mfHold.TryGetValue(s.PlayerId, out var h) ? h : (At: double.NegativeInfinity, Frame: ulong.MaxValue);
        if (prior.Frame == frame) return prior.At;
        var t = HipOf(s.PlayerId);
        bool hopFlight = InHopFlight(s);
        prior.At = MoveFireAim.HoldAfterGap(prior.At, prior.Frame, frame);   // a frame drawn by another path (a strike, a throw, a reaction clip ...) took the body: the hold is over
        // Repair round 1: the jump and sprint terms are MoveFireAim's (HoldJumping, HoldSprinting: the sprint loop flag counts only on a locomotion frame, B1); another player's reload
        // and switch come from the view's own trackers, which the slim record's missing fields cannot give (B3), and the vent ends it too.
        var seen = new MoveFireAim.HoldSeen
        {
            Alive = s.Alive, Reacting = s.Reaction != ReactionKind.None, Melee = s.MeleeStep > 0,
            Switching = s.SwitchLeft > 0f, SwitchShown = LocoOf(s.PlayerId).Switch is not null,
            Reloading = s.ReloadLeft > 0f, ReloadShown = _reloads.TryGetValue(s.PlayerId, out var reload) && reload.Player.Shown,
            Venting = s.Venting, Throwing = s.Throwing, Rushing = s.Rush != RushPhase.None, Jump = s.Jump, Grounded = s.Grounded,
            SprintStop = s.SprintStop, SprintLast = EdgeOf(s.PlayerId).SprintLast, Locomotion = locomotion, Aiming = s.Aiming, HopFlight = hopFlight,
        };
        bool taken = MoveFireAim.HoldTaken(seen);
        bool shotNow = t.RecoilAt == _connectedFor;
        bool pistol = shotNow && MoveFire.PistolInHand(s, Loadouts.InHand(c, s)) && HipFamilyOf(s) == SmContent.HipFireWeaponClass.Pistol;
        double at = MoveFireAim.HoldNext(prior.At, _connectedFor, shotNow, pistol, hopFlight, taken, OldHopArmHoldArg);
        _mfHold[s.PlayerId] = (at, frame);
        if (LogHopHoldArg && at != prior.At)
            GD.Print($"HOPHOLD t {_connectedFor:F3} P{s.PlayerId} {(s.PlayerId == _client?.PlayerId ? "own" : "seen")} {(double.IsFinite(at) ? MoveFireAim.HoldLive(_connectedFor - prior.At) ? "restart" : "start" : "end")} at {HopPhase(s)}{(taken ? " (taken)" : "")}");
        return at;
    }

    /// <summary><c>--log-hop-hold</c> (test aid, batch pistol-hop-arm-1206): <c>HOPHOLD</c> lines for each hold start, restart and end, and every 0.1 s per player while the arm is up (its weight, where it is drawn and the barrel's error after the turn).</summary>
    static readonly bool LogHopHoldArg = OS.GetCmdlineUserArgs().Contains("--log-hop-hold");
    readonly Dictionary<int, double> _mfHoldLogAt = new();

    static string HopPhase(PlayerState s) => s.EvadeTicks > 0 ? s.EvadeLanded ? "landing" : "flight" : s.Grounded ? "ground" : "air";

    /// <summary>The <c>--log-hop-hold</c> line of a frame the arm is drawn (at most every 0.1 s per player).</summary>
    void HopHoldLog(CharacterViewer character, PlayerState s, float weight, string where)
    {
        if (!LogHopHoldArg) return;
        if (_mfHoldLogAt.TryGetValue(s.PlayerId, out var last) && _connectedFor - last < 0.1) return;
        _mfHoldLogAt[s.PlayerId] = _connectedFor;
        double since = _connectedFor - (_mfHold.TryGetValue(s.PlayerId, out var h) ? h.At : double.NegativeInfinity);
        var r = character.MoveFireArm;
        GD.Print($"HOPHOLD t {_connectedFor:F3} P{s.PlayerId} {(s.PlayerId == _client?.PlayerId ? "own" : "seen")} {where} {HopPhase(s)} weight {weight:F2} since-hold {(double.IsFinite(since) ? since.ToString("F2") : "none")} since-shot {Math.Min(99.0, _connectedFor - HipOf(s.PlayerId).ShotAt):F2} err {(r is null ? -1f : r.ErrorBefore):F1}->{(r is null ? -1f : r.ErrorAfter):F1}");
    }

    /// <summary>Per player: when a move's clip (roll, hop, dash, landing, flight, charge) was last shown, for the correction after a move's end.</summary>
    readonly Dictionary<int, double> _mfMoveAt = new();
    ulong _mfShotsFrame = ulong.MaxValue;

    /// <summary>Once a frame: the other players' shot ends of this frame noted, entries older than the fire window dropped.</summary>
    void MoveFireNoteShots()
    {
        ulong frame = Engine.GetProcessFrames();
        if (_mfShotsFrame == frame) return;
        _mfShotsFrame = frame;
        foreach (var shot in _frameShots) _mfShotEnds[shot.Shooter] = (shot.End, _connectedFor);
        List<int>? old = null;
        foreach (var (id, e) in _mfShotEnds) if (_connectedFor - e.At >= MoveFireAim.FireWindowSeconds) (old ??= new()).Add(id);
        if (old is not null) foreach (var id in old) _mfShotEnds.Remove(id);
    }

    /// <summary>
    /// After a move's clip is posed: a pistol that fires gets its aim pose over the holding arm, recoil and the shoulder turn; any weapon in the rush its aim pose over the upper body and the
    /// spine turn; the pose is applied again now so the muzzle the effects read this frame is the raised one. Take-off: the recoil.
    /// </summary>
    partial void ExtrasMoveFireLayers(CharacterViewer character, PlayerState state, bool own, bool rush)
    {
        if (!MoveFirePoseOn || _hipAnims is null || !state.Alive) return;
        _mfMoveAt[state.PlayerId] = _connectedFor;
        var t = HipOf(state.PlayerId);
        float weight = MoveFireArmWeight(state, locomotion: false);
        if (weight <= 1e-3f) return;
        bool takeOff = _jumpTracks.TryGetValue(state.PlayerId, out var jt) && jt.View == JumpView.Air && _connectedFor - jt.PressAt < TakeOffBranch;
        if (takeOff && character.PoseLayerClip is null) HipRecoil(character, state, t);   // C.1: the take-off had no layers; the flight has the recoil already
        if (_config is not { } c || HipFamilyOf(state) is not { } family) { character.MoveFireApplyNow(); return; }
        bool pistol = MoveFire.PistolInHand(state, Loadouts.InHand(c, state)) && family == SmContent.HipFireWeaponClass.Pistol;
        if (!pistol && !rush) { character.MoveFireApplyNow(); return; }   // C.1: a two-handed weapon keeps the roll's, hop's and flight's clip
        // The weapon's standing aim pose over the arm that holds a pistol (it rides the left hand, docs/discovery.md), or over the whole upper body for a two-handed weapon in the rush (the
        // rush clip owns the body); the clip of the triple nearest the pitch, first frame.
        var mask = pistol ? character.MoveFireArmMask(left: true) : ActionMask();
        if (mask is not null && _aimStances.TryGetValue(AimKeys[(int)family][0], out var triple))
        {
            float pitchT = Math.Clamp(state.Pitch / AimPitchRange, -1f, 1f);
            string clip = pitchT < -0.5f && triple.Down is { } down ? down : pitchT > 0.5f && triple.Up is { } up ? up : triple.Level;
            character.SetLayer(PoseSlots.FirstFree, clip, 0f, weight, additive: false, mask);
        }
        if (character.PoseLayerClip is null) HipRecoil(character, state, t);   // the shot's kick (whole body, additive, as standing); the aim pose above takes the arm
        var (aim, _) = MoveFireAimWorld(state, own);
        MoveFireRequest(character, aim, weight, spine: !pistol, tolerance: 0f, Engine.GetProcessFrames());
        character.MoveFireApplyNow();
        if (pistol) HopHoldLog(character, state, weight, "move");
    }

    /// <summary>
    /// The hop hold over the locomotion (batch pistol-hop-arm-1206): once the hop's clip has given way to the movement (the sim lowers the weapon on every evade tick that does not fire, so
    /// no ready posture follows the hop), the raised pistol arm is laid again while the hold lasts: the pistol's standing aim pose over the holding arm (as in the hop) and the shoulder turn
    /// onto the aim, at the hold's weight, so the arm stays on the aim up to 2 s after the last hop shot and then fades back. It steps aside for the ready posture (placed this frame), aim
    /// mode and a sprint, and the hold itself ends on a reload, switch, vent, melee attack, throw, charge, jump, sprint or aim (<see cref="MoveFireAim.HoldTaken(in MoveFireAim.HoldSeen)"/>). The first frame drawn applies
    /// the pose once more at the end of placement (the stances are otherwise applied at the frame's start).
    /// </summary>
    partial void ExtrasMoveFireHold(CharacterViewer character, PlayerState state, bool own)
    {
        if (!MoveFirePoseOn || OldHopArmHoldArg || _hipAnims is null || !state.Alive || _config is not { } c) return;
        double at = MoveFireHoldAt(state, locomotion: true);
        ulong frame = Engine.GetProcessFrames();
        _mfLocoFrame[state.PlayerId] = frame;
        var t = HipOf(state.PlayerId);
        bool sprinting = MoveFireAim.HoldSprinting(state.SprintStop, EdgeOf(state.PlayerId).SprintLast, locomotion: true);
        float weight = MoveFireAim.HoldWeight(_connectedFor - at);
        if (!MoveFireAim.HoldDrawn(weight, t.HipFrame == frame, state.Aiming, sprinting)) { if (weight > 1e-3f) HopHoldLog(character, state, weight, t.HipFrame == frame ? "ready" : state.Aiming ? "aim" : "sprint"); return; }
        if (HipFamilyOf(state) is not SmContent.HipFireWeaponClass.Pistol || !MoveFire.PistolInHand(state, Loadouts.InHand(c, state))) return;
        if (character.MoveFireArmMask(left: true) is not { } mask || !_aimStances.TryGetValue(AimKeys[(int)SmContent.HipFireWeaponClass.Pistol][0], out var triple)) return;
        float pitchT = Math.Clamp(state.Pitch / AimPitchRange, -1f, 1f);
        string clip = pitchT < -0.5f && triple.Down is { } down ? down : pitchT > 0.5f && triple.Up is { } up ? up : triple.Level;
        if (!character.SetLayer(PoseSlots.FirstFree, clip, 0f, weight, additive: false, mask)) return;
        var (aim, _) = MoveFireAimWorld(state, own);
        MoveFireRequest(character, aim, weight, spine: false, tolerance: 0f, frame);
        bool first = !_mfHoldDrawn.TryGetValue(state.PlayerId, out var last) || last + 1 < frame;
        _mfHoldDrawn[state.PlayerId] = frame;
        if (first) t.ReapplyFrame = frame;
        HopHoldLog(character, state, weight, "hold");
    }

    /// <summary>
    /// The hold and the thunder hammer / daemon maul (repair round 1, B2; owner card "Keep pistol in hand (Recommended)"): the hammer stance holsters the pistol whenever it is not up, and the
    /// sim lowers it on every hop tick that does not fire, so the held arm pointed an empty hand at the aim. While the hold is live (<see cref="MoveFireAim.HoldKeepsPistol"/>) the pistol
    /// stays drawn in the raised hand. When the hold lets it go (the 2 s have run out, or a sprint took it) on a frame the locomotion drew, the hammer graph's pistol-to-hammer clip is started
    /// again (<see cref="MoveFireAim.HammerDrawAgain"/>, <c>HammerDrawPose</c>): the pistol goes to its holster at the clip's stow point and the hands take the hammer. Called in
    /// <c>SyncWeapons</c> after <c>HammerHoldsBothHands</c> and before the executions' own stow, which wins. Reads the hold reckoned this frame; never reckons it (the frame-gap rule).
    /// </summary>
    partial void ExtrasMoveFireHoldPistol(PlayerState state, ref bool stowed)
    {
        int id = state.PlayerId;
        if (!MoveFirePoseOn || OldHopArmHoldArg || !state.Alive) { _mfPistolKept.Remove(id); return; }
        ulong frame = Engine.GetProcessFrames();
        bool keeps = _mfHold.TryGetValue(id, out var hold) && MoveFireAim.HoldKeepsPistol(_connectedFor - hold.At, hold.Frame == frame, state.Slot == WeaponSlot.Pistol);
        bool keptLastFrame = _mfPistolKept.TryGetValue(id, out var kept) && kept + 1 == frame;
        if (keeps)
        {
            _mfPistolKept[id] = frame;
            stowed = false;
            // M1 (re-review): HammerDrawPose ran before this hook; a stance it began under the hold (pistol up before the hop) is held off, so the restart below is the only draw.
            if (_hammerDraw.TryGetValue(id, out var draw) && double.IsFinite(draw.Since)) _hammerDraw[id] = (true, double.NegativeInfinity);
            return;
        }
        _mfPistolKept.Remove(id);
        if (!keptLastFrame) return;
        bool stowedNow = stowed && HammerStance(state) && state.MeleeStep == 0 && state.Rush == RushPhase.None;
        bool armFree = _mfLocoFrame.TryGetValue(id, out var loco) && loco == frame && state.Reaction == ReactionKind.None && !state.Throwing && !state.Aiming && !state.Venting
                       && state.ReloadLeft <= 0f && state.SwitchLeft <= 0f && LocoOf(id).Switch is null && !(_reloads.TryGetValue(id, out var reload) && reload.Player.Shown);
        if (!MoveFireAim.HammerDrawAgain(keptLastFrame, keeps, stowedNow, armFree)) return;
        _hammerDraw[id] = (true, _connectedFor);   // HammerDrawPose plays the clip from now; HammerHoldsBothHands keeps the pistol in hand until its stow point
        stowed = false;
    }

    /// <summary>Fills the character's firing request for this frame and the pose it was made on.</summary>
    static void MoveFireRequest(CharacterViewer character, Vector3 aim, float weight, bool spine, float tolerance, ulong frame)
    {
        var r = character.MoveFireArm ??= new CharacterViewer.MoveFireArmRequest();
        r.Aim = aim; r.Weight = weight; r.Spine = spine; r.Tolerance = tolerance; r.Frame = frame; r.Key = character.MoveFirePoseKey;
    }

    /// <summary>
    /// The aim the firing arm turns to (Godot world space) and whether it is exact. Own: the ray of the shot sent this frame, else the view (the predicted record's yaw is the body's during an
    /// evade). Others: their last shot end while fresh (exact), else the aim yaw the body follows (<see cref="LocoTrack.AimYaw"/>; the record's yaw is the body's in an evade) and the pitch.
    /// </summary>
    (Vector3 Aim, bool Exact) MoveFireAimWorld(PlayerState s, bool own)
    {
        System.Numerics.Vector3 aim;
        bool exact = false;
        if (own && _client is not null)
        {
            if (_config is { } c && HipOf(s.PlayerId).ShotAt == _connectedFor && SentShotRay(_client.Predicted, c) is { } sent) { aim = sent.Direction; exact = true; }
            else { aim = Combat.AimDirection(_yaw, _pitch); exact = true; }
        }
        else
        {
            MoveFireNoteShots();
            var loco = LocoOf(s.PlayerId);
            aim = Combat.AimDirection(double.IsFinite(loco.BodyAt) ? loco.AimYaw : s.Yaw, s.Pitch);
            System.Numerics.Vector3 toEnd = default;
            bool fresh = _mfShotEnds.TryGetValue(s.PlayerId, out var last) && _connectedFor - last.At < MoveFireAim.FireWindowSeconds
                         && (toEnd = last.End - Combat.EyePosition(s, _config!)).LengthSquared() > 0.25f;
            // Review S1: after the shot's window, while the hold is up and the shooter still evades (the record's yaw is the body's there, 45 degrees off in a diagonal hop), the arm keeps
            // the direction of the hold's last shot; on the ground after the hop it follows the current aim.
            bool holdUp = _mfHold.TryGetValue(s.PlayerId, out var hold) && MoveFireAim.HoldWeight(_connectedFor - hold.At) > 1e-3f;
            switch (MoveFireAim.SeenAim(fresh, s.EvadeTicks > 0, holdUp, _mfHeldShotDir.ContainsKey(s.PlayerId)))
            {
                case MoveFireAim.SeenArmAim.ShotEnd:
                    aim = System.Numerics.Vector3.Normalize(toEnd); exact = true;
                    _mfHeldShotDir[s.PlayerId] = aim;
                    break;
                case MoveFireAim.SeenArmAim.HeldShot:
                    aim = _mfHeldShotDir[s.PlayerId];
                    break;
            }
        }
        var basis = _gameSpace?.Basis ?? Basis.Identity;
        return ((basis * new Vector3(aim.X, aim.Y, aim.Z)).Normalized(), exact);
    }

    /// <summary>
    /// After the ready posture was placed or refused, while this player fires with the weapon up under move fire: posed at once when it was not shown in the frame before, or on a shot
    /// frame within <see cref="MoveFireAim.AfterMoveSeconds"/> of a move's clip (<see cref="MoveFireAim.RaiseSnap"/>); within <see cref="MoveFireAim.AfterMoveSeconds"/> of a move's clip, a barrel more than <see cref="MoveFireAim.StanceToleranceDegrees"/> off the aim
    /// is turned back to that edge (faded out over the window's last <see cref="MoveFireAim.AfterMoveFadeSeconds"/>) (the spine for a two-handed weapon, the arm for a pistol; others only with a fresh shot end); the pose is applied once more at the end of placement on a snap,
    /// a shot frame or a new correction (<see cref="MoveFireAim.Reapply"/>). A request is dropped whenever the posture is not placed or no correction applies.
    /// </summary>
    partial void ExtrasMoveFireRaise(CharacterViewer character, PlayerState s, HipTrack t, bool entering, bool fromAim, bool placed, ulong frame, ref bool snap, ref bool reapply)
    {
        bool raise = MoveFirePoseOn && _hipAnims is not null && HipData() is not null && HipReady(s) && MoveFireWeight(s) > 1e-3f;
        bool own = s.PlayerId == _client?.PlayerId;
        bool correcting = false, fresh = false;
        double sinceMove = _connectedFor - _mfMoveAt.GetValueOrDefault(s.PlayerId, double.NegativeInfinity);
        bool afterMove = MoveFireAim.AfterMove(sinceMove);
        bool shotThisFrame = t.ShotAt == _connectedFor;   // a shot or a held charge: the reapply
        bool firedThisFrame = MoveFireAim.ShotFrame(OldPostMoveYawArg, t.ShotAt, t.RecoilAt, _connectedFor);   // batch 4: only a real shot snaps (ShotAt is renewed on every frame a charge is held)
        if (raise && placed && _config is { } c && afterMove)
        {
            var (aim, exact) = MoveFireAimWorld(s, own);
            if (own || exact)
            {
                correcting = true;
                fresh = character.MoveFireArm is not { } prior || !MoveFireAim.RequestLive(prior.Frame, frame, prior.Key, character.MoveFirePoseKey) || prior.Tolerance <= 0f;
                bool pistol = MoveFire.PistolInHand(s, Loadouts.InHand(c, s)) && HipFamilyOf(s) == SmContent.HipFireWeaponClass.Pistol;
                MoveFireRequest(character, aim, MoveFireWeight(s) * MoveFireAim.AfterMoveRamp(sinceMove, OldPostMoveYawArg), spine: !pistol, tolerance: MoveFireAim.StanceTolerance(OldPostMoveYawArg), frame);   // batch 4 review S2: faded out over the window's last 0.1 s
            }
        }
        if (!correcting) character.MoveFireArm = null;
        snap = placed && MoveFireAim.RaiseSnap(raise, OldFirstShotBlendArg, fromAim, entering, t.HipFrame, frame, firedThisFrame, afterMove);
        reapply = MoveFireAim.Reapply(placed, raise, snap, shotThisFrame, correcting && fresh);
    }

    /// <summary>
    /// Before the body heading is stepped (<c>BodyYawCore</c>, not for a planted standing body's own rule): on a real shot frame within <see cref="MoveFireAim.AfterMoveSeconds"/> of a move's
    /// clip, once the move is over and unless the body is planted, the body turns up to <see cref="MoveFireAim.BodyTakeAimMaxDegrees"/> toward the aim in that frame (<see cref="MoveFireAim.BodyFollowRate"/>; batch 4 post-roll yaw lag), so the ready posture and the arm start from a body on
    /// the aim rather than one still turning back from the roll's heading at the follow rate. Every player alike (the others' shots are seen the same way).
    /// </summary>
    partial void ExtrasMoveFireBodyFollow(PlayerState s, bool inAction, bool planted, float dt, ref float followRate)
    {
        if (!MoveFirePoseOn || !s.Alive) return;
        var t = HipOf(s.PlayerId);
        bool afterMove = MoveFireAim.AfterMove(_connectedFor - _mfMoveAt.GetValueOrDefault(s.PlayerId, double.NegativeInfinity));
        followRate = MoveFireAim.BodyFollowRate(OldPostMoveYawArg, MoveFireAim.ShotFrame(OldPostMoveYawArg, t.ShotAt, t.RecoilAt, _connectedFor), afterMove, inAction, planted, dt, followRate);
    }
}

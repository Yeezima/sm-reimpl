using System;
using System.Linq;
using Godot;
using SmContent;

namespace SmClient;

/// <summary>
/// Strafe start and stop legs (batch strafe-legs-1206 milestone L2; ours, client presentation only). The original's strafe start and stop are the idle / 8-way run cross-fade
/// (<see cref="StrafeEdges"/>); measured in L1, every start fault came from the leg correction interpolating each ankle in a straight line from the idle stance to the full stride through the
/// cross-fade, and most stop faults from the stop settle's straight steps. Here:
/// <list type="bullet">
/// <item><b>Start legs</b> (<see cref="StrafeStartFor"/>, set by the networked view for <see cref="StrafeEdges.StartWindowSeconds"/> at a strafe start): while blend layers cross-fade, the leg
/// correction applies only each blend layer's own correction (its clips' mean ankle against its own blended pose), weighted by the layer's share; the cross-fade itself is the slerp of the
/// joints, as in the original. A single layer is corrected exactly as before.</item>
/// <item><b>Start phase</b> (<see cref="SeedStrafePhase"/>, only with the <c>--strafe-start-foot</c> test aid): the new gait layer starts on the foot of the strafe's side (<see cref="StrafeEdges.StartPhase"/>).</item>
/// <item><b>Stop steps</b> (<see cref="StopSettleRequest.Strafe"/>): a stepping boot bows around the other boot (<see cref="StrafeEdges.ArcOffset"/>) and, both boots planted, the one whose straight
/// step would pass closer to the other steps first (<see cref="StrafeEdges.FirstStep"/>).</item>
/// </list>
/// <c>--old-strafe-legs</c> restores all of it (and the L1 rules). Test aids: <c>--no-strafe-start</c>, <c>--no-strafe-stop</c>.
/// </summary>
public partial class CharacterViewer
{
    // Review M6 (repair round 1): the switches that depend on --old-strafe-legs are properties, so the precedence does not rest on the order of static initialisers across partial files.
    static readonly bool NoStrafeStartArg = OS.GetCmdlineUserArgs().Contains("--no-strafe-start"), NoStrafeStopArg = OS.GetCmdlineUserArgs().Contains("--no-strafe-stop"),
        OurStrafeFadeArg = OS.GetCmdlineUserArgs().Contains("--our-strafe-fade");

    /// <summary><c>--no-strafe-start</c> (test aid): strafe starts as after L1 (no start legs, no start phase, no ready walk-on-the-spot band). On with <c>--old-strafe-legs</c>.</summary>
    public static bool NoStrafeStart => OldStrafeLegs || NoStrafeStartArg;
    /// <summary><c>--no-strafe-stop</c> (test aid): strafe stops as after L1 (straight steps, the usual step order). On with <c>--old-strafe-legs</c>.</summary>
    public static bool NoStrafeStop => OldStrafeLegs || NoStrafeStopArg;

    /// <summary>
    /// <c>--strafe-start-foot</c> (test aid, off by default): the gait of a strafe start begins on the strafe side's foot (<see cref="StrafeEdges.StartPhase"/>). Measured in L2 (48-leg start sweeps,
    /// bolter): the start window was clean with or without it (T12 / T13 0), but stops after a fixed seed had more end residuals and reach clamps in the ready run (5 legs of 16 against 1 to 2),
    /// either foot; so by default the gait takes the phase the last stop froze, as before.
    /// </summary>
    public static readonly bool StrafeStartFoot = OS.GetCmdlineUserArgs().Contains("--strafe-start-foot");
    /// <summary><c>--strafe-start-foot-flip</c> (test aid, with --strafe-start-foot): the start foot the other way round (a strafe to the left starts at the left foot's plant).</summary>
    public static readonly bool StrafeStartFootFlip = OS.GetCmdlineUserArgs().Contains("--strafe-start-foot-flip");

    /// <summary>
    /// The original's idle / run fade at every start and stop, ON BY DEFAULT since leg-fade-default-1210 (owner 2026-12-10: "Flick the switch to use the original game's fade for leg
    /// animations", card "Default for everyone"; built 2026-12-06 behind the launch switch <c>--original-strafe-fade</c>, which is still accepted and changes nothing now):
    /// the graphs' 'Idle To Nav' 0.333 s in, 'Nav to Idle' 0.333 s relaxed, 0.15 s ready, 0.1 s aim out, no stop steps (the boots slide as in SM1), the leg rules still on.
    /// <c>--our-strafe-fade</c> (launch switch) restores the planted stop steps, the start phase and the strafe start fades of strafe-legs-1206; <c>--old-strafe-legs</c> wins over both.
    /// </summary>
    public static bool OriginalStrafeFade => !OldStrafeLegs && !OurStrafeFadeArg;

    /// <summary>The graphs' idle-to-run blend ('Idle To Nav', relaxed and ready, s; original, graph-dump SM_Bolter_NAV): the start fade under <see cref="OriginalStrafeFade"/>.</summary>
    public const float OriginalStartBlend = 0.333f;

    ulong _strafeStartUntil;
    bool _strafeLegsFrame;                 // this frame's leg correction is per layer (a strafe start's cross-fade)
    readonly Vector3[] _strafeLayerCorr = new Vector3[2];
    float _strafeLayerWeight;
    readonly Vector3[] _strafeIkBefore = new Vector3[2];
    float _strafeIkWeightBefore;
    bool _seedSoft;

    /// <summary>Test aid counters: strafe start frames corrected per layer, stop steps bowed around the other boot, stop step orders the strafe rule changed.</summary>
    public static int StrafeStartFrames, StrafeArcFrames, StrafeOrderChanges;

    /// <summary>A strafe start begins: for <paramref name="seconds"/> the leg correction of a cross-fade is per layer (nothing with the rules off or for another rig).</summary>
    public void StrafeStartFor(float seconds)
    {
        if (NoStrafeStart || !(seconds > 0f)) return;
        _strafeStartUntil = Time.GetTicksMsec() + (ulong)(seconds * 1000f);
    }

    /// <summary>The next new gait layer starts at <paramref name="phase"/> (a strafe start's foot), without the run start's leg hand-off (the dead-blend snapshot keeps the legs).</summary>
    public void SeedStrafePhase(float phase)
    {
        if (NoStrafeStart || !StrafeStartFoot || !float.IsFinite(phase)) return;
        _seedPhase = StrafeStartFootFlip ? (phase + 0.5f) % 1f : phase; _seedSoft = true;
    }

    /// <summary>Clears a strafe start seed nothing used (a gait layer that was still fading out took the start).</summary>
    public void ClearStrafeSeed() { if (_seedSoft) { _seedPhase = null; _seedSoft = false; } }

    /// <summary>The seed's leg hand-off: the run start's (true) unless the seed is a strafe start's; consumes the strafe flag.</summary>
    bool SeedTakesLegs() { bool legs = !_seedSoft; _seedSoft = false; return legs; }

    /// <summary>Start of a frame's blend (from <see cref="ApplyStances"/>): whether this frame's leg correction is per layer.</summary>
    void StrafeLegsBegin(bool fold)
    {
        _strafeLegsFrame = _legRules && !NoStrafeStart && fold && !NoFeel && Time.GetTicksMsec() < _strafeStartUntil
            && StanceKey?.StartsWith("gait:", StringComparison.Ordinal) == true;   // a start: the gait is the stance fading in (a stop inside the window fades to the idle: corrected as before)
        _strafeLayerCorr[0] = _strafeLayerCorr[1] = Vector3.Zero;
        _strafeLayerWeight = _snapActive ? MathF.Max(0f, 1f - LayerFades()) : 0f;   // the dead-blend snapshot has a share and no correction
    }

    float LayerFades() { float f = 0f; foreach (var l in _layers) f += Smooth(l.Fade); return f; }

    /// <summary>Before a layer's clips are added: where the frame's target sums stand.</summary>
    void StrafeLayerBegin()
    {
        if (!_strafeLegsFrame) return;
        _strafeIkBefore[0] = _ikTarget[0]; _strafeIkBefore[1] = _ikTarget[1]; _strafeIkWeightBefore = _ikWeight;
    }

    /// <summary>
    /// After a layer's clips are added (its own sums still in the accumulators): a blend layer's correction is its clips' mean ankle less the ankle of its own blended pose (forward kinematics of
    /// the leg chain from the accumulators, the reference pose for bones no clip drives); a layer of plain stances has none. Weighted by <paramref name="fade"/>.
    /// </summary>
    void StrafeLayerEnd(float fade, bool blended)
    {
        if (!_strafeLegsFrame || _legs is null || _assets is null) return;
        _strafeLayerWeight += fade;
        float w = _ikWeight - _strafeIkWeightBefore;
        if (!blended || w <= 1e-4f) return;
        var sk = _assets.Model.Rig.Skeleton;
        for (int l = 0; l < _legs.Length && l < 2; l++)
        {
            var target = (_ikTarget[l] - _strafeIkBefore[l]) / w;
            var model = Transform3D.Identity;
            foreach (int b in _legs[l].Chain)
            {
                Vector3 pos; Quaternion rot;
                if (b < _accWeight.Length && _accWeight[b] > 0f) { pos = _accPos[b] / _accWeight[b]; rot = _accRot[b].Normalized(); }
                else
                {
                    var r = sk.ReferencePose[b];
                    pos = new Vector3(r.Translation.X, r.Translation.Y, r.Translation.Z); rot = new Quaternion(r.Rotation.X, r.Rotation.Y, r.Rotation.Z, r.Rotation.W).Normalized();
                }
                model *= new Transform3D(new Basis(rot), pos);
            }
            _strafeLayerCorr[l] += (target - model.Origin) * fade;
        }
    }

    /// <summary>A strafe start's per-layer leg correction (from <see cref="IkApply"/>): leg <paramref name="i"/>'s wanted ankle, or null when this frame is corrected the usual way.</summary>
    Vector3? StrafeWanted(int i, Vector3 ankle)
    {
        if (!_strafeLegsFrame || i > 1 || !(_strafeLayerWeight > 1e-4f)) return null;
        if (i == 0) StrafeStartFrames++;
        return ankle + _strafeLayerCorr[i] / _strafeLayerWeight;
    }

    // ---- stops ----

    bool _stopStrafe;

    /// <summary>
    /// A strafe stop settle's step order (from <see cref="BeginStopSettle"/>): both boots planted, the order whose straight steps pass the other boot at the clearance or more (<see cref="StrafeEdges.FirstStep"/>);
    /// else <paramref name="usual"/>.
    /// </summary>
    int StrafeFirstStep(int usual, bool planted0, bool planted1, Vector3 offsetSkel)
    {
        if (!_stopStrafe || !planted0 || !planted1 || _legs is null || _skeleton is null) return usual;
        Vector3 S(int i) => _skeleton.GetBoneGlobalPose(_legs[i].Foot).Origin;
        Vector3 E(int i) => _stop[i].RestSkel + offsetSkel;
        var first = StrafeEdges.FirstStep(N(S(0)), N(E(0)), N(S(1)), N(E(1)));
        if (first is not { } f || f == usual) return usual;
        StrafeOrderChanges++;
        return f;
    }

    /// <summary>A strafe stop's step bow for boot <paramref name="i"/> (skeleton space, horizontal): around the other boot where it stands (held or landed) or is drawn now; zero for nudges, releases and air moves.</summary>
    Vector3 StrafeArc(int i, Vector3 start, Vector3 end, float u, Transform3D toSkeleton)
    {
        if (!_stopStrafe || _legs is null || _skeleton is null || i > 1) return Vector3.Zero;
        ref var b = ref _stop[i];
        if (b.ToPose || !(b.Lift > 0f)) return Vector3.Zero;
        ref var o = ref _stop[1 - i];
        var other = o.State is StopBoot.Held or StopBoot.Landed ? toSkeleton * o.HoldWorld : _skeleton.GetBoneGlobalPose(_legs[1 - i].Foot).Origin;
        // A path straight through the boot goes around its front (the rig's Y). Review M4: the side is decided once per step (the first frame that needs a bow) and kept.
        if (b.ArcSide == 0f) b.ArcSide = StrafeEdges.ArcSide(N(start), N(end), N(other), System.Numerics.Vector3.UnitY);
        var arc = StrafeEdges.ArcOffset(N(start), N(end), N(other), u, System.Numerics.Vector3.UnitY, b.ArcSide);
        if (arc.LengthSquared() > 0f) StrafeArcFrames++;
        return new Vector3(arc.X, arc.Y, arc.Z);
    }

}

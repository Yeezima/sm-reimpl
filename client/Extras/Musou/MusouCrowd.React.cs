using System;
using System.Collections.Generic;
using Godot;
using SmNet.Extras.Musou;
using SmSim.Extras.Musou;

namespace SmClient;

/// <summary>
/// Ork reaction clips (owner 2026-11-17, "Use reaction clips"; <see cref="MusouOrkReactRules"/>, <see cref="MusouOrkReactClips"/>): a skinned Ork's hit reaction is the Boy rig's own additive flinch clip,
/// chosen by the hit's direction and laid on the upper body, in place of the procedural flinch of 2026-11-13. Facing, path, feet and attack phase are the Ork's clip's.
/// Since lead 43's item 7 (owner 2026-12-01, "Build all five"; <see cref="MusouOrkReactPlayback"/>): the clip is chosen ONCE per hit by the side it came from (never a clip leaning the other way laid
/// backwards; no clip fits: the procedural lean for that direction), played from its start over its length with the original's 0.167 s blend in and out, the arms at a quarter so the wind-up and its
/// telegraph stay the attack's, and re-triggered only after the original's window (0.667 of the clip); hits inside it add a small procedural pulse. <c>--musou-old-ork-react-clip</c> (or the whole
/// <c>--musou-old-ork-react</c>) restores the peak pose picked every frame on the kick track; <c>--musou-procedural-flinch</c> restores the procedural flinch.
/// </summary>
public partial class MusouCrowd
{
    /// <summary>Test aid and switch (<c>--musou-procedural-flinch</c>): the procedural flinch of 2026-11-13 (torso, pelvis, knees, feet planted) instead of the rig's reaction clips.</summary>
    public static bool ProceduralFlinch { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--musou-procedural-flinch") >= 0;

    /// <summary>Item 7 restore switch (<c>--musou-old-ork-react</c>): every part of the reaction as before 2026-12-01 (the clip's peak pose picked every frame, the Stagger's fixed heavy clip, the far tier's root shift).</summary>
    public static bool OldOrkReact { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--musou-old-ork-react") >= 0;
    /// <summary>Item 7, P1 to P3 alone (<c>--musou-old-ork-react-clip</c>): the peak pose picked every frame on the kick track (negative weights, no window), as before.</summary>
    public static bool OldOrkReactClip => OldOrkReact || OldOrkReactClipArg;
    static readonly bool OldOrkReactClipArg = Array.IndexOf(OS.GetCmdlineUserArgs(), "--musou-old-ork-react-clip") >= 0;
    /// <summary>Whether the reaction of item 7 plays (the clip from its start, chosen once, the window): neither restore switch nor the procedural flinch.</summary>
    static bool NewReact => !OldOrkReactClip && !ProceduralFlinch;

    readonly Dictionary<MusouLooks.Look, MusouOrkReactClips?> _react = new();
    public static readonly bool LogReact = Array.IndexOf(OS.GetCmdlineUserArgs(), "--log-musou-react") >= 0;

    /// <summary>Item 7: per id, the reaction in play (<see cref="MusouOrkReaction"/>).</summary>
    readonly Dictionary<int, MusouOrkReaction> _reaction = new();
    readonly List<int> _reactionOver = new(), _reactionIds = new();
    /// <summary>Per id, the last hit's own direction away from it (game frame, before the variety's turn) and when it came (<see cref="_clock"/>): the side a Stagger is drawn from (review m2).</summary>
    readonly Dictionary<int, (System.Numerics.Vector2 Away, float At, bool Staggers)> _lastHit = new();
    /// <summary>The smallest drawn kick of an Ork whose reaction is in play (reference sizes): it marks the Ork for the clip tier from the frame after the hit until the clip has blended out, so it is promoted before its first posed frame and goes back to baked only once the clip is gone (P5).</summary>
    const float ReactionMark = 1e-3f;

    /// <summary>Records a hit's own direction and whether it may stagger (the client's reading: a heavy or charged melee blow, or a blast; a shot never does), before the crowd's own flinch gates:
    /// the Stagger reads it (review 3 L3). A staggering note younger than the Stagger is not replaced by a non-staggering one (<see cref="MusouOrkReactPlayback.ReplacesHit"/>; review 4 Medium 1, Low 2).</summary>
    void NoteHit(int id, System.Numerics.Vector2 away, bool staggers)
    {
        if (away.LengthSquared() < 1e-8f) return;
        bool has = _lastHit.TryGetValue(id, out var kept);
        if (MusouOrkReactPlayback.ReplacesHit(has, kept.At, kept.Staggers, staggers, _clock)) _lastHit[id] = (away, _clock, staggers);
    }

    /// <summary>A hit on <paramref name="id"/> for the reaction of item 7: this Ork's own variety (size, side flinchers; the start delay only for a blast) and the clip's window.</summary>
    void React(int id, System.Numerics.Vector2 away, float size, bool head, bool blast)
    {
        _reaction.TryGetValue(id, out var r);
        float delay = 0f;
        if (!NoOrkVariety)
        {
            var v = MusouOrkVariety.Flinch(id);
            away = MusouOrkVariety.FlinchDirection(v, away);
            size = Math.Min(MusouOrkFlinchRules.MaxStrength, size * v.Strength);
            if (blast) delay = Math.Min(MusouOrkReactPlayback.BlastDelayMax, v.Delay);
        }
        r.Hit(away, size, delay, head);
        _reaction[id] = r;
        Kicks++;
    }

    /// <summary>The kick drawn for a shown Ork whose reaction is in play (game frame: away from the hit, its length the size times the clip's blend, never under <see cref="ReactionMark"/>); picks the clip on the first frame after the hit, in the Ork's own frame. False: none in play.</summary>
    bool ReactionKick(in MusouShown e, out Vector3 kick)
    {
        kick = Vector3.Zero;
        if (!_reaction.TryGetValue(e.Id, out var r) || !r.Active) return false;
        if (r.Clip == MusouOrkReaction.Unpicked)
        {
            var local = new Basis(new Vector3(0, 0, 1), e.Yaw).Inverse() * new Vector3(r.Away.X, r.Away.Y, 0f);
            var look = _looks.For(e.Type);
            var own = look is null ? null : OwnReactOf(look, e.Type);   // P3: the Nob's own rig's flinches
            var set = own ?? (look is null ? null : ReactOf(look));
            float weight = 0f;
            int clip = set is null ? -1 : set.Choose(new System.Numerics.Vector2(local.X, local.Y), r.Size, r.Head, NoOrkVariety ? 0 : e.Id, out weight);
            if (clip >= 0) r.Choose(clip, set!.LengthOf(clip), weight, set.WindowOf(clip), own is not null ? (byte)1 : (byte)0);
            else r.Choose(-1, 0f, 0f, MusouOrkReactPlayback.RetriggerShare);
            _reaction[e.Id] = r;
            if (LogReact) GD.Print($"MUSOU REACT pick {e.Id} {e.Type}: away ({local.X:F2},{local.Y:F2}) size {r.Size:F2} {(clip >= 0 ? $"{set!.NameOf(clip)} w {r.Weight:F2} len {r.Length:F2} window {r.Window:F2}" : "procedural lean")}");
        }
        var lean = r.Lean;   // eased across a restart: no drop to zero, no flip of side in one frame (review M2, m3)
        if (lean.LengthSquared() < ReactionMark * ReactionMark) lean = r.Away * ReactionMark;
        kick = new Vector3(lean.X, lean.Y, 0f);
        return true;
    }

    void StepReactions(float delta)
    {
        _reactionOver.Clear();
        _reactionIds.Clear();
        foreach (var id in _reaction.Keys) _reactionIds.Add(id);
        foreach (var id in _reactionIds)
        {
            var r = _reaction[id];
            if (!r.Step(delta) || !_seen.Contains(id)) _reactionOver.Add(id); else _reaction[id] = r;
        }
        foreach (var id in _reactionOver) _reaction.Remove(id);
    }

    protected override void PoseFlinch(Skinned s, in Item it, Vector3 kick)
    {
        if (StaggerHolds(it.Key)) return;   // P4: the Stagger draws its own reaction
        if (NewReact) { if (it.Key > 0 && _reaction.TryGetValue(it.Key, out var r)) PoseReaction(s, it, r); return; }   // the frame its reaction ended: nothing (never the old pose)
        if (!ProceduralFlinch && ReactOf(s) is { } set)
        {
            set.Apply(s.Skeleton, kick, NoOrkVariety ? 0 : it.Key, s.Look.Scale);
            return;
        }
        base.PoseFlinch(s, it, kick);
    }

    /// <summary>Item 7: the reaction in play laid over the Ork's pose: the leaving clip fading out, the clip from its start (or the procedural lean when none fits), then the pulse of the hits inside the window.</summary>
    void PoseReaction(Skinned s, in Item it, in MusouOrkReaction r)
    {
        var set = SetOf(s.Look, r.Set);
        if (r.FromClip >= 0 && SetOf(s.Look, r.FromSet) is { } from) from.Play(s.Skeleton, r.FromClip, r.FromAge, r.FromWeightNow);
        if (set is not null && r.Clip >= 0) set.Play(s.Skeleton, r.Clip, r.ClipAge, r.WeightNow);
        var lean = r.ProceduralLean;   // the procedural part only: fades out under a clip that took over, never doubles a leaving clip (review 2 M2)
        if (lean.LengthSquared() > 1e-6f)
        {
            var local = new Basis(new Vector3(0, 0, 1), it.Yaw).Inverse() * new Vector3(lean.X, lean.Y, 0f);   // game frame to the Ork's own, as CrowdView turns the kick (review 3 High 1)
            MusouOrkFlinchPose.Apply(s.Skeleton, s.FlinchBones!, local, s.Look.Scale);
        }
        if (r.Pulse.Value.LengthSquared() > 1e-6f)
        {
            var p = new Basis(new Vector3(0, 0, 1), it.Yaw).Inverse() * new Vector3(r.Pulse.Value.X, r.Pulse.Value.Y, 0f);
            MusouOrkFlinchPose.ApplySpine(s.Skeleton, s.FlinchBones!, p);   // spine only: no pelvis shift, no leg solve
        }
    }

    /// <summary>The look's measured reaction clips (built the first time one of its Orks flinches near; null: the rig has none, the procedural flinch stays).</summary>
    MusouOrkReactClips? ReactOf(Skinned s) => ReactOf(s.Look);

    /// <summary>Item 7, P3 (<c>--musou-ork-react-nob-boy-clips</c>): the Nob takes the Boy rig's flinches, as before, instead of its own rig's.</summary>
    public static bool NobBoyClips { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--musou-ork-react-nob-boy-clips") >= 0;
    readonly Dictionary<MusouLooks.Look, MusouOrkReactClips?> _reactOwn = new();

    /// <summary>The set a reaction's clip index belongs to (<see cref="MusouOrkReaction.Set"/>: 0 the Boy rig's, 1 the kind's own).</summary>
    MusouOrkReactClips? SetOf(MusouLooks.Look look, byte set) => set == 1 ? _reactOwn.GetValueOrDefault(look) : ReactOf(look);

    /// <summary>
    /// The kind's own rig's flinches, for a Nob (and the boss Nob on its body): the co-op Nob rig's two-handed flinches bound to the Boy rig by bone name (<see cref="MusouLooks.NobRigAnimation"/>), measured
    /// on the look's scratch skeleton like the Boy's. Null: not a Nob, the switch, the rig not read yet (the Boy's flinches meanwhile), or not to be had (the Boy's for good).
    /// </summary>
    MusouOrkReactClips? OwnReactOf(MusouLooks.Look look, MusouEnemyType type)
    {
        if (NobBoyClips || type is not (MusouEnemyType.Nob or MusouEnemyType.BossNob) || look.Clips[MusouLooks.Run]?.Name.Contains("2HR", StringComparison.OrdinalIgnoreCase) == true) return null;
        if (_reactOwn.TryGetValue(look, out var known)) return known;
        if (!_looks.NobRigReady) return null;
        MusouOrkReactClips? set = null;
        var scratch = BuildScratch(look);
        try
        {
            var names = look.Assets.Model.Rig.Skeleton.BoneNames;
            if (MusouOrkFlinchPose.Resolve(scratch.Skeleton) is { } bones && look.Clips[MusouLooks.Idle] is { } idle)
                set = MusouOrkReactClips.Build(look, scratch.Skeleton, bones, () => Pose(scratch, idle, 0f), look.Scale, n => _looks.NobRigAnimation(n, names), MusouLooks.NobMeleeFlinches);
        }
        catch (Exception ex) { GD.PushWarning($"musou Nob react clips {look.Name}: {ex.Message}"); }
        finally { scratch.Root.Free(); }
        _reactOwn[look] = set;
        if (LogReact)
        {
            if (set is null) GD.Print($"MUSOU REACT {look.Name}: the Nob rig's flinches not to be had (the Boy's)");
            else for (int i = 0; i < set.Count; i++) { var (name, dir, len) = set.Describe(i); GD.Print($"MUSOU REACT   own {name}: leans ({dir.X:F2}, {dir.Y:F2}), head travel {len:F3} at weight 1, {set.LengthOf(i):F3} s, window {set.WindowOf(i):F2}"); }
        }
        return set;
    }

    /// <summary>The look's measured reaction clips, built once per look on a bone-only skeleton of its rig (null: the rig has no clips or not the Boy rig's bones; the procedural flinch stays).</summary>
    MusouOrkReactClips? ReactOf(MusouLooks.Look look)
    {
        if (_react.TryGetValue(look, out var known)) return known;
        MusouOrkReactClips? set = null;
        var scratch = BuildScratch(look);   // a bone-only skeleton of the rig to measure on (no meshes; in the tree hidden for a moment)
        try
        {
            if (MusouOrkFlinchPose.Resolve(scratch.Skeleton) is { } bones && look.Clips[MusouLooks.Idle] is { } idle)
            {
                set = MusouOrkReactClips.Build(look, scratch.Skeleton, bones, () => Pose(scratch, idle, 0f), look.Scale);
            }
        }
        catch (Exception ex) { GD.PushWarning($"musou react clips {look.Name}: {ex.Message}"); }
        finally { scratch.Root.Free(); }
        _react[look] = set;
        if (LogReact)
        {
            MusouOrkReactClips.Measure = true;
            if (set is null) GD.Print($"MUSOU REACT {look.Name}: no reaction clips (procedural flinch)");
            else
            {
                GD.Print($"MUSOU REACT {look.Name}: {set.Count} clips, procedural head travel at size 1 {set.ReferenceLength:F3} (skeleton units)");
                for (int i = 0; i < set.Count; i++) { var (name, dir, len) = set.Describe(i); GD.Print($"MUSOU REACT   {name}: leans ({dir.X:F2}, {dir.Y:F2}), head travel {len:F3} at weight 1, {set.LengthOf(i):F3} s"); }
            }
        }
        return set;
    }

    /// <summary>A skeleton of the look's rig with no meshes: what the clips are measured on.</summary>
    Skinned BuildScratch(MusouLooks.Look look)
    {
        var skeleton = look.Assets.Model.Rig.Skeleton;
        var sk = new Skeleton3D();
        var rest = new Transform3D[skeleton.BoneNames.Count];
        for (int i = 0; i < rest.Length; i++)
        {
            sk.AddBone(skeleton.BoneNames[i]);
            if (skeleton.Parents[i] >= 0) sk.SetBoneParent(i, skeleton.Parents[i]);
            rest[i] = MarineAssets.ToGodot(skeleton.ReferencePose[i]);
            sk.SetBoneRest(i, rest[i]);
        }
        sk.ResetBonePoses();
        var root = new Node3D { Visible = false };   // a Skeleton3D computes its global poses only inside the tree (seen: off it every measure read zero)
        root.AddChild(sk);
        AddChild(root);
        return new Skinned { Root = root, Skeleton = sk, Look = look, Rest = rest };
    }

    /// <summary>Pre-warm (owner 2026-11-17, the nearest 100 play the clips): once a Boy or Shoota look is baked, one hidden skinned member a frame per look is built into the pool, up to half of the clip tier for each, and the look's reaction clips are measured with the first, so a promotion mid-fight builds nothing. <c>--musou-no-prewarm</c> leaves it off.</summary>
    bool _warm, _nobRigStarted;   // every pre-warm target reached (or the pool's ceiling): nothing more to do
    static readonly MusouEnemyType[] WarmTypes = [MusouEnemyType.Boy, MusouEnemyType.ShootaBoy];
    void WarmPool()
    {
        if (!_nobRigStarted && NewReact && !NobBoyClips && _looks.For(MusouEnemyType.Nob) is not null) { _nobRigStarted = true; _ = _looks.NobRigReady; }   // P3: start reading the Nob rig before the first Nob is hit
        if (_warm) return;
        int target = ClipCountValue / 2;
        if (NoPrewarm || ProceduralFlinch || NoOrkFlinch || target <= 0) { _warm = true; return; }
        bool waiting = false;
        foreach (var type in WarmTypes)
        {
            if (_looks.For(type) is not { } look || look.Vat?.Mesh is null) { waiting |= !BakeFailedOf(type); continue; }
            var s = Prewarm(look, target);
            if (s is null) continue;
            waiting = true;
            if (!_react.ContainsKey(look)) { s.FlinchBones = MusouOrkFlinchPose.Resolve(s.Skeleton); s.FlinchResolved = true; if (s.FlinchBones is not null) ReactOf(s); }
        }
        if (!waiting) _warm = true;
    }
    bool BakeFailedOf(MusouEnemyType type) => _looks.For(type) is { BakeFailed: true };
    public static bool NoPrewarm { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--musou-no-prewarm") >= 0;
}

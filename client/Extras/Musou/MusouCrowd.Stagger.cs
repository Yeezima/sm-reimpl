using System;
using System.Collections.Generic;
using Godot;
using SmFormats.Havok;
using SmNet.Extras.Musou;
using SmSim.Extras.Musou;

namespace SmClient;

/// <summary>
/// Item 7, P4 (lead 43, owner 2026-12-01 "Build all five"): the simulation's hitstun (<see cref="MusouEnemyState.Stagger"/>, 0.6 s) drawn on a skinned Boy-rig Ork by a light full-body reaction
/// chosen by the side the hit came from (<see cref="MusouOrkReactPlayback.StaggerClip"/>), its root's turn locked to the run's so the body keeps the Ork's facing, blended in from the pose drawn before
/// and out into the pose after over <see cref="MusouOrkReactPlayback.StaggerBlendSeconds"/>. Before it, every kind in every direction played one heavy front-left clip cut at 0.6 s whose pelvis snapped
/// 80 degrees in and 173 degrees out in single frames. The simulation's Stagger, its 0.6 s and its knockback are untouched. A staggered Ork among the nearest is drawn skinned (the reaction mark);
/// the baked far tier keeps its baked clip. A rig without the Boy rig's <c>Lt_</c> clips keeps the old clip. <c>--musou-old-ork-stagger</c> (or <c>--musou-old-ork-react</c>) restores the old.
/// </summary>
public partial class MusouCrowd
{
    /// <summary>Item 7, P4 alone (<c>--musou-old-ork-stagger</c>): the fixed heavy clip for every Stagger, as before.</summary>
    public static bool OldOrkStagger => OldOrkReact || OldOrkStaggerArg;
    static readonly bool OldOrkStaggerArg = Array.IndexOf(OS.GetCmdlineUserArgs(), "--musou-old-ork-stagger") >= 0;

    sealed class StaggerDraw
    {
        public required HavokBoundAnimation Clip;
        public required string Name;
        public float Age, Exit = -1f, Used;   // Age: crowd-clock seconds since it (re)started (the sample time and the blend's); Exit: seconds since the Stagger ended (-1 while in it); Used: the last hit report taken into account
        public bool Snap = true, Seen;         // Snap: capture the drawn pose at the next pose (the blend's start)
        public Vector3[]? FromPosition;
        public Quaternion[]? FromRotation;
    }
    readonly Dictionary<int, StaggerDraw> _staggers = new();
    readonly List<int> _staggerOver = new();
    readonly Dictionary<MusouLooks.Look, Basis> _runRoot = new();
    Transform3D[] _staggerPose = [];

    /// <summary>Whether the Stagger draws this member's reaction itself (the additive flinch is not laid): in the Stagger, or blending out of it with no new hit.</summary>
    bool StaggerHolds(int key) => _staggers.Count > 0 && _staggers.TryGetValue(key, out var st) && (st.Exit < 0f || !_reaction.ContainsKey(key) && !_kick.ContainsKey(key));

    /// <summary>The Stagger's bookkeeping for a shown Ork (its drawn clip <paramref name="clip"/>): starts, keeps or ends its record, and marks it for the clip tier while it plays.</summary>
    void StaggerFrame(in MusouShown e, int clip, float distance, ref Vector3 kick)
    {
        if (OldOrkStagger) return;
        _staggers.TryGetValue(e.Id, out var st);
        if (e.State == MusouEnemyState.Stagger && clip == MusouLooks.Stagger)
        {
            if (st is null || st.Exit >= 0f)
            {
                if (_looks.For(e.Type) is not { } look || StaggerClipOf(look, e) is not { } chosen) return;   // not the Boy rig: the old clip
                st = new StaggerDraw { Clip = chosen.Clip, Name = chosen.Name, Used = _clock };
                _staggers[e.Id] = st;
                if (LogReact) GD.Print($"MUSOU STAGGER {e.Id} {e.Type}: {st.Name}");
            }
            else if (_lastHit.TryGetValue(e.Id, out var last) && last.At > st.Used)
            {
                var what = MusouOrkReactPlayback.StaggerHit(last.At, last.Staggers, st.Used, st.Age, _clock);   // review 3 M2: the pure rule
                st.Used = last.At;
                if (what == MusouStaggerHit.Swap)
                {
                    // the blow's own report, come just after the Stagger: its side decides while the blend has barely begun (review 2 L4)
                    if (_looks.For(e.Type) is { } look && StaggerClipOf(look, e) is { } again && again.Name != st.Name) { st.Clip = again.Clip; st.Name = again.Name; }
                }
                else if (what == MusouStaggerHit.Restart)
                {
                    // a staggering blow inside the Stagger (the simulation restarts its 0.6 s): blend again from the pose drawn now, from the new blow's side (review M1; review 2 M1: from the hit report)
                    st.Snap = true; st.Age = 0f;
                    if (_looks.For(e.Type) is { } look && StaggerClipOf(look, e) is { } again) { st.Clip = again.Clip; st.Name = again.Name; }
                    if (LogReact) GD.Print($"MUSOU STAGGER {e.Id} {e.Type}: again, {st.Name}");
                }
            }
            _reaction.Remove(e.Id);   // the Stagger is the reaction: no additive flinch on top, none left over after it
            st.Seen = true;
        }
        else if (st is not null)
        {
            if (st.Exit < 0f) { st.Exit = 0f; st.Snap = true; }
            st.Seen = true;
        }
        else return;
        if (MusouOrkFlinchRules.DistanceScale(distance) > 0f && kick.LengthSquared() < ReactionMark * ReactionMark) kick = new Vector3(0f, -ReactionMark, 0f);   // drawn skinned among the nearest, posed every frame
    }

    /// <summary>The light reaction for this Ork's Stagger by the side of the last hit on it (in front when none is known), or null when its rig lacks it.</summary>
    (HavokBoundAnimation Clip, string Name)? StaggerClipOf(MusouLooks.Look look, in MusouShown e)
    {
        var away = System.Numerics.Vector2.Zero;
        if (_lastHit.TryGetValue(e.Id, out var last) && _clock - last.At <= MusouOrkReactPlayback.LastHitSeconds) away = last.Away;   // the last blow's own side (not an earlier reaction's, not the variety's turn)
        else if (_kick.TryGetValue(e.Id, out var t)) away = t.Current();
        var local = away.LengthSquared() > 1e-8f ? new Basis(new Vector3(0, 0, 1), e.Yaw).Inverse() * new Vector3(away.X, away.Y, 0f) : new Vector3(0f, -1f, 0f);
        string name = MusouOrkReactPlayback.StaggerClip(new System.Numerics.Vector2(local.X, local.Y), NoOrkVariety ? 0 : e.Id);
        return look.Assets.Animation(name) is { } clip ? (clip, name) : null;
    }

    void StepStaggers(float delta)
    {
        _staggerOver.Clear();
        foreach (var (id, st) in _staggers)
        {
            st.Age += delta;
            if (st.Exit >= 0f) st.Exit += delta;
            if (!st.Seen || st.Exit >= MusouOrkReactPlayback.StaggerBlendSeconds) _staggerOver.Add(id);
            st.Seen = false;
        }
        foreach (var id in _staggerOver) _staggers.Remove(id);
    }

    /// <summary>Warfront crowd perf C1 (revival 2026-12-08): an Ork whose Stagger draws its pose (in it or blending out of it) is posed every time it is due; the rest take the base clip-only pose (the same test as <see cref="PoseSkinned"/>).</summary>
    protected override bool ClipOnlyPose(in Item it) => it.Key <= 0 || _staggers.Count == 0 || !_staggers.ContainsKey(it.Key);

    protected override void PoseSkinned(Skinned s, in Item it)
    {
        if (it.Key <= 0 || _staggers.Count == 0 || !_staggers.TryGetValue(it.Key, out var st)) { base.PoseSkinned(s, it); return; }
        if (st.Snap)
        {
            st.Snap = false;
            if (s.Fresh) st.FromPosition = null;   // a skeleton just taken holds no pose of this Ork's: no blend
            else CapturePose(s, ref st.FromPosition, ref st.FromRotation);
        }
        if (st.Exit < 0f)
        {
            if (_staggerPose.Length != s.Rest.Length) _staggerPose = new Transform3D[s.Rest.Length];
            SampleLocal(s, st.Clip, MathF.Min(st.Age, st.Clip.Animation.Duration), _staggerPose);   // the crowd's own clock: smooth between snapshots (review 2 M1)
            _staggerPose[0] = new Transform3D(RunRoot(s), _staggerPose[0].Origin);   // the root's turn locked: the body keeps the Ork's facing
            float w = st.FromPosition is null ? 1f : Smooth(st.Age / MusouOrkReactPlayback.StaggerBlendSeconds);
            SetPose(s, _staggerPose, st.FromPosition, st.FromRotation, w);
            return;
        }
        base.PoseSkinned(s, it);
        if (st.FromPosition is not null && st.FromRotation is not null) BlendFrom(s, st.FromPosition, st.FromRotation, Smooth(st.Exit / MusouOrkReactPlayback.StaggerBlendSeconds));
    }

    static float Smooth(float u) { u = Math.Clamp(u, 0f, 1f); return u * u * (3f - 2f * u); }

    /// <summary>The root's local turn at the start of the look's run (the rest's when it has none): what a staggered Ork's root is held at.</summary>
    Basis RunRoot(Skinned s)
    {
        if (_runRoot.TryGetValue(s.Look, out var known)) return known;
        var basis = s.Rest[0].Basis;
        if (s.Look.Clips[MusouLooks.Run] is { } run)
        {
            var pose = new Transform3D[s.Rest.Length];
            SampleLocal(s, run, 0f, pose);
            basis = pose[0].Basis;
        }
        _runRoot[s.Look] = basis;
        return basis;
    }
}

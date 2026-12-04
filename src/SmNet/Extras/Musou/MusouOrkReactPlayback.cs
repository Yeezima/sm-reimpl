using System;
using System.Numerics;

namespace SmNet.Extras.Musou;

/// <summary>
/// Warfront and Musou Ork hit reactions, played as the original plays them (lead 43 player-feel item 7, owner 2026-12-01 "Build all five", P1 to P5). Client presentation only: no simulation,
/// wire, protocol, hash or server change, and Classic PvP never reaches it. The rig's additive flinch is chosen once per hit by the side the hit came from (never a clip leaning the other way laid
/// backwards), played from its start over its whole length with a blend in and out, and a new hit restarts it only once the clip has passed its re-trigger window; earlier hits add a small
/// procedural pulse instead. The blend, the windows and the slot-by-side choice are the original's (supported by evidence: SM1 graph <c>BOY_IMPORT_FLINCHES</c> /
/// <c>NOB_MELEE_IMPORT_FLINCHES</c>, our reading); every other number here is ours (kind: ours; confidence: low until a playtest). <c>--musou-old-ork-react</c> restores the reaction of 2026-11-17
/// (one peak pose per clip, picked every frame on the kick track).
/// </summary>
public static class MusouOrkReactPlayback
{
    /// <summary>The blend in at a clip's start and out at its end (s): the original graph's 0.167 s (supported by evidence: SM1 graph BOY_IMPORT_FLINCHES / NOB_MELEE_IMPORT_FLINCHES, our reading).</summary>
    public const float BlendSeconds = 0.167f;
    /// <summary>The share of a Boy flinch after which a new hit restarts it (the graph's <c>BRANCH_Flinch_React</c> window): 0.667, the headshot 0.37 (supported by evidence: SM1 graph BOY_IMPORT_FLINCHES, our reading).</summary>
    public const float RetriggerShare = 0.667f, HeadshotRetriggerShare = 0.37f;
    /// <summary>The Nob rig's windows: 0.4 of a light flinch, 0.52 of a big one (supported by evidence: SM1 graph NOB_MELEE_IMPORT_FLINCHES, our reading). Used only when the Nob's own clips play.</summary>
    public const float NobLightRetriggerShare = 0.4f, NobBigRetriggerShare = 0.52f;
    /// <summary>The flinch size (reference sizes, after the Nob's 0.5 size scale) from which a Nob takes its rig's big flinch instead of the light one: a strength of 1.5 and up (stalker, melta, lascannon, autocannon, heavy melee, close blasts; ours).</summary>
    public const float NobBigSize = 0.75f;
    /// <summary>The share of the strongest clips' head travel a flinch of size 1 is laid at (ours: 1 was a 41-degree chest twist and a 0.8 m hand swing on a light shot, measured 2026-11-29).</summary>
    public const float TravelShare = 0.65f;
    /// <summary>The most a clip is laid at (times its authored size; ours, well below the old 2.2 that twisted the chest 135 degrees on a heavy blow; 1.5 still turned it 71 degrees on the trace).</summary>
    public const float WeightMax = 1.2f;
    /// <summary>A clip too weak to read: even at <see cref="WeightMax"/> its head travels under this share of the procedural flinch's at size 1 (ours). Its direction falls to the next clip or the procedural lean.</summary>
    public const float MinTravelShare = 0.4f;

    /// <summary>Whether a clip whose head travels <paramref name="clipMetres"/> at weight 1 can carry a flinch (<see cref="MinTravelShare"/> of <paramref name="referenceMetres"/> at <see cref="WeightMax"/>).</summary>
    public static bool Strong(float clipMetres, float referenceMetres) => clipMetres * WeightMax >= MinTravelShare * referenceMetres;
    /// <summary>How well a clip's own head lean must fit the direction away from the hit (cosine, about 60 degrees) to be taken; none that fits: the procedural lean for that direction (ours).</summary>
    public const float MinFit = 0.5f;
    /// <summary>The arms' share of the clip (the shoulders and everything below them), as the original's headshot mask lays the shoulders at 0.25: the wind-up arm and its telegraph stay the attack's (supported by evidence for the 0.25: SM1 graph BOY_IMPORT_FLINCHES headshot mask, our reading; using it for every flinch is ours).</summary>
    public const float ArmShare = 0.25f;
    /// <summary>A hit inside the window: a procedural pulse at this share of the hit's size (ours).</summary>
    public const float PulseShare = 0.3f;
    /// <summary>The pulse follows its target with this time constant and the target fades with this one (s; ours): a burst reads as small pulses on the held reaction, two attackers do not shake it.</summary>
    public const float PulseFollow = 0.08f, PulseDecay = 0.15f;
    /// <summary>The longest a flinch is held off by the Ork's own start delay (<see cref="MusouOrkVariety.DelayMax"/>): only for a blast, which strikes a wave at one instant (ours; single hits start at once).</summary>
    public const float BlastDelayMax = MusouOrkVariety.DelayMax;

    /// <summary>The share of the clip laid at <paramref name="age"/> seconds into a clip <paramref name="length"/> long: smooth in over <see cref="BlendSeconds"/>, full, smooth out over the last <see cref="BlendSeconds"/>; never below 0 or above 1.</summary>
    public static float Blend(float age, float length)
    {
        if (!(age > 0f) || !(length > 0f) || age >= length) return 0f;
        float b = MathF.Min(BlendSeconds, length * 0.5f);
        float u = MathF.Min(1f, MathF.Min(age / b, (length - age) / b));
        return u * u * (3f - 2f * u);
    }

    /// <summary>Whether a hit <paramref name="age"/> seconds into a clip <paramref name="length"/> long with re-trigger window <paramref name="window"/> (a share) restarts it.</summary>
    public static bool CanRetrigger(float age, float length, float window) => !(length > 0f) || age >= window * length;

    /// <summary>
    /// The clip a hit takes: the one whose head lean (<paramref name="clipDirections"/>, unit, the Ork's frame) fits <paramref name="away"/> (the unit direction away from the hit) best, among those
    /// that fit at least <see cref="MinFit"/>; <paramref name="eligible"/> leaves clips out (null: all). Among the clips within <see cref="MusouOrkReactRules.PickSpread"/> of the best the Ork's id picks.
    /// Never a clip leaning the other way. -1: none fits (the caller lays the procedural lean).
    /// </summary>
    public static int Pick(Vector2 away, ReadOnlySpan<Vector2> clipDirections, int id, Func<int, bool>? eligible = null)
    {
        if (away.LengthSquared() < 1e-8f) return -1;
        var d = Vector2.Normalize(away);
        int best = -1; float bestFit = MinFit - 1e-6f;
        for (int i = 0; i < clipDirections.Length; i++)
        {
            if (clipDirections[i].LengthSquared() < 1e-8f || eligible is not null && !eligible(i)) continue;
            float fit = Vector2.Dot(d, clipDirections[i]);
            if (fit > bestFit) { bestFit = fit; best = i; }
        }
        if (best < 0) return -1;
        int near = 0;
        float floor = MathF.Max(MinFit, bestFit - MusouOrkReactRules.PickSpread);
        for (int i = 0; i < clipDirections.Length; i++)
            if (Fits(clipDirections, i, d, floor, eligible)) near++;
        int nth = Math.Min(near - 1, (int)(MusouOrkVariety.Roll(id, 42) * near));
        for (int i = 0, seen = 0; i < clipDirections.Length; i++)
            if (Fits(clipDirections, i, d, floor, eligible) && seen++ == nth) return i;
        return best;

        static bool Fits(ReadOnlySpan<Vector2> dirs, int i, Vector2 d, float floor, Func<int, bool>? eligible) =>
            dirs[i].LengthSquared() >= 1e-8f && (eligible is null || eligible(i)) && Vector2.Dot(d, dirs[i]) >= floor;
    }

    /// <summary>The weight a clip is laid at for a flinch of <paramref name="size"/> reference sizes: its head travels <see cref="TravelShare"/> of <paramref name="referenceMetres"/> per size; never negative, never past <see cref="WeightMax"/>.</summary>
    public static float Weight(float size, float referenceMetres, float clipMetres)
    {
        if (!(size > 0f) || !(referenceMetres > 0f) || !(clipMetres > 1e-6f)) return 0f;
        return MathF.Min(WeightMax, size * TravelShare * referenceMetres / clipMetres);
    }

    /// <summary>
    /// Each bone's share of the clip (the arm mask): 1 on the spine chain (<paramref name="spine1"/> to <paramref name="spine3"/>) and on the neck and everything under it, <paramref name="armShare"/>
    /// on the rest of the upper body (the shoulders, arms and hands), 0 outside the upper body (the root, pelvis and legs). <paramref name="parents"/>: each bone's parent (-1 for a root).
    /// </summary>
    public static float[] MaskWeights(ReadOnlySpan<int> parents, int spine1, int spine2, int spine3, int neck, float armShare = ArmShare)
    {
        var w = new float[parents.Length];
        for (int b = 0; b < parents.Length; b++)
        {
            bool upper = false, head = false;
            for (int a = b, guard = 0; a >= 0 && guard < parents.Length; a = parents[a], guard++)
            {
                if (a == neck) head = true;
                if (a == spine1) { upper = true; break; }
            }
            if (!upper) continue;
            w[b] = b == spine1 || b == spine2 || b == spine3 || head ? 1f : armShare;
        }
        return w;
    }

    /// <summary>
    /// The sim's hitstun (<c>Stagger</c>) drawn by a light full-body reaction of the Boy rig (P4): front or back by the side the hit came from (<paramref name="away"/> in the Ork's frame, +Y its
    /// facing: pushed back means struck in front), left or right by the side struck (pushed right means struck on the left; our reading of the clip names), high or low by the Ork's id.
    /// </summary>
    public static string StaggerClip(Vector2 away, int id)
    {
        string side = away.Y <= 0.25f ? "Front" : "Back";   // a hit from the side reads as the front reaction
        string height = MusouOrkVariety.Roll(id, 43) < 0.5f ? "Hi" : "Low";
        string hand = away.X > 0f ? "L" : "R";
        return $"BOY_1HM_REC_Lt_{side}_{height}_{hand}_01";
    }

    /// <summary>The Stagger's blend in from the pose before it and out into the pose after it (s; ours, inside the brief's 0.15 to 0.2).</summary>
    public const float StaggerBlendSeconds = 0.18f;

    /// <summary>How long after a Stagger starts a staggering blow's report only chooses its side instead of restarting it (s; ours, review 2 L4: the report of the blow that staggered comes a frame or so late).</summary>
    public const float StaggerSwapSeconds = 0.05f;
    /// <summary>A hit report older than this (s) neither decides a Stagger's side nor restarts it (ours, review 2 L5).</summary>
    public const float LastHitSeconds = 1f;

    /// <summary>
    /// What a hit report does to a Stagger being drawn (review 3 M2): <see cref="MusouStaggerHit.None"/> when it is not newer than the last one taken into account (<paramref name="used"/>; a report from
    /// before the Stagger, or one already used), older than <see cref="LastHitSeconds"/>, or not a staggering blow (a shot never staggers); <see cref="MusouStaggerHit.Swap"/> (choose the side, keep the
    /// blend) within <see cref="StaggerSwapSeconds"/> of the Stagger's start; otherwise <see cref="MusouStaggerHit.Restart"/> (the simulation restarted its 0.6 s: blend again from the drawn pose).
    /// A Stagger the simulation restarts without a hit report reaching the client is not drawn again (documented limit). All times on the crowd's clock (s).
    /// </summary>
    public static MusouStaggerHit StaggerHit(float hitAt, bool staggers, float used, float staggerAge, float now)
    {
        if (!(hitAt > used) || now - hitAt > LastHitSeconds || !staggers) return MusouStaggerHit.None;
        return staggerAge < StaggerSwapSeconds ? MusouStaggerHit.Swap : MusouStaggerHit.Restart;
    }

    /// <summary>How long a staggering hit report is kept against non-staggering ones (s): the simulation's Stagger, 0.6 s (ours, review 4 Medium 1).</summary>
    public const float StaggerNoteHoldSeconds = 0.6f;

    /// <summary>
    /// Whether a new hit report replaces the one kept for an Ork (review 4 Medium 1, Low 2): always, unless the kept one may stagger, the new one may not, and the kept one is younger than
    /// <see cref="StaggerNoteHoldSeconds"/>. So the server's reports of a blast (attributed to the thrower, arriving about 0.2 s after the detonation) or a teammate's shot in the same batch do not erase
    /// the staggering blow's side. <paramref name="keptAt"/> and <paramref name="now"/> on the crowd's clock (s); <paramref name="hasKept"/> false: nothing kept yet.
    /// </summary>
    public static bool ReplacesHit(bool hasKept, float keptAt, bool keptStaggers, bool newStaggers, float now) =>
        !hasKept || newStaggers || !keptStaggers || now - keptAt >= StaggerNoteHoldSeconds;
}

/// <summary>What a hit report does to a Stagger being drawn (<see cref="MusouOrkReactPlayback.StaggerHit"/>).</summary>
public enum MusouStaggerHit : byte { None, Swap, Restart }

/// <summary>
/// One Ork's reaction in play (P1, P2): the clip it plays (picked once, at the first frame after the hit), how far into it, at what weight, which way the hit pushed and how hard; the clip it
/// is leaving (crossfaded out over <see cref="MusouOrkReactPlayback.BlendSeconds"/> when a new hit restarts after the window); and the pulse of the hits inside the window. Game frame.
/// </summary>
public struct MusouOrkReaction
{
    /// <summary>The clip of the look's set (-1: the procedural lean, no clip fits; <see cref="Unpicked"/>: not chosen yet).</summary>
    public int Clip;
    public const int Unpicked = -2;
    public float Age, Delay, Length, Weight, Window, Size;
    public bool Head;
    /// <summary>Which of the look's clip sets <see cref="Clip"/> indexes (0: the Boy rig's, 1: the kind's own rig's, the Nob's); the leaving clip's in <see cref="FromSet"/>.</summary>
    public byte Set, FromSet;
    /// <summary>The unit direction away from the hit (game frame).</summary>
    public Vector2 Away;
    public int FromClip;
    public float FromAge, FromWeight, FromShare, FromLength, FromFade;
    /// <summary>The lean drawn when it last restarted (game frame, in reference sizes: away times size times share) and the seconds since: the drawn lean (<see cref="Lean"/>) goes from it to the new one over
    /// <see cref="MusouOrkReactPlayback.BlendSeconds"/>, for the procedural lean and the far tier's alike, so a restart neither drops it to zero nor flips its side in one frame (review M2, m3).</summary>
    public Vector2 FromLean;
    public float LeanFade;
    /// <summary>The procedural part of what was drawn at the last restart (<see cref="ProceduralLean"/>; zero when the reaction left was a clip): the skinned tier draws only the procedural part, so a
    /// clip replacing a procedural lean lets it fade out, and a procedural lean replacing a clip does not draw the clip's share a second time over its crossfade (review 2 M2).</summary>
    public Vector2 FromProcLean;
    float FromLeanShare;
    public MusouOrkReactPulse Pulse;
    public bool Active;

    /// <summary>The procedural lean's length (s) when no clip fits, blended in and out like a clip (ours: the old flinch's 40 ms rise stepped the head 0.31 m in one frame on the trace).</summary>
    public const float ProceduralSeconds = 0.5f;

    /// <summary>A hit: a new reaction when none is in play or the one in play has passed its window (the old clip crossfades out); otherwise a pulse. True when it (re)started.</summary>
    public bool Hit(Vector2 away, float size, float delay, bool head)
    {
        if (!(size > 0f) || away.LengthSquared() < 1e-8f) return false;
        var d = Vector2.Normalize(away);
        float age = Age - Delay;
        if (Active && Clip != Unpicked && !MusouOrkReactPlayback.CanRetrigger(age, Length, Window))
        {
            Pulse.Hit(d, size * MusouOrkReactPlayback.PulseShare);
            return false;
        }
        if (Active)
        {
            FromLean = Lean; FromLeanShare = Share; FromProcLean = ProceduralLean; LeanFade = 0f;   // whatever is drawn now is where the new one starts from
        }
        else { FromLean = FromProcLean = default; FromLeanShare = 0f; LeanFade = MusouOrkReactPlayback.BlendSeconds; }
        if (Active && Clip >= 0 && age > 0f)
        {
            FromClip = Clip; FromSet = Set; FromAge = age; FromShare = MusouOrkReactPlayback.Blend(age, Length); FromWeight = Weight * FromShare; FromLength = Length; FromFade = 0f;
        }
        else if (!(Active && Clip == Unpicked)) FromClip = -1;   // a second hit before the pick keeps the clip still fading out (review 2 L6)
        Clip = Unpicked; Age = 0f; Delay = Active ? 0f : delay; Away = d; Size = size; Head = head; Active = true;
        Length = ProceduralSeconds; Weight = 0f; Window = MusouOrkReactPlayback.RetriggerShare;
        return true;
    }

    /// <summary>The clip chosen for it (the caller's pick in the Ork's frame): its index (-1: the procedural lean), length (s), weight and re-trigger window.</summary>
    public void Choose(int clip, float length, float weight, float window, byte set = 0)
    {
        if (Clip == Unpicked && Age > Delay) Delay = Age;   // picked late (first shown near frames after the hit): the clip still plays from its start (review 2 L7)
        Clip = clip; Set = set;
        Length = clip >= 0 && length > 0f ? length : ProceduralSeconds;
        Weight = clip >= 0 ? MathF.Max(0f, weight) : 0f;
        Window = window;
    }

    /// <summary>Seconds into the clip (after the start delay; 0 or less: not started).</summary>
    public readonly float ClipAge => Age - Delay;
    /// <summary>The clip's weight now (blend times weight; never negative).</summary>
    public readonly float WeightNow => Clip >= 0 ? Weight * MusouOrkReactPlayback.Blend(ClipAge, Length) : 0f;
    /// <summary>The leaving clip's weight now (fading out over the blend).</summary>
    public readonly float FromWeightNow => FromClip >= 0 && FromFade < MusouOrkReactPlayback.BlendSeconds ? FromWeight * (1f - FromFade / MusouOrkReactPlayback.BlendSeconds) : 0f;
    /// <summary>The share of the reaction's size drawn now (the far tier's lean): the clip's blend (the procedural lean's too, over <see cref="ProceduralSeconds"/>), and while a restarted clip blends in, no less than the leaving one's fade; 0 to 1.</summary>
    public readonly float Share
    {
        get
        {
            float now = Clip == Unpicked ? 0f : MusouOrkReactPlayback.Blend(ClipAge, Length);
            float from = LeanFade < MusouOrkReactPlayback.BlendSeconds ? FromLeanShare * (1f - LeanFade / MusouOrkReactPlayback.BlendSeconds) : 0f;
            return MathF.Max(now, from);
        }
    }

    /// <summary>The lean drawn now (game frame, in reference sizes; the procedural lean's and the far tier's kick): away times size times the clip's blend, and over the blend after a restart, eased
    /// from the lean drawn at the restart (<see cref="FromLean"/>) to it, so neither its length nor its side jumps.</summary>
    public readonly Vector2 Lean
    {
        get
        {
            float now = Clip == Unpicked ? 0f : MusouOrkReactPlayback.Blend(ClipAge, Length);
            var lean = Away * (Size * now);
            if (LeanFade >= MusouOrkReactPlayback.BlendSeconds) return lean;
            float u = LeanFade / MusouOrkReactPlayback.BlendSeconds;
            u = u * u * (3f - 2f * u);
            return FromLean + (lean - FromLean) * u;
        }
    }

    /// <summary>The procedural part of <see cref="Lean"/>: what the skinned tier lays as the procedural lean (game frame, in reference sizes). The reaction's own lean only while it is the procedural
    /// one (clip -1), eased over the blend after a restart from the procedural part drawn then, so it neither pops off when a clip takes over nor doubles a leaving clip.</summary>
    public readonly Vector2 ProceduralLean
    {
        get
        {
            var lean = Clip == -1 ? Away * (Size * MusouOrkReactPlayback.Blend(ClipAge, Length)) : Vector2.Zero;
            if (LeanFade >= MusouOrkReactPlayback.BlendSeconds) return lean;
            float u = LeanFade / MusouOrkReactPlayback.BlendSeconds;
            u = u * u * (3f - 2f * u);
            return FromProcLean + (lean - FromProcLean) * u;
        }
    }

    /// <summary>Advances by <paramref name="delta"/> seconds; false once the clip (or, never picked, the procedural lean's length), the leaving clip and the pulse are all over.</summary>
    public bool Step(float delta)
    {
        if (!Active) return false;
        Age += delta;
        if (FromClip >= 0) { FromFade += delta; FromAge += delta; if (FromFade >= MusouOrkReactPlayback.BlendSeconds) FromClip = -1; }
        if (LeanFade < MusouOrkReactPlayback.BlendSeconds) LeanFade += delta;
        bool pulse = Pulse.Step(delta);
        bool clip = ClipAge < Length;   // an unpicked one too (its length the procedural lean's): one never shown near enough to be picked expires (review m1)
        if (!clip && FromClip < 0 && !pulse) { this = default; return false; }
        return true;
    }
}

/// <summary>A small procedural kick that follows its target smoothly and fades (P2: the hits inside the re-trigger window). Game frame, in reference sizes.</summary>
public struct MusouOrkReactPulse
{
    public Vector2 Target, Value;
    public readonly bool Active => Value.LengthSquared() > 1e-6f || Target.LengthSquared() > 1e-6f;

    /// <summary>A hit: the target is the new kick (no growth: replaced, not added).</summary>
    public void Hit(Vector2 away, float size) { if (size > 0f && away.LengthSquared() > 1e-8f) Target = Vector2.Normalize(away) * size; }

    /// <summary>Advances by <paramref name="delta"/> seconds; false once it has faded.</summary>
    public bool Step(float delta)
    {
        if (!(delta > 0f)) return Active;
        Target *= MathF.Exp(-delta / MusouOrkReactPlayback.PulseDecay);
        Value += (Target - Value) * (1f - MathF.Exp(-delta / MusouOrkReactPlayback.PulseFollow));
        if (!Active) { Target = Value = default; return false; }
        return true;
    }
}

using System;
using System.Collections.Generic;

namespace SmContent.Extras.LowPoly;

/// <summary>The low-poly look's parts (lowpoly-mode-1213 B1; the test aid <c>--low-poly-parts</c> picks a subset, the setting turns all of them on).</summary>
[Flags]
public enum LowPolyParts
{
    None = 0,
    /// <summary>Simplified meshes (the protected simplifier, <see cref="LowPolySimplifier"/>, with the shape check and its fallback; cached).</summary>
    Mesh = 1,
    /// <summary>Flat colours: one colour per material (the texture's mean), players flat in their own paint colours.</summary>
    Flat = 2,
    /// <summary>Lighting effects off: shadows, SSAO, SSIL, SSR, glow, volumetric fog, the effects' lights; placed lamps kept near the camera without shadows.</summary>
    Light = 4,
    /// <summary>The effect allow-list: decorative effects and the effects' ground decals off, gameplay essentials kept.</summary>
    Fx = 8,
    All = Mesh | Flat | Light | Fx,
}

/// <summary>Whether one effect plays under the low-poly look, and why (for the log and the tests).</summary>
public readonly record struct LowPolyFxDecision(bool Keep, string Why);

/// <summary>The source and effective surface treatment identify a rendered mesh twin.</summary>
public readonly record struct LowPolyMeshVariant(ulong SourceId, bool Skinned, bool Simplify, bool Flat, bool Lit, bool CutOut);

/// <summary>
/// The low-poly look's rules (lowpoly-mode-1213; owner 2026-12-13: tier 2, "make everything much, much simpler and minimalistic", "drop what costs most even
/// if visibility changes, there should also be nothing that clashes with the low poly look", hit sparks kept, players flat in their own paint colours, allowed
/// under <c>--content faithful</c>). Client presentation only: nothing here reaches the wire, a config hash or a bot. Engine-free (tested in LowPolyRulesTests).
/// Every value is ours (spec "Low-poly look").
/// </summary>
public static class LowPolyRules
{
    /// <summary>The simplifier's triangle target for map meshes: a fraction of the source triangles (spike B0: 0.20 gave 17.5 % on Manufactorum, 22 % on Prison Yard).</summary>
    public const float MapTargetRatio = 0.20f;

    /// <summary>The target for skinned meshes (characters, their armour and weapons on the rig): higher, so silhouettes and class shapes stay readable (spike B0).</summary>
    public const float SkinnedTargetRatio = 0.35f;

    /// <summary>
    /// lowpoly-shapes-1218 T1: the triangle targets the per-mesh fallback tries in turn (fractions of the source triangles); a mesh whose result fails the shape
    /// check at every one is drawn with its exact source triangles (flat colours kept). The first is the B1 target.
    /// </summary>
    public static float[] StepRatios(bool skinned) => skinned ? [SkinnedTargetRatio, 0.55f, 0.8f] : [MapTargetRatio, 0.35f, 0.55f, 0.8f];

    /// <summary>
    /// The crease angle (degrees between the normals of an edge's two triangles): a sharper edge is a corner of the shape, and the simplifier keeps it (its vertices
    /// slide only along the edge where it runs straight). A 16-sided cylinder (22.5 degrees) still reduces; a box's 90 degree edges and an 8-sided one's 45 stay.
    /// </summary>
    public const float CreaseDegrees = 40f;

    /// <summary>
    /// A crease is locked as a feature line only when its edge is at least this many shape tolerances long (<see cref="ShapeTolerance"/>, 0.02 of the box
    /// side up to its metre cap: so at most 0.6 m on map pieces and at most 0.16 m on characters, less on smaller pieces, 0.24 m on a 3 m piece): the shape's structural edges (doorways, arches, pillars, walls) stay exact, while the short creases of bolts, bevels and panel lips
    /// may go within the error bound. Measured on Station Tertius's pieces (mp_dlc1_map2): locking every crease kept 90 % of the triangles, as most of their
    /// edges are creases.
    /// </summary>
    public const float CreaseMinTolerances = 4f;

    /// <summary>The shortest crease edge locked as a feature line, for a mesh whose largest box side is <paramref name="extent"/>.</summary>
    public static float CreaseMinLength(float extent, bool skinned) => CreaseMinTolerances * ShapeTolerance(extent, skinned);

    /// <summary>
    /// The simplifier's error cap, a fraction of the mesh's largest box side: each collapse's bound on how far the surface moves, both ways (the removed vertex
    /// from the new triangles, the new triangles' centres and edge middles from the old ones), added up over the collapses that made a triangle.
    /// </summary>
    public const float SimplifyRelativeError = 0.01f;

    /// <summary>The simplifier's error cap in metres (mesh units), map pieces / skinned pieces: big map pieces stay within this whatever their size.</summary>
    public const float MapSimplifyErrorMax = 0.06f, SkinnedSimplifyErrorMax = 0.02f;

    /// <summary>
    /// The shape check's tolerance (lowpoly-shapes-1218 T1, ours): the simplified surface may lie no further than this from the source and the source no further
    /// than this from the simplified surface (both ways, sampled); a fraction of the largest box side, at most <see cref="MapShapeToleranceMax"/> /
    /// <see cref="SkinnedShapeToleranceMax"/> metres. A sheet across an opening wider than 5 tolerances, 0.75 m at the map cap (<see cref="LowPolyShapeCheck.SampleSpacing"/>), and a corner moved by more than this fail.
    /// </summary>
    public const float ShapeRelativeTolerance = 0.02f;

    /// <summary>The shape check's largest tolerance in metres (mesh units), map pieces / skinned pieces.</summary>
    public const float MapShapeToleranceMax = 0.15f, SkinnedShapeToleranceMax = 0.04f;

    /// <summary>The simplifier's error cap for a mesh whose largest box side is <paramref name="extent"/>.</summary>
    public static float SimplifyMaxError(float extent, bool skinned) => MathF.Min(Math.Max(0f, extent) * SimplifyRelativeError, skinned ? SkinnedSimplifyErrorMax : MapSimplifyErrorMax);

    /// <summary>The shape check's tolerance for a mesh whose largest box side is <paramref name="extent"/>.</summary>
    public static float ShapeTolerance(float extent, bool skinned) => MathF.Min(Math.Max(0f, extent) * ShapeRelativeTolerance, skinned ? SkinnedShapeToleranceMax : MapShapeToleranceMax);

    /// <summary>A surface set with fewer triangles than this is not simplified (a few quads gain nothing and lose their shape).</summary>
    public const int MinTriangles = 12;

    /// <summary>The cache format and algorithm version (part of every cache key: a change of the rules makes old entries misses, never wrong meshes). 8 since lowpoly-shapes-1218 review 2 (N1): review 1's R4 changed the shape check's pass rule; `LowPolyShapeTests` pins this version with a fingerprint of the results.</summary>
    public const int AlgorithmVersion = 8;

    /// <summary>Placed lamps under the low-poly look: full strength up to this camera distance (m), then fading out (spike B0 defect: lamp-lit interiors went black with every lamp off).</summary>
    public const float LampFadeBegin = 24f;

    /// <summary>Over this many metres past <see cref="LampFadeBegin"/> a placed lamp fades to off (Godot's light distance fade: lamps further away cost nothing).</summary>
    public const float LampFadeLength = 8f;

    /// <summary>
    /// Flat colours brighter than the texture's mean (owner card 2026-12-14, "Brighter flat colours", after B1's first pictures were dark and brown): colour x
    /// <see cref="ColourGain"/> + <see cref="ColourLift"/>, clamped to 1; the vertex tint applies before.
    /// </summary>
    public const float ColourGain = 1.6f;

    /// <summary>Added to every flat colour channel after the gain (lifts near-black materials).</summary>
    public const float ColourLift = 0.04f;

    /// <summary>The players' paint colours times this (a little lift; paint is already bright).</summary>
    public const float PaintGain = 1.15f;

    /// <summary>A cheap ambient fill: every flat face also emits this share of its own colour, so no wall or player in shade reads near-black (owner card 2026-12-14).</summary>
    public const float AmbientFill = 0.22f;

    /// <summary>The emissive map's mip level the flat material reads (lamp fixtures, signs and screens keep their glow as coarse patches).</summary>
    public const float EmissionMip = 2f;

    /// <summary>The surfaces of one mesh are simplified only when it has enough triangles, no blend shapes and no alpha cut-out surface (a grate's see-through pattern follows its UVs: kept exact).</summary>
    public static bool Simplifies(int triangles, bool anyCutOut, bool blendShapes) => triangles >= MinTriangles && !anyCutOut && !blendShapes;

    /// <summary>
    /// The walkway corner's thin rails broke into detached triangles under B1's simplifier: kept at the authored geometry with flat materials. Since lowpoly-shapes-1218
    /// the shape check covers this case in general; the audit (<c>--low-poly-audit</c>) reports what the protected path makes of the rail, so the special case can go.
    /// </summary>
    public static bool KeepsAuthoredMapMesh(string sourceMap, string meshName, int block) =>
        block == 0 && string.Equals(sourceMap, "mp_dlc1_map2", StringComparison.OrdinalIgnoreCase)
        && string.Equals(meshName, "mp_TallRail_90corner", StringComparison.OrdinalIgnoreCase);

    /// <summary>The simplifier's target index count for a mesh of <paramref name="indices"/> indices.</summary>
    public static int TargetIndices(int indices, bool skinned) => Math.Max(1, (int)MathF.Round(indices / 3 * (skinned ? SkinnedTargetRatio : MapTargetRatio))) * 3;

    // ---- the setting ----

    /// <summary>
    /// Whether the low-poly look is on for this client: <paramref name="saved"/> is the player's choice (visual-settings.json), <paramref name="arg"/> the
    /// <c>--low-poly on|off</c> test aid (null: not given; wins over the saved choice). A bot or a headless client never builds it (nothing is drawn). The
    /// content profile does not count: it is a client performance option, allowed under <c>--content faithful</c> (owner 2026-12-13).
    /// </summary>
    public static (bool On, string Why) Resolve(bool saved, string? arg, bool botOrHeadless)
    {
        if (botOrHeadless) return (false, "bot or headless client: nothing drawn");
        if (arg is not null)
        {
            if (TryParseSwitch(arg, out bool asked)) return (asked, $"--low-poly {(asked ? "on" : "off")}");
            return (saved, $"--low-poly '{arg}' is not known (on, off): the saved choice");
        }
        return (saved, saved ? "LOW POLY chosen" : "LOW POLY off");
    }

    /// <summary>Reads <c>on</c>/<c>off</c> (also <c>true</c>/<c>false</c>, <c>1</c>/<c>0</c>, <c>yes</c>/<c>no</c>).</summary>
    public static bool TryParseSwitch(string? text, out bool on)
    {
        switch (text?.Trim().ToLowerInvariant())
        {
            case "on" or "true" or "1" or "yes": on = true; return true;
            case "off" or "false" or "0" or "no": on = false; return true;
            default: on = false; return false;
        }
    }

    /// <summary>The parts' words (<c>--low-poly-parts mesh,flat,light,fx</c>).</summary>
    public static string Word(LowPolyParts part) => part switch
    {
        LowPolyParts.Mesh => "mesh", LowPolyParts.Flat => "flat", LowPolyParts.Light => "light", LowPolyParts.Fx => "fx", _ => part.ToString().ToLowerInvariant(),
    };

    /// <summary>A comma list of part words (<c>all</c> = every part); <paramref name="unknown"/> gets the words no part has. Null or blank: every part.</summary>
    public static LowPolyParts ParseParts(string? list, List<string> unknown)
    {
        if (string.IsNullOrWhiteSpace(list)) return LowPolyParts.All;
        var parts = LowPolyParts.None;
        foreach (var raw in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "all": parts |= LowPolyParts.All; break;
                case "mesh" or "meshes": parts |= LowPolyParts.Mesh; break;
                case "flat" or "colour" or "color": parts |= LowPolyParts.Flat; break;
                case "light" or "lighting": parts |= LowPolyParts.Light; break;
                case "fx" or "effects": parts |= LowPolyParts.Fx; break;
                default: unknown.Add(raw); break;
            }
        }
        return parts;
    }

    /// <summary>The parts as words for the log (<c>mesh, flat, light, fx</c>).</summary>
    public static string Describe(LowPolyParts parts)
    {
        if (parts == LowPolyParts.None) return "none";
        var words = new List<string>();
        foreach (var p in new[] { LowPolyParts.Mesh, LowPolyParts.Flat, LowPolyParts.Light, LowPolyParts.Fx })
            if ((parts & p) != 0) words.Add(Word(p));
        return string.Join(", ", words);
    }

    // ---- effects ----

    /// <summary>
    /// Words (name tokens between underscores) of the gameplay essentials: an effect whose name holds one always plays (brief: tracers, flashes, explosions,
    /// grenades and their glow, Seize beams, pickups, flamer and melta streams; the smoke grenade's cloud stays opaque as part of its grenade).
    /// </summary>
    static readonly HashSet<string> EssentialWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "grenade", "grenades", "frag", "explosion", "explode", "blast", "detonation", "pickup", "capture", "seize", "beam", "flamer", "flame", "melta", "krak",
    };

    /// <summary>
    /// Words of the decorative effects that are dropped (owner: "drop what costs most even if visibility changes"; nothing that clashes with the look): weapon
    /// smoke, shell casings, debris and dust, steam and drips, embers and ash, gore and blood, the Chaos eye glows and the power weapons' idle glows and LEDs.
    /// Hit sparks and impacts stay (owner card: "Keep hit sparks").
    /// </summary>
    static readonly HashSet<string> DecorativeWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "smoke", "shell", "casing", "casings", "debris", "dust", "steam", "drip", "drips", "ember", "embers", "ash", "chunk", "chunks", "rubble", "mist", "puff",
        "blood", "gore", "eye", "eyes", "idle", "innate", "led", "lingering", "fog", "drool", "sand", "leaves", "ambient",
    };

    /// <summary>
    /// Whether an effect of the effects package plays (<paramref name="ambient"/>: a map's own looping decoration, always dropped). Words are matched whole
    /// (a name is split at underscores, hyphens and dots): an essential word keeps the effect, else a decorative word drops it, else it plays (an unknown effect is
    /// kept: a missing cue is worse than an extra sprite).
    /// </summary>
    public static LowPolyFxDecision Effect(string name, bool ambient)
    {
        if (ambient) return new(false, "ambient map effect");
        if (string.IsNullOrEmpty(name)) return new(true, "no name");
        string? decorative = null;
        foreach (var word in name.Split(['_', '-', '.', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (EssentialWords.Contains(word)) return new(true, $"gameplay essential ({word})");
            if (decorative is null && DecorativeWords.Contains(word)) decorative = word;
        }
        // "innate" on a grenade is its glow in flight (kept above); a charging plasma weapon's glow is a readable threat
        if (decorative is "innate" or "idle" && name.Contains("charg", StringComparison.OrdinalIgnoreCase)) return new(true, "charging glow (a readable threat)");
        return decorative is null ? new(true, "kept") : new(false, $"decorative ({decorative})");
    }

    /// <summary>
    /// The effects' data decals (bullet holes, scorches): dropped; their additive glow decals (a blast's burning ground) stay, as part of the explosion.
    /// Decals the game makes in code (the ground pound's ring) do not ask.
    /// </summary>
    public static bool DecalKept(bool additive) => additive;

    /// <summary>How many of the effects' pooled lights may shine (the muzzle flashes and blasts light their surroundings today): none under <see cref="LowPolyParts.Light"/>.</summary>
    public static int EffectLights(int wanted, LowPolyParts parts) => (parts & LowPolyParts.Light) != 0 ? 0 : wanted;
}

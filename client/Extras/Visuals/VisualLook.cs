using System;
using System.Collections.Generic;

namespace SmClient.Extras.Visuals;

/// <summary>
/// The enhanced look's lighting constants (pure; owner 2026-12-13 picked direction D3 "blend" from the A0 pictures, and the boundary-light haze on
/// enclosed maps). They are layered over the default remaster look and the V1-V9 proposal (<c>VisualOverhaul</c>) and under <c>--look-set</c>
/// (<c>MapLightingView.MergeOverrides</c>), so every key stays tunable. Every value is **ours**, tuned by eye on the A0 stills (provisional approximation;
/// spec/behavior.md "Visuals overhaul"). Today's values are in the comments.
/// </summary>
public static class VisualLook
{
    /// <summary>D3 grade: a little less exposure, a little more contrast, neutral saturation, deeper toe, stronger bloom on emissives.</summary>
    public static readonly IReadOnlyDictionary<string, float> ColourGrade = Keys(
        ("tm.exp", 1.15f),      // today 1.2
        ("adj.con", 1.25f),     // today 1.22
        ("adj.sat", 1.0f),      // today 1.15
        ("grade.toe", 0.03f),   // today 0.025
        ("glow.int", 0.6f));    // today 0.45

    /// <summary>D3 atmosphere: the data's depth fog starts 15 m out (clear near range), denser volumetric smog with stronger sun shafts.</summary>
    public static readonly IReadOnlyDictionary<string, float> Atmosphere = Keys(
        ("fog.begin", 15f),     // today 0 m (MapLightingView: the data's depth fog from the camera)
        ("vf.haze", 0.7f),      // today 0.45
        ("vf.aniso", 0.6f),     // today 0.5
        ("vf.sun", 1.6f));      // today 1.2

    /// <summary>D3 contact shading on top of V2: the same 2.4 m radius, a little darker.</summary>
    public static readonly IReadOnlyDictionary<string, float> ContactShadows = Keys(
        ("ssao.power", 2.0f));  // V2 1.8, today 1.6

    /// <summary>
    /// The far haze (D3) with the boundary-light shell (owner 2026-12-13, "Boundary light": spike/visuals-a0-1213 0594eb01 d3-light). The open-map rule:
    /// <c>haze.max</c> x smoothstep(<c>haze.d0</c>, <c>haze.d1</c>, metres outside the footprint) x smoothstep(<c>haze.near0</c>, <c>haze.near1</c>, camera distance).
    /// The shell rule (enclosed maps): <c>haze.shellmax</c> x smoothstep(<c>haze.s0</c>, <c>haze.s1</c>, camera distance) on the outer boundary walls and
    /// anything above or beyond them, weighted by the filtered shell share. Mixed columns fade in above the nearest floor + <c>haze.shellh</c>.
    /// The sky takes <c>haze.sky</c> and a horizon band <c>haze.horizon</c>. The old height term is off with the shell on. Colour: the map's own fog colour x <c>haze.lift</c> plus the sun's toward the sun.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, float> DistanceHaze = Keys(
        ("haze.max", 0.82f), ("haze.d0", 10f), ("haze.d1", 75f), ("haze.near0", 30f), ("haze.near1", 70f),
        ("haze.sky", 0.5f), ("haze.sun", 0.4f), ("haze.lift", 1.0f), ("haze.hmargin", 28f),
        ("haze.shell", 1f), ("haze.shellh", 2.5f), ("haze.shellmax", 0.38f), ("haze.s0", 20f), ("haze.s1", 110f), ("haze.horizon", 0.35f),
        ("haze.player", 1.3f));   // the radius (m) of the capsule round each player that the haze never touches

    /// <summary>Subtle team-neutral rim light on characters (owner's extras pick 2026-12-13): additive fresnel, white, strength and exponent.</summary>
    public static readonly IReadOnlyDictionary<string, float> RimLight = Keys(("rim.amount", 0.18f), ("rim.power", 3f));

    /// <summary>Light film grain (owner's extras pick 2026-12-13): a multiplicative noise of +-<c>grain.amount</c> per pixel, new every frame.</summary>
    public static readonly IReadOnlyDictionary<string, float> FilmGrain = Keys(("grain.amount", 0.035f));

    /// <summary>Vignette (owner's extras pick 2026-12-13): darkening of <c>vig.amount</c> at the corners, from <c>vig.start</c> of the half-diagonal outward.</summary>
    public static readonly IReadOnlyDictionary<string, float> Vignette = Keys(("vig.amount", 0.22f), ("vig.start", 0.45f));

    /// <summary>The keys of the live parts (V1-V9's own keys come from <c>VisualOverhaul</c>, not from here).</summary>
    public static Dictionary<string, float> For(VisualToggles live)
    {
        var d = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        void Add(VisualPart part, IReadOnlyDictionary<string, float> keys) { if (live[part]) foreach (var (k, v) in keys) d[k] = v; }
        Add(VisualPart.ColourGrade, ColourGrade);
        Add(VisualPart.Atmosphere, Atmosphere);
        Add(VisualPart.ContactShadows, ContactShadows);
        Add(VisualPart.DistanceHaze, DistanceHaze);
        Add(VisualPart.RimLight, RimLight);
        Add(VisualPart.FilmGrain, FilmGrain);
        Add(VisualPart.Vignette, Vignette);
        return d;
    }

    static Dictionary<string, float> Keys(params (string Key, float Value)[] pairs)
    {
        var d = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in pairs) d[k] = v;
        return d;
    }
}

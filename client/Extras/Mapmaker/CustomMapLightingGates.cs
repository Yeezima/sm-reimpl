using System.Collections.Generic;

namespace SmClient;

/// <summary>
/// The engine-free gate table of <see cref="CustomMapLighting"/> (mapmaker-custom-sky-1221, review-1 S1; docs/mapmaker.md "Map lighting"): which of the six costly environment
/// effects a Mapmaker map's own lighting may keep at the player's lighting quality and renderer. The map asks for an effect; this table decides whether this player draws it.
/// Tested without Godot (<c>CustomMapLightingGatesTests</c>, linked into SmMapmaker.Tests as <c>MaterialPlan.cs</c> is).
/// </summary>
public static class CustomMapLightingGates
{
    /// <summary>The player's lighting quality, in the order and with the values of <c>MapLightingView.LightingPreset</c> (Off is the Classic look).</summary>
    public enum Quality { Off = 0, Low = 1, Medium = 2, High = 3 }

    /// <summary>The environment switches the table decides, in the map's setting names.</summary>
    public static readonly string[] Effects = ["ssao_enabled", "glow_enabled", "ssil_enabled", "ssr_enabled", "volumetric_fog_enabled", "sdfgi_enabled"];

    /// <summary>
    /// Whether each of <see cref="Effects"/> may stay on. On the Compatibility renderer none of SSAO, SSIL, SSR, SDFGI or volumetric fog; glow from Low; SSAO from Low;
    /// SSIL, SSR and volumetric fog from Medium. SDFGI never (lead 65 ruling on review-1 S1, 2026-12-21): held off at every preset as on the Classic maps
    /// (<c>MapLightingView</c>, test knob <c>gi.on</c> only), because on Godot 4.7.2 with MultiMesh map geometry whole wall sections vanish (spec/behavior.md, SDFGI row),
    /// and a custom map's SM1 placements are MultiMesh too.
    /// </summary>
    public static IReadOnlyDictionary<string, bool> Allowed(Quality q, bool compatibility) => new Dictionary<string, bool>
    {
        ["ssao_enabled"] = !compatibility && q >= Quality.Low,
        ["glow_enabled"] = q >= Quality.Low,
        ["ssil_enabled"] = !compatibility && q >= Quality.Medium,
        ["ssr_enabled"] = !compatibility && q >= Quality.Medium,   // the map asked for it (MapLightingView.SsrOn with wanted = 1): Medium and High, not the Classic default of High only
        ["volumetric_fog_enabled"] = !compatibility && q >= Quality.Medium,
        ["sdfgi_enabled"] = false,
    };
}

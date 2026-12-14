using System.Collections.Generic;
using SmClient.Extras.Visuals;

namespace SmClient;

/// <summary>visuals-overhaul-1213: the enhanced look's constants (<see cref="VisualLook"/>) over the look and V1-V9, under <c>--look-set</c>.</summary>
public static partial class MapLightingView
{
    static partial void ExtrasLookOverrides(Dictionary<string, float> merged)
    {
        foreach (var (key, value) in VisualLook.For(VisualsState.Live)) merged[key] = value;
    }

    /// <summary>The map sky shader's code (the perf A/B puts today's sky back on its "off" environment).</summary>
    internal static string VisualsBaseSkyCode => SkyShaderCode;
}

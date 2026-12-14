using SmClient.Extras.Visuals;

namespace SmClient;

/// <summary>visuals-overhaul-1213: the enhanced look turns on the V1-V9 parts whose toggles are on (<see cref="VisualsState.Live"/>).</summary>
public static partial class VisualOverhaul
{
    static partial void ExtrasOverhaulPart(Part part, ref bool on)
    {
        var live = VisualsState.Live;
        if (live[part switch
            {
                Part.EyeAdaptation => VisualPart.EyeAdaptation,
                Part.ContactShading => VisualPart.ContactShadows,
                Part.SharpShadows => VisualPart.SharpShadows,
                Part.Clarity => VisualPart.ImageClarity,
                Part.SmogSky => VisualPart.SmogSky,
                _ => VisualPart.Atmosphere,   // V9, the finer froxels, belongs to the atmosphere toggle
            }]) on = true;
    }
}

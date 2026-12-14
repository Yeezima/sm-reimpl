namespace SmClient.FrontEnd;

/// <summary>
/// The OPTIONS page's GRAPHICS hook of added content (docs/added-content.md): the one implementation of <see cref="ExtrasGraphicsRows"/>, a dispatcher, so each
/// feature adds its rows in turn: weather's STORM LIGHTNING (client/Extras/Weather/OptionsView.Weather.cs), then lowpoly-mode-1213's LOW POLY (client/Extras/LowPoly/OptionsView.LowPoly.cs), then the visuals overhaul's VISUAL STYLE and its
/// part toggles (client/Extras/Visuals/OptionsView.Visuals.cs; visuals-overhaul-1213, owner card 2026-12-14: rows approved as mocked).
/// </summary>
public sealed partial class OptionsView
{
    partial void ExtrasGraphicsRows()
    {
        WeatherGraphicsRows();   // weather W2: STORM LIGHTNING
        LowPolyGraphicsRows();   // lowpoly-mode-1213: LOW POLY, its own OFF / ON row above VISUAL STYLE (owner card 2026-12-14)
        VisualsGraphicsRows();   // visuals-overhaul-1213: VISUAL STYLE and the enhanced look's parts
    }
}

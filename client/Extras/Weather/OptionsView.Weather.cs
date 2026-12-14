using SmClient.Extras.Weather;
using SmSim;

namespace SmClient.FrontEnd;

public sealed partial class OptionsView
{
    /// <summary>
    /// Weather W2: the Thunderstorm lightning choice, REDUCED (the default) or FULL. Client only; saved by <see cref="WeatherSettings"/> beside the other settings. Only in a build with added content.
    /// Called by the GRAPHICS page's dispatcher (client/Extras/OptionsView.Extras.cs).
    /// </summary>
    void WeatherGraphicsRows()
    {
        if (!ContentExtras.Compiled) return;
        Choice("Storm lightning", ["REDUCED", "FULL"], WeatherSettings.FullFlash ? 1 : 0, i => WeatherSettings.FullFlash = i == 1,
            "Thunderstorm lightning. REDUCED is a soft flash of light from above and a faint glow in the sky. FULL is a brighter flash that briefly lights the street. Strikes sometimes come in quick bursts, never more than three flashes in a second.");
    }
}

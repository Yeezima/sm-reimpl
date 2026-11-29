using System.Globalization;
using System.Linq;
using Godot;
using SmSim;

namespace SmClient;

/// <summary>
/// feel/flight-camera QA test aid (QA branch only): <c>--log-input-ticks</c> prints one <c>INPTICK</c> line per sampled own input (tick, stick, yaw, buttons, the frame and
/// uptime it was sampled in), so two runs can be compared tick by tick (does the steady frame clock change WHAT input a tick carries, or only when it is sampled).
/// </summary>
public partial class NetworkView
{
    static readonly bool LogInputTicks = OS.GetCmdlineUserArgs().Contains("--log-input-ticks");

    void InputTickLogged(PlayerInput input)
    {
        if (!LogInputTicks) return;
        var c = CultureInfo.InvariantCulture;
        GD.Print($"INPTICK tick={input.Tick} mx={input.MoveX.ToString("F4", c)} my={input.MoveY.ToString("F4", c)} yaw={input.Yaw.ToString("F4", c)} buttons={input.Buttons} frame={Engine.GetFramesDrawn()} ms={Time.GetTicksMsec()} t={_connectedFor.ToString("F4", c)}");
    }
}

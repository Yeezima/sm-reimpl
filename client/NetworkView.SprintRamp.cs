using System.Linq;
using Godot;
using SmSim;

namespace SmClient;

public partial class NetworkView
{
    /// <summary>
    /// sprint-ramp-1213 restore switch <c>--old-sprint-ramp</c> (client only here; the server takes the same flag, and <c>SM_OLD_SPRINT_RAMP=1</c> does both through the loader): no sprint ramp
    /// (<see cref="SimConfig.SprintRamp"/> null), today's sprint and config hash. The server needs the same (config hash), else the client is refused.
    /// </summary>
    static readonly bool OldSprintRampArg = OS.GetCmdlineUserArgs().Contains("--old-sprint-ramp");

    /// <summary>The config as the server's under <c>--old-sprint-ramp</c> (<see cref="OldSprintRampArg"/>).</summary>
    static SimConfig WithSprintRampArg(SimConfig c) => OldSprintRampArg && c.SprintRamp is not null ? c with { SprintRamp = null } : c;
}

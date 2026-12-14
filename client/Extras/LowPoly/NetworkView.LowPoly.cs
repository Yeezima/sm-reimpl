using Godot;
using SmClient.Extras.LowPoly;

namespace SmClient;

/// <summary>
/// lowpoly-mode-1213 B1: the low-poly look on a loaded map (client/Extras/LowPoly), called by the visuals overhaul's map-look hooks (client/Extras/Visuals/NetworkView.Visuals.cs:
/// <c>ExtrasMapLooking</c> before the map is drawn, <c>ExtrasMapLooked</c> after its lighting). The choice is resolved before the style (the enhanced look is off under
/// it); after the lighting the rig converts the map and keeps up with what is drawn later (<see cref="LowPolyRig"/>). Test aid: with <c>--low-poly on|off</c>,
/// <c>--perf-probe --perf-tour</c> and an observer's <c>--observe-tour</c>, the probe restarts at the tour's first place once the map is converted, so the runs of
/// the timing comparison measure the same places (today, today with lighting off: <c>--low-poly on --low-poly-parts light</c>, and the low-poly look).
/// </summary>
public partial class NetworkView
{
    LowPolyRig? _lowPolyRig;
    bool _lowPolyProbeRestarted;

    partial void LowPolyMapLooking(string name) => LowPolyState.Resolve(name, _bot || Lean || DisplayServer.GetName() == "headless");

    partial void LowPolyMapLooked(string name)
    {
        if (_lowPolyRig is not null && GodotObject.IsInstanceValid(_lowPolyRig)) _lowPolyRig.QueueFree();
        _lowPolyRig = null;
        LowPolyMeshes.Clear();
        LowPolyMaterials.Clear();
        bool probe = LowPolyState.Asked && PerfProbe.On && PerfProbe.Tour;
        if (!LowPolyState.On && !probe) return;
        LowPolyMeshes.GameDir = _gameDir;
        _lowPolyRig = new LowPolyRig(this, _camera?.Environment ?? _environment, name, LowPolyProbeTick);
        AddChild(_lowPolyRig);
    }

    void LowPolyProbeTick(bool mapDone)
    {
        if (_lowPolyProbeRestarted || _perfProbe is null || !PerfProbe.Tour || !LowPolyState.Asked) return;
        if (LowPolyState.On && !mapDone) return;
        if (ObserveTourPlace() != 1) return;
        _lowPolyProbeRestarted = true;
        _perfProbe.VisualsRestart();
        GD.Print($"low poly: perf probe restarted at the tour's first place (low poly {(LowPolyState.On ? "on" : "off")})");
    }
}

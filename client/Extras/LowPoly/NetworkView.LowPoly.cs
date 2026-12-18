using Godot;
using SmClient.Extras.LowPoly;
using SmNet;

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
        _lowPolyHeldFor = 0;
        _lowPolyRig = new LowPolyRig(this, _camera?.Environment ?? _environment, name, LowPolyProbeTick, ShowFirstLowPolyConversionFrame);
        AddChild(_lowPolyRig);
    }

    /// <summary>The loading screen's stage while the first low-poly models are built (owner card 2026-12-14, the approved loading mockup).</summary>
    public const string LowPolyLoadingCaption = "PREPARING LOW POLY MODELS (FIRST TIME ONLY)";

    /// <summary>The longest the loading screen is held for the conversion, in seconds (a stuck conversion never holds the join).</summary>
    public const double LowPolyHoldLimitSeconds = 90.0;

    double _lowPolyHeldFor;

    /// <summary>
    /// lowpoly-mode-1213: the loading screen stays up until the map's low-poly models are made; while meshes are being built that were not in the cache (the first
    /// load of a map with LOW POLY on) its stage reads <see cref="LowPolyLoadingCaption"/>. A cached map is done in a few frames. Held at most
    /// <see cref="LowPolyHoldLimitSeconds"/>; meanwhile the rig works with a larger frame budget (nobody sees the frames).
    /// </summary>
    partial void ExtrasLoadingHold(ref bool hold, ref string? caption)
    {
        if (_lowPolyRig is not { } rig || !GodotObject.IsInstanceValid(rig)) return;
        rig.Holding = false;
        if (!LowPolyState.On || rig.MapDone) return;
        bool connected = _client is { Status: ClientStatus.Connected };
        if (connected) _lowPolyHeldFor += GetProcessDeltaTime();
        if (_lowPolyHeldFor > LowPolyHoldLimitSeconds) return;
        rig.Holding = hold = connected;
        if (rig.ShowLoadingCaption) caption = LowPolyLoadingCaption;
    }

    void ShowFirstLowPolyConversionFrame()
    {
        // The child rig runs after the view updates the loading screen. Paint this frame too, even if the first miss also finished the map.
        if (LoadingShown && !_loadingBlinkAsked && _error == "" && _client is { Status: ClientStatus.Connecting or ClientStatus.Connected })
            SetDisplayedLoadingCaption(LowPolyLoadingCaption);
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

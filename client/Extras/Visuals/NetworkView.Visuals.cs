using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using SmClient.Extras.Visuals;
using SmContent;
using SmSim;

namespace SmClient;

/// <summary>
/// visuals-overhaul-1213: the enhanced look on a loaded map (client/Extras/Visuals). Before the map is drawn the style is resolved for this match
/// (<see cref="ExtrasMapLooking"/>); after its lighting the viewport's V4-V6/V8 follow the style, and the far haze, grain and vignette and the rim light
/// are built (<see cref="VisualsRig"/>). Test aids: <c>--visuals-scale3d &lt;f&gt;</c> renders the 3D picture at f times the window (1.333 on the
/// hidden desktop's 1924x1061 window is about a 1440p pixel count); <c>--perf-ab visuals</c> and <c>--perf-ab haze</c> (with <c>--perf-probe</c>)
/// switch the whole enhanced look, or the haze alone, every 5 s window.
/// </summary>
public partial class NetworkView
{
    VisualsRig? _visualsRig;

    partial void ExtrasMapLooking(string name)
    {
        VisualsState.SetMatch(_config?.Extras);
        VisualsState.Resolve(name);
    }

    partial void ExtrasMapLooked(string name, MapContent map, CollisionWorld world, MapScene? scene)
    {
        VisualsAb.Drop();
        if (_visualsRig is not null && GodotObject.IsInstanceValid(_visualsRig)) _visualsRig.QueueFree();
        _visualsRig = null;
        VisualsScale3D();
        var live = VisualsState.Live;
        var viewport = GetViewport();
        VisualsViewport.Follow(viewport, VisualOverhaul.PartOn(VisualOverhaul.Part.Clarity));
        if (_camera is null || live.Bits == 0) return;
        _visualsRig = new VisualsRig(_camera, _camera.Environment ?? _environment, _sun, name, live, VisualsModels, VisualsProbeTick);
        AddChild(_visualsRig);
        _visualsRig.Begin(map, world);
        if (PerfProbe.AbKey is "visuals" or "haze") VisualsAb.Build(PerfProbe.AbKey, _visualsRig, _camera, _environment, _sun, viewport);
    }

    bool _visualsProbeRestarted;

    /// <summary>Once a frame from the rig: the visuals A/B restarts the probe when the observer stands at the tour's first place.</summary>
    void VisualsProbeTick()
    {
        if (_visualsProbeRestarted || _perfProbe is null || PerfProbe.AbKey is not ("visuals" or "haze") || ObserveTourPlace() != 1) return;
        _visualsProbeRestarted = true;
        _perfProbe.VisualsRestart();
    }

    /// <summary>The drawn character models: the own and every other player's.</summary>
    int VisualsModels(List<CharacterViewer> list)
    {
        if (_local is not null) list.Add(_local);
        foreach (var m in _remotes.Values) list.Add(m);
        return list.Count;
    }

    static readonly float? VisualsScale = Array.IndexOf(OS.GetCmdlineUserArgs(), "--visuals-scale3d") is var i and >= 0 && i + 1 < OS.GetCmdlineUserArgs().Length
        && float.TryParse(OS.GetCmdlineUserArgs()[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f is > 0.25f and <= 2f ? f : null;

    void VisualsScale3D()
    {
        if (VisualsScale is not { } sc || GetViewport() is not { } vp) return;
        vp.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
        vp.Scaling3DScale = sc;
        var size = vp.GetVisibleRect().Size;
        GD.Print($"visuals scale3d: {sc:0.###} on a {size.X:0}x{size.Y:0} window = {size.X * sc:0}x{size.Y * sc:0} 3D pixels (test aid)");
    }
}

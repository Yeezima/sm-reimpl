using SmContent;
using SmSim;

namespace SmClient;

/// <summary>SPIKE A0 (visuals-overhaul-1213; never merged): the far haze of a <c>--visual-direction</c> on the loaded map, after its lighting.</summary>
public partial class NetworkView
{
    SmClient.Extras.Visuals.FarHaze? _farHaze;

    partial void ExtrasMapLooked(string name, MapContent map, CollisionWorld world)
    {
        _farHaze?.QueueFree();
        _farHaze = null;
        // SPIKE A0 timing aid: --a0-scale3d <f> renders the 3D picture at f times the window (1.333 on a 1924x1061 window = about 2560x1414, a 1440p pixel count).
        if (System.Array.IndexOf(Godot.OS.GetCmdlineUserArgs(), "--a0-scale3d") is var si and >= 0 && si + 1 < Godot.OS.GetCmdlineUserArgs().Length
            && float.TryParse(Godot.OS.GetCmdlineUserArgs()[si + 1], System.Globalization.CultureInfo.InvariantCulture, out var sc) && GetViewport() is { } vp)
        {
            vp.Scaling3DScale = sc;
            Godot.GD.Print($"a0 scale3d: {sc:0.###} on a {vp.GetVisibleRect().Size.X:0}x{vp.GetVisibleRect().Size.Y:0} window = {vp.GetVisibleRect().Size.X * sc:0}x{vp.GetVisibleRect().Size.Y * sc:0} 3D pixels, mode {vp.Scaling3DMode}");
        }
        if (!SmClient.Extras.Visuals.VisualDirections.HazeOn || _camera is null) return;
        _farHaze = new SmClient.Extras.Visuals.FarHaze(_camera.Environment ?? _environment, _sun, name);
        _camera.AddChild(_farHaze);
        _farHaze.Begin(map, world);
        Godot.GD.Print($"visual direction: {SmClient.Extras.Visuals.VisualDirections.Describe()}; far haze on {name}");
    }
}

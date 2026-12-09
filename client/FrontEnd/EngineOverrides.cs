using System;
using Godot;

namespace SmClient.FrontEnd;

/// <summary>
/// perf-batch1-1209, latency fixes L2/L3 (ours): the GPU frame queue and the swapchain are engine settings read once at start (<c>rendering/rendering_device/vsync/frame_queue_size</c>,
/// <c>swapchain_image_count</c>). The project sets the low-latency values; the Options row <c>Frame buffering</c> STANDARD writes the old 2 / 3 into <see cref="Path"/>, which the project names as
/// its <c>application/config/project_settings_override</c>, so they apply from the next start. A tester's <c>override.cfg</c> next to the game does the same for one install.
/// </summary>
public static class EngineOverrides
{
    public const string Path = "user://engine.cfg";
    public const int OldFrameQueue = 2, OldSwapchain = 3;
    public const string OldText = "; perf-batch1-1209: Options > Graphics > Frame buffering STANDARD (the GPU frame queue and swapchain before; read at start)\n[rendering]\nrendering_device/vsync/frame_queue_size=2\nrendering_device/vsync/swapchain_image_count=3\n";

    static bool _synced;
    static bool _last;

    /// <summary>Writes or removes <see cref="Path"/> to match the choice (only when it changed since the last call, or on the first call); never throws.</summary>
    public static void Sync(bool lowLatencyFrames)
    {
        if (_synced && _last == lowLatencyFrames) return;
        _synced = true; _last = lowLatencyFrames;
        try
        {
            string file = ProjectSettings.GlobalizePath(Path);
            if (lowLatencyFrames) { if (System.IO.File.Exists(file)) System.IO.File.Delete(file); }
            else if (!System.IO.File.Exists(file) || System.IO.File.ReadAllText(file) != OldText) System.IO.File.WriteAllText(file, OldText);
        }
        catch (Exception e) { GD.PushWarning($"engine overrides: {e.Message}"); }
    }

    /// <summary>The frame queue and swapchain in force this run (as the engine read them at start), for the banner line.</summary>
    public static string Describe() =>
        $"frame queue {ProjectSettings.GetSetting("rendering/rendering_device/vsync/frame_queue_size")}, swapchain {ProjectSettings.GetSetting("rendering/rendering_device/vsync/swapchain_image_count")}, vsync {DisplayServer.WindowGetVsyncMode()}";
}

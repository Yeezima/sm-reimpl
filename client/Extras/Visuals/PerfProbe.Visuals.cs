using SmClient.Extras.Visuals;

namespace SmClient;

/// <summary>visuals-overhaul-1213: <c>--perf-ab visuals</c> (the enhanced look against today's) and <c>--perf-ab haze</c> (the far haze alone); see <see cref="VisualsAb"/>.</summary>
sealed partial class PerfProbe
{
    /// <summary>The <c>--perf-ab</c> key of this run, or null.</summary>
    internal static string? AbKey => Ab;

    /// <summary>
    /// The visuals A/B starts its measurement again when the observer reaches the tour's first place (the map loaded, the camera placed): the warm-up,
    /// the windows, the summaries and the A/B (off first) count from there, so each tour place pairs with its window and no loading frame is counted.
    /// </summary>
    internal void VisualsRestart()
    {
        _total = 0; _elapsed = 0;
        _frames.Clear();
        _cpuSum = _gpuSum = _drawSum = _objSum = _primSum = _physSum = 0; _samples = 0;
        _after.Clear();
        _aCpu = _aGpu = _aDraw = _aObj = _aPhys = 0; _aAlloc = 0; _aSamples = 0; _aGc0 = _aGc2 = 0;
        _allocStart = System.GC.GetTotalAllocatedBytes(precise: false);
        _gc0 = System.GC.CollectionCount(0); _gc2 = System.GC.CollectionCount(2);
        _abStats.Clear(); _abGpu.Clear();
        _abSwitches = 0; _abShotAt = -1;
        AbSet(false);
        Godot.GD.Print("perf ab: measurement restarted at the tour's first place (warm-up, windows and summaries count from here)");
    }

    partial void ExtrasPerfAb(string key, bool on, ref bool handled)
    {
        if (key is not ("visuals" or "haze")) return;
        VisualsAb.Set(on);
        handled = true;
    }
}

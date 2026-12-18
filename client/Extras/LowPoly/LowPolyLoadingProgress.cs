namespace SmClient.Extras.LowPoly;

/// <summary>Tracks the cold-cache caption separately from the join and the worker's map-stage captions.</summary>
internal sealed class LowPolyLoadingProgress
{
    bool _sawCacheMiss;

    public bool MapDone { get; private set; }
    public bool ShowCaption => _sawCacheMiss && !MapDone;

    /// <summary>Returns true on the first cold conversion frame, even if that frame also finishes the map.</summary>
    public bool FinishFrame(bool builtUncached, bool mapDone)
    {
        if (MapDone) return false;
        bool firstColdFrame = builtUncached && !_sawCacheMiss;
        _sawCacheMiss |= builtUncached;
        MapDone = mapDone;
        return firstColdFrame;
    }
}

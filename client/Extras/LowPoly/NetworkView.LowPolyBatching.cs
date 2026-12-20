using SmClient.Extras.LowPoly;

namespace SmClient;

/// <summary>
/// perf-1221 P4: the low-poly look converts the map's instanced meshes one by one (<see cref="LowPolyRig"/>, with the authored blocks it keeps), so a map drawn under it is
/// never draw-batched: every group stays instanced, exactly as before P4. Called after <c>ExtrasMapLooking</c> has resolved the look for this map; the same condition as
/// <c>LowPolyMapLooked</c>'s rig (the look on, or asked for by the timing aid).
/// </summary>
public partial class NetworkView
{
    partial void ExtrasMapBatching(ref bool batched)
    {
        if (LowPolyState.On || LowPolyState.Asked) batched = false;
    }
}

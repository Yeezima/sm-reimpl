using System;

namespace SmClient.Customizer.Model;

/// <summary>
/// fog-glow-1218 T3 (owner 2026-12-18: the light shafts "should align their bottom with the bottom of the cylinder in mapmaker, not the top", rising "to the capture point icon"; card 2026-12-19
/// "Mapmaker maps only"; ours): where a Seize Ground point's effect stands and how far its light shaft reaches. On a Mapmaker map (wire name <c>cm_</c>) the point's centre is the middle of its
/// cylinder, so the effect (shaft and pad glow) stands on the cylinder's bottom and the shaft is drawn from there up to the point icon's anchor (<see cref="IconLift"/> over the centre), times the
/// HUD editor's beam height. On an imported map the original marker already sits on the floor (docs/discovery.md, spec "Seize Ground point effects"): placement and length unchanged.
/// <c>--old-point-shaft</c> (restore switch) keeps today's drawing on Mapmaker maps too. Engine-free so it has a unit test (<c>PointShaftTests</c>).
/// </summary>
public static class PointShaft
{
    /// <summary>The point icon's anchor over the point's centre, in metres (the HUD's, <c>NetworkView.FillPoints</c>; ours).</summary>
    public const float IconLift = 6f;

    /// <summary>The Mapmaker maps' wire-name prefix (<c>CustomMap.Prefix</c>; <c>BotNavigation</c> tests it the same way, case-sensitive).</summary>
    public const string MapmakerPrefix = "cm_";

    public static bool IsMapmakerMap(string? mapName) => mapName is not null && mapName.StartsWith(MapmakerPrefix, StringComparison.Ordinal);

    /// <summary>The height (game Z, metres) the point's effect stands at: the cylinder's bottom on a Mapmaker map, else the point's centre (the original marker).</summary>
    public static float Base(float centerZ, float halfHeight, bool customMap) => customMap ? centerZ - MathF.Max(0f, halfHeight) : centerZ;

    /// <summary>The shaft's span along the effect's up axis, in metres from the effect's origin at <paramref name="baseZ"/>: from 0 to the icon, times the beam height; never negative.</summary>
    public static (float From, float To) Span(float baseZ, float iconZ, float heightFactor) => (0f, MathF.Max(0f, (iconZ - baseZ) * heightFactor));

    /// <summary>The span the client sets on a point effect (<c>FxEffect.ColumnSpan</c>), or null for today's drawing (an imported map, or <c>--old-point-shaft</c>).</summary>
    public static (float From, float To)? SpanFor(string? mapName, float centerZ, float halfHeight, float heightFactor, bool oldShaft)
    {
        if (oldShaft || !IsMapmakerMap(mapName)) return null;
        return Span(Base(centerZ, halfHeight, true), centerZ + IconLift, heightFactor);
    }
}

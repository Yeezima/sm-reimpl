using System.Numerics;

namespace SmSim.Extras.AddedEquipment;

/// <summary>
/// The smoke grenade's cloud (stims-1213 T3; docs/added-content.md section 21; the owner 2026-12-13: "an obscuring cloud of smoke is emitted that completely stops anyone from seeing through
/// it"; every value ours, <see cref="AddedEquipmentRules"/>). Pure functions of a <see cref="SmokeCloud"/> and a tick, shared by the server (which makes the clouds), the client (which draws them
/// and hides enemy tags behind them) and the bots (which cannot see through them). Nothing here changes a shot, a blast or any other server rule: shooting into smoke works as before.
/// <list type="bullet">
/// <item>Size: the radius grows from nothing to <see cref="AddedEquipmentRules.SmokeRadius"/> over <see cref="AddedEquipmentRules.SmokeGrowSeconds"/> (eased out: fast first), then stays.</item>
/// <item>Opacity: 1 to <see cref="AddedEquipmentRules.SmokeOpaqueSeconds"/>, then falling evenly to 0 at <see cref="AddedEquipmentRules.SmokeSeconds"/>, when the cloud is gone.</item>
/// <item>Sight: a line is blocked by a cloud while its opacity is above <see cref="AddedEquipmentRules.SmokeBlockOpacity"/> and the line passes within the opaque core
/// (<see cref="AddedEquipmentRules.SmokeCoreFraction"/> of the radius now) of its centre, unless the line is no longer than <see cref="AddedEquipmentRules.SmokeCloseSight"/>. A point inside the
/// core sees nothing outside it; two points on the same side, clear of the core, see each other.</item>
/// </list>
/// </summary>
public static class SmokeRules
{
    /// <summary>Seconds since the cloud's detonation at <paramref name="tick"/> (fractional ticks allowed; negative before it).</summary>
    public static float Age(in SmokeCloud cloud, double tick, int tickRate) => (float)((tick - cloud.StartTick) / Math.Max(1, tickRate));

    /// <summary>The radius (m) at <paramref name="age"/> seconds: 0 before the detonation, eased out to the full radius over the grow time, the full radius after.</summary>
    public static float Radius(float age)
    {
        if (!(age > 0f)) return 0f;
        float t = Math.Clamp(age / AddedEquipmentRules.SmokeGrowSeconds, 0f, 1f);
        return AddedEquipmentRules.SmokeRadius * (1f - (1f - t) * (1f - t));
    }

    /// <summary>The opacity (0..1) at <paramref name="age"/> seconds: 1 from the detonation to the opaque time, falling evenly to 0 at the end; 0 before and after.</summary>
    public static float Opacity(float age)
    {
        if (age < 0f || age >= AddedEquipmentRules.SmokeSeconds) return 0f;
        if (age <= AddedEquipmentRules.SmokeOpaqueSeconds) return 1f;
        return 1f - (age - AddedEquipmentRules.SmokeOpaqueSeconds) / (AddedEquipmentRules.SmokeSeconds - AddedEquipmentRules.SmokeOpaqueSeconds);
    }

    /// <summary>The cloud a smoke grenade's detonation at <paramref name="point"/> on <paramref name="tick"/> makes (its centre <see cref="AddedEquipmentRules.SmokeLift"/> above the point).</summary>
    public static SmokeCloud CloudAt(ushort id, Vector3 point, uint tick, SimConfig c) =>
        new(id, point + new Vector3(0f, 0f, AddedEquipmentRules.SmokeLift), tick, tick + (uint)AddedEquipmentRules.Ticks(c, AddedEquipmentRules.SmokeSeconds));

    /// <summary>The radius of the cloud's sight-blocking core at <paramref name="age"/>, or 0 when it blocks nothing then (too thin, not yet there or gone).</summary>
    public static float CoreRadius(float age) =>
        Opacity(age) > AddedEquipmentRules.SmokeBlockOpacity ? Radius(age) * AddedEquipmentRules.SmokeCoreFraction : 0f;

    /// <summary>The shortest distance from <paramref name="point"/> to the segment <paramref name="from"/>-<paramref name="to"/>.</summary>
    public static float SegmentDistance(Vector3 from, Vector3 to, Vector3 point)
    {
        var line = to - from;
        float lengthSquared = line.LengthSquared();
        float t = lengthSquared > 1e-8f ? Math.Clamp(Vector3.Dot(point - from, line) / lengthSquared, 0f, 1f) : 0f;
        return Vector3.Distance(from + line * t, point);
    }

    /// <summary>Whether <paramref name="cloud"/> blocks the line from <paramref name="from"/> to <paramref name="to"/> at <paramref name="tick"/>.</summary>
    public static bool Blocks(in SmokeCloud cloud, Vector3 from, Vector3 to, double tick, int tickRate)
    {
        if (Vector3.Distance(from, to) <= AddedEquipmentRules.SmokeCloseSight) return false;
        float core = CoreRadius(Age(cloud, tick, tickRate));
        return core > 0f && SegmentDistance(from, to, cloud.Centre) < core;
    }

    /// <summary>Whether any of <paramref name="clouds"/> blocks the line at <paramref name="tick"/> (false for none).</summary>
    public static bool SightBlocked(IReadOnlyList<SmokeCloud> clouds, Vector3 from, Vector3 to, double tick, int tickRate)
    {
        for (int i = 0; i < clouds.Count; i++) if (Blocks(clouds[i], from, to, tick, tickRate)) return true;
        return false;
    }

    /// <summary>
    /// How deep <paramref name="point"/> is inside the cloud's look at <paramref name="tick"/>, 0..1 times its opacity: 0 outside the radius, 1 within the core, rising evenly across the soft rim
    /// between (the client's grey screen when the camera is inside).
    /// </summary>
    public static float Inside(in SmokeCloud cloud, Vector3 point, double tick, int tickRate)
    {
        float age = Age(cloud, tick, tickRate);
        float radius = Radius(age);
        if (!(radius > 0f)) return 0f;
        float d = Vector3.Distance(point, cloud.Centre), core = radius * AddedEquipmentRules.SmokeCoreFraction;
        float depth = d <= core ? 1f : d >= radius ? 0f : (radius - d) / Math.Max(1e-4f, radius - core);
        return depth * Opacity(age);
    }
}

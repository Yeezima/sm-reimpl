using System.Numerics;

namespace SmSim.Extras.AddedEquipment;

/// <summary>
/// The smoke grenade's cloud (stims-1213 T3; docs/added-content.md section 21; the owner 2026-12-13: "an obscuring cloud of smoke is emitted that completely stops anyone from seeing through
/// it"; every value ours, <see cref="AddedEquipmentTuning"/>, defaults in <see cref="AddedEquipmentRules"/>). Pure functions of a <see cref="SmokeCloud"/> and a tick, shared by the server (which makes the clouds), the client (which draws them
/// and hides enemy tags behind them) and the bots (which cannot see through them). Nothing here changes a shot, a blast or any other server rule: shooting into smoke works as before.
/// <list type="bullet">
/// <item>Size: the radius grows from nothing to <see cref="AddedEquipmentTuning.SmokeRadius"/> over <see cref="AddedEquipmentTuning.SmokeGrowSeconds"/> (eased out: fast first), then stays.</item>
/// <item>Opacity: 1 to <see cref="AddedEquipmentTuning.SmokeOpaqueSeconds"/>, then falling evenly to 0 at the cloud's own end (<see cref="Lasts"/>: <see cref="AddedEquipmentTuning.SmokeSeconds"/> when it
/// was made; tuning-panel M3e: an edit of the length reaches the next cloud, one in the air keeps its end and thins to it), when the cloud is gone.</item>
/// <item>Sight: a line is blocked by a cloud while its opacity is above <see cref="AddedEquipmentTuning.SmokeBlockOpacity"/> and the line passes within the opaque core
/// (<see cref="AddedEquipmentTuning.SmokeCoreFraction"/> of the radius now) of its centre, unless the line is no longer than <see cref="AddedEquipmentTuning.SmokeCloseSight"/>. A point inside the
/// core sees nothing outside it; two points on the same side, clear of the core, see each other.</item>
/// </list>
/// Every rule takes the config's tunables (<see cref="SimConfig.AddedEquipmentTuning"/>, tuning-panel M3e), so the server, the client's drawing and the bots read the same values.
/// </summary>
public static class SmokeRules
{
    /// <summary>Seconds since the cloud's detonation at <paramref name="tick"/> (fractional ticks allowed; negative before it).</summary>
    public static float Age(in SmokeCloud cloud, double tick, int tickRate) => (float)((tick - cloud.StartTick) / Math.Max(1, tickRate));

    /// <summary>The cloud's own length in seconds, from its detonation to its end tick (what <see cref="AddedEquipmentTuning.SmokeSeconds"/> was when it was made).</summary>
    public static float Lasts(in SmokeCloud cloud, int tickRate) => (float)((double)(cloud.EndTick - cloud.StartTick) / Math.Max(1, tickRate));

    /// <summary>The radius (m) at <paramref name="age"/> seconds: 0 before the detonation, eased out to the full radius over the grow time, the full radius after.</summary>
    public static float Radius(float age, AddedEquipmentTuning t)
    {
        if (!(age > 0f)) return 0f;
        float k = t.SmokeGrowSeconds > 0f ? Math.Clamp(age / t.SmokeGrowSeconds, 0f, 1f) : 1f;
        return t.SmokeRadius * (1f - (1f - k) * (1f - k));
    }

    /// <summary>
    /// The opacity (0..1) at <paramref name="age"/> seconds of a cloud that lasts <paramref name="lasts"/> seconds (<see cref="Lasts"/>): 1 from the detonation to the opaque time (never past
    /// the end), falling evenly to 0 at the end; 0 before and after.
    /// </summary>
    public static float Opacity(float age, float lasts, AddedEquipmentTuning t)
    {
        if (age < 0f || age >= lasts) return 0f;
        float opaque = Math.Min(t.SmokeOpaqueSeconds, lasts);
        if (age <= opaque) return 1f;
        return 1f - (age - opaque) / (lasts - opaque);
    }

    /// <summary>The opacity at <paramref name="age"/> of a cloud made with the config's length (<see cref="AddedEquipmentTuning.SmokeSeconds"/>; tests and previews).</summary>
    public static float Opacity(float age, AddedEquipmentTuning t) => Opacity(age, t.SmokeSeconds, t);

    /// <summary>The cloud a smoke grenade's detonation at <paramref name="point"/> on <paramref name="tick"/> makes (its centre <see cref="AddedEquipmentTuning.SmokeLift"/> above the point, its end <see cref="AddedEquipmentTuning.SmokeSeconds"/> later).</summary>
    public static SmokeCloud CloudAt(ushort id, Vector3 point, uint tick, SimConfig c) =>
        new(id, point + new Vector3(0f, 0f, c.AddedEquipmentTuning.SmokeLift), tick, tick + (uint)AddedEquipmentRules.Ticks(c, c.AddedEquipmentTuning.SmokeSeconds));

    /// <summary>The radius of the sight-blocking core at <paramref name="age"/> of a cloud that lasts <paramref name="lasts"/> s, or 0 when it blocks nothing then (too thin, not yet there or gone).</summary>
    public static float CoreRadius(float age, float lasts, AddedEquipmentTuning t) =>
        Opacity(age, lasts, t) > t.SmokeBlockOpacity ? Radius(age, t) * t.SmokeCoreFraction : 0f;

    /// <summary>The core radius at <paramref name="age"/> of a cloud made with the config's length (tests and previews).</summary>
    public static float CoreRadius(float age, AddedEquipmentTuning t) => CoreRadius(age, t.SmokeSeconds, t);

    /// <summary>The shortest distance from <paramref name="point"/> to the segment <paramref name="from"/>-<paramref name="to"/>.</summary>
    public static float SegmentDistance(Vector3 from, Vector3 to, Vector3 point)
    {
        var line = to - from;
        float lengthSquared = line.LengthSquared();
        float t = lengthSquared > 1e-8f ? Math.Clamp(Vector3.Dot(point - from, line) / lengthSquared, 0f, 1f) : 0f;
        return Vector3.Distance(from + line * t, point);
    }

    /// <summary>Whether <paramref name="cloud"/> blocks the line from <paramref name="from"/> to <paramref name="to"/> at <paramref name="tick"/>.</summary>
    public static bool Blocks(in SmokeCloud cloud, Vector3 from, Vector3 to, double tick, int tickRate, AddedEquipmentTuning t)
    {
        if (Vector3.Distance(from, to) <= t.SmokeCloseSight) return false;
        float core = CoreRadius(Age(cloud, tick, tickRate), Lasts(cloud, tickRate), t);
        return core > 0f && SegmentDistance(from, to, cloud.Centre) < core;
    }

    /// <summary>Whether any of <paramref name="clouds"/> blocks the line at <paramref name="tick"/> (false for none).</summary>
    public static bool SightBlocked(IReadOnlyList<SmokeCloud> clouds, Vector3 from, Vector3 to, double tick, int tickRate, AddedEquipmentTuning t)
    {
        for (int i = 0; i < clouds.Count; i++) if (Blocks(clouds[i], from, to, tick, tickRate, t)) return true;
        return false;
    }

    /// <summary>
    /// How deep <paramref name="point"/> is inside the cloud's look at <paramref name="tick"/>, 0..1 times its opacity: 0 outside the radius, 1 within the core, rising evenly across the soft rim
    /// between (the client's grey screen when the camera is inside).
    /// </summary>
    public static float Inside(in SmokeCloud cloud, Vector3 point, double tick, int tickRate, AddedEquipmentTuning t)
    {
        float age = Age(cloud, tick, tickRate);
        float radius = Radius(age, t);
        if (!(radius > 0f)) return 0f;
        float d = Vector3.Distance(point, cloud.Centre), core = radius * t.SmokeCoreFraction;
        float depth = d <= core ? 1f : d >= radius ? 0f : (radius - d) / Math.Max(1e-4f, radius - core);
        return depth * Opacity(age, Lasts(cloud, tickRate), t);
    }
}

using System.Numerics;

namespace SmSim;

/// <summary>
/// Seize Ground sync (owner 2026-12-06, decision 2026-12-06-bot-rollback "Seize sync": "no more bots beelining to points in straight lines or in stacked groups. Only 1 or 2 bots max
/// stand on a point at a time. The others cover the capturing bots or push forward to create space"; owner card 2026-12-06: human teammates on the point count toward the cap, and with
/// only 1-2 bots on a team both may capture). Test script, **ours**, values estimates. Every bot of a side computes the same jobs from the same snapshot: the bots heading for a point
/// (each bot's point follows from its team rank, <c>ClassicBotBrain.BotSeizePoint</c>) are ordered by capture eagerness (<see cref="BotProfile.CaptureWeight"/>, read from the
/// teammates' names) and then by id; the first ones take the capper slots left after the humans already inside, the rest alternate cover and push spots fanned round the point.
/// </summary>
public static class BotSeizeSync
{
    /// <summary>The most teammates on a point at once (owner: "1 or 2"), and the team size (bots) up to which every bot may capture (owner card).</summary>
    public const int MaxCappers = 2, SmallTeam = 2;
    /// <summary>Metres beyond the point's radius of a cover spot and of a push spot (toward the enemy's side; ours).</summary>
    public const float CoverRing = 8f, PushRing = 18f;
    /// <summary>The fan: degrees off the line from the point to the enemy's side, one per support slot in turn (ours).</summary>
    public static readonly IReadOnlyList<float> FanDegrees = [-50f, 50f, 0f, -95f, 95f, -25f, 25f];

    public enum Job { Capture, Cover, Push }

    /// <summary>A teammate (the bot itself included): id, bot or human, position, capture weight, and the point a bot heads for (-1 a human or none).</summary>
    public readonly record struct Mate(int Id, bool Bot, Vector3 Position, float CaptureWeight, int Point);

    /// <summary>
    /// The job of bot <paramref name="me"/> heading for point <paramref name="point"/> (centre, radius) and its support slot (0 for a capper): see the class.
    /// </summary>
    public static (Job Job, int Slot) JobFor(int me, int point, Vector3 centre, float radius, IReadOnlyList<Mate> team)
    {
        if (team.Count(m => m.Bot) <= SmallTeam) return (Job.Capture, 0);
        int humansOn = team.Count(m => !m.Bot && Flat(m.Position, centre) <= radius);
        int slots = Math.Max(0, MaxCappers - humansOn);
        var heading = team.Where(m => m.Bot && (m.Point == point || m.Id == me)).OrderByDescending(m => m.CaptureWeight).ThenBy(m => m.Id).ToList();
        int index = heading.FindIndex(m => m.Id == me);
        if (index < 0 || index < slots) return (Job.Capture, 0);
        int k = index - slots;
        return (k % 2 == 0 ? Job.Cover : Job.Push, k);
    }

    /// <summary>The spot of support slot <paramref name="slot"/> for job <paramref name="job"/> round a point (centre, radius), fanned off the line to <paramref name="enemySide"/>.</summary>
    public static Vector3 SupportSpot(Vector3 centre, float radius, Vector3 enemySide, Job job, int slot)
    {
        var line = new Vector2(enemySide.X - centre.X, enemySide.Y - centre.Y);
        line = line.LengthSquared() > 1e-4f ? Vector2.Normalize(line) : new Vector2(0f, 1f);
        float a = FanDegrees[slot % FanDegrees.Count] * MathF.PI / 180f;
        var dir = new Vector2(line.X * MathF.Cos(a) - line.Y * MathF.Sin(a), line.X * MathF.Sin(a) + line.Y * MathF.Cos(a));
        float r = radius + (job == Job.Push ? PushRing : CoverRing);
        return new Vector3(centre.X + dir.X * r, centre.Y + dir.Y * r, centre.Z);
    }

    static float Flat(Vector3 a, Vector3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

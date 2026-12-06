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

    /// <summary>Seconds a bot keeps its job for the same point and life before a changed ordering may change it (R2d, review B1; ours, estimate); humans entering or leaving the point change it at once.</summary>
    public const double JobHoldSeconds = 8;

    /// <summary>
    /// R2d (review B1): the job to take when <see cref="JobFor"/> gives <paramref name="want"/> and the bot holds <paramref name="current"/> since <paramref name="heldFor"/> s: the
    /// new one at once for a new point or life (<paramref name="fresh"/>) or when the humans on the point changed; otherwise only after <see cref="JobHoldSeconds"/>.
    /// </summary>
    public static (Job Job, int Slot) HoldJob((Job Job, int Slot) current, (Job Job, int Slot) want, double heldFor, bool fresh, bool humansChanged) =>
        want == current || fresh || humansChanged || heldFor >= JobHoldSeconds ? want : current;

    /// <summary>R2d (review B1): the key of a Seize walk's via point: the point and the life only (a job change keeps the via and its timer).</summary>
    public static int ViaKey(int point, int life) => point * 1000 + Math.Max(life, 0);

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

    // ------------------------------------------------------------------ R2d: terrain risk of the walk (BR-10)

    /// <summary>Degrees of turn at a walk corner of a path above which the corner counts as tight (a hairpin round a wall end or a prop; ours, estimate).</summary>
    public const float TightTurnDegrees = 120f;
    /// <summary>Metres round a support spot within which a drop link marks it as a ledge spot (ours, estimate).</summary>
    public const float SpotLedgeRadius = 2f;
    /// <summary>The most candidates (vias, or support spots) whose paths are checked per choice (a cost cap; ours), and the node budget of one check's search.</summary>
    public const int MaxTerrainChecks = 4, TerrainCheckNodes = 120_000;
    /// <summary>The score of a path that does not reach its end (never preferred).</summary>
    public const int UnreachableScore = 100;

    /// <summary>
    /// Terrain risk of a navigation path (R2d): its drop links (walking off a ledge), jump-pack flight links (onto or off a ledge), and tight walk corners
    /// (<see cref="TightTurnDegrees"/>); a path that stops short of its end is <see cref="Unreachable"/>.
    /// </summary>
    public readonly record struct PathRisk(int Drops, int Jumps, int TightTurns, bool Unreachable)
    {
        /// <summary>One point per drop, flight and tight corner; <see cref="UnreachableScore"/> when unreachable.</summary>
        public int Score => Unreachable ? UnreachableScore : Drops + Jumps + TightTurns;
        public bool Clear => Score == 0;
        public static PathRisk operator +(PathRisk a, PathRisk b) => new(a.Drops + b.Drops, a.Jumps + b.Jumps, a.TightTurns + b.TightTurns, a.Unreachable || b.Unreachable);
        public override string ToString() => Unreachable ? "unreachable" : $"{Drops} drops, {Jumps} flights, {TightTurns} tight corners";
    }

    /// <summary>The terrain risk of <paramref name="path"/> (null or partial: unreachable).</summary>
    public static PathRisk RiskOf(NavPath? path)
    {
        if (path is null || path.Partial) return new PathRisk(0, 0, 0, true);
        var w = path.Waypoints;
        int drops = 0, jumps = 0, tight = 0;
        for (int i = 1; i < w.Count; i++)
        {
            if (w[i].Kind == NavLinkKind.Drop) drops++;
            else if (w[i].Kind == NavLinkKind.Jump) jumps++;
        }
        float cosTight = MathF.Cos(TightTurnDegrees * MathF.PI / 180f);
        for (int i = 1; i + 1 < w.Count; i++)
        {
            if (w[i].Kind != NavLinkKind.Walk || w[i + 1].Kind != NavLinkKind.Walk) continue;
            var a = new Vector2(w[i].Position.X - w[i - 1].Position.X, w[i].Position.Y - w[i - 1].Position.Y);
            var b = new Vector2(w[i + 1].Position.X - w[i].Position.X, w[i + 1].Position.Y - w[i].Position.Y);
            if (a.LengthSquared() < 0.25f || b.LengthSquared() < 0.25f) continue;
            if (Vector2.Dot(Vector2.Normalize(a), Vector2.Normalize(b)) < cosTight) tight++;
        }
        return new PathRisk(drops, jumps, tight, false);
    }

    /// <summary>The terrain risk of the graph's path from <paramref name="from"/> to <paramref name="to"/> (one search of at most <see cref="TerrainCheckNodes"/> nodes).</summary>
    public static PathRisk RiskOf(NavGraph graph, Vector3 from, Vector3 to) => RiskOf(graph.FindPath(from, to, 6f, TerrainCheckNodes));

    /// <summary>
    /// The via points <see cref="BotMapPlan.ViaFor"/> chooses from for this walk (same options, same order across the line), its own pick for <paramref name="rank"/> first,
    /// then the others by their distance from it in that order (ties: the left one first). Empty when <see cref="BotMapPlan.ViaFor"/> gives null.
    /// </summary>
    public static IReadOnlyList<Vector3> ViaCandidates(BotMapPlan plan, Vector3 me, Vector3 target, int rank)
    {
        float direct = Flat(me, target);
        if (direct < BotMapPlan.ViaMinDistance) return [];
        var line = new Vector2(target.X - me.X, target.Y - me.Y) / direct;
        var options = plan.RoamPoints.Concat(plan.CentreHolds).Concat(plan.Lanes)
            .Where(v => Flat(v, me) >= 8f && Flat(v, target) >= 8f && Flat(me, v) + Flat(v, target) <= BotMapPlan.ViaDetour * direct && !plan.InNoLoiterZone(v))
            .Select(v => (P: v, Across: line.X * (v.Y - me.Y) - line.Y * (v.X - me.X)))
            .OrderBy(v => v.Across).ToList();
        if (options.Count == 0) return [];
        int k = ((rank % 3) + 3) % 3;
        int pick = k == 0 ? 0 : k == 1 ? options.Count / 2 : options.Count - 1;
        return Enumerable.Range(0, options.Count).OrderBy(i => Math.Abs(i - pick)).ThenBy(i => i).Select(i => options[i].P).ToList();
    }

    /// <summary>
    /// R2d: the via of a walk from <paramref name="me"/> to <paramref name="stand"/>. Of the first <see cref="MaxTerrainChecks"/> <paramref name="candidates"/> (in order),
    /// the one whose two legs (<paramref name="risk"/>: to the via, then on to the stand) score lowest; a later candidate only when it scores strictly lower than every
    /// earlier one. When none scores lower than <paramref name="fallback"/>'s legs (the old choice, possibly null: no via), the fallback stays. Returns the via, whether
    /// it differs from the fallback, and its risk.
    /// </summary>
    public static (Vector3? Via, bool Swapped, PathRisk Risk) PickVia(Func<Vector3, Vector3, PathRisk> risk, IReadOnlyList<Vector3> candidates, Vector3? fallback, Vector3 me, Vector3 stand)
    {
        var baseRisk = fallback is { } f ? risk(me, f) + risk(f, stand) : risk(me, stand);
        if (baseRisk.Clear) return (fallback, false, baseRisk);
        Vector3? best = fallback;
        var bestRisk = baseRisk;
        for (int i = 0, checks = 0; i < candidates.Count && checks < MaxTerrainChecks; i++)
        {
            if (fallback is { } fb && candidates[i] == fb) continue;
            checks++;
            var r = risk(me, candidates[i]) + risk(candidates[i], stand);
            if (r.Score < bestRisk.Score) { best = candidates[i]; bestRisk = r; if (r.Clear) break; }
        }
        return (best, best != fallback, bestRisk);
    }

    /// <summary>
    /// R2d: the index of the support spot to take of <paramref name="spots"/> (snapped spots in fan order; index 0 is the old choice): the first of at most
    /// <see cref="MaxTerrainChecks"/> that <paramref name="clear"/> accepts, else 0.
    /// </summary>
    public static int PickSpot(IReadOnlyList<Vector3> spots, Func<Vector3, bool> clear)
    {
        for (int i = 0; i < spots.Count && i < MaxTerrainChecks; i++)
            if (clear(spots[i])) return i;
        return 0;
    }

    static float Flat(Vector3 a, Vector3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

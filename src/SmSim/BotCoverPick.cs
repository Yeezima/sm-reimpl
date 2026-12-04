using System.Numerics;

namespace SmSim;

/// <summary>
/// Where a Classic PvP fireteam bot overwatches or bounds to (bot tactics plan M1, "Cover-point selection"; test script, **ours**). Candidates are the side's cover cells
/// (<see cref="BotCoverMap"/>) within <see cref="SearchRadius"/> m (flat) and <see cref="SearchHeight"/> m of height of the bot. A cell passes when it is
/// <list type="bullet">
/// <item>outside the enemy's no-loiter zone (the caller's <c>Excluded</c>), at least <see cref="EnemyClearance"/> m from every enemy and <see cref="SpreadHard"/> m from every
/// stationary teammate;</item>
/// <item>hidden from the nearest threats' eyes (<see cref="BotCover.Hidden"/>), with a fire cell within <see cref="FireReach"/> m that the covered enemy sees
/// (<see cref="FireCell"/>), so a step out shoots and a step back hides;</item>
/// <item>for a bound: <see cref="BotBound.BoundMin"/> to <see cref="BotBound.BoundMax"/> m from the bot and at least <see cref="MinProgress"/> m nearer the enemy.</item>
/// </list>
/// Score, lower better (<see cref="Score"/>): walk (the graph path for the best <see cref="Walked"/>) + <see cref="ExposureWeight"/> x the metres of the straight leg the enemy
/// sees (<see cref="BotApproach.Exposure"/>) - <see cref="ProgressWeight"/> x metres of progress toward the enemy - <see cref="RiseWeight"/> x the rise (up to
/// <see cref="RiseCap"/> m) + (<see cref="SpreadSoft"/> - d) for each stationary teammate within <see cref="SpreadSoft"/> m + <see cref="BandWeight"/> x the metres outside the
/// profile's overwatch band (a bound: only short of its near edge).
/// </summary>
public static class BotCoverPick
{
    /// <summary>The search's reach (m flat, m of height; plan 30 / 5 m).</summary>
    public const float SearchRadius = 30f, SearchHeight = 5f;
    /// <summary>The least distance from any enemy (m; plan 8 m) and from a stationary teammate (m; plan "spread hard 6 m"), and the soft spread radius (plan 10 m).</summary>
    public const float EnemyClearance = 8f, SpreadHard = 6f, SpreadSoft = 10f;
    /// <summary>Plan weights: per exposed metre of the leg, per metre of progress, per metre of rise (capped).</summary>
    public const float ExposureWeight = 3f, ProgressWeight = 0.5f, RiseWeight = 2f, RiseCap = 3f;
    /// <summary>Per metre outside the overwatch band (ours).</summary>
    public const float BandWeight = 2f;
    /// <summary>The farthest fire cell from its hide cell (m; plan "3 m or less").</summary>
    public const float FireReach = 3f;
    /// <summary>A bound gains at least this many metres toward the enemy (ours).</summary>
    public const float MinProgress = 2f;
    /// <summary>
    /// Candidates given the full test (rays) by their cheap score, how many of the passing ones get a walked path, and the nodes one walked path may expand (ours; the CPU
    /// budget; M1 fix pass 24 / 4 / 60 000 to 12 / 2 / 12 000 after the first live A/B measured a 140 ms p95 search; M1 pass 3: 6 000 nodes, and the full test stops once
    /// <see cref="Passed"/> candidates passed; M1 pass 4, lead 46 ruling 2026-12-03: 8 tested, was 12, after a 28.5 ms search max).
    /// </summary>
    public const int Tested = 8, Walked = 2, WalkExpand = 6_000;
    /// <summary>M1 pass 3 (ours; the CPU budget): the full test stops once this many candidates passed it (the walk looks at the best <see cref="Walked"/> of them).</summary>
    public const int Passed = 4;
    /// <summary>The stages of <see cref="Find"/> for its optional timing array (ms added per stage).</summary>
    public const int StageCheap = 0, StageTest = 1, StageWalk = 2, StageCount = 3;
    static readonly float[] FireRadii = [1.5f, FireReach];

    public enum Purpose { Overwatch, Bound }

    /// <param name="Me">The bot's feet.</param>
    /// <param name="Threat">The feet of the enemy the bot covers or bounds on.</param>
    /// <param name="ThreatEyes">The eyes of the nearest threats a cell must be hidden from (at most four).</param>
    /// <param name="Enemies">Every living enemy's feet (the clearance).</param>
    /// <param name="Teammates">The feet of stationary teammates (the spread).</param>
    /// <param name="EyeHeight">The sim's eye height (m).</param>
    /// <param name="Excluded">Cells never chosen (the enemy's no-loiter zone), or null.</param>
    public sealed record Request(Vector3 Me, Vector3 Threat, IReadOnlyList<Vector3> ThreatEyes, IReadOnlyList<Vector3> Enemies, IReadOnlyList<Vector3> Teammates,
        Purpose Purpose, float BandMin, float BandMax, float EyeHeight, Func<Vector3, bool>? Excluded = null);

    /// <summary>The chosen hide cell, its fire cell, the score and how many candidates were in reach.</summary>
    public sealed record Pick(Vector3 Hide, Vector3 Fire, float Score, int Candidates);

    static float Flat(Vector3 a, Vector3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>
    /// The score of a cell (lower better): <paramref name="walk"/> m + <see cref="ExposureWeight"/> x <paramref name="exposedMetres"/> - <see cref="ProgressWeight"/> x
    /// progress toward <paramref name="threat"/> - <see cref="RiseWeight"/> x rise (0 to <see cref="RiseCap"/>) + the soft spread + the band term.
    /// </summary>
    public static float Score(Vector3 me, Vector3 cell, Vector3 threat, float walk, float exposedMetres, IReadOnlyList<Vector3> teammates, Purpose purpose, float bandMin, float bandMax)
    {
        float progress = Flat(me, threat) - Flat(cell, threat);
        float rise = Math.Clamp(cell.Z - me.Z, 0f, RiseCap);
        float crowd = 0f;
        foreach (var t in teammates) { float d = Flat(t, cell); if (d < SpreadSoft) crowd += SpreadSoft - d; }
        float range = Flat(cell, threat);
        float band = range < bandMin ? bandMin - range : purpose == Purpose.Overwatch && range > bandMax ? range - bandMax : 0f;
        return walk + ExposureWeight * exposedMetres - ProgressWeight * progress - RiseWeight * rise + crowd + BandWeight * band;
    }

    /// <summary>
    /// A fire cell for <paramref name="hide"/>: the nearest graph cell within <see cref="FireReach"/> m (sampled in 8 directions at 1.5 and 3 m, walkable straight from the
    /// hide cell, with room to stand: <see cref="BotCoverMap.Clear"/>) whose chest <paramref name="threatEye"/> sees; null when none. M1 pass 4 (lead 46 ruling 2026-12-03):
    /// at each radius the directions are tried toward the threat first (<see cref="FireOrder"/>), so the usual hit needs fewer rays; deterministic (no clock).
    /// </summary>
    public static Vector3? FireCell(NavGraph graph, CollisionWorld world, Vector3 hide, Vector3 threatEye)
    {
        if (BotApproach.Seen(world, threatEye, hide)) return hide;   // the cell itself sees: it is its own fire cell (the hide test failed for another threat)
        int toward = FireTowards(hide, threatEye);
        foreach (float r in FireRadii)
            for (int i = 0; i < 8; i++)
            {
                int k = FireOrder(toward, i);
                float a = k * MathF.PI / 4f;
                var offset = new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r);
                int n = graph.Nearest(new Vector3(hide.X + offset.X, hide.Y + offset.Y, hide.Z), 0.75f, 1.5f);
                if (n < 0) continue;
                var p = graph.Position(n);
                if (Flat(p, hide) > FireReach + 0.25f || !graph.CanWalk(hide, new Vector2(p.X - hide.X, p.Y - hide.Y))) continue;
                if (BotApproach.Seen(world, threatEye, p) && BotCoverMap.Clear(world, p)) return p;   // M1 fix pass: room to stand on
            }
        return null;
    }

    /// <summary>The one of the 8 fire directions (k x 45 degrees from +X) nearest the bearing from <paramref name="hide"/> to <paramref name="threat"/> (0 when they share a spot).</summary>
    public static int FireTowards(Vector3 hide, Vector3 threat)
    {
        float dx = threat.X - hide.X, dy = threat.Y - hide.Y;
        if (dx * dx + dy * dy < 1e-6f) return 0;
        int k = (int)MathF.Round(MathF.Atan2(dy, dx) / (MathF.PI / 4f));
        return ((k % 8) + 8) % 8;
    }

    /// <summary>The <paramref name="i"/>-th direction tried (0 to 7): <paramref name="toward"/>, then alternately one step either side (+1, -1, +2, -2, +3, -3), then the opposite.</summary>
    public static int FireOrder(int toward, int i)
    {
        int step = (i + 1) / 2;
        int k = i == 0 ? toward : i == 7 ? toward + 4 : i % 2 == 1 ? toward + step : toward - step;
        return ((k % 8) + 8) % 8;
    }

    /// <summary>
    /// The cell for <paramref name="r"/>, or null when none passes. <paramref name="stageMs"/> (optional, <see cref="StageCount"/> long): each stage's wall time (ms) is added
    /// to it (the "fireteam:" log line's search breakdown).
    /// </summary>
    public static Pick? Find(BotCoverMap map, NavGraph graph, CollisionWorld world, Request r, CancellationToken cancel = default, double[]? stageMs = null)
    {
        long mark = System.Diagnostics.Stopwatch.GetTimestamp();
        void Stage(int stage)
        {
            if (stageMs is null) return;
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            stageMs[stage] += (t - mark) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            mark = t;
        }
        var threatEye = r.Threat + new Vector3(0, 0, r.EyeHeight);
        float meToThreat = Flat(r.Me, r.Threat);
        var cheap = new List<(float Score, Vector3 Cell)>();
        int candidates = 0;
        foreach (var c in map.Near(r.Me, SearchRadius, SearchHeight))
        {
            candidates++;
            float d = Flat(c, r.Me);
            if (r.Purpose == Purpose.Bound && (d < BotBound.BoundMin || d > BotBound.BoundMax || meToThreat - Flat(c, r.Threat) < MinProgress)) continue;
            if (r.Excluded?.Invoke(c) == true) continue;
            bool clear = true;
            foreach (var e in r.Enemies) if (Flat(e, c) < EnemyClearance) { clear = false; break; }
            if (!clear) continue;
            foreach (var t in r.Teammates) if (Flat(t, c) < SpreadHard) { clear = false; break; }
            if (!clear) continue;
            cheap.Add((Score(r.Me, c, r.Threat, d, 0f, r.Teammates, r.Purpose, r.BandMin, r.BandMax), c));
        }
        cheap.Sort((a, b) => a.Score.CompareTo(b.Score));
        Stage(StageCheap);
        var passed = new List<(float Score, Vector3 Cell, Vector3 Fire)>();
        for (int i = 0; i < cheap.Count && i < Tested && passed.Count < Passed; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var c = cheap[i].Cell;
            if (!BotCover.Hidden(world, r.ThreatEyes, c)) continue;
            if (FireCell(graph, world, c, threatEye) is not { } fire) continue;
            float d = Flat(c, r.Me);
            float exposed = BotApproach.Exposure(world, threatEye, r.Me, c) * d;
            passed.Add((Score(r.Me, c, r.Threat, d, exposed, r.Teammates, r.Purpose, r.BandMin, r.BandMax), c, fire));
        }
        Stage(StageTest);
        if (passed.Count == 0) return null;
        passed.Sort((a, b) => a.Score.CompareTo(b.Score));
        Pick? best = null;
        for (int i = 0; i < passed.Count && i < Walked; i++)
        {
            var (score, c, fire) = passed[i];
            // M1 pass 3: a walk never scores below its cell's score less the path's goal snap (1.5 m), so a cell that cannot beat the best walked one is not walked.
            if (best is not null && score - 1.5f >= best.Score) break;
            cancel.ThrowIfCancellationRequested();
            var path = graph.FindPath(r.Me, c, 1.5f, WalkExpand);
            if (path is null || path.Partial) continue;
            float walked = score + (path.Length - Flat(c, r.Me));   // the straight walk replaced by the path's length
            if (best is null || walked < best.Score) best = new Pick(c, fire, walked, candidates);
        }
        Stage(StageWalk);
        return best;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using SmNet;
using SmSim;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// Bot rollback milestone R2, Seize sync (owner 2026-12-06: "Seize get flanks and bots fanning out - no more bots beelining to points in straight lines or in stacked groups. Only 1 or 2
/// bots max stand on a point at a time. The others cover the capturing bots or push forward to create space"; owner card 2026-12-06: human teammates on the point count, and with only 1-2
/// bots on a team both may capture). Test script, **ours**. Engine-free rule in <see cref="BotSeizeSync"/>: every bot of a side derives every teammate's point (its team rank, as
/// <see cref="BotSeizePoint"/> does), its capture eagerness (the profile behind its scoreboard name) and whether it is a human, so they agree on who caps without talking. A capper walks to
/// the point; a cover bot to a spot just outside it, a push bot to one farther toward the enemy's side, fanned round the line to the enemy. On the way every bot bends through a via point of
/// the side's map plan (<see cref="BotMapPlan.ViaFor"/>, the same rule as Annihilation's long chases: left, middle or right by rank; a flanker, by its profile's flank chance per life, an
/// outer one), so a side's bots do not walk the straight line in a group. Annihilation keeps its routes and lanes. <c>--bot-old-seize</c> restores the old walk (every bot onto its point,
/// straight along the path).
/// </summary>
public sealed partial class ClassicBotBrain
{
    bool? _botOldSeize;
    /// <summary><c>--bot-old-seize</c> (restore switch): no Seize sync.</summary>
    bool BotOldSeize => _botOldSeize ??= CmdFlag("bot-old-seize");
    /// <summary>Metres from a support spot at which the bot holds it (ours).</summary>
    const float SupportArrived = 2.5f;

    BotSeizeSync.Job _seizeJob;
    int _seizeSlot, _seizeCapTicks, _seizeCoverTicks, _seizePushTicks, _seizeVias;
    readonly List<BotSeizeSync.Mate> _seizeMates = new();

    /// <summary>The bot's job for point <paramref name="best"/> (<see cref="BotSeizeSync.JobFor"/>); a capper with <c>--bot-old-seize</c>.</summary>
    (BotSeizeSync.Job Job, int Slot) BotSeizeJob(PlayerState me, SeizeGroundInfo layout, IReadOnlyList<ControlPointView> points, int best, ControlPointInfo goal)
    {
        if (BotOldSeize || me.Team == Team.None || _config is not { } c) return (BotSeizeSync.Job.Capture, 0);
        bool Wanted(int i) => i < points.Count && (points[i].Owner != me.Team || points[i].Contested || points[i].Progress < 0.999f);
        var home = _namedPoints.TryGetValue(me.Team == Team.SpaceMarines ? "marines" : "chaos", out var area) ? area : me.Position;
        var wanted = Enumerable.Range(0, layout.Points.Length).Where(Wanted).OrderBy(i => V3.Distance(layout.Points[i].Center, home)).ToList();
        var team = _lastOthers.Where(o => o.Team == me.Team && o.PlayerId != me.PlayerId).Append(me).ToList();
        var roster = _client?.Roster ?? [];
        _seizeMates.Clear();
        foreach (var m in team)
        {
            if (!m.Alive && m.PlayerId != me.PlayerId) continue;
            int rank = team.Count(o => o.PlayerId < m.PlayerId);
            int point = wanted.Count == 0 ? -1 : wanted[rank % wanted.Count];
            bool bot;
            float weight;
            if (m.PlayerId == me.PlayerId) { bot = true; weight = ProfilesOn ? Profile.CaptureWeight : 0.5f; }
            else
            {
                var entry = roster.FirstOrDefault(e => e.PlayerId == m.PlayerId);
                string? key = entry.PlayerId == m.PlayerId ? BotProfiles.KeyFromName(c, entry.Name) : null;
                bot = entry.PlayerId != m.PlayerId || entry.SkillStep > 0 || key is not null;   // not on the scoreboard yet: counted as a bot (it never over-fills a point)
                weight = ProfilesOn ? BotProfiles.For(key, Loadouts.ClassOf(c, m.Class)?.Role).CaptureWeight : 0.5f;
            }
            _seizeMates.Add(new BotSeizeSync.Mate(m.PlayerId, bot, m.Position, weight, bot ? point : -1));
        }
        var job = BotSeizeSync.JobFor(me.PlayerId, best, goal.Center, goal.Radius, _seizeMates);
        if (job != (_seizeJob, _seizeSlot))
            GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} seize sync: point {PointLetter(best)} job {job.Job.ToString().ToLowerInvariant()}{(job.Job == BotSeizeSync.Job.Capture ? "" : $" slot {job.Slot}")} " +
                     $"({_seizeMates.Count(m => m.Bot)} bots, {_seizeMates.Count(m => !m.Bot && Flat(m.Position, goal.Center) <= goal.Radius)} humans on the point)");
        (_seizeJob, _seizeSlot) = job;
        if (job.Job == BotSeizeSync.Job.Capture) _seizeCapTicks++; else if (job.Job == BotSeizeSync.Job.Cover) _seizeCoverTicks++; else _seizePushTicks++;
        return job;
    }

    /// <summary>The enemy side's start area (where support spots face), or null when the map names none.</summary>
    V3? BotEnemySide(PlayerState me) => _namedPoints.TryGetValue(me.Team == Team.SpaceMarines ? "chaos" : "marines", out var a) ? a : null;

    NavGraph? _supportGraph;
    readonly Dictionary<(int Point, BotSeizeSync.Job Job, int Slot), V3> _supportStands = new();
    readonly Dictionary<(int Point, BotSeizeSync.Job Job, int Slot), int> _supportShift = new();
    (int Point, BotSeizeSync.Job Job, int Slot) _supportKey = (-1, default, -1);
    int _supportStuck, _seizeSpotsMoved;

    /// <summary>
    /// A support spot for point <paramref name="index"/> (<see cref="BotSeizeSync.SupportSpot"/>), snapped to the navigation graph (the next fan angle when a spot has no cell near;
    /// the unsnapped spot without a graph).
    /// </summary>
    V3 BotSupportStand(int index, ControlPointInfo goal, BotSeizeSync.Job job, int slot, PlayerState me)
    {
        var side = BotEnemySide(me) ?? goal.Center + new V3(0f, 1f, 0f);
        if (_nav is not { } graph) return BotSeizeSync.SupportSpot(goal.Center, goal.Radius, side, job, slot);
        if (!ReferenceEquals(graph, _supportGraph)) { _supportGraph = graph; _supportStands.Clear(); _supportShift.Clear(); }
        var key = (index, job, slot);
        int stuck = _navAgent?.StuckCount ?? 0;
        if (_supportStands.TryGetValue(key, out var stand))
        {
            // R2c (BR-10): a nav stuck report on the way to this spot (not at it) moves the bot's spot on to the next fan angle for the rest of the map.
            if (key != _supportKey) { _supportKey = key; _supportStuck = stuck; }
            if (stuck <= _supportStuck || Flat(me.Position, stand) <= 2.5f) { _supportStuck = stuck; return stand; }
            _supportShift[key] = _supportShift.GetValueOrDefault(key) + 1;
            _supportStuck = stuck; _seizeSpotsMoved++;
            _supportStands.Remove(key);
        }
        _supportKey = key; _supportStuck = stuck;
        int shift = _supportShift.GetValueOrDefault(key);
        stand = BotSeizeSync.SupportSpot(goal.Center, goal.Radius, side, job, slot + shift);
        for (int k = 0; k < BotSeizeSync.FanDegrees.Count; k++)
        {
            var want = BotSeizeSync.SupportSpot(goal.Center, goal.Radius, side, job, slot + shift + k);
            int n = graph.Nearest(want, 5f, Math.Max(goal.HalfHeight, 3f));
            if (n >= 0 && Flat(graph.Position(n), goal.Center) > goal.Radius) { stand = graph.Position(n); break; }
        }
        _supportStands[(index, job, slot)] = stand;
        return stand;
    }

    int _seizeViaKey = int.MinValue;
    V3? _seizeVia;
    double _seizeViaSince;
    bool _seizeViaDone;
    int _seizeViaStuck, _seizeViasDropped;
    readonly HashSet<V3> _seizeBadVias = new();
    BotMapPlan? _seizeBadViasPlan;

    /// <summary>
    /// The via point of the walk to <paramref name="stand"/> (point <paramref name="point"/>, job <paramref name="job"/>): the side's map plan's <see cref="BotMapPlan.ViaFor"/> by rank, a
    /// flanker's an outer one; kept until within <see cref="BotRoamer.PassRadius"/> m or 20 s. Null with <c>--bot-old-seize</c>, without a plan, near the stand or once passed.
    /// </summary>
    V3? BotSeizeVia(PlayerState me, V3 stand, int point, BotSeizeSync.Job job)
    {
        if (BotOldSeize || Plan is not { } plan) return null;
        int key = (point * 8 + (int)job) * 1000 + Math.Max(_botLife, 0);
        if (key != _seizeViaKey)
        {
            _seizeViaKey = key; _seizeViaSince = _connectedFor; _seizeViaDone = false;
            int life = Math.Max(_botLife, 0);
            bool flanker = ProfilesOn && new Random(BotSeed * 7919 + life * 104723 + 11).NextDouble() < Profile.FlankChance;
            int rank = flanker ? (life % 2 == 0 ? 0 : 2) : BotRank(me) + _seizeSlot;
            _seizeVia = plan.ViaFor(me.Position, stand, rank);
            if (!ReferenceEquals(plan, _seizeBadViasPlan)) { _seizeBadViasPlan = plan; _seizeBadVias.Clear(); }
            if (_seizeVia is { } bad && _seizeBadVias.Contains(bad)) _seizeVia = null;   // R2c: a via this bot got stuck on is not taken again
            _seizeViaStuck = _navAgent?.StuckCount ?? 0;
            if (_seizeVia is { } v) { _seizeVias++; NoteIdle($"seize: point {PointLetter(point)} via {v.X:F0},{v.Y:F0},{v.Z:F0}{(flanker ? " (flank)" : "")} (rank {rank})"); }
        }
        if (_seizeViaDone || _seizeVia is not { } via) return null;
        if (Flat(me.Position, via) <= BotRoamer.PassRadius || _connectedFor - _seizeViaSince > 20.0) { _seizeViaDone = true; return null; }
        // R2c (BR-10): a nav stuck report on the way to the via ends the detour (the plain walk to the goal goes on) and the bot skips that via for the rest of the map.
        if ((_navAgent?.StuckCount ?? 0) > _seizeViaStuck)
        {
            _seizeViaDone = true; _seizeBadVias.Add(via); _seizeViasDropped++;
            NoteIdle($"seize: via {via.X:F0},{via.Y:F0},{via.Z:F0} dropped (stuck on the way)");
            return null;
        }
        return via;
    }

    /// <summary>The Seize sync part of the "tactics:" line.</summary>
    string BotSeizeSyncLog => !SeizeGround ? "seize sync -" : BotOldSeize ? "seize sync off" :
        $"seize sync: capper ticks {_seizeCapTicks}, cover {_seizeCoverTicks}, push {_seizePushTicks}, vias {_seizeVias} (dropped {_seizeViasDropped}), spots moved {_seizeSpotsMoved}";
}

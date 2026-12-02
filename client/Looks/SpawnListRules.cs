using System;
using System.Collections.Generic;
using System.Linq;
using SmNet;
using SmSim;

namespace SmClient.Looks;

/// <summary>What a spawn-list row stands for: the side's spawn room, a Teleport Homer carrier, a control point (Seize Ground).</summary>
public enum SpawnRowKind { Default, Homer, Point }

/// <summary>
/// One row of the Classic death screen's spawn list (death screen M3b): its choice, its words, whether it can be picked now (a point the side does not hold cannot), whether it is the
/// picked one (the yellow bar), and whether its timer has run out (it "lights up").
/// </summary>
public readonly record struct SpawnRow(SpawnRowKind Kind, SpawnChoice Choice, string Label, bool Pickable, bool Picked, bool Ready);

/// <summary>The spawn list this frame: the rows in order (the spawn room and the carriers, then the points), the two timers' words, and the picked row's time left (what the fade follows).</summary>
public sealed record SpawnListModel(IReadOnlyList<SpawnRow> Rows, string HomeTimer, string PointTimer, float HomeLeft, float PointLeft, float PickedLeft)
{
    /// <summary>Whether the list has control-point rows (Seize Ground): the rule broken by the point timer is drawn above them.</summary>
    public bool HasPoints => Rows.Any(r => r.Kind == SpawnRowKind.Point);
    /// <summary>The rows above the rule: the spawn room and the carriers.</summary>
    public int TopCount => Rows.Count(r => r.Kind != SpawnRowKind.Point);
}

/// <summary>
/// Death screen M3b (owner rounds 5 and 6 of 2026-12-01: copy the original layout): the Classic death screen's spawn list, engine-free. After the original (PlayerDeathScreen.gfx
/// <c>spawn_list_mc</c>: <c>timer_default_txt</c> above the first row, <c>timer_divider_mc</c>, up to 14 <c>spawn_point_N_mc</c> rows) and the owner's screenshot and words:
/// <list type="bullet">
/// <item>Rows: "Default Spawn" (the side's spawn room), one row per living ally carrying Teleport Homer (the scoreboard's flag; his name), then in Seize Ground one row per control point of the map in map
/// order ("Capture Point A", lettered as the markers). A point the side does not hold is greyed and cannot be picked.</item>
/// <item>Timers: the top one is the spawn room's (and every carrier's) time, the own record's respawn time; the one in the rule above the points is a point's time
/// (<see cref="SpawnTimes.PointLeft"/>: (base + 5 s), times 0.7 with Rapid Deployment, whose home time is the base times 0.6). A row whose timer is out lights up. Shown as "00:02" (minutes and seconds, rounded up).</item>
/// <item>The picked row is the one in effect (<see cref="SpawnChoiceRules.Effective"/>: a pick no longer offered reads as the spawn room). E, Next weapon or the D-pad move it to the next pickable row.</item>
/// </list>
/// The server decides again at the respawn (<see cref="World.SetSpawnChoice"/>, <see cref="SpawnTimes"/>). Words: the original's ("Default Spawn", "Capture Point %1"); a carrier's row is his name (ours).
/// </summary>
public static class SpawnListRules
{
    public const string DefaultLabel = "Default Spawn", PointLabel = "Capture Point ";

    /// <summary>
    /// The list for a dead player. <paramref name="options"/> are the choices offered now (<see cref="SpawnChoiceRules.Options"/>: the pickable rows); <paramref name="points"/> the snapshot's control
    /// points (all of them, held or not; only used in Seize Ground: <paramref name="seize"/>); <paramref name="homerName"/> resolves a carrier's id to his name. <paramref name="respawnLeft"/> is the own
    /// record's respawn time left (the home time's), <paramref name="overtime"/> the seconds dead since it ran out (<see cref="SpawnTimerClock"/>), <paramref name="pointExtra"/> a point's wait past the home time
    /// (<see cref="SpawnTimes.PointExtra(SimConfig, PlayerState)"/>: 5 s, 4 s with Rapid Deployment; 0 with <c>--old-spawn-times</c>).
    /// </summary>
    public static SpawnListModel Build(IReadOnlyList<SpawnChoice> options, bool seize, IReadOnlyList<ControlPointView> points, Func<int, string> homerName, SpawnChoice wanted,
        float respawnLeft, float overtime, float pointExtra)
    {
        var picked = SpawnChoiceRules.Effective(options, wanted);
        float home = MathF.Max(0f, respawnLeft), point = SpawnTimes.PointLeft(respawnLeft, pointExtra, overtime);
        var rows = new List<SpawnRow> { new(SpawnRowKind.Default, SpawnChoice.SpawnRoom, DefaultLabel, true, picked == SpawnChoice.SpawnRoom, home <= 0f) };
        foreach (var o in options)
            if (o.Kind == SpawnChoiceKind.Homer) rows.Add(new(SpawnRowKind.Homer, o, homerName(o.Target), true, picked == o, home <= 0f));
        if (seize)
            for (int i = 0; i < points.Count; i++)
            {
                var c = new SpawnChoice(SpawnChoiceKind.ControlPoint, i);
                bool pickable = options.Contains(c);
                rows.Add(new(SpawnRowKind.Point, c, PointLabel + SpawnChoiceRules.PointLetter(i), pickable, pickable && picked == c, pickable && point <= 0f));
            }
        float pickedLeft = picked.Kind == SpawnChoiceKind.ControlPoint ? point : home;
        return new SpawnListModel(rows, Clock(home), seize && points.Count > 0 ? Clock(point) : "", home, point, pickedLeft);
    }

    /// <summary>
    /// The pick after the picked row among the pickable rows, in the list's order (the spawn room, the carriers, the held points; wrapping; <paramref name="step"/> -1 goes back). The spawn room when
    /// nothing else can be picked.
    /// </summary>
    public static SpawnChoice Next(SpawnListModel list, int step = 1)
    {
        var pickable = list.Rows.Where(r => r.Pickable).Select(r => r.Choice).ToList();
        var current = list.Rows.FirstOrDefault(r => r.Picked).Choice;
        return SpawnChoiceRules.Next(pickable, current, step);
    }

    /// <summary>A timer's words: whole seconds rounded up as minutes and seconds ("00:02", "01:05"); never below "00:00".</summary>
    public static string Clock(float seconds)
    {
        int s = float.IsFinite(seconds) ? (int)MathF.Ceiling(MathF.Max(0f, seconds) - 1e-4f) : 0;
        return $"{s / 60:D2}:{s % 60:D2}";
    }
}

/// <summary>
/// Death screen M3b: the client's count of the seconds a dead player has waited since the own record's respawn time ran out (the point's extra 5 s run on from there; the server counts the same in
/// ticks, <see cref="SpawnTimes"/>). Reset at each death and while the time still runs.
/// Timer fix (lead 44, 2026-12-03): it runs on a monotonic wall clock, not on summed frame times. While the server's time left still runs, each frame projects the moment it runs
/// out (now + the time left) and keeps the earliest projection of the death (a frame that reads a snapshot late only projects later, never earlier); the overtime is the wall time
/// since that moment. A stall (a slow frame, a hitch, a frame-time cap) then changes nothing: the count and the fade keep step with the server, which counts its ticks in real time.
/// Without a projection (the first frame of a death already at 0) the moment is that frame.
/// </summary>
public sealed class SpawnTimerClock
{
    double _runsOutAt = double.PositiveInfinity;
    float _lastLeft = float.PositiveInfinity;
    bool _wasDead;

    public float Overtime { get; private set; }

    /// <summary>One frame: <paramref name="now"/> a monotonic wall clock in seconds (<c>Time.GetTicksMsec() / 1000.0</c>); <paramref name="respawnLeft"/> the own record's time left.</summary>
    public void Step(bool dead, float respawnLeft, double now)
    {
        float left = float.IsFinite(respawnLeft) ? MathF.Max(0f, respawnLeft) : 0f;
        // A new death, or a time left that grows again (only a new death gives that), forgets the old moment.
        if (!dead || !_wasDead || left > _lastLeft + 1e-3f) _runsOutAt = double.PositiveInfinity;
        _wasDead = dead;
        _lastLeft = dead ? left : float.PositiveInfinity;
        if (!dead) { Overtime = 0f; return; }
        if (left > 0f || double.IsPositiveInfinity(_runsOutAt)) _runsOutAt = Math.Min(_runsOutAt, now + left);
        Overtime = left > 0f ? 0f : (float)Math.Max(0.0, now - _runsOutAt);
    }
}

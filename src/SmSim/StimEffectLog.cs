namespace SmSim;

/// <summary>
/// release-aids-61 test aid (E2): one debug line when a player's stim effect starts (<see cref="PlayerState.StimLeft"/> goes above 0) and one when it ends (back to 0, the player died, or the
/// player is gone), with the start and end tick and the effect's length in seconds, so QA can measure the Extended and Faithful lifetimes from a log. The server logs every player, the client its own
/// (predicted) player. Log only: it reads states and changes nothing.
/// </summary>
public sealed class StimEffectLog
{
    readonly Dictionary<int, (uint Start, float Planned, string Item)> _open = new();
    readonly HashSet<int> _seen = new();

    /// <summary>Feeds one tick's states; returns the lines to print (none on most ticks). <paramref name="complete"/>: the states are every player (a player missing from them has left).</summary>
    public List<string> Observe(SimConfig config, uint tick, IEnumerable<PlayerState> players, bool complete = true)
    {
        var lines = new List<string>();
        _seen.Clear();
        foreach (var p in players)
        {
            _seen.Add(p.PlayerId);
            bool on = p.Alive && p.StimLeft > 0f;
            if (on && !_open.ContainsKey(p.PlayerId))
            {
                var item = Loadouts.Equipment(config, p);
                float planned = item?.Stim is { } stim ? Stims.LifetimeOf(config, stim) : p.StimLeft;
                string name = item?.Name ?? "stim";
                _open[p.PlayerId] = (tick, planned, name);
                lines.Add($"tick {tick}: stim effect of player {p.PlayerId} started ({name}, {p.StimLeft:F2} s left, {planned:F2} s lifetime)");
            }
            else if (!on && _open.TryGetValue(p.PlayerId, out var open))
            {
                lines.Add(EndLine(config, tick, p.PlayerId, open, p.Alive ? "expired" : "died"));
                _open.Remove(p.PlayerId);
            }
        }
        if (complete)
            foreach (var id in _open.Keys.Where(id => !_seen.Contains(id)).ToList())
            {
                lines.Add(EndLine(config, tick, id, _open[id], "left"));
                _open.Remove(id);
            }
        return lines;
    }

    static string EndLine(SimConfig config, uint tick, int player, (uint Start, float Planned, string Item) open, string why) =>
        $"tick {tick}: stim effect of player {player} ended ({why}; {open.Item}, started tick {open.Start}, end tick {tick}, lasted {(tick - open.Start) * config.TickSeconds:F2} s of {open.Planned:F2} s lifetime)";
}

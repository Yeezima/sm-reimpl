using SmSim.Extras.LaserSight;

namespace SmSim;

public sealed partial class World
{
    /// <summary>
    /// The lascannon laser sight (docs/added-content.md section 22): where player <paramref name="id"/>'s laser ends for <paramref name="input"/> (the server passes the input it applied last), with
    /// every visible living player as he stands now (and an added mode's enemies, as the shot's aim ray sees them) and this tick's jump poses. The optional visibility predicate is for the
    /// recipient's presentation. Null when the shooter holds no lascannon.
    /// </summary>
    public LaserEnd? LaserSightEnd(int id, PlayerInput input, Func<PlayerState, bool>? visible = null) =>
        _players.TryGetValue(id, out var s) ? LaserSightRules.End(s, input, Config, Collision, ShotTargets(id, _players, _flightNow, visible)) : null;
}

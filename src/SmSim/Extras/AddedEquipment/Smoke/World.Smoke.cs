using SmSim.Extras.AddedEquipment;

namespace SmSim;

/// <summary>
/// The smoke grenade's clouds in the world (stims-1213 T3; docs/added-content.md section 21; Classic Extended only, from <c>AddedEquipmentStep</c>). Each tick: the clouds go when a new round
/// starts (a round's start clears the projectiles too) and when they end; then every detonation of this tick of the smoke grenade (a thrown item named
/// <see cref="AddedEquipmentRules.SmokeName"/>; it deals nothing, <c>AddedEquipmentItems.Smoke</c>) becomes a cloud (<see cref="SmokeRules.CloudAt"/>), the oldest going past
/// <see cref="AddedEquipmentRules.MaxSmokeClouds"/>. The list is the server's; nothing in the simulation reads it (shots, blasts and the blind grenade see through smoke as before): the server
/// sends it (envelope tag 54, kind 2) and the clients draw it and test sight against it (<see cref="SmokeRules"/>).
/// </summary>
public sealed partial class World
{
    readonly List<SmokeCloud> _smokeClouds = new();
    readonly List<(SmokeCloud Cloud, int Owner)> _smokeMade = new();
    ushort _smokeNextId = 1;
    int _smokeRoundsSeen;
    MatchState _smokeStateSeen;

    /// <summary>The smoke clouds now, oldest first (Classic Extended; empty elsewhere).</summary>
    public IReadOnlyList<SmokeCloud> SmokeClouds => _smokeClouds;
    /// <summary>The clouds made this tick and who threw each (for the server's log).</summary>
    public IReadOnlyList<(SmokeCloud Cloud, int Owner)> SmokeCloudsMadeThisTick => _smokeMade;
    /// <summary>Clouds made since the world began.</summary>
    public int SmokeCloudsMade { get; private set; }

    partial void SmokeStep()
    {
        _smokeMade.Clear();
        var state = State;
        if (RoundsBegun != _smokeRoundsSeen || (_smokeStateSeen == MatchState.Countdown && state == MatchState.Playing)) _smokeClouds.Clear();   // a new round (or the countdown's end) clears them
        _smokeRoundsSeen = RoundsBegun;
        _smokeStateSeen = state;
        _smokeClouds.RemoveAll(c => Tick >= c.EndTick);
        for (int d = 0; d < _detonations.Count; d++)
        {
            var det = _detonations[d];
            if (!det.Thrown || det.Weapon < 0 || det.Weapon >= Config.Thrown.Count || !AddedEquipmentRules.IsSmoke(Config.Thrown[det.Weapon])) continue;
            var cloud = SmokeRules.CloudAt(_smokeNextId, det.Position, Tick, Config);
            _smokeNextId = (ushort)(_smokeNextId == ushort.MaxValue ? 1 : _smokeNextId + 1);
            _smokeClouds.Add(cloud);
            _smokeMade.Add((cloud, det.Owner));
            SmokeCloudsMade++;
            if (_smokeClouds.Count > AddedEquipmentRules.MaxSmokeClouds) _smokeClouds.RemoveAt(0);
        }
    }
}

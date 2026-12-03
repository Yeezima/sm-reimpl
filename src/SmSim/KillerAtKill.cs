using System.Collections.Generic;

namespace SmSim;

/// <summary>
/// Death screen redesign M4 (protocol 96; owner round 4, 2026-12-01): the killer as he stood at the end of the tick that killed <paramref name="Victim"/> (death
/// <paramref name="Sequence"/>), for the victim's killer panel. <paramref name="Health"/> and <paramref name="Shield"/> are his points after every hit of that tick
/// (simulation units, the own bar's), <paramref name="HealthMax"/> and <paramref name="ShieldMax"/> his body's maxima then (<see cref="Loadouts.Body"/>, so a perk that
/// changes them is exact), <paramref name="Perk1"/> and <paramref name="Perk2"/> the perks in effect (<see cref="Loadouts.PerkIndex"/>; -1 none), <paramref name="Equipment"/>
/// his equipment slot (the thrown item, <see cref="Loadouts.EquipmentIndex(SimConfig, PlayerState)"/>: an index into <see cref="SimConfig.Thrown"/>; -1 none; the original card's third item),
/// <paramref name="Distance"/> metres between his position and the victim's after the tick, and <paramref name="Alive"/> whether he still lived then. A killer who died
/// at or before the kill tick (a trade, a grenade thrown before his own death) has <paramref name="Alive"/> false and zero points. A killer who has left the world gets no record
/// (lead 44, 2026-12-03: nothing true to show). Known limit: a killer who died and respawned before his projectile killed reads as alive, with his new body's points
/// (the kill does not carry its projectile's launch tick).
/// </summary>
public readonly record struct KillerAtKill(int Sequence, int Killer, int Victim, float Health, float Shield, float HealthMax, float ShieldMax, int Perk1, int Perk2, float Distance, bool Alive, int Equipment = -1);

public sealed partial class World
{
    readonly List<KillerAtKill> _killers = new();

    /// <summary>The killer's state for the deaths still in <see cref="KillLog"/> that another player caused (the victim's killer panel; protocol 96), oldest first.</summary>
    public IReadOnlyList<KillerAtKill> KillersAtKill => _killers;

    /// <summary>The killer's state at death <paramref name="sequence"/> (the full sequence, not the wire's 16 bits), or null: no other player caused it, or it left the log.</summary>
    public KillerAtKill? KillerAtKillOf(int sequence)
    {
        for (int i = _killers.Count - 1; i >= 0; i--)
        {
            if (_killers[i].Sequence == sequence) return _killers[i];
            if (_killers[i].Sequence < sequence) break;
        }
        return null;
    }

    /// <summary>Called by <see cref="ResolveDeaths"/> for each death, after every hit of the tick: records the killer's state when another player killed.</summary>
    internal void NoteKillerAtKill(in KillEvent e, PlayerState victim)   // internal: KillInfoTests pins the left-killer guard (no public path removes a killer while his damage still lands)
    {
        if (e.Killer <= 0 || e.Killer == e.Victim) return;
        KillerAtKill k;
        if (_players.TryGetValue(e.Killer, out var by))
        {
            bool alive = by.Alive;
            var body = Loadouts.Body(Config, by);
            k = new KillerAtKill(e.Sequence, e.Killer, e.Victim, alive ? by.Health : 0f, alive ? by.Shield : 0f, body.HealthMax, body.ShieldMax,
                Loadouts.PerkIndex(Config, by, 1), Loadouts.PerkIndex(Config, by, 2), System.Numerics.Vector3.Distance(by.Position, victim.Position), alive, Loadouts.EquipmentIndex(Config, by));
        }
        else return;   // he left the world before his projectile killed: no record, so the victim's card shows no killer rows rather than a made-up slain killer
        _killers.Add(k);
        // Kept as long as the death is in the kill log.
        int oldest = _killLog.Count > 0 ? _killLog[0].Sequence : int.MaxValue;
        int drop = 0;
        while (drop < _killers.Count && _killers[drop].Sequence < oldest) drop++;
        if (drop > 0) _killers.RemoveRange(0, drop);
    }
}

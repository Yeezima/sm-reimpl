using SmSim.Extras.AddedEquipment;

namespace SmSim;

/// <summary>
/// The stealth field in the world (stims-1213 T4; docs/added-content.md section 21; Classic Extended only, from <c>AddedEquipmentStep</c>, after every attack of the tick and before its deaths).
/// The field itself is the server's: what it hides is the server's choice of records per recipient (<c>GameServer.StealthSnapshotRecords</c>); nothing in the simulation treats a stealthed player
/// differently (he is shot, blasted and collided with as before). Each tick, for every player:
/// <list type="bullet">
/// <item>Activation: his item is the stealth field and its count fell this tick (the core's release, 0.3 s after the press, spent it and started its 30 s cooldown): a field from this tick for
/// <see cref="AddedEquipmentTuning.StealthSeconds"/>.</item>
/// <item>End: its time ran out; he died; a round began; or he started an attack: a shot or launched projectile of this tick, or <see cref="StealthRules.AttackStarted"/>. Using equipment, reloading,
/// switching, sprinting, jumping, picking up and taking damage do not end it.</item>
/// <item>Charge back: the item is ready again (count 1) when its cooldown has run out.</item>
/// <item>Kill reset: an enemy kill of the last tick (not a suicide or a team kill) within <see cref="AddedEquipmentTuning.StealthKillWindow"/> of his latest field's start makes the item ready at
/// once (cooldown 0, count 1), once per field, and ends the field if it still runs (the owner, 2026-12-14, decisions/2026-12-14-stims-timers-lowpoly-row.md: "Reset ends the field").</item>
/// </list>
/// </summary>
public sealed partial class World
{
    readonly Dictionary<int, StealthField> _stealth = new();
    readonly Dictionary<int, (StealthField Field, bool Reset)> _stealthLatest = new();
    readonly List<StealthField> _stealthStarted = new();
    readonly List<(StealthField Field, StealthEnd Why, string? Attack)> _stealthEnded = new();
    readonly List<(int Player, int Victim, uint KillTick)> _stealthResets = new();
    readonly List<int> _stealthIds = new();
    int _stealthRoundsSeen;

    /// <summary>The live stealth fields by player (Classic Extended; empty elsewhere).</summary>
    public IReadOnlyDictionary<int, StealthField> StealthFields => _stealth;
    /// <summary>Whether player <paramref name="id"/> is stealthed now.</summary>
    public bool Stealthed(int id) => _stealth.ContainsKey(id);
    /// <summary>The fields started this tick (the server's activation flash and log).</summary>
    public IReadOnlyList<StealthField> StealthStartedThisTick => _stealthStarted;
    /// <summary>The fields ended this tick, why, and the attack that ended one.</summary>
    public IReadOnlyList<(StealthField Field, StealthEnd Why, string? Attack)> StealthEndedThisTick => _stealthEnded;
    /// <summary>The kill resets of this tick: who, whose kill, its tick.</summary>
    public IReadOnlyList<(int Player, int Victim, uint KillTick)> StealthResetsThisTick => _stealthResets;

    partial void StealthStep()
    {
        _stealthStarted.Clear(); _stealthEnded.Clear(); _stealthResets.Clear();
        bool newRound = RoundsBegun != _stealthRoundsSeen;
        _stealthRoundsSeen = RoundsBegun;
        if (newRound)
        {
            foreach (var f in _stealth.Values) _stealthEnded.Add((f, StealthEnd.Round, null));
            _stealth.Clear();
        }
        _history.TryGetValue(Tick - 1, out var before);
        _stealthIds.Clear();
        _stealthIds.AddRange(_players.Keys);
        foreach (int id in _stealthIds)
        {
            var now = _players[id];
            var was = before is not null && before.TryGetValue(id, out var b) ? b : now;
            // The live field: out of time, death, or an attack.
            if (_stealth.TryGetValue(id, out var field))
            {
                StealthEnd? why = null; string? attack = null;
                if (!now.Alive) why = StealthEnd.Death;
                else if (ShotThisTick(id)) { why = StealthEnd.Attack; attack = "shot"; }
                else if (StealthRules.AttackStarted(was, now) is { } a) { why = StealthEnd.Attack; attack = a; }
                else if (was.Rush == RushPhase.None && _rushes.Exists(rush => rush.Player == id)) { why = StealthEnd.Attack; attack = "rush"; }
                else if (Tick >= field.EndTick) why = StealthEnd.Expired;
                if (why is { } w) { _stealth.Remove(id); _stealthEnded.Add((field, w, attack)); }
            }
            var item = Loadouts.Equipment(Config, now);
            if (!AddedEquipmentRules.IsStealth(item) || !now.Alive) continue;
            // Activation: the stealth item spent this tick.
            if (now.Grenades < was.Grenades && AddedEquipmentRules.IsStealth(Loadouts.Equipment(Config, was)))
            {
                var started = new StealthField(id, Tick, Tick + (uint)AddedEquipmentRules.Ticks(Config, Config.AddedEquipmentTuning.StealthSeconds));
                _stealth[id] = started;
                _stealthLatest[id] = (started, false);
                _stealthStarted.Add(started);
            }
            // Kill reset: an enemy kill of the last tick within the latest field's window, once per field.
            if (_stealthLatest.TryGetValue(id, out var latest) && !latest.Reset)
                foreach (var k in _recentKills)
                {
                    if (k.Tick != Tick - 1 || k.Killer != id || k.Victim == id || !StealthRules.InKillWindow(latest.Field, k.Tick, Config)) continue;
                    if (!_players.TryGetValue(k.Victim, out var victim) || !Hostile(now.Team, victim.Team)) continue;   // not a team kill (a victim who left counts as none)
                    now = now with { Grenades = Math.Max(now.Grenades, 1), GrenadeCooldown = 0f };
                    _players[id] = now;
                    _stealthLatest[id] = (latest.Field, true);
                    _stealthResets.Add((id, k.Victim, k.Tick));
                    if (_stealth.Remove(id, out var running)) _stealthEnded.Add((running, StealthEnd.Kill, null));   // the owner, 2026-12-14: "Reset ends the field"
                    break;
                }
            // Charge back: the cooldown ran out with the item spent.
            if (now.Grenades <= 0 && now.GrenadeCooldown <= 0f) _players[id] = now with { Grenades = 1 };
        }
        // Players gone from the world lose their field.
        if (_stealth.Count > 0)
            foreach (int id in _stealth.Keys.ToList())
                if (!_players.ContainsKey(id)) { _stealthEnded.Add((_stealth[id], StealthEnd.Death, null)); _stealth.Remove(id); }
    }

    bool ShotThisTick(int id)
    {
        foreach (var s in _shots) if (s.Shooter == id) return true;
        return false;
    }
}

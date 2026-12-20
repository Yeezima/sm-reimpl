using SmSim.Extras.AddedEquipment;

namespace SmSim;

/// <summary>An added overshield layer: who, the layer left and its full size (armour points), the server ticks of its release and of its end at the latest.</summary>
public readonly record struct OvershieldLayer(int Player, float Left, float Full, uint StartTick, uint EndTick);

/// <summary>
/// The overshield in the world (stims-1213 T5; docs/added-content.md section 21; the owner 2026-12-13: "an overshield - 200% armor for 10 seconds", cards "Extra shield = full armour", "1 per life";
/// Classic Extended only, from <c>AddedEquipmentStep</c>, after the tick's attacks and before its deaths). The layer is armour above the bar (the Warfront overshield's representation, kept by
/// <see cref="SimConfig.KeepsOvershield"/> under the gate), so the core's damage takes it first with no core change:
/// <list type="bullet">
/// <item>Release (the item spent, 0.3 s after the press): a layer of the class's full armour (<c>Loadouts.Body(c, s).ShieldMax</c>, perks included) is added on top of the armour he has.</item>
/// <item>Each tick: the armour he lost since the last tick comes off the layer first (the core took it from <c>Shield</c>); armour he regenerates fills the bar under it as the core allows.</item>
/// <item>End: after <see cref="AddedEquipmentTuning.OvershieldSeconds"/> (what is left of the layer is taken away), when it is shot off, at death or a round's start.</item>
/// <item>One per life: the item (1 carried, 1 at spawn, no drop refill) comes back only with a respawn.</item>
/// </list>
/// </summary>
public sealed partial class World
{
    readonly Dictionary<int, (OvershieldLayer Layer, float LastShield)> _overshield = new();
    readonly List<OvershieldLayer> _overshieldStarted = new();
    readonly List<(OvershieldLayer Layer, string Why)> _overshieldEnded = new();
    readonly List<int> _overshieldIds = new();

    /// <summary>The live overshield layers by player (Classic Extended; empty elsewhere).</summary>
    public IEnumerable<OvershieldLayer> OvershieldLayers => _overshield.Values.Select(v => v.Layer);
    /// <summary>Player <paramref name="id"/>'s layer as a fraction of its full size (0 without one).</summary>
    public float OvershieldFraction(int id) => _overshield.TryGetValue(id, out var v) && v.Layer.Full > 0f ? Math.Clamp(v.Layer.Left / v.Layer.Full, 0f, 1f) : 0f;
    /// <summary>The layers started this tick and those ended this tick with why (the server's log).</summary>
    public IReadOnlyList<OvershieldLayer> OvershieldStartedThisTick => _overshieldStarted;
    public IReadOnlyList<(OvershieldLayer Layer, string Why)> OvershieldEndedThisTick => _overshieldEnded;

    partial void ExtrasRoundStarting()
    {
        foreach (var (id, current) in _overshield)
        {
            if (_players.TryGetValue(id, out var player) && player.Alive)
            {
                float lost = MathF.Max(0f, current.LastShield - player.Shield);
                float left = MathF.Max(0f, current.Layer.Left - lost);
                _players[id] = player with { Shield = MathF.Max(0f, player.Shield - left) };
            }
            _overshieldEnded.Add((current.Layer, "round"));
        }
        _overshield.Clear();
    }

    partial void OvershieldStep()
    {
        _overshieldStarted.Clear(); _overshieldEnded.Clear();
        _history.TryGetValue(Tick - 1, out var before);
        _overshieldIds.Clear();
        _overshieldIds.AddRange(_players.Keys);
        foreach (int id in _overshieldIds)
        {
            var now = _players[id];
            var was = before is not null && before.TryGetValue(id, out var b) ? b : now;
            if (_overshield.TryGetValue(id, out var live))
            {
                var layer = live.Layer;
                if (!now.Alive) { _overshield.Remove(id); _overshieldEnded.Add((layer, "death")); }
                else
                {
                    float lost = MathF.Max(0f, live.LastShield - now.Shield);
                    layer = layer with { Left = MathF.Max(0f, layer.Left - lost) };
                    if (layer.Left <= 0f) { _overshield.Remove(id); _overshieldEnded.Add((layer, "shot off")); }
                    else if (Tick >= layer.EndTick)
                    {
                        var body = Loadouts.Body(Config, now);
                        now = now with { Shield = Math.Clamp(now.Shield - layer.Left, 0f, body.ShieldMax) };
                        _players[id] = now;
                        _overshield.Remove(id); _overshieldEnded.Add((layer, "expired"));
                    }
                    else _overshield[id] = (layer, now.Shield);
                }
            }
            if (!now.Alive || !AddedEquipmentRules.IsOvershield(Loadouts.Equipment(Config, now))) continue;
            // Release: the item spent this tick.
            if (now.Grenades < was.Grenades && AddedEquipmentRules.IsOvershield(Loadouts.Equipment(Config, was)))
            {
                float full = Loadouts.Body(Config, now).ShieldMax;
                if (full <= 0f) continue;
                var layer = new OvershieldLayer(id, full, full, Tick, Tick + (uint)AddedEquipmentRules.Ticks(Config, Config.AddedEquipmentTuning.OvershieldSeconds));
                now = now with { Shield = now.Shield + full };
                _players[id] = now;
                _overshield[id] = (layer, now.Shield);
                _overshieldStarted.Add(layer);
            }
        }
        if (_overshield.Count > 0)
            foreach (int id in _overshield.Keys.ToList())
                if (!_players.ContainsKey(id)) { _overshieldEnded.Add((_overshield[id].Layer, "left")); _overshield.Remove(id); }
    }
}

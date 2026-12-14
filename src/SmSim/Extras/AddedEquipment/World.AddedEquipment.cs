using SmSim.Extras.AddedEquipment;

namespace SmSim;

/// <summary>
/// The added equipment in the world (stims-1213 T2, the shared frame; docs/added-content.md section 21): once a tick from the <c>ExtrasStep</c> dispatcher (after every player's shots,
/// throws, strikes and blasts of the tick, before the deaths resolve), and only under <see cref="AddedEquipmentRules.On"/>, each item's own step in a fixed order: the smoke grenade's clouds,
/// the stealth field, the overshield. Each is a partial method its own task implements in <c>Smoke/</c>, <c>Stealth/</c> or <c>Overshield/</c> beside this file; unimplemented, it compiles away.
/// The items themselves (counts, cooldowns, the self-use times) are the match config's (<c>SmContent.Extras.AddedEquipment.AddedEquipmentItems</c>); the core throw spends them and starts
/// their cooldown at the release, and launches nothing for a self-use item (<see cref="ThrownSpec.LaunchesNothing"/>).
/// </summary>
public sealed partial class World
{
    /// <summary>Whether this match plays the added equipment (<see cref="AddedEquipmentRules.On"/> of its config).</summary>
    public bool AddedEquipmentOn => AddedEquipmentRules.On(Config.Extras);

    partial void AddedEquipmentStep()
    {
        if (!AddedEquipmentOn) return;
        SmokeStep();   // Smoke/: this tick's smoke detonations become clouds; old clouds go
        StealthStep();   // Stealth/: releases, attack ends, the charge back and the kill reset
        OvershieldStep();   // Overshield/: releases, the layer's ledger and its end
    }

    partial void SmokeStep();
    partial void StealthStep();
    partial void OvershieldStep();
}

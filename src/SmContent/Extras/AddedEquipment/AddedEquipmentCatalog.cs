using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmContent.Extras.AddedEquipment;

/// <summary>
/// The added equipment in the customizer catalogue (stims-1213 T6; docs/added-content.md section 21; the owner-approved Armoury mockups equip-ui-1213 01-03 and their card texts, 2026-12-13): the three
/// items' rows after the data's equipment (Frag Grenades, Blind Grenades, Combat Stimulants) of every Space Marine and Chaos class, in the order Smoke Grenades, Stealth Field, Overshield; the Ork
/// Boy's list is unchanged. Reached from <c>PerkCatalog.ExtrasItems</c> only for a profile that plays them (<see cref="AddedEquipmentRules.On"/>, Classic Extended). The card numbers are the
/// hashed tunables'. tuning-panel M3e: the cards show the build's defaults (<c>Default*</c>), not a developer server's live edits (the customizer has no match config).
/// </summary>
public static class AddedEquipmentCatalog
{
    /// <summary>The rows (name, title, card text) in the lists' order.</summary>
    public static readonly IReadOnlyList<LoadoutItem> Items =
    [
        new(AddedEquipmentRules.SmokeName, "equipment", "Smoke Grenades",
            $"Bursts into a thick cloud {AddedEquipmentRules.DefaultSmokeRadius * 2f:0} metres across that nobody can see through. No damage. The cloud thins after {AddedEquipmentRules.DefaultSmokeOpaqueSeconds:0} seconds. Carry 2, start with 1.",
            1, true, null, null),
        new(AddedEquipmentRules.StealthName, "equipment", "Stealth Field",
            $"Invisible and silent to enemies for {AddedEquipmentRules.DefaultStealthSeconds:0} seconds. Attacking ends it. Recharges in {AddedEquipmentRules.StealthCooldown:0} seconds; a kill within {AddedEquipmentRules.DefaultStealthKillWindow:0} seconds of activating recharges it at once.",
            1, true, null, null),
        new(AddedEquipmentRules.OvershieldName, "equipment", "Overshield",
            $"A second armour layer, as strong as your full armour, for {AddedEquipmentRules.DefaultOvershieldSeconds:0} seconds. It takes hits before your armour. Once per life.",
            1, true, null, null),
    ];

    /// <summary><paramref name="catalog"/> with the rows at the end of every Space Marine and Chaos class's equipment list (a class that has them already is left alone).</summary>
    public static PerkCatalog Catalog(PerkCatalog catalog) =>
        catalog.WithClasses(c => (c.Race == CustomizationCatalog.SpaceMarine || c.Race == CustomizationCatalog.Chaos)
            && !c.Equipment.Items.Any(i => AddedEquipmentRules.IsAdded(i.Name))
            ? c with { Equipment = c.Equipment with { Items = [.. c.Equipment.Items, .. Items] } } : c);
}

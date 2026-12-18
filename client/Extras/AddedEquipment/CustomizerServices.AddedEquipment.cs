using SmContent.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmClient.Customizer;

/// <summary>
/// The added equipment in the customizer's Join plan (stims-1213 T6; the T2 report's open item): the front end plans a Join with the data's configuration, which lacks the three items, so a slot that
/// carries the smoke grenade, stealth field or overshield would send the default equipment. Under the Classic Extended profile (<see cref="AddedEquipmentRules.On"/>; never in a match, whose own
/// configuration has them already) the configuration is the one given with the items appended as the match tuning appends them (<see cref="AddedEquipmentItems.Append"/>: at the end of every
/// Space Marine and Chaos list, so the list index is the server's). Every other profile is untouched: the Faithful page never has them, so a saved pick joins there with the class's default.
/// </summary>
public sealed partial class CustomizerServices
{
    readonly object _addedEquipmentLock = new();
    (SimConfig From, SimConfig With)? _addedEquipmentConfig;

    void AddedEquipmentConfig(ref SimConfig? config)
    {
        if (config is null || InMatch || MadeForMatch || !AddedEquipmentRules.On(Content)) return;
        lock (_addedEquipmentLock)
        {
            if (_addedEquipmentConfig is { } known && ReferenceEquals(known.From, config)) { config = known.With; return; }
        }
        var with = AddedEquipmentItems.Append(config, null);
        lock (_addedEquipmentLock) _addedEquipmentConfig = (config, with);
        config = with;
    }
}

using SmSim.Extras.Musou.Arsenal;

namespace SmSim;

/// <summary>
/// The fireteam rules' added-content part (docs/added-content.md): the one implementation of <see cref="ExtrasCoverWeapon"/>. Classic's autocannon (Extended only, owner
/// 2026-12-01: "Prefer covering fire: lascannon, heavy bolter, autocannon, Stalker, launcher") prefers covering fire; a faithful match never carries it.
/// </summary>
public static partial class BotFireteam
{
    static partial void ExtrasCoverWeapon(SimConfig config, string wargear, ref bool cover)
    {
        if (config.Extras.HasFlag(ContentExtras.Autocannon) && (ArsenalRules.IsAutocannon(wargear) || BotLoadouts.Matches(wargear, "exotic_auto_cannon"))) cover = true;   // the Chaos twin by its stem
    }
}

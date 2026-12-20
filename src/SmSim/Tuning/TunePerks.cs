namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md): one editable value of a perk's copy of an item: an item row of the catalog (<paramref name="Row"/>) at a target of its list and the perk's variant index
/// there, with the item's display name. The Perks tab lists these.
/// </summary>
public sealed record TunePerkSlot(TuneRow Row, ushort Target, byte Variant, string ItemName);

/// <summary>
/// tuning-panel M3b: the perk slots the Perks tab lists, computed on the join config (so a slot stays listed after its value is edited back to the base's). A perk's slots are
/// <list type="bullet">
/// <item>every list row with perk variants (<see cref="TuneRow.VariantNames"/>: the weapon, thrown-item, melee and jump-pack rows, and the perk-penetration rows) at each target whose variant needs the
/// perk's upgrade string (alone or with another perk's: a pair's copy is listed under both perks), where the copy has the field and its value differs from the base's (a field the perk did not
/// change is the base's and is edited on the item's own tab: the copy follows it, <see cref="TuneCarry"/>);</item>
/// <item>every list row of the Perks tab without variants whose target is named by the upgrade string (the blueprint upgrades), at the base variant, where it applies.</item>
/// </list>
/// Global rows (the Perks host-rule mirror, Rapid Deployment's rows) are not a perk's slots: the tab shows them on their own. A perk without an upgrade string has no slots.
/// </summary>
public static class TunePerks
{
    /// <summary>The perk indices that have at least one slot (<see cref="SlotsOf"/>), in perk order.</summary>
    public static IReadOnlyList<int> Tunable(SimConfig join, TuneCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(join);
        ArgumentNullException.ThrowIfNull(catalog);
        var list = new List<int>();
        for (int p = 0; p < join.Perks.Count; p++) if (SlotsOf(join, catalog, p).Count > 0) list.Add(p);
        return list;
    }

    /// <summary>The slots of perk <paramref name="perk"/> in catalog order, then target and variant order; empty for a perk outside the config's list or without an upgrade string.</summary>
    public static IReadOnlyList<TunePerkSlot> SlotsOf(SimConfig join, TuneCatalog catalog, int perk)
    {
        ArgumentNullException.ThrowIfNull(join);
        ArgumentNullException.ThrowIfNull(catalog);
        if (perk < 0 || perk >= join.Perks.Count || join.Perks[perk].UpgradeString is not { Length: > 0 } upgrade) return [];
        var slots = new List<TunePerkSlot>();
        foreach (var row in catalog.Rows)
        {
            if (!row.IsList || row.ReadOnly || (row.Loaded is { } loaded && !loaded(join))) continue;
            var names = row.TargetNames!(join);
            int targets = Math.Min(names.Count, TuneEntry.GlobalTarget);
            if (row.VariantNames is { } variantNames)
            {
                for (int t = 0; t < targets; t++)
                {
                    var variants = variantNames(join, t);
                    for (int v = 0; v < variants.Count && v < TuneEntry.BaseVariant; v++)
                    {
                        var upgrades = variants[v].Split('+');
                        if (!upgrades.Contains(upgrade, StringComparer.OrdinalIgnoreCase)) continue;
                        float value = row.Get(join, t, v);
                        if (float.IsNaN(value)) continue;   // the copy has no such field
                        if (PierceShadowed(join, row, t, v, upgrades)) continue;   // M3 review B2: Pierces.Of reads the copy's perk entry, not its own penetration
                        if (row.Applies(join, t) && row.Get(join, t, TuneEntry.BaseVariant) == value) continue;   // the base's value: edited on the item's tab
                        slots.Add(new TunePerkSlot(row, (ushort)t, (byte)v, ItemName(join, names[t], upgrades, upgrade)));
                    }
                }
            }
            else if (row.Tab == TuneTab.Perks)
            {
                for (int t = 0; t < targets; t++)
                    if (string.Equals(names[t], upgrade, StringComparison.OrdinalIgnoreCase) && row.Applies(join, t))
                        slots.Add(new TunePerkSlot(row, (ushort)t, TuneEntry.BaseVariant, "Player"));
            }
        }
        return slots;
    }

    /// <summary>
    /// M3 review B2: a weapon penetration row (<c>weapon/{target}/pierce_*</c>) at a perk copy that carries a perk penetration entry for one of its own upgrades: a holder of that copy shoots with the
    /// entry (<see cref="Pierces.Of"/>), never with the copy's own penetration, so that slot would change nothing; the entry is edited by the <c>perkpierce</c> rows.
    /// </summary>
    static bool PierceShadowed(SimConfig c, TuneRow row, int t, int v, string[] upgrades) =>
        row.Key.StartsWith("weapon/", StringComparison.Ordinal) && row.Key.Contains("/pierce_", StringComparison.Ordinal) && t < c.Weapons.Count && v < c.Weapons[t].Variants.Count
        && c.Weapons[t].Variants[v].Spec.PerkPierces.Any(e => upgrades.Contains(e.Upgrade, StringComparer.OrdinalIgnoreCase));

    /// <summary>An item's display name (<see cref="PerkValues.ItemName"/>, a composite target's part after a colon), and for a pair's copy the other perk's name.</summary>
    static string ItemName(SimConfig c, string target, string[] upgrades, string upgrade)
    {
        var (wargear, part) = TuneTargets.Split(target);
        string name = PerkValues.ItemName(wargear);
        if (part is not null) name += ": " + part;
        var others = upgrades.Where(u => !string.Equals(u, upgrade, StringComparison.OrdinalIgnoreCase)).Select(u => PerkOf(c, u)).ToArray();
        return others.Length == 0 ? name : $"{name} (with {string.Join(", ", others)})";
    }

    static string PerkOf(SimConfig c, string upgrade) =>
        c.Perks.FirstOrDefault(p => string.Equals(p.UpgradeString, upgrade, StringComparison.OrdinalIgnoreCase)) is { } p ? Perks.NameOf(p) : upgrade;
}

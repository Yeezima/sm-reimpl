namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md): one editable value of a perk's copy of an item: an item row of the catalog (<paramref name="Row"/>) at a target of its list and the perk's variant index
/// there, with the item's display name. The Perks tab lists these.
/// </summary>
public sealed record TunePerkSlot(TuneRow Row, ushort Target, byte Variant, string ItemName);

/// <summary>
/// tuning-panel M3: the perk-slot API the Perks tab builds on. Declared by the interface commit (M3-0) with empty results; task M3b fills it (it projects the item rows at the variant index for the
/// perks whose copy differs from the base in that field, computed on the join config) and owns this file.
/// </summary>
public static class TunePerks
{
    /// <summary>The perk indices that have at least one slot (<see cref="SlotsOf"/>), in perk order. Empty until M3b.</summary>
    public static IReadOnlyList<int> Tunable(SimConfig join, TuneCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(join);
        ArgumentNullException.ThrowIfNull(catalog);
        return [];
    }

    /// <summary>The slots of perk <paramref name="perk"/>: every row and target its copies can be edited at. Empty until M3b.</summary>
    public static IReadOnlyList<TunePerkSlot> SlotsOf(SimConfig join, TuneCatalog catalog, int perk)
    {
        ArgumentNullException.ThrowIfNull(join);
        ArgumentNullException.ThrowIfNull(catalog);
        return [];
    }
}

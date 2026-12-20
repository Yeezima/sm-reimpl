namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md): the Perks tab's rows (blueprint upgrades and the Perks host-rule mirror; perk copies of item rows come from <see cref="TunePerks"/>). Registered in <see cref="CoreRows"/> by the interface commit (M3-0) with no rows; task M3b adds them
/// (ids 900..999) and owns this file.
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of this family's rows (ids 900..999).</summary>
    public const ushort PerksFirstId = 900;

    /// <summary>This family's rows (none yet).</summary>
    internal static IEnumerable<TuneRow> PerkRows()
    {
        yield break;
    }
}

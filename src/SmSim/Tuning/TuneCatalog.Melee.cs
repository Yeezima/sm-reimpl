namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md): the Melee &amp; actions tab's rows (strikes, charges, jump-pack attacks and the general melee values; the ledge-hop ease on the Movement tab). Registered in <see cref="CoreRows"/> by the interface commit (M3-0) with no rows; task M3a adds them
/// (ids 700..899) and owns this file.
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of this family's rows (ids 700..899).</summary>
    public const ushort MeleeFirstId = 700;

    /// <summary>This family's rows (none yet).</summary>
    internal static IEnumerable<TuneRow> MeleeRows()
    {
        yield break;
    }
}

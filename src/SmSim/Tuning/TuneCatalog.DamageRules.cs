namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md): the Damage rules tab's rows (global rules and the friendly-fire mirror). Registered in <see cref="CoreRows"/> by the interface commit (M3-0) with no rows; task M3d adds them
/// (ids 1200..1299) and owns this file.
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of this family's rows (ids 1200..1299).</summary>
    public const ushort DamageRulesFirstId = 1200;

    /// <summary>This family's rows (none yet).</summary>
    internal static IEnumerable<TuneRow> DamageRuleRows()
    {
        yield break;
    }
}

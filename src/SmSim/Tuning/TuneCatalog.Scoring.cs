namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md): the Scoring &amp; pickups tab's editable rows (savior window, long-shot distance, control-point spawn extra, pickups; the Rapid Deployment rows on the Perks tab). The M1 read-only mirrors (ids 100..107) stay in <see cref="CoreRows"/>. Registered in <see cref="CoreRows"/> by the interface commit (M3-0) with no rows; task M3d adds them
/// (ids 1300..1499) and owns this file.
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of this family's rows (ids 1300..1499).</summary>
    public const ushort ScoringFirstId = 1300;

    /// <summary>This family's rows (none yet).</summary>
    internal static IEnumerable<TuneRow> ScoringRows()
    {
        yield break;
    }
}

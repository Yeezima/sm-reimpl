namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md): the Movement &amp; jump pack tab's rows (speeds, sprint ramp, jump packs, evades, landing blasts). Registered in <see cref="CoreRows"/> by the interface commit (M3-0) with no rows; task M3c adds them
/// (ids 1000..1199) and owns this file.
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of this family's rows (ids 1000..1199).</summary>
    public const ushort MovementFirstId = 1000;

    /// <summary>This family's rows (none yet).</summary>
    internal static IEnumerable<TuneRow> MovementRows()
    {
        yield break;
    }
}

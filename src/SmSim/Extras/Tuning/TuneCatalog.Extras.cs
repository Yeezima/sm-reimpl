namespace SmSim;

/// <summary>
/// tuning-panel (brief tuning-panel v1; docs/added-content.md): the tuning catalog's added-content part, the one implementation of <see cref="ExtrasTuneRows"/>. Added content's rows
/// (Extended equipment, stims, smoke, stealth, overshield, the Ork's body and weapons) are appended here with scope <see cref="TuneScope.Extras"/>, ids from
/// <see cref="ExtrasFirstId"/> and a <see cref="TuneRow.Loaded"/> test on their flag, so under <c>--content faithful</c> they are hidden and refused and an extras-off build has none.
/// M1 adds no row; M3e fills it.
/// </summary>
public sealed partial class TuneCatalog
{
    static partial void ExtrasTuneRows(List<TuneRow> rows)
    {
    }
}

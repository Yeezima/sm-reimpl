namespace SmSim;

/// <summary>
/// Vent anywhere on the match config (plasma-vent-1206, owner 2026-12-05; docs/added-content.md section 19): the one implementation of <see cref="ExtrasVentAnywhere"/>. The rules live in
/// <see cref="Combat.StepPlayer"/> behind <see cref="VentAnywhere"/> and <see cref="Vent"/> (<see cref="Vent.AnywhereStops"/>); the hash line is written from <c>SimConfig.Extras.cs</c> in the
/// first-shot block, only when on.
/// </summary>
public sealed partial record SimConfig
{
    // vent anywhere (owner-approved 2026-12-05): Classic PvP Extended and Warfront (both carry the first-shot flag; Musou Mode alone and the faithful game do not); --old-vent (OldVent) restores the faithful rules.
    partial void ExtrasVentAnywhere(ref bool on)
    {
        if (Extras.HasFlag(ContentExtras.FirstShot) && !OldVent) on = true;
    }
}

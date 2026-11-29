namespace SmSim;

/// <summary>
/// First shot on the match config (player feel batch 2026-11-29, item 1; docs/added-content.md section 14): the one implementation of <see cref="ExtrasInstantFirstShot"/>. The rules live in
/// <see cref="Combat.StepPlayer"/> behind <see cref="InstantFirstShot"/> and the pure helpers of <see cref="FirstShot"/>; the hash block is written from <c>SimConfig.Extras.cs</c> under the same flag.
/// </summary>
public sealed partial record SimConfig
{
    // first shot (owner-approved 2026-11-29): Classic PvP Extended and Warfront fire the first shot on the accepting tick; --old-first-shot (OldFirstShot) restores the faithful rules.
    partial void ExtrasInstantFirstShot(ref bool on)
    {
        if (Extras.HasFlag(ContentExtras.FirstShot) && !OldFirstShot) on = true;
    }
}

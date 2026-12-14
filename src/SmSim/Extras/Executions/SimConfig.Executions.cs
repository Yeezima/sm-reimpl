using SmSim.Extras.Executions;

namespace SmSim;

/// <summary>
/// Executions on the match config (executions X1; docs/added-content.md section 13): the tunable Classic window and the overshield hook. Everything here does nothing without
/// <see cref="ContentExtras.Executions"/>; the hash block is written by <see cref="ExecutionRules.Hash"/> from <c>SimConfig.Extras.cs</c> under the same flag.
/// </summary>
public sealed partial record SimConfig
{
    /// <summary>
    /// Classic PvP Extended: the finisher window after a lethal melee kill, in seconds (<see cref="ExecutionRules.ClassicWindowSeconds"/>, 0.8, ours), and the death pose's hold
    /// (<see cref="ExecutionRules.DeathPoseHoldSeconds"/>). Hashed in the executions block, so a server and its clients agree on it; read only under <see cref="ContentExtras.Executions"/>.
    /// </summary>
    public float ExecutionWindowSeconds { get; init; } = ExecutionRules.ClassicWindowSeconds;

    /// <summary>
    /// Classic PvP executions (owner 2026-12-06, temporary): <see cref="ExecutionRules.ClassicOn"/> (false: off) unless <see cref="ExecutionRules.ClassicSwitch"/> turns them on; read through
    /// <see cref="ExecutionRules.Runs"/>; ignored in Warfront. Hashed only when on in a Classic match (<c>SimConfig.Extras.cs</c>).
    /// </summary>
    public bool ClassicExecutions { get; init; } = ExecutionRules.ClassicOn;

    /// <summary>
    /// Executions X3: the playable rows and their wire identity (<see cref="ExecutionRowSet"/>), filled by <c>GameplayTuning.ExecutionsLoad</c> from the install
    /// (<c>ExecutionCatalogueLoader.Load</c>); empty by default (nothing can be executed). Not hashed (lead 39: the server's rows are authoritative; <see cref="ExecutionRules.Hash"/>).
    /// </summary>
    public ExecutionRowSet Executions { get; init; } = ExecutionRowSet.Empty;

    /// <summary>The rows of <see cref="Executions"/> (the list the choosers take).</summary>
    public IReadOnlyList<ExecutionRow> ExecutionRows => Executions.Rows;

    // executions X1: the overshield's no-decay rule (Combat.StepPlayer's regeneration line). X4 (Warfront) fills ExecutionsKeepsOvershield; until then nothing keeps armour above its maximum.
    partial void ExtrasKeepsOvershield(ref bool keeps)
    {
        if (SmSim.Extras.AddedEquipment.AddedEquipmentRules.On(Extras)) { keeps = true; return; }   // stims-1213 T5: Classic Extended's overshield item is armour above the bar (Extras/AddedEquipment/Overshield)
        if (!Extras.HasFlag(ContentExtras.Executions)) return;
        ExecutionsKeepsOvershield(ref keeps);   // EXECUTIONS-HOOK
    }

    /// <summary>Executions (X4, Warfront): sets <paramref name="keeps"/> when the match keeps an execution's overshield (Warfront only; never Classic PvP).</summary>
    partial void ExecutionsKeepsOvershield(ref bool keeps);
}

using SmContent.Extras.Executions;
using SmSim;

namespace SmContent;

/// <summary>
/// Executions X3: the catalogue on the match config (<see cref="SimConfig.Executions"/>), from the player's own install (<see cref="ExecutionCatalogueLoader.Load"/>, read-only). Only under
/// <see cref="ContentExtras.Executions"/> (the dispatcher in <c>GameplayTuning.Extras.cs</c>). An install without the player set loads nothing (no execution can be played). The rows are not in
/// the config hash: the server's are authoritative (lead 39, 2026-11-25).
/// </summary>
public sealed partial record GameplayTuning
{
    static partial void ExecutionsLoad(ref SimConfig config, string gameDir, List<string> notes)
    {
        // Classic executions off for now (owner 2026-12-06): ExecutionRules.ClassicOn, or the test switch --classic-executions on the server and every client (config hash), turns them back on.
        bool classic = SmSim.Extras.Executions.ExecutionRules.ClassicOn || ClassicExecutionsSwitch;
        config = config with { ClassicExecutions = classic };
        if (!config.Extras.HasFlag(ContentExtras.Warfront))
            notes.Add(classic ? $"executions: Classic PvP executions ON ({(SmSim.Extras.Executions.ExecutionRules.ClassicOn ? "the default" : SmSim.Extras.Executions.ExecutionRules.ClassicSwitch + ", test switch; clients need it too")})"
                : $"executions: Classic PvP executions off (owner 2026-12-06, temporary; {SmSim.Extras.Executions.ExecutionRules.ClassicSwitch} turns them on, server and every client)");
        if (string.IsNullOrEmpty(gameDir))
        {
            notes.Add("executions: no install; no rows loaded (nothing can be executed)");
            return;
        }
        var catalogue = ExecutionCatalogueLoader.Load(gameDir, notes);
        config = config with { Executions = catalogue.Set };
        notes.Add($"executions: {catalogue.Rows.Count} rows of {catalogue.WireIds.Count} loaded; kinds {string.Join(", ", catalogue.Kinds)}");
    }

    /// <summary>Whether this process was started with <see cref="SmSim.Extras.Executions.ExecutionRules.ClassicSwitch"/> (the server's arguments, or a client's user arguments after <c>--</c>).</summary>
    static bool ClassicExecutionsSwitch => Array.IndexOf(Environment.GetCommandLineArgs(), SmSim.Extras.Executions.ExecutionRules.ClassicSwitch) >= 0;
}

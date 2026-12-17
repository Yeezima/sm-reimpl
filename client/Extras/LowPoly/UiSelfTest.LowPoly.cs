using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Extras.Visuals;

namespace SmClient.FrontEnd;

// release-aids-61 (P1 test aid): OPTIONS, GRAPHICS' LOW POLY row under --ui-selftest: a change saves at once, APPLY keeps it, REVERT goes back to the APPLY point, and the choice survives a fresh read of
// the settings file and a reopened page. The checks write only a scratch copy of visual-settings.json (VisualSettings.PathOverride: in SM_DATA_DIR when it is set, else the system's temp folder), never
// the player's own file, and put the override back at the end.
public sealed partial class UiSelfTest
{
    partial void ExtrasSelfTestChecks(List<Func<Task>> checks) => checks.Add(LowPolyRowChecks);

    async Task LowPolyRowChecks()
    {
        string? previous = VisualSettings.PathOverride;
        string folder = System.Environment.GetEnvironmentVariable(SmContent.GameInstall.DataDirEnvVar) is { Length: > 0 } data ? data : Path.GetTempPath();
        string scratch = Path.Combine(folder, $"selftest-{System.Environment.ProcessId}-{VisualSettings.FileName}");
        try
        {
            File.Delete(scratch);
            VisualSettings.PathOverride = scratch;
            VisualSettings.Reset();
            _front.ShowOptions(OptionsView.Graphics);
            await Frames(4);
            var options = FindNode<OptionsView>(_front);
            UiKit.MenuChoice? Row() => options is null ? null : options.FindChild("LowPolyRow", true, false) as UiKit.MenuChoice;
            if (options is null || Row() is not { } row) { Check("low poly row: OPTIONS, GRAPHICS has the LOW POLY row", false, options is null ? "no options page" : "no row"); return; }
            Check("low poly row: off with no settings file", row.Index == 0 && !VisualSettings.LowPoly, row.Value);
            row.Step(1);
            await Frames(2);
            Check("low poly row: ON saves at once", VisualSettings.LowPoly && File.Exists(scratch) && File.ReadAllText(scratch).Contains("\"LowPoly\":true", StringComparison.Ordinal), File.Exists(scratch) ? File.ReadAllText(scratch) : "no file");
            Press("OptionsApply", options.Apply);
            await Frames(3);
            Check("low poly row: APPLY keeps ON", VisualSettings.LowPoly && VisualSettings.LastSaveError is null, VisualSettings.LastSaveError ?? "");
            (Row() ?? row).Step(-1);
            await Frames(2);
            Check("low poly row: OFF after the APPLY point", !VisualSettings.LowPoly);
            Press("OptionsRevert", options.Revert);
            await Frames(4);
            Check("low poly row: REVERT goes back to the APPLY point (ON) and the row shows it", VisualSettings.LowPoly && Row() is { Index: 1 }, $"saved {VisualSettings.LowPoly}, row {Row()?.Value ?? "none"}");
            VisualSettings.Reset();   // forget the values in memory: the next read is the file's
            Check("low poly row: the choice reads back from the settings file", VisualSettings.LowPoly);
            _front.ShowMainMenu();
            await Frames(3);
            _front.ShowOptions(OptionsView.Graphics);
            await Frames(4);
            Check("low poly row: a reopened page shows the saved ON", Row() is { Index: 1 }, Row()?.Value ?? "none");
            (Row() ?? row).Step(-1);
            await Frames(2);
            _front.ShowMainMenu();
            await Frames(3);
        }
        finally
        {
            VisualSettings.PathOverride = previous;
            VisualSettings.Reset();
            try { File.Delete(scratch); File.Delete(scratch + ".tmp"); } catch (IOException) { }
        }

        void Press(string name, Action fallback)
        {
            if (FindButton(_front, b => b.Name == name) is { } b) b.EmitSignal(BaseButton.SignalName.Pressed);
            else fallback();
        }
    }
}

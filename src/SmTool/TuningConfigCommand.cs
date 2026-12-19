using SmContent;
using SmSim;

namespace SmTool;

/// <summary>
/// smtool tuning (tuning-panel M1; brief tuning-panel v1, architect notes section 3.7): the owner's tuning panel exports. <c>list</c> shows the exports folder; <c>check FILE</c> reads an export
/// against this build's catalog and the install's content; <c>apply FILE [--out PATH]</c> makes it the build default (<c>config/tuning-default.json</c>, embedded in SmSim at the next build): a
/// validated copy holding the changed values only, never an original one. A file with any key or value this build cannot take is refused and nothing is written. Promoting a default is a
/// gameplay change of its own (owner card, spec rows, changes-from-original, refine register, recaptured config-hash pins). Reads the install (read-only) to know the content's names.
/// </summary>
public static class TuningConfigCommand
{
    /// <summary>Where the panel writes its exports: <c>%LOCALAPPDATA%\sm-reimpl\tuning-configs\</c>.</summary>
    public static string Folder() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "tuning-configs");

    public static int Run(string[] args)
    {
        string? gameDir = null;
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--game-dir" && i + 1 < args.Length) { gameDir = args[++i]; continue; }
            rest.Add(args[i]);
        }
        switch (rest.ToArray())
        {
            case ["list"]:
                Console.WriteLine($"exports folder: {Folder()}");
                if (Directory.Exists(Folder())) foreach (var f in Directory.EnumerateFiles(Folder(), "*.json").Order(StringComparer.Ordinal)) Console.WriteLine("  " + Path.GetFileName(f));
                return 0;
            case ["check", var file]:
                return Check(file, Join(gameDir), out string checkReport) ? Print(checkReport, 0) : Print(checkReport, 1);
            case ["apply", var file, .. var more]:
            {
                string outPath = more is ["--out", var o] ? o : Path.Combine("config", "tuning-default.json");
                if (more.Length > 0 && more is not ["--out", _]) return Usage();
                return Apply(file, outPath, Join(gameDir), out string report) ? Print(report, 0) : Print(report, 1);
            }
            default: return Usage();
        }
    }

    /// <summary>The config an export is checked against: the install's match config of the widest profile this build plays (every Classic name), with no promoted default (deltas against the data).</summary>
    static SimConfig Join(string? gameDir) =>
        GameplayTuning.LoadForMatch(GameInstall.Locate(gameDir), ContentExtras.Compiled ? ContentExtras.All : ContentExtras.None, oldTuning: true).Config;

    /// <summary>Reads <paramref name="file"/> and checks every change against <paramref name="join"/>: true when each one is taken; <paramref name="report"/> says what is changed and what is not taken.</summary>
    public static bool Check(string file, SimConfig join, out string report) => Read(file, join, out _, out _, out report);

    /// <summary>
    /// Writes <paramref name="file"/>'s changes to <paramref name="outPath"/> as the build default (format 1, changes only, keys and values as checked against <paramref name="join"/>). False, and
    /// nothing written, when the file cannot be read or any change is not taken.
    /// </summary>
    public static bool Apply(string file, string outPath, SimConfig join, out string report)
    {
        if (!Read(file, join, out var doc, out var set, out report)) return false;
        string text = TuningFile.Write(set, join, string.IsNullOrWhiteSpace(doc!.Name) ? Path.GetFileNameWithoutExtension(file) : doc.Name, "default", doc.Build);
        if (Path.GetDirectoryName(Path.GetFullPath(outPath)) is { } dir) Directory.CreateDirectory(dir);
        File.WriteAllText(outPath, text, new System.Text.UTF8Encoding(false));
        report += $"{Environment.NewLine}wrote {outPath}: the build default now changes {set.Count} value(s); rebuild to embed it. Promoting a default is a gameplay change: spec/behavior.md rows, " +
            "docs/changes-from-original.md, smtool refine-register and the config-hash pins follow (SM_OLD_TUNING=1 / --old-tuning compares without it).";
        return true;
    }

    static bool Read(string file, SimConfig join, out TuningDoc? doc, out TuningSet set, out string report)
    {
        doc = null; set = TuningSet.Empty;
        if (!File.Exists(file)) { report = $"tuning: {file}: not found"; return false; }
        try { doc = TuningFile.Parse(File.ReadAllText(file)); }
        catch (FormatException e) { report = $"tuning: {Path.GetFileName(file)}: {e.Message}"; return false; }
        set = TuningFile.Resolve(doc, join, out var problems);
        var lines = new List<string> { $"{Path.GetFileName(file)}: {doc.Changes.Count} change(s) in the file, {set.Count} differ from this build's values" };
        foreach (var e in set.Entries) lines.Add($"  {TuneCatalog.Default.KeyOf(e, join)} -> {e.Value:R}");
        foreach (var p in problems) lines.Add("  NOT TAKEN: " + p);
        if (doc.Catalog != TuneCatalog.Default.Version) lines.Add($"  note: written with catalog {doc.Catalog}, this build's is {TuneCatalog.Default.Version}");
        if (problems.Count > 0) lines.Add($"refused: {problems.Count} change(s) this build cannot take; nothing written");
        report = string.Join(Environment.NewLine, lines);
        return problems.Count == 0;
    }

    static int Print(string report, int code)
    {
        (code == 0 ? Console.Out : Console.Error).WriteLine(report);
        return code;
    }

    static int Usage()
    {
        Console.Error.WriteLine("usage: smtool tuning list | check FILE [--game-dir DIR] | apply FILE [--out PATH] [--game-dir DIR]");
        return 2;
    }
}

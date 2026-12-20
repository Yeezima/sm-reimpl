using SmContent;
using SmSim;

namespace SmTool;

/// <summary>
/// smtool tuning (tuning-panel M1; brief tuning-panel v1, architect notes section 3.7): the owner's tuning panel exports. <c>list</c> shows the exports folder; <c>check FILE</c> reads an export
/// against this build's catalog and the install's content; <c>apply FILE [--out PATH] [--replace]</c> makes it the build default (<c>config/tuning-default.json</c>, embedded in SmSim at the next
/// build): a validated copy holding the changed values only, never an original one. M2 (review R1): the export is merged into the default already there (its changes win, the default's other
/// changes are kept), so a second promotion made on a build that already has one keeps the first; <c>--replace</c> writes the export's changes alone. A file with any key or value this build cannot take is refused and nothing is written. Promoting a default is a
/// gameplay change of its own (owner card, spec rows, changes-from-original, refine register, recaptured config-hash pins). Reads the install (read-only) to know the content's names.
/// </summary>
public static class TuningConfigCommand
{
    /// <summary>Where the panel writes its exports: the panel's own folder (<see cref="SmNet.TuneFileStore.DefaultFolder"/>: <c>%LOCALAPPDATA%\sm-reimpl\tuning-configs\</c>, or a test run's <c>SM_TUNING_CONFIGS</c>).</summary>
    public static string Folder() => SmNet.TuneFileStore.DefaultFolder();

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
                string outPath = Path.Combine("config", "tuning-default.json");
                bool replace = false;
                for (int i = 0; i < more.Length; i++)
                {
                    if (more[i] == "--replace") { replace = true; continue; }
                    if (more[i] == "--out" && i + 1 < more.Length) { outPath = more[++i]; continue; }
                    return Usage();
                }
                return Apply(file, outPath, Join(gameDir), out string report, replace) ? Print(report, 0) : Print(report, 1);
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
    /// Writes <paramref name="file"/>'s changes to <paramref name="outPath"/> as the build default (format 1, changes only, keys and values as checked against <paramref name="join"/>). Unless
    /// <paramref name="replace"/>, a default already at <paramref name="outPath"/> is kept and the file's changes go over it by key (review R1: a value the file sets back to the data's drops the
    /// default's change of it). False, and nothing written, when the file or the existing default cannot be read or any change is not taken.
    /// </summary>
    public static bool Apply(string file, string outPath, SimConfig join, out string report, bool replace = false)
    {
        if (!replace && File.Exists(outPath))
        {
            TuningDoc existing, incoming;
            try { existing = TuningFile.Parse(File.ReadAllText(outPath)); }
            catch (FormatException e) { report = $"tuning: the default {outPath} cannot be read ({e.Message}); nothing written (--replace writes the file's changes alone)"; return false; }
            if (existing.Changes.Count > 0)
            {
                if (!File.Exists(file)) { report = $"tuning: {file}: not found"; return false; }
                try { incoming = TuningFile.Parse(File.ReadAllText(file)); }
                catch (FormatException e) { report = $"tuning: {Path.GetFileName(file)}: {e.Message}"; return false; }
                var byKey = new Dictionary<string, TuningFileChange>(StringComparer.Ordinal);
                foreach (var ch in existing.Changes) byKey[ch.Key] = ch;
                int kept = byKey.Count;
                foreach (var ch in incoming.Changes) { if (byKey.ContainsKey(ch.Key)) kept--; byKey[ch.Key] = ch; }
                var merged = incoming with { Changes = byKey.Values.ToArray() };
                if (!ReadDoc(merged, Path.GetFileName(file), join, out var mergedSet, out report))
                {
                    report += $"{Environment.NewLine}(merged with the default {outPath}; --replace writes the file's changes alone)";
                    return false;
                }
                report = $"merged with the default {outPath}: {kept} of its change(s) kept beside the file's{Environment.NewLine}" + report;
                return Write(mergedSet, merged, file, outPath, join, ref report);
            }
        }
        if (!Read(file, join, out var doc, out var set, out report)) return false;
        return Write(set, doc!, file, outPath, join, ref report);
    }

    static bool Write(TuningSet set, TuningDoc doc, string file, string outPath, SimConfig join, ref string report)
    {
        string text = TuningFile.Write(set, join, string.IsNullOrWhiteSpace(doc.Name) ? Path.GetFileNameWithoutExtension(file) : doc.Name, "default", doc.Build);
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
        return ReadDoc(doc, Path.GetFileName(file), join, out set, out report);
    }

    static bool ReadDoc(TuningDoc doc, string label, SimConfig join, out TuningSet set, out string report)
    {
        set = TuningFile.Resolve(doc, join, out var problems);
        var lines = new List<string> { $"{label}: {doc.Changes.Count} change(s) in the file, {set.Count} differ from this build's values" };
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
        Console.Error.WriteLine("usage: smtool tuning list | check FILE [--game-dir DIR] | apply FILE [--out PATH] [--replace] [--game-dir DIR]");
        return 2;
    }
}

using System.Diagnostics;

namespace SmLauncher.Tests;

/// <summary>
/// tools/release/bundled-maps.ps1, the pre-check of release.ps1 -MapsDir (release-maps review, 2026-12-09), run in Windows PowerShell on synthetic map files in a
/// temporary folder: nothing is built, no install is read.
/// </summary>
public sealed class BundledMapsCheckTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "sm-bundled-maps-" + Guid.NewGuid().ToString("N"));

    public BundledMapsCheckTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } }

    static string Map(string name) => "{\n  \"format\": \"smmap\",\n  \"formatVersion\": 4,\n  \"name\": \"" + name + "\",\n  \"objects\": []\n}\n";

    string File_(string fileName, string text)
    {
        string path = Path.Combine(_dir, fileName);
        File.WriteAllText(path, text);
        return path;
    }

    static string[] Problems(params string[] files)
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        string lib = Path.Combine(root!, "tools", "release", "bundled-maps.ps1");
        string list = string.Join(",", files.Select(f => "'" + f.Replace("'", "''") + "'"));
        string cmd = $". '{lib}'; $p = @(Get-BundledMapProblems -Files @({list})); 'COUNT=' + $p.Count; foreach ($x in $p) {{ 'PROBLEM=' + $x }}";
        var psi = new ProcessStartInfo("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", cmd })
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(120_000), "powershell did not finish in 2 minutes");
        string o = stdout.Result, e = stderr.Result;
        Assert.True(p.ExitCode == 0, e + o);
        var lines = o.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        int count = int.Parse(lines.Single(l => l.StartsWith("COUNT=", StringComparison.Ordinal))["COUNT=".Length..]);
        var problems = lines.Where(l => l.StartsWith("PROBLEM=", StringComparison.Ordinal)).Select(l => l["PROBLEM=".Length..]).ToArray();
        Assert.Equal(count, problems.Length);
        return problems;
    }

    [Fact]
    public void Good_maps_with_different_names_pass()
    {
        Assert.Empty(Problems(File_("PrisonYard.smmap", Map("Prison Yard")), File_("Other.smmap", "﻿" + Map("Other Arena"))));
    }

    [Fact]
    public void Two_maps_with_the_same_wire_name_are_refused()
    {
        // "Prison Yard" and "prison-yard!" both give cm_prison_yard: a client told that name could pick either file.
        var problems = Problems(File_("a.smmap", Map("Prison Yard")), File_("b.smmap", Map("prison-yard!")));
        var line = Assert.Single(problems);
        Assert.Contains("cm_prison_yard", line);
        Assert.Contains("a.smmap", line);
        Assert.Contains("b.smmap", line);
    }

    [Fact]
    public void Broken_misnamed_empty_and_oversized_files_are_refused()
    {
        string big = Path.Combine(_dir, "big.smmap");
        using (var s = File.Create(big)) s.SetLength(8_000_001);
        var cases = new (string File, string Expect)[]
        {
            (File_("Yard..2.smmap", Map("Yard Two")), "'..'"),
            (File_("empty.smmap", ""), "empty"),
            (big, "larger than 8 MB"),
            (File_("notjson.smmap", "not even json"), "not one JSON object"),
            (File_("cut.smmap", Map("Cut Off").TrimEnd()[..^1]), "not one JSON object"),
            (File_("prefab.smmap", "{ \"format\": \"smprefab\", \"name\": \"P\" }"), "format"),
            (File_("noname.smmap", "{ \"format\": \"smmap\", \"objects\": [] }"), "\"name\" field"),
            (File_("map.txt", Map("Text File")), "not a .smmap"),
            (Path.Combine(_dir, "missing.smmap"), "not a file"),
        };
        foreach (var (file, expect) in cases)
        {
            var line = Assert.Single(Problems(file));
            Assert.Contains(Path.GetFileName(file), line);
            Assert.Contains(expect, line);
        }
    }

    [Fact]
    public void Release_script_runs_the_check_before_building_and_refuses_skip_build()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root);
        var script = File.ReadAllText(Path.Combine(root!, "tools", "release", "release.ps1"));
        int check = script.IndexOf("Get-BundledMapProblems -Files $MapFiles", StringComparison.Ordinal);
        int firstBuild = script.IndexOf("if (-not $SkipBuild) {", StringComparison.Ordinal);
        Assert.True(check > 0 && check < firstBuild, "the map pre-check must run before the first build step");
        Assert.Contains("'-MapsDir with -SkipBuild", script);
    }
}

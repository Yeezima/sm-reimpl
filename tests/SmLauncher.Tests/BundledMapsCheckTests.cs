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
    // ---- the pictures the maps list (stormbreak-1221, review-1 S2): bundled as maps\images\<sha256>.<png|jpg> ----

    /// <summary>A synthetic PNG (signature and made-up bytes; never original bytes) in <paramref name="dir"/>\images, named by its SHA-256; returns the id.</summary>
    static string Picture(string dir, int seed, string? wrongName = null)
    {
        var data = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.Concat(Enumerable.Range(0, 64).Select(i => (byte)(i * 7 + seed))).ToArray();
        string id = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data));
        Directory.CreateDirectory(Path.Combine(dir, "images"));
        File.WriteAllBytes(Path.Combine(dir, "images", (wrongName ?? id) + ".png"), data);
        return id;
    }

    static string MapWithImages(string name, params string[] ids) =>
        "{\n  \"format\": \"smmap\",\n  \"formatVersion\": 6,\n  \"name\": \"" + name + "\",\n  \"objects\": [],\n  \"images\": ["
        + string.Join(",", ids.Select(id => "{\"bytes\":72,\"format\":\"png\",\"height\":1,\"id\":\"" + id + "\",\"name\":\"p\",\"width\":2}"))
        + "],\n  \"sky\": {\"image\": \"" + ids.FirstOrDefault() + "\", \"rotation\": 0}\n}\n";

    /// <summary>Runs Get-BundledMapImages: (file name, maps, problem, warning) per picture.</summary>
    static (string File, string Maps, string Problem, string Warning)[] Images(params string[] files)
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        string lib = Path.Combine(root!, "tools", "release", "bundled-maps.ps1");
        string list = string.Join(",", files.Select(f => "'" + f.Replace("'", "''") + "'"));
        string cmd = $". '{lib}'; $i = @(Get-BundledMapImages -Files @({list})); 'COUNT=' + $i.Count; foreach ($x in $i) {{ 'IMG=' + $x.FileName + '|' + ($x.Maps -join ',') + '|' + ($x.Problem -replace '\r?\n','<LF>') + '|' + ($x.Warning -replace '\r?\n','<LF>') }}";   // a raw line feed in an id would split the line
        var psi = new ProcessStartInfo("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", cmd })
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(120_000), "powershell did not finish in 2 minutes");
        string o = stdout.Result, e = stderr.Result;
        Assert.True(p.ExitCode == 0 && e.Trim().Length == 0, e + o);
        var lines = o.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        int count = int.Parse(lines.Single(l => l.StartsWith("COUNT=", StringComparison.Ordinal))["COUNT=".Length..]);
        var r = lines.Where(l => l.StartsWith("IMG=", StringComparison.Ordinal)).Select(l => l["IMG=".Length..].Split('|', 4)).Select(a => (a[0], a[1], a[2], a[3])).ToArray();
        Assert.Equal(count, r.Length);
        return r;
    }

    [Fact]
    public void The_pictures_a_map_lists_are_found_beside_it_once_each_and_a_map_without_pictures_adds_none()
    {
        string sky = Picture(_dir, 1), wall = Picture(_dir, 2);
        Picture(_dir, 3);   // an unlisted picture in the folder is not bundled
        var a = File_("Stormbreak.smmap", MapWithImages("Storm Yard", sky, wall));
        var b = File_("Other.smmap", MapWithImages("Other Yard", sky));
        var plain = File_("Plain.smmap", Map("Plain Yard"));
        var r = Images(a, b, plain);
        Assert.Equal(2, r.Length);
        Assert.All(r, x => Assert.Equal("", x.Problem));
        Assert.All(r, x => Assert.Equal("", x.Warning));
        Assert.Equal(new[] { sky + ".png", wall + ".png" }.Order(), r.Select(x => x.File).Order());
        Assert.Equal("Stormbreak.smmap,Other.smmap", r.Single(x => x.File == sky + ".png").Maps);
        Assert.Empty(Images(plain));
    }

    [Fact]
    public void A_missing_renamed_or_bad_picture_entry_is_a_problem()
    {
        string good = Picture(_dir, 4);   // first entry: the sky picture of MapWithImages
        string missing = new('b', 64);
        string fakeId = new('c', 64);
        Picture(_dir, 5, wrongName: fakeId);   // bytes whose SHA-256 is not the name
        File.WriteAllBytes(Path.Combine(_dir, "images", new string('d', 64) + ".png"), "not a png at all"u8.ToArray());
        var r = Images(File_("m.smmap", MapWithImages("Mixed", good, missing, fakeId, new string('d', 64), "NOT-AN-ID")));
        Assert.Equal("", r.Single(x => x.File == good + ".png").Problem);
        Assert.Equal("", r.Single(x => x.File == missing + ".png").Problem);   // a missing material picture warns (stormbreak-1221 g2, below)
        Assert.Contains("SHA-256", r.Single(x => x.File == fakeId + ".png").Problem);
        Assert.Contains("not a png file", r.Single(x => x.File == new string('d', 64) + ".png").Problem);
        Assert.Contains("not an image id", r.Single(x => x.File == "").Problem);
    }

    // ---- stormbreak-1221 g2 (owner, this-ship decision; review-2 F1): a missing MATERIAL picture warns (the surface keeps the default look), a missing SKY picture refuses ----

    [Fact]
    public void A_missing_material_picture_is_a_warning_and_a_missing_sky_picture_is_a_problem()
    {
        string sky = Picture(_dir, 6);
        string absentMaterial = new('e', 64);
        var r = Images(File_("Storm.smmap", MapWithImages("Storm Yard", sky, absentMaterial)));
        var sk = r.Single(x => x.File == sky + ".png");
        Assert.Equal("", sk.Problem);
        Assert.Equal("", sk.Warning);
        var mat = r.Single(x => x.File == absentMaterial + ".png");
        Assert.Equal("", mat.Problem);
        Assert.Contains("Storm.smmap", mat.Warning);
        Assert.Contains(absentMaterial, mat.Warning);
        Assert.Contains("default look", mat.Warning);

        // the sky picture absent: still a refusal, with no warning in its place
        string absentSky = new('f', 64);
        string material = Picture(_dir, 7);
        var r2 = Images(File_("NoSky.smmap", MapWithImages("No Sky Yard", absentSky, material)));
        var s2 = r2.Single(x => x.File == absentSky + ".png");
        Assert.Contains("not in the images folder", s2.Problem);
        Assert.Contains("sky", s2.Problem);
        Assert.Equal("", r2.Single(x => x.File == material + ".png").Problem);
    }

    [Fact]
    public void A_picture_absent_as_one_maps_material_and_another_maps_sky_is_a_problem()
    {
        string present = Picture(_dir, 8);
        string absent = new('a', 64);
        var materialFirst = File_("A.smmap", MapWithImages("Map A", present, absent));   // absent is a material here
        var skyLater = File_("B.smmap", MapWithImages("Map B", absent));                  // and the sky there
        var r = Images(materialFirst, skyLater);
        var e = r.Single(x => x.File == absent + ".png");
        Assert.Contains("not in the images folder", e.Problem);
        Assert.Equal("A.smmap,B.smmap", e.Maps);
    }

    [Fact]
    public void An_id_or_format_with_a_trailing_line_feed_is_not_an_image_id()
    {
        string sky = Picture(_dir, 9);
        string map = "{\n  \"format\": \"smmap\",\n  \"formatVersion\": 6,\n  \"name\": \"Feed\",\n  \"objects\": [],\n  \"images\": ["
            + "{\"format\":\"png\",\"id\":\"" + sky + "\"},"
            + "{\"format\":\"png\",\"id\":\"" + new string('b', 64) + "\\n\"},"
            + "{\"format\":\"png\\n\",\"id\":\"" + new string('c', 64) + "\"}"
            + "],\n  \"sky\": {\"image\": \"" + sky + "\"}\n}\n";
        var r = Images(File_("feed.smmap", map));
        Assert.Equal(2, r.Count(x => x.File == "" && x.Problem.Contains("not an image id")));
    }

    [Fact]
    public void Release_script_warns_for_missing_material_pictures_and_bundles_only_present_ones()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root);
        var script = File.ReadAllText(Path.Combine(root!, "tools", "release", "release.ps1"));
        int check = script.IndexOf("Get-BundledMapImages -Files $MapFiles", StringComparison.Ordinal);
        int warn = script.IndexOf("$_.Warning", check, StringComparison.Ordinal);
        int firstBuild = script.IndexOf("if (-not $SkipBuild) {", StringComparison.Ordinal);
        Assert.True(warn > check && warn < firstBuild, "the pre-check prints the warnings before the first build step");
        Assert.Contains("$MapImages = @($MapImages | Where-Object { -not $_.Warning })", script);   // bundled and smoke-checked: only the present pictures
    }

    [Fact]
    public void Release_script_bundles_checks_and_smoke_tests_the_map_pictures()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root);
        var script = File.ReadAllText(Path.Combine(root!, "tools", "release", "release.ps1"));
        int check = script.IndexOf("Get-BundledMapImages -Files $MapFiles", StringComparison.Ordinal);
        int firstBuild = script.IndexOf("if (-not $SkipBuild) {", StringComparison.Ordinal);
        Assert.True(check > 0 && check < firstBuild, "the picture pre-check must run before the first build step");
        Assert.Contains("\"$sub\\maps\\images\\$($mi.FileName)\"", script);   // copied beside the game and the server, and checked by the smoke test
        Assert.True(script.Split("$sub\\maps\\images\\$($mi.FileName)").Length - 1 >= 2, "the bundle step and the smoke check both name maps\\images");
        var guard = File.ReadAllText(Path.Combine(root!, "src", "SmTool", "PackageScanCommand.cs"));
        Assert.Contains("\"game/maps/images/\", \"server/maps/images/\"", guard);
    }
}

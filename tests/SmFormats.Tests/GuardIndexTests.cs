using System.IO.Compression;
using SmTool;

namespace SmFormats.Tests;

/// <summary>
/// The content guard's fingerprint index (smtool scan-package --index-cache): the guard's answer is the same with and without it, a stored hash is used
/// only for an unchanged file (path, size, write time), deleted files are dropped, and a broken index file is ignored and rebuilt. Synthetic files only.
/// </summary>
public sealed class GuardIndexTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "sm-guard-index-" + Guid.NewGuid().ToString("N"));
    readonly string _tree;
    readonly string _cache;

    public GuardIndexTests()
    {
        _tree = Path.Combine(_root, "tree");
        _cache = Path.Combine(_root, "guard");
        Directory.CreateDirectory(Path.Combine(_tree, "data"));
    }

    readonly List<string> _links = [];

    public void Dispose()
    {
        // Links first, on their own (never followed into their targets), then the folder.
        foreach (var link in _links)
            try { if (Directory.Exists(link)) Directory.Delete(link); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try { Directory.Delete(_root, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static byte[] Filler(int n, byte value) => Enumerable.Repeat(value, n).ToArray();

    string Zip(params (string Name, byte[] Data)[] entries)
    {
        string path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            foreach (var (name, data) in entries)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(data);
            }
        return path;
    }

    string IndexFile => GuardIndex.FileFor(_cache, "private", _tree, skipSourceText: false);
    GuardIndex LoadIndex(string? buildId = null, DateTime? now = null) => GuardIndex.Load(IndexFile, _tree, buildId, skipSourceText: false, now);

    /// <summary>One guard run over <paramref name="package"/>: with the index (loaded, then saved) or without it.</summary>
    (List<ScanFinding> Findings, int Hashed, GuardIndex? Index) Run(string package, bool withIndex, string? buildId = null, DateTime? now = null, bool trust = true)
    {
        var scanner = new PackageScanner();
        var index = withIndex ? LoadIndex(buildId, now) : null;
        if (index is not null) index.TrustStoredHashes = trust;
        scanner.AddForbiddenTree(_tree, skipSourceText: false, index);
        var findings = scanner.ScanPackage(package);
        if (withIndex) scanner.SaveIndexes();
        return (findings, scanner.ForbiddenHashesComputed, index);
    }

    static string Describe(List<ScanFinding> findings) => string.Join("\n", findings.Select(f => f.ToString()).Order(StringComparer.Ordinal));

    [Fact]
    public void AFreshIndexGivesTheSameAnswerAndTheNextRunReusesItsHashes()
    {
        File.WriteAllBytes(Path.Combine(_tree, "data", "a.dat"), Filler(10_000, 1));
        File.WriteAllBytes(Path.Combine(_tree, "data", "b.dat"), Filler(10_000, 2));
        File.WriteAllBytes(Path.Combine(_tree, "c.dat"), Filler(12_000, 3));
        // copy.txt copies b; x.txt matches nothing of its size, so both 10 000-byte files are hashed whatever the enumeration order.
        string package = Zip(("copy.txt", Filler(10_000, 2)), ("x.txt", Filler(10_000, 8)), ("other.txt", Filler(12_000, 9)));

        var plain = Run(package, withIndex: false);
        Assert.Contains(plain.Findings, f => f.Rule == "copy-of-private-file" && f.Entry == "copy.txt");
        Assert.Equal(3, plain.Hashed);

        var first = Run(package, withIndex: true);
        Assert.Equal("new", first.Index!.Status);
        Assert.Equal(0, first.Index.Reused);
        Assert.Equal(3, first.Hashed);
        Assert.Equal(Describe(plain.Findings), Describe(first.Findings));
        Assert.True(File.Exists(IndexFile));

        var stored = LoadIndex();
        Assert.Equal("loaded", stored.Status);
        Assert.Equal(3, stored.Entries.Count);
        Assert.All(stored.Entries.Values, e => Assert.NotNull(e.Hash));

        var second = Run(package, withIndex: true);
        Assert.Equal(3, second.Index!.Reused);
        Assert.Equal(0, second.Hashed);                                      // nothing of the tree read again
        Assert.Equal(Describe(plain.Findings), Describe(second.Findings));   // and the same answer
    }

    [Fact]
    public void AChangedFileIsHashedAgain()
    {
        string file = Path.Combine(_tree, "data", "a.dat");
        File.WriteAllBytes(file, Filler(10_000, 1));
        string package = Zip(("copy.txt", Filler(10_000, 7)));
        var first = Run(package, withIndex: true);
        Assert.DoesNotContain(first.Findings, f => f.Rule == "copy-of-private-file");

        // Same size, new content and a new write time: the stored hash must not be used, or the copy would be missed.
        File.WriteAllBytes(file, Filler(10_000, 7));
        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(5));
        var second = Run(package, withIndex: true);
        Assert.Equal(0, second.Index!.Reused);
        Assert.Equal(1, second.Hashed);
        Assert.Contains(second.Findings, f => f.Rule == "copy-of-private-file");
        Assert.Equal(Describe(Run(package, withIndex: false).Findings), Describe(second.Findings));

        // A different size alone is a change too (the stored entry is not looked at for another size).
        File.WriteAllBytes(file, Filler(11_000, 7));
        var third = LoadIndex();
        Assert.False(third.TryGetHash("data" + Path.DirectorySeparatorChar + "a.dat", 11_000, File.GetLastWriteTimeUtc(file).Ticks, out _));
    }

    [Fact]
    public void ADeletedFileIsDroppedFromTheIndex()
    {
        File.WriteAllBytes(Path.Combine(_tree, "data", "a.dat"), Filler(10_000, 1));
        File.WriteAllBytes(Path.Combine(_tree, "data", "gone.dat"), Filler(10_000, 2));
        string package = Zip(("copy.txt", Filler(10_000, 2)));
        Assert.Contains(Run(package, withIndex: true).Findings, f => f.Rule == "copy-of-private-file");
        Assert.Equal(2, LoadIndex().Entries.Count);

        File.Delete(Path.Combine(_tree, "data", "gone.dat"));
        var after = Run(package, withIndex: true);
        Assert.DoesNotContain(after.Findings, f => f.Rule == "copy-of-private-file");   // the stored hash of a deleted file never counts
        var stored = LoadIndex();
        Assert.Single(stored.Entries);
        Assert.False(stored.Entries.ContainsKey(Path.Combine("data", "gone.dat")));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"version\":1}")]
    [InlineData("{\"version\":1,\"root\":%ROOT%,\"buildId\":null,\"skipSourceText\":false,\"files\":{\"a\":{\"s\":\"big\"}}}")]
    [InlineData("{\"version\":1,\"root\":%ROOT%,\"buildId\":null,\"skipSourceText\":false,\"files\":[]}")]
    [InlineData("{\"version\":1,\"root\":%ROOT%,\"buildId\":null,\"skipSourceText\":false,\"files\":{}}")]
    [InlineData("{\"version\":99,\"root\":%ROOT%,\"buildId\":null,\"skipSourceText\":false,\"files\":{}}")]
    public void ACorruptIndexFileIsIgnoredAndRebuilt(string content)
    {
        File.WriteAllBytes(Path.Combine(_tree, "data", "a.dat"), Filler(10_000, 1));
        string package = Zip(("copy.txt", Filler(10_000, 1)));
        Directory.CreateDirectory(_cache);
        File.WriteAllText(IndexFile, content.Replace("%ROOT%", System.Text.Json.JsonSerializer.Serialize(_tree)));

        var run = Run(package, withIndex: true);
        Assert.NotEqual("loaded", run.Index!.Status);
        Assert.Equal(0, run.Index.Reused);
        Assert.Equal(Describe(Run(package, withIndex: false).Findings), Describe(run.Findings));

        var rebuilt = LoadIndex();
        Assert.Equal("loaded", rebuilt.Status);
        Assert.Single(rebuilt.Entries);
    }

    [Fact]
    public void AMalformedHashIsNeverTrusted()
    {
        string file = Path.Combine(_tree, "data", "a.dat");
        File.WriteAllBytes(file, Filler(10_000, 1));
        string package = Zip(("copy.txt", Filler(10_000, 1)));
        Run(package, withIndex: true);
        string text = File.ReadAllText(IndexFile);
        string hash = LoadIndex().Entries.Values.Single().Hash!;
        File.WriteAllText(IndexFile, text.Replace(hash, "not-a-hash"));
        var run = Run(package, withIndex: true);
        Assert.Equal(0, run.Index!.Reused);
        Assert.Contains(run.Findings, f => f.Rule == "copy-of-private-file");
    }

    [Fact]
    public void AnotherSteamBuildOrFolderDiscardsTheIndex()
    {
        File.WriteAllBytes(Path.Combine(_tree, "data", "a.dat"), Filler(10_000, 1));
        string package = Zip(("copy.txt", Filler(10_000, 1)));
        Run(package, withIndex: true, buildId: "7412325");
        Assert.Equal("loaded", LoadIndex("7412325").Status);
        Assert.Equal("other Steam build, rebuilt", LoadIndex("7412326").Status);
        Assert.Empty(LoadIndex("7412326").Entries);
        Assert.Equal("other folder, rebuilt", GuardIndex.Load(IndexFile, _root, "7412325", skipSourceText: false).Status);
        Assert.Throws<ArgumentException>(() => new PackageScanner().AddForbiddenTree(_tree, skipSourceText: true, LoadIndex("7412325")));
    }

    [Fact]
    public void StoredHashesExpireAfterSevenDaysAndReuseDoesNotRenewThem()
    {
        File.WriteAllBytes(Path.Combine(_tree, "data", "a.dat"), Filler(10_000, 1));
        string package = Zip(("copy.txt", Filler(10_000, 1)));
        var t0 = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1, Run(package, withIndex: true, now: t0).Hashed);

        var day6 = Run(package, withIndex: true, now: t0.AddDays(6));         // reused, and saved again with its old time
        Assert.Equal(1, day6.Index!.Reused);
        Assert.Equal(0, day6.Hashed);
        Assert.Equal(t0.Ticks, LoadIndex().Entries.Values.Single().HashedTicks);

        var day8 = Run(package, withIndex: true, now: t0.AddDays(8));         // seven days after the hash: taken again
        Assert.Equal(0, day8.Index!.Reused);
        Assert.Equal(1, day8.Hashed);
        Assert.Contains(day8.Findings, f => f.Rule == "copy-of-private-file");
        Assert.Equal(t0.AddDays(8).Ticks, LoadIndex().Entries.Values.Single().HashedTicks);

        Assert.Equal(0, Run(package, withIndex: true, now: t0.AddDays(7)).Index!.Reused);   // a hash "from the future" is not used either
    }

    [Fact]
    public void ARehashRunUsesNoStoredHashButStillSavesTheIndex()
    {
        File.WriteAllBytes(Path.Combine(_tree, "data", "a.dat"), Filler(10_000, 1));
        File.WriteAllBytes(Path.Combine(_tree, "data", "b.dat"), Filler(12_000, 2));
        string package = Zip(("copy.txt", Filler(10_000, 1)));
        string both = Zip(("copy.txt", Filler(10_000, 1)), ("other.txt", Filler(12_000, 3)));
        Run(both, withIndex: true);
        var before = LoadIndex().Entries;

        var rehash = Run(package, withIndex: true, trust: false);
        Assert.Equal(0, rehash.Index!.Reused);
        Assert.Equal(1, rehash.Hashed);                                       // a.dat read again
        Assert.Equal(Describe(Run(package, withIndex: false).Findings), Describe(rehash.Findings));
        var after = LoadIndex().Entries;
        Assert.All(after.Values, e => Assert.NotNull(e.Hash));                // b.dat (not needed this run) keeps its stored hash
        Assert.Equal(before[Path.Combine("data", "b.dat")], after[Path.Combine("data", "b.dat")]);
    }

    [Fact]
    public void AnIndexFolderInsideAComparisonTreeIsIgnoredExceptThePrivateCachesOwnGuardFolder()
    {
        string install = Path.Combine(_root, "install");
        Directory.CreateDirectory(install);
        Assert.Null(GuardIndex.LocationProblem(Path.Combine(_tree, "guard"), [_tree], install));
        Assert.Null(GuardIndex.LocationProblem(Path.Combine(_root, "elsewhere"), [_tree], install));
        Assert.NotNull(GuardIndex.LocationProblem(Path.Combine(_tree, "data", "guard"), [_tree], install));
        Assert.NotNull(GuardIndex.LocationProblem(_tree, [_tree], install));
        Assert.NotNull(GuardIndex.LocationProblem(Path.Combine(install, "guard"), [_tree], install));

        // Through a link: a folder outside that is a link into the install (or into the tree) is inside it.
        string link = Path.Combine(_root, "link-to-install");
        if (!TryLink(link, install)) return;      // links cannot be made here (no privilege): the plain cases above still ran
        Assert.Equal(GuardIndex.FinalPath(Path.Combine(install, "guard")), GuardIndex.FinalPath(Path.Combine(link, "guard")), ignoreCase: OperatingSystem.IsWindows());
        Assert.NotNull(GuardIndex.LocationProblem(Path.Combine(link, "guard"), [_tree], install));
        string treeLink = Path.Combine(_root, "link-to-tree");
        if (TryLink(treeLink, Path.Combine(_tree, "data")))
            Assert.NotNull(GuardIndex.LocationProblem(Path.Combine(treeLink, "x"), [_tree], null));
    }

    /// <summary>A directory symbolic link, else (Windows, without the privilege) a junction; false when neither can be made.</summary>
    bool TryLink(string link, string target)
    {
        _links.Add(link);
        try { Directory.CreateSymbolicLink(link, target); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{target}\"") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!;
            p.WaitForExit(10_000);
            return p.ExitCode == 0 && Directory.Exists(link);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    [Fact]
    public void TheCommandIgnoresAnIndexFolderInsideAnAgainstTree()
    {
        File.WriteAllBytes(Path.Combine(_tree, "data", "a.dat"), Filler(10_000, 1));
        string leaky = Zip(("copy.txt", Filler(10_000, 1)));
        string inside = Path.Combine(_tree, "data", "idx");
        Assert.Equal(1, PackageScanCommand.Run(["--against", _tree, "--index-cache", inside, leaky]));
        Assert.False(Directory.Exists(inside));
        Assert.Equal(1, PackageScanCommand.Run(["--against", _tree, "--index-cache", Path.Combine(_tree, "guard"), leaky]));   // the tree's own guard folder is fine
        Assert.Single(Directory.GetFiles(Path.Combine(_tree, "guard"), "private-*.json"));
        Assert.Equal(1, PackageScanCommand.Run(["--against", _tree, "--index-cache", Path.Combine(_tree, "guard"), "--rehash", leaky]));
    }

    [Fact]
    public void AnUnencodableFileNameDoesNotFailTheGuard()
    {
        // NTFS keeps any UTF-16 name, a lone surrogate too; JSON cannot hold it, so saving the index fails, and the guard must not.
        string odd = Path.Combine(_tree, "data", "odd-\uD800.dat");
        try { File.WriteAllBytes(odd, Filler(10_000, 1)); }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return; }      // this file system refuses the name
        string leaky = Zip(("copy.txt", Filler(10_000, 1)));
        Assert.Equal(1, PackageScanCommand.Run(["--against", _tree, "--index-cache", _cache, leaky]));
        Assert.Equal(0, PackageScanCommand.Run(["--against", _tree, "--index-cache", _cache, Zip(("fine.txt", Filler(10_000, 2)))]));
    }

    [Fact]
    public void TheTestMarkerIsReadOnlyForItsCommitWithinTwentyFourHours()
    {
        // tools/release/tested-marker.ps1's read side, through Windows PowerShell (skipped where there is none).
        if (!OperatingSystem.IsWindows()) return;
        string repo = AppContext.BaseDirectory;
        while (repo is not null && !File.Exists(Path.Combine(repo, "tools", "release", "tested-marker.ps1"))) repo = Path.GetDirectoryName(repo)!;
        if (repo is null) return;
        string lib = Path.Combine(repo, "tools", "release", "tested-marker.ps1");
        string data = Path.Combine(_root, "data-root");
        string sha = new string('a', 40), other = new string('b', 40);
        string dir = Path.Combine(data, "tmp-build", "tested");
        Directory.CreateDirectory(dir);
        string Utc(DateTime t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        string Marker(string commit, DateTime t, bool refine = true) =>
            $"sm-reimpl tests passed\ncommit: {commit}\nutc: {Utc(t)}\ndotnet test: passed\n" + (refine ? "refine-register --check: passed\n" : "");
        string Read(string commit)
        {
            string script = $". '{lib}'; $r = Read-TestedMarker '{data}' '{commit}'; if ($r) {{ 'yes' }} else {{ 'no' }}";
            var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{script.Replace("\"", "\\\"")}\"")
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            System.Diagnostics.Process p;
            try { p = System.Diagnostics.Process.Start(psi)!; } catch (System.ComponentModel.Win32Exception) { return "skip"; }
            using (p) { string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(60_000); return o.Trim(); }
        }
        var now = DateTime.UtcNow;
        string file = Path.Combine(dir, sha);
        if (Read(sha) == "skip") return;
        Assert.Equal("no", Read(sha));                                              // no marker
        File.WriteAllText(file, Marker(sha, now.AddHours(-1)));
        Assert.Equal("yes", Read(sha));                                             // fresh, this commit
        File.WriteAllText(Path.Combine(dir, other), Marker(sha, now.AddHours(-1)));
        Assert.Equal("no", Read(other));                                            // the file names another commit than its own
        File.WriteAllText(file, Marker(sha, now.AddHours(-25)));
        Assert.Equal("no", Read(sha));                                              // older than 24 hours
        File.WriteAllText(file, Marker(sha, now.AddMinutes(30)));
        Assert.Equal("no", Read(sha));                                              // more than the 5-minute clock slack in the future
        File.WriteAllText(file, Marker(sha, now.AddMinutes(2)));
        Assert.Equal("yes", Read(sha));                                             // within the slack
        File.WriteAllText(file, Marker(sha, now.AddHours(-1), refine: false));
        Assert.Equal("no", Read(sha));                                              // a check missing
        File.WriteAllText(file, "garbage");
        Assert.Equal("no", Read(sha));
    }

    [Fact]
    public void TheReleaseTestsRunTheTimingTestsAloneAfterTheMainRunAndAStderrLineDoesNotStopThem()
    {
        // tools/release/tested-marker.ps1's Invoke-ReleaseTests (flaky-tests-1208), through Windows PowerShell with `dotnet` stubbed by a function that
        // writes a line to native stderr: the main run without the Timing tests, then the Timing tests alone, then refine-register; a failure stops the
        // steps after it and no marker is written. The caller's 2>&1 under $ErrorActionPreference 'Stop' once stopped the script at the first stderr line.
        if (!OperatingSystem.IsWindows()) return;
        string repo = AppContext.BaseDirectory;
        while (repo is not null && !File.Exists(Path.Combine(repo, "tools", "release", "tested-marker.ps1"))) repo = Path.GetDirectoryName(repo)!;
        if (repo is null) return;
        string lib = Path.Combine(repo, "tools", "release", "tested-marker.ps1");
        Directory.CreateDirectory(_root);
        string script = Path.Combine(_root, "release-tests.ps1");
        File.WriteAllText(script, """
            param([string]$lib, [string]$root, [string]$main, [string]$timing, [string]$missing)
            $ErrorActionPreference = 'Stop'
            . $lib
            $global:calls = New-Object System.Collections.Generic.List[string]
            function dotnet {
                $line = $args -join ' '; $global:calls.Add($line + $(if ($env:SM_TIMING_ALONE) { " [SM_TIMING_ALONE=$env:SM_TIMING_ALONE]" } else { '' }))
                $code = if ($line -match 'Category!=Timing') { $main } elseif ($line -match 'Category=Timing') { $timing } else { '0' }
                & cmd.exe /c "echo a failing test's message 1>&2 & exit /b $code"
            }
            if ($missing -eq '1') {
                # dotnet cannot start (no such program), after an earlier command left a stale exit code 0
                & cmd.exe /c "exit /b 0"
                function dotnet { $global:calls.Add('missing'); & (Join-Path $root 'no-such-folder\dotnet.exe') @args }
            }
            try {
                $r = Invoke-ReleaseTests $root
                $why = ''
                $m = Write-TestedMarkerIfStable (Join-Path $root 'data') ('a' * 40) $r ([ref]$why)
                "RESULT test=$($r.Test) timing=$($r.Timing) refine=$($r.Refine) marker=$([bool]$m) why=$why"
            } catch { "THREW $_" }
            foreach ($c in $global:calls) { "CALL $c" }
            """);
        string[]? Run(int main, int timing, bool missing = false)
        {
            string cmd = $"& '{script}' -lib '{lib}' -root '{_root}' -main {main} -timing {timing} -missing {(missing ? 1 : 0)} 2>&1 | Out-String";
            var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{cmd}\"")
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            // flaky-tests-1212: a private PC-line root, so Invoke-ReleaseTests' wait for full-test.lock and the PC line (audit-scripts-1211) never sees the real ones.
            // Without it, a filtered run of this test while another worker's full test held the real lock waited up to 60 minutes (seen on this branch's gate run).
            psi.Environment["SM_PC_LINE_ROOT"] = Path.Combine(_root, "pc-line");
            psi.Environment.Remove("SM_TIMING_ALONE");   // review N6: a shell that set it by hand must not change the expected CALL lines (only the Timing call carries it)
            System.Diagnostics.Process p;
            try { p = System.Diagnostics.Process.Start(psi)!; } catch (System.ComponentModel.Win32Exception) { return null; }
            using (p)
            {
                var err = p.StandardError.ReadToEndAsync();
                string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(60_000); _ = err.Result;
                return o.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("RESULT") || l.StartsWith("THREW") || l.StartsWith("CALL")).ToArray();
            }
        }

        var green = Run(0, 0);
        if (green is null) return;                                                  // no Windows PowerShell
        Assert.Equal(
            ["RESULT test=0 timing=0 refine=0 marker=False why=the tree was not clean, or HEAD moved, during the run",     // not a git checkout: no marker
             "CALL test -nologo -v quiet --filter Category!=Timing",
             "CALL test -nologo -v quiet --no-build --filter Category=Timing [SM_TIMING_ALONE=1]",   // flaky-tests-1212: only the Timing step runs the speed tests
             $"CALL run --project {Path.Combine(_root, "src", "SmTool", "SmTool.csproj")} -c Release -- refine-register --check"], green);
        Assert.Equal(
            ["RESULT test=1 timing= refine= marker=False why=a check failed",
             "CALL test -nologo -v quiet --filter Category!=Timing"], Run(1, 0)!);                                        // the Timing tests wait for a green main run
        Assert.Equal(
            ["RESULT test=0 timing=1 refine= marker=False why=a check failed",
             "CALL test -nologo -v quiet --filter Category!=Timing",
             "CALL test -nologo -v quiet --no-build --filter Category=Timing [SM_TIMING_ALONE=1]"], Run(0, 1)!);
        Assert.Equal(
            ["RESULT test=-1 timing= refine= marker=False why=a check failed", "CALL missing"], Run(0, 0, missing: true)!);              // dotnet cannot start: a stale exit code 0 never passes
    }

    [Fact]
    public void TheShipsTimingRunMatchesTheKnownWallClockTests()
    {
        // The ship's second run (`dotnet test --filter Category=Timing`, tools/release/tested-marker.ps1) passes when no test matches, so the tests it exists
        // for must keep their trait (batch 6 review F4). A source scan: the trait sits in the attribute lines right above the test method.
        // flaky-tests-1212 (owner option B, "Skip in normal runs"): each was split. The speed half (named in `known`) also carries [TimingFact] or
        // [TimingTheory], which skips it unless SM_TIMING_ALONE=1 (only the ship's Timing step sets it); the correctness half runs in the main suite.
        string repo = AppContext.BaseDirectory;
        while (repo is not null && !File.Exists(Path.Combine(repo, "tools", "release", "tested-marker.ps1"))) repo = Path.GetDirectoryName(repo)!;
        if (repo is null) return;
        (string File, string Method)[] known =
        [
            (Path.Combine("tests", "SmNet.Tests", "Extras", "Musou", "Campaign", "TfwGrenadeBurstTests.cs"), "A_frag_into_a_packed_crowd_keeps_its_tick_within_a_frame"),
            (Path.Combine("tests", "SmNet.Tests", "Extras", "Warfront", "Battle", "WarfrontCleaveTests.cs"), "A_Warfront_swing_into_200_Orks_keeps_the_server_step_cheap"),
        ];
        (string File, string Method)[] correctness =
        [
            (Path.Combine("tests", "SmNet.Tests", "Extras", "Musou", "Campaign", "TfwGrenadeBurstTests.cs"), "A_frag_into_a_packed_crowd_kills_it"),
            (Path.Combine("tests", "SmNet.Tests", "Extras", "Warfront", "Battle", "WarfrontCleaveTests.cs"), "A_Warfront_swing_strikes_every_Ork_in_the_volume_with_no_cap"),
        ];
        List<string> AttributesOf(string file, string method)
        {
            string path = Path.Combine(repo, file);
            Assert.True(File.Exists(path), $"{file} is gone: move this check with the test");
            var lines = File.ReadAllLines(path);
            int at = Array.FindIndex(lines, l => l.Contains($" {method}("));
            Assert.True(at > 0, $"{method} not found in {file}");
            int i = at - 1;
            var attributes = new List<string>();
            while (i >= 0 && lines[i].TrimStart().StartsWith('[')) attributes.Add(lines[i--]);
            return attributes;
        }
        foreach (var (file, method) in known)
        {
            var attributes = AttributesOf(file, method);
            Assert.Contains(attributes, a => a.Contains("[Trait(\"Category\", \"Timing\")]"));
            Assert.Contains(attributes, a => a.Trim() is "[TimingFact]" or "[TimingTheory]");   // skipped in a plain dotnet test
        }
        foreach (var (file, method) in correctness)
            Assert.DoesNotContain(AttributesOf(file, method), a => a.Contains("Timing"));   // the correctness half stays in the main suite
        // Review F3: a skipped test does not fail `dotnet test`, so the Timing step would go green without timing anything if the attribute's variable or value
        // and the script's drifted apart. Both sides are pinned to the same name and value here.
        string attribute = File.ReadAllText(Path.Combine(repo, "tests", "SmNet.Tests", "TimingFactAttribute.cs"));
        Assert.Contains("public const string Variable = \"SM_TIMING_ALONE\";", attribute);
        Assert.Contains("Environment.GetEnvironmentVariable(Variable) == \"1\"", attribute);
        Assert.Contains("if (!TimingAlone.On) Skip = TimingAlone.SkipReason;", attribute);
        string script = File.ReadAllText(Path.Combine(repo, "tools", "release", "tested-marker.ps1"));
        Assert.Contains("$env:SM_TIMING_ALONE = '1'", script);
    }

    [Fact]
    public void TheBuildIdIsReadFromTheSteamManifestTwoFoldersUp()
    {
        string steamapps = Path.Combine(_root, "steamapps");
        string install = Path.Combine(steamapps, "common", "Game");
        Directory.CreateDirectory(install);
        Assert.Null(GuardIndex.SteamBuildId(install));
        File.WriteAllText(Path.Combine(steamapps, "appmanifest_55150.acf"), "\"AppState\"\n{\n\t\"appid\"\t\t\"55150\"\n\t\"buildid\"\t\t\"7412325\"\n}\n");
        Assert.Equal("7412325", GuardIndex.SteamBuildId(install));
    }

    [Fact]
    public void TheCommandKeepsTheIndexOutsideTheInstallAndGivesTheSameExitCode()
    {
        // A fake install that GameInstall.Validate accepts (data/ and the sanity archive), with one file a package copies.
        string install = Path.Combine(_root, "install");
        string sanity = Path.Combine(install, SmContent.GameInstall.SanityArchive.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(sanity)!);
        File.WriteAllBytes(sanity, Filler(9_000, 4));
        string leaky = Zip(("copy.txt", Filler(9_000, 4)));
        string clean = Zip(("fine.txt", Filler(9_000, 5)));

        Assert.Equal(1, PackageScanCommand.Run(["--against-install", install, "--require-install", leaky]));
        Assert.Equal(1, PackageScanCommand.Run(["--against-install", install, "--require-install", "--index-cache", _cache, leaky]));
        Assert.Equal(1, PackageScanCommand.Run(["--index-cache", _cache, "--against-install", install, "--require-install", leaky]));   // reused hashes: same answer
        Assert.Equal(0, PackageScanCommand.Run(["--against-install", install, "--require-install", "--index-cache", _cache, clean]));
        Assert.Single(Directory.GetFiles(_cache, "install-*.json"));

        // A cache folder inside the install is never used: nothing is written there.
        var before = Directory.GetFileSystemEntries(install, "*", SearchOption.AllDirectories).Order().ToList();
        Assert.Equal(1, PackageScanCommand.Run(["--against-install", install, "--require-install", "--index-cache", Path.Combine(install, "guard"), leaky]));
        Assert.Equal(before, Directory.GetFileSystemEntries(install, "*", SearchOption.AllDirectories).Order().ToList());
    }
}

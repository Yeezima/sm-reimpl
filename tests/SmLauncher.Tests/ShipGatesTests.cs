using System.Diagnostics;

namespace SmLauncher.Tests;

/// <summary>
/// tools/release/ship-gates.ps1 (audit-scripts-1211): the ship's owner gates, run in Windows PowerShell. The approval checker and the branch sweep are
/// replaced by a fake "python" (a .cmd in a temporary folder) and the coordination repository by a temporary git repository: no real decision,
/// session log, GitHub or ship is touched. The ship clone is synthetic too (ShipClone: a local bare "origin" and a single-branch clone of it), so the
/// gate's fetch of every branch never reaches the network.
/// </summary>
public sealed class ShipGatesTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "sm-ship-gates-" + Guid.NewGuid().ToString("N"));

    public ShipGatesTests() => Directory.CreateDirectory(_dir);
    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);   // git's read-only objects
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static string RepoRoot()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root!;
    }

    static string[] Ps(string script, params (string Name, string Value)[] env)
    {
        string lib = Path.Combine(RepoRoot(), "tools", "release", "ship-gates.ps1");
        string cmd = $"$ErrorActionPreference = 'Stop'; . '{lib}'; " + script;
        var psi = new ProcessStartInfo("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", cmd })
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var n in new[] { "SM_COORD_REPO", "SM_VERIFY_APPROVAL", "SM_COORD_REPO_TEST" }) psi.Environment.Remove(n);   // the gates refuse a real ship while one is set
        foreach (var (n, v) in env) psi.Environment[n] = v;
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(120_000), "powershell did not finish in 2 minutes");
        Assert.True(p.ExitCode == 0, e.Result + o.Result);
        return o.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    static string Git(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-C"); psi.ArgumentList.Add(dir);
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        string o = p.StandardOutput.ReadToEnd(), e = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(60_000));
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)}: {e}");
        return o.Trim();
    }

    const string Sha = "0123456789abcdef0123456789abcdef01234567";

    [Theory]
    [InlineData("Candidate: main @ 01234567 (approved)", true)]
    [InlineData("ship 0123456789abcdef0123456789abcdef01234567 now", true)]
    [InlineData("ship 0123456 (seven characters are not enough)", false)]
    [InlineData("ship 01234568 instead", false)]
    [InlineData("ship x01234567y glued into a word", false)]
    public void The_decision_must_name_the_shipped_commit(string text, bool ok)
    {
        var o = Ps($"$r = Test-DecisionNamesCommit '{text}' '{Sha}' {{ param($x) $null }}; 'OK=' + $r.Ok");
        Assert.Contains("OK=" + ok, o);
    }

    [Fact]
    public void A_candidate_with_exactly_the_shipped_tree_counts()
    {
        // The candidate abcdef12 was merged as it was: its tree is the merge commit's tree.
        var o = Ps($"$trees = @{{ '{Sha}' = 'T1'; 'abcdef12' = 'T1'; 'feedbeef' = 'T2' }}; " +
                   $"$r = Test-DecisionNamesCommit 'Candidate: integration @ abcdef12' '{Sha}' {{ param($x) $trees[$x] }}; 'OK=' + $r.Ok; 'HOW=' + $r.How; " +
                   $"$r = Test-DecisionNamesCommit 'Candidate: integration @ feedbeef' '{Sha}' {{ param($x) $trees[$x] }}; 'OK2=' + $r.Ok");
        Assert.Contains("OK=True", o);
        Assert.Contains(o, l => l.StartsWith("HOW=names abcdef12, the same tree"));
        Assert.Contains("OK2=False", o);
    }

    [Fact]
    public void SkipTests_needs_the_word_in_the_decision()
    {
        var o = Ps("'A=' + (Test-DecisionAllowsSkipTests 'ship it with -SkipTests (owner)'); 'B=' + (Test-DecisionAllowsSkipTests 'ship it, skip nothing'); 'C=' + (Test-DecisionAllowsSkipTests 'no--SkipTestsX')");
        Assert.Equal(new[] { "A=True", "B=False", "C=False" }, o);
    }

    [Fact]
    public void The_sweep_json_is_read_by_its_branch_field_and_every_row_must_be_named()
    {
        string json = "'{\"base\": \"origin/main\", \"rows\": [{\"branch\": \"claude/classic-ui-1210\", \"where\": \"local+origin\"}, {\"branch\": \"origin/claude/heavy-cables-r1\", \"where\": \"origin\"}]}'";
        var o = Ps($"$b = ConvertFrom-SweepJson {json}; 'N=' + $b.Count; $b | ForEach-Object {{ 'B=' + $_ }}; " +
                   "$u = Get-UnnamedSweepBranches $b 'Ship main; classic-ui stays out: claude/classic-ui-1210 (owner)'; $u | ForEach-Object { 'U=' + $_ }; " +
                   "$u2 = Get-UnnamedSweepBranches $b 'named: claude/classic-ui-1210, claude/heavy-cables-r1'; 'U2=' + $u2.Count; " +
                   "$u3 = Get-UnnamedSweepBranches $b 'named: claude/classic-ui-1210-old and claude/heavy-cables-r12'; 'U3=' + $u3.Count");
        Assert.Contains("N=2", o);
        Assert.Contains("B=claude/classic-ui-1210", o);
        Assert.Contains("B=origin/claude/heavy-cables-r1", o);
        Assert.Equal(new[] { "U=origin/claude/heavy-cables-r1" }, o.Where(l => l.StartsWith("U=")).ToArray());
        Assert.Contains("U2=0", o);
        Assert.Contains("U3=2", o);   // a longer name that only starts with the branch's name does not name it
    }

    [Fact]
    public void An_unreadable_sweep_never_reads_as_no_branches()
    {
        // The old markdown table, JSON without "rows", a row without a branch, plain junk: all $null (refused). An empty "rows" is a real 0.
        var o = Ps("'A=' + ($null -eq (ConvertFrom-SweepJson '| date | tip |')); 'B=' + ($null -eq (ConvertFrom-SweepJson '{\"base\": \"main\"}')); " +
                   "'C=' + ($null -eq (ConvertFrom-SweepJson '{\"rows\": [{\"tip\": \"abc\"}]}')); 'D=' + ($null -eq (ConvertFrom-SweepJson 'x')); " +
                   "$e = ConvertFrom-SweepJson '{\"rows\": []}'; 'E=' + ($null -eq $e) + ' ' + @($e).Count; " +
                   "'F=' + ($null -eq (ConvertFrom-SweepJson '{\"rows\": null}')); 'G=' + ($null -eq (ConvertFrom-SweepJson '{\"rows\": [null]}'))");
        Assert.Equal(new[] { "A=True", "B=True", "C=True", "D=True", "E=False 0", "F=True", "G=True" }, o);
    }

    [Fact]
    public void Remote_branches_must_match_ls_remote_exactly()
    {
        const string a = "1111111111111111111111111111111111111111", b = "2222222222222222222222222222222222222222";
        string ls = $"@(\"{a}`trefs/heads/main\", \"{b}`trefs/heads/claude/x\")";   // ls-remote separates with a tab
        var o = Ps($"$r = Compare-RemoteBranches {ls} @('{a} refs/remotes/origin/main', '{a} refs/remotes/origin/HEAD', '{b} refs/remotes/origin/claude/x'); 'OK=' + $r.Ok + ' ' + $r.Count; " +
                   $"$r = Compare-RemoteBranches {ls} @('{a} refs/remotes/origin/main'); 'MISS=' + $r.Ok + ' ' + $r.Why; " +
                   $"$r = Compare-RemoteBranches {ls} @('{a} refs/remotes/origin/main', '{a} refs/remotes/origin/claude/x', '{b} refs/remotes/origin/old'); 'BAD=' + $r.Ok + ' ' + $r.Why; " +
                   $"$r = Compare-RemoteBranches @() @('{a} refs/remotes/origin/main'); 'NONE=' + $r.Ok");
        Assert.Contains("OK=True 2", o);
        Assert.Contains(o, l => l.StartsWith("MISS=False") && l.Contains("not fetched: claude/x"));
        Assert.Contains(o, l => l.StartsWith("BAD=False") && l.Contains("gone from origin: old") && l.Contains("another tip on origin: claude/x"));
        Assert.Contains("NONE=False", o);
    }

    static string GitC(string dir, params string[] args) =>
        Git(dir, new[] { "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false" }.Concat(args).ToArray());

    /// <summary>
    /// The ship clone, synthetic: a seed repository with main and, optionally, a branch with one commit not in main; a bare "origin" cloned from it;
    /// and a single-branch clone of main from that origin (git clone --single-branch --branch main), as the ship runs from. All local: no network.
    /// </summary>
    string ShipClone(string? unmergedBranch = null)
    {
        string root = Path.Combine(_dir, "ship-" + Guid.NewGuid().ToString("N")[..8]);
        string seed = Path.Combine(root, "seed"), origin = Path.Combine(root, "origin.git"), clone = Path.Combine(root, "clone");
        Directory.CreateDirectory(seed);
        Git(seed, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(seed, "a.txt"), "main\n");
        Git(seed, "add", "-A");
        GitC(seed, "commit", "-q", "-m", "main");
        if (unmergedBranch is not null)
        {
            Git(seed, "checkout", "-q", "-b", unmergedBranch);
            File.WriteAllText(Path.Combine(seed, "b.txt"), "work\n");
            Git(seed, "add", "-A");
            GitC(seed, "commit", "-q", "-m", "work not in main");
            Git(seed, "checkout", "-q", "main");
        }
        Git(root, "clone", "-q", "--bare", seed, origin);
        Git(root, "clone", "-q", "--single-branch", "--branch", "main", origin, clone);
        return clone;
    }

    /// <summary>
    /// A temporary coordination repository with one committed decision, and a fake python that answers for both scripts. The sweep answers with
    /// canned JSON rows (sweepRows: branch names separated by ';'), or, with dynamicSweep, lists the --repo's refs/remotes/origin branches that
    /// hold commits not in origin/main (what the real sweep sees in that clone), or with sweepStdout/sweepStderr as given.
    /// </summary>
    (string Coord, string Python) Fixture(string decision, string sweepRows, int verifyExit, int sweepExit = 0, bool dynamicSweep = false, string? sweepStdout = null, string sweepStderr = "")
    {
        string root = Path.Combine(_dir, "fx-" + Guid.NewGuid().ToString("N")[..8]);
        string coord = Path.Combine(root, "coord");
        Directory.CreateDirectory(Path.Combine(coord, "decisions"));
        Directory.CreateDirectory(Path.Combine(coord, "operations"));
        File.WriteAllText(Path.Combine(coord, "operations", "branch_sweep.py"), "# stand-in\n");
        File.WriteAllText(Path.Combine(coord, "decisions", "ship.md"), decision);
        Git(coord, "init", "-q");
        Git(coord, "add", "-A");
        GitC(coord, "commit", "-q", "-m", "fixture");
        string outFile = Path.Combine(root, "sweep.json"), errFile = Path.Combine(root, "sweep.err"), dyn = Path.Combine(root, "sweep.ps1");
        var rows = sweepRows.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(b => $"{{\"branch\": \"{b}\", \"where\": \"origin\"}}");
        File.WriteAllText(outFile, sweepStdout ?? "{\"base\": \"origin/main\", \"rows\": [" + string.Join(", ", rows) + "]}\r\n");
        File.WriteAllText(errFile, sweepStderr + "\r\n");
        File.WriteAllText(dyn, "param([string]$Repo)\r\n$rows = @()\r\n" +
            "foreach ($l in @(git -C $Repo for-each-ref '--format=%(refname:short)' refs/remotes/origin)) {\r\n" +
            "  if ($l -eq 'origin/main' -or $l -eq 'origin/HEAD' -or $l -eq 'origin') { continue }\r\n" +
            "  if ([int](git -C $Repo rev-list --count \"origin/main..$l\") -gt 0) { $rows += [pscustomobject]@{ branch = $l; where = 'origin' } }\r\n" +
            "}\r\n'{\"base\": \"origin/main\", \"rows\": [' + (($rows | ForEach-Object { '{\"branch\": \"' + $_.branch + '\"}' }) -join ', ') + ']}'\r\n");
        string py = Path.Combine(root, "fake-python.cmd");
        File.WriteAllText(py, "@echo off\r\n" +
            "echo %~2| findstr /i /c:\"branch_sweep.py\" >nul || goto verify\r\n" +
            (dynamicSweep
                ? "powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + dyn + "\" \"%~4\"\r\nexit /b %errorlevel%\r\n"
                : "type \"" + outFile + "\"\r\ntype \"" + errFile + "\" 1>&2\r\nexit /b " + sweepExit + "\r\n") +
            ":verify\r\necho verify %3\r\nexit /b " + verifyExit + "\r\n");
        return (coord, py);
    }

    string[] Gates(string coord, string py, string approval, bool skipTests, string sha, string? repo = null, string extra = "", params (string, string)[] env)
    {
        string verify = Path.Combine(_dir, "verify_approval.py");
        File.WriteAllText(verify, "# stand-in\n");
        repo ??= ShipClone();
        return Ps($"$g = Invoke-ShipGates -RepoRoot '{repo}' -CommitSha '{sha}' -Approval '{approval}' -SkipTests:${skipTests.ToString().ToLower()} -CoordRepo '{coord}' -VerifyScript '{verify}' -Python '{py}'{extra}; " +
                  "'A=' + $g.Approval.Ok + ' ' + $g.Approval.Why; 'S=' + $g.SkipTests.Ok + ' ' + $g.SkipTests.Why; 'W=' + $g.Sweep.Ok + ' ' + $g.Sweep.Why", env);
    }

    [Fact]
    public void Gates_pass_for_a_verified_approval_of_this_commit_with_every_branch_named()
    {
        var (coord, py) = Fixture($"# Ship\nCandidate: main @ {Sha[..8]}\nStays out: claude/classic-ui-1210\n> Ship it now please\n", "claude/classic-ui-1210", 0);
        var o = Gates(coord, py, "decisions/ship.md", false, Sha);
        Assert.Contains(o, l => l.StartsWith("A=True decisions/ship.md verified"));
        Assert.Contains(o, l => l.StartsWith("S=True"));
        Assert.Contains(o, l => l.StartsWith("W=True 1 unmerged"));
    }

    [Fact]
    public void Gates_refuse_a_failed_check_another_commit_an_unnamed_branch_and_an_unapproved_SkipTests()
    {
        var (coord, py) = Fixture($"Candidate: main @ {Sha[..8]}\n> Ship it now please\n", "claude/forgotten-1211", 1);
        var o = Gates(coord, py, "ship.md", true, Sha);
        Assert.Contains(o, l => l.StartsWith("A=False verify_approval.py decisions/ship.md failed (exit 1)"));
        Assert.Contains(o, l => l.StartsWith("S=False -SkipTests needs a verified approval"));
        Assert.Contains(o, l => l.StartsWith("W=False 1 branch(es)") && l.Contains("claude/forgotten-1211"));

        o = Gates(coord, py, "decisions/ship.md", false, "fedcba9876543210fedcba9876543210fedcba98");
        Assert.Contains(o, l => l.StartsWith("A=False decisions/ship.md names no commit id"));

        o = Gates(coord, py, "", false, Sha);
        Assert.Contains(o, l => l.StartsWith("A=False no -Approval"));
    }

    [Fact]
    public void SkipTests_passes_only_when_the_verified_decision_says_so_and_a_failing_sweep_refuses()
    {
        var (coord, py) = Fixture($"Candidate: main @ {Sha[..8]}, owner approves -SkipTests for it\n> Ship it now please\n", "", 0, sweepExit: 2);
        var o = Gates(coord, py, "decisions/ship.md", true, Sha);
        Assert.Contains(o, l => l.StartsWith("A=True"));
        Assert.Contains(o, l => l.StartsWith("S=True"));
        Assert.Contains(o, l => l.StartsWith("W=False branch_sweep.py failed (exit 2)"));
    }

    [Fact]
    public void The_sweep_sees_an_unmerged_origin_branch_from_a_single_branch_clone()
    {
        // A-B1: the ship clone holds main only. Without the gate's fetch the sweep would see no branch and pass vacuously.
        string clone = ShipClone("claude/forgotten-1211");
        Assert.Equal("", Git(clone, "for-each-ref", "refs/remotes/origin/claude"));
        var (coord, py) = Fixture($"Candidate: main @ {Sha[..8]}\n> Ship it now please\n", "", 0, dynamicSweep: true);
        var o = Gates(coord, py, "decisions/ship.md", false, Sha, clone);
        Assert.Contains(o, l => l.StartsWith("W=False 1 branch(es)") && l.Contains("origin/claude/forgotten-1211"));
        Assert.NotEqual("", Git(clone, "for-each-ref", "refs/remotes/origin/claude/forgotten-1211"));

        // Named in the decision ("stays out"), the same clone passes, and the sweep's count is the real one.
        File.WriteAllText(Path.Combine(coord, "decisions", "ship.md"), $"Candidate: main @ {Sha[..8]}\nStays out: claude/forgotten-1211\n> Ship it now please\n");
        GitC(coord, "commit", "-q", "-am", "named");
        o = Gates(coord, py, "decisions/ship.md", false, Sha, clone);
        Assert.Contains(o, l => l.StartsWith("W=True 1 unmerged") && l.Contains("origin branch(es) fetched"));
    }

    [Fact]
    public void The_sweep_refuses_when_origin_cannot_be_fetched_or_the_sweep_is_the_local_only_one()
    {
        var (coord, py) = Fixture($"Candidate: main @ {Sha[..8]}\n> Ship it now please\n", "", 0);
        string clone = ShipClone();
        Git(clone, "remote", "set-url", "origin", Path.Combine(_dir, "no-such-origin.git"));
        var o = Gates(coord, py, "decisions/ship.md", false, Sha, clone);
        Assert.Contains(o, l => l.StartsWith("W=False fetching every branch of origin failed"));

        // The sweep on agent-coordination main before Part C: no --json (argparse exit 2).
        (coord, py) = Fixture($"Candidate: main @ {Sha[..8]}\n> Ship it now please\n", "", 0, sweepExit: 2, sweepStdout: "",
            sweepStderr: "branch_sweep.py: error: unrecognized arguments: --json");
        o = Gates(coord, py, "decisions/ship.md", false, Sha);
        Assert.Contains(o, l => l.StartsWith("W=False branch_sweep.py failed (exit 2)") && l.Contains("remote-aware sweep"));

        // A sweep that exits 0 with something that is not its JSON (e.g. the old table) is refused, never "0 branches".
        (coord, py) = Fixture($"Candidate: main @ {Sha[..8]}\n> Ship it now please\n", "", 0, sweepStdout: "| date | branch |\r\n|---|---|\r\n\r\n0 branch(es)");
        o = Gates(coord, py, "decisions/ship.md", false, Sha);
        Assert.Contains(o, l => l.StartsWith("W=False branch_sweep.py --json gave no readable rows"));
    }

    [Fact]
    public void A_real_ship_refuses_while_an_override_variable_is_set_and_a_dry_run_honours_it()
    {
        var (coord, py) = Fixture($"Candidate: main @ {Sha[..8]}\n> Ship it now please\n", "", 0);
        var o = Gates(coord, py, "decisions/ship.md", false, Sha, env: ("SM_VERIFY_APPROVAL", Path.Combine(_dir, "other.py")));
        Assert.Contains(o, l => l.StartsWith("A=False SM_VERIFY_APPROVAL set: a real ship checks the default files only"));
        Assert.Contains(o, l => l.StartsWith("W=False SM_VERIFY_APPROVAL set"));
        o = Gates(coord, py, "decisions/ship.md", false, Sha, extra: " -AllowOverrides", env: ("SM_COORD_REPO_TEST", coord));
        Assert.Contains(o, l => l.StartsWith("A=True"));
        Assert.Contains(o, l => l.StartsWith("W=True 0 unmerged"));
    }

    [Fact]
    public void Approval_paths_resolve_inside_the_coordination_repository_only()
    {
        var o = Ps("$c = 'C:\\coord'; 'A=' + (Resolve-ApprovalPath 'x.md' $c); 'B=' + (Resolve-ApprovalPath 'decisions/x.md' $c); 'C=' + (Resolve-ApprovalPath 'C:\\coord\\decisions\\x.md' $c); 'D=' + ($null -eq (Resolve-ApprovalPath 'C:\\elsewhere\\x.md' $c)); 'E=' + ($null -eq (Resolve-ApprovalPath '..\\x.md' $c))");
        Assert.Equal(new[] { "A=decisions/x.md", "B=decisions/x.md", "C=decisions/x.md", "D=True", "E=True" }, o);
    }
}

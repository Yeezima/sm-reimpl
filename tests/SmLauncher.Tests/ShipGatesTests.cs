using System.Diagnostics;

namespace SmLauncher.Tests;

/// <summary>
/// tools/release/ship-gates.ps1 (audit-scripts-1211): the ship's owner gates, run in Windows PowerShell. The approval checker and the branch sweep are
/// replaced by a fake "python" (a .cmd in a temporary folder) and the coordination repository by a temporary git repository: no real decision,
/// session log, GitHub or ship is touched. Tree lookups read this repository only (read-only git rev-parse).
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
    public void The_sweep_table_is_read_by_its_branch_column_and_every_row_must_be_named()
    {
        string table = "@('| date | branch | tip | commits | zip | in active-batches | last commit |', '|---|---|---|---|---|---|---|', " +
                       "'| 2026-12-10T22:00 | claude/classic-ui-1210 | b471fd71 | 9 | - | yes | M1 repair |', " +
                       "'| 2026-12-10T21:00 | origin/claude/heavy-cables-r1 | 1234abcd | 2 | - | NO | cables |', '', '2 branch(es) with work not in main (last 14 days); 1 not listed.')";
        var o = Ps($"$b = ConvertFrom-SweepTable {table}; 'N=' + $b.Count; $b | ForEach-Object {{ 'B=' + $_ }}; " +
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

    /// <summary>A temporary coordination repository with one committed decision, and a fake python that answers for both scripts.</summary>
    (string Coord, string Python) Fixture(string decision, string sweepRows, int verifyExit, int sweepExit = 0)
    {
        string coord = Path.Combine(_dir, "coord");
        Directory.CreateDirectory(Path.Combine(coord, "decisions"));
        Directory.CreateDirectory(Path.Combine(coord, "operations"));
        File.WriteAllText(Path.Combine(coord, "operations", "branch_sweep.py"), "# stand-in\n");
        File.WriteAllText(Path.Combine(coord, "decisions", "ship.md"), decision);
        Git(coord, "init", "-q");
        Git(coord, "add", "-A");
        Git(coord, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "fixture");
        string sweep = Path.Combine(_dir, "sweep.txt");
        File.WriteAllLines(sweep, new[] { "| date | branch | tip | commits | zip | in active-batches | last commit |", "|---|---|---|---|---|---|---|" }.Concat(sweepRows.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(b => $"| 2026-12-10T22:00 | {b} | 1234abcd | 1 | - | yes | work |")));
        string py = Path.Combine(_dir, "fake-python.cmd");
        File.WriteAllText(py, "@echo off\r\n" +
            "echo %~2| findstr /i /c:\"branch_sweep.py\" >nul && (type \"" + sweep + "\" & exit /b " + sweepExit + ")\r\n" +
            "echo verify %3\r\nexit /b " + verifyExit + "\r\n");
        return (coord, py);
    }

    string[] Gates(string coord, string py, string approval, bool skipTests, string sha)
    {
        string verify = Path.Combine(_dir, "verify_approval.py");
        File.WriteAllText(verify, "# stand-in\n");
        return Ps($"$g = Invoke-ShipGates -RepoRoot '{RepoRoot()}' -CommitSha '{sha}' -Approval '{approval}' -SkipTests:${skipTests.ToString().ToLower()} -CoordRepo '{coord}' -VerifyScript '{verify}' -Python '{py}'; " +
                  "'A=' + $g.Approval.Ok + ' ' + $g.Approval.Why; 'S=' + $g.SkipTests.Ok + ' ' + $g.SkipTests.Why; 'W=' + $g.Sweep.Ok + ' ' + $g.Sweep.Why");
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
    public void Approval_paths_resolve_inside_the_coordination_repository_only()
    {
        var o = Ps("$c = 'C:\\coord'; 'A=' + (Resolve-ApprovalPath 'x.md' $c); 'B=' + (Resolve-ApprovalPath 'decisions/x.md' $c); 'C=' + (Resolve-ApprovalPath 'C:\\coord\\decisions\\x.md' $c); 'D=' + ($null -eq (Resolve-ApprovalPath 'C:\\elsewhere\\x.md' $c)); 'E=' + ($null -eq (Resolve-ApprovalPath '..\\x.md' $c))");
        Assert.Equal(new[] { "A=decisions/x.md", "B=decisions/x.md", "C=decisions/x.md", "D=True", "E=True" }, o);
    }
}

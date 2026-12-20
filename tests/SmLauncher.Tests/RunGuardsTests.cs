using System.Diagnostics;

namespace SmLauncher.Tests;

/// <summary>
/// tools/run-guards.ps1 (audit-scripts-1211): the lock files, the windowed slot, the Godot cap and the PC line checks behind godot.cmd, bots.cmd and
/// the release tests, run in Windows PowerShell against a temporary lock root (SM_PC_LINE_ROOT), never the live %LOCALAPPDATA%\sm-reimpl locks.
/// The only process started is a sleeping powershell that stands for "another live process"; it is stopped by its own PID.
/// </summary>
public sealed class RunGuardsTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "sm-run-guards-" + Guid.NewGuid().ToString("N"));
    Process? _sleeper;

    public RunGuardsTests() => Directory.CreateDirectory(Path.Combine(_root, "pc-line"));

    public void Dispose()
    {
        if (_sleeper is { HasExited: false }) { try { _sleeper.Kill(entireProcessTree: true); _sleeper.WaitForExit(10_000); } catch (InvalidOperationException) { } }
        _sleeper?.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>A live process that is not an ancestor of the PowerShell under test (a sibling).</summary>
    int Sleeper()
    {
        var psi = new ProcessStartInfo("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-Command", "Start-Sleep -Seconds 120" })
        { UseShellExecute = false, CreateNoWindow = true };
        _sleeper = Process.Start(psi)!;
        return _sleeper.Id;
    }

    static string Lib()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return Path.Combine(root!, "tools", "run-guards.ps1");
    }

    /// <summary>Runs the script after dot-sourcing run-guards.ps1 with the temporary root; returns its output lines.</summary>
    string[] Ps(string script, params (string Name, string Value)[] env)
    {
        string cmd = $"$ErrorActionPreference = 'Stop'; . '{Lib()}'; " + script;
        var psi = new ProcessStartInfo("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", cmd })
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.Environment["SM_PC_LINE_ROOT"] = _root;
        psi.Environment.Remove("SM_GODOT_CAP");
        psi.Environment.Remove("SM_WINDOWED_SLOT_HELD");
        psi.Environment.Remove("SM_FULL_TEST_LOCK_HELD");
        psi.Environment.Remove("SM_GODOT_OWNER_FLOW");
        psi.Environment.Remove("SM_AGENT_ID");
        foreach (var (n, v) in env) psi.Environment[n] = v;
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(120_000), "powershell did not finish in 2 minutes");
        Assert.True(p.ExitCode == 0, e.Result + o.Result);
        return o.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    string LockPath(string name) => Path.Combine(_root, name);
    static string Utc(DateTime t) => t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    [Fact]
    public void A_lock_is_taken_once_reused_by_its_own_process_and_removed_on_exit()
    {
        var o = Ps("$p = Join-Path (Get-SmLockRoot) 'full-test.lock'; $h = Enter-SmLock -Path $p -Who 'unit test'; 'TAKEN=' + $h.Taken; " +
                   "'FIRST=' + ((Get-Content $p) -split ' ')[0]; 'PID=' + $PID; 'WHO=' + ((Get-Content $p) -split ' ')[1]; " +
                   "$h2 = Enter-SmLock -Path $p -Who again; 'AGAIN=' + $h2.Taken; Exit-SmLock $h2; 'AFTER2=' + (Test-Path $p); Exit-SmLock $h; 'AFTER=' + (Test-Path $p)");
        Assert.Contains("TAKEN=True", o);
        Assert.Equal(o.Single(l => l.StartsWith("PID="))[4..], o.Single(l => l.StartsWith("FIRST="))[6..]);
        Assert.Contains("WHO=unit_test", o);
        Assert.Contains("AGAIN=False", o);   // its own lock: used as is
        Assert.Contains("AFTER2=True", o);   // and never removed by the run that only reused it
        Assert.Contains("AFTER=False", o);
    }

    [Fact]
    public void A_lock_of_an_exited_process_is_replaced_and_one_of_a_live_process_refuses()
    {
        File.WriteAllText(LockPath("full-test.lock"), "999999 gone 2026-12-01T00:00:00Z\n");   // never a PID: Windows PIDs are multiples of 4
        var o = Ps("$h = Enter-SmLock -Path (Join-Path (Get-SmLockRoot) 'full-test.lock') -Who t -Quiet; 'TAKEN=' + $h.Taken; Exit-SmLock $h");
        Assert.Contains("TAKEN=True", o);

        int other = Sleeper();
        File.WriteAllText(LockPath("full-test.lock"), $"{other} someone-else {Utc(DateTime.UtcNow.AddMinutes(1))}\n");
        o = Ps("$h = Enter-SmLock -Path (Join-Path (Get-SmLockRoot) 'full-test.lock') -Who t; 'NULL=' + ($null -eq $h); 'HOLDER=' + $script:SmLockHolder");
        Assert.Contains("NULL=True", o);
        Assert.Contains(o, l => l.StartsWith("HOLDER=" + other));
        Assert.StartsWith(other.ToString(), File.ReadAllText(LockPath("full-test.lock")));   // never touched
    }

    [Fact]
    public void A_live_pid_that_started_after_the_lock_was_written_is_a_reused_pid()
    {
        int other = Sleeper();
        File.WriteAllText(LockPath("full-test.lock"), $"{other} old {Utc(DateTime.UtcNow.AddHours(-3))}\n");
        var o = Ps("'LIVE=' + (Test-SmLockLive (Read-SmLock (Join-Path (Get-SmLockRoot) 'full-test.lock')))");
        Assert.Contains("LIVE=False", o);
    }

    [Fact]
    public void The_windowed_slot_refuses_a_second_client_unless_the_holder_is_this_run()
    {
        int other = Sleeper();
        File.WriteAllText(LockPath("windowed-slot.lock"), $"{other} other-worker {Utc(DateTime.UtcNow.AddMinutes(1))}\n");
        var o = Ps("try { $null = Enter-WindowedSlot 'test'; 'TOOK' } catch { 'REFUSED=' + $_.Exception.Message }");
        Assert.Contains(o, l => l.StartsWith("REFUSED=The windowed slot is in use"));
        // A worker that took the slot itself in another process names its PID: the run uses the slot as is and leaves it.
        o = Ps("$h = Enter-WindowedSlot 'test'; 'TAKEN=' + $h.Taken; Exit-WindowedSlot $h", ("SM_WINDOWED_SLOT_HELD", other.ToString()));
        Assert.Contains("TAKEN=False", o);
        Assert.StartsWith(other.ToString(), File.ReadAllText(LockPath("windowed-slot.lock")));
        // Free: taken, re-pointed at the started client, removed at its end.
        File.Delete(LockPath("windowed-slot.lock"));
        o = Ps($"$h = Enter-WindowedSlot 'test'; Set-WindowedSlotPid $h {other}; 'NOW=' + ((Get-Content (Get-WindowedSlotPath)) -split ' ')[0]; Exit-WindowedSlot $h; 'GONE=' + -not (Test-Path (Get-WindowedSlotPath))");
        Assert.Contains("NOW=" + other, o);
        Assert.Contains("GONE=True", o);
        // The re-pointed lock still says whose client it is (A-C8): SM_AGENT_ID, else the checkout folder's name.
        o = Ps($"$h = Enter-WindowedSlot 'test'; Set-WindowedSlotPid $h {other}; 'WHO=' + ((Get-Content (Get-WindowedSlotPath)) -split ' ')[1]; Exit-WindowedSlot $h", ("SM_AGENT_ID", "audit batch/7"));
        Assert.Contains("WHO=quiet-launch:audit_batch_7", o);
        string checkout = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Lib()))!);
        o = Ps($"$h = Enter-WindowedSlot 'test'; Set-WindowedSlotPid $h {other}; 'WHO=' + ((Get-Content (Get-WindowedSlotPath)) -split ' ')[1]; Exit-WindowedSlot $h");
        Assert.Contains("WHO=quiet-launch:" + System.Text.RegularExpressions.Regex.Replace(checkout, @"[^\w.-]", "_"), o);
    }

    [Trait("Category", "Guard")]   // guards.cmd
    [Fact]
    public void The_Godot_cap_is_ten_and_can_only_be_lowered()
    {
        string probe = "foreach ($c in @(@(9,1), @(10,1), @(4,7), @(0,10), @(0,11))) { try { Assert-GodotCap -Current $c[0] -Adding $c[1]; \"OK $($c[0])+$($c[1])\" } catch { \"NO $($c[0])+$($c[1])\" } }; 'CAP=' + (Get-GodotCap)";
        var o = Ps(probe);
        Assert.Equal(new[] { "OK 9+1", "NO 10+1", "NO 4+7", "OK 0+10", "NO 0+11", "CAP=10" }, o);
        Assert.Contains("CAP=3", Ps("'CAP=' + (Get-GodotCap)", ("SM_GODOT_CAP", "3")));
        Assert.Contains("CAP=10", Ps("'CAP=' + (Get-GodotCap)", ("SM_GODOT_CAP", "50")));
        // An owner flow (ship.cmd sets SM_GODOT_OWNER_FLOW=1) passes the cap of 10 with a warning up to 18 instances in all; past 18 it is refused
        // (owner decision 2026-12-11): 17+1 = 18 passes, 18+1 = 19 is refused.
        Assert.Equal(new[] { "OK 10+1", "OK 4+7", "OK 17+1", "OK 10+8", "NO 18+1", "NO 10+9" }, Ps("foreach ($c in @(@(10,1), @(4,7), @(17,1), @(10,8), @(18,1), @(10,9))) { try { Assert-GodotCap -Current $c[0] -Adding $c[1] 3>$null; \"OK $($c[0])+$($c[1])\" } catch { \"NO $($c[0])+$($c[1])\" } }", ("SM_GODOT_OWNER_FLOW", "1")));
        var exes = Ps("foreach ($n in 'Godot_v4.7.2-stable_mono_win64_console.exe','C:\\x\\Godot_v4.7.2-stable_mono_win64.exe','sm-reimpl.console.exe','sm-reimpl.exe','SmServer.exe','dotnet.exe','0 - SM Reimpl Launcher.exe') { \"$n=$(Test-GodotExe $n)\" }; 'COUNT=' + (Get-GodotCount)");
        Assert.Equal(new[] { "True", "True", "True", "True", "False", "False", "False" }, exes.Take(7).Select(l => l[(l.LastIndexOf('=') + 1)..]).ToArray());
        Assert.Matches(@"^COUNT=\d+$", exes[7]);
    }

    static string Slot(string id, string kind, int pid, string startExpr, bool reserved = false) =>
        $"@{{ id = '{id}'; batch = 'b'; kind = '{kind}'; windowed = $false; ownerPid = {pid}; ownerStart = {startExpr}; started = '2026-12-11T00:00:00Z'; reserved = ${reserved.ToString().ToLower()} }} | ConvertTo-Json | Set-Content -Encoding UTF8 ";

    [Fact]
    public void A_full_test_waits_for_the_PC_line_with_a_limit()
    {
        int other = Sleeper();
        string run = Path.Combine(_root, "pc-line", "run.json"), run2 = Path.Combine(_root, "pc-line", "run-2.json");
        // Nothing in the line: the lock is taken at once.
        var o = Ps("$r = Enter-FullTestLock -Who t -MaxWaitMinutes 0.01 -PollSeconds 0.1; 'OK=' + $r.Ok; Exit-SmLock $r.Handle");
        Assert.Contains("OK=True", o);
        // A full test of another worker in the line: busy, and the wait ends at its limit with the reason.
        o = Ps(Slot("other-full", "fulltest", other, $"([SmTools.RunGuards]::Start({other}))") + $"'{run}'; 'BUSY=' + (Get-PcLineBusy); " +
               "$r = Enter-FullTestLock -Who t -MaxWaitMinutes 0.005 -PollSeconds 0.1; 'OK=' + $r.Ok; 'WHY=' + $r.Reason; 'LOCK=' + (Test-Path (Join-Path (Get-SmLockRoot) 'full-test.lock'))");
        Assert.Contains(o, l => l.StartsWith("BUSY=the PC line runs a full test (other-full)"));
        Assert.Contains("OK=False", o);
        Assert.Contains(o, l => l.StartsWith("WHY=waited") && l.Contains("other-full"));
        Assert.Contains("LOCK=False", o);
        // One client job alone leaves room; a second job fills the PC.
        o = Ps(Slot("other-client", "client", other, $"([SmTools.RunGuards]::Start({other}))") + $"'{run}'; 'BUSY1=' + (Get-PcLineBusy); " +
               Slot("other-bots", "bots", other, $"([SmTools.RunGuards]::Start({other}))") + $"'{run2}'; 'BUSY2=' + (Get-PcLineBusy)");
        Assert.Contains("BUSY1=", o);
        Assert.Contains(o, l => l.StartsWith("BUSY2=the PC line runs two jobs"));
        // A slot whose waiter is gone (wrong start time: a reused PID) does not count.
        o = Ps(Slot("stale", "fulltest", other, "12345") + $"'{run}'; Remove-Item '{run2}'; 'BUSY=' + (Get-PcLineBusy)");
        Assert.Contains("BUSY=", o);
    }

    [Fact]
    public void Inside_a_PC_line_job_the_line_is_not_waited_for()
    {
        string run = Path.Combine(_root, "pc-line", "run.json");
        // The job's waiter is a parent of this PowerShell (here the test host): the run is that job, so its own slot does not block it.
        var o = Ps("$parent = (Get-SmAncestors)[1]; " + Slot("my-full", "fulltest", 0, "([SmTools.RunGuards]::Start($parent))").Replace("ownerPid = 0", "ownerPid = $parent") + $"'{run}'; " +
                   "'INSIDE=' + (Test-InsidePcLineJob); 'BUSY=' + (Get-PcLineBusy); $r = Enter-FullTestLock -Who t -MaxWaitMinutes 0.005 -PollSeconds 0.1; 'OK=' + $r.Ok; Exit-SmLock $r.Handle");
        Assert.Contains("INSIDE=True", o);
        Assert.Contains(o, l => l.StartsWith("BUSY=the PC line runs a full test (my-full)"));
        Assert.Contains("OK=True", o);
    }
}

/// <summary>
/// tools/mapmaker-restart.ps1 refuses from a git worktree (audit-scripts-1211). Run as a COPY in a temporary fake checkout whose .git is a file and
/// which has no mapmaker project: even a broken guard only reaches a failing `dotnet build` of a missing project, never the owner's editor.
/// </summary>
public sealed class MapmakerRestartGuardTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "sm-mm-restart-" + Guid.NewGuid().ToString("N"));

    public MapmakerRestartGuardTests() => Directory.CreateDirectory(Path.Combine(_dir, "tools"));
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } }

    (int Code, string Out) Run(bool test, string? control)
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        string copy = Path.Combine(_dir, "tools", "mapmaker-restart.ps1");
        File.Copy(Path.Combine(root!, "tools", "mapmaker-restart.ps1"), copy, overwrite: true);
        File.WriteAllText(Path.Combine(_dir, ".git"), "gitdir: C:/nowhere/.git/worktrees/x\n");
        var args = new List<string> { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", copy };
        if (test) args.Add("-Test");
        var psi = new ProcessStartInfo("powershell.exe", args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.Environment.Remove("SM_MAPMAKER_CONTROL");
        if (control is not null) psi.Environment["SM_MAPMAKER_CONTROL"] = control;
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(180_000), "powershell did not finish in 3 minutes");
        return (p.ExitCode, o.Result + e.Result);
    }

    [Fact]
    public void A_worktree_restart_is_refused_before_anything_is_built()
    {
        var (code, output) = Run(test: false, control: null);
        Assert.Equal(3, code);
        Assert.Contains("is a git worktree", output);
        Assert.DoesNotContain("build failed", output);
        // -Test with the owner's own control folder is still refused.
        (code, output) = Run(test: true, control: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "mapmaker", "editor"));
        Assert.Equal(3, code);
    }

    [Fact]
    public void A_test_run_with_a_private_control_folder_passes_the_guard()
    {
        var (code, output) = Run(test: true, control: Path.Combine(_dir, "control"));
        Assert.DoesNotContain("is a git worktree", output);
        Assert.Equal(1, code);   // past the guard: the fake checkout has no mapmaker project, so its build fails and nothing else runs
        Assert.Contains("Mapmaker build failed", output);
    }
}

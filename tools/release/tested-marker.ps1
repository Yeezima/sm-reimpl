# The "tests passed on this commit" marker shared by test-and-mark.ps1 and release.ps1 -Ship (dot-sourced by both).
# <data root>\tmp-build\tested\<full commit sha>: written only after both `dotnet test` runs (the main suite, then the Timing tests alone) and `smtool refine-register --check` passed on a clean tree at that
# commit. A ship of the same commit within $TestedMaxAgeHours skips its own test run. The marker is a plain text file:
#   sm-reimpl tests passed
#   commit: <sha>
#   utc: <yyyy-MM-ddTHH:mm:ssZ>
#   dotnet test: passed
#   refine-register --check: passed

$TestedMaxAgeHours = 24
# The PC line and full-test.lock (audit-scripts-1211): Invoke-ReleaseTests waits for them at most this long (SM_RELEASE_TEST_WAIT_MIN overrides it).
. (Join-Path (Split-Path -Parent $PSScriptRoot) 'run-guards.ps1')
$ReleaseTestWaitMinutes = 60
if ($env:SM_RELEASE_TEST_WAIT_MIN) { $ReleaseTestWaitMinutes = [double]::Parse($env:SM_RELEASE_TEST_WAIT_MIN, [Globalization.CultureInfo]::InvariantCulture) }
$ReleaseTestPollSeconds = 30
if ($env:SM_RELEASE_TEST_POLL_S) { $ReleaseTestPollSeconds = [double]::Parse($env:SM_RELEASE_TEST_POLL_S, [Globalization.CultureInfo]::InvariantCulture) }

function Get-TestedDataRoot {
    if ($env:SM_DATA_DIR) { return $env:SM_DATA_DIR }
    return (Join-Path $env:LOCALAPPDATA 'sm-reimpl')
}

function Get-TestedMarkerPath([string]$dataRoot, [string]$sha) {
    if ($sha -notmatch '^[0-9a-f]{40}$') { throw "Not a full commit sha: '$sha'" }
    return (Join-Path $dataRoot "tmp-build\tested\$sha")
}

# The UTC time the tests passed on $sha, or $null when there is no usable marker: missing, unreadable, another commit, a check missing, older than
# $TestedMaxAgeHours, or dated more than five minutes in the future.
function Read-TestedMarker([string]$dataRoot, [string]$sha) {
    try {
        $path = Get-TestedMarkerPath $dataRoot $sha
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
        $lines = @(Get-Content -LiteralPath $path -TotalCount 20 -ErrorAction Stop)
        if ($lines -notcontains "commit: $sha" -or $lines -notcontains 'dotnet test: passed' -or $lines -notcontains 'refine-register --check: passed') { return $null }
        $utcLine = [string]($lines | Where-Object { $_ -like 'utc: *' } | Select-Object -First 1)
        if ($utcLine -notmatch '^utc: (\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z)$') { return $null }
        $when = [DateTime]::ParseExact($Matches[1], "yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal)
        $age = [DateTime]::UtcNow - $when
        if ($age.TotalHours -gt $TestedMaxAgeHours -or $age.TotalMinutes -lt -5) { return $null }
        return $when
    } catch { return $null }
}

function Write-TestedMarker([string]$dataRoot, [string]$sha) {
    $path = Get-TestedMarkerPath $dataRoot $sha
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null
    $text = "sm-reimpl tests passed`ncommit: $sha`nutc: $([DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture))`ndotnet test: passed`nrefine-register --check: passed`n"
    [IO.File]::WriteAllText($path, $text, (New-Object Text.UTF8Encoding($false)))
    return $path
}

# The checkout's state: HEAD's sha and whether the tree is clean (no changes, no untracked files that git does not ignore).
function Get-TreeState([string]$repoRoot) {
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $sha = (& git -C $repoRoot rev-parse HEAD 2>$null | Out-String).Trim()
        $headOk = $LASTEXITCODE -eq 0
        $status = (& git -C $repoRoot status --porcelain --untracked-files=normal 2>$null | Out-String).Trim()
        $statusOk = $LASTEXITCODE -eq 0
        return @{ Sha = $sha; Clean = ($headOk -and $statusOk -and -not $status) }
    } finally { $ErrorActionPreference = $old }
}

# The test runs (flaky-tests-1208): wall-clock speed tests carry [Trait("Category", "Timing")]. The main run leaves them out; they run afterwards in a
# second `dotnet test` of their own, so no other test loads the machine while they time a server step. Both runs must pass ("dotnet test: passed").
# Since flaky-tests-1212 the speed tests also skip themselves unless SM_TIMING_ALONE=1, which only the second run sets (Invoke-ReleaseTests).
$ReleaseTestMainArgs = @('test', '-nologo', '-v', 'quiet', '--filter', 'Category!=Timing')
$ReleaseTestTimingArgs = @('test', '-nologo', '-v', 'quiet', '--no-build', '--filter', 'Category=Timing')

# Runs a native command with its output (stderr too, as plain text) on the host and returns its exit code. Pass or fail is judged by the exit code only:
# under Windows PowerShell 5.1 a caller's `2>&1` (or a log tee) turns each native stderr line into an error record, and with $ErrorActionPreference
# 'Stop' the first one, a failing test's message, stopped the whole script (lead 49, 2026-12-07). A command that cannot start (not found, blocked) returns -1:
# $LASTEXITCODE is cleared first, so a stale 0 from an earlier command never counts as a pass (batch 6 review F3).
function Invoke-NativeForExit([string]$exe, [string[]]$argv) {
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $global:LASTEXITCODE = $null
        try {
            & $exe @argv 2>&1 | ForEach-Object { if ($_ -is [Management.Automation.ErrorRecord]) { $_.Exception.Message } else { $_ } } | Out-Host
        } catch {
            Write-Host "  could not run ${exe}: $($_.Exception.Message)"
            return -1
        }
        if ($null -eq $global:LASTEXITCODE) { Write-Host "  $exe did not run (no exit code)"; return -1 }
        return $global:LASTEXITCODE
    } finally { $ErrorActionPreference = $old }
}

# The checks a ship needs (the ship preflight and test-and-mark.ps1 both call this): the main `dotnet test` without the Timing tests, then the Timing tests
# alone, then refine-register --check. Returns @{ Test = <main run's exit>; Timing = <Timing run's exit>; Refine = <exit>; Sha = <HEAD before>;
# Stable = <bool> } (a step is not run when one before it failed: its value stays $null). Stable is true only when the tree was clean and at the same HEAD
# before and after the run: a marker may be written only for a Stable run of exactly the commit it names (Write-TestedMarkerIfStable).
# The run is a full test on the shared PC (audit-scripts-1211): it first takes %LOCALAPPDATA%\sm-reimpl\full-test.lock, waiting while the PC line
# runs a full test, a timing run or two jobs, or the quiet window is on (not for the line when this run is itself a pc_line job), at most
# $ReleaseTestWaitMinutes. After that limit nothing runs: Test is -2 and Wait names what it waited for. The lock is removed when the run ends.
function Invoke-ReleaseTests([string]$repoRoot) {
    $before = Get-TreeState $repoRoot
    $result = @{ Test = $null; Timing = $null; Refine = $null; Sha = $before.Sha; Stable = $false; Wait = $null }
    $sha8 = if ($before.Sha) { $before.Sha.Substring(0, [Math]::Min(8, $before.Sha.Length)) } else { 'unknown' }
    $lock = Enter-FullTestLock -Who "release-tests-$sha8" -MaxWaitMinutes $ReleaseTestWaitMinutes -PollSeconds $ReleaseTestPollSeconds
    if (-not $lock.Ok) { $result.Test = -2; $result.Wait = $lock.Reason; return $result }
    Push-Location $repoRoot
    try {
        Write-Host "  dotnet $($ReleaseTestMainArgs -join ' ')"
        $result.Test = Invoke-NativeForExit 'dotnet' $ReleaseTestMainArgs
        if ($result.Test -ne 0) { return $result }
        Write-Host "  dotnet $($ReleaseTestTimingArgs -join ' ')   (the Timing tests alone, after the main run; SM_TIMING_ALONE=1)"
        # flaky-tests-1212 (owner option B): the speed tests ([TimingFact]/[TimingTheory]) skip themselves unless SM_TIMING_ALONE=1, so a plain dotnet test
        # (the main run above included) never times a server step under load; set for this step only and restored after it.
        $oldTimingAlone = $env:SM_TIMING_ALONE
        $env:SM_TIMING_ALONE = '1'
        try { $result.Timing = Invoke-NativeForExit 'dotnet' $ReleaseTestTimingArgs }
        finally { $env:SM_TIMING_ALONE = $oldTimingAlone }
        if ($result.Timing -ne 0) { return $result }
        # The default paths, resolved from the repository root (the current folder): with absolute --spec/--changes/--out the generator names the files by
        # their leaf ("behavior.md") in the register's text, so the check against the committed register (which says "spec/behavior.md") always failed.
        $result.Refine = Invoke-NativeForExit 'dotnet' @('run', '--project', (Join-Path $repoRoot 'src\SmTool\SmTool.csproj'), '-c', 'Release', '--', 'refine-register', '--check')
        return $result
    } finally {
        Pop-Location
        Exit-SmLock $lock.Handle
        $after = Get-TreeState $repoRoot
        $result.Stable = $before.Clean -and $after.Clean -and $before.Sha -and ($before.Sha -eq $after.Sha)
    }
}

# Writes the marker only for a run whose checks all passed on a tree that stayed clean at $sha throughout. Returns the marker's path, or $null with
# $why set to the reason nothing was written.
function Write-TestedMarkerIfStable([string]$dataRoot, [string]$sha, $result, [ref]$why) {
    if ($result.Test -ne 0 -or $result.Timing -ne 0 -or $result.Refine -ne 0) { $why.Value = 'a check failed'; return $null }
    if (-not $result.Stable) { $why.Value = 'the tree was not clean, or HEAD moved, during the run'; return $null }
    if ($result.Sha -ne $sha) { $why.Value = "the tests ran on $($result.Sha), not on $sha"; return $null }
    return (Write-TestedMarker $dataRoot $sha)
}

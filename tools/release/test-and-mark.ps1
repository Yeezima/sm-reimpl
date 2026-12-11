<#
.SYNOPSIS
  Runs the ship's checks (dotnet test without the Timing tests, then the Timing tests alone in a second dotnet test, then smtool refine-register
  --check) on this checkout and, when all pass on a clean tree, records it for the
  HEAD commit in %LOCALAPPDATA%\sm-reimpl\tmp-build\tested\<commit sha>. A ship (ship.cmd) of the same commit within 24 hours then skips its own
  test run and says so. With uncommitted or untracked changes the checks still run, but nothing is recorded (the tested code is not the commit's).
  Exit 0 = both passed; 1 = a check failed; 75 = the PC stayed busy for the whole wait and nothing ran.
  A full test on the shared PC (audit-scripts-1211): it takes %LOCALAPPDATA%\sm-reimpl\full-test.lock first and waits, at most -MaxWaitMinutes
  (default 60), while the PC line runs a full test, a timing run or two jobs, or the quiet window is on. Run inside a pc_line job (pc_line.py run
  --kind fulltest -- test-and-mark.cmd) it does not wait for the line.
.PARAMETER Check   only report whether HEAD has a valid marker (exit 0 yes, 1 no); runs nothing
.PARAMETER MaxWaitMinutes  the longest wait for the PC line and full-test.lock before giving up (exit 75)
#>
[CmdletBinding()]
param([switch]$Check, [double]$MaxWaitMinutes = -1)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tested-marker.ps1')
$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$dataRoot = Get-TestedDataRoot
$sha = (git -C $RepoRoot rev-parse HEAD).Trim()
if ($Check) {
    $when = Read-TestedMarker $dataRoot $sha
    if ($when) { Write-Host "HEAD $($sha.Substring(0, 7)): tests passed at $($when.ToString('yyyy-MM-dd HH:mm')) UTC (within $TestedMaxAgeHours h): a ship skips them." -ForegroundColor Green; exit 0 }
    Write-Host "HEAD $($sha.Substring(0, 7)): no test marker within $TestedMaxAgeHours h: a ship runs the tests." -ForegroundColor Yellow
    exit 1
}
if ($MaxWaitMinutes -ge 0) { $ReleaseTestWaitMinutes = $MaxWaitMinutes }
$clean = (Get-TreeState $RepoRoot).Clean
$clock = [Diagnostics.Stopwatch]::StartNew()
Write-Host "== dotnet test (the main run, then the Timing tests alone) and refine-register --check on $($sha.Substring(0, 7))$(if (-not $clean) { ' (uncommitted changes: no marker will be written)' })" -ForegroundColor Cyan
$r = Invoke-ReleaseTests $RepoRoot
$secs = '{0:0}' -f $clock.Elapsed.TotalSeconds
if ($r.Wait) { Write-Host "Nothing ran: $($r.Wait). Run it again later (or through the PC line)." -ForegroundColor Red; exit 75 }
if ($r.Test -ne 0) { Write-Host "dotnet test (Category!=Timing) failed (exit $($r.Test)) after $secs s; nothing recorded." -ForegroundColor Red; exit 1 }
if ($r.Timing -ne 0) { Write-Host "the Timing tests (dotnet test --filter Category=Timing, alone) failed (exit $($r.Timing)) after $secs s; nothing recorded." -ForegroundColor Red; exit 1 }
if ($r.Refine -ne 0) { Write-Host "refine-register --check failed (exit $($r.Refine)) after $secs s: run smtool refine-register and commit; nothing recorded." -ForegroundColor Red; exit 1 }
# The tree must have been the same clean commit before and after (a branch switch or an edit during the run would make the marker lie).
$why = ''
$path = Write-TestedMarkerIfStable $dataRoot $sha $r ([ref]$why)
if (-not $path) { Write-Host "Both passed in $secs s, but nothing was recorded: $why." -ForegroundColor Yellow; exit 0 }
Write-Host "Both passed in $secs s; recorded for $($sha.Substring(0, 7)) ($path). A ship of this commit within $TestedMaxAgeHours h skips the tests." -ForegroundColor Green
exit 0

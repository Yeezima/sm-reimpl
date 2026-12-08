<#
.SYNOPSIS
  lighting-1130 timing harness: rows of Classic demo replays across BUILDS, grouped into quiet holds (test aid, never shipped).
.DESCRIPTION
  holds.ps1 -Holds "<row>;<row>#<row>;<row>" [-GapSeconds 120] [-SlotQueue <file>] [-LimitMs 4.167]
  A hold is one take of the quiet window (rows separated by ';'); holds are separated by '#'. Between two holds the window is released and the
  driver sleeps -GapSeconds (at least 60: other workers must be able to start), then waits unlocked for whatever they started (classic.ps1's
  pre-wait; SM_QUIET_PREWAIT_MIN, default here 30) before it takes the window again. A stamp file keeps the same gap between two calls of this
  script.
  A row is "set|label|build|kind|demo|content|client args":
     set, label   the output folder %LOCALAPPDATA%\sm-reimpl\perf\lighting-1130\<set>\<label>\ and the private user folder scene-<set>-<label>
     build        builds\<build>\game (harness = the shipped build with the trace instrument; perf-fx-snd = the candidate)
     kind         cold (one run named "cold" on an emptied user folder), run1 (one run named "run1"), runs3 (run1..run3 on the folder as it is)
     demo         the demo's name (demos\<demo>.demo); content: extended | faithful
     client args  optional, split on blanks
  A Warfront row has "wf:lane" or "wf:fortress" as its demo and the resolution (empty: 1920x1080) as its content; its kinds are cold, run1, runs3 and
  companion (the profile run, as a deciding run under the window); it runs warfront.ps1 (a private SM_WF_DIR per run) and is reported against 8.333 ms
  from the mark "warfront band shown".
  Every row is a timing run (trace only) and gates. This is how a candidate build is compared with the shipped build inside one hold: the
  ablate.ps1 driver takes one build for all its rows.
  After the last hold: report.md / report.json per <set>\<label> (present_trace_report.py).
#>
param([Parameter(Mandatory)][string]$Holds, [int]$GapSeconds = 120, [string]$SlotQueue = $env:SM_SLOT_QUEUE, [double]$LimitMs = 4.167)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$RepoRoot = Split-Path -Parent (Split-Path -Parent $here)
$env:SM_SLOT_QUEUE = $SlotQueue
if (-not ($env:SM_QUIET_PREWAIT_MIN -match '^\d+$')) { $env:SM_QUIET_PREWAIT_MIN = '30' }
if ($GapSeconds -lt 60) { $GapSeconds = 60 }
. (Join-Path $RepoRoot 'tools\quiet-launch.ps1')
. (Join-Path $here 'common.ps1')
$perf = Join-Path $env:LOCALAPPDATA 'sm-reimpl\perf\lighting-1130'
$stamp = Join-Path $env:LOCALAPPDATA 'sm-reimpl\tmp\lighting-1130\holds-last-release.txt'
$script:RunLog = Join-Path $perf 'holds-driver.log'
function Wait-Gap {
    # The gap after the last release of this driver (this call or an earlier one): nobody relocks within seconds of a release.
    if (-not (Test-Path -LiteralPath $stamp)) { return }
    try { $last = [datetime]::Parse((Get-Content -LiteralPath $stamp -Raw).Trim()).ToUniversalTime() } catch { return }
    $left = $GapSeconds - ((Get-Date).ToUniversalTime() - $last).TotalSeconds
    if ($left -gt 0) { Write-Run "gap: $([int]$left) s more before the next hold (last release $($last.ToString('HH:mm:ss'))Z)"; Start-Sleep -Seconds ([int][math]::Ceiling($left)) }
}
$dirs = [Collections.Generic.List[string]]::new(); $wfDirs = @{}
$n = 0
foreach ($hold in ($Holds -split '#' | Where-Object { $_.Trim() })) {
    $n++
    Wait-Gap
    Write-Run "hold ${n}: $($hold.Trim())"
    Add-QueueLine
    $held = $false
    try {
        foreach ($row in ($hold -split ';' | Where-Object { $_.Trim() })) {
            $f = $row.Split('|') | ForEach-Object { $_.Trim() }
            if ($f.Count -lt 6) { throw "row needs set|label|build|kind|demo|content[|client args]: $row" }
            $wf = $f[4] -match '^wf:(lane|fortress)$'
            if ($wf) { $p = @{ Scene = $Matches[1]; Set = $f[0]; Label = $f[1]; Build = $f[2]; KeepQuiet = $true }; if ($f[5]) { $p.Resolution = $f[5] } }
            else { $p = @{ Action = 'replay'; Set = $f[0]; Label = $f[1]; Build = $f[2]; Demo = $f[4]; Content = $f[5]; KeepQuiet = $true } }
            switch ($f[3]) { 'cold' { $p.Cold = $true } 'run1' { $p.Runs = 1 } 'runs3' { $p.Runs = 3 } 'companion' { $p.Companion = $true; $p.Deciding = $true } default { throw "kind is cold, run1, runs3 or companion: $row" } }
            if ($f.Count -gt 6 -and $f[6]) { $p.ClientArgs = $f[6] }
            # build "client@server": the client of builds\<client>, the server of builds\<server>\server (default: the published tester's server).
            if ($f[2] -match '^(.+)@(.+)$') { $p.Build = $Matches[1]; $p.ServerExe = Join-Path $env:LOCALAPPDATA "sm-reimpl\tmp\lighting-1130\builds\$($Matches[2])\server\SmServer.exe" }
            $d = Join-Path $perf "$($f[0])\$($f[1])"; if (-not $dirs.Contains($d)) { $dirs.Add($d) }; if ($wf) { $wfDirs[$d] = $true }
            & (Join-Path $here $(if ($wf) { 'warfront.ps1' } else { 'classic.ps1' })) @p
            $held = [bool](Get-MyQuietStart)
        }
    }
    finally {
        if (Get-MyQuietStart) { $held = $true }
        Exit-QuietWindow
        if ($held) { Set-Content -LiteralPath $stamp -Value ((Get-Date).ToUniversalTime().ToString('s') + 'Z') }
        Remove-QueueLine
    }
}
foreach ($d in $dirs) {
    $traces = @(Get-ChildItem -LiteralPath $d -Recurse -ErrorAction SilentlyContinue | Where-Object { $_.Name -in 'trace.csv', 'trace-with-probes.csv' } | Sort-Object FullName | ForEach-Object { $_.FullName })
    if ($traces.Count -eq 0) { continue }
    $ra = @((Join-Path $here 'present_trace_report.py'), '--json', (Join-Path $d 'report.json'))
    if ($wfDirs[$d]) { $ra += @('--limit-ms', '8.333', '--segment', '-1', '--from-mark', 'warfront band shown') } else { $ra += @('--limit-ms', "$LimitMs") }   # Warfront: the battle, from the landing
    $lines = @(& python @ra @traces)
    Write-Host "== $d"; $lines | ForEach-Object { Write-Host $_ }
    [IO.File]::WriteAllLines((Join-Path $d 'report.md'), [string[]]$lines, [Text.UTF8Encoding]::new($false))
}

<#
.SYNOPSIS
  lighting-1130 timing harness: runs of one Classic demo with existing switches changed one at a time (test aid, never shipped).
.DESCRIPTION
  ablate.ps1 -Demo <name> -Content extended|faithful -Set <name> -Variants "name|client args|resolution|probes;..." [-Timing] [-NoQuiet] [-LimitMs 4.167]
  A variant is one replay of the demo. Client args are split on blanks; resolution defaults to 1920x1080 (another one is the "no GPU load" floor:
  the frame time left is the main thread's); a fourth field "probes" adds --frame-profile and --perf-probe to that variant.
  -Timing (lead ruling 2026-11-30: floor runs and recovery A/B pairs decide something, so they may have the quiet window): every variant is a
     timing run with the trace only (or, with "probes", a deciding run with the probes on), all in ONE hold of the quiet window that this driver
     keeps across the variants (classic.ps1 -KeepQuiet; it is given back after 38 minutes, or between runs when a capture takes the windowed slot)
     and releases at the end. Name one variant "base": the summary gives every other row's difference to it (same hold, same build).
  Without -Timing: exploratory runs with the probes on, which yield to queued captures; with -NoQuiet no quiet window at all (then only the GPU ms
     and draw-call columns compare between rows).
  Out: %LOCALAPPDATA%\sm-reimpl\perf\lighting-1130\<set>\<variant>\{run1|companion}\ ; summary: <set>\ablation.md.
#>
param([Parameter(Mandatory)][string]$Demo, [string]$Content = 'extended', [string]$Set = 'ablate', [Parameter(Mandatory)][string]$Variants, [int]$Seconds = 165, [string]$Build = 'harness',
      [string]$SlotQueue = $env:SM_SLOT_QUEUE, [switch]$NoQuiet, [switch]$Timing, [double]$LimitMs = 4.167)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$RepoRoot = Split-Path -Parent (Split-Path -Parent $here)
. (Join-Path $RepoRoot 'tools\quiet-launch.ps1')
. (Join-Path $here 'common.ps1')
$env:SM_SLOT_QUEUE = $SlotQueue; $script:SlotQueue = $SlotQueue
if ($SlotQueue -and (Test-Path -LiteralPath $SlotQueue)) { Add-Content -LiteralPath $SlotQueue -Value ("5 lighting waiting " + (Get-Date).ToUniversalTime().ToString('s') + 'Z') }
$root = Join-Path $env:LOCALAPPDATA "sm-reimpl\perf\lighting-1130\$Set"
$order = [Collections.Generic.List[string]]::new()
try {
    foreach ($v in ($Variants -split ';' | Where-Object { $_.Trim() })) {
        $parts = $v.Split('|')
        $name = $parts[0].Trim(); $cargs = if ($parts.Count -gt 1) { $parts[1].Trim() } else { '' }; $res = if ($parts.Count -gt 2 -and $parts[2].Trim()) { $parts[2].Trim() } else { '1920x1080' }
        $probes = ($parts.Count -gt 3 -and $parts[3].Trim() -eq 'probes') -or (-not $Timing)
        $order.Add($name)
        $p = @{ Action = 'replay'; Demo = $Demo; Content = $Content; Set = $Set; Label = $name; Seconds = $Seconds; Build = $Build; Resolution = $res }
        if ($probes) { $p.Companion = $true } else { $p.Runs = 1 }
        if ($Timing) { $p.Deciding = $true; $p.KeepQuiet = $true }
        if ($cargs) { $p.ClientArgs = $cargs }
        if ($NoQuiet) { $p.NoQuiet = $true }
        & (Join-Path $here 'classic.ps1') @p
    }
}
finally {
    Exit-QuietWindow
    if ($SlotQueue -and (Test-Path -LiteralPath $SlotQueue)) { $rest = @(Get-Content -LiteralPath $SlotQueue | Where-Object { $_ -notmatch '^5 lighting ' }); Set-Content -LiteralPath $SlotQueue -Value $rest }
}
# Summary: one row per variant folder of the set, from its trace (and its probes when it has them).
$rows = @()
if ($NoQuiet) { $rows += 'NOT QUIET: these runs shared the PC with other work. Only the GPU ms and draw-call columns compare between rows; frame times and CPU columns do not.'; $rows += '' }
$rows += @("| variant | frames | mean ms | p50 | p95 | p99 | worst | over $LimitMs ms | mean vs base | p50 vs base | p99 vs base | render cpu ms | gpu ms | draw calls | client code ms |", '|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|')
$data = @{}
foreach ($d in (Get-ChildItem -LiteralPath $root -Directory | Sort-Object LastWriteTime)) {
    $runDir = @('run1', 'companion') | ForEach-Object { Join-Path $d.FullName $_ } | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'client.log') } | Select-Object -First 1
    if (-not $runDir) { continue }
    $log = Join-Path $runDir 'client.log'
    $trace = @('trace.csv', 'trace-with-probes.csv') | ForEach-Object { Join-Path $runDir $_ } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    $e = @{ name = $d.Name; ok = $false; rc = '-'; gpu = '-'; draws = '-'; code = '-' }
    if ($trace) {
        $js = Join-Path $runDir 'trace.json'
        $null = & python (Join-Path $here 'present_trace_report.py') --limit-ms $LimitMs --json $js $trace
        if (Test-Path -LiteralPath $js) { $j = @(Get-Content -LiteralPath $js -Raw | ConvertFrom-Json)[0]; if ($j) { $e.ok = $true; $e.j = $j } }
    }
    $sum = Get-Content -LiteralPath $log | Where-Object { $_ -match '^perf: SUMMARY' } | Select-Object -Last 1
    $prof = Get-Content -LiteralPath $log | Where-Object { $_ -match 'SUMMARY after warm-up' } | Select-Object -Last 1
    if ($sum -match 'render cpu ([\d.]+) ms gpu ([\d.]+) ms; draw calls (\d+)') { $e.rc = $Matches[1]; $e.gpu = $Matches[2]; $e.draws = $Matches[3] }
    $between = (Get-Content -LiteralPath $log | Select-String -Pattern '^\s+between frames\s+mean\s+([\d.]+) ms' | Select-Object -Last 1)
    if ($prof -match 'mean ([\d.]+) ms' -and $between) { $e.code = [math]::Round([double]$Matches[1] - [double]$between.Matches[0].Groups[1].Value, 2) }
    $data[$d.Name] = $e
}
$base = $data['base']
foreach ($n in ($data.Keys | Sort-Object { $i = $order.IndexOf($_); if ($i -lt 0) { 999 } else { $i } }, { $_ })) {
    $e = $data[$n]
    # A run that was stopped or failed has no trace summary: say so instead of printing a row of half-computed values (seen 2026-11-30).
    if (-not $e.ok) { $rows += "| $n | INCOMPLETE (no gameplay frames in its trace, or no trace: stopped or failed; not a measurement) | | | | | | | | | | $($e.rc) | $($e.gpu) | $($e.draws) | $($e.code) |"; continue }
    $j = $e.j
    $dm = '-'; $d50 = '-'; $d99 = '-'
    if ($base -and $base.ok -and $n -ne 'base') { $dm = '{0:+0.00;-0.00}' -f ($j.mean_ms - $base.j.mean_ms); $d50 = '{0:+0.00;-0.00}' -f ($j.p50_ms - $base.j.p50_ms); $d99 = '{0:+0.00;-0.00}' -f ($j.p99_ms - $base.j.p99_ms) }
    $rows += ("| {0} | {1} | {2:N2} | {3:N2} | {4:N2} | {5:N2} | {6:N1} | {7} ({8:P1}) | {9} | {10} | {11} | {12} | {13} | {14} | {15} |" -f $n, $j.frames, $j.mean_ms, $j.p50_ms, $j.p95_ms, $j.p99_ms, $j.worst_ms, $j.over_limit, $j.over_share, $dm, $d50, $d99, $e.rc, $e.gpu, $e.draws, $e.code)
}
[IO.File]::WriteAllLines((Join-Path $root 'ablation.md'), [string[]]$rows, [Text.UTF8Encoding]::new($false))
$rows | ForEach-Object { Write-Host $_ }

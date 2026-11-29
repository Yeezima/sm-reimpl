<#
.SYNOPSIS
  lighting-1130 timing harness: diagnosis runs of one Classic demo with existing switches changed one at a time (test aid, never shipped).
.DESCRIPTION
  ablate.ps1 -Demo <name> -Content extended|faithful -Set <name> -Variants "name|client args|resolution;name|client args|resolution;..."
  Each variant is one replay of the demo in a quiet window with the trace AND the probes (--frame-profile, --perf-probe): these are diagnosis runs,
  never gating runs, and are reported apart from the timing table. Client args are split on blanks; resolution defaults to 1920x1080; a variant
  whose resolution differs is the "no GPU load" check (the frame time left is the main thread's). Queues as "5 lighting" for the windowed slot.
  Out: %LOCALAPPDATA%\sm-reimpl\perf\lighting-1130\<set>\<variant>\companion\ ; summary: <set>\ablation.md.
#>
param([Parameter(Mandatory)][string]$Demo, [string]$Content = 'extended', [string]$Set = 'ablate', [Parameter(Mandatory)][string]$Variants, [int]$Seconds = 165, [string]$Build = 'harness', [string]$SlotQueue = $env:SM_SLOT_QUEUE, [switch]$NoQuiet)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$env:SM_SLOT_QUEUE = $SlotQueue
if ($SlotQueue -and (Test-Path -LiteralPath $SlotQueue)) { Add-Content -LiteralPath $SlotQueue -Value ("5 lighting waiting " + (Get-Date).ToUniversalTime().ToString('s') + 'Z') }
$root = Join-Path $env:LOCALAPPDATA "sm-reimpl\perf\lighting-1130\$Set"
try {
    foreach ($v in ($Variants -split ';' | Where-Object { $_.Trim() })) {
        $parts = $v.Split('|')
        $name = $parts[0].Trim(); $cargs = if ($parts.Count -gt 1) { $parts[1].Trim() } else { '' }; $res = if ($parts.Count -gt 2 -and $parts[2].Trim()) { $parts[2].Trim() } else { '1920x1080' }
        $p = @{ Action = 'replay'; Demo = $Demo; Content = $Content; Set = $Set; Label = $name; Seconds = $Seconds; Build = $Build; Companion = $true; Resolution = $res }
        if ($cargs) { $p.ClientArgs = $cargs }
        if ($NoQuiet) { $p.NoQuiet = $true }
        & (Join-Path $here 'classic.ps1') @p
    }
}
finally {
    if ($SlotQueue -and (Test-Path -LiteralPath $SlotQueue)) { $rest = @(Get-Content -LiteralPath $SlotQueue | Where-Object { $_ -notmatch '^5 lighting ' }); Set-Content -LiteralPath $SlotQueue -Value $rest }
}
# Summary: one row per variant from its probes and its trace.
$rows = @()
if ($NoQuiet) { $rows += 'NOT QUIET: these runs shared the PC with other work. Only the GPU ms and draw-call columns compare between rows; frame times and CPU columns do not.'; $rows += '' }
$rows += @('| variant | frames | frame mean ms | p50 | p95 | p99 | render cpu ms | gpu ms | draw calls | client code mean ms |', '|---|---|---|---|---|---|---|---|---|---|')
foreach ($d in (Get-ChildItem -LiteralPath $root -Directory | Sort-Object LastWriteTime)) {
    $log = Join-Path $d.FullName 'companion\client.log'; $trace = Join-Path $d.FullName 'companion\trace-with-probes.csv'
    if (-not (Test-Path -LiteralPath $log)) { continue }
    $sum = Get-Content -LiteralPath $log | Where-Object { $_ -match '^perf: SUMMARY' } | Select-Object -Last 1
    $prof = Get-Content -LiteralPath $log | Where-Object { $_ -match 'SUMMARY after warm-up' } | Select-Object -Last 1
    # A run that was stopped or failed has no summary lines: say so instead of printing a row of half-computed values (seen 2026-11-30).
    if (-not $sum -or -not $prof) { $rows += "| $($d.Name) | INCOMPLETE (no summary in its log: stopped or failed; not a measurement) | | | | | | | | |"; continue }
    $rc = if ($sum -match 'render cpu ([\d.]+) ms gpu ([\d.]+) ms; draw calls (\d+)') { @($Matches[1], $Matches[2], $Matches[3]) } else { @('?', '?', '?') }
    $between = (Get-Content -LiteralPath $log | Select-String -Pattern '^\s+between frames\s+mean\s+([\d.]+) ms' | Select-Object -Last 1)
    $fm = if ($prof -match 'mean ([\d.]+) ms') { [double]$Matches[1] } else { 0 }
    $profMean = $fm   # the profile's own frame mean (after its warm-up): the client-code column is this minus the profile's "between frames", both from the same window
    $bf = if ($between -and $between.Matches[0].Groups[1].Value) { [double]$between.Matches[0].Groups[1].Value } else { 0 }
    $st = @('?', '?', '?', '?')
    if (Test-Path -LiteralPath $trace) {
        $js = Join-Path $d.FullName 'companion\trace.json'
        $null = & python (Join-Path $here 'present_trace_report.py') --limit-ms 4.167 --json $js $trace
        if (Test-Path -LiteralPath $js) { $j = (Get-Content -LiteralPath $js -Raw | ConvertFrom-Json)[0]; $st = @($j.frames, ('{0:N2}' -f $j.p50_ms), ('{0:N2}' -f $j.p95_ms), ('{0:N2}' -f $j.p99_ms)); $fm = [math]::Round($j.mean_ms, 2) }
    }
    $rows += "| $($d.Name) | $($st[0]) | $fm | $($st[1]) | $($st[2]) | $($st[3]) | $($rc[0]) | $($rc[1]) | $($rc[2]) | $([math]::Round($profMean - $bf, 2)) |"
}
[IO.File]::WriteAllLines((Join-Path $root 'ablation.md'), [string[]]$rows, [Text.UTF8Encoding]::new($false))
$rows | ForEach-Object { Write-Host $_ }

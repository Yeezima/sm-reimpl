<#
.SYNOPSIS
  lighting-1130 timing harness: one gating scene end to end (test aid, never shipped): the cold run, the three matched runs and, with -Companion, the
  separate profile run, then the report. Queues for the windowed slot as "5 lighting" in the lead's slot queue while it runs.
.DESCRIPTION
  gate.ps1 -Kind classic -Demo <name> -Content extended|faithful -Set <name> [-Companion] [-SkipTiming] [-ClientArgs '...'] [-Label x]
  gate.ps1 -Kind warfront -Scene lane|fortress -Set <name> [-Companion] [-SkipTiming] [-ClientArgs '...'] [-Label x] [-Seconds 230]
  The quiet window is taken and released by classic.ps1 / warfront.ps1 (one hold per call, so it is free between the cold run, the matched runs and
  the companion run). Report: <set>\<label>\report.md (limit 4.167 ms for Classic, 8.333 ms for Warfront; Warfront's gameplay window is the battle).
#>
param([Parameter(Mandatory)][ValidateSet('classic', 'warfront')][string]$Kind, [string]$Demo = '', [string]$Content = 'extended', [string]$Scene = 'lane', [string]$Set = 'baseline', [string]$Label = '',
      [switch]$Companion, [switch]$SkipTiming, [switch]$NoCold, [string]$ClientArgs = '', [int]$Seconds = 0, [int]$Runs = 3, [switch]$NoQuiet, [string]$Build = 'harness', [string]$SlotQueue = $env:SM_SLOT_QUEUE)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
if (-not $Label) { $Label = if ($Kind -eq 'classic') { $Demo } else { "warfront-$Scene" } }
$out = Join-Path $env:LOCALAPPDATA "sm-reimpl\perf\lighting-1130\$Set\$Label"
$env:SM_SLOT_QUEUE = $SlotQueue
if ($SlotQueue -and (Test-Path -LiteralPath $SlotQueue)) { Add-Content -LiteralPath $SlotQueue -Value ("5 lighting waiting " + (Get-Date).ToUniversalTime().ToString('s') + 'Z') }
try {
    $common = @{ Set = $Set; Label = $Label; Build = $Build }
    if ($ClientArgs) { $common.ClientArgs = $ClientArgs }
    if ($NoQuiet) { $common.NoQuiet = $true }
    if ($Kind -eq 'classic') {
        $common += @{ Action = 'replay'; Demo = $Demo; Content = $Content }
        if ($Seconds -gt 0) { $common.Seconds = $Seconds }
    } else {
        $common += @{ Scene = $Scene }
        if ($Seconds -gt 0) { $common.Seconds = $Seconds }
    }
    $script = Join-Path $here "$Kind.ps1"
    if (-not $SkipTiming) {
        if (-not $NoCold) { & $script @common -Cold }
        & $script @common -Runs $Runs
    }
    if ($Companion) { & $script @common -Companion }
}
finally {
    # The file is rewritten only when the read succeeded and this batch's line is in it: a failed read must never wipe another worker's line.
    if ($SlotQueue -and (Test-Path -LiteralPath $SlotQueue)) {
        try {
            $lines = @(Get-Content -LiteralPath $SlotQueue -ErrorAction Stop)
            if ($lines | Where-Object { $_ -match '^5 lighting ' }) { Set-Content -LiteralPath $SlotQueue -Value @($lines | Where-Object { $_ -notmatch '^5 lighting ' }) -ErrorAction Stop }
        } catch { Write-Host "slot queue: this batch's line could not be removed ($($_.Exception.Message)); remove the '5 lighting ...' line by hand" }
    }
}
$traces = @(Get-ChildItem -LiteralPath $out -Recurse -Filter 'trace.csv' | Sort-Object FullName | ForEach-Object { $_.FullName })
if ($traces.Count -gt 0) {
    $limit = if ($Kind -eq 'classic') { '4.167' } else { '8.333' }
    $args2 = @((Join-Path $here 'present_trace_report.py'), '--limit-ms', $limit, '--json', (Join-Path $out 'report.json'))
    if ($Kind -eq 'warfront') { $args2 += @('--segment', '-1', '--from-mark', 'warfront band shown') }   # the battle stage, from the moment the battlefield is shown (the landing)
    $lines = @(& python @args2 @traces)
    $lines | ForEach-Object { Write-Host $_ }
    [IO.File]::WriteAllLines((Join-Path $out 'report.md'), [string[]]$lines, [Text.UTF8Encoding]::new($false))   # UTF-8 without a mark (Tee-Object writes UTF-16)
}

<#
.SYNOPSIS
  lighting-1130 timing harness, Classic PvP (test aid, never shipped): record a match as a demo, replay it for matched timing runs, or time a live match.
.DESCRIPTION
  classic.ps1 -Action record -Demo <name> [-Content extended|faithful] [-Mode annihilation|seize] [-Map mp_tdm_09] [-Marines 5] [-Chaos 5] [-Seconds 150]
      One server on 127.0.0.1, Marines-1 + Chaos headless lean bots and one windowed bot client (full load, the recorder, on the Marine side) that writes
      %LOCALAPPDATA%\sm-reimpl\tmp\lighting-1130\demos\<name>.demo. Not a timing run: no quiet window; waits for the memory floor (8 GB), a foreign
      quiet window, the Godot cap and the windowed slot.
  classic.ps1 -Action replay -Demo <name> -Set <name> [-Runs 3] [-Cold] [-Companion] [-Content ...] [-ClientArgs '...'] [-EngineArgs '...'] [-Label x] [-NoQuiet]
      Timing runs of the demo (no server, no bots: one windowed client on the hidden desktop): --disable-vsync, no frame cap, 1920x1080, the build's defaults
      from an empty private user folder (APPDATA redirected: no Options file, the engine's shader cache separate from the owner's). Each run writes
      trace.csv (--present-trace) and client.log under %LOCALAPPDATA%\sm-reimpl\perf\lighting-1130\<set>\<label>\<run>\. -Cold: one run on a fresh, empty user
      folder (cold engine shader and pipeline cache) named "cold". -Companion: instead of the trace, one run with --frame-profile and --perf-probe
      (the CPU / GPU profile; kept apart from the timing runs). Takes the quiet window (at most 40 minutes) and checks the machine is idle before every run.
  classic.ps1 -Action live -Set <name> [-Content ...] [-Mode ...] [-Marines 5] [-Chaos 5] [-Seconds 150] [-Label x] [-NoQuiet]
      The live cross-check: server, bots and the windowed bot client with the trace, under the quiet window (the bots share the PC: not a clean client number).
  Common: -Build <tag> (default harness; builds\<tag>\game), -ServerExe (default the published tester's server).
#>
param([Parameter(Mandatory)][ValidateSet('record', 'replay', 'live')][string]$Action, [string]$Demo = '', [string]$Set = 'prelim', [string]$Label = '', [string]$Build = 'harness',
      [string]$Content = 'extended', [string]$Mode = 'annihilation', [string]$Map = 'mp_tdm_09', [int]$Marines = 5, [int]$Chaos = 5, [int]$Seconds = 150, [int]$Runs = 3,
      [switch]$Cold, [switch]$Companion, [switch]$NoQuiet, [string]$ClientArgs = '', [string]$EngineArgs = '', [string]$ServerExe = '', [string]$Resolution = '1920x1080', [string]$RecorderClass = 'tactical', [switch]$RecorderWindowed, [switch]$Deciding, [switch]$KeepQuiet)
$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $RepoRoot 'tools\quiet-launch.ps1')
. (Join-Path $PSScriptRoot 'common.ps1')
$tmp = Join-Path $env:LOCALAPPDATA 'sm-reimpl\tmp\lighting-1130'
$game = Join-Path $tmp "builds\$Build\game\sm-reimpl.console.exe"
if (-not (Test-Path -LiteralPath $game)) { throw "no build at $game (export-build.ps1 -Tag $Build)" }
if (-not $ServerExe) { $ServerExe = Join-Path $tmp 'published-8b13897d\server\SmServer.exe' }
$buildSha = ((Get-Content -LiteralPath (Join-Path $tmp "builds\$Build\build.txt") -ErrorAction SilentlyContinue | Where-Object { $_ -match '^sha=' }) -replace '^sha=', '') | Select-Object -First 1
$demoFile = if ($Demo) { Join-Path $tmp "demos\$Demo.demo" } else { '' }
if (-not $Label) { $Label = if ($Demo) { $Demo } else { "$Content-$Mode" } }
$outRoot = Join-Path $env:LOCALAPPDATA "sm-reimpl\perf\lighting-1130\$Set\$Label"
New-Item -ItemType Directory -Force -Path $outRoot, (Join-Path $tmp 'demos') | Out-Null
$script:RunLog = Join-Path $outRoot 'run.log'
$godot = Join-Path $RepoRoot 'tools\godot.ps1'
$own = [Collections.Generic.List[int]]::new()
$realAppData = $env:APPDATA
function Use-UserFolder([string]$name) { $d = Join-Path $tmp "appdata\$name"; New-Item -ItemType Directory -Force -Path $d | Out-Null; $env:APPDATA = $d; return $d }
function Start-Godot([string[]]$engine, [string[]]$client, [string]$log, [switch]$Windowed) {
    $ga = @(); if ($Windowed) { $ga += '--windowed' }
    $ga += @('--background', '--exe', $game, '--log', $log) + $engine + @('--')
    $txt = & $godot @ga @client *>&1 | Out-String
    if ($txt -notmatch 'started pid (\d+)') { throw "Godot did not report its pid: $txt" }
    $id = [int]$Matches[1]; $own.Add($id); return $id
}
function Wait-Pid([int]$id, [int]$timeout) {
    $p = Get-Process -Id $id -ErrorAction SilentlyContinue
    if ($p) { if (-not $p.WaitForExit($timeout * 1000)) { Write-Run "pid $id still running after $timeout s: stopping it"; Stop-Own $id } }
}
function Start-Match {
    $port = Get-FreeUdpPort
    Wait-Floor 8 'the match (server and bots)'
    $slog = Join-Path $run 'server.log'
    $server = Start-QuietProcess -FilePath $ServerExe -ArgumentList @('--bind', '127.0.0.1', '--port', "$port", '--map', $Map, '--mode', $Mode, '--content', $Content, '--honor-side-requests', '--countdown', '1', '--time-limit', '0', '--score-limit', '65535', '--name-seed', '7') -WorkingDirectory (Split-Path -Parent $ServerExe) -StdOut $slog
    $own.Add($server.Id)
    $deadline = (Get-Date).AddSeconds(180)
    while ((Get-Date) -lt $deadline -and -not $server.HasExited) { if ((Get-Content -LiteralPath $slog -ErrorAction SilentlyContinue) -match 'smserver on UDP') { break }; Start-Sleep -Milliseconds 500 }
    if ($server.HasExited) { throw "the server ended: $(Get-Content -LiteralPath $slog | Select-Object -Last 5)" }
    $classes = @('tactical', 'assault', 'devastator'); $n = 0
    foreach ($side in @(@('marines', ($Marines - 1)), @('chaos', $Chaos))) {
        for ($i = 0; $i -lt $side[1]; $i++) {
            Wait-GodotSlots 2   # this bot and the windowed client still to come
            $null = Start-Godot @() @('--connect', "127.0.0.1:$port", '--content', $Content, '--bot', '--no-sound', '--side', $side[0], '--class', $classes[$n % 3], '--quit-after', "$($Seconds + 240)") (Join-Path $run ("bot-{0}-{1}.log" -f $side[0], $i))
            $n++; Start-Sleep -Milliseconds 1200
        }
    }
    Write-Run "match on 127.0.0.1:$port ($Map $Mode $Content): $n headless lean bots ($($Marines - 1) Marines + $Chaos Chaos); the windowed client is Marine $Marines"
    Start-Sleep -Seconds 12
    return $port
}
$engineBase = @('--disable-vsync', '--resolution', $Resolution, '--audio-driver', 'Dummy') + @($EngineArgs -split ' ' | Where-Object { $_ })
$extra = @($ClientArgs -split ' ' | Where-Object { $_ })
$env:SM_PERF_BUILD_SHA = $buildSha
$quietSince = $null
try {
    if ($Action -eq 'record') {
        if (-not $Demo) { throw '-Demo <name> is needed' }
        $run = Join-Path $outRoot 'record'; New-Item -ItemType Directory -Force -Path $run | Out-Null
        $null = Use-UserFolder 'warm'
        Wait-ForeignQuiet 'the recording'
        $port = Start-Match
        Wait-Floor 6 'the recorder'; Wait-ForeignQuiet 'the recorder'
        if ($RecorderWindowed) { Enter-WindowedSlot "lighting-1130 record $Demo" }
        Wait-GodotSlots 1
        if (Test-Path -LiteralPath $demoFile) { Remove-Item -LiteralPath $demoFile -Force }
        $rc = @('--connect', "127.0.0.1:$port", '--content', $Content, '--bot', '--bot-full-load', '--side', 'marines', '--class', $RecorderClass, '--record-demo', $demoFile, '--record-seconds', "$Seconds", '--quit-after', "$($Seconds + 60)") + $extra
        if ($RecorderWindowed) { $id = Start-Godot (@('--max-fps', '60') + $engineBase) $rc (Join-Path $run 'client.log') -Windowed }
        else { $id = Start-Godot @('--max-fps', '60') ($rc + @('--no-sound')) (Join-Path $run 'client.log') }
        Start-Sleep -Seconds 50
        $mine = @(foreach ($o in $own) { foreach ($t in [SmTools.QuietLaunch]::Tree($o)) { Get-Process -Id $t -ErrorAction SilentlyContinue } })
        Write-Run ("memory with the match up: commit free {0} GB; this run's {1} processes hold {2:N1} GB private, {3:N1} GB working set; Godot games on the machine {4}" -f (Get-CommitFreeGB), $mine.Count, (($mine | Measure-Object PrivateMemorySize64 -Sum).Sum / 1GB), (($mine | Measure-Object WorkingSet64 -Sum).Sum / 1GB), (Get-GodotGames).Count)
        Wait-Pid $id ($Seconds + 180)
        Exit-WindowedSlot
        Write-Run "recorded: $(if (Test-Path -LiteralPath $demoFile) { '{0:N1} MB' -f ((Get-Item -LiteralPath $demoFile).Length / 1MB) } else { 'NO FILE' })"
    }
    elseif ($Action -eq 'replay') {
        if (-not (Test-Path -LiteralPath $demoFile)) { throw "no demo $demoFile" }
        $names = if ($Companion) { @('companion') } elseif ($Cold) { @('cold') } else { 1..$Runs | ForEach-Object { "run$_" } }
        # A quiet window this shell already holds (a batch driver called this script with -KeepQuiet before) is carried on, with its own start time.
        if ((-not $NoQuiet) -and (Test-Path -LiteralPath $script:QuietLock)) {
            $tok = (Get-Content -LiteralPath $script:QuietLock | Select-Object -First 1) -split '\s+'
            if ($tok[0] -eq "$PID") { $quietSince = try { [datetime]::Parse($tok[2]).ToLocalTime() } catch { Get-Date } }
        }
        foreach ($name in $names) {
            $run = Join-Path $outRoot $name
            if (Test-Path -LiteralPath $run) { Remove-Item -Recurse -Force -LiteralPath $run }
            New-Item -ItemType Directory -Force -Path $run | Out-Null
            # One user folder per scene: the cold run empties it first (the engine's shader and pipeline cache start empty: first use); the matched and
            # companion runs after it reuse it as that run left it (steady state). The GPU driver's own shader cache is machine-wide and is not touched.
            $sceneUser = Join-Path $tmp "appdata\scene-$Set-$Label"
            if ($Cold -and (Test-Path -LiteralPath $sceneUser)) { Remove-Item -Recurse -Force -LiteralPath $sceneUser }
            $u = Use-UserFolder "scene-$Set-$Label"
            Wait-Floor 6 "replay $name"
            if (-not $NoQuiet) {
                $gating = (-not $Companion) -or $Deciding   # timing runs and runs that decide something (lead ruling 2026-11-30) gate; an exploratory companion run yields to queued captures
                if ($quietSince -and ((Get-Date) - $quietSince).TotalMinutes -gt 38) { Exit-QuietWindow; $quietSince = $null; Start-Sleep -Seconds 90 }
                # Between runs: if someone else now holds the windowed slot (or, for a diagnosis run, a higher-priority capture is queued), give the
                # quiet window back so that capture can run; Enter-QuietWindow then waits for it unlocked.
                if ($quietSince -and ((Test-LockLive $script:SlotLock) -or ((-not $gating) -and (Test-HigherQueued)))) { Write-Run 'a windowed capture wants the machine: giving the quiet window back between runs'; Exit-QuietWindow; $quietSince = $null }
                # The window and an idle machine together: if it is not idle within 4 minutes of the lock the window is given back and waited for unlocked.
                $waited = Enter-QuietAndIdle "lighting-1130 $Set/$Label" -Gating:$gating -Own $own.ToArray()
                $quietSince = Get-MyQuietStart
                Write-Run "quiet: waited $waited s under the lock for the machine to go idle before $name (window held since $($quietSince.ToUniversalTime().ToString('HH:mm:ss'))Z)"
            } else { Wait-ForeignQuiet "replay $name"; Write-Run "NOT a quiet-window run (preliminary): cpu now $((Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average) %, foreign Godot $((Get-GodotGames).Count)" }
            Enter-WindowedSlot "lighting-1130 $Set/$Label/$name" -Gating:((-not $NoQuiet) -and ((-not $Companion) -or $Deciding)); Wait-GodotSlots 1
            $c = @('--play-demo', $demoFile, '--content', $Content) + $extra
            if ($Companion) { $c += @('--frame-profile', '--frame-profile-warmup', '5', '--perf-probe', '--present-trace-events', '--present-trace', (Join-Path $run 'trace-with-probes.csv')) } else { $c += @('--present-trace', (Join-Path $run 'trace.csv')) }
            $c += @('--quit-after', "$($Seconds + 120)")
            Wait-FloorLocked 6 "the client of $name"   # again, right before the start: the idle check above takes a minute or more
            Write-Run "memory floor before the client of ${name}: commit free $(Get-CommitFreeGB) GB"
            $t0 = Get-Date
            $id = Start-Godot $engineBase $c (Join-Path $run 'client.log') -Windowed
            Wait-Pid $id ($Seconds + 240)
            Exit-WindowedSlot
            $replay = Get-Content -LiteralPath (Join-Path $run 'client.log') -ErrorAction SilentlyContinue | Where-Object { $_ -match 'DEMO-REPLAY' } | Select-Object -Last 1
            Write-Run "$name done in $([int]((Get-Date) - $t0).TotalSeconds) s (user folder $(Split-Path -Leaf $u)); $replay"
        }
    }
    else {
        $run = Join-Path $outRoot 'live'
        if (Test-Path -LiteralPath $run) { Remove-Item -Recurse -Force -LiteralPath $run }
        New-Item -ItemType Directory -Force -Path $run | Out-Null
        $null = Use-UserFolder 'warm'
        if (-not $NoQuiet) { Enter-QuietWindow "lighting-1130 $Set/$Label live" 45; $quietSince = Get-Date; $waited = Wait-Idle -Own @() -Seconds 60 -MaxWaitMinutes 25; Write-Run "quiet: waited $waited s before the live match" } else { Wait-ForeignQuiet 'live' }
        # The windowed slot comes BEFORE the match starts: a server and bots of this run must never sit running while the run waits for the slot.
        # The live cross-check is a diagnosis run: it yields to queued higher-priority captures.
        Enter-WindowedSlot "lighting-1130 $Set/$Label live"
        $port = Start-Match
        Wait-Floor 6 'the live client'; Wait-GodotSlots 1
        $c = @('--connect', "127.0.0.1:$port", '--content', $Content, '--bot', '--bot-full-load', '--side', 'marines', '--class', $RecorderClass, '--present-trace', (Join-Path $run 'trace.csv'), '--quit-after', "$($Seconds + 30)") + $extra
        $id = Start-Godot $engineBase $c (Join-Path $run 'client.log') -Windowed
        Wait-Pid $id ($Seconds + 240)
        Exit-WindowedSlot
        Write-Run 'live run done'
    }
}
finally {
    $env:APPDATA = $realAppData
    Exit-WindowedSlot
    foreach ($id in $own) { Stop-Own $id }
    if (-not $KeepQuiet) { Exit-QuietWindow }   # -KeepQuiet: a batch driver holds the window across its runs and releases it itself
    Remove-Item Env:\SM_PERF_BUILD_SHA -ErrorAction SilentlyContinue
}
Write-Host "out: $outRoot"

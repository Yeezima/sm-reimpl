<#
.SYNOPSIS
  lighting-1130 timing harness, Warfront (test aid, never shipped): a fixed-seed lane battle or the fortress fight with one windowed bot client.
.DESCRIPTION
  warfront.ps1 -Scene lane|fortress -Set <name> [-Runs 3] [-Cold] [-Companion] [-Seconds 170] [-Seed 12345] [-Label x] [-NoQuiet] [-ClientArgs '...'] [-EngineArgs '...']
  Per run: a fresh private campaign folder (SM_WF_DIR under %LOCALAPPDATA%\sm-reimpl\test-saves\lighting-1130\; never the owner's run, never --warfront-new),
  the supervisor on 127.0.0.1 with SM_WF_SEED (the campaign, its forecast and the lane layouts follow the seed; the battle itself is not seeded: the bot
  and the server's wall clock make every run its own fight), and one windowed client on the hidden desktop: --bot --warfront-bot --bot-full-load (it deploys
  after 10 s aboard and fights from its own third-person view), --disable-vsync, no frame cap, 1920x1080, the build's defaults from an empty user folder.
  lane: fronts a1,b1,c1, the bot takes the first lane and the server puts the leader on the first open objective when he is more than 8 m from it, checked
  every 20 s (SM_WF_LANE_WALK: the bot does not walk a lane by itself). fortress: fronts a4,b1,c1, the bot takes the last entry (the fortress) and the server
  walks the leader on every 60 s (SM_WF_FORTRESS_WALK: the gate, the plaza). Rosters are the production two retainers (no SM_WF_ROSTERS). Both keep the human
  alive (SM_TFW_KEEP_HUMAN=1) so a run lasts. The run ends -Seconds after the client's start (ship, loading and battle together; the report's --segment -1 is the battle).
  -Companion: --frame-profile and --perf-probe instead of the trace. -Cold: a fresh user folder (cold engine shader cache).
  Out: %LOCALAPPDATA%\sm-reimpl\perf\lighting-1130\<set>\<label>\<run>\ (trace.csv, client.log, server.log, stage logs).
#>
param([Parameter(Mandatory)][ValidateSet('lane', 'fortress')][string]$Scene, [string]$Set = 'prelim', [string]$Label = '', [string]$Build = 'harness', [int]$Runs = 3, [int]$Seconds = 230, [int]$Seed = 12351, [int]$LaneWalk = 0,
      [switch]$Cold, [switch]$Companion, [switch]$NoQuiet, [string]$ClientArgs = '', [string]$EngineArgs = '', [string]$ServerExe = '', [string]$Resolution = '1920x1080', [hashtable]$ServerEnv = @{}, [switch]$Deciding, [switch]$KeepQuiet)
$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $RepoRoot 'tools\quiet-launch.ps1')
. (Join-Path $PSScriptRoot 'common.ps1')
$tmp = Join-Path $env:LOCALAPPDATA 'sm-reimpl\tmp\lighting-1130'
$game = Join-Path $tmp "builds\$Build\game\sm-reimpl.console.exe"
if (-not (Test-Path -LiteralPath $game)) { throw "no build at $game" }
if (-not $ServerExe) { $ServerExe = Join-Path $tmp 'published-8b13897d\server\SmServer.exe' }
$buildSha = ((Get-Content -LiteralPath (Join-Path $tmp "builds\$Build\build.txt") -ErrorAction SilentlyContinue | Where-Object { $_ -match '^sha=' }) -replace '^sha=', '') | Select-Object -First 1
if (-not $Label) { $Label = "warfront-$Scene" }
$outRoot = Join-Path $env:LOCALAPPDATA "sm-reimpl\perf\lighting-1130\$Set\$Label"
New-Item -ItemType Directory -Force -Path $outRoot | Out-Null
$script:RunLog = Join-Path $outRoot 'run.log'
$godot = Join-Path $RepoRoot 'tools\godot.ps1'
$own = [Collections.Generic.List[int]]::new()
$realAppData = $env:APPDATA
$envNames = @('SM_WF_DIR', 'SM_WF_SEED', 'SM_WF_START', 'SM_WF_ROSTERS', 'SM_TFW_KEEP_HUMAN', 'SM_WF_FORTRESS_WALK', 'SM_WF_LANE_WALK', 'SM_TICK_STATS', 'SM_PERF_BUILD_SHA') + @($ServerEnv.Keys)
$quietSince = Get-MyQuietStart   # a window this shell already holds (a batch driver called this script with -KeepQuiet before) is carried on
# The owner's own Warfront campaign folder (the default when SM_WF_DIR is not set): its file count and newest write time, as a text to compare.
# Time stamps only; no file in it is opened. 'absent' when there is no such folder.
function Get-OwnerWarfrontStamp {
    $dir = Join-Path $env:LOCALAPPDATA 'sm-reimpl\warfront'
    if (-not (Test-Path -LiteralPath $dir)) { return 'absent' }
    $files = @(Get-ChildItem -LiteralPath $dir -Recurse -File -Force -ErrorAction SilentlyContinue)
    if ($files.Count -eq 0) { return 'empty' }
    $newest = ($files | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc
    return ("{0} files, newest {1:s}Z" -f $files.Count, $newest)
}
$names = if ($Companion) { @('companion') } elseif ($Cold) { @('cold') } else { 1..$Runs | ForEach-Object { "run$_" } }
try {
    foreach ($name in $names) {
        $run = Join-Path $outRoot $name
        if (Test-Path -LiteralPath $run) { Remove-Item -Recurse -Force -LiteralPath $run }
        New-Item -ItemType Directory -Force -Path $run | Out-Null
        # One user folder per scene: the cold run empties it first (first use); the matched and companion runs reuse it (steady state).
        $user = Join-Path $tmp "appdata\scene-$Set-$Label"
        if ($Cold -and (Test-Path -LiteralPath $user)) { Remove-Item -Recurse -Force -LiteralPath $user }
        New-Item -ItemType Directory -Force -Path $user | Out-Null
        $save = Join-Path $env:LOCALAPPDATA ("sm-reimpl\test-saves\lighting-1130\{0}-{1}-{2}" -f $Set, $Label, $name)
        if (Test-Path -LiteralPath $save) { Remove-Item -Recurse -Force -LiteralPath $save }
        New-Item -ItemType Directory -Force -Path $save | Out-Null
        # Before the quiet window only a low floor: on a shared PC the 8 GB a Warfront run needs are there only once the others have stopped starting things; 8 GB is asked again, bounded, right before the server starts.
        if ($NoQuiet) { Wait-Floor 8 "warfront $name" } else { Wait-Floor 5 "warfront $name (before the quiet window)" }
        if (-not $NoQuiet) {
            $gating = (-not $Companion) -or $Deciding   # the cold and matched runs gate, and a run that decides something (lead ruling); an exploratory companion run yields to queued captures
            if ($quietSince -and ((Get-Date) - $quietSince).TotalMinutes -gt 36) { Exit-QuietWindow; $quietSince = $null; Start-Sleep -Seconds 90 }
            if ($quietSince -and ((Test-LockLive $script:SlotLock) -or ((-not $gating) -and (Test-HigherQueued)))) { Write-Run 'a windowed capture wants the machine: giving the quiet window back between runs'; Exit-QuietWindow; $quietSince = $null }
            # The window and an idle machine together: if it is not idle within 4 minutes of the lock the window is given back and waited for unlocked.
            $waited = Enter-QuietAndIdle "lighting-1130 $Set/$Label" -Gating:$gating
            $quietSince = Get-MyQuietStart
            Write-Run "quiet: waited $waited s under the lock for the machine to go idle before $name (window held since $($quietSince.ToUniversalTime().ToString('HH:mm:ss'))Z)"
        } else { Wait-ForeignQuiet "warfront $name"; Write-Run "NOT a quiet-window run (preliminary): cpu now $((Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average) %, foreign Godot $((Get-GodotGames).Count)" }
        # The windowed slot and the Godot cap come BEFORE the server starts: a server of this run must never sit running while the run waits for a slot.
        Enter-WindowedSlot "lighting-1130 $Set/$Label/$name" -Gating:((-not $NoQuiet) -and ((-not $Companion) -or $Deciding)); Wait-GodotSlots 1
        $env:SM_WF_DIR = $save; $env:SM_WF_SEED = "$Seed"; $env:SM_TFW_KEEP_HUMAN = '1'; $env:SM_TICK_STATS = '10'; $env:SM_PERF_BUILD_SHA = $buildSha
        if ($Scene -eq 'fortress') { $env:SM_WF_START = 'a4,b1,c1'; $env:SM_WF_FORTRESS_WALK = '60' } else { $env:SM_WF_START = 'a1,b1,c1'; if ($LaneWalk -gt 0) { $env:SM_WF_LANE_WALK = "$LaneWalk" } else { Remove-Item Env:SM_WF_LANE_WALK -ErrorAction SilentlyContinue } }
        foreach ($k in $ServerEnv.Keys) {
            if ($k -eq 'SM_WF_DIR') { throw 'SM_WF_DIR is this script''s to set (the private run folder); it is not accepted in -ServerEnv' }
            Set-Item -Path "Env:\$k" -Value ([string]$ServerEnv[$k])
        }
        if ($env:SM_WF_DIR -ne $save -or -not $save.StartsWith((Join-Path $env:LOCALAPPDATA 'sm-reimpl\test-saves\lighting-1130'), [StringComparison]::OrdinalIgnoreCase)) { throw "SM_WF_DIR is not the private run folder ($($env:SM_WF_DIR)); nothing was started" }
        # The owner's own campaign lives in the default folder. This run must never write there: its newest write time is noted before the server
        # starts and checked before the client starts and after the run (time stamps only; nothing in it is opened).
        # The folder as a CHILD process sees it (the server inherits this environment): asked of a child before the server starts, and it must be the private run folder.
        $childSees = ((& cmd.exe /d /c 'echo %SM_WF_DIR%') | Select-Object -First 1)
        if ("$childSees".Trim() -ne $save) { Exit-WindowedSlot; throw "SM_WF_DIR as a child process sees it is '$childSees', not the private run folder; nothing was started" }
        Write-Run "save guard: a child process sees SM_WF_DIR = the private run folder (test-saves\lighting-1130\$(Split-Path -Leaf $save))"
        $ownerStamp = Get-OwnerWarfrontStamp
        Wait-FloorLocked 8 "the Warfront server and client of $name"   # again, right before the first start (a Warfront client takes about 5 GB of commit)
        Write-Run "memory floor before the server of ${name}: commit free $(Get-CommitFreeGB) GB"
        $port = Get-FreeUdpPort 27940 27990
        $slog = Join-Path $run 'server.log'
        $server = Start-QuietProcess -FilePath $ServerExe -ArgumentList @('--content', 'warfront', '--bind', '127.0.0.1', '--port', "$port", '--warfront-max-humans', '1') -WorkingDirectory (Split-Path -Parent $ServerExe) -StdOut $slog
        $own.Add($server.Id)
        $deadline = (Get-Date).AddSeconds(240)
        while ((Get-Date) -lt $deadline -and -not $server.HasExited) { if ((Get-Content -LiteralPath $slog -ErrorAction SilentlyContinue) -match 'smserver on UDP|listening|stage .* ready|warfront:') { break }; Start-Sleep -Milliseconds 500 }
        if ($server.HasExited) { throw "the Warfront server ended: $(Get-Content -LiteralPath $slog | Select-Object -Last 5)" }
        Start-Sleep -Seconds 8
        # Gate before any client exists (the client is what deploys and fights): the server must be seen writing into the private folder, and the
        # owner's folder must be as it was. Otherwise the server is stopped and no client is started.
        $mineFiles = @(Get-ChildItem -LiteralPath $save -Recurse -File -ErrorAction SilentlyContinue)
        $ownerNow = Get-OwnerWarfrontStamp
        if ($mineFiles.Count -eq 0 -or $ownerNow -ne $ownerStamp) {
            Stop-Own $server.Id; Exit-WindowedSlot
            throw "Warfront save guard: private folder has $($mineFiles.Count) file(s); the owner's Warfront folder stamp was '$ownerStamp' and is '$ownerNow'. The server was stopped and no client was started."
        }
        Write-Run "save guard: the server wrote $($mineFiles.Count) file(s) into the private run folder ($(($mineFiles | Select-Object -First 4 | ForEach-Object { $_.Name }) -join ', ')); the owner's Warfront folder is unchanged ($ownerStamp)"
        Wait-FloorLocked 6 "the Warfront client of $name"
        Write-Run "memory floor before the client of ${name}: commit free $(Get-CommitFreeGB) GB"
        $env:APPDATA = $user
        $c = @('--connect', "127.0.0.1:$port", '--content', 'warfront', '--warfront-key-file', (Join-Path $save 'key.json'), '--bot', '--warfront-bot', '--warfront-deploy-after', '10', '--bot-full-load')
        if ($Scene -eq 'fortress') { $c += @('--warfront-bot-pick', 'last') }
        if ($Companion) { $c += @('--frame-profile', '--frame-profile-warmup', '5', '--perf-probe', '--present-trace-events', '--present-trace', (Join-Path $run 'trace-with-probes.csv')) } else { $c += @('--present-trace', (Join-Path $run 'trace.csv')) }
        $c += @('--quit-after', "$Seconds") + @($ClientArgs -split ' ' | Where-Object { $_ })
        $e = @('--disable-vsync', '--resolution', $Resolution, '--audio-driver', 'Dummy') + @($EngineArgs -split ' ' | Where-Object { $_ })
        $ga = @('--windowed', '--background', '--exe', $game, '--log', (Join-Path $run 'client.log')) + $e + @('--')
        $txt = & $godot @ga @c *>&1 | Out-String
        if ($txt -notmatch 'started pid (\d+)') { throw "Godot did not report its pid: $txt" }
        $id = [int]$Matches[1]; $own.Add($id)
        $p = Get-Process -Id $id -ErrorAction SilentlyContinue
        if ($p -and -not $p.WaitForExit(($Seconds + 150) * 1000)) { Write-Run "client $id still running: stopping it"; Stop-Own $id }
        Exit-WindowedSlot
        $env:APPDATA = $realAppData
        Stop-Own $server.Id
        Start-Sleep -Seconds 2
        $ownerAfter = Get-OwnerWarfrontStamp
        Write-Run "save guard after the run: the owner's Warfront folder is $(if ($ownerAfter -eq $ownerStamp) { 'unchanged' } else { "CHANGED (was '$ownerStamp', now '$ownerAfter'): TELL THE LEAD" }) ($ownerAfter)"
        # Only log files are copied beside the run (the stages' output already reaches server.log). -Include is ignored with -LiteralPath in Windows
        # PowerShell, which on the first run copied every file of the private run folder, the throwaway client key among them: filter by extension.
        Get-ChildItem -LiteralPath $save -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -eq '.log' } | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $run ("stage-" + $_.Name)) -ErrorAction SilentlyContinue }
        $crowd = Get-Content -LiteralPath (Join-Path $run 'client.log') -ErrorAction SilentlyContinue | Where-Object { $_ -match '^musou: t ' } | Select-Object -Last 1
        Write-Run "$name done (user folder $(Split-Path -Leaf $user)); last crowd line: $crowd"
    }
}
finally {
    $env:APPDATA = $realAppData
    Exit-WindowedSlot
    foreach ($id in $own) { Stop-Own $id }
    if (-not $KeepQuiet) { Exit-QuietWindow }   # -KeepQuiet: a batch driver holds the window across its rows and releases it itself
    foreach ($k in $envNames) { Remove-Item -Path "Env:\$k" -ErrorAction SilentlyContinue }
}
Write-Host "out: $outRoot"

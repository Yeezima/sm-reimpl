<#
.SYNOPSIS
  Mapmaker "Play test" (docs/mapmaker.md "Play test"): from a .smmap file to playing it with bots, in one command. Added content.
.DESCRIPTION
  mapmaker-playtest.ps1 -Map <file.smmap> [-Mode annihilation|seize] [-Bots 1] [-Side marines|chaos] [-Class tactical] [-Port n] [-NoBuild]
  mapmaker-playtest.ps1 -Map <file> -Test [-OutDir <folder>] [-Seconds 60]   (agents and tests: the camera is a free observer on the hidden desktop, stills in -OutDir)
  mapmaker-playtest.ps1 -Map <file> -Headless [-Seconds 60]                   (agents and tests: the player's client is a hidden bot that stays -Seconds; no window at all)
  -Bots: 1 a side by default (2026-12-08, docs/mapmaker.md "Play test memory": each bot is a background copy of the game; F6 adds more in the game).
  SM_PLAYTEST_STATE_DIR (test aid; a full path, read by this script, the installed playtest.ps1, the launcher and the Mapmaker's plugin) moves status.txt and run.json out of
  %LOCALAPPDATA%\sm-reimpl\tmp-build\mapmaker-playtest, so a test run never meets (or stops) a real play test.
  mapmaker-playtest.ps1 -Stop                                            (stops only the processes the last run recorded)

  1. builds the server and the client (skipped with -NoBuild);
  2. checks the map and refuses to start when it cannot be played in that mode (the reasons are printed in plain words);
  3. starts a dedicated server on 127.0.0.1 only (a free port in 27701..27760) with --custom-map, and -Bots test bots on each side (lean, headless, no window);
  4. starts the game client on the map: a normal window for you (-Side, -Class: where you start), or with -Test an observer on the private test desktop taking stills;
  5. when the client closes, stops the server and the bots it started, by process id. Nothing else is touched.
  The last line is `PLAYTEST ok` or `PLAYTEST failed: <reason>`. Bounded: -Test stops after -Seconds; a normal run ends when you close the client (or press Stop in the editor).
  Never binds every interface; never touches the game install; the live ports are never used.
#>
param(
    [string]$Map = '', [ValidateSet('annihilation', 'seize')][string]$Mode = 'annihilation', [int]$Bots = 1, [string]$Side = 'marines', [string]$Class = 'tactical',
    [int]$Port = 0, [switch]$NoBuild, [switch]$Test, [switch]$Headless, [string]$OutDir = '', [int]$Seconds = 60, [switch]$Stop, [double]$Every = 3,
    [string]$ExpectHash = '', [string]$ExtraPlaces = ''   # -Test only: more camera places, 'label@x,y,z,yaw,pitch|label@...' (added after the map's own tour)
)
$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'quiet-launch.ps1')
$StateOverride = "$env:SM_PLAYTEST_STATE_DIR".Trim()
$State = if ($StateOverride -and [IO.Path]::IsPathRooted($StateOverride)) { $StateOverride } else { Join-Path $env:LOCALAPPDATA 'sm-reimpl\tmp-build\mapmaker-playtest' }
$GodotConsole = Join-Path $env:LOCALAPPDATA 'sm-reimpl\tools\godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
# The editor reads this file to show progress: "stage|text".
function Say([string]$stage, [string]$text) { try { Set-Content -LiteralPath (Join-Path $State 'status.txt') -Value "$stage|$text" -Encoding utf8 } catch { } Write-Host $text }
$RunFile = Join-Path $State 'run.json'
New-Item -ItemType Directory -Force -Path $State | Out-Null

# The processes below a recorded one (the dev server is a supervisor with the server as its child), chosen by us instead of by taskkill /T. Windows never re-parents an orphan: a
# process that outlived its parent keeps the parent's id as its ParentProcessId, and the id may be handed to a new process later. Walking by parent id alone would then take an unrelated,
# older process into the tree. So a process joins only when it was created no earlier than its parent (a real child never is), and the walk goes on only through the ones that joined.
# $rows: objects with ProcessId, ParentProcessId and Created (a DateTime). The root must be in $rows. Returns the ids below the root, never the root itself.
function Get-OwnedTree($rows, [int]$rootPid) {
    $byParent = @{}
    foreach ($r in $rows) { if (-not $byParent.ContainsKey([int]$r.ParentProcessId)) { $byParent[[int]$r.ParentProcessId] = [System.Collections.Generic.List[object]]::new() }; $byParent[[int]$r.ParentProcessId].Add($r) }
    $created = @{}
    foreach ($r in $rows) { $created[[int]$r.ProcessId] = $r.Created.ToFileTimeUtc() }
    if (-not $created.ContainsKey($rootPid)) { return @() }
    $owned = [System.Collections.Generic.List[int]]::new()
    $queue = [System.Collections.Generic.Queue[int]]::new()
    $queue.Enqueue($rootPid)
    while ($queue.Count -gt 0) {
        $parent = $queue.Dequeue()
        if (-not $byParent.ContainsKey($parent)) { continue }
        foreach ($c in $byParent[$parent]) {
            $id = [int]$c.ProcessId
            if ($id -eq $rootPid -or $owned.Contains($id)) { continue }
            if ($created[$id] -lt $created[$parent]) { continue }       # older than its "parent": a stale parent id, not a child
            $owned.Add($id); $queue.Enqueue($id)
        }
    }
    return @($owned)
}
# Stops one recorded process and what runs below it, only when it is still the process that was recorded (same start time). Every process gets a real handle first (reading .Handle:
# in Windows PowerShell 5.1 Get-Process opens none, StartTime opens a temporary one and closes it, and Kill() would open the process again by its id), and the start-time check and the kill
# go through that one handle, so an id handed to a new process after the check cannot be hit; nothing is killed by name. A descendant joins the kill list only after its own check passed.
# The process list ($script:ProcessRows) is read once per Stop (the caller clears it): when it cannot be read, or the recorded process is missing from it, one line says so and only the
# verified recorded process is stopped (what runs below it, the dev server's child or the bots' real sm-reimpl.exe, can then survive). Returns 1 when the recorded process was stopped, else 0.
function Stop-VerifiedTree([int]$id, [int64]$start) {
    $handles = [System.Collections.Generic.List[object]]::new()
    try {
        try {
            $root = Get-Process -Id $id -ErrorAction Stop
            if (-not $root.Handle) { $root.Dispose(); return 0 }      # no full handle (PS 5.1 hides the refusal): never stopped by id alone
            if ($root.StartTime.ToFileTimeUtc() -ne $start) { $root.Dispose(); return 0 }
        } catch { return 0 }
        $handles.Add($root)
        try {
            if ($null -eq $script:ProcessRows) {
                try { $script:ProcessRows = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, CreationDate -ErrorAction Stop | ForEach-Object { [pscustomobject]@{ ProcessId = [int]$_.ProcessId; ParentProcessId = [int]$_.ParentProcessId; Created = $_.CreationDate } } | Where-Object { $_.Created }) }
                catch { $script:ProcessRows = @(); Write-Host "The process list could not be read ($($_.Exception.Message)): only the recorded process is stopped, what runs below it may stay." }
            }
            $rootRow = $script:ProcessRows | Where-Object { $_.ProcessId -eq $id } | Select-Object -First 1
            if ($rootRow -and [Math]::Abs($rootRow.Created.ToFileTimeUtc() - $start) -lt 50000) {      # the same process as the handle's (5 ms), not a later holder of the id
                foreach ($d in (Get-OwnedTree $script:ProcessRows $id)) {
                    $h = $null
                    try {
                        $h = Get-Process -Id $d -ErrorAction Stop
                        if (-not $h.Handle) { throw 'no handle' }
                        $row = $script:ProcessRows | Where-Object { $_.ProcessId -eq $d } | Select-Object -First 1
                        if ($row -and [Math]::Abs($h.StartTime.ToFileTimeUtc() - $row.Created.ToFileTimeUtc()) -lt 50000) { $handles.Add($h); $h = $null }      # only a checked one is killed; the id may have changed hands since the listing
                    } catch { }
                    if ($h) { try { $h.Dispose() } catch { } }
                }
            } elseif ($script:ProcessRows.Count -gt 0) { Write-Host "The recorded process $id is not in the process list: only it is stopped, what runs below it may stay." }
        } catch { Write-Host "The processes below $id could not be listed ($($_.Exception.Message)): only the recorded process is stopped." }
        foreach ($h in @($handles)) { try { $h.Kill() } catch { } }      # the recorded process first: a supervisor already gone cannot start a fallback child when its child dies
        # a killed dev supervisor cannot delete the files it and its child left in the temp folder (their names carry the supervisor's id): the started marker and the pick file; only the recorded process just stopped
        foreach ($pattern in "sm-started-$id-*.txt", "sm-pick-$id-*.txt") { Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter $pattern -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue }
        return 1
    } finally { foreach ($h in $handles) { try { $h.Dispose() } catch { } } }
}
function Stop-Recorded {
    if (-not (Test-Path -LiteralPath $RunFile)) { return 0 }
    $n = 0
    $script:ProcessRows = $null      # one process list per Stop
    try { $run = Get-Content -LiteralPath $RunFile -Raw | ConvertFrom-Json } catch { Remove-Item -LiteralPath $RunFile -Force -ErrorAction SilentlyContinue; return 0 }
    foreach ($rec in @($run.pids)) {
        # the same process only: same start time as recorded (Stop-VerifiedTree: handles, no taskkill /T)
        $n += Stop-VerifiedTree ([int]$rec.pid) ([int64]$rec.start)
    }
    Remove-Item -LiteralPath $RunFile -Force -ErrorAction SilentlyContinue
    return $n
}
if ($Stop) { $n = Stop-Recorded; Write-Host "Stopped $n process(es) of the last play test."; exit 0 }
if (-not $Map) { throw '-Map <file.smmap> is required (mapmaker-playtest.ps1 -Map my.smmap)' }
if (-not (Test-Path -LiteralPath $Map)) { Write-Host "PLAYTEST failed: the map file '$Map' does not exist."; exit 1 }
$Map = (Resolve-Path -LiteralPath $Map).Path
if ($Bots -lt 0 -or $Bots -gt 6) { throw '-Bots takes 0 to 6 per side' }
$null = Stop-Recorded   # a play test of this script still running from before: only its own recorded processes

$smtool = Join-Path $RepoRoot 'src\SmTool\bin\Debug\net10.0\SmTool.dll'
$serverDll = Join-Path $RepoRoot 'src\SmServer\bin\Release\net10.0\SmServer.dll'
if (-not $NoBuild) {
    Say 'building' 'Building the server, the client and the map tools...'
    dotnet build (Join-Path $RepoRoot 'src\SmTool\SmTool.csproj') -nologo -v quiet | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host 'PLAYTEST failed: the map tools did not build (dotnet build src\SmTool).'; exit 1 }
    dotnet build (Join-Path $RepoRoot 'src\SmServer\SmServer.csproj') -c Release -nologo -v quiet | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host 'PLAYTEST failed: the server did not build (dotnet build src\SmServer -c Release).'; exit 1 }
    dotnet build (Join-Path $RepoRoot 'client\SmClient.csproj') -nologo -v quiet | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Host 'PLAYTEST failed: the client did not build (dotnet build client\SmClient.csproj).'; exit 1 }
}

Say 'checking' 'Checking the map...'
# The check in plain words; refuse a map that cannot be played in the chosen mode.
$checkText = & dotnet $smtool map check $Map --text --no-bots
$checkJson = (& dotnet $smtool map check $Map --no-bots) -join "`n"
$check = $checkJson | ConvertFrom-Json
$ready = if ($Mode -eq 'seize') { $check.seize } else { $check.annihilation }
if (-not $ready) {
    Write-Host ($checkText -join "`n")
    Write-Host "PLAYTEST failed: this map cannot be played in $Mode yet (see the list above)."
    exit 1
}

if ($Port -eq 0) {
    foreach ($try in 27701..27760) {
        try { $l = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, $try)); $l.Close(); $Port = $try; break } catch { }
    }
    if ($Port -eq 0) { Write-Host 'PLAYTEST failed: no free UDP port in 27701..27760 (pass -Port).'; exit 1 }
}
if (@(27015, 27016, 27020, 27025) -contains $Port) { Write-Host "PLAYTEST failed: port $Port is a live server's port."; exit 1 }
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$logDir = Join-Path $State "run-$stamp"
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$records = [System.Collections.Generic.List[object]]::new()
function Record($proc) { $records.Add([pscustomobject]@{ pid = $proc.Id; start = $proc.StartTime.ToFileTimeUtc() }); @{ pids = $records } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $RunFile -Encoding utf8 }
# Clients and bots find the map by its name in the folder of the file (SM_MAPS_DIR), so a map saved anywhere plays.
$env:SM_MAPS_DIR = Split-Path -Parent $Map
$result = 'PLAYTEST failed: unknown'
try {
    Say 'server' "Starting the server on 127.0.0.1:$Port (with the F6 dev tools)..."
    $server = Start-QuietProcess -FilePath (Get-Command dotnet).Source -ArgumentList @($serverDll, '--bind', '127.0.0.1', '--port', "$Port", '--mode', $Mode, '--custom-map', $Map, '--dev-tools', '--dev-bot-exe', $GodotConsole, '--dev-bot-project', (Join-Path $RepoRoot 'client')) -WorkingDirectory $RepoRoot -StdOut (Join-Path $logDir 'server.log')
    Record $server
    $deadline = (Get-Date).AddSeconds(120)
    $listening = $false
    while ((Get-Date) -lt $deadline -and -not $server.HasExited) {
        if ((Get-Content -LiteralPath (Join-Path $logDir 'server.log') -ErrorAction SilentlyContinue) -match 'listening on|smserver on UDP') { $listening = $true; break }
        Start-Sleep -Milliseconds 400
    }
    if (-not $listening) {
        $tail = (Get-Content -LiteralPath (Join-Path $logDir 'server.log') -ErrorAction SilentlyContinue | Select-Object -Last 4) -join ' | '
        throw "the server did not start: $tail"
    }
    # The server must be playing exactly this file (its log names the custom map and its hash; the editor passes the file's own as -ExpectHash): else stop loudly, never open a game on the default arena.
    $served = (Get-Content -LiteralPath (Join-Path $logDir 'server.log') -ErrorAction SilentlyContinue) -join "`n"
    $cm = [regex]::Match($served, 'custom map (cm_\w+) [^\n]*?map hash ([0-9A-Fa-f]{16})')
    if (-not $cm.Success) { throw "the server is not playing a custom map (it would have loaded the default arena). Its log has no 'custom map' line; see $logDir\server.log" }
    if ($ExpectHash -and $cm.Groups[2].Value.ToUpperInvariant() -ne $ExpectHash.ToUpperInvariant()) {
        throw "the server loaded another map than '$([IO.Path]::GetFileName($Map))' (map hash $($cm.Groups[2].Value), this file's is $ExpectHash). Not starting the game; see $logDir\server.log"
    }
    Write-Host "server map: $($cm.Groups[1].Value), hash $($cm.Groups[2].Value) (this file)"
    Say 'bots' "Starting $($Bots * 2) bots..."
    $total = if ($Test) { $Seconds } else { 4 * 3600 }
    foreach ($s in @('marines', 'chaos')) {
        for ($i = 0; $i -lt $Bots; $i++) {
            $role = @('tactical', 'assault', 'devastator')[$i % 3]
            $cls = if ($s -eq 'chaos') { @{ tactical = 'chaos tactical'; assault = 'raptor'; devastator = 'havoc' }[$role] } else { $role }
            # The "--" must travel as an array element: written literally on the command line, PowerShell 5.1 swallows it and the client never sees its arguments.
            $botArgs = @('--background', '--log', (Join-Path $logDir "bot-$s-$i.log"), '--', '--connect', "127.0.0.1:$Port", '--custom-map', $Map, '--bot', '--no-sound', '--side', $s, '--class', $cls)
            $txt = & (Join-Path $PSScriptRoot 'godot.ps1') @botArgs *>&1 | Out-String
            if ($txt -match 'started pid (\d+)') { $bp = Get-Process -Id ([int]$Matches[1]) -ErrorAction SilentlyContinue; if ($bp) { Record $bp } }
            else { throw "a bot did not start: $txt" }
            Start-Sleep -Milliseconds 800
        }
    }
    Start-Sleep -Seconds 3
    if ($Test) {
        if (-not $OutDir) { $OutDir = Join-Path $logDir 'shots' }
        New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
        $tour = (& dotnet $smtool map tour $Map --raw) -join ''
        $places = @($tour -split '\|' | Where-Object { $_ })
        if ($ExtraPlaces) { $places += @($ExtraPlaces -split '\|' | Where-Object { $_ }) }
        $poses = @($places | ForEach-Object { ($_ -split '@')[1] })
        $names = @($places | ForEach-Object { ($_ -split '@')[0] })
        $first = $poses[0]
        $tourArg = (@($first) + $poses) -join ';'
        $list = for ($k = 0; $k -lt $names.Count; $k++) { '{0:000}: {1}' -f ($k + 2), $names[$k] }
        (@('001: first view (settling)') + $list) | Set-Content (Join-Path $OutDir 'places.txt')
        $frames = [int]($Every * ($poses.Count + 3) + 90)
        $ga = @('--windowed', '--log', (Join-Path $logDir 'client.log'), '--')
        $ca = @('--connect', "127.0.0.1:$Port", '--custom-map', $Map, '--observe', '--observe-tour', $tourArg, '--no-sound', '--no-hud', '--no-markers', '--screenshot', (Join-Path $OutDir 'view.png'), '--screenshot-every', "$Every", '--quit-after', "$frames")
        & (Join-Path $PSScriptRoot 'godot.ps1') @ga @ca *> $null
        $shots = @(Get-ChildItem -LiteralPath $OutDir -Filter '*.png' -ErrorAction SilentlyContinue).Count
        Write-Host "observer exited $LASTEXITCODE; $shots still(s) in $OutDir"
        $result = if ($shots -gt 0) { "PLAYTEST ok (map $($check.wireName), mode $Mode, port $Port, $shots stills in $OutDir)" } else { "PLAYTEST failed: the observer took no stills (see $logDir\client.log)" }
    } elseif ($Headless) {
        # test aid: the player's client is a hidden bot (no window anywhere) that stays -Seconds; then everything this run started is stopped
        $ha = @('--background', '--log', (Join-Path $logDir 'client.log'), '--', '--connect', "127.0.0.1:$Port", '--custom-map', $Map, '--bot', '--no-sound', '--side', $Side, '--class', $Class)
        $txt = & (Join-Path $PSScriptRoot 'godot.ps1') @ha *>&1 | Out-String
        if ($txt -match 'started pid (\d+)') { $cp = Get-Process -Id ([int]$Matches[1]) -ErrorAction SilentlyContinue; if ($cp) { Record $cp } } else { throw "the headless client did not start: $txt" }
        Say 'playing' "Headless play test of $($check.name) ($Mode) on 127.0.0.1:$Port for $Seconds s."
        $until = (Get-Date).AddSeconds($Seconds)
        while ((Get-Date) -lt $until -and -not $server.HasExited) { Start-Sleep -Milliseconds 500 }
        Write-Host "logs in $logDir"
        $result = "PLAYTEST ok (headless, port $Port)"
    } else {
        Say 'playing' "Playing $($check.name) ($Mode) on 127.0.0.1:$Port. F6 opens the dev tools (add or remove bots, invincible, teleport). Close the game window to stop."
        Write-Host "Playing $($check.name) ($Mode) with $Bots bots a side on 127.0.0.1:$Port. Close the game window to stop."
        & (Join-Path $PSScriptRoot 'client.ps1') --connect "127.0.0.1:$Port" --custom-map $Map --side $Side --class $Class
        $result = "PLAYTEST ok (the game was closed; server and bots stopped)"
    }
}
catch { $result = "PLAYTEST failed: $($_.Exception.Message)"; Say 'failed' $_.Exception.Message }
finally {
    $ErrorActionPreference = 'Continue'
    $null = Stop-Recorded
}
Write-Host $result
exit $(if ($result -like 'PLAYTEST ok*') { 0 } else { 1 })




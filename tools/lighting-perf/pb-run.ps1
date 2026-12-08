<#
.SYNOPSIS
  perf-baseline-1209 matrix driver (diag branch diag/perf-baseline-1209 only, never merged; test aid). Run only through the PC line.
.DESCRIPTION
  pb-run.ps1 -Rows "<row>;<row>;..." -Out <dir> [-MaxMinutes 120]
  Rows (fields split by |):
    rec|<demo>|<build>|<mode>|<seconds>|<marines>|<chaos>
        records a Classic demo on Manufactorum (mp_tdm_09): the build's Release SmServer on 127.0.0.1, (marines-1)+chaos headless lean bots and one
        headless full-load bot recorder (Marine side) writing <Out>\..\demos\<demo>.demo. Godot instances: marines+chaos (the machine cap is 10).
    cls|<label>|<build>|<renderer>|<demo>|<extra client args>
        replays the demo in one windowed client on the hidden desktop (no server, no bots): --present-trace <dir>\trace.csv plus the extra args.
    wf|<label>|<build>|<renderer>|<seconds>|<extra client args>
        a Warfront lane battle: private SM_WF_DIR (test-saves\perf-baseline-1209\<label>), SM_WF_SEED 12351, SM_WF_START a1,b1,c1, SM_TFW_KEEP_HUMAN=1, the build's
        Release SmServer on 127.0.0.1 and one windowed bot client (--warfront-bot, deploys after 10 s, full load) with --present-trace.
  renderer: fwd (Forward+, the default) or compat (--rendering-method gl_compatibility --rendering-driver opengl3).
  Every client: --disable-vsync --resolution 1920x1061 --audio-driver Dummy, the build's defaults from a private user folder per scene (APPDATA redirected).
  Every wait has its own timeout; the run has -MaxMinutes overall. Only PIDs started here are stopped (taskkill /T on own PIDs, listed in pids.txt).
  windowed-slot.lock is held only while a windowed client runs. The owner's Warfront folder is fingerprinted before and after.
#>
param([Parameter(Mandatory)][string]$Rows, [Parameter(Mandatory)][string]$Out, [int]$MaxMinutes = 120, [int]$Seed = 12351)
$ErrorActionPreference = 'Stop'
$Here = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $Here 'tools\quiet-launch.ps1')
$sm = Join-Path $env:LOCALAPPDATA 'sm-reimpl'
$base = Join-Path $sm 'tmp\perf-baseline-1209'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$lock = Join-Path $sm 'windowed-slot.lock'
$saves = Join-Path $sm 'test-saves\perf-baseline-1209'
$demos = Join-Path $base 'demos'
New-Item -ItemType Directory -Force -Path $Out, $saves, $demos | Out-Null
$runLog = Join-Path $Out 'run.log'; $pidFile = Join-Path $Out 'pids.txt'
$deadline = (Get-Date).AddMinutes($MaxMinutes)
$own = [Collections.Generic.List[int]]::new()
$realAppData = $env:APPDATA
function Say($t) { $l = "$((Get-Date).ToUniversalTime().ToString('s'))Z $t"; Write-Host $l; Add-Content -LiteralPath $runLog -Value $l }
function Own($id, $what) { $own.Add($id); Add-Content -LiteralPath $pidFile -Value "$id $what $((Get-Date).ToUniversalTime().ToString('s'))Z" }
function Stop-Own($id) { if ($id -and (Get-Process -Id $id -ErrorAction SilentlyContinue)) { & taskkill.exe /PID $id /T /F 2>&1 | Out-Null; Say "stopped own pid $id" } }
function Left { [int]($deadline - (Get-Date)).TotalSeconds }
function FreeGB { [math]::Round((Get-CimInstance Win32_OperatingSystem).FreeVirtualMemory / 1MB, 1) }
function Need-Floor([double]$gb, [string]$what) {
    $until = (Get-Date).AddMinutes(5)
    while ((FreeGB) -lt $gb) { if ((Get-Date) -gt $until -or (Left) -lt 120) { throw "memory floor: $(FreeGB) GB under $gb GB for 5 min before $what" }; Start-Sleep -Seconds 15 }
}
function Godot-Count { @(Get-Process Godot*, sm-reimpl* -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -notlike '*console*' }).Count }
function Need-Godot([int]$n, [string]$what) {
    $until = (Get-Date).AddMinutes(5)
    while (((Godot-Count) + $n) -gt 10) { if ((Get-Date) -gt $until) { throw "Godot cap: $(Godot-Count) running, $n wanted for $what, for 5 min" }; Start-Sleep -Seconds 10 }
}
function Owner-Stamp {
    $d = Join-Path $sm 'warfront'
    if (-not (Test-Path -LiteralPath $d)) { return 'absent' }
    $f = @(Get-ChildItem -LiteralPath $d -Recurse -File -Force -ErrorAction SilentlyContinue)
    if ($f.Count -eq 0) { return 'empty' }
    "{0} files, {1} bytes, newest {2:s}Z" -f $f.Count, ($f | Measure-Object Length -Sum).Sum, (($f | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc)
}
function Lock-Live { if (-not (Test-Path -LiteralPath $lock)) { return $false }; $t = ((Get-Content -LiteralPath $lock -ErrorAction SilentlyContinue | Select-Object -First 1) -split ' ')[0]; return [bool]($t -match '^\d+$' -and (Get-Process -Id ([int]$t) -ErrorAction SilentlyContinue)) }
function Take-Lock {
    $until = (Get-Date).AddMinutes(10)
    while (Lock-Live) { if ((Get-Date) -gt $until -or (Left) -lt 60) { throw 'windowed-slot.lock held by a live process for 10 min' }; Start-Sleep -Seconds 5 }
    if (Test-Path -LiteralPath $lock) { Say "windowed-slot.lock names a dead pid: '$(Get-Content -LiteralPath $lock | Select-Object -First 1)' (replaced; tell the lead)" }
    Set-Content -LiteralPath $lock -Value "$PID perf-baseline-1209 $((Get-Date).ToUniversalTime().ToString('s'))Z" -Encoding ascii
}
function Drop-Lock { if ((Test-Path -LiteralPath $lock) -and ((Get-Content -LiteralPath $lock | Select-Object -First 1) -split ' ')[0] -eq "$PID") { Remove-Item -LiteralPath $lock -Force } }
function Free-Port { foreach ($p in 27940..27990) { if (-not (Get-NetUDPEndpoint -LocalPort $p -ErrorAction SilentlyContinue)) { return $p } }; throw 'no free UDP port' }
function Build-Dir([string]$tag) { $d = Join-Path $base "builds\$tag"; if (-not (Test-Path -LiteralPath (Join-Path $d 'game\sm-reimpl.console.exe'))) { throw "no build $tag" }; return $d }
function Engine-Args([string]$renderer) {
    $e = @('--disable-vsync', '--resolution', '1920x1061', '--audio-driver', 'Dummy')
    if ($renderer -eq 'compat') { $e += @('--rendering-method', 'gl_compatibility', '--rendering-driver', 'opengl3') }
    return $e
}
# Starts a Godot client through tools\godot.ps1 (never the exe directly); returns the game's pid.
function Start-Client([string]$buildDir, [string[]]$engine, [string[]]$client, [string]$log, [string]$label, [switch]$Windowed) {
    $ga = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $Here 'tools\godot.ps1'))
    if ($Windowed) { $ga += '--windowed' }
    $ga += @('--background', '--exe', (Join-Path $buildDir 'game\sm-reimpl.console.exe'), '--log', $log) + $engine + @('--') + $client
    $gout = "$log.start"
    $gp = Start-QuietProcess -FilePath $psExe -ArgumentList $ga -WorkingDirectory $Here -StdOut $gout
    Own $gp.Id "godot-cmd-$label"
    if ($null -eq (Wait-QuietProcess $gp -TimeoutSeconds 120)) { Stop-Own $gp.Id; throw 'godot.ps1 did not return in 120 s' }
    $txt = Get-Content -LiteralPath $gout -Raw
    if ($txt -notmatch 'started pid (\d+)') { throw "godot.ps1 gave no pid: $txt" }
    $id = [int]$Matches[1]; Own $id "client-$label"; return $id
}
function Wait-Exit([int]$id, [int]$secs, [string]$label) {
    $p = Get-Process -Id $id -ErrorAction SilentlyContinue
    if ($p -and -not $p.WaitForExit([Math]::Min($secs, [Math]::Max(30, (Left))) * 1000)) { Say "$label pid $id still running past its limit ($secs s): stopping"; Stop-Own $id; return $false }
    return $true
}
function Start-Server([string]$buildDir, [string[]]$serverArgs, [string]$dir, [string]$label) {
    $exe = Join-Path $buildDir 'server\SmServer.exe'
    $slog = Join-Path $dir 'server.log'
    $s = Start-QuietProcess -FilePath $exe -ArgumentList $serverArgs -WorkingDirectory (Split-Path -Parent $exe) -StdOut $slog
    Own $s.Id "server-$label"
    $until = (Get-Date).AddSeconds(420); $ready = $false
    while ((Get-Date) -lt $until -and -not $s.HasExited) { if ((Get-Content -LiteralPath $slog -ErrorAction SilentlyContinue) -match 'smserver on UDP') { $ready = $true; break }; Start-Sleep -Milliseconds 500 }
    if (-not $ready) { throw "server not ready in 420 s (exited: $($s.HasExited)): $((Get-Content -LiteralPath $slog -ErrorAction SilentlyContinue | Select-Object -Last 3) -join ' / ')" }
    return $s
}

$ownerBefore = Owner-Stamp
Say "start; owner Warfront folder: $ownerBefore; commit free $(FreeGB) GB; rows: $Rows"
$results = @()
try {
    foreach ($row in ($Rows -split ';' | Where-Object { $_.Trim() })) {
        $f = $row.Split('|'); $kind = $f[0]; $label = $f[1]
        $dir = Join-Path $Out $label; if (Test-Path -LiteralPath $dir) { Remove-Item -Recurse -Force -LiteralPath $dir }; New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $server = $null; $client = $null; $t0 = (Get-Date).ToUniversalTime()
        try {
            if ($kind -eq 'rec') {
                $bd = Build-Dir $f[2]; $mode = $f[3]; $secs = [int]$f[4]; $mar = [int]$f[5]; $cha = [int]$f[6]
                if ((Left) -lt ($secs + 300)) { throw "overall limit (left $(Left) s)" }
                Need-Floor 8 "the recording $label"; Need-Godot ($mar + $cha) "the recording $label"
                $port = Free-Port
                $server = Start-Server $bd @('--bind', '127.0.0.1', '--port', "$port", '--map', 'mp_tdm_09', '--mode', $mode, '--honor-side-requests', '--countdown', '1', '--time-limit', '0', '--score-limit', '65535', '--name-seed', '7') $dir $label
                $env:APPDATA = (New-Item -ItemType Directory -Force -Path (Join-Path $base "appdata\rec")).FullName
                $classes = @('tactical', 'assault', 'devastator'); $n = 0
                foreach ($side in @(@('marines', ($mar - 1)), @('chaos', $cha))) {
                    for ($i = 0; $i -lt $side[1]; $i++) {
                        $null = Start-Client $bd @() @('--connect', "127.0.0.1:$port", '--bot', '--no-sound', '--side', $side[0], '--class', $classes[$n % 3], '--quit-after', "$($secs + 240)") (Join-Path $dir ("bot-{0}-{1}.log" -f $side[0], $i)) "bot$n"
                        $n++; Start-Sleep -Milliseconds 1200
                    }
                }
                Say "$label match on 127.0.0.1:$port ($mode): $n lean bots; recorder next"
                Start-Sleep -Seconds 12
                $demo = Join-Path $demos "$label.demo"; if (Test-Path -LiteralPath $demo) { Remove-Item -LiteralPath $demo -Force }
                $client = Start-Client $bd @('--max-fps', '60') @('--connect', "127.0.0.1:$port", '--bot', '--bot-full-load', '--no-sound', '--side', 'marines', '--class', 'tactical', '--record-demo', $demo, '--record-seconds', "$secs", '--quit-after', "$($secs + 60)") (Join-Path $dir 'client.log') 'recorder'
                $ok = Wait-Exit $client ($secs + 180) $label
                $env:APPDATA = $realAppData
                $mb = if (Test-Path -LiteralPath $demo) { '{0:N1} MB' -f ((Get-Item -LiteralPath $demo).Length / 1MB) } else { 'NO FILE' }
                Say "$label recorded: $mb"
                $results += "$label|$(if ((Test-Path -LiteralPath $demo) -and $ok) { 'done' } else { 'blocked' })|$demo|$t0"
            }
            elseif ($kind -eq 'cls') {
                $bd = Build-Dir $f[2]; $rend = $f[3]; $demo = Join-Path $demos "$($f[4]).demo"; $extra = @(($f[5] -split ' ') | Where-Object { $_ })
                if (-not (Test-Path -LiteralPath $demo)) { throw "no demo $demo" }
                if ((Left) -lt 420) { throw "overall limit (left $(Left) s)" }
                $env:APPDATA = (New-Item -ItemType Directory -Force -Path (Join-Path $base "appdata\cls-$($f[2])-$rend-$($f[4])")).FullName
                Need-Floor 6 "the client of $label"; Need-Godot 1 $label
                Take-Lock
                $client = Start-Client $bd (Engine-Args $rend) (@('--play-demo', $demo, '--present-trace', (Join-Path $dir 'trace.csv'), '--quit-after', '400') + $extra) (Join-Path $dir 'client.log') $label -Windowed
                Say "$label client $client ($($f[2]) $rend $($f[4]); $($extra -join ' '))"
                $ok = Wait-Exit $client 480 $label
                Drop-Lock; $env:APPDATA = $realAppData
                $rep = Get-Content -LiteralPath (Join-Path $dir 'client.log') -ErrorAction SilentlyContinue | Where-Object { $_ -match 'DEMO-REPLAY' } | Select-Object -Last 1
                Say "$label ended; $rep"
                $results += "$label|$(if ($ok -and $rep -and (Test-Path -LiteralPath (Join-Path $dir 'trace.csv'))) { 'done' } else { 'blocked' })|$dir|$t0"
            }
            elseif ($kind -eq 'wf') {
                $bd = Build-Dir $f[2]; $rend = $f[3]; $secs = [int]$f[4]; $extra = @(($f[5] -split ' ') | Where-Object { $_ })
                if ((Left) -lt ($secs + 300)) { throw "overall limit (left $(Left) s)" }
                $save = Join-Path $saves $label; if (Test-Path -LiteralPath $save) { Remove-Item -Recurse -Force -LiteralPath $save }; New-Item -ItemType Directory -Force -Path $save | Out-Null
                $env:SM_WF_DIR = $save; $env:SM_WF_SEED = "$Seed"; $env:SM_WF_START = 'a1,b1,c1'; $env:SM_TFW_KEEP_HUMAN = '1'; $env:SM_TICK_STATS = '10'
                $childSees = ((& cmd.exe /d /c 'echo %SM_WF_DIR%') | Select-Object -First 1)
                if ("$childSees".Trim() -ne $save) { throw "SM_WF_DIR seen by a child is '$childSees'; nothing started" }
                $stampNow = Owner-Stamp
                Need-Floor 8 "the Warfront run $label"; Need-Godot 1 $label
                Take-Lock
                $port = Free-Port
                $server = Start-Server $bd @('--content', 'warfront', '--bind', '127.0.0.1', '--port', "$port", '--warfront-max-humans', '1') $dir $label
                Start-Sleep -Seconds 8
                $mine = @(Get-ChildItem -LiteralPath $save -Recurse -File -ErrorAction SilentlyContinue)
                if ($mine.Count -eq 0 -or (Owner-Stamp) -ne $stampNow) { throw "save guard: private folder $($mine.Count) files; owner folder '$stampNow' -> '$(Owner-Stamp)'" }
                Say "$label server $($server.Id) on 127.0.0.1:$port; private folder $($mine.Count) files; owner unchanged"
                $env:APPDATA = (New-Item -ItemType Directory -Force -Path (Join-Path $base "appdata\wf-$($f[2])-$rend")).FullName
                $c = @('--connect', "127.0.0.1:$port", '--content', 'warfront', '--warfront-key-file', (Join-Path $save 'key.json'), '--bot', '--warfront-bot', '--warfront-deploy-after', '10', '--bot-full-load', '--present-trace', (Join-Path $dir 'trace.csv'), '--quit-after', "$secs") + $extra
                $client = Start-Client $bd (Engine-Args $rend) $c (Join-Path $dir 'client.log') $label -Windowed
                Say "$label client $client ($($f[2]) $rend; $secs s; $($extra -join ' '))"
                $ok = Wait-Exit $client ($secs + 180) $label
                Drop-Lock; $env:APPDATA = $realAppData
                $crowd = Get-Content -LiteralPath (Join-Path $dir 'client.log') -ErrorAction SilentlyContinue | Where-Object { $_ -match '^musou: t ' } | Select-Object -Last 1
                Say "$label ended; last crowd line: $crowd"
                $hasOut = (Test-Path -LiteralPath (Join-Path $dir 'trace.csv')) -or [bool](Select-String -LiteralPath (Join-Path $dir 'client.log') -Pattern 'perf: SUMMARY' -Quiet -ErrorAction SilentlyContinue)   # a build without the harness (crowd) has only the probe
                $results += "$label|$(if ($ok -and $hasOut) { 'done' } else { 'blocked' })|$dir|$t0"
            }
            else { throw "unknown row kind '$kind'" }
        }
        catch { Say "$label BLOCKED: $($_.Exception.Message)"; $results += "$label|blocked|$($_.Exception.Message)|$t0" }
        finally {
            $env:APPDATA = $realAppData
            if ($client) { Stop-Own $client }
            Drop-Lock
            # a recording's bots: every pid this row started that is still alive
            foreach ($id in @($own)) { if (Get-Process -Id $id -ErrorAction SilentlyContinue) { Stop-Own $id } }
            foreach ($k in 'SM_WF_DIR', 'SM_WF_SEED', 'SM_WF_START', 'SM_TFW_KEEP_HUMAN', 'SM_TICK_STATS') { Remove-Item -Path "Env:\$k" -ErrorAction SilentlyContinue }
            Start-Sleep -Seconds 3
        }
    }
}
finally {
    Drop-Lock
    foreach ($id in $own) { Stop-Own $id }
    $env:APPDATA = $realAppData
    $ownerAfter = Owner-Stamp
    Say "owner Warfront folder after: $ownerAfter ($(if ($ownerAfter -eq $ownerBefore) { 'unchanged' } else { 'CHANGED: tell the lead' }))"
    Add-Content -LiteralPath (Join-Path $Out 'results.txt') -Value $results
    Say 'end'
}

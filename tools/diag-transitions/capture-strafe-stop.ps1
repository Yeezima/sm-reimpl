# DIAGNOSIS ONLY (diag/transitions-1129): C3 strafe-stop baseline with game audio, D0's route L (capture-route.md): live windowed own view, --input-script through the real
# input path, --grab-frames + --record-mix, muxed by D0's mux.ps1. Scenes in one route: relaxed L-R-L and R-L-R, last strafe 0.5 s and 0.7 s (the stop lands on either foot), the same
# with Aim (RMB) held, then the sprint-into-strafe stop-clip defect (F3) twice. --feel-trace writes a row per frame next to it (same frame numbers as INSCRIPT/INSFIRE lines).
# Slot rules (slot-order.md): queue line "3 transitions waiting <utc>" in slot-queue.txt; take the lock only when free and no lower number waits; >= 8 GB commit free (bot + window).
param([Parameter(Mandatory)][string]$Notes, [int]$Port = 28713, [string]$Class = 'sm - tactical', [string]$Profile = 'extended')
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$notes = $Notes   # the lead's notes folder (slot-queue.txt, capture-tools\mux.ps1)
$queue = Join-Path $notes 'slot-queue.txt'
$lock = Join-Path $env:LOCALAPPDATA 'sm-reimpl\windowed-slot.lock'
$tmp = Join-Path $env:LOCALAPPDATA 'sm-reimpl\tmp\transitions\capture'
$out = 'E:\sm-reimpl\media\previews\player-feel-1129\transitions'
New-Item -ItemType Directory -Force $tmp, $out | Out-Null
$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
function Log($m) { "$((Get-Date).ToUniversalTime().ToString('HH:mm:ss')) $m" | Tee-Object -FilePath (Join-Path $tmp "capture-$stamp.txt") -Append }
function FreeGb { [math]::Round((Get-CimInstance Win32_OperatingSystem).FreeVirtualMemory / 1MB, 2) }
function Games { @(Get-Process Godot* -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -notlike '*_console' }).Count }
function HigherWaiting { if (-not (Test-Path $queue)) { return $false }; @(Get-Content $queue | Where-Object { $_ -match '^\s*(\d+)\s' -and [int]$Matches[1] -lt 3 -and $_ -match 'waiting' }).Count -gt 0 }
$script = '0:mark=relaxed-LRL-short;0:+A;0.6:-A;0.6:+D;1.2:-D;1.2:+A;1.7:-A;' +
          '4:mark=relaxed-RLR-short;4:+D;4.6:-D;4.6:+A;5.2:-A;5.2:+D;5.7:-D;' +
          '8:mark=relaxed-LRL-long;8:+A;8.6:-A;8.6:+D;9.2:-D;9.2:+A;9.9:-A;' +
          '12:mark=relaxed-RLR-long;12:+D;12.6:-D;12.6:+A;13.2:-A;13.2:+D;13.9:-D;' +
          '16:mark=aim-on;16:+Ctrl;' +
          '16.6:mark=aim-LRL-short;16.6:+A;17.2:-A;17.2:+D;17.8:-D;17.8:+A;18.3:-A;' +
          '20.6:mark=aim-RLR-short;20.6:+D;21.2:-D;21.2:+A;21.8:-A;21.8:+D;22.3:-D;' +
          '24.6:mark=aim-LRL-long;24.6:+A;25.2:-A;25.2:+D;25.8:-D;25.8:+A;26.5:-A;' +
          '28.6:mark=aim-RLR-long;28.6:+D;29.2:-D;29.2:+A;29.8:-A;29.8:+D;30.5:-D;' +
          '32.5:-Ctrl;' +
          '34:mark=sprint-into-strafe;34:+W;34:+Shift;35.3:-Shift;35.3:-W;35.3:+D;36.1:-D;' +
          '38:mark=sprint-into-strafe-2;38:+S;39.0:-S;40:+W;40:+Shift;41.3:-Shift;41.3:-W;41.3:+A;42.1:-A;' +
          '45:quit'
$pids = @()
try {
    # queue
    Add-Content $queue "3 transitions waiting $((Get-Date).ToUniversalTime().ToString('o'))"
    Log 'queued'
    # lock first (owned by this PowerShell's PID): free AND nothing higher waiting; then the floors; then the server and the bot
    while ($true) {
        if (-not (HigherWaiting)) {
            try { $fs = [IO.File]::Open($lock, 'CreateNew', 'Write', 'Read'); $w = New-Object IO.StreamWriter($fs); $w.WriteLine("$PID diag/transitions-1129 $((Get-Date).ToUniversalTime().ToString('o'))"); $w.Dispose(); break }
            catch { $first = ((Get-Content $lock -ErrorAction SilentlyContinue | Select-Object -First 1) -split '\s+')[0]
                    if ($first -match '^\d+$' -and -not (Get-Process -Id ([int]$first) -ErrorAction SilentlyContinue)) { Remove-Item $lock -Force -ErrorAction SilentlyContinue; continue } }
        }
        Log 'slot busy or higher priority waiting'; Start-Sleep 30
    }
    Log 'lock taken'
    while ((FreeGb) -lt 8 -or (Games) -ge 9) { Log "wait mem $(FreeGb) godot $(Games)"; Start-Sleep 60 }
    $srv = Start-Process -FilePath (Join-Path $repo 'src\SmServer\bin\Release\net10.0\SmServer.exe') -WorkingDirectory $repo -WindowStyle Hidden -PassThru `
        -ArgumentList @('--bind', '127.0.0.1', '--port', "$Port", '--map', 'none', '--content', $Profile, '--countdown', '1', '--honor-side-requests') `
        -RedirectStandardOutput (Join-Path $tmp "server-$stamp.log") -RedirectStandardError (Join-Path $tmp "server-$stamp.err")
    $pids += $srv.Id; Log "server pid $($srv.Id)"; Start-Sleep 8
    $botLog = Join-Path $tmp "bot-$stamp.log"
    $bot = Start-Process -FilePath 'cmd.exe' -WorkingDirectory $repo -WindowStyle Hidden -PassThru -ArgumentList @('/c', 'godot.cmd', '--background', '--log', $botLog, '--',
        '--connect', "127.0.0.1:$Port", '--content', $Profile, '--bot', '--bot-idle', '--side', 'chaos', '--quit-after', '600', '--no-sound')
    Log "bot launcher pid $($bot.Id)"; Start-Sleep 10
    while ((FreeGb) -lt 6) { Log "wait mem $(FreeGb) (window)"; Start-Sleep 60 }
    $grab = Join-Path $tmp "grab-$stamp"; $wav = Join-Path $tmp "mix-$stamp.wav"; $clog = Join-Path $tmp "client-$stamp.log"
    Push-Location $repo
    & .\godot.cmd --windowed --log $clog --max-fps 60 -- --connect "127.0.0.1:$Port" --content $Profile --class $Class --side marines `
        --input-script $script --input-script-fps --input-script-ticks --grab-frames $grab --grab-fps 30 --record-mix $wav `
        --feel-trace (Join-Path $tmp "trace-$stamp.csv") --log-sprint-edges --quit-after 90 | Out-Null
    Pop-Location
    Log "client exit $LASTEXITCODE"
    $first = ((Get-Content $lock -ErrorAction SilentlyContinue | Select-Object -First 1) -split '\s+')[0]
    if ($first -eq "$PID") { Remove-Item $lock -Force }
    Log 'lock released'
    $mp4 = Join-Path $out "strafe-stop-baseline-$Profile-$stamp.mp4"
    & (Join-Path $notes 'capture-tools\mux.ps1') -Grab $grab -Wav $wav -Log $clog -Out $mp4 -Label 'baseline efb29f96'
    if (Test-Path $mp4) { Remove-Item $grab -Recurse -Force; Log "clip $mp4" }
} finally {
    $first = ((Get-Content $lock -ErrorAction SilentlyContinue | Select-Object -First 1) -split '\s+')[0]
    if ($first -eq "$PID") { Remove-Item $lock -Force -ErrorAction SilentlyContinue }
    if (Test-Path $queue) { Set-Content $queue (@(Get-Content $queue | Where-Object { $_ -notmatch '^3 transitions' })) }
    # own processes only, by PID: the bot's Godot children (found by our unique bot log path) and the server
    Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -like "*$botLog*" -and $_.Name -like 'Godot*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    foreach ($p in $pids) { Stop-Process -Id $p -Force -ErrorAction SilentlyContinue }
    Log 'cleaned up'
}

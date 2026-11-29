# DIAGNOSIS ONLY (diag/transitions-1129): prepared capture of the strafe-stop baseline (C3 in the lead's slot order). NOT RUN: the lead assigns the windowed slot,
# and D0's capture route (capture-route.md in the lead's notes folder) decides the recording command and the game audio; replace the $Record block with that route.
# Scenes: the --strafe-stop-sweep legs (relaxed, aim, ready; L-R-L and R-L-R; last segment 0.50 / 0.60 / 0.70 / 0.80 s, so the stop lands on either foot), with --feel-trace
# alongside so every clip frame has its trace row (engine frame, tick, both boots, pins, hips, hand).
# Usage (only when the lead hands over the slot): powershell -File capture-strafe-stop.ps1 -Port <server port> [-Class "sm - tactical"] [-Seconds 170]
param([Parameter(Mandatory)] [int]$Port, [string]$Class = "sm - tactical", [int]$Seconds = 170,
      [string]$Out = "E:\sm-reimpl\media\previews\player-feel-1129\transitions")
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$lock = Join-Path $env:LOCALAPPDATA 'sm-reimpl\windowed-slot.lock'
$tmp = Join-Path $env:LOCALAPPDATA 'sm-reimpl\tmp\transitions'
New-Item -ItemType Directory -Force $tmp, $Out | Out-Null
# Floors (worker rules): one windowed client at >= 6 GB commit free; fewer than 10 Godot game instances; one windowed machine-wide (the lock).
while (((Get-CimInstance Win32_OperatingSystem).FreeVirtualMemory / 1MB) -lt 6) { Start-Sleep 60 }
while (@(Get-Process Godot* -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -notlike '*_console' }).Count -ge 10) { Start-Sleep 30 }
while ($true) {
    try { $fs = [System.IO.File]::Open($lock, 'CreateNew', 'Write'); $w = New-Object System.IO.StreamWriter($fs); $w.WriteLine("$PID diag/transitions-1129 $((Get-Date).ToUniversalTime().ToString('o'))"); $w.Close(); break }
    catch { $first = ((Get-Content $lock -ErrorAction SilentlyContinue | Select-Object -First 1) -split '\s+')[0]
            if ($first -notmatch '^\d+$') { throw "lock holder '$first' is not a PID: treat it as live and ask the lead" }
            if (-not (Get-Process -Id ([int]$first) -ErrorAction SilentlyContinue)) { Remove-Item $lock -Force } else { Start-Sleep 30 } }
}
try {
    $stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
    $avi = Join-Path $tmp "strafe-stop-$stamp.avi"
    # $Record: replace with D0's route. Placeholder (no audio): Godot's movie writer at 30 fps.
    & (Join-Path $repo 'godot.cmd') --windowed --write-movie $avi --fixed-fps 30 --max-fps 30 -- --connect "127.0.0.1:$Port" --bot --bot-gait --strafe-stop-sweep `
        --class $Class --bot-human-camera --feel-trace (Join-Path $tmp "capture-$stamp.csv") --quit-after $Seconds
    $mp4 = Join-Path $Out "strafe-stop-baseline-$stamp.mp4"
    ffmpeg -y -i $avi -vf "scale=960:-2:out_range=tv,format=yuv420p" -pix_fmt yuv420p -c:v libx264 -crf 24 -movflags +faststart $mp4
    if (Test-Path $mp4) { Remove-Item $avi -Force }
} finally { Remove-Item $lock -Force -ErrorAction SilentlyContinue }

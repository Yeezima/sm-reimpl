#!/bin/sh
# DIAGNOSIS ONLY (diag/transitions-1129): the lead's follow-ups (a)-(e), headless, one Godot at a time, each start waiting for commit free >= 6 GB (60 s rechecks, logged).
cd "$(dirname "$0")/../.." || exit 1
B="$(cygpath -u "$LOCALAPPDATA")/sm-reimpl/tmp"; T="$(cygpath -w "$B/transitions")"
LOG=$B/transitions/batch2.log
wait_mem() {
  while :; do
    m=$(powershell -NoProfile -Command "[math]::Round((Get-CimInstance Win32_OperatingSystem).FreeVirtualMemory/1MB,2)")
    g=$(powershell -NoProfile -Command "@(Get-Process Godot* -ErrorAction SilentlyContinue | Where-Object { \$_.ProcessName -notlike '*_console' }).Count")
    if awk "BEGIN{exit !($m>=6.0 && $g<10)}"; then echo "$(date -u +%H:%M:%S) start ok mem $m godot $g" >> $LOG; return; fi
    echo "$(date -u +%H:%M:%S) wait mem $m godot $g" >> $LOG; sleep 60
  done
}
run() {  # name port class args...
  n=$1; p=$2; c=$3; shift 3
  wait_mem
  ./godot.cmd --log "$T\\$n.log" --max-fps 60 -- --connect 127.0.0.1:$p --bot --bot-gait --class "$c" --feel-trace "$T\\$n.csv" --quit-after 220 "$@"
  echo "$(date -u +%H:%M:%S) $n done" >> $LOG
}
run seq-assault-stick 27391 "sm - assault marine" --feel-seq assault-stick
run seq-reload 27391 "sm - tactical" --feel-seq reload
run ss-assault 27391 "sm - assault marine" --strafe-stop-sweep
run ss-devastator 27391 "sm - devastator" --strafe-stop-sweep
# (e) through the lag proxy: 75 + 75 ms, 10 ms uniform jitter
wait_mem
dotnet run $B/lagproxy/lagproxy.cs -- --listen 28691 --server 27391 --delay 75 --jitter 10 > $B/transitions/proxy.log 2>&1 &
PROXY=$!
sleep 15
run ss-tactical-lag 28691 "sm - tactical" --strafe-stop-sweep
echo "$(date -u +%H:%M:%S) proxy pid $PROXY" >> $LOG

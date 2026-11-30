<#
.SYNOPSIS
  lighting-1130 timing harness, shared helpers (test aid, never shipped). Dot-source it.
.DESCRIPTION
  Wait-Floor <GB> [-What text]      waits (60 s steps, logged) until commit free is at least <GB>.
  Wait-ForeignQuiet                 waits while another worker's quiet-window lock is live (%LOCALAPPDATA%\sm-reimpl\quiet-window.lock).
  Wait-GodotSlots <n>               waits until <n> more Godot game instances fit under the machine cap of 10.
  Enter-QuietWindow -Who <name> -Minutes <m> / Exit-QuietWindow     takes / releases the quiet-window lock (this shell's PID; never for builds).
  Wait-Idle [-Own <pids>]           the quiet rule: total CPU under 15 % for 60 s and no foreign Godot, dotnet build or testhost; returns the log lines.
  Enter-WindowedSlot / Exit-WindowedSlot                             the one windowed client's lock (windowed-slot.lock; "<pid> <who> <utc>").
  Stop-Own <pid>                    stops one process tree this run started, by PID.
#>
$script:SmRoot = Join-Path $env:LOCALAPPDATA 'sm-reimpl'
$script:QuietLock = Join-Path $script:SmRoot 'quiet-window.lock'
$script:SlotLock = Join-Path $script:SmRoot 'windowed-slot.lock'
$script:QuietStamp = Join-Path $script:SmRoot 'tmp\lighting-1130\quiet-last-release.txt'
# The lead's slot-queue.txt comes from the environment (SM_SLOT_QUEUE) and is read there every time. It is deliberately NOT kept in a script
# variable: a caller's -SlotQueue parameter is the same variable as $script:SlotQueue, and dot-sourcing this file emptied it (2026-11-30, 20:05 to
# 21:37 UTC: no queue line was written by the batch driver and a queued capture was not seen by a diagnosis batch).

function Get-CommitFreeGB { [math]::Round((Get-CimInstance Win32_OperatingSystem).FreeVirtualMemory / 1MB, 1) }
function Get-GodotGames { @(Get-Process Godot*, sm-reimpl* -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -notlike '*console*' }) }
function Write-Run([string]$text) { $line = "$((Get-Date).ToUniversalTime().ToString('HH:mm:ss'))Z $text"; Write-Host $line; if ($script:RunLog) { for ($try = 0; $try -lt 20; $try++) { try { Add-Content -LiteralPath $script:RunLog -Value $line -ErrorAction Stop; break } catch { Start-Sleep -Milliseconds 150 } } } }   # a reader may hold the log for a moment (2026-11-30, 07:19 UTC: one failed append ended a hold after its first run): retried, never fatal

function Test-LockLive([string]$file) {
    if (-not (Test-Path -LiteralPath $file)) { return $false }
    $first = ((Get-Content -LiteralPath $file -ErrorAction SilentlyContinue | Select-Object -First 1) -split '\s+')[0]
    if ($first -notmatch '^\d+$') { return $true }   # unreadable: live (never deleted here)
    if ([int]$first -eq $PID) { return $false }      # this shell's own
    return [bool](Get-Process -Id ([int]$first) -ErrorAction SilentlyContinue)
}

function Wait-Floor([double]$GB, [string]$What = 'start') {
    while ((Get-CommitFreeGB) -lt $GB) { Write-Run "memory floor: commit free $(Get-CommitFreeGB) GB under $GB GB before $What; waiting 60 s"; Start-Sleep -Seconds 60 }
}
# The floor again right before a start that happens under the quiet window: bounded, so a full machine never keeps the window held without a run.
function Wait-FloorLocked([double]$GB, [string]$What = 'start', [int]$Minutes = 3) {
    $n = 0
    while ((Get-CommitFreeGB) -lt $GB) {
        if ($n -ge $Minutes) { throw "memory floor: commit free $(Get-CommitFreeGB) GB stayed under $GB GB for $Minutes min before $What; stopping (the locks are released)" }
        Write-Run "memory floor: commit free $(Get-CommitFreeGB) GB under $GB GB before $What; waiting 60 s (at most $Minutes min here)"; Start-Sleep -Seconds 60; $n++
    }
}
function Wait-ForeignQuiet([string]$What = 'start') {
    while (Test-LockLive $script:QuietLock) { Write-Run "another worker's quiet window is live before $What; waiting 60 s"; Start-Sleep -Seconds 60 }
}
function Wait-GodotSlots([int]$Need) {
    while (((Get-GodotGames).Count + $Need) -gt 10) { Write-Run "Godot cap: $((Get-GodotGames).Count) running, $Need wanted; waiting 30 s"; Start-Sleep -Seconds 30 }
}

function Test-HigherQueued {
    $file = $env:SM_SLOT_QUEUE
    if (-not $file -or -not (Test-Path -LiteralPath $file)) { return $false }
    # Lead ruling 2026-11-30 (22:55 UTC): a queued line that has stood for more than 10 minutes while the windowed slot is free is "not ready" and
    # does not hold back a non-deciding run (one run, then the queue is read again). Each line passed this way is logged.
    $slotFree = -not (Test-LockLive $script:SlotLock)
    $ready = @(Get-Content -LiteralPath $file -ErrorAction SilentlyContinue | Where-Object { $_ -match '^\s*([1-4])\s' } | Where-Object {
        $stale = $false
        if ($slotFree -and $_ -match '(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)') {
            try { $stale = ((Get-Date).ToUniversalTime() - [datetime]::ParseExact($Matches[1], 's', [Globalization.CultureInfo]::InvariantCulture)).TotalMinutes -gt 10 } catch { }
        }
        if ($stale -and $script:PassedLine -ne $_) { $script:PassedLine = $_; Write-Run "slot queue: passing a line that has stood over 10 min with the slot free (lead ruling): $_" }
        -not $stale
    })
    [bool]$ready
}
# This batch's own line in the slot queue ("5 lighting waiting <utc>"). A removal rewrites the file only when the read succeeded and the line is
# really in it, so a failed read can never wipe another worker's line.
function Add-QueueLine {
    $file = $env:SM_SLOT_QUEUE
    if ($file -and (Test-Path -LiteralPath $file)) { Add-Content -LiteralPath $file -Value ("5 lighting waiting " + (Get-Date).ToUniversalTime().ToString('s') + 'Z') }
}
function Remove-QueueLine {
    $file = $env:SM_SLOT_QUEUE
    if (-not $file -or -not (Test-Path -LiteralPath $file)) { return }
    try {
        $lines = @(Get-Content -LiteralPath $file -ErrorAction Stop)
        if (-not ($lines | Where-Object { $_ -match '^5 lighting ' })) { return }
        Set-Content -LiteralPath $file -Value @($lines | Where-Object { $_ -notmatch '^5 lighting ' }) -ErrorAction Stop
    } catch { Write-Host "slot queue: this batch's line could not be removed ($($_.Exception.Message)); remove the '5 lighting ...' line by hand" }
}

function Enter-QuietWindow([string]$Who, [int]$Minutes = 45, [int]$PreWaitMinutes = 10, [switch]$Gating, [int]$CaptureWaitMinutes = 40) {
    Wait-ForeignQuiet 'taking the quiet window'
    # Never take the quiet window on top of somebody's windowed capture (2026-11-30, 19:03 UTC: a priority-1 QA capture held the windowed slot and was
    # queued above this batch; taking the lock then would have stopped its next step while this run could not have had the slot either). While another
    # worker holds the windowed slot this waits UNLOCKED, with no override on a timer. A diagnosis run (not -Gating) also yields to any queued
    # higher-priority capture (lines 1-4 of the slot queue); a gating timing run goes before a capture that is only queued (the lead's rule: for captures
    # that are timing runs the quiet window comes first). After -CaptureWaitMinutes it gives up with an error instead of barging in: tell the lead.
    $capDeadline = (Get-Date).AddMinutes($CaptureWaitMinutes); $capSaid = $null
    while ((Test-LockLive $script:SlotLock) -or ((-not $Gating) -and (Test-HigherQueued))) {
        if ((Get-Date) -gt $capDeadline) { throw "a windowed capture (slot held or a higher-priority line queued) kept this $(if ($Gating) { 'gating' } else { 'diagnosis' }) run waiting for $CaptureWaitMinutes minutes; nothing was locked or started" }
        if (-not $capSaid -or ((Get-Date) - $capSaid).TotalMinutes -ge 5) {
            $holder = (Get-Content -LiteralPath $script:SlotLock -ErrorAction SilentlyContinue | Select-Object -First 1)
            Write-Run "before the quiet window: yielding to a windowed capture (slot: $(if ($holder) { $holder } else { 'free' }); higher-priority queued: $(Test-HigherQueued)); waiting unlocked"
            $capSaid = Get-Date
        }
        Start-Sleep -Seconds 10
    }
    # Courtesy pre-wait WITHOUT the lock (first hold of 2026-11-30: six minutes of the lock went on waiting for another worker's bot that was already
    # running and always going to finish; everyone else was blocked for nothing). While a foreign Godot, build, test host or ffmpeg runs, wait for it
    # here, unlocked, for at most -PreWaitMinutes; then take the lock either way, so no NEW heavy work starts (the rule's purpose) and the idle check follows.
    # heavy-runs.md (lead 43, 2026-11-30, 06:45 UTC), rules 2 and 6. (2) At least SM_QUIET_GAP_MIN (15) minutes between the end of one hold of this
    # worker (a hold without a run counts) and the start of the next. (6) The timing holds come LAST: while another worker's heavy process runs, a
    # full test run holds full-test.lock, or another worker's line stands in the slot queue, this waits unlocked; it no longer takes the lock "either
    # way" when -PreWaitMinutes are over. After SM_QUIET_MAX_WAIT_MIN (240) minutes of that it stops with an error (nothing locked): the machine stays busy.
    $gapMin = 15; if ($env:SM_QUIET_GAP_MIN -match '^\d+$') { $gapMin = [int]$env:SM_QUIET_GAP_MIN }
    $maxWait = 240; if ($env:SM_QUIET_MAX_WAIT_MIN -match '^\d+$') { $maxWait = [int]$env:SM_QUIET_MAX_WAIT_MIN }
    $deadline = (Get-Date).AddMinutes($maxWait); $said = $null; $gapSaid = $false
    while ($true) {
        $why = @()
        $last = Get-LastQuietRelease
        if ($last) { $left = $gapMin * 60 - ((Get-Date).ToUniversalTime() - $last).TotalSeconds; if ($left -gt 0) { $why += "the $gapMin min gap after this worker's last hold (released $($last.ToString('HH:mm:ss'))Z; $([int]$left) s more)" } }
        $heavy = @(Get-Process Godot*, sm-reimpl*, testhost*, MSBuild*, ffmpeg* -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -notlike '*console*' })   # the C# compiler server lingers idle for minutes after a build: it is not waited for (an active build shows as MSBuild and in the CPU check)
        if ($heavy.Count -gt 0) { $why += "$($heavy.Count) foreign heavy process(es) ($(($heavy | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ','))" }
        if (Test-LockLive (Join-Path $script:SmRoot 'full-test.lock')) { $why += "a full test run (full-test.lock: $((Get-Content -LiteralPath (Join-Path $script:SmRoot 'full-test.lock') -ErrorAction SilentlyContinue | Select-Object -First 1)))" }
        if (Test-LockLive $script:SlotLock) { $why += 'the windowed slot is held' }
        $others = @(Get-ForeignQueueLines)
        if ($others.Count -gt 0) { $why += "queued: $($others -join ' / ')" }
        if ($why.Count -eq 0) { break }
        if ((Get-Date) -gt $deadline) { throw "the machine stayed busy for $maxWait minutes before the quiet window ($($why -join '; ')); nothing was locked or started" }
        if (-not $said -or ((Get-Date) - $said).TotalMinutes -ge 10) { Write-Run "before the quiet window (timing holds go last): waiting unlocked for $($why -join '; ')"; $said = Get-Date }
        Start-Sleep -Seconds 10
    }
    Wait-ForeignQuiet 'taking the quiet window'
    # A quiet-window lock that is somebody else's and whose process is gone is STALE: the rule is to leave it alone and tell the lead. It is not
    # overwritten here (taking it over would also delete it on release); the run stops with nothing locked or started.
    if (Test-Path -LiteralPath $script:QuietLock) {
        $first = ((Get-Content -LiteralPath $script:QuietLock -ErrorAction SilentlyContinue | Select-Object -First 1) -split '\s+')[0]
        if ("$first" -ne "$PID") { throw "a stale quiet-window lock is present (first token '$first', its process is not running): left alone as the rule says; tell the lead. Nothing was locked or started." }
    }
    $now = (Get-Date).ToUniversalTime()
    # The lock's line is "<pid> <agent-or-branch> <utc-start> <utc-until>": four tokens, so the name carries no blank.
    $from = $now.ToString('s') + 'Z'; $until = $now.AddMinutes($Minutes).ToString('s') + 'Z'; $tag = ($Who -replace '\s+', '_')
    Set-Content -LiteralPath $script:QuietLock -Value "$PID $tag $from $until"
    Write-Run "quiet window taken by $PID ($Who) until $($now.AddMinutes($Minutes).ToString('HH:mm'))Z"
}
function Exit-QuietWindow {
    if ((Test-Path -LiteralPath $script:QuietLock) -and (((Get-Content -LiteralPath $script:QuietLock | Select-Object -First 1) -split '\s+')[0] -eq "$PID")) {
        Remove-Item -LiteralPath $script:QuietLock -Force; Write-Run 'quiet window released'
        # The time of this worker's last release, for the gap rule (heavy-runs.md rule 2); every release counts, a hold without a run too.
        try { Set-Content -LiteralPath $script:QuietStamp -Value ((Get-Date).ToUniversalTime().ToString('s') + 'Z') } catch { }
    }
}
function Get-LastQuietRelease {
    if (-not (Test-Path -LiteralPath $script:QuietStamp)) { return $null }
    try { return [datetime]::Parse((Get-Content -LiteralPath $script:QuietStamp -Raw).Trim(), [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AdjustToUniversal) } catch { return $null }
}
# Other workers' lines in the slot queue (any priority; not this batch's "5 lighting"). A line that has stood for over 45 minutes is not counted (logged once).
function Get-ForeignQueueLines {
    $file = $env:SM_SLOT_QUEUE
    if (-not $file -or -not (Test-Path -LiteralPath $file)) { return @() }
    @(Get-Content -LiteralPath $file -ErrorAction SilentlyContinue | Where-Object { $_.Trim() -and $_ -notmatch '^5 lighting ' } | Where-Object {
        $old = $false
        if ($_ -match '(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)') { try { $old = ((Get-Date).ToUniversalTime() - [datetime]::ParseExact($Matches[1], 's', [Globalization.CultureInfo]::InvariantCulture)).TotalMinutes -gt 45 } catch { } }
        if ($old -and $script:PassedOld -ne $_) { $script:PassedOld = $_; Write-Run "slot queue: not counting a line that has stood over 45 min: $_" }
        -not $old
    })
}

function Get-Foreign([int[]]$Own) {
    $tree = [Collections.Generic.HashSet[int]]::new()
    foreach ($o in $Own) { foreach ($t in [SmTools.QuietLaunch]::Tree($o)) { $null = $tree.Add($t) } }
    @(Get-Process Godot*, sm-reimpl*, testhost*, MSBuild*, VBCSCompiler*, ffmpeg*, SmServer* -ErrorAction SilentlyContinue | Where-Object { -not $tree.Contains($_.Id) })
}
function Wait-Idle([int[]]$Own = @(), [int]$Seconds = 60, [int]$MaxWaitMinutes = 60) {
    $deadline = (Get-Date).AddMinutes($MaxWaitMinutes); $waited = 0
    while ($true) {
        $samples = @(); $ok = $true
        for ($i = 0; $i -lt ($Seconds / 5); $i++) {
            $c = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average
            $samples += $c
            Start-Sleep -Seconds 5
        }
        $mean = [math]::Round(($samples | Measure-Object -Average).Average, 1); $max = ($samples | Measure-Object -Maximum).Maximum
        $foreign = Get-Foreign $Own
        $heavy = @($foreign | Where-Object { $_.ProcessName -match 'Godot|sm-reimpl|testhost|MSBuild|ffmpeg' })
        if ($mean -ge 15 -or $heavy.Count -gt 0) { $ok = $false }
        Write-Run ("idle check: cpu mean {0} % max {1} % over {2} s; foreign heavy: {3}; foreign servers: {4}; commit free {5} GB => {6}" -f $mean, $max, $Seconds, ($(if ($heavy) { ($heavy | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ',' } else { 'none' })), (@($foreign | Where-Object { $_.ProcessName -match 'SmServer' }).Count), (Get-CommitFreeGB), $(if ($ok) { 'QUIET' } else { 'not quiet' }))
        if ($ok) { return $waited }
        if ((Get-Date) -gt $deadline) { throw "the machine did not go quiet in $MaxWaitMinutes minutes" }
        $waited += $Seconds
    }
}

# When this shell holds the quiet window: the time it took it (from the lock's own line); else $null.
function Get-MyQuietStart {
    if (-not (Test-Path -LiteralPath $script:QuietLock)) { return $null }
    $tok = (Get-Content -LiteralPath $script:QuietLock -ErrorAction SilentlyContinue | Select-Object -First 1) -split '\s+'
    if ($tok[0] -ne "$PID") { return $null }
    try { return [datetime]::Parse($tok[2]).ToLocalTime() } catch { return (Get-Date) }
}

# The quiet window AND an idle machine, without sitting on the lock. If the machine is not idle within -LockedWaitMinutes of the lock (a long run
# of another worker that started before it: 2026-11-30, 21:50 UTC, nine minutes of lock went on a bot with twenty minutes still to run), the
# window is given back, the foreign processes are waited for UNLOCKED (up to 30 minutes), and it is taken again. After -Tries the machine "stays
# busy": an error, for the lead. Returns the seconds waited under the lock for the idle check that passed.
function Enter-QuietAndIdle([string]$Who, [switch]$Gating, [int[]]$Own = @(), [int]$LockedWaitMinutes = 4, [int]$Tries = 4) {
    for ($try = 1; $try -le $Tries; $try++) {
        if (-not (Get-MyQuietStart)) {
            # SM_QUIET_PREWAIT_MIN: the first try's unlocked wait in minutes, so the lock can be timed to just before a known long run of another worker ends.
            $pre = 10; if ($env:SM_QUIET_PREWAIT_MIN -match '^\d+$') { $pre = [int]$env:SM_QUIET_PREWAIT_MIN }; if ($try -gt 1) { $pre = 30 }
            Enter-QuietWindow $Who 45 -Gating:$Gating -PreWaitMinutes $pre
        }
        try { return (Wait-Idle -Own $Own -Seconds 60 -MaxWaitMinutes $LockedWaitMinutes) }
        catch {
            Write-Run "not idle $LockedWaitMinutes min after the lock: giving the quiet window back and waiting unlocked for the foreign processes (try $try of $Tries)"
            Exit-QuietWindow
        }
    }
    throw "the machine stayed busy: no idle minute within $LockedWaitMinutes minutes of the lock in $Tries tries; nothing is locked"
}

function Enter-WindowedSlot([string]$Who, [switch]$Gating) {
    while ($true) {
        # A higher-priority capture waiting in the slot queue (lines 1-4; this batch is 5) goes first, except before a gating timing run that already
        # holds the quiet window (the lead: for captures that are timing runs the quiet window comes first; the queued worker is waiting on that lock).
        # A slot somebody HOLDS is always waited for.
        $queued = (-not $Gating) -and (Test-HigherQueued)
        if (-not $queued -and -not (Test-LockLive $script:SlotLock)) {
            try {
                $fs = [IO.File]::Open($script:SlotLock, 'CreateNew', 'Write', 'Read')
                $stamp = (Get-Date).ToUniversalTime().ToString('s') + 'Z'; $tag = ($Who -replace '\s+', '_')   # "<pid> <agent-or-branch> <utc-time>": three tokens
                $bytes = [Text.Encoding]::ASCII.GetBytes("$PID $tag $stamp")
                $fs.Write($bytes, 0, $bytes.Length); $fs.Dispose()
                Write-Run "windowed slot taken ($Who)"; return
            } catch {
                # A stale lock (its owner is gone): the rules allow removing it; a live one is waited for.
                if (-not (Test-LockLive $script:SlotLock) -and (Test-Path -LiteralPath $script:SlotLock)) {
                    $first = ((Get-Content -LiteralPath $script:SlotLock | Select-Object -First 1) -split '\s+')[0]
                    if ($first -match '^\d+$') { Write-Run "windowed slot: stale lock of pid $first removed"; Remove-Item -LiteralPath $script:SlotLock -Force; continue }
                }
            }
        }
        Write-Run "windowed slot busy$(if ($queued) { ' (a higher-priority capture is queued)' }); waiting 30 s"; Start-Sleep -Seconds 30
    }
}
function Exit-WindowedSlot {
    if ((Test-Path -LiteralPath $script:SlotLock) -and (((Get-Content -LiteralPath $script:SlotLock | Select-Object -First 1) -split '\s+')[0] -eq "$PID")) { Remove-Item -LiteralPath $script:SlotLock -Force; Write-Run 'windowed slot released' }
}

function Stop-Own([int]$Id) { if ($Id -gt 0 -and (Get-Process -Id $Id -ErrorAction SilentlyContinue)) { & taskkill.exe /PID $Id /T /F 2>$null | Out-Null } }

function Get-FreeUdpPort([int]$From = 27910, [int]$To = 27990) {
    foreach ($try in $From..$To) {
        try { $l = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, $try)); $l.Close(); return $try } catch { }
    }
    throw "no free UDP port in $From..$To"
}

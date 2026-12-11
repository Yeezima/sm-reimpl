<#
.SYNOPSIS
  Guards for heavy runs on the shared PC (audit-scripts-1211): the Godot cap, the windowed slot, full-test.lock and the PC line, in code
  instead of only in the workers' rules. Dot-source it (quiet-launch.ps1 does, so godot.cmd, bots.cmd, movie.cmd and release.cmd get it).
  Test aid and release tooling; not shipped in the game.
.DESCRIPTION
  Lock files live in %LOCALAPPDATA%\sm-reimpl (SM_PC_LINE_ROOT overrides it, as for pc_line.py, so tests use a temporary folder). Every lock
  is one line "<pid> <who> <utc>" whose first token is a live process: the same rule as pc_line.py's lock_live (a PID whose process was
  created more than 5 s after the utc stamp is a reused PID, so the lock is stale). A lock is taken atomically: inside the named mutex
  Local\sm-reimpl-locks the file is created with CreateNew; a stale lock (dead PID) is replaced.

  Get-GodotCount / Assert-GodotCap [-Adding n]
    Godot instances machine-wide: processes named Godot_*.exe, sm-reimpl.exe or sm-reimpl.console.exe whose parent is not one of them (the
    console wrapper and its real Godot child count once). The cap is 10 (owner, 2026-11-25); SM_GODOT_CAP may lower it (tests), never raise it.
    The owner's own flows (ship.cmd and its -Playtest; release.ps1 sets SM_GODOT_OWNER_FLOW=1 for them) may pass the cap with a warning up to
    18 Godot instances in all, then are refused like any other start (owner decision 2026-12-11, ship-godot-headroom). The windowed limit is unchanged. Workers never set SM_GODOT_OWNER_FLOW. Godot started indirectly (a server's dev bots,
    a cmd.exe wrapper, client.cmd's import) is counted but not gated: the cap is a memory seatbelt, not a sandbox.
  Enter-WindowedSlot / Set-WindowedSlotPid / Exit-WindowedSlot
    windowed-slot.lock: one windowed (rendering) Godot client machine-wide. The lock names its owner: "<godot pid> quiet-launch:<owner> <utc>",
    <owner> = SM_AGENT_ID, else the checkout folder's name (Get-SmRunOwner). A lock whose Godot has ended is replaced by the next windowed start. A lock already held by this process or one of its parents (a worker
    that took the lock by hand and then runs godot.cmd --windowed), or by the PID in SM_WINDOWED_SLOT_HELD, counts as this run's own.
  Test-InsidePcLineJob / Get-PcLineBusy / Enter-FullTestLock / Exit-SmLock
    full-test.lock and the PC line (agent-coordination operations/pc-line): a full test run outside the line waits, with a time limit, while the
    line runs a full test, a timing run or two jobs, or the quiet window is on. Inside a pc_line job (one of this process's parents owns a
    running slot) it does not wait for the line.
#>

if (-not ('SmTools.RunGuards' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SmTools {
public sealed class ProcEntry { public int Pid; public int Parent; public string Exe; }
public static class RunGuards {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct PE32 {
        public int dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public int th32ModuleID, cntThreads, th32ParentProcessID, pcPriClassBase, dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile; }
    [StructLayout(LayoutKind.Sequential)] struct FILETIME { public uint Low, High; }
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint f, int p);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr s, ref PE32 e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr s, ref PE32 e);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out FILETIME c, out FILETIME e, out FILETIME k, out FILETIME u);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    /// <summary>Every process: id, parent id, executable file name.</summary>
    public static List<ProcEntry> All() {
        var list = new List<ProcEntry>();
        IntPtr s = CreateToolhelp32Snapshot(2, 0);
        if (s == (IntPtr)(-1)) return list;
        try {
            var e = new PE32 { dwSize = Marshal.SizeOf(typeof(PE32)) };
            if (Process32FirstW(s, ref e)) do { list.Add(new ProcEntry { Pid = e.th32ProcessID, Parent = e.th32ParentProcessID, Exe = e.szExeFile }); } while (Process32NextW(s, ref e));
        } finally { CloseHandle(s); }
        return list;
    }
    /// <summary>The creation time (FILETIME, as pc_line.py's proc_start) of a running process; 0 when it is not running; -1 when it runs
    /// but cannot be queried (counts as live).</summary>
    public static long Start(int pid) {
        if (pid <= 0) return 0;
        IntPtr h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5 ? -1 : 0;   // access denied: a live process we may not open
        try {
            uint code;
            if (!GetExitCodeProcess(h, out code) || code != 259) return 0;      // STILL_ACTIVE
            FILETIME c, x, k, u;
            if (!GetProcessTimes(h, out c, out x, out k, out u)) return -1;
            return ((long)c.High << 32) | c.Low;
        } finally { CloseHandle(h); }
    }
}
}
'@
}

function Get-SmLockRoot {
    if ($env:SM_PC_LINE_ROOT) { return $env:SM_PC_LINE_ROOT }
    return (Join-Path $env:LOCALAPPDATA 'sm-reimpl')
}

function Get-SmUtcStamp { [DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture) }

# The named mutex around every check-and-take of a lock (and around count-and-start of a Godot): reentrant on the same thread.
function Enter-SmMutex {
    $m = New-Object Threading.Mutex($false, 'Local\sm-reimpl-locks')
    $got = $false
    try { $got = $m.WaitOne(30000) } catch [Threading.AbandonedMutexException] { $got = $true }   # an owner that died while holding it: ours now
    if (-not $got) { $m.Dispose(); throw 'Local\sm-reimpl-locks was held for more than 30 s by another script; nothing was started or taken. Try again.' }
    return $m
}
function Exit-SmMutex($Mutex) {
    if (-not $Mutex) { return }
    try { $Mutex.ReleaseMutex() } catch { }
    $Mutex.Dispose()
}

# A lock file's fields, or $null when it is missing or empty.
function Read-SmLock([string]$Path) {
    try {
        if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
        $text = ([IO.File]::ReadAllText($Path)).Trim([char]0xFEFF, ' ', "`r", "`n", "`t")
    } catch { return [pscustomobject]@{ Pid = -1; Who = '?'; Utc = $null; Text = '(unreadable)' } }
    if (-not $text) { return $null }
    $f = @($text -split '\s+')
    $id = 0; [void][int]::TryParse($f[0], [ref]$id)
    $utc = $null
    if ($f.Count -ge 3 -and $f[2].Length -ge 19) {
        $t = [DateTime]::MinValue
        if ([DateTime]::TryParseExact($f[2].Substring(0, 19), "yyyy-MM-dd'T'HH:mm:ss", [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal, [ref]$t)) { $utc = $t }
    }
    return [pscustomobject]@{ Pid = $id; Who = $(if ($f.Count -ge 2) { $f[1] } else { '' }); Utc = $utc; Text = $text }
}

# pc_line.py's lock_live: the first token is a live PID, and that process was not created more than 5 s after the lock's utc stamp.
function Test-SmLockLive($Lock) {
    if (-not $Lock) { return $false }
    if ($Lock.Pid -eq -1) { return $true }                 # unreadable: treat as held
    $st = [SmTools.RunGuards]::Start($Lock.Pid)
    if ($st -eq 0) { return $false }
    if ($st -gt 0 -and $Lock.Utc) {
        $created = [DateTime]::FromFileTimeUtc($st)
        if ($created -gt $Lock.Utc.AddSeconds(5)) { return $false }
    }
    return $true
}

# This process and its parents (ids), nearest first.
function Get-SmAncestors {
    $byPid = @{}
    foreach ($p in [SmTools.RunGuards]::All()) { $byPid[$p.Pid] = $p }
    $chain = New-Object Collections.Generic.List[int]
    $id = $PID
    while ($id -gt 0 -and -not $chain.Contains($id) -and $chain.Count -lt 64) {
        $chain.Add($id)
        if (-not $byPid.ContainsKey($id)) { break }
        $id = $byPid[$id].Parent
    }
    return , $chain.ToArray()
}

# A lock this run may treat as its own: held by this process or a parent, or by the PID named in the environment variable $HeldEnv.
function Test-SmLockOurs($Lock, [string]$HeldEnv = '') {
    if (-not $Lock -or $Lock.Pid -le 0) { return $false }
    if ($HeldEnv) { $v = [Environment]::GetEnvironmentVariable($HeldEnv); if ($v -and $v.Trim() -eq [string]$Lock.Pid) { return $true } }
    return ((Get-SmAncestors) -contains $Lock.Pid)
}

<#
  Enter-SmLock -Path <file> -Who <label> [-HeldEnv <variable>] [-Quiet]
  Takes the lock for this process: returns @{ Path; Taken = $true } (this run created it and must Exit-SmLock it) or @{ Path; Taken = $false }
  (already held by this process, a parent or the PID in $HeldEnv: used as is, never removed by this run); $null when another live process holds
  it ($script:SmLockHolder then names the holder). A stale lock (its PID has exited) is replaced, with a warning unless -Quiet.
  -OwnOnly: only a lock naming this very process counts as its own (not a parent's).
#>
function Enter-SmLock {
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Who, [string]$HeldEnv = '', [switch]$Quiet, [int]$OwnerPid = $PID, [switch]$OwnOnly)
    $script:SmLockHolder = $null
    $dir = Split-Path -Parent $Path
    if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $m = Enter-SmMutex
    try {
        for ($try = 0; $try -lt 3; $try++) {
            $cur = Read-SmLock $Path
            if ($cur) {
                if (Test-SmLockLive $cur) {
                    if ($(if ($OwnOnly) { $cur.Pid -eq $PID } else { Test-SmLockOurs $cur $HeldEnv })) { return [pscustomobject]@{ Path = $Path; Taken = [bool]$OwnOnly; Text = $cur.Text } }   # -OwnOnly: this process's own leftover lock, removed at its end
                    $script:SmLockHolder = $cur.Text
                    return $null
                }
                if (-not $Quiet) { Write-Warning "replacing the stale $(Split-Path -Leaf $Path) (its process has exited): '$($cur.Text)'" }
                Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
            }
            $text = "$OwnerPid $($Who -replace '\s', '_') $(Get-SmUtcStamp)"
            try {
                $fs = [IO.File]::Open($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
                try { $b = [Text.Encoding]::ASCII.GetBytes($text + "`n"); $fs.Write($b, 0, $b.Length) } finally { $fs.Dispose() }
                return [pscustomobject]@{ Path = $Path; Taken = $true; Text = $text }
            } catch [IO.IOException] { continue }   # created by someone outside the mutex between the read and the create: read it again
        }
        $script:SmLockHolder = (Read-SmLock $Path).Text
        return $null
    } finally { Exit-SmMutex $m }
}

# Rewrites a lock this run took so it names another process (the Godot client it started), e.g. so the lock lives exactly as long as the client.
function Set-SmLockPid($Handle, [int]$OwnerPid, [string]$Who) {
    if (-not $Handle -or -not $Handle.Taken) { return }
    $text = "$OwnerPid $($Who -replace '\s', '_') $(Get-SmUtcStamp)"
    $m = Enter-SmMutex
    try { [IO.File]::WriteAllText($Handle.Path, $text + "`n", [Text.Encoding]::ASCII); $Handle.Text = $text } finally { Exit-SmMutex $m }
}

# Removes a lock this run took, only while it still holds this run's line (never someone else's).
function Exit-SmLock($Handle) {
    if (-not $Handle -or -not $Handle.Taken) { return }
    $m = Enter-SmMutex
    try {
        $cur = Read-SmLock $Handle.Path
        if ($cur -and $cur.Text -eq $Handle.Text) { Remove-Item -LiteralPath $Handle.Path -Force -ErrorAction SilentlyContinue }
        $Handle.Taken = $false
    } finally { Exit-SmMutex $m }
}

# ---- the Godot cap ------------------------------------------------------------------------------------------------------
$script:GodotExePattern = '^(godot_.*|sm-reimpl|sm-reimpl\.console)\.exe$'

function Test-GodotExe([string]$Path) { return ([IO.Path]::GetFileName($Path) -match $script:GodotExePattern) }

$script:GodotOwnerFlowMax = 18                                  # owner, 2026-12-11 (decisions/2026-12-11-ship-godot-headroom.md): the ship's headroom
function Get-GodotCap {
    $cap = 10                                                   # owner, 2026-11-25: 10 Godot machine-wide, 1 of them windowed
    $v = 0
    if ($env:SM_GODOT_CAP -and [int]::TryParse($env:SM_GODOT_CAP, [ref]$v) -and $v -ge 1 -and $v -lt $cap) { $cap = $v }   # tests may lower it, never raise it
    return $cap
}

# Godot instances running now: a Godot process whose parent is not a Godot process (the console wrapper and its real Godot child are one).
function Get-GodotInstances {
    $all = [SmTools.RunGuards]::All()
    $godot = @{}
    foreach ($p in $all) { if ($p.Exe -match $script:GodotExePattern) { $godot[$p.Pid] = $p } }
    return @($godot.Values | Where-Object { -not $godot.ContainsKey($_.Parent) })
}
function Get-GodotCount { return @(Get-GodotInstances).Count }

function Assert-GodotCap {
    param([int]$Adding = 1, [int]$Max = (Get-GodotCap), [int]$Current = -1)
    if ($Current -lt 0) { $Current = Get-GodotCount }
    if ($Current + $Adding -gt $Max) {
        if ($env:SM_GODOT_OWNER_FLOW -eq '1' -and $Current + $Adding -le $script:GodotOwnerFlowMax) {
            Write-Warning "Godot cap: $Current Godot instance(s) already run and $Adding more pass the limit of $Max; starting anyway (an owner flow: ship.cmd / -Playtest, up to $script:GodotOwnerFlowMax)."
            return
        }
        if ($env:SM_GODOT_OWNER_FLOW -eq '1') { throw "Godot cap: $Current Godot instance(s) already run on this PC and $Adding more would pass even the owner flow's limit of $script:GodotOwnerFlowMax (owner, 2026-12-11). Nothing was started; wait for other runs to end." }
        throw "Godot cap: $Current Godot instance(s) already run on this PC and $Adding more would pass the limit of $Max (owner, 2026-11-25). Nothing was started; wait for other runs to end (or stop your own)."
    }
}

# ---- the windowed slot --------------------------------------------------------------------------------------------------
function Get-WindowedSlotPath { Join-Path (Get-SmLockRoot) 'windowed-slot.lock' }

# Takes windowed-slot.lock for a windowed Godot start (see Enter-SmLock). Throws when another live process holds it.
function Enter-WindowedSlot([string]$Who = 'windowed-godot') {
    $h = Enter-SmLock -Path (Get-WindowedSlotPath) -Who $Who -HeldEnv 'SM_WINDOWED_SLOT_HELD'
    if (-not $h) {
        throw "The windowed slot is in use (windowed-slot.lock: '$script:SmLockHolder'): only one windowed Godot client runs on this PC at a time. Nothing was started; run headless, or wait for it to end."
    }
    return $h
}
# Who a lock belongs to: SM_AGENT_ID (an agent or batch id), else the checkout folder's name (a worktree is named after its task; the main
# checkout's name means the owner or the lead). No whitespace (the lock's fields are space separated).
function Get-SmRunOwner {
    $o = if ($env:SM_AGENT_ID) { $env:SM_AGENT_ID } else { Split-Path -Leaf (Split-Path -Parent $PSScriptRoot) }
    $o = ($o -replace '[^\w.-]', '_')
    if (-not $o) { $o = 'unknown' }
    return $o
}
function Set-WindowedSlotPid($Handle, [int]$GodotPid) { Set-SmLockPid $Handle $GodotPid ('quiet-launch:' + (Get-SmRunOwner)) }
function Exit-WindowedSlot($Handle) { Exit-SmLock $Handle }

# ---- full-test.lock and the PC line -------------------------------------------------------------------------------------
function Get-PcLineSlots {
    $line = Join-Path (Get-SmLockRoot) 'pc-line'
    $out = @()
    foreach ($n in 'run.json', 'run-2.json') {
        $f = Join-Path $line $n
        if (-not (Test-Path -LiteralPath $f -PathType Leaf)) { continue }
        try { $j = [IO.File]::ReadAllText($f) | ConvertFrom-Json } catch { continue }
        if (-not $j -or -not $j.ownerPid) { continue }
        $st = [SmTools.RunGuards]::Start([int]$j.ownerPid)
        if ($st -eq 0) { continue }                               # its waiter has exited: stale (the next pc_line waiter frees it)
        if ($st -gt 0 -and $null -ne $j.ownerStart -and [int64]$j.ownerStart -ne $st) { continue }   # a reused PID
        $out += $j
    }
    return $out
}

# True when one of this process's parents is the waiter of a running (not reserved) pc_line job: this run IS that job.
function Test-InsidePcLineJob {
    $anc = Get-SmAncestors
    foreach ($s in (Get-PcLineSlots)) { if (-not $s.reserved -and ($anc -contains [int]$s.ownerPid)) { return $true } }
    return $false
}

# Why a full test may not start now as far as the PC line is concerned, or $null.
function Get-PcLineBusy {
    if (Test-SmLockLive (Read-SmLock (Join-Path (Get-SmLockRoot) 'quiet-window.lock'))) { return 'the quiet window is on' }
    $slots = @(Get-PcLineSlots)
    $timing = @($slots | Where-Object { $_.kind -eq 'timing' })
    if ($timing.Count -gt 0) { return "the PC line runs or drains for a timing run ($($timing[0].id))" }
    $full = @($slots | Where-Object { $_.kind -eq 'fulltest' -and -not $_.reserved })
    if ($full.Count -gt 0) { return "the PC line runs a full test ($($full[0].id))" }
    if ($slots.Count -ge 2) { return "the PC line runs two jobs ($(($slots | ForEach-Object { $_.id }) -join ', '))" }
    return $null
}

<#
  Enter-FullTestLock -Who <label> [-MaxWaitMinutes 60] [-PollSeconds 30]
  Waits until the PC line has room for a full test (skipped inside a pc_line job) and full-test.lock is free, then takes the lock. Returns
  @{ Ok = $true; Handle } or, after the time limit, @{ Ok = $false; Reason }. Every wait has a limit (fast path); nothing waits forever.
#>
function Enter-FullTestLock {
    param([Parameter(Mandatory)][string]$Who, [double]$MaxWaitMinutes = 60, [double]$PollSeconds = 30)
    $inside = Test-InsidePcLineJob
    if ($inside) { Write-Host '  inside a PC line job: not waiting for the line (full-test.lock is still taken)' }
    $path = Join-Path (Get-SmLockRoot) 'full-test.lock'
    $deadline = [DateTime]::UtcNow.AddMinutes($MaxWaitMinutes)
    $said = $null
    while ($true) {
        $busy = if ($inside) { $null } else { Get-PcLineBusy }
        if (-not $busy) {
            $h = Enter-SmLock -Path $path -Who $Who -HeldEnv 'SM_FULL_TEST_LOCK_HELD'
            if ($h) { return [pscustomobject]@{ Ok = $true; Handle = $h; Reason = $null } }
            $busy = "full-test.lock is held ('$script:SmLockHolder')"
        }
        if ([DateTime]::UtcNow -ge $deadline) {
            return [pscustomobject]@{ Ok = $false; Handle = $null; Reason = "waited $MaxWaitMinutes min for the PC: $busy" }
        }
        if ($busy -ne $said) { Write-Host ("  waiting (at most until {0:HH:mm} UTC): {1}" -f $deadline, $busy) -ForegroundColor Yellow; $said = $busy }
        Start-Sleep -Milliseconds ([int]($PollSeconds * 1000))
    }
}

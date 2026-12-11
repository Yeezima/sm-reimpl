# The ship's owner gates (audit-scripts-1211), dot-sourced by release.ps1 -Ship: the owner's approval for exactly the shipped commit and the branch
# sweep. Both scripts belong to the coordination side and are only called here, never changed:
#   verify_approval.py   %LOCALAPPDATA%\sm-reimpl\lead\verify_approval.py (SM_VERIFY_APPROVAL overrides in a dry run only): the decision file is
#                        committed, signed by the lead key, and records an approval that is the owner's typed words or his card answer in the lead
#                        chat (owner decision 2026-12-11).
#   branch_sweep.py      <agent-coordination>\operations\branch_sweep.py: every branch with work that is not in main.
# The agent-coordination checkout: %USERPROFILE%\Documents\GitHub\agent-coordination, the one verify_approval.py reads. Only a dry run
# (-AllowOverrides, ship.cmd -DryRun) honours SM_COORD_REPO / SM_VERIFY_APPROVAL or the folder agent-coordination beside the main checkout; a
# real ship refuses while SM_COORD_REPO, SM_VERIFY_APPROVAL or SM_COORD_REPO_TEST is set, so the file that is checked is the file that is read.
# The sweep sees the remote (audit-fixes-1211 A-B1): the ship clone is a single-branch clone, so the gate first fetches every branch of origin
# into refs/remotes/origin (pruned), refuses when those refs do not match `git ls-remote --heads origin`, and reads the sweep's --json (a
# sweep without --json, i.e. without remote branches, is refused). Branches that were never pushed stay invisible to a clone: the lead's own
# sweep from the main checkout (protocol section 7.2) still runs.
# Rules:
#   - the decision (-Approval decisions/<file>.md, as committed) names the shipped commit: a hex id of at least 8 characters that is a prefix of
#     the commit, or that names a commit with exactly the same tree (a candidate merged into main as it was, e.g. by a merge commit);
#   - -SkipTests is a ship bypass: the decision must say -SkipTests;
#   - every branch the sweep lists must be named in the decision (the protocol's "named in the ship question"); the sweep must exit 0.

function Find-CoordRepo([string]$RepoRoot, [switch]$AllowOverrides) {
    $cands = @()
    if ($AllowOverrides) {
        if ($env:SM_COORD_REPO) { $cands += $env:SM_COORD_REPO }
        try {
            $common = (& git -C $RepoRoot rev-parse --path-format=absolute --git-common-dir 2>$null | Out-String).Trim()
            if ($common) { $cands += (Join-Path (Split-Path -Parent (Split-Path -Parent $common.Replace('/', '\'))) 'agent-coordination') }
        } catch { }
    }
    if ($env:USERPROFILE) { $cands += (Join-Path $env:USERPROFILE 'Documents\GitHub\agent-coordination') }
    foreach ($c in $cands) { if ($c -and (Test-Path -LiteralPath (Join-Path $c 'operations\branch_sweep.py'))) { return [IO.Path]::GetFullPath($c) } }
    return $null
}

function Find-VerifyApproval([switch]$AllowOverrides) {
    if ($AllowOverrides -and $env:SM_VERIFY_APPROVAL) { return $env:SM_VERIFY_APPROVAL }
    return (Join-Path $env:LOCALAPPDATA 'sm-reimpl\lead\verify_approval.py')
}

# The environment variables that would swap the checked scripts or files; a real ship refuses while one is set.
function Get-ShipGateOverrides { return @('SM_COORD_REPO', 'SM_VERIFY_APPROVAL', 'SM_COORD_REPO_TEST' | Where-Object { [Environment]::GetEnvironmentVariable($_) }) }

function Find-Python {
    foreach ($n in 'python', 'py') { $c = Get-Command $n -ErrorAction SilentlyContinue; if ($c) { return $c.Source } }
    return $null
}

# 'decisions/<file>.md' as verify_approval.py wants it (relative to the coordination repository, forward slashes), from a relative or absolute path,
# or a bare file name in decisions\. $null when it is not inside the repository.
function Resolve-ApprovalPath([string]$Approval, [string]$CoordRepo) {
    if (-not $Approval) { return $null }
    $p = $Approval.Replace('/', '\')
    if (-not [IO.Path]::IsPathRooted($p)) { $p = if ($p -notmatch '\\') { Join-Path $CoordRepo "decisions\$p" } else { Join-Path $CoordRepo $p } }
    $full = [IO.Path]::GetFullPath($p)
    $root = [IO.Path]::GetFullPath($CoordRepo).TrimEnd('\') + '\'
    if (-not $full.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { return $null }
    return $full.Substring($root.Length).Replace('\', '/')
}

# Does the decision text name the commit? $TreeOf maps a revision to its tree id ($null when unknown). Returns @{ Ok; How }.
function Test-DecisionNamesCommit([string]$Text, [string]$CommitSha, [scriptblock]$TreeOf) {
    $sha = $CommitSha.ToLowerInvariant()
    $ids = @([regex]::Matches($Text, '(?<![0-9A-Za-z])[0-9a-fA-F]{8,40}(?![0-9A-Za-z])') | ForEach-Object { $_.Value.ToLowerInvariant() } | Select-Object -Unique)
    foreach ($id in $ids) { if ($sha.StartsWith($id)) { return @{ Ok = $true; How = "names $id" } } }
    $tree = & $TreeOf $sha
    if ($tree) {
        foreach ($id in $ids) { $t = & $TreeOf $id; if ($t -and $t -eq $tree) { return @{ Ok = $true; How = "names $id, the same tree as $($sha.Substring(0, 8))" } } }
    }
    return @{ Ok = $false; How = "names no commit id that is $($sha.Substring(0, 8)) or has its tree (ids found: $(if ($ids) { $ids -join ', ' } else { 'none' }))" }
}

function Test-DecisionAllowsSkipTests([string]$Text) { return ($Text -match '(?<![\w-])-SkipTests(?![\w-])') }

# The branch names of branch_sweep.py --json ({ "rows": [ { "branch": ... } ] }). $null (fail closed) when the text is not that JSON, has no
# "rows" array, or a row has no branch name: an unreadable sweep must never read as "no branches".
function ConvertFrom-SweepJson([string]$Text) {
    try { $j = $Text | ConvertFrom-Json } catch { return $null }
    if (-not $j -or -not ($j.PSObject.Properties.Name -contains 'rows') -or $j.rows -isnot [array]) { return $null }
    $out = @()
    foreach ($row in $j.rows) {
        if ($null -eq $row) { return $null }
        $b = [string]$row.branch
        if (-not $b.Trim()) { return $null }
        $out += $b.Trim()
    }
    return , $out
}

# Does refs/remotes/origin hold exactly the remote's branches? $LsRemote: lines of `git ls-remote --heads origin` ("<sha>\trefs/heads/<b>");
# $Local: lines of `git for-each-ref --format="%(objectname) %(refname)" refs/remotes/origin`. Returns @{ Ok; Why; Count } (origin/HEAD ignored).
function Compare-RemoteBranches([string[]]$LsRemote, [string[]]$Local) {
    $remote = @{}; $mine = @{}
    foreach ($l in $LsRemote) { if ($l -match '^([0-9a-f]{40})\s+refs/heads/(\S+)$') { $remote[$Matches[2]] = $Matches[1] } }
    foreach ($l in $Local) { if ($l -match '^([0-9a-f]{40})\s+refs/remotes/origin/(\S+)$' -and $Matches[2] -ne 'HEAD') { $mine[$Matches[2]] = $Matches[1] } }
    if ($remote.Count -eq 0) { return @{ Ok = $false; Count = 0; Why = 'git ls-remote --heads origin listed no branch' } }
    $missing = @($remote.Keys | Where-Object { -not $mine.ContainsKey($_) } | Sort-Object)
    $extra = @($mine.Keys | Where-Object { -not $remote.ContainsKey($_) } | Sort-Object)
    $moved = @($remote.Keys | Where-Object { $mine.ContainsKey($_) -and $mine[$_] -ne $remote[$_] } | Sort-Object)
    if ($missing.Count -or $extra.Count -or $moved.Count) {
        $parts = @()
        if ($missing.Count) { $parts += "not fetched: $($missing -join ', ')" }
        if ($extra.Count) { $parts += "gone from origin: $($extra -join ', ')" }
        if ($moved.Count) { $parts += "another tip on origin: $($moved -join ', ')" }
        return @{ Ok = $false; Count = $remote.Count; Why = "refs/remotes/origin does not match origin ($($parts -join '; '))" }
    }
    return @{ Ok = $true; Count = $remote.Count; Why = "$($remote.Count) origin branch(es) fetched" }
}

# Fetches every branch of origin into refs/remotes/origin (pruned) and checks the result against ls-remote. @{ Ok; Why }.
function Sync-RemoteBranches([string]$RepoRoot) {
    # fetch and ls-remote talk to the network: each has a time limit (Invoke-NativeCapture), a stalled remote refuses instead of hanging the ship.
    $git = (Get-Command git -ErrorAction SilentlyContinue).Source
    if (-not $git) { return @{ Ok = $false; Why = 'git is not on PATH' } }
    $f = Invoke-NativeCapture $git @('-C', $RepoRoot, 'fetch', '--quiet', '--prune', 'origin', '+refs/heads/*:refs/remotes/origin/*') -TimeoutSeconds 600
    if ($f.Code -ne 0) { return @{ Ok = $false; Why = "fetching every branch of origin failed (exit $($f.Code)): $((($f.Err -split "`r?`n" | Where-Object { $_.Trim() }) | Select-Object -Last 2) -join ' / ')" } }
    $l = Invoke-NativeCapture $git @('-C', $RepoRoot, 'ls-remote', '--heads', 'origin') -TimeoutSeconds 300
    if ($l.Code -ne 0) { return @{ Ok = $false; Why = "git ls-remote --heads origin failed (exit $($l.Code))" } }
    $ls = @($l.Out -split "`r?`n" | Where-Object { $_ })
    $mine = @(& git -C $RepoRoot for-each-ref '--format=%(objectname) %(refname)' refs/remotes/origin 2>$null | ForEach-Object { [string]$_ })
    if ($LASTEXITCODE -ne 0) { return @{ Ok = $false; Why = "git for-each-ref refs/remotes/origin failed (exit $LASTEXITCODE)" } }
    return (Compare-RemoteBranches $ls $mine)
}

# Swept branches the decision does not name (a remote branch counts as named by its name without the remote, e.g. origin/x by x).
function Get-UnnamedSweepBranches([string[]]$Branches, [string]$Text) {
    $out = @()
    foreach ($b in $Branches) {
        $short = $b -replace '^(remotes/)?origin/', ''
        $named = $false
        foreach ($n in @($b, $short) | Select-Object -Unique) {
            if ($Text -match ('(?<![\w./-])' + [regex]::Escape($n) + '(?![\w/-])')) { $named = $true; break }
        }
        if (-not $named) { $out += $b }
    }
    return , $out
}

# Runs a program with its output and error output captured as plain text (Windows PowerShell 5.1 turns a native program's redirected stderr into
# error records). Returns @{ Code; Out; Err }; arguments containing spaces or quotes are quoted by the Windows rules.
function Invoke-NativeCapture([string]$Exe, [string[]]$Arguments, [int]$TimeoutSeconds = 300) {
    $quoted = foreach ($a in $Arguments) { if ($a -eq '' -or $a -match '[\s"]') { '"' + ($a -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"' } else { $a } }
    $psi = New-Object Diagnostics.ProcessStartInfo($Exe, ($quoted -join ' '))
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $p = [Diagnostics.Process]::Start($psi)
    $o = $p.StandardOutput.ReadToEndAsync(); $e = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit($TimeoutSeconds * 1000)) {        # every wait has a limit: stop the program started here (its own PID tree)
        & taskkill.exe /PID $p.Id /T /F *> $null
        return @{ Code = -1; Out = ''; Err = "did not finish within $TimeoutSeconds s; stopped" }
    }
    return @{ Code = $p.ExitCode; Out = $o.Result; Err = $e.Result }
}

# Runs both gates; returns @{ Approval = @{ Ok; Why }; SkipTests = @{ Ok; Why }; Sweep = @{ Ok; Why }; Paths } (nothing thrown). -AllowOverrides
# (a dry run only) honours SM_COORD_REPO / SM_VERIFY_APPROVAL; without it a set override refuses both gates. -CoordRepo, -VerifyScript and -Python
# are for the tests.
function Invoke-ShipGates {
    param([string]$RepoRoot, [string]$CommitSha, [string]$Approval, [switch]$SkipTests, [string]$CoordRepo = '', [string]$VerifyScript = '', [string]$Python = '', [switch]$AllowOverrides)
    $r = @{ Approval = @{ Ok = $false; Why = '' }; SkipTests = @{ Ok = -not $SkipTests; Why = '' }; Sweep = @{ Ok = $false; Why = '' }; Paths = '' }
    $set = @(Get-ShipGateOverrides)
    if ($set.Count -and -not $AllowOverrides) {
        $r.Approval.Why = "$($set -join ', ') set: a real ship checks the default files only (unset it; ship.cmd -DryRun honours SM_COORD_REPO and SM_VERIFY_APPROVAL)"
        $r.Sweep.Why = $r.Approval.Why; if ($SkipTests) { $r.SkipTests.Why = $r.Approval.Why }; return $r
    }
    if (-not $CoordRepo) { $CoordRepo = Find-CoordRepo $RepoRoot -AllowOverrides:$AllowOverrides }
    if (-not $VerifyScript) { $VerifyScript = Find-VerifyApproval -AllowOverrides:$AllowOverrides }
    if (-not $Python) { $Python = Find-Python }
    $originUrl = (& git -C $RepoRoot remote get-url origin 2>$null | Out-String).Trim()
    $r.Paths = "origin: $(if ($originUrl) { $originUrl } else { '(none)' }); coordination: $(if ($CoordRepo) { $CoordRepo } else { '(not found)' }); verify_approval.py: $VerifyScript; python: $Python$(if ($set.Count) { "; overrides honoured (dry run): $($set -join ', ')" })"
    if (-not $Python) { $r.Approval.Why = 'python is not on PATH (verify_approval.py and branch_sweep.py need it)'; $r.Sweep.Why = $r.Approval.Why; $r.SkipTests.Why = $r.Approval.Why; return $r }
    if (-not $CoordRepo) { $r.Approval.Why = 'the agent-coordination checkout was not found (%USERPROFILE%\Documents\GitHub\agent-coordination; a dry run also honours SM_COORD_REPO)'; $r.Sweep.Why = $r.Approval.Why; $r.SkipTests.Why = $r.Approval.Why; return $r }
    $text = ''
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        # The approval.
        $rel = Resolve-ApprovalPath $Approval $CoordRepo
        if (-not $Approval) { $r.Approval.Why = 'no -Approval <decisions file>: a ship needs the owner''s recorded approval of exactly this commit' }
        elseif (-not $rel) { $r.Approval.Why = "-Approval '$Approval' is not inside $CoordRepo" }
        elseif (-not (Test-Path -LiteralPath $VerifyScript)) { $r.Approval.Why = "verify_approval.py was not found ($VerifyScript)" }
        else {
            $text = (& git -C $CoordRepo show "HEAD:$rel" 2>$null | Out-String)
            if ($LASTEXITCODE -ne 0 -or -not $text.Trim()) { $r.Approval.Why = "$rel is not committed in $CoordRepo"; $text = '' }
            else {
                $names = Test-DecisionNamesCommit $text $CommitSha { param($rev) $t = (& git -C $RepoRoot rev-parse --verify --quiet "$rev^{tree}" 2>$null | Out-String).Trim(); if ($LASTEXITCODE -eq 0 -and $t) { $t } else { $null } }
                $vout = (& $Python -I $VerifyScript $rel 2>&1 | Out-String).Trim()
                $vcode = $LASTEXITCODE
                if (-not $names.Ok) { $r.Approval.Why = "$rel $($names.How)" }
                elseif ($vcode -ne 0) { $r.Approval.Why = "verify_approval.py $rel failed (exit $vcode): $(($vout -split "`n" | Select-Object -Last 3) -join ' / ')" }
                else { $r.Approval.Ok = $true; $r.Approval.Why = "$rel verified; it $($names.How)" }
            }
        }
        if ($SkipTests) {
            if (-not $r.Approval.Ok) { $r.SkipTests.Why = '-SkipTests needs a verified approval that says -SkipTests' }
            elseif (-not (Test-DecisionAllowsSkipTests $text)) { $r.SkipTests.Why = "$rel does not say -SkipTests (skipping the tests is a ship bypass the owner approves for this candidate)" }
            else { $r.SkipTests.Ok = $true; $r.SkipTests.Why = "$rel approves -SkipTests" }
        }
        # The branch sweep, over every branch of origin (fetched first: the ship clone holds main only).
        $sync = Sync-RemoteBranches $RepoRoot
        if (-not $sync.Ok) { $r.Sweep.Why = "$($sync.Why); the sweep would not see every branch" }
        else {
            $sweep = Join-Path $CoordRepo 'operations\branch_sweep.py'
            # 900 s: a fresh single-branch clone has no commit graph and the sweep took 94-137 s there (re-review N-C1).
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $run = Invoke-NativeCapture $Python @('-I', $sweep, '--repo', $RepoRoot, '--days', '14', '--json') -TimeoutSeconds 900
            $took = [int]$clock.Elapsed.TotalSeconds
            $sout = $run.Out; $scode = $run.Code
            $serr = (($run.Err -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 3) -join ' / ')
            if ($scode -ne 0) {
                $hint = if ($serr -match 'unrecognized arguments: --json') { ' (this branch_sweep.py has no --json and reads local branches only; the ship needs the remote-aware sweep on agent-coordination main)' } else { '' }
                $r.Sweep.Why = "branch_sweep.py failed (exit $scode): $serr$hint"
            } else {
                $branches = ConvertFrom-SweepJson $sout
                if ($null -eq $branches) { $r.Sweep.Why = "branch_sweep.py --json gave no readable rows (exit 0): $(($sout -split "`n" | Select-Object -First 3) -join ' / ')" }
                else {
                    $unnamed = Get-UnnamedSweepBranches $branches $text
                    if ($unnamed.Count -gt 0) { $r.Sweep.Why = "$($unnamed.Count) branch(es) with work not in main are not named in the approval: $($unnamed -join ', ') (merge them or name them in the ship question)" }
                    else { $r.Sweep.Ok = $true; $r.Sweep.Why = "$($branches.Count) unmerged branch(es), all named in the approval ($($sync.Why); sweep $took s)" }
                }
            }
        }
    } finally { $ErrorActionPreference = $old }
    return $r
}

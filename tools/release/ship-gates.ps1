# The ship's owner gates (audit-scripts-1211), dot-sourced by release.ps1 -Ship: the owner's approval for exactly the shipped commit and the branch
# sweep. Both scripts belong to the coordination side and are only called here, never changed:
#   verify_approval.py   %LOCALAPPDATA%\sm-reimpl\lead\verify_approval.py (SM_VERIFY_APPROVAL overrides): the decision file is committed, signed by
#                        the lead key, and every quoted line is the owner's own typed words.
#   branch_sweep.py      <agent-coordination>\operations\branch_sweep.py: every branch with work that is not in main.
# The agent-coordination checkout: SM_COORD_REPO, else the folder agent-coordination beside the main checkout of this repository, else
# %USERPROFILE%\Documents\GitHub\agent-coordination.
# Rules:
#   - the decision (-Approval decisions/<file>.md, as committed) names the shipped commit: a hex id of at least 8 characters that is a prefix of
#     the commit, or that names a commit with exactly the same tree (a candidate merged into main as it was, e.g. by a merge commit);
#   - -SkipTests is a ship bypass: the decision must say -SkipTests;
#   - every branch the sweep lists must be named in the decision (the protocol's "named in the ship question"); the sweep must exit 0.

function Find-CoordRepo([string]$RepoRoot) {
    $cands = @()
    if ($env:SM_COORD_REPO) { $cands += $env:SM_COORD_REPO }
    try {
        $common = (& git -C $RepoRoot rev-parse --path-format=absolute --git-common-dir 2>$null | Out-String).Trim()
        if ($common) { $cands += (Join-Path (Split-Path -Parent (Split-Path -Parent $common.Replace('/', '\'))) 'agent-coordination') }
    } catch { }
    if ($env:USERPROFILE) { $cands += (Join-Path $env:USERPROFILE 'Documents\GitHub\agent-coordination') }
    foreach ($c in $cands) { if ($c -and (Test-Path -LiteralPath (Join-Path $c 'operations\branch_sweep.py'))) { return [IO.Path]::GetFullPath($c) } }
    return $null
}

function Find-VerifyApproval {
    if ($env:SM_VERIFY_APPROVAL) { return $env:SM_VERIFY_APPROVAL }
    return (Join-Path $env:LOCALAPPDATA 'sm-reimpl\lead\verify_approval.py')
}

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

# The branch names of branch_sweep.py's markdown table (column "branch").
function ConvertFrom-SweepTable([string[]]$Lines) {
    $col = -1; $out = @()
    foreach ($l in $Lines) {
        if ($l -notmatch '^\|') { continue }
        $cells = @(($l.Trim().Trim('|')) -split '\|' | ForEach-Object { $_.Trim() })
        if ($col -lt 0) { $col = [Array]::IndexOf([string[]]$cells, 'branch'); continue }
        if ($cells[0] -match '^-+$') { continue }
        if ($col -lt $cells.Count -and $cells[$col]) { $out += $cells[$col] }
    }
    return , $out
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

# Runs both gates; returns @{ Approval = @{ Ok; Why }; SkipTests = @{ Ok; Why }; Sweep = @{ Ok; Why } } (nothing thrown).
function Invoke-ShipGates {
    param([string]$RepoRoot, [string]$CommitSha, [string]$Approval, [switch]$SkipTests, [string]$CoordRepo = '', [string]$VerifyScript = '', [string]$Python = '')
    $r = @{ Approval = @{ Ok = $false; Why = '' }; SkipTests = @{ Ok = -not $SkipTests; Why = '' }; Sweep = @{ Ok = $false; Why = '' } }
    if (-not $CoordRepo) { $CoordRepo = Find-CoordRepo $RepoRoot }
    if (-not $VerifyScript) { $VerifyScript = Find-VerifyApproval }
    if (-not $Python) { $Python = Find-Python }
    if (-not $Python) { $r.Approval.Why = 'python is not on PATH (verify_approval.py and branch_sweep.py need it)'; $r.Sweep.Why = $r.Approval.Why; $r.SkipTests.Why = $r.Approval.Why; return $r }
    if (-not $CoordRepo) { $r.Approval.Why = 'the agent-coordination checkout was not found (set SM_COORD_REPO)'; $r.Sweep.Why = $r.Approval.Why; $r.SkipTests.Why = $r.Approval.Why; return $r }
    $text = ''
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        # The approval.
        $rel = Resolve-ApprovalPath $Approval $CoordRepo
        if (-not $Approval) { $r.Approval.Why = 'no -Approval <decisions file>: a ship needs the owner''s recorded approval of exactly this commit' }
        elseif (-not $rel) { $r.Approval.Why = "-Approval '$Approval' is not inside $CoordRepo" }
        elseif (-not (Test-Path -LiteralPath $VerifyScript)) { $r.Approval.Why = "verify_approval.py was not found ($VerifyScript; SM_VERIFY_APPROVAL overrides)" }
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
        # The branch sweep.
        $sweep = Join-Path $CoordRepo 'operations\branch_sweep.py'
        $sout = @(& $Python -I $sweep --repo $RepoRoot --days 14 2>&1 | ForEach-Object { [string]$_ })
        $scode = $LASTEXITCODE
        if ($scode -ne 0) { $r.Sweep.Why = "branch_sweep.py failed (exit $scode): $(($sout | Select-Object -Last 3) -join ' / ')" }
        else {
            $branches = ConvertFrom-SweepTable $sout
            $unnamed = Get-UnnamedSweepBranches $branches $text
            if ($unnamed.Count -gt 0) { $r.Sweep.Why = "$($unnamed.Count) branch(es) with work not in main are not named in the approval: $($unnamed -join ', ') (merge them or name them in the ship question)" }
            else { $r.Sweep.Ok = $true; $r.Sweep.Why = "$($branches.Count) unmerged branch(es), all named in the approval" }
        }
    } finally { $ErrorActionPreference = $old }
    return $r
}

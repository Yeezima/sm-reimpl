<#
.SYNOPSIS
  The one way for test runs, agents and scripts to start the Godot client (tools/no-focus-steal, owner's request of 2026-10-31): nothing
  ever appears on the owner's desktop or takes his focus. Test aid; read-only against the game install; never starts a server.
.DESCRIPTION
  godot.cmd [--windowed] [--background] [--log <file>] [--exe <path>] [--build] [<Godot engine options>] [-- <client options>]

  Headless (the default): adds --headless and runs Godot's console wrapper with no console window at all (CREATE_NO_WINDOW; its real
  Godot child inherits the window-less console), stdin from NUL, stdout and stderr into the log file.
      godot.cmd -- --connect 127.0.0.1:27181 --bot --no-sound --quit-after 30
      godot.cmd -- --ui-selftest --profile "%LOCALAPPDATA%\sm-reimpl\tmp-build\p.json"
  --windowed: a real window that renders (screenshots, recordings, the perk-card shot), started on the private desktop
  "sm-reimpl-test" of this window station: it is never on the owner's screen, never gets the foreground, never gets his mouse or
  keyboard. --test-window is added to the client options when missing.
      godot.cmd --windowed -- --connect 127.0.0.1:27181 --bot --screenshot "%LOCALAPPDATA%\sm-reimpl\cache\shots\a.png" --quit-after 20
      godot.cmd --windowed --write-movie "%LOCALAPPDATA%\sm-reimpl\cache\m.avi" --fixed-fps 30 -- --connect ... --quit-after 20
  --path <repo>\client is added unless --path or --main-pack is given or --exe names an exported game. Without --background the
  log is copied to the console as it grows and the exit code is Godot's. --background prints the process id and the log and returns
  (stop it with: taskkill /PID <id> /T /F, only processes you started). --exe runs another executable the same way (e.g. an exported
  game's sm-reimpl.console.exe). --build builds client\SmClient.csproj first. Default log: %LOCALAPPDATA%\sm-reimpl\tmp-build\godot\.
  --timeout <s> (audit-scripts-1211): a foreground run waits at most this long, then stops the Godot it started (its process tree, by its
  PID) and exits 124. Default 1800 s, or the client's --quit-after plus 300 s when that is longer; at most 14400 (4 h).
  Guards (tools\run-guards.ps1): refused when 10 Godot instances already run on the PC; --windowed also needs the windowed slot
  (windowed-slot.lock; one windowed client machine-wide), held while that client runs. A worker that took the lock by hand in a parent
  process is recognised; from another process set SM_WINDOWED_SLOT_HELD=<the pid in the lock>.
  Log pruning keeps the newest 50 run logs and never removes the log of a Godot that still runs (<log>.pid names it).
#>
$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'quiet-launch.ps1')
$Name = 'Godot_v4.7.2-stable_mono_win64'
$Editor = Join-Path $env:LOCALAPPDATA "sm-reimpl\tools\godot\$Name\$($Name)_console.exe"
$TestDesktop = 'sm-reimpl-test'

$windowed = $false; $background = $false; $log = $null; $exe = $null; $build = $false; $timeout = 0
$engine = [Collections.Generic.List[string]]::new(); $user = $null
$all = @($args)
for ($i = 0; $i -lt $all.Count; $i++) {
    $a = [string]$all[$i]
    if ($null -ne $user) { $user.Add($a); continue }
    switch -Regex ($a) {
        '^--$'           { $user = [Collections.Generic.List[string]]::new() }
        '^--windowed$'   { $windowed = $true }
        '^--background$' { $background = $true }
        '^--build$'      { $build = $true }
        '^--log$'        { if ($i + 1 -ge $all.Count) { throw '--log needs a file' }; $log = [string]$all[++$i] }
        '^--exe$'        { if ($i + 1 -ge $all.Count) { throw '--exe needs a path' }; $exe = [string]$all[++$i] }
        '^--timeout$'    { if ($i + 1 -ge $all.Count -or -not [int]::TryParse([string]$all[$i + 1], [ref]$timeout) -or $timeout -lt 1 -or $timeout -gt 14400) { throw '--timeout needs a number of seconds from 1 to 14400' }; $i++ }
        '^(--help|-h|/\?)$' { (Get-Help $PSCommandPath).Description.Text | Write-Host; exit 0 }
        default          { $engine.Add($a) }
    }
}
if ($null -eq $user) { $user = [Collections.Generic.List[string]]::new() }

$editorRun = -not $exe
if (-not $exe) { $exe = $Editor }
if (-not (Test-Path -LiteralPath $exe)) { throw "$exe was not found$(if ($editorRun) { ': run client.cmd once (it downloads Godot 4.7.2)' })." }
$client = Join-Path $RepoRoot 'client'
# Mapmaker (docs/mapmaker.md): --path <dir> names another project (e.g. mapmaker); its first import / --build use that folder instead of client\. The default is unchanged.
$project = $client
$pathAt = $engine.IndexOf('--path')
if ($pathAt -ge 0 -and $pathAt + 1 -lt $engine.Count) {
    $project = $engine[$pathAt + 1]
    if (-not [IO.Path]::IsPathRooted($project)) { $project = Join-Path (Get-Location) $project }
}
if ($editorRun -and -not ($engine -contains '--path') -and -not ($engine -contains '--main-pack')) { $engine.InsertRange(0, [string[]]@('--path', $client)) }
if ($windowed) {
    if ($engine -contains '--headless') { throw '--windowed and --headless together: drop one' }
    if (-not ($user -contains '--test-window')) { $user.Add('--test-window') }
} elseif (-not ($engine -contains '--headless')) { $engine.Insert(0, '--headless') }

if ($build) {
    $csproj = Get-ChildItem -LiteralPath $project -Filter '*.csproj' -File | Select-Object -First 1
    dotnet build $csproj.FullName -nologo -v quiet
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
$state = Join-Path $env:LOCALAPPDATA 'sm-reimpl\tmp-build\godot'
New-Item -ItemType Directory -Force -Path $state | Out-Null
if ($editorRun -and -not (Test-Path -LiteralPath (Join-Path $project '.godot'))) {
    $ip = Start-QuietProcess -FilePath $exe -ArgumentList @('--headless', '--path', $project, '--import') -WorkingDirectory $RepoRoot -StdOut (Join-Path $state 'import.log')
    $null = Wait-QuietProcess $ip
}
# A run log is still in use while the godot.cmd that named it (run-<date>-<time>-<pid>.log) or the Godot named in its <log>.pid sidecar
# runs: the log is opened shared for delete, so removing it would succeed and lose a live run's output (audit-scripts-1211).
function Test-LiveRunLog([IO.FileInfo]$f) {
    if ($f.Name -match '^run-\d{8}-\d{6}-(\d+)\.log$' -and [SmTools.RunGuards]::Start([int]$Matches[1]) -ne 0) { return $true }
    $side = $f.FullName + '.pid'
    if (Test-Path -LiteralPath $side) {
        $parts = @(([IO.File]::ReadAllText($side)).Trim() -split '\s+')
        if ($parts.Count -ge 2 -and $parts[0] -match '^\d+$') {
            $st = [SmTools.RunGuards]::Start([int]$parts[0])
            if ($st -eq -1 -or ($st -gt 0 -and [string]$st -eq $parts[1])) { return $true }
        }
    }
    return $false
}
if (-not $log) {
    $log = Join-Path $state ("run-{0}-{1}.log" -f (Get-Date -Format 'yyyyMMdd-HHmmss'), $PID)
    # Keep the newest 50 run logs (this one included); the log of a Godot (or godot.cmd) that still runs is never removed.
    Get-ChildItem -LiteralPath $state -Filter 'run-*.log' -File | Sort-Object LastWriteTimeUtc -Descending | Select-Object -Skip 49 |
        Where-Object { -not (Test-LiveRunLog $_) } |
        ForEach-Object { Remove-Item -LiteralPath $_.FullName, ($_.FullName + '.pid') -Force -ErrorAction SilentlyContinue }
}

$argv = @($engine) + @('--') + @($user)
$p = Start-QuietProcess -FilePath $exe -ArgumentList $argv -WorkingDirectory $(if ($editorRun) { $RepoRoot } else { Split-Path -Parent $exe }) `
    -StdOut $log -Desktop $(if ($windowed) { $TestDesktop } else { '' })
try { [IO.File]::WriteAllText($log + '.pid', ("{0} {1}" -f $p.Id, [SmTools.RunGuards]::Start($p.Id)), [Text.Encoding]::ASCII) } catch { }
if ($background) {
    Write-Host ("started pid {0} ({1}); log {2}" -f $p.Id, $(if ($windowed) { "windowed on the private desktop $TestDesktop; it holds the windowed slot until it ends" } else { 'headless, no window' }), $log)
    Write-Host "stop it with: taskkill /PID $($p.Id) /T /F"
    exit 0
}
# Every foreground wait has a limit (audit-scripts-1211): --timeout, else 1800 s or the client's --quit-after plus 300 s, whichever is longer.
if ($timeout -le 0) {
    $timeout = 1800
    $qa = $user.IndexOf('--quit-after'); $q = 0
    if ($qa -ge 0 -and $qa + 1 -lt $user.Count -and [int]::TryParse($user[$qa + 1], [ref]$q) -and $q + 300 -gt $timeout) { $timeout = [Math]::Min($q + 300, 14400) }
}
$code = Wait-QuietProcess $p -Log $log -TimeoutSeconds $timeout
if ($null -eq $code) {
    & taskkill.exe /PID $p.Id /T /F *> $null       # only the Godot this script started, with its child
    Write-Host "godot.cmd: Godot (pid $($p.Id)) still ran after $timeout s; it was stopped (--timeout <s> sets the limit). Log: $log" -ForegroundColor Red
    $null = $p.WaitForExit(10000)
    if ($script:QuietSlots.ContainsKey($p.Id)) { Exit-WindowedSlot $script:QuietSlots[$p.Id]; $script:QuietSlots.Remove($p.Id) }
    exit 124
}
exit $code

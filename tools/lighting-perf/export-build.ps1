<#
.SYNOPSIS
  lighting-1130 timing harness: a Release build of this worktree as the tester release makes it (C# Release + Godot --export-release with the release
  template), into %LOCALAPPDATA%\sm-reimpl\tmp\lighting-1130\builds\<tag>\ (game\sm-reimpl.console.exe, server\SmServer.exe). Test aid, never shipped.
.DESCRIPTION
  export-build.ps1 -Tag <name> [-SkipServer]
  The same steps as tools\release\release.ps1's "client export" (a temporary SmClient.sln, dotnet build -c Release, --import, --export-release
  "Windows Desktop", the plain files beside the exe), from the working tree as it is (HEAD's full SHA goes into the build stamp and build.txt; a dirty
  tree is marked). Waits for the memory floor (6 GB) and for another worker's quiet window before each heavy step. Never run inside a quiet window.
#>
param([Parameter(Mandatory)][string]$Tag, [switch]$SkipServer, [string]$KitFrom = '<project folder>\playtest\fa38fe2cd\game', [string]$Root = '', [int]$GodotTimeoutSeconds = 1500)
# perf-baseline-1209 (diag branch): output under %LOCALAPPDATA%\sm-reimpl\tmp\perf-baseline-1209\builds\<tag>\; -Root builds another worktree with these scripts;
# Godot import and export go through tools\godot.ps1 (headless, never the console exe directly), each with a time limit.
$ErrorActionPreference = 'Stop'
$RepoRoot = if ($Root) { $Root } else { Split-Path -Parent (Split-Path -Parent $PSScriptRoot) }
$Here = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $Here 'tools\quiet-launch.ps1')
. (Join-Path $PSScriptRoot 'common.ps1')
$out = Join-Path $env:LOCALAPPDATA "sm-reimpl\tmp\perf-baseline-1209\builds\$Tag"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$script:RunLog = Join-Path $out 'build.log'
$sha = (& git -C $RepoRoot rev-parse HEAD).Trim()
$dirty = [bool](& git -C $RepoRoot status --porcelain --untracked-files=no)   # tracked changes only: Godot's import leaves an untracked client/icon.png.import in a fresh worktree
$stamp = "$sha$(if ($dirty) { '-dirty' })"
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$client = Join-Path $RepoRoot 'client'
function Invoke-Godot([string[]]$arguments, [string]$what) {
    Wait-Floor 6 $what; Wait-GodotSlots 1
    $log = Join-Path $out "godot-$what.log"
    $ga = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $Here 'tools\godot.ps1'), '--log', $log) + $arguments
    $p = Start-QuietProcess -FilePath $psExe -ArgumentList $ga -WorkingDirectory $RepoRoot -StdOut (Join-Path $out "godot-$what.out")
    Add-Content -LiteralPath (Join-Path $out 'pids.txt') -Value "$($p.Id) godot-$what"
    $code = Wait-QuietProcess $p -TimeoutSeconds $GodotTimeoutSeconds
    if ($null -eq $code) { Write-Run "godot ${what}: over $GodotTimeoutSeconds s; stopping own pid $($p.Id)"; Stop-Own $p.Id; return -1 }
    Write-Run "godot ${what}: exit $code"
    return $code
}
Write-Run "export of $stamp into $out"
if (-not $SkipServer) {
    Wait-Floor 6 'server build'; Wait-ForeignQuiet 'server build'
    & dotnet build (Join-Path $RepoRoot 'SmReimpl.slnx') -m:1 -c Release -nologo -v quiet | Select-Object -Last 3 | ForEach-Object { Write-Run "slnx: $_" }
    if ($LASTEXITCODE -ne 0) { throw 'the solution build failed' }
    $serverTo = Join-Path $out 'server'
    if (Test-Path -LiteralPath $serverTo) { Remove-Item -Recurse -Force -LiteralPath $serverTo }
    Copy-Item -Recurse -LiteralPath (Join-Path $RepoRoot 'src\SmServer\bin\Release\net10.0') -Destination $serverTo
}
$env:InformationalVersion = "$stamp|$((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd'))"; $env:DebugType = 'none'; $env:DebugSymbols = 'false'; $env:IncludeSourceRevisionInInformationalVersion = 'false'
$sln = Join-Path $client 'SmClient.sln'; $madeSln = $false
try {
    if (-not (Test-Path -LiteralPath $sln)) {
        & dotnet new sln --format sln -n SmClient -o $client --force | Out-Null
        & dotnet sln $sln add (Join-Path $client 'SmClient.csproj') | Out-Null
        $madeSln = $true
    }
    Wait-Floor 6 'client build'; Wait-ForeignQuiet 'client build'
    & dotnet build (Join-Path $client 'SmClient.csproj') -m:1 -c Release -nologo -v quiet | Select-Object -Last 3 | ForEach-Object { Write-Run "client: $_" }
    if ($LASTEXITCODE -ne 0) { throw 'the client build failed' }
    $game = Join-Path $out 'game'
    if (Test-Path -LiteralPath $game) { Remove-Item -Recurse -Force -LiteralPath $game }
    New-Item -ItemType Directory -Force -Path $game | Out-Null
    $null = Invoke-Godot @('--path', $client, '--import') 'import'
    $code = Invoke-Godot @('--quiet', '--path', $client, '--export-release', 'Windows Desktop', (Join-Path $game 'sm-reimpl.exe')) 'export'
    if (-not (Test-Path -LiteralPath (Join-Path $game 'sm-reimpl.exe'))) { throw "the export failed (exit $code); see $out\godot-export.log" }
} finally {
    Remove-Item Env:\InformationalVersion, Env:\DebugType, Env:\DebugSymbols, Env:\IncludeSourceRevisionInInformationalVersion -ErrorAction SilentlyContinue
    if ($madeSln -and (Test-Path -LiteralPath $sln)) { Remove-Item -LiteralPath $sln -Force }
}
Get-ChildItem -LiteralPath $game -Recurse -File | Where-Object { $_.Extension -in '.pdb', '.xml' } | Remove-Item -Force
foreach ($img in @('assets/menu/background.jpg', 'assets/menu/loading-background.jpg', 'assets/menu/menu-concept-loop.ogv', 'assets/musou/planet.jpg')) {
    $src = Join-Path $client $img
    if (Test-Path -LiteralPath $src) { New-Item -ItemType Directory -Force -Path (Split-Path -Parent (Join-Path $game $img)) | Out-Null; Copy-Item -LiteralPath $src -Destination (Join-Path $game $img) }
}
$kit = Join-Path $client 'assets/owner-kit/thunderhawk-classic/models'
if (Test-Path -LiteralPath $kit) { $to = Join-Path $game 'assets\owner-kit\thunderhawk-classic\models'; New-Item -ItemType Directory -Force -Path $to | Out-Null; Copy-Item -Path (Join-Path $kit '*.glb') -Destination $to }
# The tester release also carries the Ashfall kit models and the sound mix beside the exe (release.ps1 copies them from the owner's private library):
# taken here from an extracted published game folder, so Warfront looks as shipped. The window is borderless so its client area is the whole 1920x1080.
if ($KitFrom) { foreach ($d in 'ashfall-kit', 'assets') { if (Test-Path -LiteralPath (Join-Path $KitFrom $d)) { Copy-Item -Recurse -Force -LiteralPath (Join-Path $KitFrom $d) -Destination $game } } }
"[display]`n`nwindow/size/borderless=true`n" | Set-Content -Encoding ascii -LiteralPath (Join-Path $game 'override.cfg')
"sha=$stamp`nbranch=$((& git -C $RepoRoot rev-parse --abbrev-ref HEAD).Trim())`nbuilt_utc=$((Get-Date).ToUniversalTime().ToString('s'))Z`nconfiguration=Release, Godot --export-release (windows_release_x86_64 template)" | Set-Content -LiteralPath (Join-Path $out 'build.txt')
Write-Run "done: $out"

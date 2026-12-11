<#
.SYNOPSIS
  Builds and runs the Godot client. Downloads Godot 4.7.2-stable .NET into %LOCALAPPDATA%\sm-reimpl\tools\godot
  on first use (official GitHub release, SHA-512 checked). Read-only against the game install.
.EXAMPLE
  client.cmd                       (the front end: Join screen)
  client.cmd --viewer              (the animated marine viewer)
  client.cmd --archive data/chunks/mp_tdm_17__r000_main.oppc --mesh WalkwayA
  client.cmd --viewer --screenshot "%LOCALAPPDATA%\sm-reimpl\screenshots\marine.png" --quit
#>
$ErrorActionPreference = 'Stop'
$Version = '4.7.2-stable'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$Tools = Join-Path $env:LOCALAPPDATA 'sm-reimpl\tools'
$Name = "Godot_v$($Version)_mono_win64"
# SHA-512 of the official zip, pinned so a changed release asset is refused (also checked against SHA512-SUMS.txt).
$Sha512 = '79229FD112B0C9CBEAB82363A4EF7BE18EA70F1CAF86BF912789335B136FBE7E01DB0053A33461438C5DA1C680C17BBB10040BD09BEDC51221CD4423D0367757'
$Godot = Join-Path $Tools "godot\$Name\$($Name)_console.exe"
$Marker = Join-Path $Tools "godot\$Name.complete"    # written only after a full, verified extraction

if (-not (Test-Path -LiteralPath $Marker)) {
    Write-Host "Downloading Godot $Version (.NET, about 117 MB)..." -ForegroundColor Yellow
    $dl = Join-Path $Tools 'download'
    New-Item -ItemType Directory -Force -Path $dl | Out-Null
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $base = "https://github.com/godotengine/godot/releases/download/$Version"
    $zip = Join-Path $dl "$Name.zip"
    Invoke-WebRequest -UseBasicParsing -Uri "$base/$Name.zip" -OutFile $zip
    $sums = (Invoke-WebRequest -UseBasicParsing -Uri "$base/SHA512-SUMS.txt").Content
    $expected = ($sums -split "`n" | Where-Object { $_ -match [regex]::Escape("$Name.zip") } | Select-Object -First 1) -split '\s+' | Select-Object -First 1
    $actual = (Get-FileHash -Algorithm SHA512 -LiteralPath $zip).Hash
    if (-not $expected -or $actual -ne $expected.ToUpperInvariant() -or $actual -ne $Sha512) { throw "Godot download failed its SHA-512 check." }
    Expand-Archive -LiteralPath $zip -DestinationPath (Join-Path $Tools 'godot') -Force
    Set-Content -LiteralPath $Marker -Value $Version -Encoding ascii
    Remove-Item -LiteralPath $zip
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'The .NET 10 SDK is required: run m1.cmd once, or winget install Microsoft.DotNet.SDK.10' }
$client = Join-Path $RepoRoot 'client'
dotnet build (Join-Path $client 'SmClient.csproj') -nologo -v quiet
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (-not (Test-Path -LiteralPath (Join-Path $client '.godot'))) { & $Godot --headless --path $client --import | Out-Null }

# tools/no-focus-steal (owner, 2026-10-31): a test run never shows a window or takes the focus. --test-window runs on the private test
# desktop (godot.cmd --windowed), --bot headless with no console window (godot.cmd); --on-desktop (stripped here) keeps the old visible
# window for a bot someone wants to watch.
$userArgs = @($args)
$onDesktop = $userArgs -contains '--on-desktop'
if ($onDesktop) { $userArgs = @($userArgs | Where-Object { $_ -ne '--on-desktop' }) }
# --timeout <s> (stripped here; audit-fixes-1211): for a --bot or --test-window run, the time limit godot.cmd gives its foreground wait (default
# 1800 s, or --quit-after plus 300 s when that is longer; at most 14400). A bot meant to sit in a long match passes --quit-after or --timeout.
$godotTimeout = @()
$ti = [Array]::IndexOf([string[]]$userArgs, '--timeout')
if ($ti -ge 0) {
    if ($ti + 1 -ge $userArgs.Count) { throw '--timeout needs a number of seconds from 1 to 14400' }
    $godotTimeout = @('--timeout', [string]$userArgs[$ti + 1])
    $rest = @(); for ($k = 0; $k -lt $userArgs.Count; $k++) { if ($k -ne $ti -and $k -ne $ti + 1) { $rest += $userArgs[$k] } }
    $userArgs = $rest
    if ($userArgs.Count -eq 0) { Write-Host '--timeout only applies to a --bot or --test-window run (godot.cmd); the front end has no time limit.' -ForegroundColor Yellow }
}
# fix/musou-local-server: the editor binary lives in Godot's tools folder, so the client finds no SmServer next to itself (a released build carries one).
# Build the server and hand it over with --server-exe (WARFRONT and HOST LOCAL LOBBY need it), unless the caller gave one or the run has no front end. A failed build
# never stops the client: an exe already there (a running server locks it) is still handed over.
if (-not ($userArgs -contains '--server-exe' -or $userArgs -contains '--viewer' -or $userArgs -contains '--archive')) {
    # hotfix/musou-server-lag: Release, as server.cmd and the tester zip run it. The Debug build (no JIT optimisation) ran a one-player Musou battle at 13 to 88 ms a
    # tick against the 33 ms the 30 Hz tick allows: ticks skipped, the world rubber-banding.
    $serverExe = Join-Path $RepoRoot 'src\SmServer\bin\Release\net10.0\SmServer.exe'
    $built = $false
    $headlessRun = $userArgs -contains '--test-window' -or $userArgs -contains '--bot'   # a bot or test window run reuses a server exe that is already built (many launches: no rebuild each)
    $skipBuild = $headlessRun -and (Test-Path -LiteralPath $serverExe)
    try {
        if (-not $skipBuild) { dotnet build (Join-Path $RepoRoot 'src\SmServer\SmServer.csproj') -c Release -nologo -v quiet | Out-Null }
        $built = $skipBuild -or $LASTEXITCODE -eq 0
    } catch { }
    if (Test-Path -LiteralPath $serverExe) {
        if (-not $built) { Write-Host 'The dedicated server did not build: using the one built before, which may be out of date.' -ForegroundColor Yellow }
        $userArgs = @('--server-exe', $serverExe) + $userArgs
    }
    else { Write-Host 'The dedicated server did not build: the client starts without WARFRONT and HOST LOCAL LOBBY (dotnet build src\SmServer).' -ForegroundColor Yellow }
}
if (-not $onDesktop -and ($userArgs -contains '--test-window' -or $userArgs -contains '--bot')) {
    $mode = @(if ($userArgs -contains '--test-window') { '--windowed' })
    & (Join-Path $PSScriptRoot 'godot.ps1') @mode @godotTimeout '--' @userArgs
    exit $LASTEXITCODE
}
# Quoted so the separator always reaches Godot; arguments after it go to the client (OS.GetCmdlineUserArgs).
& $Godot --path $client '--' @userArgs
exit $LASTEXITCODE

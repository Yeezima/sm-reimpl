<#
.SYNOPSIS
  Gets the owner's own extras that are not in the repository (the Ashfall kit models and the bundled Mapmaker maps) from the newest published
  tester build, so a cloud build (release.ps1 -CloudBuild) carries what the last shipped build carried. Read only on GitHub: it downloads public
  release files of Yeezima/sm-reimpl-releases and uploads nothing. Used by .github/workflows/windows-playtest.yml; no original game data is involved.
.DESCRIPTION
  1. The newest published release with a parts manifest (*.parts.json); the manifest must match the SHA-256 GitHub lists for it.
  2. The part zips that hold game\ashfall-kit\ and game\maps\; each must match the manifest's size and SHA-256 before it is opened.
  3. Every file is written only when its own SHA-256 matches the manifest, and only under the two target folders.
  Any mismatch stops the script. A file that the commit being built needs but the last release did not have is reported by release.ps1 itself.
.PARAMETER KitDir   where the Ashfall kit goes; default: the library folder release.ps1 reads (<data root>\ashfall-kit\source)
.PARAMETER MapsDir  where the maps and their images\ folder go; pass the same folder to release.ps1 -MapsDir
.PARAMETER Repo     the releases repository
  GITHUB_TOKEN, when set, is sent to api.github.com only (a higher request limit; no permission beyond reading public data is needed).
#>
[CmdletBinding()]
param([string]$KitDir, [Parameter(Mandatory)][string]$MapsDir, [string]$Repo = 'Yeezima/sm-reimpl-releases')
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

if (-not $KitDir) {
    $dataRoot = if ($env:SM_DATA_DIR) { $env:SM_DATA_DIR } else { Join-Path $env:LOCALAPPDATA 'sm-reimpl' }
    $KitDir = Join-Path $dataRoot 'ashfall-kit\source'
}
$work = Join-Path ([IO.Path]::GetTempPath()) ('sm-shipped-extras-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $work, $KitDir, $MapsDir | Out-Null

function Get-Sha([string]$path) { (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant() }
# A target path under $root for a manifest path's remainder, or a refusal (no "..", no drive, no rooted path).
function Resolve-Under([string]$root, [string]$relative) {
    $full = [IO.Path]::GetFullPath((Join-Path $root ($relative -replace '/', '\')))
    $base = [IO.Path]::GetFullPath($root).TrimEnd('\') + '\'
    if ($relative -match '(^|/)\.\.(/|$)|:' -or -not $full.StartsWith($base, [StringComparison]::OrdinalIgnoreCase)) { throw "The manifest names an unsafe path: $relative" }
    return $full
}

try {
    $headers = @{ 'User-Agent' = 'release-build'; 'Accept' = 'application/vnd.github+json' }
    if ($env:GITHUB_TOKEN) { $headers.Authorization = "Bearer $env:GITHUB_TOKEN" }
    $releases = Invoke-RestMethod -UseBasicParsing -Headers $headers -Uri "https://api.github.com/repos/$Repo/releases?per_page=30"
    $release = $null; $asset = $null
    foreach ($r in ($releases | Where-Object { -not $_.draft } | Sort-Object { [DateTime]$_.published_at } -Descending)) {
        $asset = @($r.assets | Where-Object { $_.name -like '*.parts.json' })[0]
        if ($asset) { $release = $r; break }
    }
    if (-not $release) { throw "No published release of $Repo has a parts manifest." }
    if ($asset.digest -notmatch '^sha256:([0-9a-f]{64})$') { throw "GitHub lists no SHA-256 for $($asset.name)." }
    $manifestSha = $Matches[1]
    $manifestFile = Join-Path $work 'manifest.json'
    Invoke-WebRequest -UseBasicParsing -Uri $asset.browser_download_url -OutFile $manifestFile
    if ((Get-Sha $manifestFile) -ne $manifestSha) { throw "$($asset.name) does not match the SHA-256 GitHub lists for it." }
    $manifest = [IO.File]::ReadAllText($manifestFile) | ConvertFrom-Json
    if ($manifest.format -ne 'sm-reimpl-parts/1') { throw "Unknown manifest format '$($manifest.format)'." }
    Write-Host "Extras of the last published build: $($release.tag_name)"

    $wanted = @(
        @($manifest.files | Where-Object { $_.path -like 'game/ashfall-kit/*' } | ForEach-Object { @{ File = $_; To = (Resolve-Under $KitDir $_.path.Substring('game/ashfall-kit/'.Length)) } })
        @($manifest.files | Where-Object { $_.path -like 'game/maps/*' } | ForEach-Object { @{ File = $_; To = (Resolve-Under $MapsDir $_.path.Substring('game/maps/'.Length)) } })
    )
    foreach ($group in ($wanted | Group-Object { $_.File.part })) {
        $part = @($manifest.parts | Where-Object { $_.name -eq $group.Name })[0]
        if (-not $part -or $part.asset -notmatch '^sm-reimpl-part-[a-z]+-[0-9a-f]{16}\.zip$') { throw "The manifest has no usable part '$($group.Name)'." }
        $zipFile = Join-Path $work $part.asset
        Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/$Repo/releases/download/$($manifest.partsTag)/$($part.asset)" -OutFile $zipFile
        if ((Get-Item -LiteralPath $zipFile).Length -ne $part.zipSize -or (Get-Sha $zipFile) -ne $part.zipSha256) { throw "$($part.asset) does not match the manifest." }
        $zip = [IO.Compression.ZipFile]::OpenRead($zipFile)
        try {
            foreach ($w in $group.Group) {
                # Files with the same bytes are carried once, under the first of their paths: fall back to any path with this SHA-256.
                $entry = $zip.GetEntry($w.File.path)
                if (-not $entry) { foreach ($same in ($manifest.files | Where-Object { $_.sha256 -eq $w.File.sha256 })) { $entry = $zip.GetEntry($same.path); if ($entry) { break } } }
                if (-not $entry) { throw "$($part.asset) has no entry for $($w.File.path)." }
                New-Item -ItemType Directory -Force -Path (Split-Path -Parent $w.To) | Out-Null
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $w.To, $true)
                if ((Get-Sha $w.To) -ne $w.File.sha256) { Remove-Item -LiteralPath $w.To -Force; throw "$($w.File.path) does not match the manifest." }
            }
        } finally { $zip.Dispose() }
        Remove-Item -LiteralPath $zipFile
        Write-Host ('  {0}: {1} file(s), checked' -f $group.Name, $group.Count)
    }
    $maps = @(Get-ChildItem -LiteralPath $MapsDir -Filter '*.smmap' -File)
    Write-Host "  Ashfall kit: $(@($wanted | Where-Object { $_.File.path -like 'game/ashfall-kit/*' }).Count) file(s); maps: $(if ($maps) { ($maps | ForEach-Object Name) -join ', ' } else { 'none' })"
} finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }

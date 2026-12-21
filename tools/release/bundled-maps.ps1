# The pre-check of release.ps1 -MapsDir (release-maps review, 2026-12-09): which Mapmaker map files may be bundled as game\maps\ and server\maps\.
# Pure: reads the files, changes nothing; release.ps1 dot-sources it and refuses the build on any problem, the tests call it on temporary files
# (tests/SmLauncher.Tests/BundledMapsCheckTests.cs). Runs in Windows PowerShell 5.1 (no System.Text.Json): the checks read the file as text.
#   $Files   the candidate files (FileInfo or paths)
# Returns one line per problem (empty when every file may ship):
#   - not a file, not readable, an extension other than .smmap, empty, over 8 MB (CustomMaps.MaxFileBytes: the game would refuse it);
#   - a file name with ".." (the content guard refuses such a name after the whole build);
#   - not a .smmap document: no JSON object, no "format": "smmap" or no "name" field in its first 4 KB (where the client reads the name, CustomMaps.NameOfFile);
#   - two files whose maps share a wire name (cm_...): a client told that name could pick either copy, and the server's may not be the one it finds.

$BundledMapMaxBytes = 8000000

# The wire name a map's name gives (CustomMap.WireName): "cm_" + lower-case ASCII letters and digits, any run of other characters as one '_', at most 24 characters.
function Get-BundledMapWireName([string]$Name) {
    $sb = New-Object System.Text.StringBuilder 'cm_'
    foreach ($c in $Name.ToLowerInvariant().ToCharArray()) {
        if ($sb.Length -ge 24) { break }
        if (($c -ge [char]'a' -and $c -le [char]'z') -or ($c -ge [char]'0' -and $c -le [char]'9')) { [void]$sb.Append($c) }
        elseif ($sb[$sb.Length - 1] -ne [char]'_') { [void]$sb.Append([char]'_') }
    }
    $wire = $sb.ToString().TrimEnd([char]'_')
    if ($wire.Length -gt 3) { return $wire } else { return 'cm_map' }
}

# The map's name field from the first 4 KB (CustomMaps.NameOfFile), or $null.
function Get-BundledMapName([string]$Head) {
    $m = [regex]::Match($Head, '"name"\s*:\s*"((?:[^"\\]|\\.){0,400})"')
    if (-not $m.Success) { return $null }
    try { return ('{"n":"' + $m.Groups[1].Value + '"}' | ConvertFrom-Json).n } catch { return $null }
}

function Get-BundledMapProblems {
    param($Files)
    $problems = New-Object System.Collections.Generic.List[string]
    $byWire = @{}
    foreach ($f in @($Files | Where-Object { $_ })) {
        $path = if ($f -is [System.IO.FileInfo]) { $f.FullName } else { [string]$f }
        $name = Split-Path -Leaf $path
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { $problems.Add("The map $name is not a file."); continue }
        $info = Get-Item -LiteralPath $path
        if ($info.Extension -ne '.smmap') { $problems.Add("The map $name is not a .smmap file."); continue }
        if ($name.Contains('..')) { $problems.Add("The map file name $name contains '..'; the content guard would refuse it. Rename the file."); continue }
        if ($info.Length -eq 0) { $problems.Add("The map $name is empty."); continue }
        if ($info.Length -gt $BundledMapMaxBytes) { $problems.Add("The map $name is larger than 8 MB; the game would refuse it."); continue }
        try { $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8) }
        catch { $problems.Add("The map $name cannot be read: $($_.Exception.Message)"); continue }
        $body = $text.TrimStart([char]0xFEFF).Trim()
        $head = if ($text.Length -gt 4096) { $text.Substring(0, 4096) } else { $text }
        if (-not ($body.StartsWith('{') -and $body.EndsWith('}'))) { $problems.Add("The map $name is not a .smmap document (not one JSON object)."); continue }
        if ($head -notmatch '"format"\s*:\s*"smmap"') { $problems.Add("The map $name is not a .smmap document (no `"format`": `"smmap`" near its start)."); continue }
        $mapName = Get-BundledMapName $head
        if ($null -eq $mapName) { $problems.Add("The map $name has no readable `"name`" field near its start, so a client could not find it by name."); continue }
        $wire = Get-BundledMapWireName $mapName
        if ($byWire.ContainsKey($wire)) { $problems.Add("The maps $($byWire[$wire]) and $name both hold a map named like '$mapName' ($wire); a client could pick either copy. Bundle one of them, or rename one map in the Mapmaker.") }
        else { $byWire[$wire] = $name }
    }
    return $problems.ToArray()   # callers wrap the call in @(...): no problem is an empty array, one is an array of one
}

# The pictures the bundled maps list (stormbreak-1221, review-1 S2): a map's "images" (format 4; the sky picture of format 6 is one of them) travel beside it as
# images\<id>.<png|jpg> (MapImages.BesideDir), and a client draws a material or the sky only from a picture whose SHA-256 is its id. release.ps1 bundles them into
# game\maps\images\ and server\maps\images\. Returns one object per distinct picture: FileName (<id>.<format>), Path (the source beside the map), Maps (the map files
# that list it), Problem ($null when it may ship; else one line: an entry that is not an image id or format, a SKY picture missing from the images folder beside the map,
# empty, over 32 MB (MapImage.MaxBytes), not a PNG or JPEG, or whose SHA-256 is not its id) and Warning ($null, or one line when a MATERIAL picture the map lists is missing:
# the owner's ruling for the stormbreak-1221 ship, review-2 F1: the surface keeps the default look in game, the ship goes on; such an entry is not bundled).
# A picture missing beside the map is a Problem when any map uses it as its sky (sky.image). A map that cannot be read as JSON gives one object with only a Problem.
$BundledMapImageMaxBytes = 32000000

function Get-BundledMapImages {
    param($Files)
    $byFile = [ordered]@{}
    $out = New-Object System.Collections.Generic.List[object]
    foreach ($f in @($Files | Where-Object { $_ })) {
        $path = if ($f -is [System.IO.FileInfo]) { $f.FullName } else { [string]$f }
        $name = Split-Path -Leaf $path
        try { $doc = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8).TrimStart([char]0xFEFF) | ConvertFrom-Json }
        catch { $out.Add([pscustomobject]@{ FileName = $null; Path = $null; Maps = @($name); Problem = "The map $name cannot be read as JSON to find its pictures: $($_.Exception.Message)"; Warning = $null }); continue }
        if ($null -eq $doc.images) { continue }
        $skyId = if ($null -ne $doc.sky) { [string]$doc.sky.image } else { '' }
        $imagesDir = Join-Path (Split-Path -Parent $path) 'images'
        foreach ($img in @($doc.images)) {
            $id = [string]$img.id; $format = [string]$img.format
            if ($id -cnotmatch '^[0-9a-f]{64}\z' -or $format -cnotmatch '^(png|jpg)\z') {   # \z: '$' would also match before a final line feed (review-2 N1)
                $out.Add([pscustomobject]@{ FileName = $null; Path = $null; Maps = @($name); Problem = "The map $name lists a picture '$id' of format '$format', which is not an image id (64 lowercase hex) with png or jpg."; Warning = $null })
                continue
            }
            $file = "$id.$format"
            $isSky = $id -ceq $skyId
            if ($byFile.Contains($file)) {
                $seen = $byFile[$file]
                if ($seen.Maps -notcontains $name) { $seen.Maps += $name }
                # absent as another map's material (a warning) but this map's sky: a refusal
                if ($isSky -and $seen.Warning) { $seen.Problem = "The map $name uses the picture images\$file as its sky, which is not in the images folder beside it."; $seen.Warning = $null }
                continue
            }
            $src = Join-Path $imagesDir $file
            $problem = $null; $warning = $null
            if (-not (Test-Path -LiteralPath $src -PathType Leaf)) {
                if ($isSky) { $problem = "The map $name uses the picture images\$file as its sky, which is not in the images folder beside it." }
                else { $warning = "The map $name lists the material picture $id ($file), which is not in the images folder beside it: not bundled; that surface uses the default look in game." }
            }
            else {
                $len = (Get-Item -LiteralPath $src).Length
                if ($len -eq 0) { $problem = "The picture images\$file of $name is empty." }
                elseif ($len -gt $BundledMapImageMaxBytes) { $problem = "The picture images\$file of $name is larger than 32 MB; the game would refuse it." }
                else {
                    $head = New-Object byte[] 4
                    $fs = [System.IO.File]::OpenRead($src)
                    try { [void]$fs.Read($head, 0, 4) } finally { $fs.Dispose() }
                    $isPng = $head[0] -eq 0x89 -and $head[1] -eq 0x50 -and $head[2] -eq 0x4E -and $head[3] -eq 0x47
                    $isJpg = $head[0] -eq 0xFF -and $head[1] -eq 0xD8
                    if (($format -eq 'png' -and -not $isPng) -or ($format -eq 'jpg' -and -not $isJpg)) { $problem = "The picture images\$file of $name is not a $format file." }
                    elseif ((Get-FileHash -Algorithm SHA256 -LiteralPath $src).Hash.ToLowerInvariant() -cne $id) { $problem = "The picture images\$file of $name does not have the SHA-256 its name says (changed or damaged)." }
                }
            }
            $entry = [pscustomobject]@{ FileName = $file; Path = $src; Maps = @($name); Problem = $problem; Warning = $warning }
            $byFile[$file] = $entry
            $out.Add($entry)
        }
    }
    return $out.ToArray()   # callers wrap the call in @(...)
}

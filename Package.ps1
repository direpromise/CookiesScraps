#Requires -Version 7.0
# Package the tested release DLL and only the assets it loads.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$name = 'CookiesScraps'
$source = $PSScriptRoot
$manifest = Get-Content -LiteralPath "$source/manifest.json" -Raw | ConvertFrom-Json
$version = [string]$manifest.version_number
if ($manifest.name -cne $name -or $version -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') {
    throw 'Expected the repository package name and a three-part version.'
}
[xml]$project = Get-Content -LiteralPath "$source/$name.csproj" -Raw
$dll = [Reflection.AssemblyName]::GetAssemblyName("$source/$name.dll")
if ($project.Project.PropertyGroup.Version -cne $version -or $dll.Name -cne $name -or $dll.Version.ToString(3) -cne $version) {
    throw "The project, manifest and release DLL must all be $name $version."
}
# Verify the shipped DLL without loading Unity or executing the plugin.
$stream = [IO.File]::OpenRead("$source/$name.dll")
$pe = $null
try {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    $reader = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    foreach ($handle in $reader.MemberReferences) {
        $member = $reader.GetMemberReference($handle)
        if ($reader.GetString($member.Name) -in 'get_ManagerObject', 'ManagerObject') {
            throw 'Plugins must not depend on the BepInEx manager object.'
        }
    }
    $entriesFound = 0
    foreach ($handle in $reader.TypeDefinitions) {
        $type = $reader.GetTypeDefinition($handle)
        if ($type.BaseType.Kind -ne 'TypeReference') { continue }
        $base = $reader.GetTypeReference([System.Reflection.Metadata.TypeReferenceHandle]$type.BaseType)
        if ($reader.GetString($base.Name) -ne 'BaseUnityPlugin') { continue }
        $entriesFound++
        $methods = foreach ($method in $type.GetMethods()) { $reader.GetString($reader.GetMethodDefinition($method).Name) }
        if ('Awake' -notin $methods -or ($methods -match '^(Start|Update|LateUpdate|FixedUpdate|OnEnable|OnDisable|OnDestroy|OnGUI|OnApplicationQuit)$')) {
            throw 'Use Awake for plugin initialization. Put ongoing work on a separate component.'
        }
    }
    if ($entriesFound -ne 1) { throw "Expected one BepInEx entry point for $name." }
} finally {
    if ($pe) { $pe.Dispose() }
    $stream.Dispose()
}

$code = Get-Content -LiteralPath "$source/CookiesScrapsBase.cs" -Raw
if ($code -cnotmatch ('const\s+string\s+(?:modVersion|Version)\s*=\s*"' + [regex]::Escape($version) + '"')) {
    throw "The source plugin version must be $version."
}
if ($manifest.description.Length -gt 250) { throw 'The Thunderstore description exceeds 250 characters.' }
$entries = [ordered]@{}
foreach ($file in 'manifest.json', 'README.md', 'CHANGELOG.md', 'icon.png') { $entries[$file] = "$source/$file" }
$entries['LICENSE'] = "$source/LICENSE"
$prefix = "BepInEx/plugins/$name"
$entries["$prefix/$name.dll"] = "$source/$name.dll"
$lists = @(Get-ChildItem -LiteralPath "$source/scraps" -File -Filter '*.json' | Sort-Object Name)
if (!$lists.Count) { throw 'No skin definitions.' }
foreach ($list in $lists) {
    $entries["$prefix/scraps/$($list.Name)"] = $list.FullName
    foreach ($skin in (Get-Content -LiteralPath $list.FullName -Raw | ConvertFrom-Json)) {
        $texture = $skin.texture
        if ($texture -notmatch '^[^/\\:]+\.png$') { throw "Invalid skin texture $texture" }
        $entries["$prefix/scraps/$texture"] = "$source/scraps/$texture"
    }
}
# Stock hotbar tiles are selected by the SHA-256 of the encoded texture.
$registry = Get-Content -LiteralPath "$source/CookiesScrapsBase.cs" -Raw
foreach ($path in $entries.Values) {
    if ($path -notlike '*.png' -or $path -like '*icon.png') { continue }
    if (!$registry.Contains((Get-FileHash -LiteralPath $path).Hash)) {
        throw "Missing stock hotbar fingerprint for $path. Refresh the tile mapping."
    }
}

if ((Get-Item -LiteralPath "$source/rotated.png").Length -gt 60KB) { throw "Check lossless compression of the rotated icon atlas." }

# Count embedded art as well as loose files. Review the budget when adding new artwork.
$art = @($entries.Values | Where-Object { $_ -like '*.png' }) + "$source/hotbar.png", "$source/rotated.png", "$source/JackGlow.png", "$source/JackProGlow.png"
$pngBytes = ($art | ForEach-Object { (Get-Item -LiteralPath $_).Length } | Measure-Object -Sum).Sum
# Keep the listing icon independent of the in-game texture budget.
$iconBytes = (Get-Item -LiteralPath "$source/icon.png").Length
if ($iconBytes -gt 64KB) { throw "Icon exceeds 64 KiB. Check lossless compression." }
if (($pngBytes - $iconBytes) -gt 340KB) { throw "Scrap textures exceed 340 KiB. Check lossless compression." }

foreach ($path in $entries.Values) {
    $file = Get-Item -LiteralPath $path -Force
    if ($file.PSIsContainer -or $file.Length -eq 0 -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Invalid package input $path"
    }
}
$icon = [IO.File]::ReadAllBytes("$source/icon.png")
if ([BitConverter]::ToString($icon, 0, 8) -ne '89-50-4E-47-0D-0A-1A-0A' -or
    [BitConverter]::ToString($icon, 16, 8) -ne '00-00-01-00-00-00-01-00') {
    throw 'Thunderstore requires a 256 by 256 PNG icon.'
}

$compression = if ([Enum]::GetNames([IO.Compression.CompressionLevel]) -contains 'SmallestSize') { [IO.Compression.CompressionLevel]::SmallestSize } else { [IO.Compression.CompressionLevel]::Optimal }
$out = Join-Path $source 'dist'
[IO.Directory]::CreateDirectory($out) | Out-Null
$path = Join-Path $out "ChocolateCookies-$name-$version.zip"
$stage = Join-Path $out ([IO.Path]::GetRandomFileName())
try {
    $zip = [IO.Compression.ZipFile]::Open($stage, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $entries.GetEnumerator()) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, $entry.Value, $entry.Key, $compression) | Out-Null
        }
    } finally { $zip.Dispose() }
    [IO.File]::Move($stage, $path, $true)
} finally {
    if ([IO.File]::Exists($stage)) { [IO.File]::Delete($stage) }
}

# tcli uploads this exact ZIP. Keep manifest.json as the only source of metadata.
$metadata = @(
    '[config]'
    'schemaVersion = "0.0.1"'
    '[package]'
    'namespace = "ChocolateCookies"'
    "name = " + (ConvertTo-Json $name -Compress)
    "versionNumber = " + (ConvertTo-Json $version -Compress)
    "description = " + (ConvertTo-Json $manifest.description -Compress)
    "websiteUrl = " + (ConvertTo-Json $manifest.website_url -Compress)
    'containsNsfwContent = false'
    '[package.dependencies]'
    foreach ($dependency in $manifest.dependencies) {
        if ($dependency -cnotmatch '^([A-Za-z0-9_]+-[A-Za-z0-9_]+)-(\d+\.\d+\.\d+)$' -or
            $Matches[1] -ieq "ChocolateCookies-$name") { throw "Invalid dependency $dependency" }
        '"{0}" = "{1}"' -f $Matches[1], $Matches[2]
    }
    '[build]'
    'icon = "../icon.png"'
    'readme = "../README.md"'
    'outdir = "./build"'
    foreach ($entry in $entries.GetEnumerator()) {
        if ($entry.Key -in 'manifest.json', 'README.md', 'CHANGELOG.md', 'icon.png') { continue }
        $relative = [IO.Path]::GetRelativePath($source, $entry.Value).Replace('\', '/')
        '[[build.copy]]'
        "source = " + (ConvertTo-Json "../$relative" -Compress)
        "target = " + (ConvertTo-Json $entry.Key -Compress)
    }
    '[publish]'
    'repository = "https://thunderstore.io"'
    'communities = ["lethal-company"]'
    '[publish.categories]'
    'lethal-company = ["mods", "clientside", "serverside", "cosmetics", "asset-replacements", "ai-generated"]'
)
Set-Content -LiteralPath "$out/thunderstore.toml" -Value $metadata -Encoding utf8NoBOM
Write-Host "Created $path with $($entries.Count) files."

param(
    [string]$Version = '1.0.0',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'release')
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
if ($Version -notmatch '^\d+\.\d+\.\d+([-.][0-9A-Za-z.-]+)?$') {
    throw "Invalid version: $Version"
}
if (-not (Test-Path -LiteralPath (Join-Path $dist 'ScreenSplitMirror.exe'))) {
    throw 'Run build.ps1 before release.ps1.'
}

$releaseRoot = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $releaseRoot -Force | Out-Null

function New-StagingDirectory([string]$path) {
    $resolvedRelease = [IO.Path]::GetFullPath($releaseRoot)
    $resolvedPath = [IO.Path]::GetFullPath($path)
    if (-not $resolvedPath.StartsWith(
            $resolvedRelease + [IO.Path]::DirectorySeparatorChar,
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "Invalid staging path: $path"
    }
    if (Test-Path -LiteralPath $resolvedPath) {
        Remove-Item -LiteralPath $resolvedPath -Recurse -Force
    }
    New-Item -ItemType Directory -Path $resolvedPath -Force | Out-Null
}

function Copy-DirectoryContents([string]$source, [string]$destination) {
    if (-not (Test-Path -LiteralPath $source)) { throw "Missing directory: $source" }
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    foreach ($file in Get-ChildItem -LiteralPath $source -File -Recurse) {
        $relative = $file.FullName.Substring($source.Length).TrimStart([char[]]@('\', '/'))
        $target = Join-Path $destination $relative
        $parent = Split-Path -Parent $target
        if (-not (Test-Path -LiteralPath $parent)) {
            New-Item -ItemType Directory -Path $parent -Force | Out-Null
        }
        Copy-Item -LiteralPath $file.FullName -Destination $target -Force
    }
}

function New-ZipAndChecksum([string]$staging, [string]$zipPath) {
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    Compress-Archive -LiteralPath $staging -DestinationPath $zipPath -CompressionLevel Optimal
    $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $checksum = $zipPath + '.sha256'
    Set-Content -LiteralPath $checksum -Value ($hash + '  ' + (Split-Path -Leaf $zipPath)) -Encoding Ascii
    return [pscustomobject]@{
        Path = $zipPath
        ChecksumPath = $checksum
        SHA256 = $hash
        Length = (Get-Item -LiteralPath $zipPath).Length
    }
}

$commonNotices = @(
    'LICENSE',
    'THIRD_PARTY_NOTICES.md',
    'LICENSE-SharpDX.txt',
    'LICENSE-VirtualDisplayDriver.txt',
    'LICENSE-nefcon.txt'
)
$releaseDocs = @(
    'README.md',
    'README.zh-CN.md',
    'RELEASE_NOTES.md',
    'RELEASE_NOTES.en.md',
    'PUBLISHING.zh-CN.md'
)

# 1) Offline installer package for another Windows x64 computer.
$packageName = "ScreenSplitMirror-v$Version-win-x64"
$offlineStaging = Join-Path $releaseRoot $packageName
New-StagingDirectory $offlineStaging
Copy-DirectoryContents $dist (Join-Path $offlineStaging 'dist')
Copy-DirectoryContents (Join-Path $root 'dependencies') (Join-Path $offlineStaging 'dependencies')
Copy-DirectoryContents (Join-Path $root 'config') (Join-Path $offlineStaging 'config')
foreach ($name in @('install.ps1', 'install.cmd') + $releaseDocs + $commonNotices) {
    $source = Join-Path $root $name
    if (-not (Test-Path -LiteralPath $source)) { throw "Missing release file: $name" }
    Copy-Item -LiteralPath $source -Destination (Join-Path $offlineStaging $name) -Force
}
Set-Content -LiteralPath (Join-Path $offlineStaging 'VERSION.txt') -Value $Version -Encoding Ascii
$offlineZip = Join-Path $releaseRoot ($packageName + '.zip')
$offlineResult = New-ZipAndChecksum $offlineStaging $offlineZip
Remove-Item -LiteralPath $offlineStaging -Recurse -Force

# 2) Complete source archive suitable for GitHub/Gitee repository or Release assets.
$sourceName = "ScreenSplitMirror-v$Version-source"
$sourceStaging = Join-Path $releaseRoot $sourceName
New-StagingDirectory $sourceStaging
foreach ($directory in @('src', 'lib', 'dependencies', 'config')) {
    Copy-DirectoryContents (Join-Path $root $directory) (Join-Path $sourceStaging $directory)
}
$sourceRootFiles = @(
    '.gitignore',
    'build.ps1',
    'install.ps1',
    'install.cmd',
    'release.ps1'
) + $releaseDocs + $commonNotices
foreach ($name in $sourceRootFiles) {
    $source = Join-Path $root $name
    if (-not (Test-Path -LiteralPath $source)) { throw "Missing source release file: $name" }
    Copy-Item -LiteralPath $source -Destination (Join-Path $sourceStaging $name) -Force
}
Set-Content -LiteralPath (Join-Path $sourceStaging 'VERSION.txt') -Value $Version -Encoding Ascii
$sourceZip = Join-Path $releaseRoot ($sourceName + '.zip')
$sourceResult = New-ZipAndChecksum $sourceStaging $sourceZip
Remove-Item -LiteralPath $sourceStaging -Recurse -Force

$sumsPath = Join-Path $releaseRoot 'SHA256SUMS.txt'
$sums = @(
    ($offlineResult.SHA256 + '  ' + (Split-Path -Leaf $offlineResult.Path)),
    ($sourceResult.SHA256 + '  ' + (Split-Path -Leaf $sourceResult.Path))
)
Set-Content -LiteralPath $sumsPath -Value $sums -Encoding Ascii

@($offlineResult, $sourceResult) |
    ForEach-Object {
        [pscustomobject]@{
            File = Split-Path -Leaf $_.Path
            Bytes = $_.Length
            SHA256 = $_.SHA256
            Path = $_.Path
        }
    } |
    Format-Table -AutoSize
Get-Item -LiteralPath $sumsPath | Select-Object Name, Length, FullName | Format-Table -AutoSize

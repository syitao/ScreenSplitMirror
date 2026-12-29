param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw "C# compiler not found: $csc" }

$lib = Join-Path $PSScriptRoot 'lib'
$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }
if (-not $sources) { throw 'No source files found.' }

New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$exe = Join-Path $OutputDirectory 'ScreenSplitMirror.exe'

$references = @(
    (Join-Path $framework 'System.dll'),
    (Join-Path $framework 'System.Core.dll'),
    (Join-Path $framework 'System.Drawing.dll'),
    (Join-Path $framework 'System.Windows.Forms.dll'),
    (Join-Path $lib 'SharpDX.dll'),
    (Join-Path $lib 'SharpDX.Mathematics.dll'),
    (Join-Path $lib 'SharpDX.DXGI.dll'),
    (Join-Path $lib 'SharpDX.Direct3D11.dll')
)

$arguments = @()
$arguments += '/nologo'
$arguments += '/target:winexe'
$arguments += '/platform:x64'
$arguments += '/optimize+'
$arguments += '/debug-'
$arguments += "/out:$exe"
foreach ($reference in $references) { $arguments += "/r:$reference" }
$arguments += $sources

& $csc @arguments
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE" }

foreach ($name in @('SharpDX.dll', 'SharpDX.Mathematics.dll', 'SharpDX.DXGI.dll', 'SharpDX.Direct3D11.dll')) {
    Copy-Item -LiteralPath (Join-Path $lib $name) -Destination (Join-Path $OutputDirectory $name) -Force
}

$license = Join-Path $PSScriptRoot 'LICENSE-SharpDX.txt'
if (Test-Path -LiteralPath $license) {
    Copy-Item -LiteralPath $license -Destination (Join-Path $OutputDirectory 'SharpDX-LICENSE.txt') -Force
}

Get-ChildItem -LiteralPath $OutputDirectory -File | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize

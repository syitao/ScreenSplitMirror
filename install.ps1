param(
    [switch]$SkipDriver,
    [switch]$CreateDesktopShortcut,
    [switch]$AutoStart
)

$ErrorActionPreference = 'Stop'

function Test-IsAdministrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not (Test-IsAdministrator) -and -not $SkipDriver) {
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
    if ($SkipDriver) { $argList += '-SkipDriver' }
    if ($CreateDesktopShortcut) { $argList += '-CreateDesktopShortcut' }
    if ($AutoStart) { $argList += '-AutoStart' }
    $elevated = Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argList -PassThru -Wait
    exit $elevated.ExitCode
}

$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$deps = Join-Path $root 'dependencies'
$configSource = Join-Path $root 'config\vdd_settings.xml'
$driverBase = 'C:\VirtualDisplayDriver'

if (-not (Test-Path -LiteralPath (Join-Path $dist 'ScreenSplitMirror.exe'))) {
    throw "Missing build output: $dist\ScreenSplitMirror.exe. Run build.ps1 first."
}

if (-not $SkipDriver) {
    $vddDevices = @(Get-PnpDevice -PresentOnly -Class Display -ErrorAction SilentlyContinue |
        Where-Object { @($_.HardwareID) -contains 'Root\MttVDD' })
    $vddReady = @($vddDevices | Where-Object { $_.Status -eq 'OK' }).Count -gt 0

    if (-not $vddReady) {
        $driverZip = Join-Path $deps 'VirtualDisplayDriver-25.7.23-x64.zip'
        $nefconZip = Join-Path $deps 'nefcon_v1.17.40.zip'
        if (-not (Test-Path -LiteralPath $driverZip)) { throw "Missing dependency: $driverZip" }
        if (-not (Test-Path -LiteralPath $nefconZip)) { throw "Missing dependency: $nefconZip" }

        $driverHash = (Get-FileHash -LiteralPath $driverZip -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($driverHash -ne 'e24210692b442b39af763536330ce78b423f19342b7a7792c26de3944e418b3a') {
            throw 'Virtual Display Driver package checksum mismatch.'
        }
        $nefHash = (Get-FileHash -LiteralPath $nefconZip -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($nefHash -ne '812bae7ed7dfb7d6d2284bc7de2f8ccebc92ed2a0b1ae893c53b337096e50c1a') {
            throw 'nefcon package checksum mismatch.'
        }

        $inspectRoot = Join-Path ([IO.Path]::GetTempPath()) 'ScreenSplitMirror-driver-package'
        if (Test-Path -LiteralPath $inspectRoot) { Remove-Item -LiteralPath $inspectRoot -Recurse -Force }
        New-Item -ItemType Directory -Path $inspectRoot -Force | Out-Null
        Expand-Archive -LiteralPath $driverZip -DestinationPath (Join-Path $inspectRoot 'driver') -Force
        Expand-Archive -LiteralPath $nefconZip -DestinationPath (Join-Path $inspectRoot 'nefcon') -Force

        $pkg = Get-ChildItem -LiteralPath (Join-Path $inspectRoot 'driver') -Recurse -Filter 'MttVDD.inf' | Select-Object -First 1
        if (-not $pkg) { throw 'MttVDD.inf not found in driver package.' }
        $pkgDir = $pkg.DirectoryName
        foreach ($name in @('MttVDD.dll', 'mttvdd.cat')) {
            $sig = Get-AuthenticodeSignature -LiteralPath (Join-Path $pkgDir $name)
            if ($sig.Status -ne 'Valid') { throw "Invalid driver signature: $name ($($sig.Status))" }
        }
        $nef = Join-Path $inspectRoot 'nefcon\x64\nefconc.exe'
        if (-not (Test-Path -LiteralPath $nef)) { throw 'nefconc.exe not found in nefcon package.' }
        $nefBinHash = (Get-FileHash -LiteralPath $nef -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($nefBinHash -ne 'dd5d6ee28800a328bae8cdfc3809d38e47e10eb7755d1845255ca9067a32dd0a') {
            throw 'nefcon binary checksum mismatch.'
        }

        if (-not (Test-Path -LiteralPath $driverBase)) { New-Item -ItemType Directory -Path $driverBase -Force | Out-Null }
        foreach ($file in Get-ChildItem -LiteralPath $pkgDir -File) {
            if ($file.Name -ieq 'vdd_settings.xml') { continue }
            Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $driverBase $file.Name) -Force
        }
    }

    if (-not (Test-Path -LiteralPath $driverBase)) { New-Item -ItemType Directory -Path $driverBase -Force | Out-Null }
    if (-not (Test-Path -LiteralPath $configSource)) { throw "Missing VDD config: $configSource" }
    $existingConfig = Join-Path $driverBase 'vdd_settings.xml'
    $needsRestart = $false
    if (Test-Path -LiteralPath $existingConfig) {
        $oldHash = (Get-FileHash -LiteralPath $existingConfig -Algorithm SHA256).Hash
        $newHash = (Get-FileHash -LiteralPath $configSource -Algorithm SHA256).Hash
        if ($oldHash -ne $newHash) {
            Copy-Item -LiteralPath $existingConfig -Destination ($existingConfig + '.bak-' + (Get-Date -Format 'yyyyMMddHHmmss')) -Force
            Copy-Item -LiteralPath $configSource -Destination $existingConfig -Force
            $needsRestart = $true
        }
    } else {
        Copy-Item -LiteralPath $configSource -Destination $existingConfig -Force
        $needsRestart = $true
    }
    $regPath = 'HKLM:\SOFTWARE\MikeTheTech\VirtualDisplayDriver'
    New-Item -Path $regPath -Force | Out-Null
    Set-ItemProperty -LiteralPath $regPath -Name VDDPATH -Value $driverBase -Force

    if (-not $vddReady) {
        if (-not $SkipDriver) {
            $inf = Join-Path (Join-Path $inspectRoot 'driver') 'MttVDD.inf'
            if (-not (Test-Path -LiteralPath $inf)) { $inf = Join-Path $pkgDir 'MttVDD.inf' }
            $nefExe = Join-Path $inspectRoot 'nefcon\x64\nefconc.exe'
            $installOut = @(& $nefExe install $inf 'Root\MttVDD' --no-duplicates --remove-duplicates 2>&1)
            if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 3010) { throw "Driver install failed (exit $LASTEXITCODE): $($installOut -join ' ')" }
        }
    } elseif ($needsRestart) {
        $vdd = Get-PnpDevice -PresentOnly -Class Display -ErrorAction SilentlyContinue |
            Where-Object { @($_.HardwareID) -contains 'Root\MttVDD' } | Select-Object -First 1
        if ($vdd) { & pnputil.exe /restart-device $vdd.InstanceId | Out-Null }
    }

    Start-Sleep -Seconds 2
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = 'DisplaySwitch.exe'
        $psi.Arguments = '/extend'
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
        [void][System.Diagnostics.Process]::Start($psi)
    } catch {}
}

# Install the application under the current user's local programs directory.
$installDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\ScreenSplitMirror'
New-Item -ItemType Directory -Path $installDir -Force | Out-Null
foreach ($file in Get-ChildItem -LiteralPath $dist -File) {
    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $installDir $file.Name) -Force
}
$exe = Join-Path $installDir 'ScreenSplitMirror.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw "Installed executable missing: $exe" }

$shell = New-Object -ComObject WScript.Shell
$isChinese = [Globalization.CultureInfo]::CurrentUICulture.TwoLetterISOLanguageName -eq 'zh'
$appDisplayName = if ($isChinese) { '分屏助手' } else { 'SreenSplit' }
function New-Shortcut([string]$path) {
    $shortcut = $shell.CreateShortcut($path)
    $shortcut.TargetPath = $exe
    $shortcut.WorkingDirectory = $installDir
    $shortcut.IconLocation = "$exe,0"
    $shortcut.Description = if ($isChinese) {
        '在同一块物理屏上并排显示并操作两个独立桌面'
    } else {
        'Two independent Windows desktops side by side on one physical display'
    }
    $shortcut.Save()
}

$startMenuDir = [Environment]::GetFolderPath('Programs')
$desktopDir = [Environment]::GetFolderPath('Desktop')
$startupDir = [Environment]::GetFolderPath('Startup')
foreach ($legacyName in @('屏幕二分镜像.lnk', '双桌面分屏.lnk', 'Dual Desktop.lnk')) {
    if (Test-Path -LiteralPath $startMenuDir) {
        Remove-Item -LiteralPath (Join-Path $startMenuDir $legacyName) -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $desktopDir) {
        Remove-Item -LiteralPath (Join-Path $desktopDir $legacyName) -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $startupDir) {
        Remove-Item -LiteralPath (Join-Path $startupDir $legacyName) -Force -ErrorAction SilentlyContinue
    }
}

$shortcutFileName = "$appDisplayName.lnk"
$startMenuLink = Join-Path $startMenuDir $shortcutFileName
New-Shortcut $startMenuLink

if ($CreateDesktopShortcut) {
    New-Shortcut (Join-Path $desktopDir $shortcutFileName)
}
if ($AutoStart) {
    New-Shortcut (Join-Path $startupDir $shortcutFileName)
}

[pscustomobject]@{
    InstalledExe = $exe
    StartMenuShortcut = $startMenuLink
    DriverBase = $driverBase
    DriverSkipped = [bool]$SkipDriver
} | Format-List

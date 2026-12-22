#Requires -Version 5.1
param([switch]$FromSettings)
$ErrorActionPreference = 'Stop'

try {
    $folder = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\USBGauge'
    $exe = Join-Path $folder 'USBGauge.exe'
    $menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'USB Gauge.lnk'
    $apps = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\USBGauge.exe'
    $entry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\USBGauge'
    $settings = 'HKCU:\Software\USBGauge'

    if (!(Test-Path -LiteralPath $entry)) {
        Write-Output 'USB Gauge is not registered for this user.'
        return
    }
    if ((Get-Item -LiteralPath $entry).GetValue('InstallLocation') -ne $folder) {
        throw 'A different USBGauge installation is registered in Windows.'
    }
    if ((Test-Path -LiteralPath $folder) -and
        ((Get-Item -LiteralPath $folder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing to uninstall from a linked directory at $folder"
    }
    if (Get-Process -Name USBGauge -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
        throw 'Close USB Gauge, then run Uninstall again.'
    }

    # Only remove our two files. Leave any other contents in the installation folder.
    foreach ($path in @($exe, (Join-Path $folder 'uninstall.ps1'))) {
        if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }
    }
    if ((Test-Path -LiteralPath $folder) -and !(Get-ChildItem -LiteralPath $folder -Force)) {
        [IO.Directory]::Delete($folder, $false)
    }
    if (Test-Path -LiteralPath $menu) {
        $shell = New-Object -ComObject WScript.Shell
        if ($shell.CreateShortcut($menu).TargetPath -eq $exe) { [IO.File]::Delete($menu) }
    }
    if ((Test-Path -LiteralPath $apps) -and (Get-Item -LiteralPath $apps).GetValue('') -eq $exe) {
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($apps.Substring(6), $false)
    }
    # DeleteSubKey never recurses into unexpected child keys.
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($settings.Substring(6), $false)
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey($entry.Substring(6), $false)
    Write-Output 'USB Gauge was uninstalled.'
}
catch {
    if ($FromSettings) {
        $shell = New-Object -ComObject WScript.Shell
        $shell.Popup($_.Exception.Message, 0, 'USB Gauge', 16) | Out-Null
    }
    throw
}

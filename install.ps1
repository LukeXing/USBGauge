#Requires -Version 5.1
$ErrorActionPreference = 'Stop'

$binary = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'dist\USBGauge.exe')
$remover = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'uninstall.ps1')
$folder = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\USBGauge'
$exe = Join-Path $folder 'USBGauge.exe'
$uninstaller = Join-Path $folder 'uninstall.ps1'
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'USB Gauge.lnk'
$apps = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\USBGauge.exe'
$entry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\USBGauge'

# Preflight before copying anything. Never claim someone else's shortcut or registration.
if (Get-Process -Name USBGauge -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
    throw 'Close USB Gauge before installing this update.'
}
if ((Test-Path -LiteralPath $folder) -and
    ((Get-Item -LiteralPath $folder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw "Refusing to install into a linked directory at $folder"
}
if ((Test-Path -LiteralPath $apps) -and (Get-Item -LiteralPath $apps).GetValue('') -ne $exe) {
    throw 'The USBGauge.exe App Paths entry already points to another application.'
}
$registered = Test-Path -LiteralPath $entry
if ($registered -and (Get-Item -LiteralPath $entry).GetValue('InstallLocation') -ne $folder) {
    throw 'A different USBGauge installation is registered in Windows.'
}
foreach ($file in @($binary, $remover)) {
    $target = Join-Path $folder $file.Name
    if (Test-Path -LiteralPath $target) {
        $item = Get-Item -LiteralPath $target -Force
        if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            (!$registered -and (Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash)) {
            throw "Refusing to replace an unrecognized file at $target"
        }
    }
}
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($menu)
if ((Test-Path -LiteralPath $menu) -and $shortcut.TargetPath -ne $exe) {
    throw "Another shortcut already exists at $menu"
}

[IO.Directory]::CreateDirectory($folder) | Out-Null
Copy-Item -LiteralPath $binary.FullName -Destination $exe -Force
Copy-Item -LiteralPath $remover.FullName -Destination $uninstaller -Force
$shortcut.TargetPath = $exe
$shortcut.Arguments = ''
$shortcut.WorkingDirectory = $folder
$shortcut.IconLocation = "$exe,0"
$shortcut.Description = 'See connected USB devices and their battery levels'
$shortcut.Save()

if (!(Test-Path -LiteralPath $apps)) { New-Item -Path $apps | Out-Null }
Set-Item -LiteralPath $apps -Value $exe

$powershell = Join-Path ([Environment]::SystemDirectory) 'WindowsPowerShell\v1.0\powershell.exe'
$properties = @{
    DisplayName = 'USB Gauge'
    DisplayVersion = '1.0.0'
    DisplayIcon = "$exe,0"
    InstallLocation = $folder
    UninstallString = '"{0}" -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File "{1}" -FromSettings' -f $powershell, $uninstaller
    EstimatedSize = [int][Math]::Ceiling(($binary.Length + $remover.Length) / 1KB)
    NoModify = 1
    NoRepair = 1
}
if (!$registered) { New-Item -Path $entry | Out-Null }
foreach ($name in $properties.Keys) {
    $type = if ($properties[$name] -is [int]) { 'DWord' } else { 'String' }
    New-ItemProperty -LiteralPath $entry -Name $name -Value $properties[$name] -PropertyType $type -Force | Out-Null
}
Write-Output "Installed USB Gauge at $exe"
Write-Output 'Open USB Gauge from Start, or press Win+R and enter usbgauge.'

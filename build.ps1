#Requires -Version 5.1
param([switch]$Tests)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
function Invoke-GaugeCompiler {
    & $compiler /nologo /optimize+ /codepage:65001 /warn:4 /warnaserror+ /r:System.Drawing.dll /r:System.Windows.Forms.dll @args
    if ($LASTEXITCODE -ne 0) { throw 'USB Gauge build failed.' }
}
Push-Location -LiteralPath $PSScriptRoot
try {
    foreach ($path in @('build', 'dist')) {
        if (!(Test-Path -LiteralPath $path)) { New-Item -ItemType Directory -Path $path | Out-Null }
    }
    Invoke-GaugeCompiler /out:build\MakeIcon.exe src\Art.cs tools\Icon.cs
    & .\build\MakeIcon.exe build\USBGauge.ico
    if ($LASTEXITCODE -ne 0) { throw 'Icon generation failed.' }
    $common = @('/win32manifest:tools\app.manifest', '/win32icon:build\USBGauge.ico', 'src\*.cs')
    Invoke-GaugeCompiler /target:winexe /out:dist\USBGauge.exe @common
    if ($Tests) {
        Invoke-GaugeCompiler /main:USBGauge.Checks /out:build\Checks.exe @common tests\Checks.cs
        & .\build\Checks.exe
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
    Get-Item -LiteralPath 'dist\USBGauge.exe' | Select-Object FullName, Length
}
finally { Pop-Location }

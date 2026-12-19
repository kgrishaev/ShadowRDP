# Сборка Shadow RDP: ShadowRDP.exe, установщик ShadowRDP-Setup.exe и файл контрольной суммы для релиза GitHub.
# Запуск:  powershell -ExecutionPolicy Bypass -File .\build.ps1
# Отладка: powershell -ExecutionPolicy Bypass -File .\build.ps1 -DebugBuild
param(
    [switch]$DebugBuild
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$Version = '1.4.1.0'

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw 'Не найден компилятор csc.exe (.NET Framework 4.x).'
}

$verFile = Join-Path $PSScriptRoot 'src\VersionInfo.g.cs'
@"
using System.Reflection;
[assembly: AssemblyVersion("$Version")]
[assembly: AssemblyFileVersion("$Version")]
"@ | Set-Content -Encoding utf8 $verFile

$appMeta = Join-Path $PSScriptRoot 'src\AppMeta.g.cs'
@"
using System.Reflection;
[assembly: AssemblyTitle("Shadow RDP")]
"@ | Set-Content -Encoding utf8 $appMeta

try {
    Get-Process ShadowRDP -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -eq (Join-Path $PSScriptRoot 'ShadowRDP.exe') } |
        Stop-Process -Force

    $opt = @()
    if ($DebugBuild) { $opt += '/debug+'; $opt += '/define:DEBUG' }
    else { $opt += '/optimize+' }

    $refs = @(
        '/r:System.Windows.Forms.dll',
        '/r:System.Drawing.dll',
        '/r:System.Management.dll',
        '/r:System.DirectoryServices.dll',
        '/r:System.Xml.dll',
        '/r:System.Web.Extensions.dll'
    )
    $sources = @(Get-ChildItem -Path (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object { "src\$($_.Name)" })

    $appArgs = @('/nologo', '/target:winexe', '/win32icon:app.ico', '/win32manifest:app.manifest', '/out:ShadowRDP.exe') + $opt + $refs + $sources
    & $csc @appArgs
    if ($LASTEXITCODE -ne 0) { throw 'Сборка ShadowRDP.exe не удалась' }

    $setupArgs = @('/nologo', '/target:winexe', '/win32icon:app.ico', '/win32manifest:app.manifest', '/out:ShadowRDP-Setup.exe', '/resource:ShadowRDP.exe,payload.exe') + $opt + @('/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', 'Setup.cs', 'src\VersionInfo.g.cs')
    & $csc @setupArgs
    if ($LASTEXITCODE -ne 0) { throw 'Сборка установщика не удалась' }

    $hash = (Get-FileHash ShadowRDP.exe -Algorithm SHA256).Hash.ToLower()
    "$hash *ShadowRDP.exe" | Set-Content -Encoding ascii ShadowRDP.exe.sha256
    $ver = (Get-Item ShadowRDP.exe).VersionInfo.FileVersion
    Write-Host "Готово. Версия $ver$(if ($DebugBuild) { ' (DEBUG)' })"
    Write-Host "  ShadowRDP.exe, ShadowRDP-Setup.exe, ShadowRDP.exe.sha256"
    Write-Host "Для обновлений: создайте релиз GitHub с тегом v$($ver -replace '\.0$','') и приложите ShadowRDP.exe, ShadowRDP.exe.sha256 (и при желании ShadowRDP-Setup.exe)."
}
finally {
    Remove-Item $verFile, $appMeta -ErrorAction SilentlyContinue
}

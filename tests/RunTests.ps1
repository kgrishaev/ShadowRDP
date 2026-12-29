# Запуск юнит-тестов Shadow RDP без внешних зависимостей (через csc.exe).
# Запуск: powershell -ExecutionPolicy Bypass -File .\tests\RunTests.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw 'Не найден компилятор csc.exe (.NET Framework 4.x).'
}

$outExe = Join-Path $env:TEMP ("ShadowRDP.Tests." + [Guid]::NewGuid().ToString("N").Substring(0, 8) + ".exe")
try {
    $refs = @(
        '/r:System.Windows.Forms.dll',
        '/r:System.Drawing.dll',
        '/r:System.Management.dll',
        '/r:System.DirectoryServices.dll',
        '/r:System.Xml.dll',
        '/r:System.Web.Extensions.dll'
    )
    $sources = @(Get-ChildItem -Path (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object { "src\$($_.Name)" })
    $sources += 'tests\CoreTests.cs'

    $argsList = @('/nologo', '/target:exe', '/main:TestRunner', "/out:$outExe") + $refs + $sources
    & $csc @argsList
    if ($LASTEXITCODE -ne 0) { throw 'Сборка тестов не удалась' }

    & $outExe
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
finally {
    Remove-Item $outExe -ErrorAction SilentlyContinue
}

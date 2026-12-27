$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path $compiler)) { throw 'csc.exe not found (.NET Framework).' }

$distDir = Join-Path $PSScriptRoot 'dist'
$outExe = Join-Path $distDir 'AutoColor.exe'
$iconPath = Join-Path $PSScriptRoot 'icon.ico'
$manifestPath = Join-Path $PSScriptRoot 'app.manifest'
$sourcePath = Join-Path $PSScriptRoot 'AutoColor.cs'

New-Item -ItemType Directory -Force -Path $distDir | Out-Null
& $compiler /nologo /warn:4 /target:winexe /optimize+ "/out:$outExe" "/win32icon:$iconPath" "/win32manifest:$manifestPath" /r:System.Windows.Forms.dll /r:System.Drawing.dll $sourcePath
if ($LASTEXITCODE -ne 0) { throw "csc failed: $LASTEXITCODE" }
Write-Host "OK: $outExe"

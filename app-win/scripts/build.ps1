<#
.SYNOPSIS
  Build Freefall.exe and freefall-client.exe into app-win/build/.
#>
param(
    [ValidateSet("Release", "Debug")]
    [string]$Config = "Release",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$AppWinDir = Split-Path -Parent $PSScriptRoot
$Sln = Join-Path $AppWinDir "Freefall.sln"
$OutDir = Join-Path $AppWinDir "build"

if (-not $SkipTests) {
    Write-Host "==> dotnet test ($Config)"
    & dotnet test $Sln -c $Config
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host "==> dotnet build ($Config)"
& dotnet build (Join-Path $AppWinDir "src\Freefall.App\Freefall.App.csproj") -c $Config --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& dotnet build (Join-Path $AppWinDir "src\Freefall.Cli\Freefall.Cli.csproj") -c $Config --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (Test-Path $OutDir) {
    Remove-Item -Recurse -Force $OutDir
}
New-Item -ItemType Directory -Path $OutDir | Out-Null

$AppBin = Join-Path $AppWinDir "src\Freefall.App\bin\$Config\net10.0-windows"
$CliBin = Join-Path $AppWinDir "src\Freefall.Cli\bin\$Config\net10.0-windows"

Copy-Item -Path (Join-Path $AppBin "*") -Destination $OutDir -Recurse -Force
Copy-Item -Path (Join-Path $CliBin "freefall-client.*") -Destination $OutDir -Force

Write-Host "==> done: $OutDir\Freefall.exe  $OutDir\freefall-client.exe"

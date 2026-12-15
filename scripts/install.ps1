<#
.SYNOPSIS
  From a fresh clone to a working Freefall Windows app in one command.
.DESCRIPTION
  Supports both PowerShell flags (-DebugBuild, -BrainOnly, -OpenApp) and
  CLI-style flags (--debug, --brain, --open, --help).
#>
[CmdletBinding()]
param(
    [switch]$DebugBuild,
    [switch]$BrainOnly,
    [switch]$OpenApp,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot

$Config = if ($DebugBuild) { "Debug" } else { "Release" }
$BuildApp = -not $BrainOnly
$OpenAfter = [bool]$OpenApp

if ($ExtraArgs) {
    foreach ($arg in $ExtraArgs) {
        switch ($arg) {
            "--debug" { $Config = "Debug" }
            "--brain" { $BuildApp = $false }
            "--open"  { $OpenAfter = $true }
            "-h"      { Get-Help $MyInvocation.MyCommand.Path; exit 0 }
            "--help"  { Get-Help $MyInvocation.MyCommand.Path; exit 0 }
            default   { throw "Unknown option: $arg (use --debug, --brain, --open, --help)" }
        }
    }
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()
Write-Host ""
Write-Host "==> Python brain (.venv)"

$Venv = Join-Path $Root ".venv"
$VenvPy = Join-Path $Venv "Scripts\python.exe"
$Uv = Get-Command uv -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source

$needVenv = $true
if (Test-Path $VenvPy) {
    & $VenvPy -c "import sys; sys.exit(0 if sys.version_info >= (3, 11) else 1)" 2>$null
    if ($LASTEXITCODE -eq 0) { $needVenv = $false }
}

if ($needVenv) {
    if (Test-Path $Venv) { Remove-Item -Recurse -Force $Venv }
    if ($Uv) {
        & $Uv venv --quiet --python ">=3.11" $Venv
        if ($LASTEXITCODE -ne 0) { throw "uv venv failed" }
    } else {
        $py = Get-Command python -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
        if (-not $py) { throw "Python 3.11+ or uv is missing. Install uv: https://docs.astral.sh/uv/" }
        & $py -m venv $Venv
        if ($LASTEXITCODE -ne 0) { throw "python -m venv failed" }
    }
}

$pyVer = & $VenvPy --version
Write-Host "    $pyVer at $Venv"

if ($Uv) {
    & $Uv pip install --quiet --python $VenvPy -e $Root
} else {
    & $VenvPy -m pip install --quiet --disable-pip-version-check -e $Root
}
if ($LASTEXITCODE -ne 0) { throw "Failed to install freefall into .venv" }

& $VenvPy -m freefall.cli --version | Out-Null
if ($LASTEXITCODE -ne 0) { throw "freefall CLI import failed" }
Write-Host "    brain installed (pinned dependencies)"

$SupportDir = Join-Path $env:LOCALAPPDATA "Freefall"
New-Item -ItemType Directory -Path $SupportDir -Force | Out-Null
$BrainJson = Join-Path $SupportDir "brain.json"
$BrainPayload = @{ python = $VenvPy; root = $Root } | ConvertTo-Json
[System.IO.File]::WriteAllText($BrainJson, $BrainPayload, [System.Text.UTF8Encoding]::new($false))
Write-Host "    recorded in $BrainJson"

if ($BuildApp) {
    Write-Host ""
    Write-Host "==> Freefall Windows App (.NET 10 / WPF)"
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnet) { throw ".NET 10 SDK is missing." }
    & (Join-Path $Root "app-win\scripts\build.ps1") -Config $Config
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $AppExe = Join-Path $Root "app-win\build\Freefall.exe"
    if (Test-Path $AppExe) {
        $ProgramsDir = [Environment]::GetFolderPath("Programs")
        if ($ProgramsDir) {
            New-Item -ItemType Directory -Path $ProgramsDir -Force | Out-Null
            $LnkPath = Join-Path $ProgramsDir "Freefall.lnk"
            $Wsh = New-Object -ComObject WScript.Shell
            $Shortcut = $Wsh.CreateShortcut($LnkPath)
            $Shortcut.TargetPath = $AppExe
            $Shortcut.WorkingDirectory = Split-Path -Parent $AppExe
            $Shortcut.IconLocation = "$AppExe,0"
            $Shortcut.Description = "Freefall"
            $Shortcut.Save()
            Write-Host "    Start Menu shortcut: $LnkPath"
        }
    }
}

$sw.Stop()
Write-Host ""
Write-Host "==> Ready in $([int]$sw.Elapsed.TotalSeconds) s"
if ($BuildApp) {
    Write-Host "    app-win\build\Freefall.exe             launch the tray app (starts brain automatically)"
    Write-Host "    app-win\build\freefall-client.exe      headless client & doctor"
}
Write-Host "    .venv\Scripts\python.exe -m freefall.cli doctor"
Write-Host "    .venv\Scripts\python.exe -m freefall.cli serve"

if ($OpenAfter -and $BuildApp) {
    Start-Process -FilePath (Join-Path $Root "app-win\build\Freefall.exe")
}

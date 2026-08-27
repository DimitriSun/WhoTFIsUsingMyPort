# whoTFisusingmyport build script (ASCII-only for PowerShell 5.1 compatibility)
# Usage:  pwsh -File tools\build.ps1  [-SkipRestore]
param(
    [switch]$SkipRestore
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$env:DOTNET_ROOT = "$root\.dotnet"
$env:DOTNET_CLI_HOME = "$root\.dotnet-cli-home"
# Sandbox blocks user-profile dirs (AppData outside workspace); redirect into workspace.
$env:APPDATA = "$root\.appdata"
$env:LOCALAPPDATA = "$root\.appdata"
$env:NUGET_HTTP_CACHE_PATH = "$root\.nuget\http-cache"
$env:NUGET_PACKAGES = "$root\.nuget\packages"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = "1"
# Named pipes are blocked in the sandbox; disable MSBuild server / node reuse.
$env:DOTNET_CLI_USE_MSBUILD_SERVER = "0"
$env:MSBUILDDISABLENODEREUSE = "1"

$dotnet = "$root\.dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { throw "Local SDK not found: $dotnet" }

# This machine has a broken Schannel (SEC_E_NO_CREDENTIALS), so NuGet must use
# the local HTTP mirror. Auto-start the feed server if it is not running.
$feedReady = $false
try {
    $r = Invoke-WebRequest -Uri "http://127.0.0.1:8756/v3/index.json" -UseBasicParsing -TimeoutSec 3
    $feedReady = $r.StatusCode -eq 200
} catch { }
if (-not $feedReady) {
    Write-Host "Local NuGet feed not running; starting http.server :8756 ..."
    Start-Process -FilePath "python" -ArgumentList @("-m", "http.server", "8756", "--bind", "127.0.0.1", "--directory", "$root\.nuget-feed") -WindowStyle Hidden
    Start-Sleep -Seconds 2
}

if (-not $SkipRestore) {
    & $dotnet restore "$root\WhoTFIsUsingMyPort.sln" --configfile "$root\nuget.config" -m:1
    if ($LASTEXITCODE -ne 0) { throw "restore failed" }
}

& $dotnet build "$root\WhoTFIsUsingMyPort.sln" -c Debug --no-restore -m:1
if ($LASTEXITCODE -ne 0) { throw "build failed" }

Write-Host ""
Write-Host "Build OK: $root\src\Whotfisusingmyport.App\bin\Debug\net8.0\WhoTFIsUsingMyPort.exe"

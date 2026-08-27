# whoTFisusingmyport publish script (ASCII-only)
# Produces a self-contained single-file exe in dist\.
# Usage: pwsh -File tools\publish.ps1

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$env:DOTNET_ROOT = "$root\.dotnet"
$env:DOTNET_CLI_HOME = "$root\.dotnet-cli-home"
$env:APPDATA = "$root\.appdata"
$env:LOCALAPPDATA = "$root\.appdata"
$env:NUGET_HTTP_CACHE_PATH = "$root\.nuget\http-cache"
$env:NUGET_PACKAGES = "$root\.nuget\packages"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
$env:DOTNET_CLI_USE_MSBUILD_SERVER = "0"
$env:MSBUILDDISABLENODEREUSE = "1"

$dotnet = "$root\.dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { throw "Local SDK not found: $dotnet" }

# ensure local NuGet feed server is up
$feedReady = $false
try {
    $r = Invoke-WebRequest -Uri "http://127.0.0.1:8756/v3/index.json" -UseBasicParsing -TimeoutSec 3
    $feedReady = $r.StatusCode -eq 200
} catch { }
if (-not $feedReady) {
    Write-Host "Starting local NuGet feed server..."
    Start-Process -FilePath "python" -ArgumentList @("-m", "http.server", "8756", "--bind", "127.0.0.1", "--directory", "$root\.nuget-feed") -WindowStyle Hidden
    Start-Sleep -Seconds 2
}

$out = "$root\dist"
Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue

& $dotnet publish "$root\src\Whotfisusingmyport.App\Whotfisusingmyport.App.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:PublishTrimmed=false `
    --configfile "$root\nuget.config" `
    -o $out

if ($LASTEXITCODE -ne 0) { throw "publish failed" }

$exe = "$out\WhoTFIsUsingMyPort.exe"
if (-not (Test-Path $exe)) { throw "publish output missing: $exe" }
$size = (Get-Item $exe).Length
Write-Host ""
Write-Host "Published: $exe  ($([math]::Round($size / 1MB, 1)) MB)"

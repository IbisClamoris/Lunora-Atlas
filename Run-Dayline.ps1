$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$data = Join-Path $env:LOCALAPPDATA 'Lunora\Dayline'
New-Item -ItemType Directory -Force -Path $data | Out-Null
$env:LUNORA_DAYLINE_DATA_DIR = $data

$apiExe = Join-Path $root 'src\Lunora.Dayline.Api\bin\Debug\net10.0\Lunora.Dayline.Api.exe'
$desktopExe = Join-Path $root 'src\Lunora.Dayline.Desktop\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\Lunora.Atlas.exe'
$apiLog = Join-Path $data 'api.log'
$apiError = Join-Path $data 'api-error.log'

try {
    Invoke-RestMethod 'http://127.0.0.1:47631/health' -TimeoutSec 2 | Out-Null
} catch {
    Start-Process -FilePath $apiExe -WorkingDirectory (Split-Path $apiExe) -WindowStyle Hidden -RedirectStandardOutput $apiLog -RedirectStandardError $apiError
    Start-Sleep -Seconds 2
}

if (-not (Test-Path $desktopExe)) {
    throw 'Desktop build not found. Build Lunora Atlas first.'
}
Start-Process -FilePath $desktopExe -WorkingDirectory (Split-Path $desktopExe)
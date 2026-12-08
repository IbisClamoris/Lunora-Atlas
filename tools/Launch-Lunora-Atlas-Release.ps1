$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$data = Join-Path $env:LOCALAPPDATA 'Lunora\Dayline'
New-Item -ItemType Directory -Force -Path $data | Out-Null
$env:LUNORA_DAYLINE_DATA_DIR = $data
$apiExe = Join-Path $root 'api\Lunora.Dayline.Api.exe'
$desktopExe = Join-Path $root 'desktop\Lunora.Atlas.exe'
if (-not (Test-Path $apiExe)) { throw 'Lunora Atlas API is missing from this release package.' }
if (-not (Test-Path $desktopExe)) { throw 'Lunora Atlas Desktop is missing from this release package.' }
$health = $null
try { $health = Invoke-RestMethod 'http://127.0.0.1:47631/health' -TimeoutSec 2 } catch {}
if ($null -ne $health -and $health.version -ne '1.0.0') {
    $listener = Get-NetTCPConnection -LocalPort 47631 -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -ne $listener) {
        $oldApi = Get-Process -Id $listener.OwningProcess -ErrorAction SilentlyContinue
        if ($null -ne $oldApi -and $oldApi.ProcessName -eq 'Lunora.Dayline.Api') { Stop-Process -Id $oldApi.Id -Force; Start-Sleep -Milliseconds 500 }
        else { throw 'Port 47631 is occupied by another application; refusing to stop it.' }
    }
    $health = $null
}
if ($null -eq $health) {
    Start-Process -FilePath $apiExe -WorkingDirectory (Split-Path $apiExe) -WindowStyle Hidden -RedirectStandardOutput (Join-Path $data 'api.log') -RedirectStandardError (Join-Path $data 'api-error.log')
    $ready = $false
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 500
        try { $health = Invoke-RestMethod 'http://127.0.0.1:47631/health' -TimeoutSec 2; if ($health.version -eq '1.0.0') { $ready = $true; break } } catch {}
    }
    if (-not $ready) { throw 'Lunora Atlas API 1.0.0 did not become ready. See api-error.log in the local data folder.' }
}
Start-Process -FilePath $desktopExe -WorkingDirectory (Split-Path $desktopExe)

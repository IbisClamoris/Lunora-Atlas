[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$SkipRestore
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$desktopWasRunning = [bool](Get-Process Lunora.Dayline.Desktop -ErrorAction SilentlyContinue)
$secure = Read-Host 'Enter the NEW Google OAuth Client Secret for Lunora Desktop' -AsSecureString
if ($null -eq $secure -or $secure.Length -lt 8) { throw 'Client Secret is empty or too short.' }
$bstr = [IntPtr]::Zero
$bytes = $null
try {
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
    if ([string]::IsNullOrWhiteSpace($plain)) { throw 'Client Secret is not set.' }
    $bytes = [Text.Encoding]::UTF8.GetBytes($plain)
    $env:LUNORA_GOOGLE_CLIENT_SECRET_B64 = [Convert]::ToBase64String($bytes)
    $plain = $null

    Get-Process Lunora.Dayline.Desktop -ErrorAction SilentlyContinue | ForEach-Object { [void]$_.CloseMainWindow() }
    Start-Sleep -Seconds 2
    Get-Process Lunora.Dayline.Desktop,Lunora.Dayline.Api -ErrorAction SilentlyContinue | Stop-Process -Force

    $dotnetArgs = @('build', '.\Lunora.Dayline.sln', '-c', $Configuration)
    if ($SkipRestore) { $dotnetArgs += '--no-restore' }
    & dotnet @dotnetArgs
    if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
    Write-Host 'Build succeeded. The public Desktop OAuth credential is included; user tokens remain protected with DPAPI.' -ForegroundColor Green
}
finally {
    if ($null -ne $bytes) { [Array]::Clear($bytes, 0, $bytes.Length) }
    if ($bstr -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
    Remove-Item Env:LUNORA_GOOGLE_CLIENT_SECRET_B64 -ErrorAction SilentlyContinue
    if ($null -ne $secure) { $secure.Dispose() }
    $generated = Join-Path $root 'src\Lunora.Dayline.Core\obj'
    if (Test-Path $generated) {
        Get-ChildItem $generated -Filter 'GoogleOAuthBuildConfig.g.cs' -Recurse -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
    }
    if ($desktopWasRunning) {
        Start-ScheduledTask -TaskName 'Lunora Dayline - Launch in desktop session'
    }
}

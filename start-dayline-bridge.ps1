$ErrorActionPreference = 'Stop'
$root = 'C:\ProgramData\SentinelX\workspace\Lunora.Dayline'
$data = 'C:\Users\vipma\AppData\Local\Lunora\Dayline'
New-Item -ItemType Directory -Force -Path $data | Out-Null
$env:LUNORA_DAYLINE_DATA_DIR = $data
$exe = Join-Path $root 'src\Lunora.Dayline.Api\bin\Debug\net10.0\Lunora.Dayline.Api.exe'
$stdout = Join-Path $root 'dayline-api.out.log'
$stderr = Join-Path $root 'dayline-api.err.log'
Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr
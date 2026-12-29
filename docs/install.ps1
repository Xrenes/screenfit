# ScreenFit quick install. Run from Win+R:
#   powershell -ep bypass -c "irm https://xrenes.github.io/screenfit/install.ps1 | iex"
# Downloads the latest ScreenFit.exe from GitHub and starts it; ScreenFit installs itself for this user.
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor 3072   # TLS 1.2
$dir = Join-Path $env:TEMP ('ScreenFit-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
$exe = Join-Path $dir 'ScreenFit.exe'
Write-Host 'Downloading ScreenFit...'
Invoke-WebRequest 'https://github.com/Xrenes/screenfit/releases/latest/download/ScreenFit.exe' -OutFile $exe -UseBasicParsing
Write-Host 'Starting ScreenFit...'
Start-Process $exe

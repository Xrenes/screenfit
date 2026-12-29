# ScreenFit uninstall. Run from Win+R:
#   powershell -ep bypass -c "irm https://xrenes.github.io/screenfit/uninstall.ps1 | iex"
# Runs the installed ScreenFit's own uninstaller (it asks you to confirm and puts the taskbar back).
$exe = Join-Path $env:LOCALAPPDATA 'Programs\ScreenFit\ScreenFit.exe'
if (Test-Path $exe) {
    Write-Host 'Uninstalling ScreenFit...'
    Start-Process $exe '/uninstall'
} else {
    Write-Host 'ScreenFit is not installed for this user.'
    Start-Sleep 4
}

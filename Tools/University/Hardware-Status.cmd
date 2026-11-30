@echo off
setlocal
set "TD_LOG=%LOCALAPPDATA%\TerraDriveUniversity\Player.log"
if not exist "%TD_LOG%" (
  echo Launch Terra Drive with Start-University-Desktop.cmd or Start-University-VR.cmd first.
  pause
  exit /b 1
)
powershell.exe -NoProfile -Command "Get-Content -LiteralPath $env:TD_LOG -Encoding UTF8 -Tail 20 -Wait"

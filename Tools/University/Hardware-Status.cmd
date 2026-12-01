@echo off
setlocal
set "TD_LOG=%USERPROFILE%\AppData\LocalLow\DefaultCompany\Terra Drive\Player.log"
if not exist "%TD_LOG%" (
  echo Launch Terra Drive.exe first.
  pause
  exit /b 1
)
powershell.exe -NoProfile -Command "Get-Content -LiteralPath $env:TD_LOG -Encoding UTF8 -Tail 20 -Wait"

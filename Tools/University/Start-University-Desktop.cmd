@echo off
setlocal
set "TD_STATE=%LOCALAPPDATA%\TerraDriveUniversity"
if not exist "%TD_STATE%" mkdir "%TD_STATE%"
start "" /D "%~dp0." "%~dp0Terra Drive.exe" -terra-university -terra-desktop -logFile "%TD_STATE%\Player.log"

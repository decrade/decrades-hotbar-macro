@echo off
rem Starts Decrade's Hotbar Macro. Keep this file next to the "files" folder.
if not exist "%~dp0files\windows\HotbarMacro.ps1" (
  echo The "files" folder is missing.
  echo Unzip the whole download first, then double-click "Start on Windows.bat" again.
  echo.
  pause
  exit /b 1
)
start "" powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0files\windows\HotbarMacro.ps1"

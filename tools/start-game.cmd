@echo off
rem Century Strategy (TGS) Win11 launcher - PowerShell wrapper (lives in tools\)
rem Double-click this file to start the game.
rem Runs start-game.ps1 (same folder) with ExecutionPolicy Bypass and keeps the
rem console open on error so the message can be read.
setlocal
cd /d "%~dp0"

set "PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
set "SCRIPT=%~dp0start-game.ps1"

if not exist "%PS%" (
  echo [ERROR] PowerShell not found: %PS%
  pause
  exit /b 1
)
if not exist "%SCRIPT%" (
  echo [ERROR] Script not found: %SCRIPT%
  pause
  exit /b 1
)

echo Starting Century Strategy (TGS) ...
echo Script: %SCRIPT%
echo.

"%PS%" -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" %*
set "RC=%ERRORLEVEL%"

if not "%RC%"=="0" (
  echo.
  echo [ERROR] start-game.ps1 failed, exit code %RC%.
  echo Log files: "%~dp0..\out\logs\"
  echo.
  pause
  exit /b %RC%
)

echo.
echo Script finished successfully (exit code 0). This window can be closed.
exit /b 0

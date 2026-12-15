@echo off
setlocal
cd /d "%~dp0"

taskkill /IM VibeRemote.exe /F >nul 2>&1
if exist VibeRemote.exe (
    VibeRemote.exe --restore-audio >nul 2>&1
)
echo VibeRemote stopped and default audio restored.
endlocal

@echo off
setlocal
cd /d "%~dp0"

if exist VibeRemote.exe (
    VibeRemote.exe --stop >nul 2>&1
    timeout /t 1 /nobreak >nul
)
taskkill /IM VibeRemote.exe /F >nul 2>&1
if exist VibeRemote.exe (
    VibeRemote.exe --restore-audio >nul 2>&1
)
echo VibeRemote stopped and default audio restored.
endlocal

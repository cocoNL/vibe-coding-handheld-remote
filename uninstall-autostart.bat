@echo off
setlocal
cd /d "%~dp0"

set "LNK=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\VibeRemoteWatcher.lnk"
if exist "%LNK%" (
    del /f /q "%LNK%"
    echo [OK] Removed startup shortcut: %LNK%
) else (
    echo [INFO] Startup shortcut not found.
)

if exist VibeWatcher.exe (
    VibeWatcher.exe --stop >nul 2>&1
    timeout /t 1 /nobreak >nul
)
taskkill /IM VibeWatcher.exe /F >nul 2>&1
call stop.bat
echo [OK] Autostart uninstalled and background watcher stopped.
endlocal

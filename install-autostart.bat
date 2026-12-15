@echo off
setlocal
cd /d "%~dp0"

if not exist VibeRemote.exe (
    call build.bat
    if errorlevel 1 exit /b 1
)
if not exist VibeWatcher.exe (
    call build.bat
    if errorlevel 1 exit /b 1
)

set "STARTUP=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup"
set "LNK=%STARTUP%\VibeRemoteWatcher.lnk"
set "TARGET=%CD%\VibeWatcher.exe"

powershell -NoProfile -ExecutionPolicy Bypass -Command "$ws = New-Object -ComObject WScript.Shell; $sc = $ws.CreateShortcut('%LNK%'); $sc.TargetPath = '%TARGET%'; $sc.WorkingDirectory = '%CD%'; $sc.Description = 'Auto start/stop VibeRemote when Antigravity/Codex and Xiaomi remote are active'; $sc.Save()"
if errorlevel 1 (
    echo [ERR] Failed to create startup shortcut.
    exit /b 1
)

echo [OK] Startup shortcut created: %LNK%
echo Starting VibeWatcher.exe now...
start "" "%TARGET%"
echo [OK] VibeWatcher is active (windowless). VibeRemote will auto-start ONLY when Antigravity/Codex is running AND the remote is connected.
endlocal

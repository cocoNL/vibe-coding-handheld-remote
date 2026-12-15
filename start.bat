@echo off
setlocal
cd /d "%~dp0"

if not exist VibeRemote.exe (
    call build.bat
    if errorlevel 1 exit /b 1
)

VibeRemote.exe %*
endlocal

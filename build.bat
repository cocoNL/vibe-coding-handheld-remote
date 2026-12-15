@echo off
setlocal
cd /d "%~dp0"

set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set WINMD=C:\Windows\System32\WinMetadata
set RUNTIME=C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Runtime\v4.0_4.0.0.0__b03f5f7f11d50a3a\System.Runtime.dll

if not exist "%CSC%" (
    echo [ERR] csc.exe not found at %CSC%
    exit /b 1
)

echo Building VibeRemote.exe...
"%CSC%" /nologo /target:exe /platform:x64 /codepage:65001 ^
  /r:"%WINMD%\Windows.Devices.winmd" ^
  /r:"%WINMD%\Windows.Foundation.winmd" ^
  /r:"%WINMD%\Windows.Storage.winmd" ^
  /r:"%RUNTIME%" ^
  /r:System.Web.Extensions.dll ^
  /r:System.Windows.Forms.dll ^
  /r:System.Drawing.dll ^
  /out:VibeRemote.exe ^
  src\Config.cs src\AudioBridge.cs src\InputBridge.cs src\BleAtvvClient.cs src\RadialMenuOverlay.cs src\RadialController.cs src\TrayIcon.cs src\Program.cs
if errorlevel 1 (
    echo Build FAILED: VibeRemote.exe
    exit /b 1
)

echo Building VibeWatcher.exe...
"%CSC%" /nologo /target:winexe /platform:x64 /codepage:65001 ^
  /r:"%WINMD%\Windows.Devices.winmd" ^
  /r:"%WINMD%\Windows.Foundation.winmd" ^
  /r:"%RUNTIME%" ^
  /r:System.Web.Extensions.dll ^
  /out:VibeWatcher.exe ^
  src\Config.cs src\Watcher.cs
if errorlevel 1 (
    echo Build FAILED: VibeWatcher.exe
    exit /b 1
)

echo Build OK: VibeRemote.exe + VibeWatcher.exe
endlocal

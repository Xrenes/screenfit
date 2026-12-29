@echo off
rem Builds ScreenFit.exe with the C# compiler that comes with Windows (.NET Framework 4.x).
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo The .NET Framework 4 C# compiler was not found.
  exit /b 1
)

if not exist "assets\ScreenFit.ico" (
  powershell -NoProfile -ExecutionPolicy Bypass -File "tools\make-icon.ps1" || exit /b 1
)

"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /out:ScreenFit.exe ^
  /win32icon:assets\ScreenFit.ico /win32manifest:src\app.manifest ^
  /resource:assets\ScreenFit.ico,ScreenFit.ico ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll ^
  src\*.cs
if errorlevel 1 exit /b 1
echo Built ScreenFit.exe

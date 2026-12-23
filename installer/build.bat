@echo off
setlocal
cd /d "%~dp0.."

rem One-shot build: icon -> main exe -> self-check probe -> installer.
rem Requires: .NET Framework 4.x csc.exe (ships with Windows) + Inno Setup 6.

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
set ISCC=C:\Program Files (x86)\Inno Setup 6\ISCC.exe
if not exist "%ISCC%" set ISCC=C:\Program Files\Inno Setup 6\ISCC.exe

echo [1/4] icon
"%CSC%" /nologo /codepage:65001 /target:exe /out:tools\MakeIcon.exe tools\MakeIcon.cs /r:System.dll /r:System.Drawing.dll || goto :fail
tools\MakeIcon.exe src || goto :fail

if not exist dist mkdir dist

echo [2/4] main program
"%CSC%" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /debug- ^
  /win32icon:src\LogiLite.ico /out:dist\LogiLite.exe ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll src\LogiLite.cs || goto :fail

echo [3/4] diagnostics
"%CSC%" /nologo /codepage:65001 /target:exe /main:Probe.Entry /platform:anycpu /out:diag\Probe.exe ^
  diag\Probe.cs src\LogiLite.cs ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll || goto :fail
"%CSC%" /nologo /codepage:65001 /target:exe /out:diag\SimEvents.exe diag\SimEvents.cs || goto :fail

echo [4/4] installer
if not exist "%ISCC%" (
  echo [x] Inno Setup 6 ISCC.exe not found
  exit /b 1
)
"%ISCC%" installer\LogiLite.iss || goto :fail

echo.
echo [ok] done: dist\LogiLite-Setup-*.exe
exit /b 0

:fail
echo [x] build failed
exit /b 1

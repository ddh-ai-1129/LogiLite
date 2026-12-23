@echo off
setlocal
cd /d "%~dp0"

rem Build LogiLite.exe with the .NET Framework compiler that ships with Windows.
rem No Visual Studio / .NET SDK required.
rem
rem   build.bat         - build LogiLite.exe only
rem   build.bat test    - also build the self-check probe and run hardware-free checks

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [x] csc.exe not found - .NET Framework 4.x is required
  exit /b 1
)

if not exist dist mkdir dist

"%CSC%" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /debug- ^
  /win32icon:src\LogiLite.ico /out:dist\LogiLite.exe ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  src\LogiLite.cs

if errorlevel 1 (
  echo [x] build failed
  exit /b 1
)
echo [ok] dist\LogiLite.exe

if /i "%1"=="test" (
  echo.
  echo == building self-check probe ==
  "%CSC%" /nologo /codepage:65001 /target:exe /main:Probe.Entry /platform:anycpu /out:diag\Probe.exe ^
    diag\Probe.cs src\LogiLite.cs ^
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll
  if errorlevel 1 exit /b 1
  echo.
  echo == self-check ^(no mouse required^) ==
  diag\Probe.exe state
  diag\Probe.exe low
  diag\Probe.exe settings
  diag\Probe.exe layout
  diag\Probe.exe battvolt
  echo.
  echo Tip: dpi / warm / quiet need a Logitech mouse connected - run them separately.
  echo.
)

endlocal

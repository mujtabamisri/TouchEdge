@echo off
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Could not find the C# compiler that comes with Windows.
  pause
  exit /b 1
)
"%CSC%" /nologo /target:winexe /out:TouchEdge.exe /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll TouchEdge.cs
if errorlevel 1 (
  echo.
  echo Build failed. If TouchEdge is already running, exit it from the tray and try again.
  pause
  exit /b 1
)
start "" "%~dp0TouchEdge.exe" %*
echo Done. TouchEdge is running near the clock.
pause

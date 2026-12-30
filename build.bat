@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo The C# compiler of .NET Framework 4 was not found: %CSC%
  pause
  exit /b 1
)
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /win32manifest:app.manifest /win32icon:star-conflict.ico /resource:star-conflict-logo.png,SCLogo.png /resource:star-conflict.ico,SCAppIcon.ico /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Runtime.Serialization.dll /reference:System.ServiceProcess.dll /out:SC-Launcher.exe Program.cs
if errorlevel 1 (
  echo Build failed.
  pause
  exit /b 1
)
echo Done: %~dp0SC-Launcher.exe
pause

@echo off
setlocal
set "ROOT=%~dp0.."
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%ROOT%\.build" mkdir "%ROOT%\.build"
"%CSC%" /nologo /target:exe /platform:anycpu /out:"%ROOT%\.build\shot.exe" ^
 /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll ^
 "%~dp0Shot.cs"
if errorlevel 1 exit /b 1
"%ROOT%\.build\shot.exe" %*

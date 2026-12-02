@echo off
rem ============================================================
rem  CyberFish build script
rem  Compiles every .cs under src\ into a single portable exe.
rem  Requires only the .NET Framework compiler that ships with
rem  Windows (no SDK, no NuGet, no MSBuild).
rem ============================================================
setlocal
set "ROOT=%~dp0..\"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [x] csc.exe not found. .NET Framework 4.x is required.
    exit /b 1
)

set "BIN=%ROOT%bin"
set "OBJ=%ROOT%.build"
rem 允许在 exe 被占用时输出到另一个文件名：set CYBERFISH_EXE=Other.exe
set "EXENAME=CyberFish.exe"
if not "%CYBERFISH_EXE%"=="" set "EXENAME=%CYBERFISH_EXE%"
if not exist "%BIN%" mkdir "%BIN%"
if not exist "%OBJ%" mkdir "%OBJ%"

set "RSP=%OBJ%\sources.rsp"
break > "%RSP%"
for /r "%ROOT%src" %%f in (*.cs) do >>"%RSP%" echo "%%f"

rem 图标路径含空格时必须放进响应文件，直接展开变量会被 csc 拆成两个参数。
if exist "%ROOT%assets\app.ico" >>"%RSP%" echo /win32icon:"%ROOT%assets\app.ico"

echo [build] %CSC%
echo [build] compiling ...

"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /debug- /warn:4 ^
 /out:"%BIN%\%EXENAME%" ^
 /win32manifest:"%ROOT%assets\app.manifest" ^
 /reference:System.dll ^
 /reference:System.Core.dll ^
 /reference:System.Drawing.dll ^
 /reference:System.Windows.Forms.dll ^
 @"%RSP%"

if errorlevel 1 (
    echo.
    echo [x] BUILD FAILED
    exit /b 1
)

for %%f in ("%BIN%\%EXENAME%") do echo [ok] %%~ff  ^(%%~zf bytes^)

if /i "%~1"=="run" (
    echo [run] launching ...
    start "" "%BIN%\%EXENAME%"
)
if /i "%~1"=="clean" (
    if exist "%OBJ%" rd /s /q "%OBJ%"
    echo [ok] cleaned
)
exit /b 0

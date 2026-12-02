@echo off
rem Build then launch. Any arguments after "run" are forwarded to the exe.
call "%~dp0build.cmd" || exit /b 1
start "" "%~dp0..\bin\CyberFish.exe" %2 %3 %4

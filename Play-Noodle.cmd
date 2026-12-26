@echo off
setlocal
title Noodle practice
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0tools\Play-Noodle.ps1" %*
if errorlevel 1 (
    echo.
    echo Practice could not finish. Check the message above.
    pause
    exit /b 1
)
exit /b 0

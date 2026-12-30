@echo off
title Sayso setup
if not exist "%~dp0setup.ps1" (
    echo Please unzip the whole Sayso folder first, then open Install.cmd in it.
    pause
    exit /b 1
)
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup.ps1"
if errorlevel 1 (
    echo.
    echo Sayso could not be set up. The reason is in the message above.
    pause
    exit /b 1
)

@echo off
rem Double-click to install BepInEx (if needed) and YARG Song Browser into YARG.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
echo.
pause

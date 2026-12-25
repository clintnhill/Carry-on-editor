@echo off
rem Double-click this file on the writer's laptop (signed in as the writer) to install or update Carry-on Editor.
rem To remove it, run from a Command Prompt:  "Install Carry-on Editor.cmd" -Uninstall
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-CarryOnEditor.ps1" %*
echo.
pause

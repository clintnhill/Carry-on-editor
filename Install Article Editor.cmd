@echo off
rem Double-click this file on the writer's laptop (signed in as the writer) to install or update Article Editor.
rem To remove it, run from a Command Prompt:  "Install Article Editor.cmd" -Uninstall
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-ArticleEditor.ps1" %*
echo.
pause

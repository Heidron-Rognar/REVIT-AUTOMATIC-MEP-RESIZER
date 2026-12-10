@echo off
rem Updates the MEP Resizer add-in. The PowerShell script next to this file does the work.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0MepResizerUpdate.ps1" %*
exit /b %errorlevel%

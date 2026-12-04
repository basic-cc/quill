@echo off
rem Double-click to install or update Quill to the newest build.
rem Runs a temp copy so the Quill folder can be replaced while updating.
copy /y "%~dp0update-quill.ps1" "%TEMP%\update-quill.ps1" >nul
cd /d "%TEMP%"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%TEMP%\update-quill.ps1" %*

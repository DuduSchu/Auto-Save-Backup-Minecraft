@echo off
rem Dois cliques neste arquivo fazem uma copia agora
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0backup.ps1" %*
pause

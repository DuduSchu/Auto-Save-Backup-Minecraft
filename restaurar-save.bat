@echo off
rem Dois cliques neste arquivo listam as copias e restauram a escolhida
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0restaurar.ps1" %*
pause

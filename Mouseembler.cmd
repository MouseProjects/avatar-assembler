@echo off
rem Starts Miffin's Avatar Mouseembler from a copy of the repository (the installer adds a Start menu entry instead).
start "" powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File "%~dp0App\Mouseembler.ps1"

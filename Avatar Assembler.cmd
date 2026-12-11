@echo off
rem Opens the Avatar Assembler launcher window.
start "" powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -STA -File "%~dp0Launcher\AvatarAssemblerLauncher.ps1"


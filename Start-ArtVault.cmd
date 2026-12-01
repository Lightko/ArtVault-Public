@echo off
set "ARTVAULT_EXE=%~dp0artifacts\release-artvault-win-x64\ArtVault.exe"
if not exist "%ARTVAULT_EXE%" (
    echo Run tools\PublishRelease.ps1 to build ArtVault.
    exit /b 1
)
start "" "%ARTVAULT_EXE%"

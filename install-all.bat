@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\Install-AllAltium.ps1" %*
set "INSTALL_EXIT=%ERRORLEVEL%"
if not "%INSTALL_EXIT%"=="0" echo Installation failed with exit code %INSTALL_EXIT%.
if "%~1"=="" pause
exit /b %INSTALL_EXIT%

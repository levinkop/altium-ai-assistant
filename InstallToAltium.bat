@echo off
setlocal
set "INSTALL_ROOT=%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" exit /b 1
if not exist "%INSTALL_ROOT%obj" mkdir "%INSTALL_ROOT%obj"
"%CSC%" /nologo /target:winexe /platform:anycpu /reference:System.Windows.Forms.dll /reference:System.Xml.Linq.dll /out:"%INSTALL_ROOT%obj\InstallToAltium.exe" "%INSTALL_ROOT%Install\InstallToAltium.cs" "%INSTALL_ROOT%Install\AltiumExtensionRegistry.cs"
if errorlevel 1 exit /b 1
start "" /wait "%INSTALL_ROOT%obj\InstallToAltium.exe" "%INSTALL_ROOT%." %*
exit /b %errorlevel%

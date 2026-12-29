@echo off
rem Rebuilds TribesServerHost.exe from this source with the C# compiler that is already part of Windows
rem (.NET Framework 4.8). Nothing to download. Run it from the source folder; the .exe lands next to this file.
setlocal EnableDelayedExpansion
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (echo Couldn't find the .NET Framework C# compiler. & pause & exit /b 1)
cd /d "%~dp0"
set RES=
for %%f in (payload\mods\*.u) do set RES=!RES! /resource:"%%f",mods/%%~nxf
for %%f in (payload\settings\*) do set RES=!RES! /resource:"%%f",settings/%%~nxf
"%CSC%" /nologo /target:winexe /optimize+ /out:TribesServerHost.exe /win32icon:app.ico /win32manifest:app.manifest /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll !RES! src\*.cs
if errorlevel 1 (echo Build failed. & pause & exit /b 1)
echo Built TribesServerHost.exe
pause

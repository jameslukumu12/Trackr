@echo off
setlocal
cd /d "%~dp0"
title Trackr - Build Windows App

echo ========================================
echo          TRACKR WINDOWS BUILDER
echo ========================================
echo.

where dotnet >nul 2>nul
if errorlevel 1 (
  echo ERROR: .NET SDK was not found.
  echo Install the .NET 8 SDK, then run this file again.
  goto failed
)

echo Restoring NuGet packages...
dotnet restore "%~dp0Trackr.Native.csproj"
if errorlevel 1 goto failed

echo.
echo Publishing Trackr to the publish-update folder...
if exist "%~dp0publish-update" rmdir /s /q "%~dp0publish-update"
dotnet publish "%~dp0Trackr.Native.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=false -o "%~dp0publish-update"
if errorlevel 1 goto failed

if not exist "%~dp0publish-update\Trackr.exe" (
  echo ERROR: Publish command finished but Trackr.exe was not created.
  goto failed
)

echo.
echo ========================================
echo BUILD SUCCESSFUL!
echo ========================================
echo.
echo Your updated app is here:
echo %~dp0publish-update\Trackr.exe
echo.
echo Opening the updated Trackr app now...
start "" "%~dp0publish-update\Trackr.exe"
echo.
echo Keep the entire publish-update folder together.
echo You can launch Trackr again using Trackr.exe inside that folder.
echo.
pause
exit /b 0

:failed
echo.
echo BUILD FAILED. The publish-update folder may not have been created.
echo Please copy the full error output when asking for help.
echo.
pause
exit /b 1

@echo off
setlocal
cd /d "%~dp0"
rem Needs the .NET 10 or 11 SDK.
rem   build.cmd          one standalone VRCDebugger.exe (users need nothing installed)
rem   build.cmd small    small build that needs the .NET Desktop Runtime
if /i "%~1"=="small" (
  set "OPTIONS=--self-contained false"
) else (
  set "OPTIONS=--self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true"
)
dotnet publish src\VRCDebugger.Desktop -c Release -r win-x64 %OPTIONS% -p:DebugType=none -o publish
if errorlevel 1 (pause & exit /b 1)
del /q publish\*.pdb 2>nul
copy /y LICENSE publish >nul
echo.
echo Built publish\VRCDebugger.exe
pause

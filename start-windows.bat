@echo off
rem Double-click to start Patchbay on Windows. Add --phone to open it to phones on your Wi-Fi.
cd /d "%~dp0"

dotnet --list-sdks 2>nul | findstr /r "^[1-9][0-9]\." >nul
if errorlevel 1 (
  echo Patchbay needs the .NET 10 SDK, free from Microsoft.
  echo Download it from https://dotnet.microsoft.com/download/dotnet/10.0, install it, then run this again.
  start "" "https://dotnet.microsoft.com/download/dotnet/10.0"
  pause
  exit /b 1
)

set "URLS=http://localhost:5080"
if "%~1"=="--phone" (
  set "URLS=http://0.0.0.0:5080"
  echo On your phone, on the same Wi-Fi, open http://YOUR-PC-ADDRESS:5080
  echo Your address is the IPv4 Address below:
  ipconfig | findstr /c:"IPv4"
)

echo Starting Patchbay. Your browser will open. Keep this window open, and press Ctrl+C to stop.
dotnet run --project src\Patchbay --configuration Release -- --Urls "%URLS%"
pause

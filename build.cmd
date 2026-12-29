@echo off
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 goto nosdk
dotnet --list-sdks | findstr /b "10." >nul
if errorlevel 1 goto nosdk

echo [1/2] Running tests...
dotnet test "tests\KittyDesk.Tests\KittyDesk.Tests.csproj" -c Release
if errorlevel 1 goto failed

echo [2/2] Publishing Windows x64 release...
dotnet publish "src\KittyDesk.App\KittyDesk.App.csproj" -c Release %*
if errorlevel 1 goto failed

echo.
echo Done.
echo   Folder: %~dp0dist\KittyDesk\KittyDesk.exe
echo   Zip:    %~dp0dist\KittyDesk-win-x64.zip
exit /b 0

:nosdk
echo .NET 10 SDK was not found. Install the x64 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 and run build.cmd again.
exit /b 1

:failed
echo.
echo Build failed. See the messages above.
exit /b 1

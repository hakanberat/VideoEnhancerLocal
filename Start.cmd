@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul || (echo Install the .NET 10 SDK for Windows first. & pause & exit /b 1)
dotnet run --project "src\VideoEnhancer.App\VideoEnhancer.App.csproj" -c Release
if errorlevel 1 pause

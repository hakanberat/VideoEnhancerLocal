@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul || (echo Install the .NET 10 SDK for Windows first. & pause & exit /b 1)
dotnet publish "src\VideoEnhancer.App\VideoEnhancer.App.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o "artifacts\win-x64"
if errorlevel 1 (pause & exit /b 1)
echo Created artifacts\win-x64\VideoEnhancerLocal.exe
echo FFmpeg and Real-ESRGAN are separate tools.
pause

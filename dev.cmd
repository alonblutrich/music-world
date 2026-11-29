@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1"
set "DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false"
set "DOTNET_GENERATE_ASPNET_CERTIFICATE=false"
set "DOTNET_CLI_HOME=%CD%\.local\cli-home"
set "NUGET_PACKAGES=%CD%\.local\packages"
set "MW_DOTNET=C:\Program Files\dotnet\dotnet.exe"
if /i "%~1"=="doctor" goto doctor
if /i "%~1"=="build" goto build
if /i "%~1"=="test" goto test
if /i "%~1"=="run" goto run
echo Usage: dev.cmd doctor ^| build ^| test ^| run [--local-response]
exit /b 2
:doctor
"%MW_DOTNET%" --version
exit /b %errorlevel%
:build
"%MW_DOTNET%" build server\MusicWorld.Server.csproj --artifacts-path .local\build -c Release --nologo
exit /b %errorlevel%
:test
"%MW_DOTNET%" run --project tests\capture\MusicWorld.Checks.csproj --artifacts-path .local\checks -c Release
exit /b %errorlevel%
:run
if not "%~2"=="" if not "%~2"=="--local-response" (
echo Usage: dev.cmd run [--local-response]
exit /b 2
)
if not "%~3"=="" (
echo Usage: dev.cmd run [--local-response]
exit /b 2
)
if not exist ".local\build\bin\MusicWorld.Server\release\MusicWorld.Server.dll" (
echo Run dev.cmd build first.
exit /b 1
)
"%MW_DOTNET%" ".local\build\bin\MusicWorld.Server\release\MusicWorld.Server.dll" %2
exit /b %errorlevel%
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
echo Usage: dev.cmd doctor ^| build ^| test ^| run [--local-response ^| --reviewed-profile]
exit /b 2
:doctor
"%MW_DOTNET%" --version
exit /b %errorlevel%
:build
"%MW_DOTNET%" build server\MusicWorld.Server.csproj --artifacts-path .local\build -c Release --nologo
exit /b %errorlevel%
:test
where node >nul 2>nul
if errorlevel 1 (
echo Node.js is required for development tests. Install it and reopen this terminal.
exit /b 1
)
"%MW_DOTNET%" run --project tests\capture\MusicWorld.Checks.csproj --artifacts-path .local\checks -c Release
if errorlevel 1 exit /b 1
set "MW_CHECKS=.local\checks\bin\MusicWorld.Checks\release\MusicWorld.Checks.dll"
for %%M in (--local-response-startup-checks --rhythm-suppression-checks --source-continuity-checks --continuous-v2-checks) do (
"%MW_DOTNET%" "%MW_CHECKS%" %%M
if errorlevel 1 exit /b 1
)
set "MW_WIRE=.local\checks\baseline-wire-synthetic.json"
"%MW_DOTNET%" "%MW_CHECKS%" --emit-rhythm-baseline-wire "%MW_WIRE%"
if errorlevel 1 exit /b 1
set "MW_WIRE_SHA="
for /f "usebackq delims=" %%H in (`node -e "process.stdout.write(require('crypto').createHash('sha256').update(require('fs').readFileSync(process.argv[1])).digest('hex'))" "%MW_WIRE%"`) do set "MW_WIRE_SHA=%%H"
if not defined MW_WIRE_SHA exit /b 1
for %%T in (attack-events environments-integration environments local-response onset rhythm-app rhythm-baseline-wire rhythm-events session-observer-local session-observer switch-diagnostics tone-diagnostics) do (
echo Checking %%T
if "%%T"=="rhythm-baseline-wire" (
node "tests\web\%%T.checks.mjs" --fixture "%MW_WIRE%" --sha "%MW_WIRE_SHA%"
) else (
node "tests\web\%%T.checks.mjs"
)
if errorlevel 1 exit /b 1
)
exit /b 0
:run
if not "%~2"=="" if not "%~2"=="--local-response" if not "%~2"=="--reviewed-profile" (
echo Usage: dev.cmd run [--local-response ^| --reviewed-profile]
exit /b 2
)
if not "%3"=="" (
echo Usage: dev.cmd run [--local-response ^| --reviewed-profile]
exit /b 2
)
if not exist ".local\build\bin\MusicWorld.Server\release\MusicWorld.Server.dll" (
echo Run dev.cmd build first.
exit /b 1
)
if "%~2"=="--reviewed-profile" goto reviewedProfile
"%MW_DOTNET%" ".local\build\bin\MusicWorld.Server\release\MusicWorld.Server.dll" %2
exit /b %errorlevel%
:reviewedProfile
"%MW_DOTNET%" ".local\build\bin\MusicWorld.Server\release\MusicWorld.Server.dll" --native-complex-admission --reviewed-profile
exit /b %errorlevel%

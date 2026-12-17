@echo off
setlocal
cd /d "%~dp0"
set "COUNSELING_DATA_DIR=%~dp0data"
echo.
echo Suxin Counseling - Local Booking Demo
echo Booking: http://127.0.0.1:5198/
echo Admin:   http://127.0.0.1:5198/admin.html
echo Admin username: admin
echo First-run password is saved to data\admin-access.txt
echo Keep this window open. Press Ctrl+C to stop.
echo.

if exist "%~dp0dist\win-x64\CounselingBooking.exe" (
    "%~dp0dist\win-x64\CounselingBooking.exe" --urls http://127.0.0.1:5198
    if errorlevel 1 goto failed
    goto finished
)

set "TASK_DOTNET=dotnet"
if exist "%~dp0..\..\.tooling\dotnet\dotnet.exe" (
    set "TASK_DOTNET=%~dp0..\..\.tooling\dotnet\dotnet.exe"
    set "DOTNET_ROOT=%~dp0..\..\.tooling\dotnet"
    set "NUGET_PACKAGES=%~dp0..\..\.tooling\nuget-packages"
)
set "DOTNET_CLI_HOME=%~dp0.local\dotnet-cli"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_GENERATE_ASPNET_CERTIFICATE=false"
"%TASK_DOTNET%" run --project "%~dp0CounselingBooking.csproj" --no-launch-profile -- --urls http://127.0.0.1:5198
if errorlevel 1 goto failed
goto finished

:failed
echo.
echo The application could not start. Read the error above and README.md.
pause
exit /b 1

:finished
endlocal

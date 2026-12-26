@echo off
setlocal
cd /d "%~dp0"
docker info >nul 2>&1
if errorlevel 1 (
    echo Docker Desktop is not running. Please start it first: https://www.docker.com/products/docker-desktop/
    pause
    exit /b 1
)
echo Booking: http://localhost:5198/
echo Admin:   http://localhost:5198/admin.html
echo First-run admin password: docker compose exec web cat /data/admin-access.txt
echo Keep this window open. Press Ctrl+C to stop.
docker compose up --build
if errorlevel 1 pause
endlocal

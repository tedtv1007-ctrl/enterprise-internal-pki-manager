@echo off
REM stop_services.bat - Stop services started by start_services.bat
REM Usage: run as Administrator if you need to kill processes bound to ports.
nSETLOCAL
nrem Function: kill processes listening on a port
:kill_port
set "PORT=%~1"
echo Checking processes on port %PORT%...
for /f "tokens=5" %%p in ('netstat -ano ^| findstr ":%PORT%" ^| findstr LISTENING') do (
  echo Killing PID %%p on port %PORT%
  taskkill /PID %%p /F >nul 2>&1 || echo Failed to kill %%p
)
rem fallback: kill any process mentioned for this port
for /f "tokens=5" %%p in ('netstat -ano ^| findstr ":%PORT%"') do (
  taskkill /PID %%p /F >nul 2>&1 || echo Failed to kill %%p
)
echo Port %PORT% cleared.
exit /b 0
necho Stopping services and clearing ports...
call :kill_port 5176
call :kill_port 5069
call :kill_port 5261
necho Optionally stopping local docker DB container 'enterprise-pki-db' if present...
where docker >nul 2>&1
if %errorlevel%==0 (
  docker ps -a --format "{{.Names}}" | findstr /I "enterprise-pki-db" >nul 2>&1
  if %errorlevel%==0 (
    echo Stopping docker container enterprise-pki-db...
    docker stop enterprise-pki-db >nul 2>&1 || echo Failed to stop container
    docker rm enterprise-pki-db >nul 2>&1 || echo Failed to remove container
  ) else (
    echo No local enterprise-pki-db container found.
  )
) else (
  echo Docker not found in PATH; skipping docker stop.
)
necho Done.
ENDLOCAL
exit /b 0

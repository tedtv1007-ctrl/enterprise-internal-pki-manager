@echo off
REM start_services.bat - Start Gateway, Portal API, and Portal UI using settings from .env
REM Usage: copy .env.sample to .env, edit, then run this script as Administrator.
nSETLOCAL ENABLEDELAYEDEXPANSION
n:: Load .env (supports comments starting with # and blank lines)
if not exist .env (
  echo .env not found. Please copy .env.sample to .env and edit values.
  pause
  exit /b 1
)
necho Loading environment variables from .env
for /f "usebackq tokens=1* delims== eol=#" %%A in (".env") do (
  if not "%%A"=="" (
    rem Trim leading spaces from value
    for /f "tokens=* delims= " %%T in ("%%B") do (
      set "tmp=%%T"
    )
    rem Remove surrounding double-quotes if present
    if "!tmp:~0,1!"=="\"" (
      set "tmp=!tmp:~1!"
      if "!tmp:~-1!"=="\"" set "tmp=!tmp:~0,-1!"
    )
    set "%%A=!tmp!"
    set "tmp="
  )
)
necho Environment variables loaded.
nrem Function: kill processes listening on a port
:kill_port
REM call :kill_port 5069
set "PORT=%~1"
echo Checking processes on port %PORT%...
for /f "tokens=5" %%p in ('netstat -ano ^| findstr ":%PORT%" ^| findstr LISTENING') do (
  echo Killing PID %%p on port %PORT%
  taskkill /PID %%p /F >nul 2>&1
)
rem fallback: kill any process mentioned for this port (if LISTENING not present)
for /f "tokens=5" %%p in ('netstat -ano ^| findstr ":%PORT%"') do (
  taskkill /PID %%p /F >nul 2>&1
)
echo Port %PORT% cleared.
exit /b 0
necho Stopping any processes using service ports...
call :kill_port 5176
call :kill_port 5069
call :kill_port 5261
necho Starting Gateway...
start "Gateway" cmd /k "set ASPNETCORE_ENVIRONMENT=%ASPNETCORE_ENVIRONMENT% && set Gateway__ServiceAuthToken=%Gateway__ServiceAuthToken% && dotnet run --project src\Gateway\Gateway.csproj --urls http://localhost:5176"
necho Starting Portal API...
start "Portal API" cmd /k "set ASPNETCORE_ENVIRONMENT=%ASPNETCORE_ENVIRONMENT% && set ConnectionStrings__DefaultConnection=%ConnectionStrings__DefaultConnection% && set Portal__ApiAuthToken=%Portal__ApiAuthToken% && set Gateway__Url=%Gateway__Url% && set Gateway__ServiceAuthToken=%Gateway__ServiceAuthToken% && dotnet run --project src\Portal\Portal.csproj --urls http://localhost:5069"
necho Starting Portal UI...
start "Portal UI" cmd /k "set ASPNETCORE_ENVIRONMENT=%ASPNETCORE_ENVIRONMENT% && set PortalApi__BaseUrl=%PortalApi__BaseUrl% && set PortalApi__AuthToken=%PortalApi__AuthToken% && dotnet run --project src\Portal.UI\Portal.UI\Portal.UI.csproj --urls http://localhost:5261"
necho All start commands issued. Check the newly opened windows for logs.
ENDLOCAL
exit /b 0

@echo off
REM SocialSphere AI: starts PostgreSQL (Docker), the API (http://localhost:5081) and the Angular app (http://localhost:4200).
setlocal
cd /d "%~dp0"

if not exist .env (
  copy .env.example .env >nul
  echo Created .env from .env.example. Edit it to set your own passwords and keys.
)

where docker >nul 2>&1
if %errorlevel%==0 (
  echo Starting PostgreSQL in Docker...
  docker compose up -d
  if errorlevel 1 echo Could not start Docker PostgreSQL. Is Docker Desktop running? Continuing anyway.
) else (
  echo Docker not found. Make sure your local PostgreSQL is running and matches .env.
)

start "SocialSphere API" cmd /k "cd backend\SocialSphere.Api && dotnet run --launch-profile http"

set NEED_INSTALL=0
if not exist frontend\node_modules\.bin\ng.cmd set NEED_INSTALL=1
if not exist frontend\node_modules\@angular\material set NEED_INSTALL=1
if not exist frontend\node_modules\material-symbols set NEED_INSTALL=1
if not exist frontend\node_modules\chart.js set NEED_INSTALL=1
if "%NEED_INSTALL%"=="1" (
  echo Installing frontend packages. This takes a few minutes the first time...
  pushd frontend
  call npm install
  if errorlevel 1 (
    echo.
    echo npm install failed. Fix the error above, then run start-dev.cmd again.
    popd
    pause
    exit /b 1
  )
  popd
)
start "SocialSphere UI" cmd /k "cd frontend && npm start -- --open"

echo.
echo App:      http://localhost:4200
echo Swagger:  http://localhost:5081/swagger
echo Health:   http://localhost:5081/api/health
endlocal

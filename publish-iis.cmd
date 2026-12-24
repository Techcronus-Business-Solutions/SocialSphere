@echo off
REM SocialSphere AI: builds the two folders that IIS uses, publish\frontend and publish\backend.
REM Run it again after every change. To build them somewhere else: publish-iis.cmd "D:\Sites\SocialSphere"
REM Kept as they are: the backend folder's .env and App_Data (keys and uploaded pictures), and both web.config files.
setlocal
cd /d "%~dp0"
set "OUT=%~1"
if not defined OUT set "OUT=%~dp0publish"
set "NEW=%OUT%\new-build"

where dotnet >nul 2>&1
if errorlevel 1 (
  echo The .NET SDK was not found. Install it first, then run this again.
  goto stopped
)
where npm >nul 2>&1
if errorlevel 1 (
  echo Node.js was not found. Install it first, then run this again.
  goto stopped
)

echo [1/4] Building the frontend...
pushd frontend
if not exist node_modules\.bin\ng.cmd call npm install
call npm run build
if errorlevel 1 (
  popd
  goto failed
)
popd
if not exist frontend\dist\frontend\browser\index.html goto failed

echo [2/4] Building the backend...
if exist "%NEW%" rmdir /s /q "%NEW%"
dotnet publish backend\SocialSphere.Api -c Release -o "%NEW%" --nologo
if errorlevel 1 goto failed
if not exist "%NEW%\SocialSphere.Api.dll" goto failed

echo [3/4] Updating %OUT%\backend...
if not exist "%OUT%\backend\App_Data" mkdir "%OUT%\backend\App_Data"
REM While this file is there, IIS stops the server and lets go of its files.
echo SocialSphere is being updated. Please try again in a minute.> "%OUT%\backend\app_offline.htm"
if exist "%OUT%\backend\web.config" del "%NEW%\web.config"
robocopy "%NEW%" "%OUT%\backend" /E /R:20 /W:2 /NFL /NDL /NJH /NJS /NP
if errorlevel 8 goto notcopied
del "%OUT%\backend\app_offline.htm"
rmdir /s /q "%NEW%"

echo [4/4] Updating %OUT%\frontend...
robocopy frontend\dist\frontend\browser "%OUT%\frontend" /MIR /XF web.config /XD .well-known /R:5 /W:2 /NFL /NDL /NJH /NJS /NP
if errorlevel 8 goto failed
if not exist "%OUT%\frontend\web.config" copy /y frontend\dist\frontend\browser\web.config "%OUT%\frontend\web.config" >nul

echo.
echo Done. IIS uses the new version from the next visit on.
if not exist "%OUT%\backend\.env" echo Still to do: copy your .env into "%OUT%\backend" and set Meta__AppUrl in it. See "Hosting on IIS" in the README.
endlocal
pause
exit /b 0

:notcopied
del "%OUT%\backend\app_offline.htm"
echo.
echo Some files of the backend could not be replaced. Stop the application pool in IIS, then run this again.
goto stopped

:failed
echo.
echo The build stopped because of the error above. The folders IIS uses were not changed.

:stopped
endlocal
pause
exit /b 1

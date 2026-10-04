@echo off
setlocal
where node >nul 2>nul || (echo Node.js not found on PATH & pause & exit /b 1)

if not exist "%~dp0server.js" (echo server.js missing & pause & exit /b 1)
if not exist "%~dp0package.json" (echo package.json missing & pause & exit /b 1)

if not defined PORT set PORT=3000
set URL=http://localhost:%PORT%/

rem Start the server in a background window if it isn't already responding
curl -s -o nul --max-time 2 %URL% >nul 2>nul
if errorlevel 1 (
  start "ScribeLite server" /min cmd /c "node "%~dp0server.js""
)

rem Wait until the page responds (max ~15s)
set /a tries=0
:wait
curl -s -o nul --max-time 2 %URL% >nul 2>nul && goto open
set /a tries+=1
if %tries% geq 15 (echo Server did not start in time. Check the "ScribeLite server" window. & pause & exit /b 1)
timeout /t 1 /nobreak >nul
goto wait

:open
start "" %URL%

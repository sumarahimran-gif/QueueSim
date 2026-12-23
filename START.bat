@echo off
cd /d "%~dp0"
echo Starting... keep this window open. When it says "Now listening", the page is ready.
start "" cmd /c "timeout /t 15 >nul & start http://localhost:5000"
dotnet run --urls http://localhost:5000
pause

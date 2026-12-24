@echo off
setlocal
set "GST_FEED=%~dp0artifacts\releases\0.1.0-beta.1\assets"
if not "%~1"=="" set "GST_FEED=%~f1"
if not exist "%GST_FEED%\desktop.json" goto missing
if not exist "%GST_FEED%\catalog.json" goto missing
set "APP=%LOCALAPPDATA%\Programs\GameStatsTracker-Beta\GameStatsTracker.Desktop.exe"
if exist "%APP%" (
    start "" "%APP%"
    exit /b 0
)
for %%F in ("%GST_FEED%\GameStatsTracker-*-beta.*-win-x64-Setup.exe") do if exist "%%~fF" (
    start "" "%%~fF"
    exit /b 0
)
:missing
echo Missing beta files in "%GST_FEED%". See RELEASING.md.
pause
exit /b 1

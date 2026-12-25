@echo off
setlocal
pushd "%~dp0" || exit /b 1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File ".\Build-Release.ps1" -Channel Stable -OpenFolder
if errorlevel 1 (
    echo Release build failed. See RELEASING.md.
    pause
    popd
    exit /b 1
)
popd

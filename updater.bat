@echo off
setlocal enabledelayedexpansion

title CutCraft Auto-Updater
color 0A

echo ========================================================
echo               CutCraft Auto-Updater
echo ========================================================
echo.

set "APP_DIR=%~4"
if "%APP_DIR%"=="" set "APP_DIR=%~dp0"
if "%APP_DIR:~-1%"=="\" set "APP_DIR=%APP_DIR:~0,-1%"
set "EXE_NAME=CutCraft.exe"
set "UPDATE_PACKAGE=%~1"
set "TARGET_PID=%~2"
set "DO_RESTART=%~3"

if "%UPDATE_PACKAGE%"=="" (
    set "UPDATE_PACKAGE=%APP_DIR%\CutCraft-Update.zip"
)
if "%DO_RESTART%"=="" (
    set "DO_RESTART=1"
)

echo [1/3] Waiting for CutCraft to close...
if not "%TARGET_PID%"=="" (
    powershell -NoProfile -Command "Wait-Process -Id %TARGET_PID% -Timeout 30 -ErrorAction SilentlyContinue"
) else (
    timeout /t 2 /nobreak >nul
)

if exist "%UPDATE_PACKAGE%" (
    echo [2/3] Extracting update package: %UPDATE_PACKAGE%...
    set "STAGE_DIR=%TEMP%\CutCraft-stage-%RANDOM%"
    if exist "!STAGE_DIR!" rmdir /s /q "!STAGE_DIR!" >nul 2>&1
    mkdir "!STAGE_DIR!" >nul 2>&1
    tar -xf "%UPDATE_PACKAGE%" -C "!STAGE_DIR!"
    if !ERRORLEVEL! NEQ 0 (
        echo [INFO] Falling back to PowerShell Expand-Archive...
        powershell -NoProfile -Command "Expand-Archive -Path '%UPDATE_PACKAGE%' -DestinationPath '!STAGE_DIR!' -Force"
    )
    if !ERRORLEVEL! EQU 0 (
        powershell -NoProfile -Command "$src='!STAGE_DIR!'; $dirs=Get-ChildItem -LiteralPath $src -Directory; $files=Get-ChildItem -LiteralPath $src -File; if ($files.Count -eq 0 -and $dirs.Count -eq 1) { $src=$dirs[0].FullName }; Copy-Item -Path (Join-Path $src '*') -Destination '%APP_DIR%' -Recurse -Force"
        if !ERRORLEVEL! EQU 0 (
            echo [SUCCESS] Package extracted successfully.
            del "%UPDATE_PACKAGE%" >nul 2>&1
        ) else (
            echo [ERROR] Copy failed.
        )
    ) else (
        echo [ERROR] Extraction failed.
    )
    if exist "!STAGE_DIR!" rmdir /s /q "!STAGE_DIR!" >nul 2>&1
) else (
    echo [INFO] No update package zip found at: %UPDATE_PACKAGE%
)

echo [3/3] Checking relaunch...
if "%DO_RESTART%"=="1" (
    if exist "%APP_DIR%\%EXE_NAME%" (
        echo Relaunching CutCraft...
        start "" "%APP_DIR%\%EXE_NAME%"
    )
)

echo ========================================================
echo CutCraft update process finished!
echo ========================================================
exit /b 0

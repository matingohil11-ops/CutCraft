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
set "BACKUP_DIR=%~5"

if "%UPDATE_PACKAGE%"=="" (
    set "UPDATE_PACKAGE=%APP_DIR%\CutCraft-Update.zip"
)
if "%DO_RESTART%"=="" (
    set "DO_RESTART=1"
)
if "%BACKUP_DIR%"=="" (
    if not "%LOCALAPPDATA%"=="" (
        set "BACKUP_DIR=%LOCALAPPDATA%\CutCraft\Backup\previous"
    ) else (
        set "BACKUP_DIR=%TEMP%\CutCraft-backup-previous"
    )
)

set "LOG_DIR=%LOCALAPPDATA%\CutCraft\Logs"
if "%LOCALAPPDATA%"=="" set "LOG_DIR=%TEMP%"
if not exist "%LOG_DIR%" mkdir "%LOG_DIR%" >nul 2>&1
set "UPDATER_LOG=%LOG_DIR%\updater.log"

echo [1/4] Waiting for CutCraft to close...
if not "%TARGET_PID%"=="" (
    powershell -NoProfile -Command "Wait-Process -Id %TARGET_PID% -Timeout 30 -ErrorAction SilentlyContinue"
) else (
    timeout /t 2 /nobreak >nul
)

if not exist "%UPDATE_PACKAGE%" (
    set "FAIL_REASON=Update package was not found at: %UPDATE_PACKAGE%"
    goto :update_failed
)

echo [2/4] Extracting update package: %UPDATE_PACKAGE%...
set "STAGE_DIR=%TEMP%\CutCraft-stage-%RANDOM%"
if exist "!STAGE_DIR!" rmdir /s /q "!STAGE_DIR!" >nul 2>&1
mkdir "!STAGE_DIR!" >nul 2>&1

tar -xf "%UPDATE_PACKAGE%" -C "!STAGE_DIR!"
if !ERRORLEVEL! NEQ 0 (
    echo [INFO] Falling back to PowerShell Expand-Archive...
    powershell -NoProfile -Command "$ProgressPreference='SilentlyContinue'; try { Expand-Archive -Path '%UPDATE_PACKAGE%' -DestinationPath '!STAGE_DIR!' -Force -ErrorAction Stop } catch { Write-Host ('[ERROR] ' + $_.Exception.Message); exit 1 }"
)
if !ERRORLEVEL! NEQ 0 (
    set "FAIL_REASON=Failed to extract update package '%UPDATE_PACKAGE%'."
    goto :update_failed
)

echo [3/4] Backing up previous version and installing new files...
set "CC_APP_DIR=%APP_DIR%"
set "CC_STAGE_DIR=!STAGE_DIR!"
set "CC_BACKUP_DIR=%BACKUP_DIR%"
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; $app=$env:CC_APP_DIR; $stage=$env:CC_STAGE_DIR; $backup=$env:CC_BACKUP_DIR; $dirs=Get-ChildItem -LiteralPath $stage -Directory; $files=Get-ChildItem -LiteralPath $stage -File; if ($files.Count -eq 0 -and $dirs.Count -eq 1) { $stage=$dirs[0].FullName }; $backupTmp=$backup + '.tmp'; if (Test-Path -LiteralPath $backupTmp) { Remove-Item -LiteralPath $backupTmp -Recurse -Force }; New-Item -ItemType Directory -Path $backupTmp -Force | Out-Null; if (Test-Path -LiteralPath $app) { Get-ChildItem -LiteralPath $app -Force | Where-Object { $_.Name -ne 'updates' } | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $backupTmp -Recurse -Force -ErrorAction Stop } }; if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Recurse -Force }; $backupParent=Split-Path -Parent $backup; if ($backupParent -and -not (Test-Path -LiteralPath $backupParent)) { New-Item -ItemType Directory -Path $backupParent -Force | Out-Null }; Move-Item -LiteralPath $backupTmp -Destination $backup -Force; try { Get-ChildItem -LiteralPath $stage -Force | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $app -Recurse -Force -ErrorAction Stop } } catch { Write-Host ('[ERROR] Failed to copy new files: ' + $_.Exception.Message); Write-Host ('[INFO] Restoring previous version from backup: ' + $backup); $restoreFailed=$false; Get-ChildItem -LiteralPath $backup -Recurse -File -Force | ForEach-Object { $rel=$_.FullName.Substring($backup.Length).TrimStart('\','/'); $dest=Join-Path $app $rel; $destDir=Split-Path -Parent $dest; if ($destDir -and -not (Test-Path -LiteralPath $destDir)) { New-Item -ItemType Directory -Path $destDir -Force | Out-Null }; try { Copy-Item -LiteralPath $_.FullName -Destination $dest -Force -ErrorAction Stop } catch { $restoreFailed=$true; Write-Host ('[WARN] Could not overwrite ' + $rel + ': ' + $_.Exception.Message) } }; if ($restoreFailed) { exit 3 }; Write-Host '[INFO] Previous version restored from backup.'; exit 2 }"
set "COPY_EXIT=!ERRORLEVEL!"

if exist "!STAGE_DIR!" rmdir /s /q "!STAGE_DIR!" >nul 2>&1

if !COPY_EXIT! EQU 2 (
    set "FAIL_REASON=Failed to copy new update files into '%APP_DIR%'. The previous version has been restored from backup at '%BACKUP_DIR%'."
    goto :update_failed
)
if !COPY_EXIT! EQU 3 (
    set "FAIL_REASON=Failed to copy new update files into '%APP_DIR%', and some locked files could not be overwritten during restore. A full backup of the previous version is kept at '%BACKUP_DIR%'."
    goto :update_failed
)
if !COPY_EXIT! NEQ 0 (
    set "FAIL_REASON=Failed to back up or install update files into '%APP_DIR%' (exit code !COPY_EXIT!)."
    goto :update_failed
)

del "%UPDATE_PACKAGE%" >nul 2>&1

echo [4/4] Checking relaunch...
if "%DO_RESTART%"=="1" (
    if exist "%APP_DIR%\%EXE_NAME%" (
        echo Relaunching CutCraft...
        start "" "%APP_DIR%\%EXE_NAME%"
    )
)

if exist "%LOG_DIR%" (
    (echo [%DATE% %TIME%] [SUCCESS] Updated CutCraft in %APP_DIR%. Backup kept at %BACKUP_DIR%.)>>"%UPDATER_LOG%" 2>nul
)
echo ========================================================
echo CutCraft update complete^^!
echo ========================================================
exit /b 0

:update_failed
if exist "!STAGE_DIR!" rmdir /s /q "!STAGE_DIR!" >nul 2>&1
color 0C
echo.
echo [ERROR] !FAIL_REASON!
echo [INFO] Backup location: %BACKUP_DIR%
echo [INFO] Updater log: %UPDATER_LOG%
if exist "%LOG_DIR%" (
    (echo [%DATE% %TIME%] [ERROR] !FAIL_REASON!)>>"%UPDATER_LOG%" 2>nul
)
if "%CUTCRAFT_UPDATER_NOPAUSE%"=="" (
    set "CC_ERR_MSG=!FAIL_REASON!"
    powershell -NoProfile -Command "Add-Type -AssemblyName PresentationFramework; [System.Windows.MessageBox]::Show($env:CC_ERR_MSG, 'CutCraft - Update Failed', 'OK', 'Error') | Out-Null"
    pause
)
exit /b 1

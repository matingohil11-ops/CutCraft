using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace CutCraft.Core.Updates;

public class UpdateManager
{
    public const string CurrentVersionString = "1.2.1";
    public static readonly Version CurrentVersion = new(1, 2, 1);

    public string RemoteManifestUrl { get; set; } = "https://raw.githubusercontent.com/matingohil11-ops/CutCraft-Releases/main/update-manifest.json";
    public string LocalFallbackManifestPath { get; set; } = "update-manifest.json";
    public TimeSpan ManifestCheckTimeout { get; set; } = TimeSpan.FromSeconds(15);
    public TimeSpan DownloadHeadersTimeout { get; set; } = TimeSpan.FromSeconds(60);
    public TimeSpan DownloadStallTimeout { get; set; } = TimeSpan.FromSeconds(60);

    private readonly HttpClient _httpClient;
    public TimeSpan HttpClientTimeout => _httpClient.Timeout;

    public UpdateManager(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        if (!_httpClient.DefaultRequestHeaders.Contains("User-Agent"))
        {
            _httpClient.DefaultRequestHeaders.Add("User-Agent", $"CutCraft-AutoUpdater/{CurrentVersionString}");
        }
    }

    /// <summary>
    /// Checks for available updates using remote or local manifest.
    /// Properly reports network connection errors when offline.
    /// </summary>
    public async Task<UpdateCheckResult> CheckForUpdatesAsync(string? manifestUrlOrPath = null, CancellationToken cancellationToken = default)
    {
        var target = manifestUrlOrPath ?? RemoteManifestUrl;
        UpdateInfo? updateInfo = null;
        string? failureReason = null;
        bool isNetworkError = false;

        bool isRemote = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        if (isRemote)
        {
            string? json = null;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ManifestCheckTimeout);
            try
            {
                var cacheBustUrl = target.Contains('?')
                    ? $"{target}&_t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}"
                    : $"{target}?_t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";

                json = await _httpClient.GetStringAsync(cacheBustUrl, timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
            {
                isNetworkError = true;
                failureReason = $"Network connection error: Update check timed out after {ManifestCheckTimeout.TotalSeconds:F0} seconds.";
            }
            catch (HttpRequestException ex)
            {
                if (ex.StatusCode.HasValue)
                {
                    isNetworkError = false;
                    failureReason = $"Update server returned HTTP {(int)ex.StatusCode.Value} ({ex.StatusCode.Value}).";
                }
                else
                {
                    isNetworkError = true;
                    failureReason = $"Network connection error: {ex.Message}";
                }
            }
            catch (Exception ex)
            {
                isNetworkError = true;
                failureReason = $"Network connection error: {ex.Message}";
            }

            if (json != null)
            {
                try
                {
                    updateInfo = JsonSerializer.Deserialize<UpdateInfo>(json, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                    if (updateInfo == null || string.IsNullOrWhiteSpace(updateInfo.Version))
                    {
                        updateInfo = null;
                        failureReason = "Update manifest is empty or missing a valid version.";
                    }
                }
                catch (Exception ex)
                {
                    isNetworkError = false;
                    failureReason = $"Failed to parse manifest: {ex.Message}";
                }
            }
        }
        else
        {
            // Local file path
            var localPath = File.Exists(target) ? target : Path.Combine(GetExecutableDirectory(), LocalFallbackManifestPath);
            if (File.Exists(localPath))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(localPath);
                    updateInfo = JsonSerializer.Deserialize<UpdateInfo>(json, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                    if (updateInfo == null || string.IsNullOrWhiteSpace(updateInfo.Version))
                    {
                        updateInfo = null;
                        failureReason = "Update manifest is empty or missing a valid version.";
                    }
                }
                catch (Exception ex)
                {
                    failureReason = $"Failed to parse manifest: {ex.Message}";
                }
            }
            else
            {
                failureReason = $"Local manifest file not found: {localPath}";
            }
        }

        if (updateInfo == null)
        {
            return new UpdateCheckResult
            {
                HasUpdate = false,
                IsSuccess = false,
                IsNetworkError = isNetworkError,
                ErrorMessage = failureReason ?? "Could not retrieve update information.",
                CurrentVersion = CurrentVersionString,
                LatestVersion = CurrentVersionString,
                Message = isNetworkError
                    ? "Unable to connect to the update server. Please check your internet connection."
                    : (failureReason ?? "No update information found.")
            };
        }

        var hasUpdate = IsVersionGreater(updateInfo.Version, CurrentVersionString);

        return new UpdateCheckResult
        {
            HasUpdate = hasUpdate,
            IsSuccess = true,
            Update = updateInfo,
            CurrentVersion = CurrentVersionString,
            LatestVersion = updateInfo.Version,
            Message = hasUpdate
                ? $"Update available: CutCraft {updateInfo.Version} ({updateInfo.Name})"
                : "CutCraft is up to date. You are using the latest version."
        };
    }

    /// <summary>
    /// Parses version strings safely (handles 'v' prefix, pre-releases, 2-part and 3-part versions).
    /// </summary>
    public static bool TryParseVersion(string? versionStr, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(versionStr))
            return false;

        var clean = versionStr.Trim().TrimStart('v', 'V').Trim();

        // Strip pre-release or build suffix (e.g. "-beta", "+build123")
        var dashIdx = clean.IndexOfAny(new[] { '-', '+' });
        if (dashIdx >= 0)
        {
            clean = clean.Substring(0, dashIdx);
        }

        var parts = clean.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return false;

        var numbers = new List<int>();
        foreach (var p in parts)
        {
            if (int.TryParse(p, out var n))
            {
                numbers.Add(n);
            }
            else
            {
                break;
            }
        }

        if (numbers.Count == 0)
            return false;

        while (numbers.Count < 2)
        {
            numbers.Add(0);
        }

        if (numbers.Count == 2)
            version = new Version(numbers[0], numbers[1]);
        else if (numbers.Count == 3)
            version = new Version(numbers[0], numbers[1], numbers[2]);
        else
            version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);

        return true;
    }

    /// <summary>
    /// Compares two semver / version strings correctly (e.g. "1.2.0" > "1.1.1", "0.10.0" > "0.9.0").
    /// </summary>
    public static bool IsVersionGreater(string candidateVersion, string baseVersion)
    {
        if (TryParseVersion(candidateVersion, out var candidate) &&
            TryParseVersion(baseVersion, out var current) &&
            candidate != null && current != null)
        {
            return candidate > current;
        }

        return string.Compare(candidateVersion, baseVersion, StringComparison.OrdinalIgnoreCase) > 0;
    }

    public static string GetExecutablePath()
    {
        return Environment.ProcessPath ?? string.Empty;
    }

    public static string GetExecutableDirectory()
    {
        var exePath = GetExecutablePath();
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            var dir = Path.GetDirectoryName(exePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                return dir;
            }
        }
        return AppDomain.CurrentDomain.BaseDirectory;
    }

    public static string GetDefaultUpdatesDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return Path.Combine(localAppData, "CutCraft", "updates");
        }
        return Path.Combine(Path.GetTempPath(), "CutCraft-updates");
    }

    public static (string Url, long FileSizeBytes, string Sha256Checksum, bool IsSingleExe) ResolveDownloadPackage(
        UpdateInfo update,
        bool preferSingleExe = true)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (preferSingleExe && !string.IsNullOrWhiteSpace(update.ExeDownloadUrl))
        {
            return (update.ExeDownloadUrl, update.ExeFileSizeBytes, update.ExeSha256Checksum, true);
        }
        return (update.DownloadUrl, update.FileSizeBytes, update.Sha256Checksum, false);
    }

    /// <summary>
    /// Downloads the update package into the destination folder securely.
    /// Prefers the single-file exe fields when present, falling back to the zip package fields.
    /// Verifies version number, enforces HTTPS, validates SHA-256 checksum,
    /// and avoids downloading again if a valid package is already cached.
    /// </summary>
    public async Task<string> DownloadUpdateAsync(
        UpdateInfo update,
        string destinationDir,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        // 1. Verify update version before downloading
        if (!IsVersionGreater(update.Version, CurrentVersionString))
        {
            throw new InvalidOperationException($"Cannot download or install update: Version {update.Version} is not newer than current version {CurrentVersionString}.");
        }

        var (downloadUrl, expectedSizeBytes, expectedSha256, isSingleExe) = ResolveDownloadPackage(update);

        // 2. Validate download URL security
        bool isLocalFile = File.Exists(downloadUrl);
        if (!isLocalFile)
        {
            if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var downloadUri))
            {
                throw new ArgumentException("Invalid download URL specified in update manifest.");
            }

            // Enforce HTTPS for remote downloads
            if (!downloadUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Insecure download URL rejected. Official updates must use HTTPS.");
            }
        }

        Directory.CreateDirectory(destinationDir);

        var fileName = isLocalFile
            ? Path.GetFileName(downloadUrl)
            : Path.GetFileName(new Uri(downloadUrl).LocalPath);

        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = isSingleExe
                ? $"CutCraft-Update-{update.Version}.exe"
                : $"CutCraft-Update-{update.Version}.zip";
        }

        var targetFile = Path.Combine(destinationDir, fileName);

        // 3. Avoid downloading repeatedly if valid package already exists
        bool isTargetSameAsSource = isLocalFile &&
            string.Equals(Path.GetFullPath(targetFile), Path.GetFullPath(downloadUrl), StringComparison.OrdinalIgnoreCase);

        if (File.Exists(targetFile) && !isTargetSameAsSource)
        {
            bool isCachedValid = true;
            if (expectedSizeBytes > 0)
            {
                var fi = new FileInfo(targetFile);
                if (fi.Length != expectedSizeBytes)
                {
                    isCachedValid = false;
                }
            }

            if (isCachedValid && !string.IsNullOrWhiteSpace(expectedSha256))
            {
                var existingChecksum = ComputeSha256(targetFile);
                if (!string.Equals(existingChecksum, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    isCachedValid = false;
                }
            }

            if (isCachedValid)
            {
                progress?.Report(1.0);
                return targetFile;
            }
            else
            {
                try { File.Delete(targetFile); } catch { }
            }
        }

        // 4. Download file atomically via .tmp file
        var tempFile = targetFile + ".tmp";
        TryDeleteFile(tempFile);

        try
        {
            if (isLocalFile)
            {
                File.Copy(downloadUrl, tempFile, true);
                progress?.Report(1.0);
            }
            else
            {
                using var headersCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                headersCts.CancelAfter(DownloadHeadersTimeout);

                HttpResponseMessage response;
                try
                {
                    response = await _httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, headersCts.Token);
                }
                catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && headersCts.IsCancellationRequested)
                {
                    throw new TimeoutException($"Timed out waiting for update server response after {DownloadHeadersTimeout.TotalSeconds:F0} seconds.", ex);
                }

                using (response)
                {
                    response.EnsureSuccessStatusCode();

                    var totalBytes = response.Content.Headers.ContentLength ?? (expectedSizeBytes > 0 ? expectedSizeBytes : -1L);
                    await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
                    await using var fileStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

                    var buffer = new byte[8192];
                    long totalRead = 0;

                    while (true)
                    {
                        using var stallCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        stallCts.CancelAfter(DownloadStallTimeout);

                        int bytesRead;
                        try
                        {
                            bytesRead = await contentStream.ReadAsync(buffer.AsMemory(0, buffer.Length), stallCts.Token);
                        }
                        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && stallCts.IsCancellationRequested)
                        {
                            throw new TimeoutException($"Update download stalled for more than {DownloadStallTimeout.TotalSeconds:F0} seconds.", ex);
                        }

                        if (bytesRead <= 0)
                            break;

                        await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                        totalRead += bytesRead;
                        if (totalBytes > 0 && progress != null)
                        {
                            progress.Report((double)totalRead / totalBytes);
                        }
                    }
                }
            }

            // 5. Verify integrity (File size and SHA-256 Checksum)
            if (expectedSizeBytes > 0)
            {
                var actualSize = new FileInfo(tempFile).Length;
                if (actualSize != expectedSizeBytes)
                {
                    throw new InvalidOperationException($"Download integrity error: expected {expectedSizeBytes} bytes, received {actualSize} bytes. Installation aborted.");
                }
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                var actualChecksum = ComputeSha256(tempFile);
                if (!string.Equals(actualChecksum, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Security error: Downloaded update SHA-256 checksum mismatch. Expected: {expectedSha256}, Actual: {actualChecksum}. Installation aborted.");
                }
            }

            if (File.Exists(targetFile))
            {
                File.Delete(targetFile);
            }
            File.Move(tempFile, targetFile);

            progress?.Report(1.0);
            return targetFile;
        }
        catch
        {
            TryDeleteFile(tempFile);
            throw;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch { }
    }

    /// <summary>
    /// Computes the SHA-256 hash of a file as an uppercase hex string.
    /// </summary>
    public static string ComputeSha256(string filePath)
    {
        using var sha256 = SHA256.Create();
        using var stream = File.OpenRead(filePath);
        var hash = sha256.ComputeHash(stream);
        return Convert.ToHexString(hash);
    }

    /// <summary>
    /// Returns the default backup directory used by the auto-updater to preserve the previous version.
    /// </summary>
    public static string GetDefaultBackupDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return Path.Combine(localAppData, "CutCraft", "Backup", "previous");
        }
        return Path.Combine(Path.GetTempPath(), "CutCraft-backup-previous");
    }

    /// <summary>
    /// Builds the self-contained updater batch script that backs up the previous installation,
    /// extracts the update package, copies new files, and restores from backup on copy failure.
    /// </summary>
    public static string BuildUpdaterScript(
        string updateZipPath,
        string appDir,
        int targetPid,
        bool restartApp = true,
        string? backupDir = null)
    {
        var resolvedAppDir = appDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var resolvedBackupDir = (string.IsNullOrWhiteSpace(backupDir) ? GetDefaultBackupDirectory() : backupDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var restartFlag = restartApp ? "1" : "0";

        return @$"@echo off
setlocal enabledelayedexpansion
title CutCraft Auto-Updater
color 0A

echo ========================================================
echo               CutCraft Auto-Updater
echo ========================================================

set ""APP_DIR=%~4""
if ""!APP_DIR!""=="""" set ""APP_DIR={resolvedAppDir}""
set ""EXE_NAME=CutCraft.exe""
set ""UPDATE_PACKAGE=%~1""
set ""TARGET_PID=%~2""
set ""DO_RESTART=%~3""
set ""BACKUP_DIR=%~5""

if ""!UPDATE_PACKAGE!""=="""" set ""UPDATE_PACKAGE={updateZipPath}""
if ""!TARGET_PID!""=="""" set ""TARGET_PID={targetPid}""
if ""!DO_RESTART!""=="""" set ""DO_RESTART={restartFlag}""
if ""!BACKUP_DIR!""=="""" set ""BACKUP_DIR={resolvedBackupDir}""

set ""LOG_DIR=%LOCALAPPDATA%\CutCraft\Logs""
if ""%LOCALAPPDATA%""=="""" set ""LOG_DIR=%TEMP%""
if not exist ""!LOG_DIR!"" mkdir ""!LOG_DIR!"" >nul 2>&1
set ""UPDATER_LOG=!LOG_DIR!\updater.log""

echo [1/4] Waiting for CutCraft to close...
if not ""!TARGET_PID!""=="""" (
    powershell -NoProfile -Command ""Wait-Process -Id !TARGET_PID! -Timeout 30 -ErrorAction SilentlyContinue""
) else (
    timeout /t 2 /nobreak >nul
)

if not exist ""!UPDATE_PACKAGE!"" (
    set ""FAIL_REASON=Update package was not found at: !UPDATE_PACKAGE!""
    goto :update_failed
)

echo [2/4] Extracting update package: !UPDATE_PACKAGE!...
set ""STAGE_DIR=%TEMP%\CutCraft-stage-!TARGET_PID!-%RANDOM%""
if exist ""!STAGE_DIR!"" rmdir /s /q ""!STAGE_DIR!"" >nul 2>&1
mkdir ""!STAGE_DIR!"" >nul 2>&1

tar -xf ""!UPDATE_PACKAGE!"" -C ""!STAGE_DIR!""
if !ERRORLEVEL! NEQ 0 (
    echo [INFO] Falling back to PowerShell extraction...
    powershell -NoProfile -Command ""$ProgressPreference='SilentlyContinue'; try {{ Expand-Archive -Path '!UPDATE_PACKAGE!' -DestinationPath '!STAGE_DIR!' -Force -ErrorAction Stop }} catch {{ Write-Host ('[ERROR] ' + $_.Exception.Message); exit 1 }}""
)
if !ERRORLEVEL! NEQ 0 (
    set ""FAIL_REASON=Failed to extract update package '!UPDATE_PACKAGE!'.""
    goto :update_failed
)

echo [3/4] Backing up previous version and installing new files...
set ""CC_APP_DIR=!APP_DIR!""
set ""CC_STAGE_DIR=!STAGE_DIR!""
set ""CC_BACKUP_DIR=!BACKUP_DIR!""
powershell -NoProfile -ExecutionPolicy Bypass -Command ""$ErrorActionPreference='Stop'; $app=$env:CC_APP_DIR; $stage=$env:CC_STAGE_DIR; $backup=$env:CC_BACKUP_DIR; $dirs=Get-ChildItem -LiteralPath $stage -Directory; $files=Get-ChildItem -LiteralPath $stage -File; if ($files.Count -eq 0 -and $dirs.Count -eq 1) {{ $stage=$dirs[0].FullName }}; $backupTmp=$backup + '.tmp'; if (Test-Path -LiteralPath $backupTmp) {{ Remove-Item -LiteralPath $backupTmp -Recurse -Force }}; New-Item -ItemType Directory -Path $backupTmp -Force | Out-Null; if (Test-Path -LiteralPath $app) {{ Get-ChildItem -LiteralPath $app -Force | Where-Object {{ $_.Name -ne 'updates' }} | ForEach-Object {{ Copy-Item -LiteralPath $_.FullName -Destination $backupTmp -Recurse -Force -ErrorAction Stop }} }}; if (Test-Path -LiteralPath $backup) {{ Remove-Item -LiteralPath $backup -Recurse -Force }}; $backupParent=Split-Path -Parent $backup; if ($backupParent -and -not (Test-Path -LiteralPath $backupParent)) {{ New-Item -ItemType Directory -Path $backupParent -Force | Out-Null }}; Move-Item -LiteralPath $backupTmp -Destination $backup -Force; try {{ Get-ChildItem -LiteralPath $stage -Force | ForEach-Object {{ Copy-Item -LiteralPath $_.FullName -Destination $app -Recurse -Force -ErrorAction Stop }} }} catch {{ Write-Host ('[ERROR] Failed to copy new files: ' + $_.Exception.Message); Write-Host ('[INFO] Restoring previous version from backup: ' + $backup); $restoreFailed=$false; Get-ChildItem -LiteralPath $backup -Recurse -File -Force | ForEach-Object {{ $rel=$_.FullName.Substring($backup.Length).TrimStart('\','/'); $dest=Join-Path $app $rel; $destDir=Split-Path -Parent $dest; if ($destDir -and -not (Test-Path -LiteralPath $destDir)) {{ New-Item -ItemType Directory -Path $destDir -Force | Out-Null }}; try {{ Copy-Item -LiteralPath $_.FullName -Destination $dest -Force -ErrorAction Stop }} catch {{ $restoreFailed=$true; Write-Host ('[WARN] Could not overwrite ' + $rel + ': ' + $_.Exception.Message) }} }}; if ($restoreFailed) {{ exit 3 }}; Write-Host '[INFO] Previous version restored from backup.'; exit 2 }}""
set ""COPY_EXIT=!ERRORLEVEL!""

if exist ""!STAGE_DIR!"" rmdir /s /q ""!STAGE_DIR!"" >nul 2>&1

if !COPY_EXIT! EQU 2 (
    set ""FAIL_REASON=Failed to copy new update files into '!APP_DIR!'. The previous version has been restored from backup at '!BACKUP_DIR!'.""
    goto :update_failed
)
if !COPY_EXIT! EQU 3 (
    set ""FAIL_REASON=Failed to copy new update files into '!APP_DIR!', and some locked files could not be overwritten during restore. A full backup of the previous version is kept at '!BACKUP_DIR!'.""
    goto :update_failed
)
if !COPY_EXIT! NEQ 0 (
    set ""FAIL_REASON=Failed to back up or install update files into '!APP_DIR!' (exit code !COPY_EXIT!).""
    goto :update_failed
)

if exist ""!UPDATE_PACKAGE!"" del ""!UPDATE_PACKAGE!"" >nul 2>&1

echo [4/4] Relaunching CutCraft...
if ""!DO_RESTART!""==""1"" (
    if exist ""!APP_DIR!\!EXE_NAME!"" (
        start """" ""!APP_DIR!\!EXE_NAME!""
    )
)
if exist ""!LOG_DIR!"" (
    (echo [%DATE% %TIME%] [SUCCESS] Updated CutCraft in !APP_DIR!. Backup kept at !BACKUP_DIR!.)>>""!UPDATER_LOG!"" 2>nul
)
echo CutCraft update complete^^!
exit /b 0

:update_failed
if exist ""!STAGE_DIR!"" rmdir /s /q ""!STAGE_DIR!"" >nul 2>&1
color 0C
echo.
echo [ERROR] !FAIL_REASON!
echo [INFO] Backup location: !BACKUP_DIR!
echo [INFO] Updater log: !UPDATER_LOG!
if exist ""!LOG_DIR!"" (
    (echo [%DATE% %TIME%] [ERROR] !FAIL_REASON!)>>""!UPDATER_LOG!"" 2>nul
)
if ""%CUTCRAFT_UPDATER_NOPAUSE%""=="""" (
    set ""CC_ERR_MSG=!FAIL_REASON!""
    powershell -NoProfile -Command ""Add-Type -AssemblyName PresentationFramework; [System.Windows.MessageBox]::Show($env:CC_ERR_MSG, 'CutCraft - Update Failed', 'OK', 'Error') | Out-Null""
    pause
)
exit /b 1
";
    }

    /// <summary>
    /// Builds a self-contained updater batch script for single-file exe updates.
    /// Backs up and replaces ONLY the target executable file (never touches sibling files in the folder),
    /// restores the previous executable on failure, and relaunches the exact target path.
    /// </summary>
    public static string BuildSingleExeUpdaterScript(
        string newExePath,
        string targetExePath,
        int targetPid,
        bool restartApp = true,
        string? backupExePath = null)
    {
        var exeName = Path.GetFileName(targetExePath);
        if (string.IsNullOrWhiteSpace(exeName))
        {
            exeName = "CutCraft.exe";
        }
        var resolvedBackupExe = string.IsNullOrWhiteSpace(backupExePath)
            ? Path.Combine(GetDefaultBackupDirectory(), exeName)
            : backupExePath;
        var restartFlag = restartApp ? "1" : "0";

        return @$"@echo off
setlocal enabledelayedexpansion
title CutCraft Auto-Updater
color 0A

echo ========================================================
echo               CutCraft Auto-Updater
echo ========================================================

set ""NEW_EXE=%~1""
set ""TARGET_PID=%~2""
set ""DO_RESTART=%~3""
set ""TARGET_EXE=%~4""
set ""BACKUP_EXE=%~5""

if ""!NEW_EXE!""=="""" set ""NEW_EXE={newExePath}""
if ""!TARGET_PID!""=="""" set ""TARGET_PID={targetPid}""
if ""!DO_RESTART!""=="""" set ""DO_RESTART={restartFlag}""
if ""!TARGET_EXE!""=="""" set ""TARGET_EXE={targetExePath}""
if ""!BACKUP_EXE!""=="""" set ""BACKUP_EXE={resolvedBackupExe}""

set ""LOG_DIR=%LOCALAPPDATA%\CutCraft\Logs""
if ""%LOCALAPPDATA%""=="""" set ""LOG_DIR=%TEMP%""
if not exist ""!LOG_DIR!"" mkdir ""!LOG_DIR!"" >nul 2>&1
set ""UPDATER_LOG=!LOG_DIR!\updater.log""

echo [1/4] Waiting for CutCraft to close...
if not ""!TARGET_PID!""=="""" (
    powershell -NoProfile -Command ""Wait-Process -Id !TARGET_PID! -Timeout 30 -ErrorAction SilentlyContinue""
) else (
    timeout /t 2 /nobreak >nul
)

if not exist ""!NEW_EXE!"" (
    set ""FAIL_REASON=Downloaded update executable was not found at: !NEW_EXE!""
    goto :update_failed
)

echo [2/4] Backing up previous executable...
set ""CC_NEW_EXE=!NEW_EXE!""
set ""CC_TARGET_EXE=!TARGET_EXE!""
set ""CC_BACKUP_EXE=!BACKUP_EXE!""
powershell -NoProfile -ExecutionPolicy Bypass -Command ""$ErrorActionPreference='Stop'; $newExe=$env:CC_NEW_EXE; $targetExe=$env:CC_TARGET_EXE; $backupExe=$env:CC_BACKUP_EXE; $backupDir=Split-Path -Parent $backupExe; if ($backupDir -and -not (Test-Path -LiteralPath $backupDir)) {{ New-Item -ItemType Directory -Path $backupDir -Force | Out-Null }}; if (Test-Path -LiteralPath $targetExe) {{ $backupTmp=$backupExe + '.tmp'; if (Test-Path -LiteralPath $backupTmp) {{ Remove-Item -LiteralPath $backupTmp -Force }}; Copy-Item -LiteralPath $targetExe -Destination $backupTmp -Force -ErrorAction Stop; Move-Item -LiteralPath $backupTmp -Destination $backupExe -Force -ErrorAction Stop }}; $oldExe=$targetExe + '.cutcraft-old'; try {{ if (Test-Path -LiteralPath $oldExe) {{ Remove-Item -LiteralPath $oldExe -Force -ErrorAction Stop }}; if (Test-Path -LiteralPath $targetExe) {{ Move-Item -LiteralPath $targetExe -Destination $oldExe -Force -ErrorAction Stop }}; $targetDir=Split-Path -Parent $targetExe; if ($targetDir -and -not (Test-Path -LiteralPath $targetDir)) {{ New-Item -ItemType Directory -Path $targetDir -Force | Out-Null }}; try {{ Move-Item -LiteralPath $newExe -Destination $targetExe -Force -ErrorAction Stop }} catch {{ Copy-Item -LiteralPath $newExe -Destination $targetExe -Force -ErrorAction Stop; Remove-Item -LiteralPath $newExe -Force -ErrorAction SilentlyContinue }}; if (Test-Path -LiteralPath $oldExe) {{ Remove-Item -LiteralPath $oldExe -Force -ErrorAction SilentlyContinue }} }} catch {{ Write-Host ('[ERROR] Failed to replace executable: ' + $_.Exception.Message); $restored=$false; if (Test-Path -LiteralPath $oldExe) {{ try {{ Move-Item -LiteralPath $oldExe -Destination $targetExe -Force -ErrorAction Stop; $restored=$true }} catch {{ Write-Host ('[WARN] Could not move old exe back: ' + $_.Exception.Message) }} }}; if (-not $restored -and (Test-Path -LiteralPath $backupExe)) {{ try {{ Copy-Item -LiteralPath $backupExe -Destination $targetExe -Force -ErrorAction Stop; $restored=$true }} catch {{ Write-Host ('[WARN] Could not restore backup exe: ' + $_.Exception.Message) }} }}; if ($restored) {{ exit 2 }}; exit 3 }}""
set ""REPLACE_EXIT=!ERRORLEVEL!""

if !REPLACE_EXIT! EQU 2 (
    set ""FAIL_REASON=Failed to replace '!TARGET_EXE!'. The previous executable has been restored from backup at '!BACKUP_EXE!'.""
    goto :update_failed
)
if !REPLACE_EXIT! EQU 3 (
    set ""FAIL_REASON=Failed to replace '!TARGET_EXE!', and automatic restore failed. A backup of the previous executable is kept at '!BACKUP_EXE!'.""
    goto :update_failed
)
if !REPLACE_EXIT! NEQ 0 (
    set ""FAIL_REASON=Failed to back up or replace '!TARGET_EXE!' (exit code !REPLACE_EXIT!).""
    goto :update_failed
)

if exist ""!NEW_EXE!"" del ""!NEW_EXE!"" >nul 2>&1

echo [3/4] Logging update result...
if exist ""!LOG_DIR!"" (
    (echo [%DATE% %TIME%] [SUCCESS] Replaced CutCraft executable !TARGET_EXE!. Backup kept at !BACKUP_EXE!.)>>""!UPDATER_LOG!"" 2>nul
)

echo [4/4] Relaunching CutCraft...
if ""!DO_RESTART!""==""1"" (
    if exist ""!TARGET_EXE!"" (
        start """" ""!TARGET_EXE!""
    )
)
echo CutCraft update complete^^!
exit /b 0

:update_failed
color 0C
echo.
echo [ERROR] !FAIL_REASON!
echo [INFO] Backup location: !BACKUP_EXE!
echo [INFO] Updater log: !UPDATER_LOG!
if exist ""!LOG_DIR!"" (
    (echo [%DATE% %TIME%] [ERROR] !FAIL_REASON!)>>""!UPDATER_LOG!"" 2>nul
)
if ""%CUTCRAFT_UPDATER_NOPAUSE%""=="""" (
    set ""CC_ERR_MSG=!FAIL_REASON!""
    powershell -NoProfile -Command ""Add-Type -AssemblyName PresentationFramework; [System.Windows.MessageBox]::Show($env:CC_ERR_MSG, 'CutCraft - Update Failed', 'OK', 'Error') | Out-Null""
    pause
)
exit /b 1
";
    }

    /// <summary>
    /// Launches the updater batch script to wait for the host process, replace the executable (or zip files), and restart.
    /// </summary>
    public bool ApplyUpdate(string updatePackagePath, bool restartApp = true, int? targetPid = null, string? targetExePath = null)
    {
        try
        {
            if (!File.Exists(updatePackagePath))
            {
                return false;
            }

            var pid = targetPid ?? Process.GetCurrentProcess().Id;
            var restartFlag = restartApp ? "1" : "0";
            var tempScriptPath = Path.Combine(Path.GetTempPath(), $"CutCraft-updater-{pid}.bat");
            ProcessStartInfo startInfo;

            if (updatePackagePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var resolvedTargetExe = string.IsNullOrWhiteSpace(targetExePath)
                    ? GetExecutablePath()
                    : targetExePath;
                if (string.IsNullOrWhiteSpace(resolvedTargetExe))
                {
                    return false;
                }

                var backupExePath = Path.Combine(GetDefaultBackupDirectory(), Path.GetFileName(resolvedTargetExe));
                var scriptContent = BuildSingleExeUpdaterScript(updatePackagePath, resolvedTargetExe, pid, restartApp, backupExePath);
                File.WriteAllText(tempScriptPath, scriptContent);

                startInfo = new ProcessStartInfo
                {
                    FileName = tempScriptPath,
                    Arguments = $"\"{updatePackagePath}\" {pid} {restartFlag} \"{resolvedTargetExe}\" \"{backupExePath}\"",
                    UseShellExecute = true,
                    CreateNoWindow = false,
                    WorkingDirectory = Path.GetTempPath()
                };
            }
            else
            {
                var appDir = GetExecutableDirectory().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var backupDir = GetDefaultBackupDirectory();
                // Run the updater script from Temp so extraction can safely overwrite appDir\updater.bat without self-modification issues.
                var scriptContent = BuildUpdaterScript(updatePackagePath, appDir, pid, restartApp, backupDir);
                File.WriteAllText(tempScriptPath, scriptContent);

                startInfo = new ProcessStartInfo
                {
                    FileName = tempScriptPath,
                    Arguments = $"\"{updatePackagePath}\" {pid} {restartFlag} \"{appDir}\" \"{backupDir}\"",
                    UseShellExecute = true,
                    CreateNoWindow = false,
                    WorkingDirectory = Path.GetTempPath()
                };
            }

            Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

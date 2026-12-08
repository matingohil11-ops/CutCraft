param(
    [Parameter(Mandatory = $true)]
    [string]$DestinationDir,
    [string]$FFmpegZipUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip",
    [string]$CacheDir = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$noticesSource = Join-Path $repoRoot "THIRD-PARTY-NOTICES.txt"
if (-not (Test-Path -LiteralPath $noticesSource)) {
    throw "Missing required notices file: $noticesSource"
}

if (-not (Test-Path -LiteralPath $DestinationDir)) {
    New-Item -ItemType Directory -Path $DestinationDir -Force | Out-Null
}

$resolvedDest = (Resolve-Path -LiteralPath $DestinationDir).Path
if ([string]::IsNullOrWhiteSpace($CacheDir)) {
    $CacheDir = Join-Path ([System.IO.Path]::GetTempPath()) "CutCraft-ffmpeg-cache"
}
if (-not (Test-Path -LiteralPath $CacheDir)) {
    New-Item -ItemType Directory -Path $CacheDir -Force | Out-Null
}

$zipFileName = [System.IO.Path]::GetFileName(([Uri]$FFmpegZipUrl).LocalPath)
if ([string]::IsNullOrWhiteSpace($zipFileName)) {
    $zipFileName = "ffmpeg-win64-gpl.zip"
}
$zipPath = Join-Path $CacheDir $zipFileName

if (-not (Test-Path -LiteralPath $zipPath) -or (Get-Item -LiteralPath $zipPath).Length -lt 1048576) {
    Write-Host "Downloading FFmpeg package from $FFmpegZipUrl..." -ForegroundColor Yellow
    $tempZip = "$zipPath.tmp"
    if (Test-Path -LiteralPath $tempZip) {
        Remove-Item -LiteralPath $tempZip -Force
    }

    if (Get-Command curl.exe -ErrorAction SilentlyContinue) {
        & curl.exe -fL --retry 3 --retry-delay 2 -o $tempZip $FFmpegZipUrl
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to download FFmpeg archive from $FFmpegZipUrl (curl exit code $LASTEXITCODE)."
        }
    }
    else {
        Invoke-WebRequest -Uri $FFmpegZipUrl -OutFile $tempZip -UseBasicParsing
    }

    Move-Item -LiteralPath $tempZip -Destination $zipPath -Force
}
else {
    Write-Host "Using cached FFmpeg archive: $zipPath" -ForegroundColor Gray
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $extractedMap = @{
        "ffmpeg.exe"  = $false
        "ffprobe.exe" = $false
        "LICENSE.txt" = $false
    }

    foreach ($entry in $archive.Entries) {
        $normalized = $entry.FullName.Replace('\', '/')
        if ($normalized.EndsWith("/bin/ffmpeg.exe", [System.StringComparison]::OrdinalIgnoreCase)) {
            $outPath = Join-Path $resolvedDest "ffmpeg.exe"
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $outPath, $true)
            $extractedMap["ffmpeg.exe"] = $true
        }
        elseif ($normalized.EndsWith("/bin/ffprobe.exe", [System.StringComparison]::OrdinalIgnoreCase)) {
            $outPath = Join-Path $resolvedDest "ffprobe.exe"
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $outPath, $true)
            $extractedMap["ffprobe.exe"] = $true
        }
        elseif ($normalized -match '^[^/]+/LICENSE\.txt$' -or $normalized.Equals("LICENSE.txt", [System.StringComparison]::OrdinalIgnoreCase)) {
            $outPath = Join-Path $resolvedDest "FFMPEG-LICENSE.txt"
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $outPath, $true)
            $extractedMap["LICENSE.txt"] = $true
        }
    }

    foreach ($key in $extractedMap.Keys) {
        if (-not $extractedMap[$key]) {
            throw "Required file '$key' was not found in FFmpeg archive '$zipPath'."
        }
    }
}
finally {
    $archive.Dispose()
}

Copy-Item -LiteralPath $noticesSource -Destination (Join-Path $resolvedDest "THIRD-PARTY-NOTICES.txt") -Force

foreach ($required in @("ffmpeg.exe", "ffprobe.exe", "FFMPEG-LICENSE.txt", "THIRD-PARTY-NOTICES.txt")) {
    $p = Join-Path $resolvedDest $required
    if (-not (Test-Path -LiteralPath $p) -or (Get-Item -LiteralPath $p).Length -eq 0) {
        throw "Verification failed: '$p' is missing or empty."
    }
}

Write-Host "[OK] Bundled ffmpeg.exe, ffprobe.exe, FFMPEG-LICENSE.txt, and THIRD-PARTY-NOTICES.txt into $resolvedDest" -ForegroundColor Green

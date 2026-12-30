param(
    [string]$DestinationDir = "",
    [string]$EmbedDir = "",
    [string]$LocalSourceDir = "",
    [switch]$SkipPlainCopy = $false,
    [string]$FFmpegZipUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip",
    [string]$CacheDir = ""
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($DestinationDir) -and [string]::IsNullOrWhiteSpace($EmbedDir)) {
    throw "Specify -DestinationDir and/or -EmbedDir."
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$noticesSource = Join-Path $repoRoot "THIRD-PARTY-NOTICES.txt"
if (-not (Test-Path -LiteralPath $noticesSource)) {
    throw "Missing required notices file: $noticesSource"
}

$stagingDir = ""
$cleanupStaging = $false
if (-not [string]::IsNullOrWhiteSpace($DestinationDir) -and -not $SkipPlainCopy) {
    if (-not (Test-Path -LiteralPath $DestinationDir)) {
        New-Item -ItemType Directory -Path $DestinationDir -Force | Out-Null
    }
    $stagingDir = (Resolve-Path -LiteralPath $DestinationDir).Path
}
else {
    $stagingDir = Join-Path ([System.IO.Path]::GetTempPath()) ("CutCraft-ffmpeg-stage-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null
    $cleanupStaging = $true
}

try {
    if (-not [string]::IsNullOrWhiteSpace($LocalSourceDir)) {
        $resolvedSource = (Resolve-Path -LiteralPath $LocalSourceDir).Path
        foreach ($name in @("ffmpeg.exe", "ffprobe.exe", "FFMPEG-LICENSE.txt")) {
            $src = Join-Path $resolvedSource $name
            if (-not (Test-Path -LiteralPath $src) -or (Get-Item -LiteralPath $src).Length -eq 0) {
                throw "Missing required local source file: $src"
            }
            Copy-Item -LiteralPath $src -Destination (Join-Path $stagingDir $name) -Force
        }
    }
    else {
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
                    $outPath = Join-Path $stagingDir "ffmpeg.exe"
                    [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $outPath, $true)
                    $extractedMap["ffmpeg.exe"] = $true
                }
                elseif ($normalized.EndsWith("/bin/ffprobe.exe", [System.StringComparison]::OrdinalIgnoreCase)) {
                    $outPath = Join-Path $stagingDir "ffprobe.exe"
                    [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $outPath, $true)
                    $extractedMap["ffprobe.exe"] = $true
                }
                elseif ($normalized -match '^[^/]+/LICENSE\.txt$' -or $normalized.Equals("LICENSE.txt", [System.StringComparison]::OrdinalIgnoreCase)) {
                    $outPath = Join-Path $stagingDir "FFMPEG-LICENSE.txt"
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
    }

    Copy-Item -LiteralPath $noticesSource -Destination (Join-Path $stagingDir "THIRD-PARTY-NOTICES.txt") -Force

    $requiredFiles = @("ffmpeg.exe", "ffprobe.exe", "FFMPEG-LICENSE.txt", "THIRD-PARTY-NOTICES.txt")
    foreach ($required in $requiredFiles) {
        $p = Join-Path $stagingDir $required
        if (-not (Test-Path -LiteralPath $p) -or (Get-Item -LiteralPath $p).Length -eq 0) {
            throw "Verification failed: '$p' is missing or empty."
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($EmbedDir)) {
        if (-not (Test-Path -LiteralPath $EmbedDir)) {
            New-Item -ItemType Directory -Path $EmbedDir -Force | Out-Null
        }
        $resolvedEmbed = (Resolve-Path -LiteralPath $EmbedDir).Path

        $entries = @()
        $totalUncompressed = [long]0
        $hashLines = @()

        foreach ($name in $requiredFiles) {
            $srcPath = Join-Path $stagingDir $name
            $srcInfo = Get-Item -LiteralPath $srcPath
            $fileHash = (Get-FileHash -LiteralPath $srcPath -Algorithm SHA256).Hash.ToUpperInvariant()
            $gzName = "$name.gz"
            $gzPath = Join-Path $resolvedEmbed $gzName
            $gzTmp = "$gzPath.tmp"
            if (Test-Path -LiteralPath $gzTmp) { Remove-Item -LiteralPath $gzTmp -Force }

            Write-Host "Compressing $name -> $gzName..." -ForegroundColor Yellow
            $inStream = [System.IO.File]::OpenRead($srcPath)
            try {
                $outStream = [System.IO.File]::Create($gzTmp)
                try {
                    $gzipStream = [System.IO.Compression.GZipStream]::new($outStream, [System.IO.Compression.CompressionLevel]::Optimal)
                    try {
                        $inStream.CopyTo($gzipStream)
                    }
                    finally {
                        $gzipStream.Dispose()
                    }
                }
                finally {
                    $outStream.Dispose()
                }
            }
            finally {
                $inStream.Dispose()
            }

            Move-Item -LiteralPath $gzTmp -Destination $gzPath -Force
            $totalUncompressed += [long]$srcInfo.Length
            $hashLines += "${name}:${fileHash}"
            $entries += [ordered]@{
                name             = $name
                resourceName     = "CutCraft.BundledTools.$gzName"
                uncompressedSize = [long]$srcInfo.Length
            }
        }

        $combinedBytes = [System.Text.Encoding]::UTF8.GetBytes(($hashLines -join "`n"))
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try {
            $combinedHash = ([BitConverter]::ToString($sha.ComputeHash($combinedBytes)) -replace '-', '').ToLowerInvariant().Substring(0, 16)
        }
        finally {
            $sha.Dispose()
        }

        $manifest = [ordered]@{
            hash                   = $combinedHash
            totalUncompressedBytes = $totalUncompressed
            entries                = $entries
        }
        $manifestPath = Join-Path $resolvedEmbed "tools-manifest.json"
        $manifestJson = $manifest | ConvertTo-Json -Depth 5
        [System.IO.File]::WriteAllText($manifestPath, $manifestJson + "`n", [System.Text.UTF8Encoding]::new($false))

        Write-Host "[OK] Compressed embedded FFmpeg tools (hash=$combinedHash) into $resolvedEmbed" -ForegroundColor Green
    }

    if (-not [string]::IsNullOrWhiteSpace($DestinationDir) -and -not $SkipPlainCopy) {
        Write-Host "[OK] Bundled ffmpeg.exe, ffprobe.exe, FFMPEG-LICENSE.txt, and THIRD-PARTY-NOTICES.txt into $stagingDir" -ForegroundColor Green
    }
}
finally {
    if ($cleanupStaging -and -not [string]::IsNullOrWhiteSpace($stagingDir) -and (Test-Path -LiteralPath $stagingDir)) {
        Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

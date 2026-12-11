using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using CutCraft.Core.Models;

namespace CutCraft.Media.Export;

public interface IMediaExporter
{
    Task<ExportResult> ExportProjectAsync(
        Project project,
        ExportSettings settings,
        IProgress<double>? progress = null,
        CancellationToken ct = default);
}

public class FFmpegProcessExporter : IMediaExporter
{
    private readonly string _ffmpegPath;
    private readonly FFmpegFilterGraphBuilder _builder;

    public FFmpegProcessExporter(string? ffmpegPath = null)
    {
        _ffmpegPath = FFmpegToolLocator.ResolveToolPath(ffmpegPath, "ffmpeg");
        _builder = new FFmpegFilterGraphBuilder();
    }

    public async Task<ExportResult> ExportProjectAsync(
        Project project,
        ExportSettings settings,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var result = new ExportResult
        {
            OutputFilePath = settings.OutputPath
        };

        if (ct.IsCancellationRequested)
        {
            result.Success = false;
            result.WasCancelled = true;
            result.ErrorMessage = "Export cancelled.";
            return result;
        }

        FFmpegCommandArgs commandArgs;
        try
        {
            commandArgs = _builder.BuildExportCommand(project, settings);
        }
        catch (MissingMediaException ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            return result;
        }

        var totalDuration = project.Duration;
        if (totalDuration <= TimeSpan.Zero)
        {
            totalDuration = TimeSpan.FromSeconds(5);
        }

        var outDir = Path.GetDirectoryName(settings.OutputPath);
        if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = commandArgs.FullCommandLine,
            RedirectStandardError = true,
            RedirectStandardOutput = false,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        var errorOutput = new System.Text.StringBuilder();
        var errorLock = new object();

        // Regex to parse FFmpeg progress: time=00:01:23.45
        var timeRegex = new Regex(@"time=(\d+):(\d+):(\d+\.\d+)", RegexOptions.Compiled);

        process.ErrorDataReceived += (sender, e) =>
        {
            if (e.Data == null) return;
            lock (errorLock)
            {
                errorOutput.AppendLine(e.Data);
            }

            var match = timeRegex.Match(e.Data);
            if (match.Success && double.TryParse(match.Groups[1].Value, out var hours) &&
                double.TryParse(match.Groups[2].Value, out var minutes) &&
                double.TryParse(match.Groups[3].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var seconds))
            {
                var currentTime = TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds);
                var pct = Math.Min(1.0, currentTime.TotalSeconds / totalDuration.TotalSeconds);
                progress?.Report(pct);
            }
        };

        try
        {
            process.Start();
            process.BeginErrorReadLine();

            await process.WaitForExitAsync(ct);
            process.WaitForExit(); // Flush async stderr reads

            if (ct.IsCancellationRequested)
            {
                KillAndCleanUp(process, settings.OutputPath);
                result.Success = false;
                result.WasCancelled = true;
                result.ErrorMessage = "Export cancelled.";
            }
            else if (process.ExitCode == 0 && File.Exists(settings.OutputPath))
            {
                result.Success = true;
                result.Duration = totalDuration;
                result.FileSizeBytes = new FileInfo(settings.OutputPath).Length;
                progress?.Report(1.0);
            }
            else
            {
                string errText;
                lock (errorLock) { errText = errorOutput.ToString(); }
                result.Success = false;
                result.ErrorMessage = $"FFmpeg exited with code {process.ExitCode}: {errText}";
            }
        }
        catch (OperationCanceledException)
        {
            KillAndCleanUp(process, settings.OutputPath);
            result.Success = false;
            result.WasCancelled = true;
            result.ErrorMessage = "Export cancelled.";
        }
        catch (Win32Exception)
        {
            result.Success = false;
            var status = FFmpegToolLocator.CheckAvailability();
            result.ErrorMessage = status.IsComplete
                ? $"FFmpeg could not be launched from '{_ffmpegPath}'."
                : FFmpegToolLocator.BuildMissingToolsMessage(status);
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
        }

        return result;
    }

    private static void KillAndCleanUp(Process process, string outputPath)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch { }

        TryDeletePartialOutput(outputPath);
    }

    public static void TryDeletePartialOutput(string? outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath)) return;

        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (File.Exists(outputPath))
                {
                    File.Delete(outputPath);
                }
                return;
            }
            catch
            {
                Thread.Sleep(50);
            }
        }
    }
}

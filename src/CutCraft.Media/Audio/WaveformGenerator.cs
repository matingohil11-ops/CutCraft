using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;

namespace CutCraft.Media.Audio;

public class WaveformPoint
{
    public float Min { get; set; }
    public float Max { get; set; }
}

public class WaveformGenerator
{
    /// <summary>
    /// Generates normalized audio peak points (-1.0 to 1.0) for visual waveform rendering.
    /// </summary>
    public static async Task<List<WaveformPoint>> GenerateWaveformDataAsync(string audioOrVideoFilePath, int targetPointCount = 1000, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var points = new List<WaveformPoint>();
            if (!File.Exists(audioOrVideoFilePath)) return points;

            try
            {
                var ffmpegPath = FFmpegToolLocator.ResolveToolPath(null, "ffmpeg");
                var psi = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("-v");
                psi.ArgumentList.Add("error");
                psi.ArgumentList.Add("-i");
                psi.ArgumentList.Add(audioOrVideoFilePath);
                psi.ArgumentList.Add("-vn");
                psi.ArgumentList.Add("-ac");
                psi.ArgumentList.Add("1");
                psi.ArgumentList.Add("-ar");
                psi.ArgumentList.Add("8000");
                psi.ArgumentList.Add("-f");
                psi.ArgumentList.Add("s16le");
                psi.ArgumentList.Add("-");

                using var process = Process.Start(psi)
                    ?? throw new InvalidOperationException("Failed to start ffmpeg process.");

                using var cancelRegistration = ct.Register(() =>
                {
                    try
                    {
                        if (!process.HasExited)
                            process.Kill(entireProcessTree: true);
                    }
                    catch { }
                });

                var stderrTask = process.StandardError.ReadToEndAsync();
                using var pcmStream = new MemoryStream();
                var readBuffer = new byte[8192];
                int bytesRead;

                while ((bytesRead = process.StandardOutput.BaseStream.Read(readBuffer, 0, readBuffer.Length)) > 0)
                {
                    if (ct.IsCancellationRequested)
                    {
                        try
                        {
                            if (!process.HasExited)
                                process.Kill(entireProcessTree: true);
                        }
                        catch { }
                        return points;
                    }

                    pcmStream.Write(readBuffer, 0, bytesRead);
                }

                process.WaitForExit();
                var stderr = stderrTask.GetAwaiter().GetResult();

                if (ct.IsCancellationRequested)
                    return points;

                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException($"ffmpeg exited with code {process.ExitCode}: {stderr.Trim()}");
                }

                int totalSamples = (int)(pcmStream.Length / 2);
                if (totalSamples == 0)
                    return points;

                int samplesPerPoint = Math.Max(1, totalSamples / Math.Max(1, targetPointCount));
                var pcmBytes = pcmStream.GetBuffer();

                for (int offset = 0; offset < totalSamples; offset += samplesPerPoint)
                {
                    if (ct.IsCancellationRequested) break;

                    int end = Math.Min(totalSamples, offset + samplesPerPoint);
                    float max = float.MinValue;
                    float min = float.MaxValue;

                    for (int i = offset; i < end; i++)
                    {
                        short raw = BinaryPrimitives.ReadInt16LittleEndian(pcmBytes.AsSpan(i * 2, 2));
                        float sample = raw / 32768f;
                        if (sample > max) max = sample;
                        if (sample < min) min = sample;
                    }

                    if (max == float.MinValue) max = 0;
                    if (min == float.MaxValue) min = 0;

                    points.Add(new WaveformPoint { Min = min, Max = max });
                }
            }
            catch
            {
                // Fallback: generate placeholder waveform if ffmpeg can't decode audio directly
                for (int i = 0; i < targetPointCount; i++)
                {
                    float val = (float)(Math.Sin(i * 0.1) * 0.5);
                    points.Add(new WaveformPoint { Min = -Math.Abs(val), Max = Math.Abs(val) });
                }
            }

            return points;
        }, ct);
    }
}

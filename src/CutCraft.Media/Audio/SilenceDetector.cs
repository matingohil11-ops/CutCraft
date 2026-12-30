using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using CutCraft.Core.Commands;
using CutCraft.Core.Models;

namespace CutCraft.Media.Audio;

public sealed record SilenceInterval(TimeSpan Start, TimeSpan End)
{
    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;
}

public sealed record SpeechSegment(TimeSpan Start, TimeSpan End)
{
    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;
}

public sealed record SilenceDetectionOptions(
    double NoiseThresholdDb = -30.0,
    double MinSilenceDurationSeconds = 0.35,
    double MinSpeechDurationSeconds = 0.05)
{
    public static SilenceDetectionOptions Default { get; } = new();
}

public sealed record SilenceDetectionResult(
    TimeSpan MediaDuration,
    IReadOnlyList<SilenceInterval> Silences,
    IReadOnlyList<SpeechSegment> SpeechSegments);

public sealed record SilenceTrimProposal(
    TrimEdge Edge,
    TimeSpan NewSourcePoint,
    TimeSpan TrimmedAmount);

public interface ISpeechSegmentDetector
{
    Task<SilenceDetectionResult> DetectAsync(
        string filePath,
        TimeSpan? knownDuration = null,
        SilenceDetectionOptions? options = null,
        CancellationToken ct = default);

    void InvalidateCache(string filePath);
    void ClearCache();
}

/// <summary>
/// Runs FFmpeg silencedetect on a media file, parses silence intervals into spoken segments,
/// and caches results per source file so repeated navigation keypresses do not re-run FFmpeg.
/// </summary>
public sealed partial class SilenceDetector : ISpeechSegmentDetector
{
    private readonly record struct CacheKey(
        string NormalizedPath,
        long LastWriteUtcTicks,
        long FileSizeBytes,
        double NoiseThresholdDb,
        double MinSilenceDurationSeconds,
        double MinSpeechDurationSeconds);

    private readonly string _ffmpegPath;
    private readonly Func<string, TimeSpan?, SilenceDetectionOptions, CancellationToken, Task<SilenceDetectionResult>>? _customRunner;
    private readonly ConcurrentDictionary<CacheKey, Lazy<Task<SilenceDetectionResult>>> _cache = new();

    public SilenceDetector(string? ffmpegPath = null)
    {
        _ffmpegPath = FFmpegToolLocator.ResolveToolPath(ffmpegPath, "ffmpeg");
    }

    public SilenceDetector(
        Func<string, TimeSpan?, SilenceDetectionOptions, CancellationToken, Task<SilenceDetectionResult>> customRunner)
    {
        _ffmpegPath = string.Empty;
        _customRunner = customRunner ?? throw new ArgumentNullException(nameof(customRunner));
    }

    public int CachedEntryCount => _cache.Count;

    public Task<SilenceDetectionResult> DetectAsync(
        string filePath,
        TimeSpan? knownDuration = null,
        SilenceDetectionOptions? options = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return Task.FromResult(new SilenceDetectionResult(
                TimeSpan.Zero,
                Array.Empty<SilenceInterval>(),
                Array.Empty<SpeechSegment>()));
        }

        var opts = options ?? SilenceDetectionOptions.Default;
        var fullPath = Path.GetFullPath(filePath);
        var info = new FileInfo(fullPath);
        var key = new CacheKey(
            fullPath.ToUpperInvariant(),
            info.LastWriteTimeUtc.Ticks,
            info.Length,
            opts.NoiseThresholdDb,
            opts.MinSilenceDurationSeconds,
            opts.MinSpeechDurationSeconds);

        var lazy = _cache.GetOrAdd(key, _ => new Lazy<Task<SilenceDetectionResult>>(
            () => _customRunner != null
                ? _customRunner(fullPath, knownDuration, opts, CancellationToken.None)
                : RunFFmpegSilenceDetectAsync(fullPath, knownDuration, opts, CancellationToken.None),
            LazyThreadSafetyMode.ExecutionAndPublication));

        var task = lazy.Value;
        // Evict faulted/cancelled entries so a transient failure does not poison the cache.
        if (task.IsCompleted && (task.IsFaulted || task.IsCanceled))
        {
            _cache.TryRemove(key, out _);
            return DetectAsync(filePath, knownDuration, opts, ct);
        }

        return ct.CanBeCanceled ? task.WaitAsync(ct) : task;
    }

    public void InvalidateCache(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        var normalized = Path.GetFullPath(filePath).ToUpperInvariant();
        foreach (var key in _cache.Keys)
        {
            if (string.Equals(key.NormalizedPath, normalized, StringComparison.Ordinal))
            {
                _cache.TryRemove(key, out _);
            }
        }
    }

    public void ClearCache() => _cache.Clear();

    private async Task<SilenceDetectionResult> RunFFmpegSilenceDetectAsync(
        string filePath,
        TimeSpan? knownDuration,
        SilenceDetectionOptions options,
        CancellationToken ct)
    {
        var filter = string.Create(
            CultureInfo.InvariantCulture,
            $"silencedetect=noise={options.NoiseThresholdDb:0.##}dB:d={options.MinSilenceDurationSeconds:0.###}");

        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-nostats");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(filePath);
        psi.ArgumentList.Add("-vn");
        psi.ArgumentList.Add("-af");
        psi.ArgumentList.Add(filter);
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("null");
        psi.ArgumentList.Add("-");

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start ffmpeg for silence detection.");

        using var cancelRegistration = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch { }
        });

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
        await stdoutTask.ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"ffmpeg silencedetect exited with code {process.ExitCode}: {stderr.Trim()}");
        }

        return ParseOutput(stderr, knownDuration, TimeSpan.FromSeconds(Math.Max(0.0, options.MinSpeechDurationSeconds)));
    }

    /// <summary>
    /// Parses FFmpeg silencedetect stderr output into silence intervals and spoken segments.
    /// </summary>
    public static SilenceDetectionResult ParseOutput(
        string ffmpegStderr,
        TimeSpan? totalDuration = null,
        TimeSpan? minSpeechDuration = null)
    {
        var duration = totalDuration is { } td && td > TimeSpan.Zero
            ? td
            : ParseDurationFromStderr(ffmpegStderr);

        var silences = ParseSilenceIntervals(ffmpegStderr, duration > TimeSpan.Zero ? duration : null);
        var speech = ComputeSpokenSegments(silences, duration, minSpeechDuration);
        return new SilenceDetectionResult(duration, silences, speech);
    }

    /// <summary>
    /// Extracts the media Duration header reported by FFmpeg stderr, if present.
    /// </summary>
    public static TimeSpan ParseDurationFromStderr(string ffmpegStderr)
    {
        if (string.IsNullOrWhiteSpace(ffmpegStderr))
            return TimeSpan.Zero;

        var match = DurationRegex().Match(ffmpegStderr);
        if (!match.Success)
            return TimeSpan.Zero;

        if (int.TryParse(match.Groups["h"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours) &&
            int.TryParse(match.Groups["m"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) &&
            double.TryParse(match.Groups["s"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            var total = TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(seconds);
            return total > TimeSpan.Zero ? total : TimeSpan.Zero;
        }

        return TimeSpan.Zero;
    }

    /// <summary>
    /// Parses silence_start / silence_end log lines from FFmpeg silencedetect output
    /// into normalized, sorted, non-overlapping silence intervals.
    /// </summary>
    public static IReadOnlyList<SilenceInterval> ParseSilenceIntervals(
        string ffmpegStderr,
        TimeSpan? totalDuration = null)
    {
        if (string.IsNullOrWhiteSpace(ffmpegStderr))
            return Array.Empty<SilenceInterval>();

        var raw = new List<SilenceInterval>();
        double? pendingStartSeconds = null;

        using var reader = new StringReader(ffmpegStderr);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var startMatch = SilenceStartRegex().Match(line);
            if (startMatch.Success &&
                double.TryParse(startMatch.Groups["start"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var startSec))
            {
                pendingStartSeconds = Math.Max(0.0, startSec);
                continue;
            }

            var endMatch = SilenceEndRegex().Match(line);
            if (endMatch.Success &&
                double.TryParse(endMatch.Groups["end"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var endSec))
            {
                double resolvedStart;
                if (pendingStartSeconds.HasValue)
                {
                    resolvedStart = pendingStartSeconds.Value;
                    pendingStartSeconds = null;
                }
                else if (endMatch.Groups["dur"].Success &&
                         double.TryParse(endMatch.Groups["dur"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var durSec))
                {
                    resolvedStart = Math.Max(0.0, endSec - durSec);
                }
                else
                {
                    resolvedStart = 0.0;
                }

                var clampedEnd = Math.Max(resolvedStart, endSec);
                if (totalDuration is { } maxDur && maxDur > TimeSpan.Zero)
                {
                    var maxSec = maxDur.TotalSeconds;
                    resolvedStart = Math.Clamp(resolvedStart, 0.0, maxSec);
                    clampedEnd = Math.Clamp(clampedEnd, 0.0, maxSec);
                }

                if (clampedEnd > resolvedStart)
                {
                    raw.Add(new SilenceInterval(
                        TimeSpan.FromSeconds(resolvedStart),
                        TimeSpan.FromSeconds(clampedEnd)));
                }
            }
        }

        if (pendingStartSeconds.HasValue && totalDuration is { } trailingDur && trailingDur > TimeSpan.Zero)
        {
            var start = Math.Clamp(pendingStartSeconds.Value, 0.0, trailingDur.TotalSeconds);
            if (trailingDur.TotalSeconds > start)
            {
                raw.Add(new SilenceInterval(TimeSpan.FromSeconds(start), trailingDur));
            }
        }

        return MergeSilences(raw);
    }

    /// <summary>
    /// Inverts silence intervals against total duration to produce spoken segments.
    /// </summary>
    public static IReadOnlyList<SpeechSegment> ComputeSpokenSegments(
        IReadOnlyList<SilenceInterval> silences,
        TimeSpan totalDuration,
        TimeSpan? minSpeechDuration = null)
    {
        if (totalDuration <= TimeSpan.Zero)
            return Array.Empty<SpeechSegment>();

        var minSpeech = minSpeechDuration ?? TimeSpan.FromMilliseconds(50);
        if (minSpeech < TimeSpan.Zero) minSpeech = TimeSpan.Zero;

        var merged = MergeSilences(silences);
        var speech = new List<SpeechSegment>();
        var cursor = TimeSpan.Zero;

        foreach (var silence in merged)
        {
            var sStart = silence.Start < TimeSpan.Zero ? TimeSpan.Zero : silence.Start;
            var sEnd = silence.End > totalDuration ? totalDuration : silence.End;
            if (sEnd <= sStart) continue;

            if (sStart > cursor)
            {
                var gap = sStart - cursor;
                if (gap >= minSpeech)
                {
                    speech.Add(new SpeechSegment(cursor, sStart));
                }
            }

            if (sEnd > cursor)
            {
                cursor = sEnd;
            }
        }

        if (totalDuration > cursor && (totalDuration - cursor) >= minSpeech)
        {
            speech.Add(new SpeechSegment(cursor, totalDuration));
        }

        return speech;
    }

    /// <summary>
    /// Maps source-media spoken segments onto a clip's timeline range, respecting InPoint, OutPoint, and Speed.
    /// </summary>
    public static IReadOnlyList<SpeechSegment> MapToTimeline(Clip clip, IReadOnlyList<SpeechSegment> sourceSegments)
    {
        if (clip == null || sourceSegments.Count == 0)
            return Array.Empty<SpeechSegment>();

        var safeSpeed = Math.Max(0.1, clip.Speed);
        var mapped = new List<SpeechSegment>();

        foreach (var seg in sourceSegments)
        {
            var start = seg.Start > clip.InPoint ? seg.Start : clip.InPoint;
            var end = seg.End < clip.OutPoint ? seg.End : clip.OutPoint;
            if (end <= start) continue;

            var timelineStart = clip.TimelineStart + TimeSpan.FromSeconds((start - clip.InPoint).TotalSeconds / safeSpeed);
            var timelineEnd = clip.TimelineStart + TimeSpan.FromSeconds((end - clip.InPoint).TotalSeconds / safeSpeed);
            mapped.Add(new SpeechSegment(timelineStart, timelineEnd));
        }

        return mapped;
    }

    public static TimeSpan? FindNextSpeechStart(
        TimeSpan playhead,
        IReadOnlyList<SpeechSegment> timelineSegments,
        TimeSpan? tolerance = null)
    {
        var tol = tolerance ?? TimeSpan.FromMilliseconds(15);
        foreach (var seg in timelineSegments.OrderBy(s => s.Start))
        {
            if (seg.Start > playhead + tol)
                return seg.Start;
        }
        return null;
    }

    public static TimeSpan? FindPreviousSpeechStart(
        TimeSpan playhead,
        IReadOnlyList<SpeechSegment> timelineSegments,
        TimeSpan? tolerance = null)
    {
        var tol = tolerance ?? TimeSpan.FromMilliseconds(15);
        foreach (var seg in timelineSegments.OrderByDescending(s => s.Start))
        {
            if (seg.Start < playhead - tol)
                return seg.Start;
        }
        return null;
    }

    /// <summary>
    /// Computes which edge (head or tail) of a clip should be trimmed to remove silence
    /// nearest to the playhead (or whichever edge has silence when only one edge does).
    /// Returns null if there is no actionable silence to trim to.
    /// </summary>
    public static SilenceTrimProposal? ComputeTrimToSilence(
        Clip clip,
        SilenceDetectionResult detection,
        TimeSpan playhead,
        TimeSpan? minClipDuration = null,
        TimeSpan? minTrimAmount = null)
    {
        var minClip = minClipDuration ?? TimeSpan.FromMilliseconds(100);
        var minTrim = minTrimAmount ?? TimeSpan.FromMilliseconds(20);
        var safeSpeed = Math.Max(0.1, clip.Speed);

        var clippedSpeech = detection.SpeechSegments
            .Select(s => new SpeechSegment(
                s.Start > clip.InPoint ? s.Start : clip.InPoint,
                s.End < clip.OutPoint ? s.End : clip.OutPoint))
            .Where(s => s.End > s.Start)
            .OrderBy(s => s.Start)
            .ToList();

        if (clippedSpeech.Count == 0)
            return null;

        var firstSpeechStart = clippedSpeech[0].Start;
        var lastSpeechEnd = clippedSpeech[^1].End;

        var headTrimAmount = firstSpeechStart - clip.InPoint;
        var tailTrimAmount = clip.OutPoint - lastSpeechEnd;

        bool canTrimHead = headTrimAmount >= minTrim && (clip.OutPoint - firstSpeechStart) >= minClip;
        bool canTrimTail = tailTrimAmount >= minTrim && (lastSpeechEnd - clip.InPoint) >= minClip;

        if (canTrimHead && canTrimTail)
        {
            var playheadOffset = Math.Clamp((playhead - clip.TimelineStart).TotalSeconds, 0.0, clip.TimelineDuration.TotalSeconds);
            var playheadSource = clip.InPoint + TimeSpan.FromSeconds(playheadOffset * safeSpeed);
            var distToHead = (playheadSource - clip.InPoint).Duration();
            var distToTail = (clip.OutPoint - playheadSource).Duration();

            return distToHead <= distToTail
                ? new SilenceTrimProposal(TrimEdge.Start, firstSpeechStart, headTrimAmount)
                : new SilenceTrimProposal(TrimEdge.End, lastSpeechEnd, tailTrimAmount);
        }

        if (canTrimHead)
            return new SilenceTrimProposal(TrimEdge.Start, firstSpeechStart, headTrimAmount);

        if (canTrimTail)
            return new SilenceTrimProposal(TrimEdge.End, lastSpeechEnd, tailTrimAmount);

        // No leading/trailing silence: check internal silences inside the clip nearest to the playhead.
        var playheadSourcePos = clip.InPoint + TimeSpan.FromSeconds(
            Math.Clamp((playhead - clip.TimelineStart).TotalSeconds, 0.0, clip.TimelineDuration.TotalSeconds) * safeSpeed);

        var internalSilences = detection.Silences
            .Select(s => new SilenceInterval(
                s.Start > clip.InPoint ? s.Start : clip.InPoint,
                s.End < clip.OutPoint ? s.End : clip.OutPoint))
            .Where(s => s.End > s.Start)
            .ToList();

        if (internalSilences.Count == 0)
            return null;

        SilenceTrimProposal? best = null;
        var bestDist = TimeSpan.MaxValue;

        foreach (var sil in internalSilences)
        {
            // Trimming tail to sil.Start
            if ((clip.OutPoint - sil.Start) >= minTrim && (sil.Start - clip.InPoint) >= minClip)
            {
                var d = (sil.Start - playheadSourcePos).Duration();
                if (d < bestDist)
                {
                    bestDist = d;
                    best = new SilenceTrimProposal(TrimEdge.End, sil.Start, clip.OutPoint - sil.Start);
                }
            }

            // Trimming head to sil.End
            if ((sil.End - clip.InPoint) >= minTrim && (clip.OutPoint - sil.End) >= minClip)
            {
                var d = (sil.End - playheadSourcePos).Duration();
                if (d < bestDist)
                {
                    bestDist = d;
                    best = new SilenceTrimProposal(TrimEdge.Start, sil.End, sil.End - clip.InPoint);
                }
            }
        }

        return best;
    }

    private static IReadOnlyList<SilenceInterval> MergeSilences(IReadOnlyList<SilenceInterval> silences)
    {
        if (silences.Count == 0)
            return Array.Empty<SilenceInterval>();

        var sorted = silences
            .Where(s => s.End > s.Start)
            .OrderBy(s => s.Start)
            .ThenBy(s => s.End)
            .ToList();

        if (sorted.Count == 0)
            return Array.Empty<SilenceInterval>();

        var merged = new List<SilenceInterval>(sorted.Count);
        var current = sorted[0];

        for (int i = 1; i < sorted.Count; i++)
        {
            var next = sorted[i];
            if (next.Start <= current.End)
            {
                current = new SilenceInterval(current.Start, next.End > current.End ? next.End : current.End);
            }
            else
            {
                merged.Add(current);
                current = next;
            }
        }

        merged.Add(current);
        return merged;
    }

    [GeneratedRegex(@"silence_start:\s*(?<start>-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex SilenceStartRegex();

    [GeneratedRegex(@"silence_end:\s*(?<end>-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)(?:\s*\|\s*silence_duration:\s*(?<dur>-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?))?", RegexOptions.CultureInvariant)]
    private static partial Regex SilenceEndRegex();

    [GeneratedRegex(@"Duration:\s*(?<h>\d+):(?<m>\d+):(?<s>\d+(?:\.\d+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex DurationRegex();
}

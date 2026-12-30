using CutCraft.Core.Models;

namespace CutCraft.Core.Accessibility;

public interface IAccessibilityAnnouncer
{
    void Announce(string message);
}

public class TimelineAccessibilityNotifier
{
    public static TimeSpan DefaultPostDialogDelay { get; } = TimeSpan.FromMilliseconds(300);

    private readonly IAccessibilityAnnouncer? _announcer;

    public event EventHandler<string>? SpokenMessageGenerated;

    public TimelineAccessibilityNotifier(IAccessibilityAnnouncer? announcer = null)
    {
        _announcer = announcer;
    }

    public static TimeSpan ComputePostDialogDelay(
        DateTime lastDialogClosedUtc,
        DateTime nowUtc,
        TimeSpan? minimumDelayAfterDialog = null)
    {
        if (lastDialogClosedUtc == DateTime.MinValue)
            return TimeSpan.Zero;

        var targetDelay = minimumDelayAfterDialog ?? DefaultPostDialogDelay;
        var elapsed = nowUtc - lastDialogClosedUtc;
        if (elapsed >= targetDelay)
            return TimeSpan.Zero;

        return elapsed < TimeSpan.Zero ? targetDelay : targetDelay - elapsed;
    }

    public void Announce(string message)
    {
        SpokenMessageGenerated?.Invoke(this, message);
        _announcer?.Announce(message);
    }

    public void AnnouncePlayheadMoved(TimeSpan position, Clip? activeClip, double fps = 30.0)
    {
        var hours = (int)position.TotalHours;
        var timeStr = hours > 0
            ? $"{hours} {(hours == 1 ? "hour" : "hours")} {position.Minutes} minutes {position.Seconds} seconds {position.Milliseconds} milliseconds"
            : $"{position.Minutes} minutes {position.Seconds} seconds {position.Milliseconds} milliseconds";
        if (activeClip != null)
        {
            var relativeIn = position - activeClip.TimelineStart;
            Announce($"Position {timeStr}, inside clip '{activeClip.Name}', {relativeIn.TotalSeconds:F1} seconds in");
        }
        else
        {
            Announce($"Position {timeStr}, empty space");
        }
    }

    public static string FormatCurrentPosition(TimeSpan position, double fps = 30.0)
    {
        var timecode = Timeline.TimelineEngine.FormatTimecode(position, fps);
        return $"Position {timecode}.";
    }

    public void AnnounceCurrentPosition(TimeSpan position, double fps = 30.0)
    {
        Announce(FormatCurrentPosition(position, fps));
    }

    public void AnnounceClipSelected(Clip clip, int clipIndex, int totalClips)
    {
        Announce($"Selected clip {clipIndex + 1} of {totalClips}: '{clip.Name}', duration {clip.TimelineDuration.TotalSeconds:F1} seconds, starts at {clip.TimelineStart:mm\\:ss}");
    }

    public void AnnounceSplit(Clip original, Clip part1, Clip part2, TimeSpan atTime)
    {
        Announce($"Split '{original.Name}' at {atTime:mm\\:ss\\.fff}. Created '{part1.Name}' and '{part2.Name}'.");
    }

    public void AnnounceTrim(Clip clip, string edge, TimeSpan newPoint, TimeSpan newDuration)
    {
        Announce($"Trimmed {edge} of '{clip.Name}'. New duration: {newDuration.TotalSeconds:F1} seconds.");
    }

    public void AnnounceMediaImported(string fileName, TimeSpan duration)
    {
        var durationText = duration > TimeSpan.Zero
            ? $"{duration.TotalSeconds:F1} seconds"
            : "duration loading";
        Announce($"Imported '{fileName}', {durationText}.");
    }

    public void AnnounceClipPlaced(string clipName, TimeSpan position, string trackName, double fps = 30.0)
    {
        var timecode = Timeline.TimelineEngine.FormatTimecode(position, fps);
        Announce($"Placed '{clipName}' at {timecode} on {trackName}.");
    }

    public static string FormatVolumeChanged(string targetName, double volume)
    {
        int percent = (int)Math.Round(Math.Max(0.0, volume) * 100.0);
        return $"{targetName} volume {percent} percent.";
    }

    public static string FormatMuteChanged(string targetName, bool isMuted)
    {
        return isMuted ? $"{targetName} muted." : $"{targetName} unmuted.";
    }

    public void AnnounceVolumeChanged(string targetName, double volume)
    {
        Announce(FormatVolumeChanged(targetName, volume));
    }

    public void AnnounceMuteChanged(string targetName, bool isMuted)
    {
        Announce(FormatMuteChanged(targetName, isMuted));
    }

    public static string FormatAccessibleDuration(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        if (time.TotalMinutes >= 1.0)
        {
            int mins = (int)time.TotalMinutes;
            double secs = time.Seconds + time.Milliseconds / 1000.0;
            return $"{mins} {(mins == 1 ? "minute" : "minutes")} {secs:F1} seconds";
        }
        return $"{time.TotalSeconds:F1} seconds";
    }

    public static string FormatBackgroundMusicSummary(BackgroundMusic? music, TimeSpan projectContentDuration)
    {
        if (music == null)
            return "No background music loaded.";

        int volPct = (int)Math.Round(Math.Clamp(music.Volume, 0.0, 1.0) * 100.0);
        string pos = FormatAccessibleDuration(music.TimelineStart);
        string len = FormatAccessibleDuration(music.TimelineDuration);
        string mutePart = music.IsMuted ? ", muted" : string.Empty;
        string fadePart = (music.FadeInSeconds > 0.01 || music.FadeOutSeconds > 0.01)
            ? $", fade in {music.FadeInSeconds:F1} seconds, fade out {music.FadeOutSeconds:F1} seconds"
            : string.Empty;

        string tailPart = string.Empty;
        if (projectContentDuration > TimeSpan.Zero)
        {
            if (music.TimelineEnd < projectContentDuration)
            {
                tailPart = $", remaining {FormatAccessibleDuration(projectContentDuration - music.TimelineEnd)} tail is silent";
            }
            else if (music.TimelineEnd > projectContentDuration)
            {
                tailPart = $", trimmed to project end at {FormatAccessibleDuration(projectContentDuration)}";
            }
        }

        return $"Background music '{music.Name}': position {pos}, length {len}, volume {volPct} percent{mutePart}{fadePart}{tailPart}.";
    }

    public static string FormatBackgroundMusicImported(BackgroundMusic music)
    {
        int volPct = (int)Math.Round(Math.Clamp(music.Volume, 0.0, 1.0) * 100.0);
        return $"Imported background music '{music.Name}': position {FormatAccessibleDuration(music.TimelineStart)}, length {FormatAccessibleDuration(music.TimelineDuration)}, volume {volPct} percent.";
    }

    public static string FormatBackgroundMusicMoved(BackgroundMusic music)
    {
        int volPct = (int)Math.Round(Math.Clamp(music.Volume, 0.0, 1.0) * 100.0);
        return $"Moved background music '{music.Name}' to position {FormatAccessibleDuration(music.TimelineStart)}, length {FormatAccessibleDuration(music.TimelineDuration)}, volume {volPct} percent.";
    }

    public static string FormatBackgroundMusicTrimmed(BackgroundMusic music, string edgeLabel)
    {
        int volPct = (int)Math.Round(Math.Clamp(music.Volume, 0.0, 1.0) * 100.0);
        return $"Trimmed {edgeLabel} of background music '{music.Name}': position {FormatAccessibleDuration(music.TimelineStart)}, length {FormatAccessibleDuration(music.TimelineDuration)}, volume {volPct} percent.";
    }

    public static string FormatBackgroundMusicFadesChanged(BackgroundMusic music)
    {
        var inSpeed = BackgroundMusic.FadeSpeedToDisplayName(BackgroundMusic.SecondsToFadeSpeed(music.FadeInSeconds));
        var outSpeed = BackgroundMusic.FadeSpeedToDisplayName(BackgroundMusic.SecondsToFadeSpeed(music.FadeOutSeconds));
        return $"Background music '{music.Name}' fade in {inSpeed} ({music.FadeInSeconds:F1} seconds), fade out {outSpeed} ({music.FadeOutSeconds:F1} seconds).";
    }

    public void AnnounceBackgroundMusicStatus(BackgroundMusic? music, TimeSpan projectContentDuration)
    {
        Announce(FormatBackgroundMusicSummary(music, projectContentDuration));
    }

    public static string FormatProjectOverview(Project project, Timeline.TimelineEngine? timelineEngine = null)
    {
        ArgumentNullException.ThrowIfNull(project);

        var engine = timelineEngine ?? new Timeline.TimelineEngine();
        var parts = new List<string>();

        int trackCount = project.Tracks.Count;
        string trackWord = trackCount == 1 ? "track" : "tracks";
        parts.Add($"Project '{project.Name}': {trackCount} {trackWord}.");

        foreach (var track in project.Tracks.OrderBy(t => t.Order))
        {
            var orderedClips = track.Clips.OrderBy(c => c.TimelineStart).ToList();
            if (orderedClips.Count == 0)
            {
                parts.Add($"{track.Name}: empty.");
                continue;
            }

            var trackItems = new List<string>();
            var gaps = engine.FindGaps(track);
            int gapIndex = 0;

            foreach (var clip in orderedClips)
            {
                while (gapIndex < gaps.Count && gaps[gapIndex].End <= clip.TimelineStart + TimeSpan.FromMilliseconds(10))
                {
                    trackItems.Add($"gap {FormatAccessibleDuration(gaps[gapIndex].Duration)}");
                    gapIndex++;
                }

                trackItems.Add($"'{clip.Name}' {FormatAccessibleDuration(clip.TimelineDuration)}");
            }

            parts.Add($"{track.Name}: {string.Join(", ", trackItems)}.");
        }

        int markerCount = project.Markers.Count;
        if (markerCount == 0)
        {
            parts.Add("No markers.");
        }
        else if (markerCount <= 5)
        {
            var markerTimes = project.Markers
                .OrderBy(m => m.Time)
                .Select(m => FormatAccessibleDuration(m.Time));
            parts.Add($"{markerCount} {(markerCount == 1 ? "marker" : "markers")} at {string.Join(", ", markerTimes)}.");
        }
        else
        {
            parts.Add($"{markerCount} markers.");
        }

        int captionCount = project.Captions.Count;
        parts.Add(captionCount == 0
            ? "No captions."
            : $"{captionCount} {(captionCount == 1 ? "caption" : "captions")}.");

        parts.Add($"Total length {FormatAccessibleDuration(project.Duration)}.");

        int masterVolPercent = (int)Math.Round(Math.Clamp(project.MasterVolume, 0.0, 1.0) * 100.0);
        string muteSuffix = project.IsMasterMuted ? ", muted" : string.Empty;
        parts.Add($"Master volume {masterVolPercent} percent{muteSuffix}.");

        return string.Join(" ", parts);
    }

    public void AnnounceProjectOverview(Project project, Timeline.TimelineEngine? timelineEngine = null)
    {
        Announce(FormatProjectOverview(project, timelineEngine));
    }
}

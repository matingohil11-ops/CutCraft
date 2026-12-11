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
        var timeStr = $"{position.Minutes} minutes {position.Seconds} seconds {position.Milliseconds} milliseconds";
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
}

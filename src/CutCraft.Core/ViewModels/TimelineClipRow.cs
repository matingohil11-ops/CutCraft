using CutCraft.Core.Accessibility;
using CutCraft.Core.Models;
using CutCraft.Core.Timeline;

namespace CutCraft.Core.ViewModels;

public sealed record TimelineClipRow(
    string TrackName,
    TrackType TrackType,
    int TrackOrder,
    string ClipName,
    TimeSpan Start,
    TimeSpan Duration,
    bool IsEmptyTrack = false)
{
    public const string DefaultHelpText =
        "Timeline item. Use Up and Down arrow keys to browse tracks and clips. Press Ctrl+O to open a project, Ctrl+Space or K to play or pause, Ctrl+Shift+O for a spoken project overview, and Escape to stop the overview.";

    public string StartDisplay => IsEmptyTrack
        ? "-"
        : TimelineEngine.FormatTimecode(Start);

    public string DurationDisplay => IsEmptyTrack
        ? "0.0 seconds"
        : TimelineAccessibilityNotifier.FormatAccessibleDuration(Duration);

    public string AccessibleName => IsEmptyTrack
        ? $"Track {TrackName}, empty track, starts at 0.0 seconds, duration 0.0 seconds."
        : $"Track {TrackName}, clip {ClipName}, starts at {TimelineAccessibilityNotifier.FormatAccessibleDuration(Start)}, duration {TimelineAccessibilityNotifier.FormatAccessibleDuration(Duration)}.";

    public string AccessibleHelpText => DefaultHelpText;
}

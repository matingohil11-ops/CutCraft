using CutCraft.Core.Models;

namespace CutCraft.Core.Timeline;

public sealed record ActiveClipMatch(Track Track, Clip Clip);

public static class TimelinePlaybackMapper
{
    public static ActiveClipMatch? FindActiveClip(Project project, TimeSpan timelinePosition)
    {
        ArgumentNullException.ThrowIfNull(project);

        var audioMatch = project.Tracks
            .Where(t => t.Type == TrackType.Audio && !t.IsMuted)
            .OrderBy(t => t.Order)
            .SelectMany(t => t.Clips.OrderBy(c => c.TimelineStart).Select(c => new ActiveClipMatch(t, c)))
            .FirstOrDefault(x => timelinePosition >= x.Clip.TimelineStart && timelinePosition < x.Clip.TimelineEnd);

        if (audioMatch != null)
        {
            return audioMatch;
        }

        return project.Tracks
            .Where(t => t.Type == TrackType.Video && !t.IsMuted)
            .OrderBy(t => t.Order)
            .SelectMany(t => t.Clips.OrderBy(c => c.TimelineStart).Select(c => new ActiveClipMatch(t, c)))
            .FirstOrDefault(x => timelinePosition >= x.Clip.TimelineStart && timelinePosition < x.Clip.TimelineEnd);
    }

    public static TimeSpan TimelineToSourcePosition(Clip clip, TimeSpan timelinePosition)
    {
        ArgumentNullException.ThrowIfNull(clip);

        var relativeTimeline = timelinePosition - clip.TimelineStart;
        if (relativeTimeline < TimeSpan.Zero)
        {
            relativeTimeline = TimeSpan.Zero;
        }

        var speed = Math.Max(0.1, clip.Speed);
        var source = clip.InPoint + TimeSpan.FromSeconds(relativeTimeline.TotalSeconds * speed);
        return source > clip.OutPoint ? clip.OutPoint : source;
    }

    public static TimeSpan SourceToTimelinePosition(Clip clip, TimeSpan sourcePosition)
    {
        ArgumentNullException.ThrowIfNull(clip);

        var clampedSource = sourcePosition < clip.InPoint
            ? clip.InPoint
            : (sourcePosition > clip.OutPoint ? clip.OutPoint : sourcePosition);

        var speed = Math.Max(0.1, clip.Speed);
        var relativeTimeline = TimeSpan.FromSeconds((clampedSource - clip.InPoint).TotalSeconds / speed);
        return clip.TimelineStart + relativeTimeline;
    }
}

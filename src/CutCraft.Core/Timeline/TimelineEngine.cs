using CutCraft.Core.Models;

namespace CutCraft.Core.Timeline;

public record TimelineGap(TimeSpan Start, TimeSpan End)
{
    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;
}

public class TimelineEngine
{
    public double SnapThresholdSeconds { get; set; } = 0.20;

    public TimeSpan SnapTime(Project project, TimeSpan targetTime, TimeSpan? excludeThreshold = null)
    {
        var threshold = excludeThreshold ?? TimeSpan.FromSeconds(SnapThresholdSeconds);
        var bestSnap = targetTime;
        var minDiff = threshold;

        // Snap to zero if within threshold
        if (targetTime < threshold)
        {
            minDiff = targetTime;
            bestSnap = TimeSpan.Zero;
        }

        // Check all clips in all tracks for start or end points
        foreach (var track in project.Tracks)
        {
            foreach (var clip in track.Clips)
            {
                var diffStart = (clip.TimelineStart - targetTime).Duration();
                if (diffStart < minDiff)
                {
                    minDiff = diffStart;
                    bestSnap = clip.TimelineStart;
                }

                var diffEnd = (clip.TimelineEnd - targetTime).Duration();
                if (diffEnd < minDiff)
                {
                    minDiff = diffEnd;
                    bestSnap = clip.TimelineEnd;
                }
            }
        }

        // Check markers for snapping
        foreach (var marker in project.Markers)
        {
            var diffMarker = (marker.Time - targetTime).Duration();
            if (diffMarker < minDiff)
            {
                minDiff = diffMarker;
                bestSnap = marker.Time;
            }
        }

        // Check project background music start and end points
        if (project.BackgroundMusic != null)
        {
            var diffBgStart = (project.BackgroundMusic.TimelineStart - targetTime).Duration();
            if (diffBgStart < minDiff)
            {
                minDiff = diffBgStart;
                bestSnap = project.BackgroundMusic.TimelineStart;
            }

            var diffBgEnd = (project.BackgroundMusic.TimelineEnd - targetTime).Duration();
            if (diffBgEnd < minDiff)
            {
                minDiff = diffBgEnd;
                bestSnap = project.BackgroundMusic.TimelineEnd;
            }
        }

        return bestSnap;
    }

    public List<Clip> GetClipsAtTime(Project project, TimeSpan time)
    {
        var result = new List<Clip>();
        foreach (var track in project.Tracks)
        {
            if (track.IsMuted) continue;
            foreach (var clip in track.Clips)
            {
                if (time >= clip.TimelineStart && time < clip.TimelineEnd)
                {
                    result.Add(clip);
                }
            }
        }
        return result;
    }

    public Clip? GetClipAtTimeOnTrack(Track track, TimeSpan time)
    {
        return track.Clips.FirstOrDefault(c => time >= c.TimelineStart && time < c.TimelineEnd);
    }

    public TimeSpan GetNextEditPoint(Project project, TimeSpan currentTime)
    {
        var editPoints = new SortedSet<TimeSpan>();
        foreach (var track in project.Tracks)
        {
            foreach (var clip in track.Clips)
            {
                if (clip.TimelineStart > currentTime) editPoints.Add(clip.TimelineStart);
                if (clip.TimelineEnd > currentTime) editPoints.Add(clip.TimelineEnd);
            }
        }

        if (project.Duration > currentTime)
        {
            editPoints.Add(project.Duration);
        }

        return editPoints.Count > 0 ? editPoints.Min : currentTime;
    }

    public TimeSpan GetPreviousEditPoint(Project project, TimeSpan currentTime)
    {
        var editPoints = new SortedSet<TimeSpan>();
        editPoints.Add(TimeSpan.Zero);

        foreach (var track in project.Tracks)
        {
            foreach (var clip in track.Clips)
            {
                if (clip.TimelineStart < currentTime) editPoints.Add(clip.TimelineStart);
                if (clip.TimelineEnd < currentTime) editPoints.Add(clip.TimelineEnd);
            }
        }

        var smallerPoints = editPoints.Where(t => t < currentTime).ToList();
        return smallerPoints.Count > 0 ? smallerPoints.Max() : TimeSpan.Zero;
    }

    public void RippleShiftAfter(Track track, TimeSpan afterTime, TimeSpan delta)
    {
        foreach (var clip in track.Clips)
        {
            if (clip.TimelineStart >= afterTime)
            {
                clip.TimelineStart += delta;
                if (clip.TimelineStart < TimeSpan.Zero)
                {
                    clip.TimelineStart = TimeSpan.Zero;
                }
            }
        }
    }

    public List<TimelineGap> FindGaps(Track track)
    {
        var gaps = new List<TimelineGap>();
        var ordered = track.Clips.OrderBy(c => c.TimelineStart).ToList();
        if (ordered.Count == 0) return gaps;

        // Check if there is a gap before the first clip
        if (ordered[0].TimelineStart > TimeSpan.FromMilliseconds(10))
        {
            gaps.Add(new TimelineGap(TimeSpan.Zero, ordered[0].TimelineStart));
        }

        // Check gaps between adjacent clips
        var maxEnd = ordered[0].TimelineEnd;
        for (int i = 0; i < ordered.Count - 1; i++)
        {
            var nextStart = ordered[i + 1].TimelineStart;

            if (nextStart - maxEnd > TimeSpan.FromMilliseconds(10))
            {
                gaps.Add(new TimelineGap(maxEnd, nextStart));
            }

            if (ordered[i + 1].TimelineEnd > maxEnd)
            {
                maxEnd = ordered[i + 1].TimelineEnd;
            }
        }

        return gaps;
    }

    public TimelineGap? FindGapAt(Track track, TimeSpan time)
    {
        var gaps = FindGaps(track);
        return gaps.FirstOrDefault(g => time >= g.Start && time < g.End);
    }

    public void CloseGap(Track track, TimelineGap gap)
    {
        var delta = -gap.Duration;
        foreach (var clip in track.Clips)
        {
            if (clip.TimelineStart >= gap.End - TimeSpan.FromMilliseconds(5))
            {
                clip.TimelineStart += delta;
                if (clip.TimelineStart < TimeSpan.Zero) clip.TimelineStart = TimeSpan.Zero;
            }
        }
    }

    public void ArrangeSequentially(Track track, TimeSpan gap = default)
    {
        var current = TimeSpan.Zero;
        foreach (var clip in track.Clips.OrderBy(c => c.TimelineStart))
        {
            clip.TimelineStart = current;
            current += clip.TimelineDuration + gap;
        }
    }

    public static readonly TimeSpan DefaultPreviewPreRoll = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan DefaultPreviewPostRoll = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Computes the preview-around-the-cut window around <paramref name="playhead"/>,
    /// clamping each side independently to [0, <paramref name="duration"/>].
    /// </summary>
    public static (TimeSpan Start, TimeSpan End) ComputePreviewWindow(
        TimeSpan playhead,
        TimeSpan duration,
        TimeSpan? preRoll = null,
        TimeSpan? postRoll = null)
    {
        if (duration <= TimeSpan.Zero)
        {
            return (TimeSpan.Zero, TimeSpan.Zero);
        }

        var pre = preRoll ?? DefaultPreviewPreRoll;
        var post = postRoll ?? DefaultPreviewPostRoll;
        if (pre < TimeSpan.Zero) pre = TimeSpan.Zero;
        if (post < TimeSpan.Zero) post = TimeSpan.Zero;

        var clampedPlayhead = playhead < TimeSpan.Zero
            ? TimeSpan.Zero
            : playhead > duration
                ? duration
                : playhead;

        var start = clampedPlayhead - pre;
        if (start < TimeSpan.Zero) start = TimeSpan.Zero;

        var end = clampedPlayhead + post;
        if (end > duration) end = duration;

        return (start, end);
    }

    public static string FormatTimecode(TimeSpan time, double fps = 30.0)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        var validFps = Math.Max(1.0, fps);
        var hours = (int)time.TotalHours;
        var minutes = time.Minutes;
        var seconds = time.Seconds;
        var frames = (int)Math.Clamp((time.TotalSeconds - Math.Truncate(time.TotalSeconds)) * validFps, 0, Math.Max(0, (int)validFps - 1));

        return $"{hours:D2}:{minutes:D2}:{seconds:D2};{frames:D2}";
    }

    public static long TimeToFrames(TimeSpan time, double fps = 30.0)
    {
        if (time < TimeSpan.Zero) return 0;
        return (long)Math.Round(time.TotalSeconds * Math.Max(1.0, fps));
    }

    public static TimeSpan FramesToTime(long frames, double fps = 30.0)
    {
        if (frames < 0) return TimeSpan.Zero;
        return TimeSpan.FromSeconds(frames / Math.Max(1.0, fps));
    }

    public static double ComputeAudioFadeMultiplier(Clip clip, TimeSpan playhead)
    {
        double elapsed = (playhead - clip.TimelineStart).TotalSeconds;
        double remaining = (clip.TimelineEnd - playhead).TotalSeconds;
        double mult = 1.0;
        if (clip.AudioFadeIn > 0.01 && elapsed < clip.AudioFadeIn)
        {
            mult = Math.Min(mult, Math.Clamp(elapsed / clip.AudioFadeIn, 0.0, 1.0));
        }
        if (clip.AudioFadeOut > 0.01 && remaining < clip.AudioFadeOut)
        {
            mult = Math.Min(mult, Math.Clamp(remaining / clip.AudioFadeOut, 0.0, 1.0));
        }
        return mult;
    }

    public static (double Volume, bool IsMuted) ComputePreviewAudio(
        Clip? clip,
        Track? track,
        double masterVolume,
        bool isMasterMuted,
        TimeSpan playhead)
    {
        if (clip == null)
        {
            return (0.0, true);
        }

        bool isMuted = isMasterMuted || clip.IsMuted || (track?.IsMuted ?? false);
        if (isMuted)
        {
            return (0.0, true);
        }

        double trackVol = track?.Volume ?? 1.0;
        double fadeMultiplier = ComputeAudioFadeMultiplier(clip, playhead);
        double effectiveVolume = Math.Clamp(clip.Volume * trackVol * masterVolume * fadeMultiplier, 0.0, 1.0);
        return (effectiveVolume, false);
    }

    /// <summary>
    /// Computes the effective end time of project background music on the timeline.
    /// If the music is longer than the project's video/content, it stops at the project end;
    /// if shorter, it ends at TimelineEnd leaving the remaining video tail silent.
    /// </summary>
    public static TimeSpan GetEffectiveBackgroundMusicEnd(BackgroundMusic music, TimeSpan projectContentDuration)
    {
        if (projectContentDuration > TimeSpan.Zero && music.TimelineEnd > projectContentDuration)
        {
            return projectContentDuration;
        }
        return music.TimelineEnd;
    }

    /// <summary>
    /// Computes the fade-in / fade-out envelope multiplier (0.0 to 1.0) for project background music.
    /// </summary>
    public static double ComputeBackgroundMusicFadeMultiplier(
        BackgroundMusic music,
        TimeSpan effectiveEnd,
        TimeSpan playhead)
    {
        if (effectiveEnd <= music.TimelineStart)
            return 0.0;

        double elapsed = (playhead - music.TimelineStart).TotalSeconds;
        double remaining = (effectiveEnd - playhead).TotalSeconds;
        double mult = 1.0;

        if (music.FadeInSeconds > 0.01 && elapsed < music.FadeInSeconds)
        {
            mult = Math.Min(mult, Math.Clamp(elapsed / music.FadeInSeconds, 0.0, 1.0));
        }

        if (music.FadeOutSeconds > 0.01 && remaining < music.FadeOutSeconds)
        {
            mult = Math.Min(mult, Math.Clamp(remaining / music.FadeOutSeconds, 0.0, 1.0));
        }

        return mult;
    }

    /// <summary>
    /// Computes preview playback volume and mute state for project-wide background music,
    /// completely independent of individual clip and audio-track levels.
    /// </summary>
    public static (double Volume, bool IsMuted) ComputeBackgroundMusicPreviewAudio(
        BackgroundMusic? music,
        TimeSpan projectContentDuration,
        double masterVolume,
        bool isMasterMuted,
        TimeSpan playhead)
    {
        if (music == null || isMasterMuted || music.IsMuted)
        {
            return (0.0, true);
        }

        var effectiveEnd = GetEffectiveBackgroundMusicEnd(music, projectContentDuration);
        if (playhead < music.TimelineStart || playhead >= effectiveEnd)
        {
            return (0.0, true);
        }

        double fadeMultiplier = ComputeBackgroundMusicFadeMultiplier(music, effectiveEnd, playhead);
        double effectiveVolume = Math.Clamp(music.Volume * masterVolume * fadeMultiplier, 0.0, 1.0);
        return (effectiveVolume, false);
    }
}

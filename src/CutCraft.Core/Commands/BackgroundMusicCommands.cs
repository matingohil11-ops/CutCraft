using CutCraft.Core.Accessibility;
using CutCraft.Core.Models;

namespace CutCraft.Core.Commands;

public class SetBackgroundMusicCommand : ICommand
{
    private readonly Project _project;
    private readonly BackgroundMusic? _newMusic;
    private readonly BackgroundMusic? _previousMusic;

    public string Description => _newMusic != null
        ? $"Set project background music to '{_newMusic.Name}'"
        : $"Remove project background music '{_previousMusic?.Name ?? "none"}'";

    public string AccessibilityAnnouncement => _newMusic != null
        ? TimelineAccessibilityNotifier.FormatBackgroundMusicImported(_newMusic)
        : $"Removed background music '{_previousMusic?.Name ?? "none"}'.";

    public bool CanUndo => true;

    public SetBackgroundMusicCommand(Project project, BackgroundMusic? newMusic)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _newMusic = newMusic?.Clone();
        _previousMusic = project.BackgroundMusic?.Clone();
    }

    public void Execute()
    {
        _project.BackgroundMusic = _newMusic?.Clone();
    }

    public void Unexecute()
    {
        _project.BackgroundMusic = _previousMusic?.Clone();
    }
}

public class MoveBackgroundMusicCommand : ICommand
{
    private readonly BackgroundMusic _music;
    private readonly TimeSpan _newStart;
    private readonly TimeSpan _previousStart;

    public string Description => $"Move background music '{_music.Name}' to {_newStart:mm\\:ss\\.fff}";
    public string AccessibilityAnnouncement { get; }
    public bool CanUndo => true;

    public MoveBackgroundMusicCommand(BackgroundMusic music, TimeSpan newTimelineStart)
    {
        _music = music ?? throw new ArgumentNullException(nameof(music));
        _previousStart = music.TimelineStart;
        _newStart = newTimelineStart < TimeSpan.Zero ? TimeSpan.Zero : newTimelineStart;

        var preview = music.Clone();
        preview.TimelineStart = _newStart;
        AccessibilityAnnouncement = TimelineAccessibilityNotifier.FormatBackgroundMusicMoved(preview);
    }

    public void Execute()
    {
        _music.TimelineStart = _newStart;
    }

    public void Unexecute()
    {
        _music.TimelineStart = _previousStart;
    }
}

public class TrimBackgroundMusicCommand : ICommand
{
    private readonly BackgroundMusic _music;
    private readonly TimeSpan _newInPoint;
    private readonly TimeSpan _newOutPoint;
    private readonly TimeSpan _newTimelineStart;
    private readonly TimeSpan _prevInPoint;
    private readonly TimeSpan _prevOutPoint;
    private readonly TimeSpan _prevTimelineStart;

    public string Description { get; }
    public string AccessibilityAnnouncement { get; }
    public bool CanUndo => true;

    public TrimBackgroundMusicCommand(
        BackgroundMusic music,
        TimeSpan newInPoint,
        TimeSpan newOutPoint,
        TimeSpan newTimelineStart,
        string edgeLabel = "ends")
    {
        _music = music ?? throw new ArgumentNullException(nameof(music));

        var clampedIn = newInPoint < TimeSpan.Zero ? TimeSpan.Zero : newInPoint;
        var maxOut = music.SourceDuration > TimeSpan.Zero ? music.SourceDuration : TimeSpan.MaxValue;
        var clampedOut = newOutPoint > maxOut ? maxOut : newOutPoint;

        if (clampedOut <= clampedIn)
            throw new InvalidOperationException("Background music Out-point must be greater than In-point.");

        _newInPoint = clampedIn;
        _newOutPoint = clampedOut;
        _newTimelineStart = newTimelineStart < TimeSpan.Zero ? TimeSpan.Zero : newTimelineStart;

        _prevInPoint = music.InPoint;
        _prevOutPoint = music.OutPoint;
        _prevTimelineStart = music.TimelineStart;

        Description = $"Trim {edgeLabel} of background music '{_music.Name}'";
        var preview = music.Clone();
        preview.InPoint = _newInPoint;
        preview.OutPoint = _newOutPoint;
        preview.TimelineStart = _newTimelineStart;
        AccessibilityAnnouncement = TimelineAccessibilityNotifier.FormatBackgroundMusicTrimmed(preview, edgeLabel);
    }

    public void Execute()
    {
        _music.InPoint = _newInPoint;
        _music.OutPoint = _newOutPoint;
        _music.TimelineStart = _newTimelineStart;
    }

    public void Unexecute()
    {
        _music.InPoint = _prevInPoint;
        _music.OutPoint = _prevOutPoint;
        _music.TimelineStart = _prevTimelineStart;
    }
}

public class ChangeBackgroundMusicVolumeCommand : ICommand
{
    private readonly BackgroundMusic _music;
    private readonly double _newVolume;
    private readonly double _previousVolume;
    private readonly bool _unmute;
    private readonly bool _previousMuted;

    public string Description => $"Change background music '{_music.Name}' volume to {(_newVolume * 100):0}%";
    public string AccessibilityAnnouncement => TimelineAccessibilityNotifier.FormatVolumeChanged($"Background music '{_music.Name}'", _newVolume);
    public bool CanUndo => true;

    public ChangeBackgroundMusicVolumeCommand(BackgroundMusic music, double newVolume, bool unmute = false)
    {
        _music = music ?? throw new ArgumentNullException(nameof(music));
        _newVolume = Math.Clamp(newVolume, 0.0, 1.0);
        _previousVolume = music.Volume;
        _unmute = unmute;
        _previousMuted = music.IsMuted;
    }

    public void Execute()
    {
        if (_unmute && _music.IsMuted)
        {
            _music.IsMuted = false;
        }
        _music.Volume = _newVolume;
    }

    public void Unexecute()
    {
        _music.Volume = _previousVolume;
        if (_unmute)
        {
            _music.IsMuted = _previousMuted;
        }
    }
}

public class ToggleBackgroundMusicMuteCommand : ICommand
{
    private readonly BackgroundMusic _music;
    private readonly bool _newMuted;
    private readonly bool _previousMuted;

    public string Description => _newMuted ? $"Mute background music '{_music.Name}'" : $"Unmute background music '{_music.Name}'";
    public string AccessibilityAnnouncement => TimelineAccessibilityNotifier.FormatMuteChanged($"Background music '{_music.Name}'", _newMuted);
    public bool CanUndo => true;

    public ToggleBackgroundMusicMuteCommand(BackgroundMusic music)
    {
        _music = music ?? throw new ArgumentNullException(nameof(music));
        _previousMuted = music.IsMuted;
        _newMuted = !_previousMuted;
    }

    public void Execute()
    {
        _music.IsMuted = _newMuted;
    }

    public void Unexecute()
    {
        _music.IsMuted = _previousMuted;
    }
}

public class SetBackgroundMusicFadeCommand : ICommand
{
    private readonly BackgroundMusic _music;
    private readonly double _newFadeIn;
    private readonly double _newFadeOut;
    private readonly double _prevFadeIn;
    private readonly double _prevFadeOut;

    public string Description => $"Set background music fades on '{_music.Name}' (In: {_newFadeIn:F1}s, Out: {_newFadeOut:F1}s)";
    public string AccessibilityAnnouncement { get; }
    public bool CanUndo => true;

    public SetBackgroundMusicFadeCommand(
        BackgroundMusic music,
        double fadeInSeconds,
        double fadeOutSeconds,
        string? customAnnouncement = null)
    {
        _music = music ?? throw new ArgumentNullException(nameof(music));
        _newFadeIn = Math.Max(0.0, fadeInSeconds);
        _newFadeOut = Math.Max(0.0, fadeOutSeconds);
        _prevFadeIn = music.FadeInSeconds;
        _prevFadeOut = music.FadeOutSeconds;

        if (!string.IsNullOrWhiteSpace(customAnnouncement))
        {
            AccessibilityAnnouncement = customAnnouncement;
        }
        else
        {
            var preview = music.Clone();
            preview.FadeInSeconds = _newFadeIn;
            preview.FadeOutSeconds = _newFadeOut;
            AccessibilityAnnouncement = TimelineAccessibilityNotifier.FormatBackgroundMusicFadesChanged(preview);
        }
    }

    public void Execute()
    {
        _music.FadeInSeconds = _newFadeIn;
        _music.FadeOutSeconds = _newFadeOut;
    }

    public void Unexecute()
    {
        _music.FadeInSeconds = _prevFadeIn;
        _music.FadeOutSeconds = _prevFadeOut;
    }
}

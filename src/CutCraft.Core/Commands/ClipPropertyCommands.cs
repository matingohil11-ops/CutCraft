using CutCraft.Core.Accessibility;
using CutCraft.Core.Models;

namespace CutCraft.Core.Commands;

public class ChangeClipVolumeCommand : ICommand
{
    private readonly Clip _clip;
    private readonly double _newVolume;
    private readonly double _previousVolume;

    public string Description => $"Change volume of '{_clip.Name}' to {(_newVolume * 100):0}%";
    public string AccessibilityAnnouncement => TimelineAccessibilityNotifier.FormatVolumeChanged(_clip.Name, _newVolume);
    public bool CanUndo => true;

    public ChangeClipVolumeCommand(Clip clip, double newVolume)
    {
        _clip = clip;
        _newVolume = Math.Clamp(newVolume, 0.0, 2.0);
        _previousVolume = clip.Volume;
    }

    public void Execute()
    {
        _clip.Volume = _newVolume;
    }

    public void Unexecute()
    {
        _clip.Volume = _previousVolume;
    }
}

public class ChangeTrackVolumeCommand : ICommand
{
    private readonly Track _track;
    private readonly double _newVolume;
    private readonly double _previousVolume;
    private readonly bool _unmute;
    private readonly bool _previousMuted;

    public string Description => $"Change volume of '{_track.Name}' to {(_newVolume * 100):0}%";
    public string AccessibilityAnnouncement => TimelineAccessibilityNotifier.FormatVolumeChanged(_track.Name, _newVolume);
    public bool CanUndo => true;

    public ChangeTrackVolumeCommand(Track track, double newVolume, bool unmute = false)
    {
        _track = track;
        _newVolume = Math.Clamp(newVolume, 0.0, 1.0);
        _previousVolume = track.Volume;
        _unmute = unmute;
        _previousMuted = track.IsMuted;
    }

    public void Execute()
    {
        if (_unmute && _track.IsMuted)
        {
            _track.IsMuted = false;
        }
        _track.Volume = _newVolume;
    }

    public void Unexecute()
    {
        _track.Volume = _previousVolume;
        if (_unmute)
        {
            _track.IsMuted = _previousMuted;
        }
    }
}

public class ToggleTrackMuteCommand : ICommand
{
    private readonly Track _track;
    private readonly bool _newMuted;
    private readonly bool _previousMuted;

    public string Description => _newMuted ? $"Mute track '{_track.Name}'" : $"Unmute track '{_track.Name}'";
    public string AccessibilityAnnouncement => TimelineAccessibilityNotifier.FormatMuteChanged(_track.Name, _newMuted);
    public bool CanUndo => true;

    public ToggleTrackMuteCommand(Track track)
    {
        _track = track;
        _previousMuted = track.IsMuted;
        _newMuted = !_previousMuted;
    }

    public void Execute()
    {
        _track.IsMuted = _newMuted;
    }

    public void Unexecute()
    {
        _track.IsMuted = _previousMuted;
    }
}

public class AddEffectCommand : ICommand
{
    private readonly Clip _clip;
    private readonly ClipEffect _effect;

    public string Description => $"Add {_effect.Type} effect to '{_clip.Name}'";
    public string AccessibilityAnnouncement => $"Applied {_effect.Type} effect to clip '{_clip.Name}'";
    public bool CanUndo => true;

    public AddEffectCommand(Clip clip, ClipEffect effect)
    {
        _clip = clip;
        _effect = effect;
    }

    public void Execute()
    {
        _clip.Effects.Add(_effect);
    }

    public void Unexecute()
    {
        _clip.Effects.Remove(_effect);
    }
}

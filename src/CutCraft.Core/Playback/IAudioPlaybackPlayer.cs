namespace CutCraft.Core.Playback;

public enum AudioPlaybackState
{
    Stopped,
    Playing,
    Paused
}

public interface IAudioPlaybackPlayer : IDisposable
{
    AudioPlaybackState State { get; }
    TimeSpan CurrentTime { get; }
    TimeSpan TotalTime { get; }
    double Volume { get; set; }
    double PlaybackRate { get; set; }

    event EventHandler<TimeSpan>? TimeChanged;
    event EventHandler<AudioPlaybackState>? StateChanged;

    Task OpenAsync(string filePath);
    void Play();
    void Pause();
    void Stop();
    void Seek(TimeSpan position);
}

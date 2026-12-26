namespace CutCraft.Core.Timeline;

public interface IPlaybackTimer : IDisposable
{
    TimeSpan Interval { get; set; }
    bool IsRunning { get; }
    event EventHandler? Tick;
    void Start();
    void Stop();
}

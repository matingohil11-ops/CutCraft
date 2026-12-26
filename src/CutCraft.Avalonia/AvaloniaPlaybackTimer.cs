using Avalonia.Threading;
using CutCraft.Core.Timeline;

namespace CutCraft.Avalonia;

public sealed class AvaloniaPlaybackTimer : IPlaybackTimer
{
    private readonly DispatcherTimer _timer = new();

    public TimeSpan Interval
    {
        get => _timer.Interval;
        set => _timer.Interval = value;
    }

    public bool IsRunning => _timer.IsEnabled;

    public event EventHandler? Tick;

    public AvaloniaPlaybackTimer()
    {
        _timer.Tick += OnTimerTick;
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        Tick?.Invoke(this, e);
    }

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
    }
}

using System.Runtime.Versioning;

namespace CutCraft.Core.Accessibility;

public interface IAudioCueService
{
    bool IsEnabled { get; set; }
    void PlayCutCue();
    void PlayBoundaryCue();
    void PlayUndoCue();
    void PlayRedoCue();
    void PlaySeekCue();
}

[SupportedOSPlatform("windows")]
public class SystemAudioCueService : IAudioCueService, IDisposable
{
    private const int UniformCueFrequencyHz = 800;
    private const int UniformCueDurationMs = 50;

    private readonly record struct CueRequest(int Freq1, int Dur1, int Freq2, int Dur2);

    private readonly Action<int, int> _beepPlayer;
    private readonly Func<DateTime> _utcNow;
    private readonly TimeSpan _seekCooldown;
    private readonly object _gate = new();
    private readonly AutoResetEvent _signal = new(false);

    private CueRequest? _pendingCue;
    private DateTime _lastSeekCueUtc = DateTime.MinValue;
    private Thread? _workerThread;
    private bool _disposed;

    public bool IsEnabled { get; set; } = true;

    public SystemAudioCueService()
        : this((freq, dur) => Console.Beep(freq, dur), () => DateTime.UtcNow, TimeSpan.FromMilliseconds(150))
    {
    }

    public SystemAudioCueService(
        Action<int, int> beepPlayer,
        Func<DateTime>? utcNowProvider = null,
        TimeSpan? seekCooldown = null)
    {
        _beepPlayer = beepPlayer ?? throw new ArgumentNullException(nameof(beepPlayer));
        _utcNow = utcNowProvider ?? (() => DateTime.UtcNow);
        _seekCooldown = seekCooldown ?? TimeSpan.FromMilliseconds(150);
    }

    public void PlayCutCue()
    {
        if (!IsEnabled) return;
        EnqueueCue(new CueRequest(UniformCueFrequencyHz, UniformCueDurationMs, 0, 0), isSeek: false);
    }

    public void PlayBoundaryCue()
    {
        if (!IsEnabled) return;
        EnqueueCue(new CueRequest(UniformCueFrequencyHz, UniformCueDurationMs, 0, 0), isSeek: false);
    }

    public void PlayUndoCue()
    {
        if (!IsEnabled) return;
        EnqueueCue(new CueRequest(UniformCueFrequencyHz, UniformCueDurationMs, 0, 0), isSeek: false);
    }

    public void PlayRedoCue()
    {
        if (!IsEnabled) return;
        EnqueueCue(new CueRequest(UniformCueFrequencyHz, UniformCueDurationMs, 0, 0), isSeek: false);
    }

    public void PlaySeekCue()
    {
        if (!IsEnabled) return;
        EnqueueCue(new CueRequest(UniformCueFrequencyHz, UniformCueDurationMs, 0, 0), isSeek: true);
    }

    private void EnqueueCue(CueRequest cue, bool isSeek)
    {
        lock (_gate)
        {
            if (_disposed) return;

            if (isSeek)
            {
                var now = _utcNow();
                if (_lastSeekCueUtc != DateTime.MinValue && (now - _lastSeekCueUtc) < _seekCooldown)
                {
                    return;
                }
                _lastSeekCueUtc = now;
            }

            _pendingCue = cue;

            if (_workerThread == null)
            {
                _workerThread = new Thread(WorkerLoop)
                {
                    IsBackground = true,
                    Name = "CutCraft.AudioCueWorker"
                };
                _workerThread.Start();
            }

            _signal.Set();
        }
    }

    private void WorkerLoop()
    {
        while (true)
        {
            try
            {
                if (!_signal.WaitOne())
                {
                    continue;
                }
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            CueRequest? next;
            lock (_gate)
            {
                if (_disposed) return;
                next = _pendingCue;
                _pendingCue = null;
            }

            if (next is not CueRequest cue)
            {
                continue;
            }

            try
            {
                _beepPlayer(cue.Freq1, cue.Dur1);
                if (cue.Freq2 > 0 && cue.Dur2 > 0)
                {
                    _beepPlayer(cue.Freq2, cue.Dur2);
                }
            }
            catch
            {
                // In non-interactive or non-beep environments, gracefully ignore
            }
        }
    }

    public void Dispose()
    {
        Thread? workerToJoin;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _pendingCue = null;
            workerToJoin = _workerThread;
            _signal.Set();
        }

        if (workerToJoin != null && Thread.CurrentThread != workerToJoin)
        {
            workerToJoin.Join(1000);
        }

        if (workerToJoin == null || !workerToJoin.IsAlive)
        {
            _signal.Dispose();
        }
    }
}

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CutCraft.Core.Accessibility;

public enum AudioCueKind
{
    Cut,
    Boundary,
    Undo,
    Redo,
    SeekEarlier,
    SeekLater,
    Add,
    Delete,
    Error
}

/// <summary>
/// Parameters describing a short stereo earcon cue.
/// Pan ranges from -1.0 (full left) to 0.0 (center) to +1.0 (full right).
/// </summary>
public sealed record AudioCueSpec(
    AudioCueKind Kind,
    int FrequencyHz,
    int DurationMs,
    double Pan = 0.0);

/// <summary>
/// Canonical table of distinct earcons for editing by ear.
/// Every cue has a unique frequency and duration, stays strictly under 80 ms,
/// and directional cues are panned left or right.
/// </summary>
public static class AudioCueTable
{
    public const int MaxDurationExclusiveMs = 80;
    public const int DefaultSampleRate = 44100;

    public static IReadOnlyDictionary<AudioCueKind, AudioCueSpec> Specs { get; } =
        new Dictionary<AudioCueKind, AudioCueSpec>
        {
            [AudioCueKind.Cut] = new(AudioCueKind.Cut, 880, 40, Pan: 0.0),
            [AudioCueKind.Boundary] = new(AudioCueKind.Boundary, 260, 70, Pan: 0.0),
            [AudioCueKind.Undo] = new(AudioCueKind.Undo, 440, 55, Pan: -0.5),
            [AudioCueKind.Redo] = new(AudioCueKind.Redo, 740, 50, Pan: +0.5),
            [AudioCueKind.SeekEarlier] = new(AudioCueKind.SeekEarlier, 520, 25, Pan: -0.85),
            [AudioCueKind.SeekLater] = new(AudioCueKind.SeekLater, 640, 30, Pan: +0.85),
            [AudioCueKind.Add] = new(AudioCueKind.Add, 1040, 45, Pan: 0.0),
            [AudioCueKind.Delete] = new(AudioCueKind.Delete, 320, 60, Pan: 0.0),
            [AudioCueKind.Error] = new(AudioCueKind.Error, 200, 75, Pan: 0.0),
        };

    public static AudioCueSpec Get(AudioCueKind kind) => Specs[kind];

    /// <summary>
    /// Synthesizes a 16-bit stereo PCM WAV byte array for the given cue specification,
    /// using equal-power stereo panning and a short anti-click envelope.
    /// </summary>
    public static byte[] SynthesizeWav(AudioCueSpec spec, int sampleRate = DefaultSampleRate)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (sampleRate < 8000)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "Sample rate must be at least 8000 Hz.");

        const int channels = 2;
        const int bitsPerSample = 16;
        const int blockAlign = channels * (bitsPerSample / 8);

        int durationMs = Math.Clamp(spec.DurationMs, 1, MaxDurationExclusiveMs - 1);
        int sampleCount = Math.Max(1, (int)Math.Round(sampleRate * (durationMs / 1000.0)));
        int dataBytes = sampleCount * blockAlign;
        var wav = new byte[44 + dataBytes];

        // RIFF WAVE header
        "RIFF"u8.CopyTo(wav.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + dataBytes);
        "WAVE"u8.CopyTo(wav.AsSpan(8, 4));
        "fmt "u8.CopyTo(wav.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16); // PCM fmt chunk size
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1);  // PCM format
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), channels);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), sampleRate * blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), blockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), bitsPerSample);
        "data"u8.CopyTo(wav.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), dataBytes);

        // Equal-power stereo panning
        double panClamped = Math.Clamp(spec.Pan, -1.0, 1.0);
        double panAngle = (panClamped + 1.0) * (Math.PI / 4.0);
        double leftGain = Math.Cos(panAngle);
        double rightGain = Math.Sin(panAngle);

        int fadeSamples = Math.Max(1, Math.Min(sampleCount / 4, (int)(sampleRate * 0.004)));
        double baseAmplitude = spec.Kind == AudioCueKind.Error ? 0.42 : 0.38;
        double twoPiOverRate = 2.0 * Math.PI / sampleRate;

        int offset = 44;
        for (int i = 0; i < sampleCount; i++)
        {
            double env = 1.0;
            if (i < fadeSamples)
                env = (double)i / fadeSamples;
            else if (i >= sampleCount - fadeSamples)
                env = (double)(sampleCount - 1 - i) / fadeSamples;

            double sample;
            if (spec.Kind == AudioCueKind.Error)
            {
                // Slightly gritty low alert tone so errors are unmistakable
                double sine = Math.Sin(twoPiOverRate * spec.FrequencyHz * i);
                double harmonic = 0.35 * Math.Sin(twoPiOverRate * (spec.FrequencyHz * 1.5) * i);
                sample = Math.Clamp((sine + harmonic) * 0.8, -1.0, 1.0);
            }
            else if (spec.Kind == AudioCueKind.Cut)
            {
                // Crisp percussive decay for cuts
                double decay = Math.Exp(-4.0 * i / sampleCount);
                sample = Math.Sin(twoPiOverRate * spec.FrequencyHz * i) * decay;
            }
            else
            {
                sample = Math.Sin(twoPiOverRate * spec.FrequencyHz * i);
            }

            double val = sample * env * baseAmplitude;
            short left = (short)Math.Clamp(Math.Round(val * leftGain * short.MaxValue), short.MinValue, short.MaxValue);
            short right = (short)Math.Clamp(Math.Round(val * rightGain * short.MaxValue), short.MinValue, short.MaxValue);

            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(offset, 2), left);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(offset + 2, 2), right);
            offset += 4;
        }

        return wav;
    }
}

public interface IAudioCueService
{
    bool IsEnabled { get; set; }
    void PlayCutCue();
    void PlayBoundaryCue();
    void PlayUndoCue();
    void PlayRedoCue();
    void PlaySeekCue();
    void PlaySeekEarlierCue();
    void PlaySeekLaterCue();
    void PlayAddCue();
    void PlayDeleteCue();
    void PlayErrorCue();
}

[SupportedOSPlatform("windows")]
public class SystemAudioCueService : IAudioCueService, IDisposable
{
    private const uint SND_SYNC = 0x0000;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern bool PlaySound(byte[]? pszSound, IntPtr hmod, uint fdwSound);

    private readonly Action<AudioCueSpec> _specPlayer;
    private readonly Func<DateTime> _utcNow;
    private readonly TimeSpan _seekCooldown;
    private readonly bool _usesNativeWinmm;
    private readonly Dictionary<AudioCueKind, byte[]>? _wavCache;
    private readonly object _gate = new();
    private readonly AutoResetEvent _signal = new(false);

    private AudioCueSpec? _pendingCue;
    private DateTime _lastSeekCueUtc = DateTime.MinValue;
    private Thread? _workerThread;
    private bool _disposed;

    public bool IsEnabled { get; set; } = true;

    public SystemAudioCueService()
    {
        _usesNativeWinmm = true;
        _wavCache = AudioCueTable.Specs.ToDictionary(
            kv => kv.Key,
            kv => AudioCueTable.SynthesizeWav(kv.Value));
        _specPlayer = PlayWavSync;
        _utcNow = () => DateTime.UtcNow;
        _seekCooldown = TimeSpan.FromMilliseconds(150);
    }

    public SystemAudioCueService(
        Action<int, int> beepPlayer,
        Func<DateTime>? utcNowProvider = null,
        TimeSpan? seekCooldown = null)
    {
        ArgumentNullException.ThrowIfNull(beepPlayer);
        _usesNativeWinmm = false;
        _specPlayer = spec => beepPlayer(spec.FrequencyHz, spec.DurationMs);
        _utcNow = utcNowProvider ?? (() => DateTime.UtcNow);
        _seekCooldown = seekCooldown ?? TimeSpan.FromMilliseconds(150);
    }

    public SystemAudioCueService(
        Action<AudioCueSpec> specPlayer,
        Func<DateTime>? utcNowProvider = null,
        TimeSpan? seekCooldown = null)
    {
        _usesNativeWinmm = false;
        _specPlayer = specPlayer ?? throw new ArgumentNullException(nameof(specPlayer));
        _utcNow = utcNowProvider ?? (() => DateTime.UtcNow);
        _seekCooldown = seekCooldown ?? TimeSpan.FromMilliseconds(150);
    }

    public void PlayCutCue() => Trigger(AudioCueKind.Cut, isSeek: false);
    public void PlayBoundaryCue() => Trigger(AudioCueKind.Boundary, isSeek: false);
    public void PlayUndoCue() => Trigger(AudioCueKind.Undo, isSeek: false);
    public void PlayRedoCue() => Trigger(AudioCueKind.Redo, isSeek: false);
    public void PlaySeekCue() => Trigger(AudioCueKind.SeekLater, isSeek: true);
    public void PlaySeekEarlierCue() => Trigger(AudioCueKind.SeekEarlier, isSeek: true);
    public void PlaySeekLaterCue() => Trigger(AudioCueKind.SeekLater, isSeek: true);
    public void PlayAddCue() => Trigger(AudioCueKind.Add, isSeek: false);
    public void PlayDeleteCue() => Trigger(AudioCueKind.Delete, isSeek: false);
    public void PlayErrorCue() => Trigger(AudioCueKind.Error, isSeek: false);

    private void Trigger(AudioCueKind kind, bool isSeek)
    {
        if (!IsEnabled) return;
        EnqueueCue(AudioCueTable.Get(kind), isSeek);
    }

    private void PlayWavSync(AudioCueSpec spec)
    {
        if (_wavCache != null && _wavCache.TryGetValue(spec.Kind, out var wav))
        {
            PlaySound(wav, IntPtr.Zero, SND_MEMORY | SND_SYNC | SND_NODEFAULT);
        }
    }

    private void EnqueueCue(AudioCueSpec cue, bool isSeek)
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

            // Latest cue replaces any pending unplayed cue; single worker guarantees zero overlap.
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

            AudioCueSpec? next;
            lock (_gate)
            {
                if (_disposed) return;
                next = _pendingCue;
                _pendingCue = null;
            }

            if (next is null)
            {
                continue;
            }

            try
            {
                _specPlayer(next);
            }
            catch
            {
                // In non-interactive or audio-less environments, gracefully ignore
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

        if (_usesNativeWinmm)
        {
            try
            {
                PlaySound(null, IntPtr.Zero, 0); // Purge any active sound
            }
            catch { }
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

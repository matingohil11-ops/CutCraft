using CutCraft.Core.Playback;
using LibVLCSharp.Shared;

namespace CutCraft.Media.Playback;

/// <summary>
/// Cross-platform audio-only LibVLCSharp player (no video rendering).
/// LibVLC is initialized lazily so constructing this type does not require native LibVLC to be loaded yet.
/// </summary>
public sealed class LibVlcAudioPlayer : IPreviewPlayer, IAudioPlaybackPlayer
{
    private static readonly object InitLock = new();
    private static bool _coreInitialized;

    private LibVLC? _libVlc;
    private MediaPlayer? _mediaPlayer;
    private LibVLCSharp.Shared.Media? _currentMedia;
    private double _volume = 1.0;
    private double _playbackRate = 1.0;
    private bool _disposed;

    public PlaybackState State { get; private set; } = PlaybackState.Stopped;
    AudioPlaybackState IAudioPlaybackPlayer.State => MapState(State);

    public TimeSpan CurrentTime { get; private set; } = TimeSpan.Zero;
    public TimeSpan TotalTime { get; private set; } = TimeSpan.Zero;

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0.0, 1.0);
            if (_mediaPlayer != null)
            {
                _mediaPlayer.Volume = (int)Math.Round(_volume * 100.0);
            }
        }
    }

    public double PlaybackRate
    {
        get => _playbackRate;
        set
        {
            _playbackRate = Math.Clamp(value, 0.25, 4.0);
            if (_mediaPlayer != null)
            {
                _mediaPlayer.SetRate((float)_playbackRate);
            }
        }
    }

    public event EventHandler<TimeSpan>? TimeChanged;
    public event EventHandler<PlaybackState>? StateChanged;
    event EventHandler<AudioPlaybackState>? IAudioPlaybackPlayer.StateChanged
    {
        add => _audioStateChanged += value;
        remove => _audioStateChanged -= value;
    }

    private event EventHandler<AudioPlaybackState>? _audioStateChanged;

    public Task OpenAsync(string filePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Media file path cannot be empty.", nameof(filePath));
        }

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Media file not found: {filePath}", filePath);
        }

        EnsureInitialized();

        _currentMedia?.Dispose();
        _currentMedia = new LibVLCSharp.Shared.Media(_libVlc!, filePath, FromType.FromPath);
        _currentMedia.AddOption(":no-video");
        _mediaPlayer!.Media = _currentMedia;
        _mediaPlayer.Volume = (int)Math.Round(_volume * 100.0);
        _mediaPlayer.SetRate((float)_playbackRate);
        CurrentTime = TimeSpan.Zero;
        TotalTime = TimeSpan.Zero;

        return Task.CompletedTask;
    }

    public void Play()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureInitialized();
        _mediaPlayer!.Play();
    }

    public void Pause()
    {
        if (_disposed || _mediaPlayer == null)
        {
            return;
        }

        _mediaPlayer.Pause();
    }

    public void Stop()
    {
        if (_disposed || _mediaPlayer == null)
        {
            return;
        }

        _mediaPlayer.Stop();
        CurrentTime = TimeSpan.Zero;
        TimeChanged?.Invoke(this, CurrentTime);
    }

    public void Seek(TimeSpan position)
    {
        if (_disposed || _mediaPlayer == null)
        {
            return;
        }

        var clamped = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        if (TotalTime > TimeSpan.Zero && clamped > TotalTime)
        {
            clamped = TotalTime;
        }

        _mediaPlayer.Time = (long)clamped.TotalMilliseconds;
        CurrentTime = clamped;
        TimeChanged?.Invoke(this, CurrentTime);
    }

    private void EnsureInitialized()
    {
        if (_mediaPlayer != null)
        {
            return;
        }

        lock (InitLock)
        {
            if (!_coreInitialized)
            {
                LibVLCSharp.Shared.Core.Initialize();
                _coreInitialized = true;
            }
        }

        _libVlc = new LibVLC("--no-video", "--quiet");
        _mediaPlayer = new MediaPlayer(_libVlc)
        {
            Volume = (int)Math.Round(_volume * 100.0)
        };
        _mediaPlayer.TimeChanged += OnPlayerTimeChanged;
        _mediaPlayer.LengthChanged += OnPlayerLengthChanged;
        _mediaPlayer.Playing += OnPlayerPlaying;
        _mediaPlayer.Paused += OnPlayerPaused;
        _mediaPlayer.Stopped += OnPlayerStopped;
        _mediaPlayer.EndReached += OnPlayerEndReached;
    }

    private void OnPlayerTimeChanged(object? sender, MediaPlayerTimeChangedEventArgs e)
    {
        CurrentTime = TimeSpan.FromMilliseconds(Math.Max(0, e.Time));
        TimeChanged?.Invoke(this, CurrentTime);
    }

    private void OnPlayerLengthChanged(object? sender, MediaPlayerLengthChangedEventArgs e)
    {
        TotalTime = TimeSpan.FromMilliseconds(Math.Max(0, e.Length));
    }

    private void OnPlayerPlaying(object? sender, EventArgs e) => SetState(PlaybackState.Playing);

    private void OnPlayerPaused(object? sender, EventArgs e) => SetState(PlaybackState.Paused);

    private void OnPlayerStopped(object? sender, EventArgs e) => SetState(PlaybackState.Stopped);

    private void OnPlayerEndReached(object? sender, EventArgs e)
    {
        if (TotalTime > TimeSpan.Zero)
        {
            CurrentTime = TotalTime;
            TimeChanged?.Invoke(this, CurrentTime);
        }

        SetState(PlaybackState.Stopped);
    }

    private void SetState(PlaybackState state)
    {
        State = state;
        StateChanged?.Invoke(this, state);
        _audioStateChanged?.Invoke(this, MapState(state));
    }

    private static AudioPlaybackState MapState(PlaybackState state) => state switch
    {
        PlaybackState.Playing => AudioPlaybackState.Playing,
        PlaybackState.Paused => AudioPlaybackState.Paused,
        _ => AudioPlaybackState.Stopped
    };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_mediaPlayer != null)
        {
            _mediaPlayer.TimeChanged -= OnPlayerTimeChanged;
            _mediaPlayer.LengthChanged -= OnPlayerLengthChanged;
            _mediaPlayer.Playing -= OnPlayerPlaying;
            _mediaPlayer.Paused -= OnPlayerPaused;
            _mediaPlayer.Stopped -= OnPlayerStopped;
            _mediaPlayer.EndReached -= OnPlayerEndReached;
            try
            {
                _mediaPlayer.Stop();
            }
            catch
            {
                // Ignore shutdown errors from native LibVLC
            }
            _mediaPlayer.Dispose();
            _mediaPlayer = null;
        }

        _currentMedia?.Dispose();
        _currentMedia = null;

        _libVlc?.Dispose();
        _libVlc = null;
    }
}

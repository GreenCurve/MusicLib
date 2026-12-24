using AVFoundation;
using CoreMedia;
using Foundation;
using MusicLib.Core;

namespace MusicLib.MacApp;

/// <summary>
/// Audio-only player backed by macOS AVFoundation (AVPlayer).
/// Zero external native dependencies; plays .mp3, .flac, .m4a, .wav, .aac, .mp4, and .mov natively.
/// </summary>
internal sealed class AudioPlayer : IDisposable
{
    private readonly AVPlayer _player = new();
    private NSObject? _endObserver;
    private Track? _track;
    private bool _ended;
    private bool _playRegistered;

    public event Action<Track>? PlayStarted;
    public event Action? StateChanged;

    public bool IsPlaying => _player.Rate > 0f && !_ended;
    public bool HasTrack => _track != null;

    public double Volume
    {
        get => _player.Volume * 100.0;
        set => _player.Volume = (float)Math.Clamp(value / 100.0, 0.0, 1.0);
    }

    public long CurrentTimeMs
    {
        get
        {
            var seconds = _player.CurrentTime.Seconds;
            return double.IsFinite(seconds) && seconds > 0 ? (long)(seconds * 1000.0) : 0;
        }
    }

    public long DurationMs
    {
        get
        {
            var duration = _player.CurrentItem?.Duration;
            if (duration == null) return (_track?.DurationSeconds ?? 0) * 1000L;
            var seconds = duration.Value.Seconds;
            return double.IsFinite(seconds) && seconds > 0 ? (long)(seconds * 1000.0) : (_track?.DurationSeconds ?? 0) * 1000L;
        }
    }

    public void Play(Track track)
    {
        RemoveEndObserver();

        _track = track;
        _ended = false;
        _playRegistered = false;

        using var url = NSUrl.FromFilename(track.FilePath);
        var item = new AVPlayerItem(url);

        _endObserver = NSNotificationCenter.DefaultCenter.AddObserver(
            AVPlayerItem.DidPlayToEndTimeNotification,
            _ =>
            {
                _ended = true;
                StateChanged?.Invoke();
            },
            item);

        _player.ReplaceCurrentItemWithPlayerItem(item);
        _player.Play();

        if (!_playRegistered)
        {
            _playRegistered = true;
            PlayStarted?.Invoke(track);
        }
        StateChanged?.Invoke();
    }

    public void TogglePlayPause()
    {
        if (_track == null) return;

        if (_ended)
        {
            _ended = false;
            _player.Seek(CMTime.Zero);
            _player.Play();
        }
        else if (_player.Rate > 0f)
        {
            _player.Pause();
        }
        else
        {
            _player.Play();
        }
        StateChanged?.Invoke();
    }

    public void Seek(double fraction)
    {
        var durationMs = DurationMs;
        if (_track == null || durationMs <= 0) return;

        var clamped = Math.Clamp(fraction, 0.0, 1.0);
        var targetMs = (long)(clamped * durationMs);
        _ended = false;
        _player.Seek(new CMTime(targetMs, 1000));
    }

    private void RemoveEndObserver()
    {
        if (_endObserver != null)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(_endObserver);
            _endObserver.Dispose();
            _endObserver = null;
        }
    }

    public void Dispose()
    {
        RemoveEndObserver();
        _player.Pause();
        _player.Dispose();
    }
}

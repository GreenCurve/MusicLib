using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using LibVLCSharp.Shared;
using MusicLib.Core;

namespace MusicLib.WinApp;

/// <summary>
/// The playback block: shows and controls the currently selected track. Lives at the bottom of
/// the library window, so playback no longer depends on a separate page.
/// </summary>
public sealed partial class PlayerPanel : UserControl
{
    private const string PlayGlyph = "\u25B6";        // ▶
    private const string PauseGlyph = "\u275A\u275A";  // ❚❚

    private LibVLC? _libVLC;
    private MediaPlayer? _mediaPlayer;
    private Track? _track;

    private bool _playRegistered;
    private float? _pendingSeek;
    private readonly DispatcherQueueTimer _timer;

    // Seek-bar handling. The progress timer must not move the thumb while the user is dragging,
    // nor right after a seek (LibVLC reports the old position for a moment, which made the thumb
    // snap back and jitter), nor when we are the ones changing Value.
    private readonly JumpDragSlider _seekDrag;
    private readonly JumpDragSlider _volumeDrag;
    private bool _updatingFromPlayer;
    private long _holdProgressUntil;       // Environment.TickCount64 deadline
    private long _lastLiveSeek;
    private const int HoldAfterSeekMs = 400;
    private const int LiveSeekIntervalMs = 100;
    private const bool LiveSeek = true;    // seek while dragging, like VLC; false = only on release
    private const int WheelVolumeStep = 5;

    /// <summary>Raised on the UI thread once per track start, so the owner can count the play.</summary>
    public event Action<Track>? PlayStarted;

    public PlayerPanel()
    {
        InitializeComponent();

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(100);
        _timer.Tick += (_, _) => UpdateProgress();
        _timer.Start();

        // Click-to-jump + drag-anywhere on both sliders.
        _seekDrag = new JumpDragSlider(SeekSlider);
        _seekDrag.Dragged += OnSeekDragged;
        _seekDrag.Released += value => SeekTo((float)(value / SeekSlider.Maximum), final: true);
        SeekSlider.ThumbToolTipValueConverter = new SeekTooltipConverter(() => _mediaPlayer?.Length ?? 0);

        _volumeDrag = new JumpDragSlider(VolumeSlider, roundToStep: true);   // volume applies via ValueChanged
        VolumeSlider.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnVolumeWheel), true);

        Unloaded += (_, _) => Shutdown();
    }

    /// <summary>Selects the track and starts playing it from the beginning.</summary>
    public void Play(TrackItem item)
    {
        EnsurePlayer();
        _track = item.Track;
        _playRegistered = false;
        _pendingSeek = null;

        ArtistText.Text = item.Artist;
        TitleText.Text = item.Title;
        SetSeekValue(0);
        TimeText.Text = FormatTimes(0, 0);

        SetCover(null);               // placeholder until (and unless) this track's cover is ready
        _ = ShowCoverAsync(item);

        PlayFromCurrentFile();
    }

    private async Task ShowCoverAsync(TrackItem item)
    {
        await item.EnsureCoverAsync();
        if (_track == item.Track) SetCover(item.Cover);   // the selection may have changed meanwhile
    }

    private void SetCover(ImageSource? cover)
    {
        CoverBrush.ImageSource = cover;
        CoverPlaceholder.Visibility = cover is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void EnsurePlayer()
    {
        if (_mediaPlayer != null) return;

        // Audio-only: no video output attached, so this also plays the .mp4 files fine —
        // LibVLC just decodes their audio track. Same approach as the Android player.
        _libVLC = new LibVLC();
        _mediaPlayer = new MediaPlayer(_libVLC) { Volume = (int)VolumeSlider.Value };
        _mediaPlayer.Playing += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            PlayPauseButton.Content = PauseGlyph;
            // LibVLC 3 can ignore a volume set before playback has started; apply it again.
            _mediaPlayer.Volume = (int)VolumeSlider.Value;
            if (!_playRegistered && _track != null) { _playRegistered = true; PlayStarted?.Invoke(_track); }
            if (_pendingSeek is { } seek && _mediaPlayer.IsSeekable)
            {
                _mediaPlayer.Position = seek;
                _pendingSeek = null;
            }
        });
        _mediaPlayer.Paused += (_, _) => DispatcherQueue.TryEnqueue(() => PlayPauseButton.Content = PlayGlyph);
        _mediaPlayer.EndReached += (_, _) => DispatcherQueue.TryEnqueue(() => PlayPauseButton.Content = PlayGlyph);
    }

    // Once playback reaches the end, LibVLC tears the stream down — just setting Position
    // afterward does nothing. Restarting the media and applying the seek once it's playing
    // again is what actually resumes it.
    private void PlayFromCurrentFile()
    {
        if (_libVLC == null || _mediaPlayer == null || _track == null) return;
        using var media = new Media(_libVLC, _track.FilePath, FromType.FromPath);
        _mediaPlayer.Play(media);
    }

    private void UpdateProgress()
    {
        if (_mediaPlayer == null || _seekDrag.IsDragging || _mediaPlayer.Length <= 0) return;
        if (Environment.TickCount64 < _holdProgressUntil) return;
        SetSeekValue(_mediaPlayer.Position * SeekSlider.Maximum);
        TimeText.Text = FormatTimes(_mediaPlayer.Time, _mediaPlayer.Length);
    }

    private void SetSeekValue(double value)
    {
        _updatingFromPlayer = true;
        try { SeekSlider.Value = value; }
        finally { _updatingFromPlayer = false; }
    }

    private static string FormatTimes(long elapsedMs, long totalMs) => $"{FormatMs(elapsedMs)} / {FormatMs(totalMs)}";

    private static string FormatMs(long ms)
    {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}"
            : $"{t.Minutes}:{t.Seconds:D2}";
    }

    // While dragging: show the time under the thumb, and (optionally) seek along with it.
    private void OnSeekDragged(double value)
    {
        if (_mediaPlayer == null || _track == null) return;
        var fraction = (float)(value / SeekSlider.Maximum);
        TimeText.Text = FormatTimes((long)(fraction * Math.Max(0, _mediaPlayer.Length)), _mediaPlayer.Length);

        var now = Environment.TickCount64;
        if (LiveSeek && now - _lastLiveSeek >= LiveSeekIntervalMs)
        {
            _lastLiveSeek = now;
            SeekTo(fraction, final: false);
        }
    }

    // Keyboard (arrow keys, PageUp/PageDown, Home/End) changes Value without a pointer drag.
    private void OnSeekValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_updatingFromPlayer || _seekDrag == null || _seekDrag.IsDragging) return;
        SeekTo((float)(e.NewValue / SeekSlider.Maximum), final: true);
    }

    /// <param name="final">False for the intermediate seeks of a live drag; those never restart an ended track.</param>
    private void SeekTo(float fraction, bool final)
    {
        if (_mediaPlayer == null || _track == null) return;
        _holdProgressUntil = Environment.TickCount64 + HoldAfterSeekMs;

        if (_mediaPlayer.State is VLCState.Ended or VLCState.Stopped)
        {
            if (!final) return;
            _pendingSeek = fraction;
            PlayFromCurrentFile();
        }
        else if (_mediaPlayer.IsSeekable)
        {
            _mediaPlayer.Position = fraction;
        }
        if (final) TimeText.Text = FormatTimes((long)(fraction * Math.Max(0, _mediaPlayer.Length)), _mediaPlayer.Length);
    }

    private void OnVolumeWheel(object sender, PointerRoutedEventArgs e)
    {
        var delta = e.GetCurrentPoint(VolumeSlider).Properties.MouseWheelDelta;
        if (delta == 0) return;
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + Math.Sign(delta) * WheelVolumeStep, VolumeSlider.Minimum, VolumeSlider.Maximum);
        e.Handled = true;
    }

    /// <summary>Thumb tooltip on the seek bar: shows the time at the thumb instead of a raw 0-1000 value.</summary>
    private sealed class SeekTooltipConverter(Func<long> lengthMs) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var length = lengthMs();
            return length <= 0 ? "" : FormatMs((long)(System.Convert.ToDouble(value) / 1000.0 * length));
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
    }

    private void OnPlayPauseClick(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer == null || _track == null) return;
        if (_mediaPlayer.IsPlaying) _mediaPlayer.Pause();
        else if (_mediaPlayer.State is VLCState.Ended or VLCState.Stopped or VLCState.Error) PlayFromCurrentFile();
        else _mediaPlayer.Play();
    }

    private void OnVolumeChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_mediaPlayer != null) _mediaPlayer.Volume = (int)e.NewValue;
    }

    private void Shutdown()
    {
        _timer.Stop();
        _mediaPlayer?.Stop();
        _mediaPlayer?.Dispose();
        _libVLC?.Dispose();
        _mediaPlayer = null;
        _libVLC = null;
    }
}

using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MusicLib.Core;

namespace MusicLib.WinApp;

/// <summary>Display wrapper for x:Bind. The list is rebuilt and reassigned whenever the library
/// state changes (same approach as the Android adapter's Submit/NotifyDataSetChanged); only the
/// cover notifies, because it arrives later, after the row is already on screen.</summary>
public sealed class TrackItem : INotifyPropertyChanged
{
    public required Track Track { get; init; }
    public EffectiveState? State { get; init; }

    // Tag overrides (synced from other devices) win over what the file itself says.
    public string Title => string.IsNullOrEmpty(State?.Title) ? Track.Title : State!.Title!;
    public string Artist => string.IsNullOrEmpty(State?.Artist) ? Track.Artist : State!.Artist!;

    public event PropertyChangedEventHandler? PropertyChanged;

    // ---- cover: a frame of the video for video tracks, otherwise none (placeholder icon) ----

    private ImageSource? _cover;
    private Task? _coverLoad;

    public ImageSource? Cover => _cover;
    public Visibility PlaceholderVisibility => _cover is null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Loads the cover once (disk cache first, then extraction). Call on the UI thread.</summary>
    public Task EnsureCoverAsync() => _coverLoad ??= LoadCoverAsync();

    private async Task LoadCoverAsync()
    {
        try
        {
            var path = await CoverCache.GetAsync(Track);
            if (path is null) return;

            _cover = new BitmapImage(new Uri(path));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cover)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PlaceholderVisibility)));
        }
        catch (Exception)
        {
            // keep the placeholder
        }
    }
}

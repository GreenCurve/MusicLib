using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using MusicLib.Core;

namespace MusicLib.AndroidApp;

/// <summary>
/// A square cover: the track's cover image if it has one (a frame of the video), otherwise the
/// placeholder note icon. Safe to reuse for different tracks (list rows are recycled): a late
/// result for a track that is no longer bound is dropped.
/// </summary>
public sealed class CoverView : FrameLayout
{
    private readonly TextView _placeholder;
    private readonly ImageView _image;

    private string? _key;            // hash of the track currently bound
    private string? _pendingKey;     // hash whose cover is being loaded right now
    private bool _hasImage;

    public CoverView(Context context, float placeholderTextSizeSp, int cornerRadiusPx) : base(context)
    {
        // rounded corners; the image is clipped to the same outline
        var shape = new global::Android.Graphics.Drawables.GradientDrawable();
        shape.SetColor(Color.Argb(40, 128, 128, 128));
        shape.SetCornerRadius(cornerRadiusPx);
        Background = shape;
        OutlineProvider = ViewOutlineProvider.Background;
        ClipToOutline = true;

        _placeholder = new TextView(context) { Text = "\u266A", TextSize = placeholderTextSizeSp, Gravity = GravityFlags.Center };
        _placeholder.SetTextColor(UiColors.TextSecondary);
        _image = new ImageView(context) { Visibility = ViewStates.Gone };
        _image.SetScaleType(ImageView.ScaleType.CenterCrop);

        AddView(_placeholder, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        AddView(_image, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
    }

    /// <summary>Shows this track's cover; null, or a track without video, shows the placeholder. UI thread only.</summary>
    public void Bind(Track? track)
    {
        var key = track?.Hash;
        // Same track as before and already showing (or loading) its cover: leave it alone, so
        // re-binding the whole list (selection change) doesn't flicker.
        if (key != null && key == _key && (_hasImage || _pendingKey == key)) return;

        _key = key;
        _hasImage = false;
        _image.SetImageDrawable(null);
        _image.Visibility = ViewStates.Gone;
        _placeholder.Visibility = ViewStates.Visible;

        if (track == null || !track.IsVideo) return;
        _pendingKey = key;
        _ = LoadAsync(track, key!);
    }

    private async Task LoadAsync(Track track, string key)
    {
        try
        {
            // Rows scrolled past before the extraction even starts are skipped.
            var path = await Task.Run(() => _key == key ? CoverCache.GetOrCreate(track) : null);
            if (path == null || _key != key) return;

            var bitmap = await Task.Run(() => BitmapFactory.DecodeFile(path));
            if (bitmap == null) return;
            if (_key != key) { bitmap.Dispose(); return; }

            _image.SetImageBitmap(bitmap);
            _image.Visibility = ViewStates.Visible;
            _placeholder.Visibility = ViewStates.Gone;
            _hasImage = true;
        }
        catch (Exception)
        {
            // keep the placeholder
        }
        finally
        {
            if (_pendingKey == key) _pendingKey = null;
        }
    }
}

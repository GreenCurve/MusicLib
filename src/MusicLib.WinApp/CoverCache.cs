using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.FileProperties;
using MusicLib.Core;

namespace MusicLib.WinApp;

/// <summary>
/// Cover images for video tracks: one fixed frame of the video, cached as a small JPEG per content
/// hash under the local data folder. Audio tracks have no cover (the UI shows the placeholder).
/// </summary>
internal static class CoverCache
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusicLib", "covers");

    // Frame extraction decodes video, so only a couple at a time.
    private static readonly SemaphoreSlim Gate = new(2);
    private static readonly HashSet<string> Failed = new();   // this run only; retried on next start

    /// <returns>Path of the cover JPEG, or null if this track has none.</returns>
    public static async Task<string?> GetAsync(Track track)
    {
        if (!track.IsVideo) return null;

        var path = Path.Combine(Dir, CoverArt.CacheFileName(track.Hash));
        if (File.Exists(path)) return path;
        lock (Failed) if (Failed.Contains(track.Hash)) return null;

        await Gate.WaitAsync();
        try
        {
            if (File.Exists(path)) return path;
            Directory.CreateDirectory(Dir);

            var tmp = path + ".tmp";
            if (await TryExtractAsync(track, tmp))
            {
                File.Move(tmp, path, overwrite: true);
                return path;
            }
        }
        catch (Exception)
        {
            // fall through: no cover for this track
        }
        finally
        {
            Gate.Release();
        }

        lock (Failed) Failed.Add(track.Hash);
        return null;
    }

    private static async Task<bool> TryExtractAsync(Track track, string destination)
    {
        var file = await StorageFile.GetFileFromPathAsync(track.FilePath);

        // 1) exact frame at the fixed position
        try
        {
            var clip = await MediaClip.CreateFromFileAsync(file);
            var video = clip.GetVideoEncodingProperties();
            double w = video.Width, h = video.Height;
            if (w > 0 && h > 0)
            {
                var scale = CoverArt.Size / Math.Min(w, h);
                var at = TimeSpan.FromMilliseconds(CoverArt.FrameTimeMs((long)clip.OriginalDuration.TotalMilliseconds));

                var composition = new MediaComposition();
                composition.Clips.Add(clip);
                using var frame = await composition.GetThumbnailAsync(
                    at, (int)Math.Round(w * scale), (int)Math.Round(h * scale), VideoFramePrecision.NearestFrame);
                if (await SaveAsync(frame.AsStreamForRead(), destination)) return true;
            }
        }
        catch (Exception)
        {
            // codec/container not supported by Media Foundation editing: try the shell thumbnail
        }

        // 2) fallback: the thumbnail Explorer would show for the file
        using var thumb = await file.GetThumbnailAsync(ThumbnailMode.VideosView, (uint)CoverArt.Size, ThumbnailOptions.UseCurrentScale);
        return thumb is { Type: ThumbnailType.Image } && await SaveAsync(thumb.AsStreamForRead(), destination);
    }

    private static async Task<bool> SaveAsync(Stream source, string destination)
    {
        await using (var target = File.Create(destination))
            await source.CopyToAsync(target);
        return new FileInfo(destination).Length > 0;
    }
}

using Android.Graphics;
using Android.Media;
using MusicLib.Core;

namespace MusicLib.AndroidApp;

/// <summary>
/// Cover images for video tracks: one fixed frame of the video, cut to a centered square and cached
/// as a small JPEG per content hash. Audio tracks have no cover (the UI shows the placeholder).
/// </summary>
public static class CoverCache
{
    private static readonly object Gate = new();      // frame extraction is heavy: one at a time
    private static readonly HashSet<string> Failed = new();   // this run only; retried on next start
    private static string _dir = "";

    public static void Init(string dataDir)
    {
        _dir = System.IO.Path.Combine(dataDir, "covers");
        Directory.CreateDirectory(_dir);
    }

    /// <summary>Blocking: call off the UI thread.</summary>
    /// <returns>Path of the cover JPEG, or null if this track has none.</returns>
    public static string? GetOrCreate(Track track)
    {
        if (!track.IsVideo || _dir.Length == 0) return null;

        var path = System.IO.Path.Combine(_dir, CoverArt.CacheFileName(track.Hash));
        if (File.Exists(path)) return path;

        lock (Gate)
        {
            if (File.Exists(path)) return path;
            if (Failed.Contains(track.Hash)) return null;
            try
            {
                if (Extract(track, path)) return path;
            }
            catch (Exception)
            {
                // fall through: no cover for this track
            }
            Failed.Add(track.Hash);
            return null;
        }
    }

    private static bool Extract(Track track, string destination)
    {
        using var retriever = new MediaMetadataRetriever();
        try
        {
            retriever.SetDataSource(track.FilePath);

            long durationMs = long.TryParse(retriever.ExtractMetadata(MetadataKey.Duration), out var d)
                ? d : track.DurationSeconds * 1000L;

            // Nearest keyframe at the fixed position: deterministic, and much cheaper than an exact frame.
            using var frame = retriever.GetFrameAtTime(CoverArt.FrameTimeMs(durationMs) * 1000, Option.ClosestSync);
            if (frame == null) return false;

            // centered square
            var side = Math.Min(frame.Width, frame.Height);
            using var square = Bitmap.CreateBitmap(frame, (frame.Width - side) / 2, (frame.Height - side) / 2, side, side);
            using var scaled = Bitmap.CreateScaledBitmap(square, Math.Min(side, CoverArt.Size), Math.Min(side, CoverArt.Size), true);
            if (scaled == null) return false;

            var tmp = destination + ".tmp";
            using (var stream = File.Create(tmp))
                scaled.Compress(Bitmap.CompressFormat.Jpeg!, 85, stream);
            File.Move(tmp, destination, overwrite: true);
            return true;
        }
        finally
        {
            retriever.Release();
        }
    }
}

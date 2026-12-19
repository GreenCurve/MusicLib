namespace MusicLib.Core;

/// <summary>
/// Shared rules for track covers. Only video tracks get a cover: a fixed frame of the video,
/// shown as a centered square crop. Audio tracks keep the placeholder icon. Each platform
/// extracts the frame itself (MediaMetadataRetriever on Android, Windows.Media.Editing on
/// Windows) and caches the result as one small JPEG per content hash, so the same frame is
/// shown every time.
/// </summary>
public static class CoverArt
{
    /// <summary>Length in pixels of the cached cover's shorter edge.</summary>
    public const int Size = 256;

    public static string CacheFileName(string hash) => hash + ".jpg";

    /// <summary>
    /// The frame used as the cover: 10% into the video, but at least 1 s (skips black intro
    /// frames) and never past the end. Always the same for a given duration.
    /// </summary>
    public static long FrameTimeMs(long durationMs)
    {
        if (durationMs <= 0) return 1000;
        var t = Math.Max(durationMs / 10, 1000);
        return t >= durationMs ? durationMs / 2 : t;
    }
}

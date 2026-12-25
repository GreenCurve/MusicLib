using AppKit;
using AVFoundation;
using CoreGraphics;
using CoreMedia;
using Foundation;
using MusicLib.Core;

namespace MusicLib.MacApp;

/// <summary>
/// Cover images for video tracks on macOS: one fixed frame extracted via AVFoundation,
/// center-cropped to a square and cached as a small JPEG per content hash.
/// Audio tracks have no cover (the UI shows the placeholder).
/// </summary>
internal static class CoverCache
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusicLib", "covers");

    private static readonly SemaphoreSlim Gate = new(2);
    private static readonly HashSet<string> Failed = new();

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
            var extracted = await Task.Run(() => TryExtract(track, tmp));
            if (extracted)
            {
                File.Move(tmp, path, overwrite: true);
                return path;
            }
            if (File.Exists(tmp)) File.Delete(tmp);
        }
        catch (Exception)
        {
            // Fall through: keep placeholder for this track.
        }
        finally
        {
            Gate.Release();
        }

        lock (Failed) Failed.Add(track.Hash);
        return null;
    }

    private static bool TryExtract(Track track, string destination)
    {
        using var url = NSUrl.FromFilename(track.FilePath);
        using var asset = AVAsset.FromUrl(url);
        using var generator = new AVAssetImageGenerator(asset)
        {
            AppliesPreferredTrackTransform = true,
            MaximumSize = new CGSize(CoverArt.Size * 2, CoverArt.Size * 2)
        };

        var durationMs = asset.Duration.Seconds > 0 && !double.IsNaN(asset.Duration.Seconds)
            ? (long)(asset.Duration.Seconds * 1000)
            : track.DurationSeconds * 1000L;

        var requestedTime = new CMTime(CoverArt.FrameTimeMs(durationMs), 1000);
        using var rawFrame = generator.CopyCGImageAtTime(requestedTime, out _, out var error);
        if (error != null || rawFrame == null) return false;

        var side = Math.Min(rawFrame.Width, rawFrame.Height);
        if (side <= 0) return false;

        var cropRect = new CGRect(
            (rawFrame.Width - side) / 2.0,
            (rawFrame.Height - side) / 2.0,
            side,
            side);

        using var square = rawFrame.WithImageInRect(cropRect);
        if (square == null) return false;

        var outSize = (nint)Math.Min(side, CoverArt.Size);
        using var colorSpace = CGColorSpace.CreateDeviceRGB();
        using var context = new CGBitmapContext(
            data: IntPtr.Zero,
            width: outSize,
            height: outSize,
            bitsPerComponent: 8,
            bytesPerRow: outSize * 4,
            colorSpace: colorSpace,
            bitmapInfo: CGImageAlphaInfo.PremultipliedLast);
        context.InterpolationQuality = CGInterpolationQuality.High;
        context.DrawImage(new CGRect(0, 0, outSize, outSize), square);

        using var scaled = context.ToImage();
        if (scaled == null) return false;

        using var bitmapRep = new NSBitmapImageRep(scaled);
        using var props = NSDictionary.FromObjectAndKey(
            NSNumber.FromFloat(0.85f),
            new NSString("NSImageCompressionFactor"));
        using var jpeg = bitmapRep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Jpeg, props);
        if (jpeg == null || jpeg.Length == 0) return false;

        using var destUrl = NSUrl.FromFilename(destination);
        return jpeg.Save(destUrl, false);
    }
}

using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Looks through a clip once from its first picture to its last: what changes and when, and (when asked) which places should be hidden. Everything
/// happens on this computer.
/// </summary>
internal static class ClipWatcher
{

    public static async Task<WatchedClip> WatchAsync(string path, WatchWish wish, IProgress<int>? progress, CancellationToken ct)
    {
        ITextRecognizer? reader = wish.Hide ? wish.Reader ?? new SystemTextRecognizer() : null;
        bool reads = reader is { IsAvailable: true };
        using var clip = new ClipReader(path, 100_000, grey: true);
        int width = clip.Width, height = clip.Height;
        // Small letters are read better when they are made larger first.
        int larger = height <= 1200 ? 2 : 1;
        string? folder = null;
        try
        {
            async Task<IReadOnlyList<OcrLine>?> Read(PlaceReading what, CancellationToken stop)
            {
                if (!reads) return null;
                folder ??= Directory.CreateTempSubdirectory("ClickTrail-read-").FullName;
                var a = what.Area;
                var file = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"look-{(int)Math.Round(what.At * 1000)}-{a.X}-{a.Y}-{a.Width}-{a.Height}-{larger}.bmp"));
                WriteBitmap(file, what, larger);
                try
                {
                    var lines = await reader!.RecognizeAsync(file, stop).ConfigureAwait(false);
                    PixelRect Own(PixelRect b) => new(b.X / larger + a.X, b.Y / larger + a.Y, (b.Width + larger - 1) / larger, (b.Height + larger - 1) / larger);
                    return lines.Select(l => new OcrLine(l.Words.Select(w => w with { Bounds = Own(w.Bounds) }).ToList())).ToList();
                }
                catch (Exception ex) when (ex is not OperationCanceledException && ex is IOException or InvalidDataException or COMException or UnauthorizedAccessException or ArgumentException) { return null; }
                finally { File.Delete(file); }
            }

            var finder = new PlaceFinder(width, height, clip.Rate, wish.Hide ? Read : null, wish.Terms, wish.Asked, wish.Accounts);
            double end = Math.Min(wish.To, clip.Seconds > 0 ? clip.Seconds : double.MaxValue);
            if (wish.From > 0.5) clip.Seek(wish.From);
            int last = -1, told = -1;
            while (clip.Next() is var (pixels, at))
            {
                ct.ThrowIfCancellationRequested();
                if (at < wish.From - 0.5 / clip.Rate) continue;
                if (at > end + 1 / clip.Rate) break;
                int number = (int)Math.Round(at * clip.Rate);
                if (number <= last) continue;
                last = number;
                await finder.AddAsync(clip.Grey ? pixels : Shades.Of(pixels, width, height), number, ct).ConfigureAwait(false);
                if (progress is not null && end < double.MaxValue && (int)Math.Clamp((at - wish.From) / Math.Max(0.1, end - wish.From) * 100, 0, 100) is var percent && percent != told) progress.Report(told = percent);
            }
            return new WatchedClip(width, height, clip.Seconds, clip.Rate, finder.Changes, finder.Finish(), finder.Unread, finder.Reads);
        }
        finally
        {
            try { if (folder is not null) Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Writes a part of a picture as a plain bitmap in shades of grey, once or twice as large, which costs next to no time.</summary>
    private static void WriteBitmap(string file, PlaceReading what, int larger)
    {
        const int head = 54 + 1024;
        var a = what.Area;
        int w = a.Width * larger, h = a.Height * larger, line = (w + 3) / 4 * 4, size = line * h;
        var bytes = new byte[head + size];
        (bytes[0], bytes[1], bytes[14], bytes[26], bytes[28]) = ((byte)'B', (byte)'M', 40, 1, 8);
        BitConverter.TryWriteBytes(bytes.AsSpan(2), bytes.Length);
        BitConverter.TryWriteBytes(bytes.AsSpan(10), head);
        BitConverter.TryWriteBytes(bytes.AsSpan(18), w);
        BitConverter.TryWriteBytes(bytes.AsSpan(22), h);
        BitConverter.TryWriteBytes(bytes.AsSpan(34), size);
        BitConverter.TryWriteBytes(bytes.AsSpan(46), 256);
        for (int i = 0; i < 256; i++) bytes[54 + i * 4] = bytes[55 + i * 4] = bytes[56 + i * 4] = (byte)i;
        for (int y = 0; y < h; y++)
        {
            int to = head + (h - 1 - y) * line, up = a.Y + y / larger, down = Math.Min(what.Height - 1, up + 1);
            var one = what.Shades.AsSpan(up * what.Width + a.X, a.Width);
            if (larger == 1) { one.CopyTo(bytes.AsSpan(to)); continue; }
            var two = what.Shades.AsSpan(down * what.Width + a.X, a.Width);
            bool between = y % 2 == 1;
            for (int x = 0; x < a.Width; x++)
            {
                int next = Math.Min(a.Width - 1, x + 1);
                int here = between ? one[x] + two[x] : 2 * one[x], beside = between ? one[next] + two[next] : 2 * one[next];
                bytes[to++] = (byte)(here / 2);
                bytes[to++] = (byte)((here + beside) / 4);
            }
        }
        File.WriteAllBytes(file, bytes);
    }

    /// <summary>Where a screenshot was blacked out, in its own pixels.</summary>
    public static IReadOnlyList<PixelRect> Blackened(string png, int most)
    {
        try
        {
            using var file = File.OpenRead(png);
            var picture = new System.Windows.Media.Imaging.FormatConvertedBitmap(System.Windows.Media.Imaging.BitmapFrame.Create(file, System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad),
                System.Windows.Media.PixelFormats.Bgr32, null, 0);
            var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            return BlackAreas.Find(pixels, picture.PixelWidth, picture.PixelHeight, most);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException or InvalidOperationException) { return Array.Empty<PixelRect>(); }
    }
}

using System.Globalization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

/// <summary>
/// The disk space a render needs, worked out before it starts, and a check while it runs, so a long render never
/// fills the disk: it says so first, or stops cleanly and can carry on later from the pieces it has made.
/// </summary>
public static class DiskRoom
{
    /// <summary>Left free when a render starts: below this, other programs and the system itself begin to fail.</summary>
    public const long Kept = 400L << 20;

    /// <summary>A running render stops when less than this is free.</summary>
    public const long Least = 250L << 20;

    /// <summary>A video that is mostly still pictures takes about this share of the most it could.</summary>
    private const double UsualShare = 0.15;

    /// <summary>The space free on the drive of <paramref name="path"/>, or null when it cannot be told (a network folder, say).</summary>
    public static long? Free(string path) =>
        Drive(path) is { } root ? FreeOn(root) : null;

    private static long? FreeOn(string root)
    {
        try { return new DriveInfo(root).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>"C:\", or null for a network folder and anything else without a drive letter.</summary>
    private static string? Drive(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal) ? null : root.ToUpperInvariant();
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>
    /// What to say before a render, with the space each drive will need: its picture is kept once in pieces (in
    /// <paramref name="pieces"/>), once in the video that can be watched and once in the finished file (both beside
    /// <paramref name="destination"/>), with its sound. Null when there is plenty of room; <c>Stop</c> when even a video
    /// of still pictures would not fit.
    /// </summary>
    /// <param name="free">Gives the space free on a path's drive (null: not known).</param>
    public static (string Text, bool Stop)? Check(int width, int height, int fps, double seconds, string pieces, string? destination, Func<string, long?> free)
    {
        double bits = Math.Clamp((double)width * height * fps * 8 / 100, 1_000_000, 200_000_000);
        double picture = bits / 8 * Math.Max(0, seconds), sound = 24_000 * Math.Max(0, seconds);
        var drives = new Dictionary<string, (string Path, int Copies)>();
        void Add(string? path, int copies)
        {
            if (path is null || Drive(path) is not { } root) return;
            drives[root] = (path, drives.TryGetValue(root, out var d) ? d.Copies + copies : copies);
        }
        Add(pieces, 1);
        Add(destination, 2);
        (string, bool)? note = null;
        foreach (var (root, (path, copies)) in drives)
        {
            if (free(path) is not { } room) continue;
            long most = (long)((picture + sound) * copies), usual = (long)((picture * UsualShare + sound) * copies);
            var drive = root.TrimEnd('\\');
            if (room < usual + Kept)
                return (T($"This video needs about {Size(usual + Kept)} free on {drive} while it is made, and {Size(room)} is free. Free some space, or save it on another drive, and try again."), true);
            if (room < most + Kept)
                note ??= (T($"This video may need up to {Size(most)} on {drive} while it is made, and {Size(room)} is free. If the space runs low, the render stops cleanly and carries on from there next time."), false);
        }
        return note;
    }

    /// <summary>Why a running render must stop: one of the drives it writes to is almost full. Null while there is room.</summary>
    public static string? Low(IEnumerable<string?> places, Func<string, long?> free)
    {
        foreach (var place in places)
            if (place is not null && free(place) is { } room && room < Least)
                return T($"The disk {(Drive(place) ?? place).TrimEnd('\\')} is almost full ({Size(room)} free), so the render stopped.");
        return null;
    }

    /// <summary>"640 MB" or "1.8 GB".</summary>
    public static string Size(long bytes) => bytes >= 1L << 30
        ? T($"{bytes / (double)(1L << 30):0.#} GB")
        : T($"{Math.Max(1, (long)Math.Round(bytes / (double)(1L << 20)))} MB");
}

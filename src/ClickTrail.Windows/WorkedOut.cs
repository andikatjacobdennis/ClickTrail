using System.Security.Cryptography;
using System.Text;

namespace ClickTrail.Windows;

/// <summary>
/// What was worked out from a picture or a clip (a cut-out, how a camera moves), kept in files beside the pieces of video, so
/// that it is worked out once. A file is known by what it was worked out from, so nothing old is ever taken for new.
/// </summary>
internal static class WorkedOut
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);
    /// <summary>The most all of it may take up.</summary>
    private const long Limit = 1L << 30;
    /// <summary>So many bytes at the end of a file say whether the rest is as it was written: after a power cut it can have its full length, and nothing in it.</summary>
    private const int Seal = 8;
    private static readonly object Gate = new();
    private static bool _tidied;

    private static string? Folder => RenderCache.DefaultFolder is { Length: > 0 } f ? Path.Combine(f, "worked-out") : null;

    private static string PathOf(string folder, string key) => Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..40] + ".bin");

    private static readonly Dictionary<string, (long Size, long Time, string Stamp)> Stamps = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Files larger than this are known by their size, their time and three pieces of them.</summary>
    private const long Large = 48L << 20;

    /// <summary>The fingerprint of what is in a file; null when it cannot be read.</summary>
    public static string? Stamp(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            string whole = file.FullName;
            long size = file.Length, time = file.LastWriteTimeUtc.Ticks;
            lock (Stamps) if (Stamps.TryGetValue(whole, out var k) && k.Size == size && k.Time == time) return k.Stamp;
            using var stream = new FileStream(whole, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
            string made;
            if (size <= Large) made = Convert.ToHexString(SHA256.HashData(stream))[..20];
            else
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                hash.AppendData(BitConverter.GetBytes(size));
                hash.AppendData(BitConverter.GetBytes(time));
                var piece = new byte[1 << 20];
                foreach (long at in new[] { 0, size / 2, size - piece.Length })
                {
                    stream.Position = at;
                    stream.ReadExactly(piece);
                    hash.AppendData(piece);
                }
                made = Convert.ToHexString(hash.GetHashAndReset())[..20];
            }
            lock (Stamps) { if (Stamps.Count > 2000) Stamps.Clear(); Stamps[whole] = (size, time, made); }
            return made;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>The file in which something is kept, for tests; it need not be there.</summary>
    internal static string? FileOf(string key) => Folder is { } folder ? PathOf(folder, key) : null;

    /// <summary>What was kept under a name; null when there is nothing, or when it was damaged.</summary>
    public static byte[]? Find(string key)
    {
        if (Folder is not { } folder) return null;
        var path = PathOf(folder, key);
        try
        {
            if (!File.Exists(path)) return null;
            var data = File.ReadAllBytes(path);
            if (data.Length < Seal || !SealOf(data.AsSpan(..^Seal)).SequenceEqual(data[^Seal..])) return null;
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return data[..^Seal];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static byte[] SealOf(ReadOnlySpan<byte> data) => SHA256.HashData(data)[..Seal];

    /// <summary>Keeps something; when it cannot be kept, it is worked out again another time.</summary>
    public static void Keep(string key, byte[] data)
    {
        if (Folder is not { } folder) return;
        try
        {
            Directory.CreateDirectory(folder);
            var part = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(data);
                file.Write(SealOf(data));
            }
            File.Move(part, PathOf(folder, key), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        lock (Gate)
        {
            if (_tidied) return;
            _tidied = true;
        }
        Tidy(folder, Limit);
    }

    /// <summary>What was not used for a month goes, then the longest unused while all of it is too much.</summary>
    internal static void Tidy(string folder, long limit)
    {
        try
        {
            var now = DateTime.UtcNow;
            var kept = new List<FileInfo>();
            foreach (var f in new DirectoryInfo(folder).EnumerateFiles())
            {
                var idle = now - f.LastWriteTimeUtc;
                if (f.Extension == ".tmp" && idle > TimeSpan.FromDays(1) || f.Extension == ".bin" && idle > KeepFor) f.Delete();
                else if (f.Extension == ".bin") kept.Add(f);
            }
            long total = kept.Sum(f => f.Length);
            foreach (var f in kept.OrderBy(f => f.LastWriteTimeUtc))
            {
                if (total <= limit) break;
                total -= f.Length;
                f.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

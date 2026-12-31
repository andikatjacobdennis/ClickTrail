using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>A version of a composition kept earlier: its number (1 = the oldest kept), when it was kept and its file.</summary>
public sealed record KeptVersion(int Number, DateTime When, string File);

/// <summary>
/// Versions of a composition, kept each time it is checked or rendered after a change, in ClickTrail's own folder: to
/// compare two of them, or to go back to one. Only on this computer.
/// </summary>
public sealed class VersionHistory(string folder)
{
    /// <summary>The most versions kept of one composition; the oldest go first.</summary>
    public const int Most = 60;

    public static string DefaultFolder { get; set; } =
        Path.Combine(ClickTrail.Core.Storage.AppPaths.Root, "Versions");

    private const string Stamp = "yyyyMMdd'T'HHmmssfff'Z'";

    /// <summary>The folder for one composition's versions, named from its path.</summary>
    private string Place(string composition)
    {
        var full = Path.GetFullPath(composition).ToUpperInvariant();
        return Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..24].ToLowerInvariant());
    }

    /// <summary>
    /// Keeps the composition as it is now, unless it is the same as the version kept last. A failure (a full disk, say)
    /// is not an error: the work in hand goes on.
    /// </summary>
    public bool Keep(string composition, DateTime? now = null)
    {
        try
        {
            var text = File.ReadAllBytes(composition);
            var versions = Of(composition);
            if (versions.Count > 0 && File.ReadAllBytes(versions[^1].File).AsSpan().SequenceEqual(text)) return false;
            var place = Place(composition);
            Directory.CreateDirectory(place);
            var name = Path.Combine(place, "composition.txt");
            if (!File.Exists(name)) Storage.ResilientIO.WriteText(name, Path.GetFullPath(composition));
            var file = Path.Combine(place, (now ?? DateTime.UtcNow).ToString(Stamp, CultureInfo.InvariantCulture) + ".json");
            Storage.ResilientIO.WriteAtomic(file, s => s.Write(text));
            foreach (var old in versions.Take(Math.Max(0, versions.Count + 1 - Most))) File.Delete(old.File);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The versions kept of a composition, oldest first.</summary>
    public IReadOnlyList<KeptVersion> Of(string composition)
    {
        try
        {
            var place = Place(composition);
            if (!Directory.Exists(place)) return Array.Empty<KeptVersion>();
            return Directory.EnumerateFiles(place, "*.json")
                .Select(f => (File: f, When: DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), Stamp, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : (DateTime?)null))
                .Where(f => f.When is not null).OrderBy(f => f.When).Select((f, i) => new KeptVersion(i + 1, f.When!.Value, f.File)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Array.Empty<KeptVersion>(); }
    }

    /// <summary>The version asked for by its number; "last" is the newest one kept that differs from the file as it is now.</summary>
    public KeptVersion? Find(string composition, string version)
    {
        var all = Of(composition);
        if (int.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return all.FirstOrDefault(v => v.Number == n);
        if (!version.Equals("last", StringComparison.OrdinalIgnoreCase)) return null;
        var now = File.Exists(composition) ? File.ReadAllBytes(composition) : Array.Empty<byte>();
        return all.LastOrDefault(v => !File.ReadAllBytes(v.File).AsSpan().SequenceEqual(now));
    }
}

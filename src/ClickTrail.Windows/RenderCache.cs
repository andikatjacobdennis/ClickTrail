using System.Globalization;
using ClickTrail.Core.Storage;

namespace ClickTrail.Windows;

/// <summary>
/// Pieces of video already made, kept between renders under the fingerprint of their frames, so a render after a small
/// change draws only the pieces that changed, and one carrying on after a crash or a restart draws only what was not
/// finished. Beside them, a short record of each render's pieces (by everything the render was made from), so carrying
/// on needs no drawing at all for the pieces already made. A piece is written under a temporary name and renamed when
/// it is whole, so a crash never leaves half a piece to be used.
/// </summary>
internal sealed class RenderCache
{
    /// <summary>Where pieces are kept unless a writer is given another folder; tests point it at a folder of their own.</summary>
    internal static string? DefaultFolder { get => _chosen ? _own : Path.Combine(ClickTrail.Core.Storage.AppPaths.Local, "Cache", "Video"); set => (_own, _chosen) = (value, true); }
    private static string? _own;
    private static bool _chosen;

    /// <summary>The most the pieces may take up: the least recently used go first.</summary>
    internal long Limit { get; init; } = 8L << 30;

    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);
    private readonly string _folder, _records;

    public RenderCache(string folder)
    {
        _folder = folder;
        _records = Path.Combine(folder, "renders");
        Directory.CreateDirectory(_records);
    }

    private string PathOf(string key) => Path.Combine(_folder, key + ".mp4");

    /// <summary>The piece kept under <paramref name="key"/>, marked as just used; null when there is none.</summary>
    public string? Find(string key)
    {
        var path = PathOf(key);
        try
        {
            if (!File.Exists(path)) return null;
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A name to make a new piece under, in the same folder (so keeping it is only a rename).</summary>
    public string NewPiecePath() => Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".tmp");

    /// <summary>Keeps a finished piece under <paramref name="key"/>; when it cannot be kept, it is used where it is.</summary>
    public string Keep(string key, string piece)
    {
        var path = PathOf(key);
        try
        {
            ResilientIO.Run(() => File.Move(piece, path, overwrite: true));
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return piece; }
    }

    /// <summary>Removes a piece that could not be used (damaged, or coded differently).</summary>
    public void Drop(string piece)
    {
        try { File.Delete(piece); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The pieces a render made from exactly these things (<paramref name="render"/>) finished before: piece number to key.</summary>
    public Dictionary<int, string> Record(string render)
    {
        var made = new Dictionary<int, string>();
        foreach (var parts in Notes(render))
            if (int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int n) && parts[1].Length == 64) made[n] = parts[1];
        return made;
    }

    /// <summary>Notes that piece <paramref name="number"/> of render <paramref name="render"/> is made and kept under <paramref name="key"/>.</summary>
    public void Note(string render, int number, string key) => Add(render, number.ToString(CultureInfo.InvariantCulture) + " " + key);

    /// <summary>What was found when a piece was tried at another quality (<paramref name="trial"/>): its bytes, and whether it could be joined to the others. Null when it was not.</summary>
    public (long Bytes, bool Joins)? Tried(string trial)
    {
        foreach (var parts in Notes(trial))
            if (long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long bytes)) return (bytes, parts[1] == "joins");
        return null;
    }

    /// <summary>Notes what a trial came to.</summary>
    public void NoteTrial(string trial, long bytes, bool joins) => Add(trial, bytes.ToString(CultureInfo.InvariantCulture) + (joins ? " joins" : " alone"));

    /// <summary>The notes of a record, each of two words; it is marked as just used.</summary>
    private List<string[]> Notes(string record)
    {
        try
        {
            var file = Path.Combine(_records, record + ".txt");
            if (!File.Exists(file)) return new();
            string[] lines;
            lock (Writing) lines = File.ReadAllLines(file);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
            return lines.Select(line => line.Split(' ')).Where(parts => parts.Length == 2).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }

    private void Add(string record, string note)
    {
        var file = Path.Combine(_records, record + ".txt");
        var line = note + "\n";
        // Pieces are coded side by side and note themselves when done: one at a time, or two finishing together would
        // find the file in use and one note would be lost. Another program (a virus scanner, say) may hold the file
        // for a moment too, so a busy file is tried again a few times.
        lock (Writing)
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.AppendAllText(file, line);
                    return;
                }
                catch (IOException) when (attempt < 4) { Thread.Sleep(10 << attempt); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
            }
    }

    /// <summary>Held while a record is written to, by every render in this program.</summary>
    private static readonly object Writing = new();

    /// <summary>
    /// Removes what is no longer needed: pieces and records unused for 30 days, half-written pieces left by a crash,
    /// then the least recently used pieces while they take up more than <see cref="Limit"/>. Nothing used in the last
    /// hour is removed, so a render running at the same time keeps its pieces.
    /// </summary>
    public void Tidy()
    {
        try
        {
            var now = DateTime.UtcNow;
            var pieces = new List<FileInfo>();
            foreach (var f in new DirectoryInfo(_folder).EnumerateFiles())
            {
                var idle = now - f.LastWriteTimeUtc;
                if (f.Extension == ".tmp" && idle > TimeSpan.FromDays(1) || f.Extension == ".mp4" && idle > KeepFor) TryDelete(f);
                else if (f.Extension == ".mp4") pieces.Add(f);
            }
            foreach (var f in new DirectoryInfo(_records).EnumerateFiles("*.txt"))
                if (now - f.LastWriteTimeUtc > KeepFor) TryDelete(f);
            long total = pieces.Sum(f => f.Length);
            foreach (var f in pieces.OrderBy(f => f.LastWriteTimeUtc))
            {
                if (total <= Limit) break;
                if (now - f.LastWriteTimeUtc < TimeSpan.FromHours(1)) break;
                total -= f.Length;
                TryDelete(f);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDelete(FileInfo f)
    {
        try { f.Delete(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

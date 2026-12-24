using System.IO;
using System.Security.Cryptography;
using ClickTrail.Core.Text;

namespace ClickTrail.Presentation.Services;

/// <summary>
/// Screenshots that are open in another program. The program gets a copy; when it saves the copy, <see cref="Saved"/> is
/// raised (on any thread) and the review takes the picture back.
/// </summary>
public sealed class OutsideImages : IDisposable
{
    /// <summary>A program may write a file in several goes: a saved copy counts once nothing was written for this long.</summary>
    public TimeSpan Quiet { get; init; } = TimeSpan.FromMilliseconds(500);

    private sealed class Copy
    {
        public required Guid Recording;
        public required string Screenshot, Path;
        public required byte[] Known;
        public required FileSystemWatcher Watcher;
        public required Timer Timer;
    }

    private readonly object _gate = new();
    private readonly List<Copy> _open = new();

    /// <summary>A copy was saved by the other program: the recording and the screenshot's name in it.</summary>
    public event Action<Guid, string>? Saved;

    /// <summary>
    /// Makes the copy for another program (or gives the one it already has) and watches it.
    /// </summary>
    /// <param name="source">The screenshot's file.</param>
    /// <param name="folder">Where the recording is kept: the copy goes with it when the recording is deleted.</param>
    /// <param name="name">What the file is called in the other program's title bar, such as "Step 3".</param>
    public string Begin(Guid recording, string screenshot, string source, string? folder, string name)
    {
        lock (_gate)
            if (Find(recording, screenshot) is { } already && File.Exists(already.Path)) return already.Path;
        End(recording, screenshot);
        var place = Path.Combine(folder ?? Path.GetTempPath(), folder is null ? "ClickTrail-pictures-" + recording.ToString("N") : "outside");
        Directory.CreateDirectory(place);
        string stem = Export.ExportNaming.SafeName(UntrustedText.SingleLine(name, 60) ?? "Screenshot"), path = Path.Combine(place, stem + ".png");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(place, $"{stem} ({n}).png");
        File.Copy(source, path);
        var watcher = new FileSystemWatcher(place) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime };
        Copy? copy = null;
        var timer = new Timer(_ => { if (copy is not null) Look(copy, retry: true); });
        copy = new Copy { Recording = recording, Screenshot = screenshot, Path = path, Known = Fingerprint(path) ?? Array.Empty<byte>(), Watcher = watcher, Timer = timer };
        // Some programs write a new file and give it the old one's name, so every kind of change counts.
        void Touched(string? file)
        {
            if (!string.Equals(file, path, StringComparison.OrdinalIgnoreCase)) return;
            lock (_gate) if (_open.Contains(copy)) timer.Change(Quiet, Timeout.InfiniteTimeSpan);
        }
        watcher.Changed += (_, e) => Touched(e.FullPath);
        watcher.Created += (_, e) => Touched(e.FullPath);
        watcher.Renamed += (_, e) => Touched(e.FullPath);
        lock (_gate) _open.Add(copy);
        watcher.EnableRaisingEvents = true;
        return path;
    }

    public bool IsOpen(Guid recording, string? screenshot)
    {
        lock (_gate) return screenshot is not null && Find(recording, screenshot) is not null;
    }

    /// <summary>The file another program works on; null when the screenshot is not open outside.</summary>
    public string? PathOf(Guid recording, string screenshot)
    {
        lock (_gate) return Find(recording, screenshot)?.Path;
    }

    /// <summary>
    /// Stops watching a screenshot, or all of a recording, and deletes the copies. A copy that the other program still
    /// holds goes with the recording.
    /// </summary>
    public void End(Guid recording, string? screenshot = null)
    {
        List<Copy> gone;
        lock (_gate)
        {
            gone = _open.Where(c => c.Recording == recording && (screenshot is null || Same(c.Screenshot, screenshot))).ToList();
            foreach (var c in gone) _open.Remove(c);
        }
        foreach (var c in gone)
        {
            c.Watcher.Dispose();
            c.Timer.Dispose();
            try
            {
                File.Delete(c.Path);
                Directory.Delete(Path.GetDirectoryName(c.Path)!); // only when it is empty
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Looks at every copy now, for when a change was not heard of.</summary>
    public void Look()
    {
        List<Copy> all;
        lock (_gate) all = _open.ToList();
        foreach (var c in all) Look(c, retry: false);
    }

    private void Look(Copy copy, bool retry)
    {
        var now = Fingerprint(copy.Path);
        lock (_gate)
        {
            if (!_open.Contains(copy)) return;
            if (now is null)
            {
                // Still being written: once more in a while. A file that is gone stays gone until it is written again.
                if (retry && File.Exists(copy.Path)) copy.Timer.Change(Quiet, Timeout.InfiniteTimeSpan);
                return;
            }
            if (now.AsSpan().SequenceEqual(copy.Known)) return;
            copy.Known = now;
        }
        Saved?.Invoke(copy.Recording, copy.Screenshot);
    }

    private Copy? Find(Guid recording, string screenshot) => _open.Find(c => c.Recording == recording && Same(c.Screenshot, screenshot));
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static byte[]? Fingerprint(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return file.Length == 0 ? null : SHA256.HashData(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose()
    {
        List<Guid> all;
        lock (_gate) all = _open.Select(c => c.Recording).Distinct().ToList();
        foreach (var id in all) End(id);
    }
}

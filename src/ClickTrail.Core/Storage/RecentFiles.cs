using System.Text.Json;

namespace ClickTrail.Core.Storage;

/// <summary>
/// The most recently saved or opened files (newest first, at most <see cref="Capacity"/>), kept in
/// <c>%LOCALAPPDATA%\ClickTrail\recent.json</c>. Reading never fails: a damaged file simply starts an empty list.
/// </summary>
public sealed class RecentFiles
{
    public const int Capacity = 10;
    private readonly string _path;
    private readonly object _gate = new();
    private List<string> _items;

    public RecentFiles() : this(Path.Combine(AppPaths.Root, "recent.json")) { }

    public RecentFiles(string path)
    {
        _path = path;
        _items = Load(path);
    }

    public IReadOnlyList<string> Items { get { lock (_gate) return _items.ToList(); } }

    public event EventHandler? Changed;

    public void Add(string file)
    {
        var full = Path.GetFullPath(file);
        lock (_gate)
        {
            _items.RemoveAll(i => string.Equals(i, full, StringComparison.OrdinalIgnoreCase));
            _items.Insert(0, full);
            if (_items.Count > Capacity) _items.RemoveRange(Capacity, _items.Count - Capacity);
            Persist();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Remove(string file)
    {
        lock (_gate)
        {
            if (_items.RemoveAll(i => string.Equals(i, file, StringComparison.OrdinalIgnoreCase)) == 0) return;
            Persist();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(_items);
            ResilientIO.WriteAtomic(_path, s => s.Write(bytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The list is a convenience; failing to store it must never affect saving or opening.
        }
    }

    private static List<string> Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new List<string>();
            var items = JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(path)) ?? new List<string>();
            return items.Where(i => !string.IsNullOrWhiteSpace(i) && Path.IsPathFullyQualified(i)).Distinct(StringComparer.OrdinalIgnoreCase).Take(Capacity).ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new List<string>();
        }
    }
}

using System.Windows.Media.Imaging;

namespace ClickTrail.Presentation.Services;

/// <summary>
/// Bounded, least-recently-used cache of decoded review images, shared by all steps. Memory stays flat however many
/// steps a recording has: only the most recently viewed <see cref="Capacity"/> images are kept (about 3.7 MB each at
/// 1280 px), and images still on screen stay alive through the WPF bindings that show them. Entries are keyed by path
/// and last-write time, so a redacted (replaced) file is decoded again automatically.
/// </summary>
public sealed class ThumbnailCache
{
    public const int DefaultCapacity = 24;

    public static ThumbnailCache Shared { get; } = new(DefaultCapacity);

    private readonly int _capacity;
    private readonly Dictionary<(string Path, DateTime Written), LinkedListNode<Entry>> _map = new();
    private readonly LinkedList<Entry> _lru = new();
    private readonly object _gate = new();

    private sealed record Entry((string Path, DateTime Written) Key, BitmapSource Image);

    public ThumbnailCache(int capacity) => _capacity = Math.Max(1, capacity);

    public int Capacity => _capacity;
    public int Count { get { lock (_gate) return _map.Count; } }

    /// <summary>Returns the cached image or decodes it with <paramref name="load"/>; null when the file is missing or unreadable.</summary>
    public BitmapSource? Get(string? path, Func<string, BitmapSource?> load)
    {
        if (path is null || !File.Exists(path)) return null;
        DateTime written;
        try { written = File.GetLastWriteTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        var key = (path, written);
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var hit))
            {
                _lru.Remove(hit);
                _lru.AddFirst(hit);
                return hit.Value.Image;
            }
        }
        var image = load(path); // decoded outside the lock
        if (image is null) return null;
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var raced)) return raced.Value.Image;
            var node = _lru.AddFirst(new Entry(key, image));
            _map[key] = node;
            while (_map.Count > _capacity)
            {
                var last = _lru.Last!;
                _lru.RemoveLast();
                _map.Remove(last.Value.Key);
            }
        }
        return image;
    }

    /// <summary>Drops every cached image (for example when the review closes or memory is low).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _lru.Clear();
        }
    }
}

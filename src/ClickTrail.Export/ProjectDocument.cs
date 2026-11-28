using System.IO.Compression;
using ClickTrail.Core.Model;

namespace ClickTrail.Export;

/// <summary>An open project file: the cleaned recording and its screenshots, read on demand.</summary>
public sealed class ProjectDocument : IDisposable
{
    private readonly ZipArchive _zip;
    private readonly IReadOnlyDictionary<int, string> _images;
    private readonly object _gate = new();

    internal ProjectDocument(ZipArchive zip, RecordingSession session, IReadOnlyDictionary<int, string> images)
    {
        _zip = zip;
        Session = session;
        _images = images;
    }

    public RecordingSession Session { get; }

    public bool HasScreenshot(int stepNumber) => _images.ContainsKey(stepNumber);

    /// <summary>The PNG bytes of a step's screenshot, or null when the step has none.</summary>
    public byte[]? ReadScreenshot(int stepNumber)
    {
        if (!_images.TryGetValue(stepNumber, out var name)) return null;
        lock (_gate)
        {
            var entry = _zip.GetEntry(name);
            if (entry is null) return null;
            using var source = entry.Open();
            using var buffer = new MemoryStream();
            ProjectFile.CopyBounded(source, buffer, ProjectFile.MaxImageBytes);
            return buffer.ToArray();
        }
    }

    public void Dispose() => _zip.Dispose();
}

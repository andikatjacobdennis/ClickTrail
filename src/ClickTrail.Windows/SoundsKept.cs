using System.IO;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// What a video keeps of its sound until its files are written: each sound track coded once, before the pictures are
/// drawn, in a file of its own, and the parts of the sound that were asked for. So while the pictures of a long video
/// are drawn, its sound takes no memory. All of it goes when this is let go.
/// </summary>
internal sealed class SoundsKept : IDisposable
{
    private readonly List<string> _files = new();
    private readonly List<IDisposable> _rooms = new();

    /// <summary>The bit rate a track with this many channels is coded at, when the file must not become larger than asked; null for the usual one.</summary>
    public Func<int, uint>? Rate { get; set; }

    /// <summary>Codes a sound track as AAC and gives the file it is in (an .m4a).</summary>
    /// <param name="coded">Told how many seconds of it are coded.</param>
    public string Code(SoundSamples sound, int channels, CancellationToken ct, Action<double>? coded = null)
    {
        var file = Path.Combine(Path.GetTempPath(), "ClickTrail-sound-" + Guid.NewGuid().ToString("N") + ".m4a");
        _files.Add(file);
        using var fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        VideoWriter.EncodeSoundAsync(fs, sound, channels, ct, coded, Rate?.Invoke(channels)).GetAwaiter().GetResult();
        return file;
    }

    /// <summary>Keeps something until the end.</summary>
    public T Keep<T>(T room) where T : IDisposable
    {
        _rooms.Add(room);
        return room;
    }

    /// <summary>Lets something go that is not needed until the end.</summary>
    public void LetGo(IDisposable room)
    {
        _rooms.Remove(room);
        room.Dispose();
    }

    public void Dispose()
    {
        foreach (var room in _rooms) room.Dispose();
        _rooms.Clear();
        foreach (var file in _files)
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        _files.Clear();
    }
}

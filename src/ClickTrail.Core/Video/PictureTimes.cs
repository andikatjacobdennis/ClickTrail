using System.Globalization;
using System.Text;
using ClickTrail.Core.Storage;

namespace ClickTrail.Core.Video;

/// <summary>
/// When the pictures of a video are seen that is still being recorded. Not every moment gets a picture: a busy computer takes fewer,
/// and one that slept took none. An encoder is no help there: a file in fragments does not keep how long a picture is seen, and on some
/// computers each gap is filled with the picture after it, which is then seen too early. So an encoder gets the pictures one right after
/// another, and when one came later than that, it is written down beside the video before it goes in. Whatever ends the recording, they
/// get their true times when it is finished (see <see cref="Mp4Pieces.Finish(string, PictureTimes)"/>), and this file goes.
/// </summary>
public sealed class PictureTimes : IDisposable
{
    private readonly List<(int Picture, long Time)> _all = new();
    /// <summary>Where it is written down; null when it is not, or no more.</summary>
    private string? _path;
    private FileStream? _file;

    private PictureTimes() { }

    /// <summary>For a video that is going to be recorded.</summary>
    public PictureTimes(string video)
    {
        Forget(video);   // one that had the same name
        _path = PathOf(video);
    }

    /// <summary>What was written down beside a video. A line counts when it is whole and goes on from the one before: after a power cut the last ones can be damaged.</summary>
    public static PictureTimes Of(string video)
    {
        var times = new PictureTimes();
        string text;
        try
        {
            using var file = new FileStream(PathOf(video), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file, Encoding.ASCII);
            text = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return times; }
        var (picture, time) = (0, 0L);
        foreach (var line in text.Split('\n').SkipLast(1))
        {
            int gap = line.IndexOf(' ', StringComparison.Ordinal);
            if (gap < 0 || !int.TryParse(line.AsSpan(0, gap), NumberStyles.None, CultureInfo.InvariantCulture, out int p) || !long.TryParse(line.AsSpan(gap + 1), NumberStyles.None, CultureInfo.InvariantCulture, out long t)) continue;
            if (p <= picture || t <= time) continue;
            times._all.Add((picture, time) = (p, t));
        }
        return times;
    }

    public static string PathOf(string video) => video + ".times";

    /// <summary>It is of no more use: the video is finished, or gone.</summary>
    public static void Forget(string video) => ResilientIO.TryDelete(PathOf(video));

    /// <summary>The pictures that did not come right after the one before them: their numbers, from 0, and when each came, in units of 100 nanoseconds.</summary>
    public IReadOnlyList<(int Picture, long Time)> All { get { lock (_all) return _all.ToArray(); } }

    /// <summary>A picture is seen from this moment on, and the one before it until then.</summary>
    public void Add(int picture, TimeSpan time)
    {
        lock (_all)
        {
            _all.Add((picture, time.Ticks));
            if (_path is null) return;
            try
            {
                // Without a buffer: what is written is there for whoever finishes the video when the program ends a moment later.
                _file ??= new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete, 1);
                _file.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{picture} {time.Ticks}\n")));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dispose(); }   // a video that is ended as it should be does not need it
        }
    }

    public void Dispose()
    {
        lock (_all)
        {
            try { _file?.Dispose(); } catch (IOException) { }
            (_file, _path) = (null, null);
        }
    }
}

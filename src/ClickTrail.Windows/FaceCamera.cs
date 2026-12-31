using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// Follows the face before a camera. A thread beside the camera always takes its newest picture and says what the face does in it
/// (see <see cref="LiveFace"/>); pictures that come meanwhile are left out, so that what it says is never old. All of it is worked
/// out on this computer, and no picture is kept but those of the film that is asked for.
/// </summary>
public sealed class FaceCamera : IFaceCamera
{
    private readonly ILiveCamera _camera;
    private readonly AutoResetEvent _there = new(false);
    private readonly Thread _watch;
    private CameraPicture? _next;
    private volatile Action<FaceSight>? _seen;
    private volatile bool _anew, _over;

    public FaceCamera(ILiveCamera? camera = null)
    {
        _camera = camera ?? new CameraRecorder();
        _watch = new Thread(Watch) { IsBackground = true, Name = "ClickTrail face camera" };
        _watch.Start();
    }

    public Task<IReadOnlyList<string>> CamerasAsync() => _camera.CamerasAsync();

    public Task<string> OpenAsync(string? name, Action<FaceSight> seen, Action<Exception> failed)
    {
        (_anew, _seen) = (true, seen);
        return _camera.OpenAsync(name, VideoResolution.Find("HD"), Take, failed);
    }

    public void StartOver() => _anew = true;
    public void Film(string path, TrackClock clock) => _camera.Film(path, clock);
    public Task<(double Start, double Seconds)?> CutAsync(double seconds) => _camera.CutAsync(seconds);

    public Task CloseAsync()
    {
        _seen = null;
        return _camera.CloseAsync();
    }

    public void Dispose()
    {
        if (_over) return;
        (_over, _seen) = (true, null);
        _there.Set();
        _watch.Join(5000);
        (_camera as IDisposable)?.Dispose();
    }

    // ------------------------------------------------------------------ picture by picture

    private void Take(CameraPicture picture)
    {
        Interlocked.Exchange(ref _next, picture);
        try { _there.Set(); } catch (ObjectDisposedException) { /* the last picture of a camera that is closed now */ }
    }

    private void Watch()
    {
        var face = new LiveFace();
        while (true)
        {
            _there.WaitOne();
            if (_over) { _there.Dispose(); return; }
            if (Interlocked.Exchange(ref _next, null) is not { } picture) continue;
            if (_anew) (_anew, face) = (false, new LiveFace());
            FaceSight sight;
            try
            {
                var (light, w, h) = Lights(picture, face.Wide);
                var move = face.Next(light, w, h, TrackClock.Seconds(picture.At));
                // A head is about two and a half times as wide as its eyes are apart, and its middle lies a little below them.
                sight = new(move, face.State, picture, face.Head is { } head ? (head.X / w, (head.Y + 0.35 * head.Size) / h, 2.5 * head.Size / w, 3.3 * head.Size / h) : null);
            }
            // Whatever cannot be worked out from a picture, the next one may do: a character that stands still for a moment is no reason to end the program.
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                (sight, face) = (new(FaceMove.None, LiveFaceState.Looking, picture, null), new LiveFace());
            }
            _seen?.Invoke(sight);
        }
    }

    /// <summary>How light a picture is, at most so many dots wide: each dot is the middle of all that lies in it.</summary>
    internal static (float[] Light, int Width, int Height) Lights(CameraPicture p, int wide)
    {
        if (p.Width <= wide)
        {
            var all = new float[p.Width * p.Height];
            for (int i = 0; i < all.Length; i++) all[i] = p.Pixels[i];
            return (all, p.Width, p.Height);
        }
        int high = Math.Max(1, (int)Math.Round(p.Height * (double)wide / p.Width));
        double across = p.Width / (double)wide, down = p.Height / (double)high;
        // For each dot: the first and the last column that lie in it, and how much of these two.
        var columns = new (int First, int Last, float Begin, float End)[wide];
        for (int x = 0; x < wide; x++)
        {
            double a = x * across, b = Math.Min(p.Width, a + across);
            int first = (int)a, last = Math.Max(first, (int)Math.Ceiling(b - 1e-9) - 1);
            columns[x] = last == first ? (first, last, (float)(b - a), 0) : (first, last, (float)(first + 1 - a), (float)(b - last));
        }
        var light = new float[wide * high];
        var row = new float[wide];
        for (int y = 0; y < p.Height; y++)
        {
            int from = y * p.Width;
            for (int x = 0; x < wide; x++)
            {
                var (first, last, begin, end) = columns[x];
                float sum = p.Pixels[from + first] * begin;
                for (int c = first + 1; c < last; c++) sum += p.Pixels[from + c];
                row[x] = last > first ? sum + p.Pixels[from + last] * end : sum;
            }
            // The row lies in one line of the small picture, or on the edge of two.
            for (int to = (int)(y / down); to < high && to * down < y + 1; to++)
            {
                double share = Math.Min(y + 1, (to + 1) * down) - Math.Max(y, to * down);
                if (share <= 1e-9) continue;
                float k = (float)(share / (across * down));
                for (int x = 0, o = to * wide; x < wide; x++, o++) light[o] += row[x] * k;
            }
        }
        return (light, wide, high);
    }

    // ------------------------------------------------------------------ the film

    public Task<FilmedFace> ReadAsync(FaceFilm film, double length, CancellationToken ct = default) => Task.Run(() =>
    {
        using var clips = new ClipFrames();
        // The part that is read is the one the video's drawer asks for: what is found is kept, and is there for it at once.
        if (film.Clip is not { Length: > 0 } path || clips.Facts(path) is not { } facts || WorkedOut.Stamp(path) is not { } stamp
            || FaceTracker.Of(path, stamp, film, film.From, CompositionRenderer.FilmEnds(film, length, facts.Seconds), facts, ct) is not { } way)
            throw new IOException(T("The film cannot be read."));
        return new FilmedFace(way.Trouble, time => CompositionRenderer.FaceAt(film, way, time, length, facts.Seconds, facts.Rate));
    }, ct);
}

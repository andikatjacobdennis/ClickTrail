using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Storage;

namespace ClickTrail.Core.Video;

/// <summary>How the pointer looked: an arrow, a hand over a link, a beam over text, a cross, two or four heads for sizing and moving, waiting, or not there.</summary>
public enum PointerShape { Arrow, Hand, Beam, Cross, SizeWide, SizeTall, SizeFalling, SizeRising, Move, Wait, Busy, Forbidden, Help, Pen, Up, Hidden }

/// <summary>From this moment on the pointer looks like this.</summary>
public sealed record PointerLook(double At, PointerShape Shape);

/// <summary>A button was pressed: when and where, until when it was held, and what was there.</summary>
public sealed record PointerPress
{
    /// <summary>Seconds into the recording.</summary>
    public double At { get; init; }
    /// <summary>When the button was let go; null for a plain click.</summary>
    public double? Until { get; init; }
    /// <summary>"left", "right" or "middle".</summary>
    public string Button { get; init; } = "left";
    /// <summary>2 for a double-click.</summary>
    public int Times { get; init; } = 1;
    public double X { get; init; }
    public double Y { get; init; }
    /// <summary>What was pressed, in pixels of the recorded area: [x, y, width, height].</summary>
    public double[]? Bounds { get; init; }
    /// <summary>What was pressed, in words: "Save".</summary>
    public string? Name { get; init; }
}

/// <summary>Keys that were pressed together: "Ctrl+S".</summary>
public sealed record PointerKeys(double At, string Text);

/// <summary>
/// The pointer of a recorded screen, kept as numbers beside the video: where it went, how it looked, what was pressed. The
/// video is recorded without it, so that it can be drawn afterwards: larger, smoother, in another shape, or not at all.
/// Times are seconds of the video (pauses are cut out), places are pixels of the recorded area.
/// </summary>
public sealed class PointerTrack
{
    public const string SchemaId = "clicktrail.pointer.v1";
    /// <summary>Three hours of a pointer that never rests, 60 times a second.</summary>
    public const int MostPoints = 700_000;

    public string Schema { get; set; } = SchemaId;
    /// <summary>The size of the recorded area, in pixels.</summary>
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>[seconds, x, y], in order. Between two of them the pointer goes in a straight line; see <see cref="Add"/>.</summary>
    public List<double[]> Path { get; set; } = new();
    public List<PointerLook> Looks { get; set; } = new();
    public List<PointerPress> Presses { get; set; } = new();
    public List<PointerKeys> Keys { get; set; } = new();

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) }, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// The pointer is here now. Only a new place is kept. After a rest, the place where it rested is kept once more for the
    /// moment before, so that it does not seem to creep towards the new one all the while.
    /// </summary>
    public void Add(double seconds, double x, double y, double step = 1 / 60.0)
    {
        if (Path.Count >= MostPoints) return;
        if (Path.Count > 0)
        {
            var last = Path[^1];
            if (last[1] == x && last[2] == y || seconds <= last[0]) return;
            if (seconds - last[0] > step * 2.5) Path.Add(new[] { Math.Round(seconds - step, 3), last[1], last[2] });
        }
        Path.Add(new[] { Math.Round(seconds, 3), Math.Round(x, 1), Math.Round(y, 1) });
    }

    /// <summary>It looks like this from now on; the same look again is not kept.</summary>
    public void Look(double seconds, PointerShape shape)
    {
        if (Looks.Count == 0 || Looks[^1].Shape != shape) Looks.Add(new(Math.Round(seconds, 3), shape));
    }

    /// <summary>Where it is at a moment, as it was recorded; null when nothing is known.</summary>
    public (double X, double Y)? At(double seconds)
    {
        if (Path.Count == 0) return null;
        int low = 0, high = Path.Count - 1;
        if (seconds <= Path[0][0]) return (Path[0][1], Path[0][2]);
        if (seconds >= Path[high][0]) return (Path[high][1], Path[high][2]);
        while (high - low > 1) { int mid = (low + high) / 2; if (Path[mid][0] <= seconds) low = mid; else high = mid; }
        var (a, b) = (Path[low], Path[high]);
        double share = b[0] > a[0] ? (seconds - a[0]) / (b[0] - a[0]) : 1;
        return (a[1] + (b[1] - a[1]) * share, a[2] + (b[2] - a[2]) * share);
    }

    /// <summary>How it looks at a moment: an arrow unless something else is known.</summary>
    public PointerShape ShapeAt(double seconds)
    {
        var now = PointerShape.Arrow;
        foreach (var look in Looks) { if (look.At > seconds) break; now = look.Shape; }
        return now;
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Reads a track; what is missing, not a number or out of order is left out, so that nothing after it has to look.</summary>
    /// <exception cref="InvalidDataException">It is not a track.</exception>
    public static PointerTrack FromJson(string json)
    {
        PointerTrack? track;
        try { track = JsonSerializer.Deserialize<PointerTrack>(json, Json); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { throw new InvalidDataException("This is not the pointer of a recording: " + ex.Message, ex); }
        if (track is null || track.Schema != SchemaId) throw new InvalidDataException($"This is not the pointer of a recording: its \"schema\" has to be \"{SchemaId}\".");
        static bool Fine(double v) => double.IsFinite(v) && Math.Abs(v) < 1e7;
        track.Path = (track.Path ?? new()).Where(p => p is { Length: >= 3 } && Fine(p[0]) && Fine(p[1]) && Fine(p[2]) && p[0] >= 0).OrderBy(p => p[0]).Take(MostPoints).ToList();
        track.Looks = (track.Looks ?? new()).Where(l => l is not null && Fine(l.At)).OrderBy(l => l.At).ToList();
        track.Presses = (track.Presses ?? new()).Where(p => p is not null && Fine(p.At) && Fine(p.X) && Fine(p.Y)).Select(p => p with
        {
            Until = p.Until is { } u && Fine(u) && u > p.At ? u : null, Times = Math.Clamp(p.Times, 1, 3), Button = p.Button is "right" or "middle" ? p.Button : "left",
            Bounds = p.Bounds is { Length: 4 } b && b.All(Fine) && b[2] > 0 && b[3] > 0 ? b : null,
        }).OrderBy(p => p.At).ToList();
        track.Keys = (track.Keys ?? new()).Where(k => k is not null && Fine(k.At) && !string.IsNullOrWhiteSpace(k.Text)).OrderBy(k => k.At).ToList();
        (track.Width, track.Height) = (Math.Clamp(track.Width, 0, 32768), Math.Clamp(track.Height, 0, 32768));
        return track;
    }

    public static PointerTrack Load(string path) => FromJson(File.ReadAllText(path));
    public void Save(string path) => ResilientIO.WriteAtomic(path, s => s.Write(System.Text.Encoding.UTF8.GetBytes(ToJson())));
}

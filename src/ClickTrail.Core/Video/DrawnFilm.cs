using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>
/// Drawn by hand, one drawing after the other, each held for some of the video's pictures: the name of its file
/// ("splash.drawing.json", as the video editor saves it), or its drawings written out under "frames".
/// </summary>
[JsonConverter(typeof(DrawnFilmConverter))]
public sealed class DrawnFilm
{
    public const string SchemaId = "clicktrail.drawing.v1";
    /// <summary>How the file of a drawing ends.</summary>
    public const string Extension = ".drawing.json";
    public const int MostFrames = 3000, MostStrokes = 5000, UsualHold = 2;

    /// <summary>A drawing kept in a file of its own, as the video editor saves it.</summary>
    public string? File { get; set; }
    /// <summary>The paper it is drawn on: its width (1600). Lines are counted in it.</summary>
    public double Width { get; set; } = 1600;
    /// <summary>The paper's height (900).</summary>
    public double Height { get; set; } = 900;
    /// <summary>How many of the video's pictures each drawing stays for: 2 is usual in drawn films, 3 is calmer, 1 the smoothest.</summary>
    public int? Hold { get; set; }
    /// <summary>
    /// How many pictures a second the holds count, for a drawing that must run alike in every video. Without it they count
    /// the video's own (at 60 a second, every other one).
    /// </summary>
    public double? Fps { get; set; }
    /// <summary>The drawings, in their order.</summary>
    public List<DrawnFrame>? Frames { get; set; }

    /// <summary>The drawings as they are played: those of its file, or its own. Null when they cannot be read; <paramref name="wrong"/> says why.</summary>
    public DrawnReel? Open(out string? wrong)
    {
        wrong = null;
        if (File is not { Length: > 0 } file)
        {
            if (_reel is { } made && ReferenceEquals(made.Of, Frames) && made.Count == Frames?.Count) return made.Reel;
            var own = DrawnReel.Make(this, Hold, Fps, out wrong);
            _reel = own is null ? null : (own, Frames!, Frames!.Count);
            return own;
        }
        if (DrawnFiles.Open(file, out wrong) is not { } kept) return null;
        // What stands beside the file's name counts more than what the file says.
        return Hold is null && Fps is null ? kept.Open(out wrong) : DrawnReel.Make(kept, Hold ?? kept.Hold, Fps ?? kept.Fps, out wrong);
    }

    private (DrawnReel Reel, List<DrawnFrame> Of, int Count)? _reel;

    /// <summary>What is wrong with it, in words.</summary>
    public IEnumerable<string> Problems()
    {
        if (File is { Length: > 0 } && Frames is not null) { yield return "give a drawing its \"file\" or its \"frames\", not both"; yield break; }
        if (File is not { Length: > 0 } && Frames is not { Count: > 0 }) { yield return "a drawing needs \"frames\": its drawings, each with its \"strokes\" (or the name of its file)"; yield break; }
        if (Hold is < 1 or > 600) yield return "a drawing's \"hold\" must be 1 to 600: how many pictures each drawing stays for (2 is usual)";
        if (Fps is < 1 or > 60) yield return "a drawing's \"fps\" must be 1 to 60";
        if (File is { Length: > 0 } file)
        {
            if (DrawnFiles.Open(file, out var wrong) is not { } kept) { yield return wrong!; yield break; }
            foreach (var p in kept.Looked()) yield return $"{p} (in {Path.GetFileName(file)})";
        }
        else foreach (var p in Looked()) yield return p;
    }

    /// <summary>The first few things wrong with the drawings; a long film is looked through once.</summary>
    private IReadOnlyList<string> Looked() => _looked is { } l && ReferenceEquals(l.Of, Frames) ? l.Found : (_looked = (Own().Take(5).ToList(), Frames)).Value.Found;
    private (IReadOnlyList<string> Found, List<DrawnFrame>? Of)? _looked;

    /// <summary>What is wrong with the drawings themselves.</summary>
    private IEnumerable<string> Own()
    {
        if (Frames is not { Count: > 0 }) { yield return "a drawing needs \"frames\": its drawings, each with its \"strokes\""; yield break; }
        if (Width is < 16 or > 20000 || Height is < 16 or > 20000) yield return "a drawing's \"width\" and \"height\" (its paper) must be 16 to 20000";
        if (Frames.Count > MostFrames) { yield return $"a drawing can have up to {MostFrames} frames; this one has {Frames.Count}"; yield break; }
        for (int i = 0; i < Frames.Count; i++)
        {
            var f = Frames[i];
            string where = $"drawing {i + 1}";
            if (f.Hold is < 1 or > 600) yield return $"{where}: \"hold\" must be 1 to 600 pictures";
            if (f.Same is { } same)
            {
                if (same < 1 || same > i) yield return $"{where}: \"same\" is the number of an earlier drawing (1 to {i}), not {same}" + (i == 0 ? "; the first one has none before it" : "");
                if (f.Strokes is { Count: > 0 }) yield return $"{where} is the \"same\" as an earlier one, so it cannot have \"strokes\" of its own";
                continue;
            }
            if (f.Strokes?.Count > MostStrokes) { yield return $"{where} has {f.Strokes.Count} strokes; {MostStrokes} are the most"; continue; }
            for (int k = 0; k < (f.Strokes?.Count ?? 0); k++)
                if (f.Strokes![k].Problem() is { } wrong) yield return $"{where}, stroke {k + 1}: {wrong}";
        }
    }

    /// <summary>The same drawing once more, so that one can be changed and the other stays.</summary>
    public DrawnFilm Copy() => new()
    {
        File = File, Width = Width, Height = Height, Hold = Hold, Fps = Fps,
        Frames = Frames?.Select(f => new DrawnFrame { Hold = f.Hold, Same = f.Same, Note = f.Note, Strokes = f.Strokes?.Select(s => s with { }).ToList() }).ToList(),
    };

    /// <summary>The same number of drawings, holds, strokes and points, with lines that say nothing about the real ones: for a problem report.</summary>
    public DrawnFilm Masked()
    {
        var made = Copy();
        foreach (var f in made.Frames ?? new())
        {
            if (f.Note is not null) f.Note = "note";
            for (int k = 0; k < (f.Strokes?.Count ?? 0); k++) f.Strokes![k] = f.Strokes[k] with { Line = DrawnLines.Made(f.Strokes[k].Line) };
        }
        return made;
    }
}

/// <summary>One drawing of a film that is drawn by hand.</summary>
public sealed class DrawnFrame
{
    /// <summary>How many pictures this drawing stays for, when that is not the usual number: longer for a pause, 1 for something quick.</summary>
    public int? Hold { get; set; }
    /// <summary>An earlier drawing shown again, by its number (1 is the first): a blink or a walk needs no copies.</summary>
    public int? Same { get; set; }
    /// <summary>Its lines and patches of colour, the undermost first. Without any, the paper is empty.</summary>
    public List<DrawnStroke>? Strokes { get; set; }
    /// <summary>A note for whoever draws.</summary>
    public string? Note { get; set; }
}

/// <summary>One line drawn without lifting the pen, or a patch of colour.</summary>
public sealed record DrawnStroke
{
    public const double UsualWidth = 8;

    /// <summary>
    /// Where the pen goes on the paper: "120 45, 130 50, 142 61", joined by a smooth line; a third number says how hard it is
    /// pressed there (1 is usual, 2 twice as wide). Or the path of an SVG picture ("M 120 45 C … Z").
    /// </summary>
    public string Line { get; init; } = "";
    /// <summary>The line's colour; "none" for a patch without a line. The element's colour (or the text's) without one.</summary>
    public string? Color { get; init; }
    /// <summary>How wide the line is, on the paper (8).</summary>
    public double Width { get; init; } = UsualWidth;
    /// <summary>What is inside is filled with this colour; "text" for that of the element, or of the text.</summary>
    public string? Fill { get; init; }
    /// <summary>Its points are joined by straight lines.</summary>
    public bool Straight { get; init; }
    /// <summary>Its end is joined to its start.</summary>
    public bool Closed { get; init; }

    private IReadOnlyList<PenRun>? _ways;

    /// <summary>The ways of the pen; none when the line cannot be read.</summary>
    public IReadOnlyList<PenRun> Ways() => _ways ??= DrawnLines.Read(Line, Straight, Closed, out _) ?? Array.Empty<PenRun>();

    /// <summary>Only a patch of colour, without a line.</summary>
    [JsonIgnore] public bool IsPatch => Color == "none";

    internal string? Problem()
    {
        if (DrawnLines.Read(Line, true, Closed, out var wrong) is null) return wrong;
        if (Width is < 0 or > 1000 || !double.IsFinite(Width)) return "\"width\" must be 0 to 1000";
        if (Color is { } c && c is not ("none" or "text") && Colour.Parse(c) is null) return $"\"color\": \"{c}\" is not a colour like \"#F5C23D\"";
        if (Fill is { } f && f is not ("none" or "text") && Colour.Parse(f) is null) return $"\"fill\": \"{f}\" is not a colour like \"#F5C23D\"";
        return Color == "none" && Fill is null or "none" ? "it has neither a line nor a \"fill\"" : null;
    }

    // Its lines are worked out from the text: two strokes are the same when they are written the same.
    public bool Equals(DrawnStroke? o) => o is not null && Line == o.Line && Color == o.Color && Width.Equals(o.Width) && Fill == o.Fill && Straight == o.Straight && Closed == o.Closed;
    public override int GetHashCode() => HashCode.Combine(Line, Color, Width, Fill, Straight, Closed);

    // A copy with another line must not keep the ways of the old one.
    private DrawnStroke(DrawnStroke o) => (Line, Color, Width, Fill, Straight, Closed) = (o.Line, o.Color, o.Width, o.Fill, o.Straight, o.Closed);
    public DrawnStroke() { }
}

/// <summary>One drawing in its turn: what it shows, from which picture on, and for how many.</summary>
/// <param name="Frame">The drawing whose strokes are shown: its own, or the earlier one it is the same as.</param>
public sealed record DrawnTurn(DrawnFrame Frame, int From, int Hold);

/// <summary>A film of drawings as it is played.</summary>
public sealed class DrawnReel
{
    private readonly double? _fps;

    private DrawnReel(double width, double height, double? fps, IReadOnlyList<DrawnTurn> turns) => (Width, Height, _fps, Turns) = (width, height, fps, turns);

    public double Width { get; }
    public double Height { get; }
    public IReadOnlyList<DrawnTurn> Turns { get; }
    /// <summary>How many pictures all of them take.</summary>
    public int Pictures => Turns.Count == 0 ? 0 : Turns[^1].From + Turns[^1].Hold;

    internal static DrawnReel? Make(DrawnFilm film, int? hold, double? fps, out string? wrong)
    {
        wrong = null;
        if (film.Frames is not { Count: > 0 } frames) { wrong = "a drawing needs \"frames\""; return null; }
        var turns = new List<DrawnTurn>(frames.Count);
        int at = 0;
        for (int i = 0; i < frames.Count; i++)
        {
            int stays = Math.Clamp(frames[i].Hold ?? hold ?? DrawnFilm.UsualHold, 1, 600);
            // An earlier one that is itself the same as one before it was already followed to its strokes.
            turns.Add(new DrawnTurn(frames[i].Same is { } same && same >= 1 && same <= i ? turns[same - 1].Frame : frames[i], at, stays));
            at += stays;
        }
        return new DrawnReel(film.Width, film.Height, fps, turns);
    }

    /// <summary>How many pictures a second the holds count: the video's own, every other one when it has more than 30.</summary>
    public double Rate(double fps) => _fps ?? (fps > 30 ? fps / Math.Round(fps / 30) : Math.Max(1, fps));

    /// <summary>How long it takes to see every drawing once.</summary>
    public double Seconds(double fps) => Pictures / Rate(fps);

    /// <summary>How long a hand takes to draw the first drawing, line by line, when nothing says how long.</summary>
    public double DrawSeconds
    {
        get
        {
            var strokes = Turns.Count == 0 ? null : Turns[0].Frame.Strokes;
            double length = strokes?.Where(s => !s.IsPatch).Sum(s => s.Ways().Sum(w => DrawnLines.Length(w.Points, w.Closed))) ?? 0;
            return Math.Round(Math.Clamp(length / Math.Max(Width, Height) * 0.8 + 0.12 * (strokes?.Count ?? 0), 0.7, 8), 2);
        }
    }

    /// <summary>Which drawing (from 0) shows <paramref name="age"/> seconds after it began.</summary>
    /// <param name="fps">The video's pictures a second.</param>
    public int At(double age, double fps, ClipPlay? play = null)
    {
        double rate = Rate(fps);
        return Of((play ?? Once).At(age, Pictures / rate, rate).Picture);
    }

    private static readonly ClipPlay Once = new();

    /// <summary>The drawing that has the turn at a picture.</summary>
    public int Of(int picture)
    {
        int from = 0, to = Turns.Count - 1;
        while (from < to)
        {
            int middle = (from + to + 1) / 2;
            if (Turns[middle].From <= picture) from = middle; else to = middle - 1;
        }
        return from;
    }
}

/// <summary>Drawings in files of their own.</summary>
public static class DrawnFiles
{
    private static readonly Dictionary<string, (string Stamp, DrawnFilm? Film, string? Wrong)> Known = new(StringComparer.OrdinalIgnoreCase);
    private const long Largest = 200L * 1024 * 1024;

    /// <summary>The drawing in a file; read again only when the file changed. Null when it cannot be read; <paramref name="wrong"/> says why.</summary>
    public static DrawnFilm? Open(string path, out string? wrong)
    {
        if (SolidFiles.Stamp(path) is not { } stamp) { wrong = $"the drawing was not found: {path}"; return null; }
        lock (Known)
            if (Known.TryGetValue(path, out var kept) && kept.Stamp == stamp) { wrong = kept.Wrong; return kept.Film; }
        DrawnFilm? film = null;
        wrong = null;
        try
        {
            if (new FileInfo(path).Length > Largest) wrong = $"the drawing is too large to be read: {path}";
            else film = Read(Storage.ResilientIO.Run(() => File.ReadAllText(path)));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { wrong = $"the drawing could not be read: {path}: {ex.Message.TrimEnd('.')}"; }
        lock (Known)
        {
            if (Known.Count > 60) Known.Clear();
            Known[path] = (stamp, film, wrong);
        }
        return film;
    }

    /// <summary>A drawing from the text of its file. Throws <see cref="InvalidDataException"/> with a readable reason.</summary>
    public static DrawnFilm Read(string json)
    {
        try
        {
            if (JsonFault.Nodes(json, "it") is not JsonObject drawing || drawing["frames"] is not JsonArray) throw new InvalidDataException("it is not a drawing: it has no \"frames\"");
            if (drawing["schema"] is JsonValue v && v.TryGetValue<string>(out var schema) && schema != DrawnFilm.SchemaId)
                throw new InvalidDataException(schema.StartsWith("clicktrail.drawing.", StringComparison.Ordinal) ? "it was made by a newer ClickTrail" : $"it is not a drawing but \"{schema}\"");
            var film = drawing.Deserialize<DrawnFilm>(VideoComposition.Json) ?? throw new InvalidDataException("it is empty");
            if (film.File is not null) throw new InvalidDataException("a drawing's file holds its drawings, not the name of another file");
            return film;
        }
        catch (JsonException ex) { throw JsonFault.Of("it", ex, json, typeof(DrawnFilm)); }
        catch (InvalidOperationException ex) { throw new InvalidDataException("it has a value of the wrong kind: " + ex.Message, ex); }
    }

    /// <summary>The text of a drawing's file: a line for each stroke, so that it stays readable and small.</summary>
    public static string Write(DrawnFilm film)
    {
        static string N(double v) => Math.Round(v, 2).ToString(CultureInfo.InvariantCulture);
        static string T(string v) => JsonSerializer.Serialize(v, Plain);
        var text = new StringBuilder();
        text.Append("{\n  \"schema\": \"").Append(DrawnFilm.SchemaId).Append("\",\n  \"width\": ").Append(N(film.Width)).Append(", \"height\": ").Append(N(film.Height));
        text.Append(",\n  \"hold\": ").Append(film.Hold ?? DrawnFilm.UsualHold);
        if (film.Fps is { } fps) text.Append(", \"fps\": ").Append(N(fps));
        text.Append(",\n  \"frames\": [");
        var frames = film.Frames ?? new();
        for (int i = 0; i < frames.Count; i++)
        {
            var f = frames[i];
            var parts = new List<string>();
            if (f.Hold is { } hold) parts.Add("\"hold\": " + hold.ToString(CultureInfo.InvariantCulture));
            if (f.Same is { } same) parts.Add("\"same\": " + same.ToString(CultureInfo.InvariantCulture));
            if (f.Note is { Length: > 0 } note) parts.Add("\"note\": " + T(note));
            if (f.Strokes is { Count: > 0 } strokes)
                parts.Add("\"strokes\": [\n" + string.Join(",\n", strokes.Select(s => "      { \"line\": " + T(s.Line)
                    + (s.Color is { } c ? ", \"color\": " + T(c) : "") + (s.Width.Equals(DrawnStroke.UsualWidth) ? "" : ", \"width\": " + N(s.Width)) + (s.Fill is { } p ? ", \"fill\": " + T(p) : "")
                    + (s.Straight ? ", \"straight\": true" : "") + (s.Closed ? ", \"closed\": true" : "") + " }")) + "\n    ]");
            text.Append(i == 0 ? "\n" : ",\n").Append("    { ").Append(string.Join(", ", parts)).Append(parts.Count == 0 ? "}" : " }");
        }
        return text.Append(frames.Count == 0 ? "]\n}\n" : "\n  ]\n}\n").ToString();
    }

    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Save(string path, DrawnFilm film)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var beside = path + ".saving";
        File.WriteAllText(beside, Write(film), new UTF8Encoding(false));
        try { Storage.ResilientIO.Run(() => File.Move(beside, path, overwrite: true)); }
        catch { Storage.ResilientIO.TryDelete(beside); throw; }
    }
}

/// <summary>Reads a drawing written as the name of its file, or in full.</summary>
public sealed class DrawnFilmConverter : JsonConverter<DrawnFilm>
{
    public override DrawnFilm? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String) return new DrawnFilm { File = reader.GetString() };
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("A drawing is the name of its file (\"splash.drawing.json\") or { \"frames\": [ … ] }.");
        var made = new DrawnFilm();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString()?.ToLowerInvariant();
            reader.Read();
            switch (name)
            {
                case "file": made.File = reader.GetString(); break;
                case "width": made.Width = reader.GetDouble(); break;
                case "height": made.Height = reader.GetDouble(); break;
                case "hold": made.Hold = reader.TokenType == JsonTokenType.Null ? null : reader.GetInt32(); break;
                case "fps": made.Fps = reader.TokenType == JsonTokenType.Null ? null : reader.GetDouble(); break;
                case "frames": made.Frames = JsonSerializer.Deserialize<List<DrawnFrame>>(ref reader, options); break;
                default: reader.Skip(); break;
            }
        }
        // A gap in the list stays a drawing with nothing on it, so the numbers of the others stay right.
        for (int i = 0; i < (made.Frames?.Count ?? 0); i++)
        {
            made.Frames![i] ??= new DrawnFrame();
            made.Frames[i].Strokes?.RemoveAll(s => s is null);
        }
        return made;
    }

    public override void Write(Utf8JsonWriter writer, DrawnFilm value, JsonSerializerOptions options)
    {
        if (value is { File: { } file, Hold: null, Fps: null, Frames: null }) { writer.WriteStringValue(file); return; }
        writer.WriteStartObject();
        if (value.File is { } own) writer.WriteString("file", own);
        else { writer.WriteNumber("width", value.Width); writer.WriteNumber("height", value.Height); }
        if (value.Hold is { } hold) writer.WriteNumber("hold", hold);
        if (value.Fps is { } fps) writer.WriteNumber("fps", fps);
        if (value.Frames is { } frames) { writer.WritePropertyName("frames"); JsonSerializer.Serialize(writer, frames, options); }
        writer.WriteEndObject();
    }
}

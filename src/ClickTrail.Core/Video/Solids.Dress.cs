using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>A setting that is a word when that is enough ("brick"), or its settings in full ({ "pattern": "brick", "size": 0.4 }).</summary>
public abstract class WordOrSettingsConverter<T> : JsonConverter<T> where T : class, new()
{
    private static readonly PropertyInfo[] All = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.SetMethod is { IsPublic: true }).ToArray();
    private static JsonSerializerOptions? _from, _lists;

    /// <summary>What a word alone means.</summary>
    protected abstract T Of(string word);
    /// <summary>The word that says it all, or null when its settings have to be written.</summary>
    protected abstract string? Word(T value);
    /// <summary>What it is called in messages.</summary>
    protected abstract string Called { get; }

    private static JsonSerializerOptions Lists(JsonSerializerOptions options)
    {
        if (_lists is { } known && ReferenceEquals(_from, options)) return known;
        var made = new JsonSerializerOptions(options);
        made.Converters.Insert(0, new NumberListConverter());
        made.Converters.Insert(0, new OneOrMoreConverter());
        (_from, _lists) = (options, made);
        return made;
    }

    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String) return Of(reader.GetString() ?? "");
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException($"\"{Called}\" is a word, or its settings: {{ … }}.");
        var made = new T();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString() ?? "";
            reader.Read();
            if (name.StartsWith('_') || name.StartsWith('$') || name.StartsWith("//", StringComparison.Ordinal)) { reader.Skip(); continue; }
            var one = All.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new JsonException($"\"{Called}\" has no setting \"{name}\": it has {string.Join(", ", All.Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)))}.");
            one.SetValue(made, JsonSerializer.Deserialize(ref reader, one.PropertyType, Lists(options)));
        }
        return made;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        if (Word(value) is { } word) { writer.WriteStringValue(word); return; }
        writer.WriteStartObject();
        foreach (var p in All)
        {
            if (p.GetValue(value) is not { } v || v is false || v is System.Collections.ICollection { Count: 0 }) continue;
            writer.WritePropertyName(JsonNamingPolicy.CamelCase.ConvertName(p.Name));
            JsonSerializer.Serialize(writer, v, p.PropertyType, Lists(options));
        }
        writer.WriteEndObject();
    }
}

/// <summary>
/// What lies on a shape: a picture ("wall.png"), or a pattern worked out by the computer ("wood", "marble", "noise",
/// "stripes", "checks", "brick", "grid"). In full: { "file": "wall.png", "tile": 3, "bump": "wall-height.png" }.
/// </summary>
[JsonConverter(typeof(SolidTextureConverter))]
public sealed class SolidTexture
{
    /// <summary>A pattern worked out by the computer: wood, marble, noise, stripes, checks, brick or grid.</summary>
    public string? Pattern { get; set; }
    /// <summary>A picture (PNG or JPEG) that is wrapped round the shape.</summary>
    public string? File { get; set; }
    /// <summary>A grey picture of how high its surface is: light is high. It is seen in the light and shade.</summary>
    public string? Bump { get; set; }
    /// <summary>A picture of the ways its surface faces (a "normal map"), instead of a bump picture.</summary>
    public string? Normal { get; set; }
    /// <summary>How strong its heights are: 1 is the usual, 0 is flat, 3 the most. A pattern has heights too: joints, grooves, grain.</summary>
    public double? Strength { get; set; }
    /// <summary>How often it is repeated on each side of the shape: 3, or across and up: [4, 2]. Without it, once.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Tile { get; set; }
    /// <summary>How large one of them is (the picture, a brick, a stripe) in the scene's units, the same on every side; instead of "tile".</summary>
    public double? Size { get; set; }
    /// <summary>How far it is turned, in degrees.</summary>
    public double? Turn { get; set; }
    /// <summary>The two colours of a pattern, the main one first: a brick and its joints, a stripe and what is between.</summary>
    public List<string>? Colors { get; set; }
    /// <summary>How softly the colours of a pattern run into each other: 0 (sharp) to 1.</summary>
    public double? Soft { get; set; }
    /// <summary>Chooses another chance pattern.</summary>
    public int? Seed { get; set; }
}

public sealed class SolidTextureConverter : WordOrSettingsConverter<SolidTexture>
{
    protected override string Called => "texture";
    protected override SolidTexture Of(string word) => SolidPatterns.Names.Contains(word.Trim(), StringComparer.OrdinalIgnoreCase) || !word.Contains('.', StringComparison.Ordinal) ? new() { Pattern = word } : new() { File = word };
    protected override string? Word(SolidTexture v) =>
        v.Bump is null && v.Normal is null && v.Strength is null && v.Tile is null && v.Size is null && v.Turn is null && v.Colors is null && v.Soft is null && v.Seed is null && (v.File is null) != (v.Pattern is null) ? v.File ?? v.Pattern : null;
}

/// <summary>
/// What is all round the scene: its light comes from all sides of it, and shiny things mirror it. A room made by the computer
/// ("studio", "window", "evening"), or a wide picture of a room or the sky ("room.hdr", "sky.jpg").
/// </summary>
[JsonConverter(typeof(SolidAroundConverter))]
public sealed class SolidAround
{
    /// <summary>A room or sky made by the computer: studio, window or evening.</summary>
    public string? Room { get; set; }
    /// <summary>A wide picture of all that is round one place, twice as wide as it is high: HDR (Radiance), PNG or JPEG.</summary>
    public string? File { get; set; }
    /// <summary>How far it is turned round the scene, in degrees.</summary>
    public double? Turn { get; set; }
    /// <summary>How strong its light is; 1 is the usual.</summary>
    public double? Strength { get; set; }
}

public sealed class SolidAroundConverter : WordOrSettingsConverter<SolidAround>
{
    protected override string Called => "around";
    protected override SolidAround Of(string word) => word.Contains('.', StringComparison.Ordinal) ? new() { File = word } : new() { Room = word };
    protected override string? Word(SolidAround v) => v.Turn is null && v.Strength is null && (v.File is null) != (v.Room is null) ? v.File ?? v.Room : null;
}

/// <summary>A pattern that is worked out for each place of a surface.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Number">The number the shaders know it by.</param>
/// <param name="Through">It goes through the whole body (wood), so it needs no wrapping round.</param>
/// <param name="Size">How large one of it is, when nothing is said.</param>
/// <param name="Colors">Its usual two colours ("own": the shape's).</param>
/// <param name="Strength">How strong its heights are, when nothing is said.</param>
/// <param name="What">What it looks like.</param>
public sealed record SolidPattern(string Name, int Number, bool Through, double Size, (string A, string B) Colors, double Strength, string What);

public static class SolidPatterns
{
    public static readonly IReadOnlyList<SolidPattern> All = new SolidPattern[]
    {
        new("wood", 1, true, 0.2, ("#D8A668", "#9A6233"), 0.5, "rings and long grain, right through the shape"),
        new("marble", 2, true, 0.9, ("#F2EFE9", "#5F6672"), 0, "pale stone with dark veins, right through the shape"),
        new("noise", 3, true, 0.35, ("own", "#FFFFFF"), 0.6, "soft clouds of two colours"),
        new("stripes", 4, false, 0.3, ("own", "#FFFFFF"), 0, "stripes of two colours"),
        new("checks", 5, false, 0.5, ("#34435A", "#EEF1F5"), 0, "squares of two colours in turn"),
        new("brick", 6, false, 0.6, ("#B65C43", "#D9D3C8"), 1, "bricks with joints between them"),
        new("grid", 7, false, 0.4, ("own", "#FFFFFF"), 0.4, "thin lines both ways"),
    };

    public static readonly IReadOnlyList<string> Names = All.Select(p => p.Name).ToList();

    public static SolidPattern? Named(string? name) => All.FirstOrDefault(p => p.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>An object that is just being built up: it is there up to a height, and a bright line runs along that.</summary>
public readonly record struct SolidScan(double Level, double Wide, double Bright);

/// <summary>Everything about a part's surface that goes beyond one colour and one material. The painter needs nothing else; the plain drawing leaves most of it out.</summary>
public sealed record SolidDress
{
    public SolidPicture? Picture { get; init; }
    public SolidPicture? Normal { get; init; }
    public SolidPicture? Bump { get; init; }
    public SolidPicture? RoughMetal { get; init; }
    public SolidPicture? GlowPicture { get; init; }
    /// <summary>How strong its heights are.</summary>
    public double Strength { get; init; } = 1;
    /// <summary>The number of a pattern (0: none), its two colours, how large one is, how it is turned, how soft, and which chance.</summary>
    public int Pattern { get; init; }
    public string ColorA { get; init; } = "own";
    public string ColorB { get; init; } = "#FFFFFF";
    public double Size { get; init; } = 1;
    public double Turn { get; init; }
    public double Soft { get; init; }
    public int Seed { get; init; } = 1;
    /// <summary>Where the picture is clearer than this there is a hole; −1: the clearer it is, the more is seen through it.</summary>
    public double Holes { get; init; }
    /// <summary>The colour of the light it gives itself ("own": its colour), and how strong that is.</summary>
    public string Glow { get; init; } = "own";
    public double GlowStrength { get; init; }
    /// <summary>How high waves run over it (0: none).</summary>
    public double Ripples { get; init; }
    /// <summary>How far another colour has been painted over it: its pattern and picture step back.</summary>
    public double Painted { get; init; }
    public SolidScan? Scan { get; init; }
    /// <summary>The author's own shader, with the numbers of its values.</summary>
    public SolidOwn? Own { get; init; }
    /// <summary>The moment, for what moves by itself; 0 for all that stands still.</summary>
    public double Time { get; init; }

    /// <summary>It looks different from moment to moment.</summary>
    public bool Moves { get; init; }

    public IEnumerable<SolidPicture> Pictures => new[] { Picture, Normal, Bump, RoughMetal, GlowPicture }.Concat(Own?.Pictures ?? Array.Empty<SolidPicture>()).OfType<SolidPicture>();

    /// <summary>All of it in one line: two that are written alike look alike.</summary>
    public string Signature => string.Create(CultureInfo.InvariantCulture, $"{Picture?.Key}|{Normal?.Key}|{Bump?.Key}|{RoughMetal?.Key}|{GlowPicture?.Key}|{Strength:R}|{Pattern}|{ColorA}|{ColorB}|{Size:R}|{Turn:R}|{Soft:R}|{Seed}|{Holes:R}|{Glow}|{GlowStrength:R}|{Ripples:R}|{Painted:R}|{Scan}|{Own?.Signature}|{Time:R}");
}

/// <summary>The surroundings of a 3D picture, ready to light it: see <see cref="SolidSurroundings"/>.</summary>
public sealed record SolidSurround(SolidRoom Room, double Turn, double Strength)
{
    public string Signature => string.Create(CultureInfo.InvariantCulture, $"{Room.Key}|{Turn:R}|{Strength:R}");
}

/// <summary>Where pictures and flat patterns lie on the ready-made shapes: upright on each side, once round what is round.</summary>
internal static class SolidMapping
{
    /// <summary>The same mesh with its places on the picture counted in repeats of it.</summary>
    /// <param name="mesh">The shape.</param>
    /// <param name="form">What shape it is.</param>
    /// <param name="scale">How much larger it is shown than it is made (a ball is kept at radius 1).</param>
    /// <param name="tile">How often it is repeated across and up each side.</param>
    /// <param name="size">Or how large one is.</param>
    /// <param name="turn">How far it is turned, in degrees.</param>
    /// <param name="aspect">How high one is for its width.</param>
    public static SolidMesh Of(SolidMesh mesh, SolidForm form, double scale, (double U, double V) tile, double? size, double turn, double aspect = 1) =>
        SolidShapes.Kept(string.Create(CultureInfo.InvariantCulture, $"{mesh.Key} laid {form} {scale:R} {tile.U:R} {tile.V:R} {size:R} {turn:R} {aspect:R}"), key =>
        {
            var points = new List<float>(mesh.Points.Length);
            var faces = new int[mesh.Faces.Length];
            var known = new Dictionary<(int, int), int>();
            V3 low = mesh.Low * scale, high = mesh.High * scale, wide = high - low;
            bool ball = form is SolidForm.Sphere or SolidForm.Torus, round = form is SolidForm.Cylinder or SolidForm.Cone or SolidForm.Tube or SolidForm.HalfBall;
            double r = Math.Max(1e-9, wide.X / 2), a = turn * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a), high_ = Math.Max(1e-9, (size ?? 1) * aspect);
            // A whole number of them goes round, so that they meet behind.
            double Around(double length) => size is { } one ? Math.Max(1, Math.Round(length / one)) : tile.U;
            double Along(double length, double other) => size is not null ? length / high_ : other;
            for (int f = 0; f < faces.Length; f += 3)
            {
                V3 n = V3.Zero;
                for (int k = 0; k < 3; k++) n += mesh.Faces3(mesh.Faces[f + k]);
                V3 abs = new(Math.Abs(n.X), Math.Abs(n.Y), Math.Abs(n.Z));
                n = n.Unit;
                // Which side of it this is: 0 to 5 for a side that is flat, 6 for what goes round.
                int side = ball || round && Math.Abs(n.Z) < 0.72 ? 6 : round || abs.Z >= abs.X * 0.999 && abs.Z >= abs.Y * 0.999 ? n.Z > 0 ? 4 : 5 : abs.X > abs.Y ? n.X > 0 ? 2 : 3 : n.Y < 0 ? 0 : 1;
                for (int k = 0; k < 3; k++)
                {
                    int from = mesh.Faces[f + k];
                    if (!known.TryGetValue((from, side), out int to))
                    {
                        known[(from, side)] = to = points.Count / SolidMesh.Stride;
                        for (int c = 0; c < SolidMesh.Stride; c++) points.Add(mesh.Points[from * SolidMesh.Stride + c]);
                        V3 p = mesh.Place(from) * scale;
                        double mu = mesh.Points[from * SolidMesh.Stride + 6], mv = mesh.Points[from * SolidMesh.Stride + 7];
                        // Across and up this side, from 0 to 1, and how long that is.
                        var (x, y, lx, ly) = side switch
                        {
                            0 => ((p.X - low.X) / wide.X, (p.Z - low.Z) / wide.Z, wide.X, wide.Z),
                            1 => ((high.X - p.X) / wide.X, (p.Z - low.Z) / wide.Z, wide.X, wide.Z),
                            2 => ((p.Y - low.Y) / wide.Y, (p.Z - low.Z) / wide.Z, wide.Y, wide.Z),
                            3 => ((high.Y - p.Y) / wide.Y, (p.Z - low.Z) / wide.Z, wide.Y, wide.Z),
                            4 => ((p.X - low.X) / wide.X, (p.Y - low.Y) / wide.Y, wide.X, wide.Y),
                            5 => ((p.X - low.X) / wide.X, (high.Y - p.Y) / wide.Y, wide.X, wide.Y),
                            _ when form == SolidForm.Sphere => (mu - 0.25, mv, 2 * Math.PI * r, Math.PI * r),
                            _ when form == SolidForm.Torus => (mu - 0.25, mv, 2 * Math.PI * (r - wide.Z / 2), Math.PI * wide.Z),
                            _ => (mu - 0.25, (p.Z - low.Z) / Math.Max(1e-9, wide.Z), 2 * Math.PI * r, wide.Z),
                        };
                        double u = side == 6 ? x * Around(lx) : size is { } one ? x * lx / one : x * tile.U, v = side == 6 && form == SolidForm.Torus ? y * (size is null ? tile.V : Math.Max(1, Math.Round(ly / high_))) : y * Along(ly, tile.V);
                        if (turn != 0) { double mu2 = side == 6 ? 0 : (size is { } o ? lx / o : tile.U) / 2, mv2 = Along(ly, tile.V) / 2; (u, v) = (mu2 + (u - mu2) * cos - (v - mv2) * sin, mv2 + (u - mu2) * sin + (v - mv2) * cos); }
                        (points[to * SolidMesh.Stride + 6], points[to * SolidMesh.Stride + 7]) = ((float)u, (float)v);
                    }
                    faces[f + k] = to;
                }
            }
            return new SolidMesh(key, points.ToArray(), faces, mesh.Edges) { Bent = mesh.Bent, Sheet = mesh.Sheet, Ball = mesh.Ball };
        });

    /// <summary>How wide and high a PNG or JPEG is, from its first bytes; null when that is not found.</summary>
    public static (int W, int H)? SizeOf(ReadOnlySpan<byte> b)
    {
        if (SolidPicture.KindOf(b) == "PNG" && b.Length > 24) return ((b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19], (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23]);
        if (SolidPicture.KindOf(b) == "JPEG")
            for (int at = 2; at + 9 < b.Length;)
            {
                if (b[at] != 0xFF) { at++; continue; }
                int mark = b[at + 1];
                if (mark is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC)) return ((b[at + 7] << 8) | b[at + 8], (b[at + 5] << 8) | b[at + 6]);
                if (mark is 0xFF or 0x01 or (>= 0xD0 and <= 0xD8)) { at += mark == 0xFF ? 1 : 2; continue; }
                at += 2 + ((b[at + 2] << 8) | b[at + 3]);
            }
        return null;
    }

    private static readonly Dictionary<string, (int, int)?> Sizes = new();

    public static (int W, int H)? SizeOf(SolidPicture picture)
    {
        lock (Sizes) if (Sizes.TryGetValue(picture.Key, out var known)) return known;
        (int, int)? made;
        try { made = SizeOf(picture.Bytes()); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        lock (Sizes) { if (Sizes.Count > 500) Sizes.Clear(); Sizes[picture.Key] = made; }
        return made;
    }
}

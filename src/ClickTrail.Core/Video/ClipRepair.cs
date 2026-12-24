using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>
/// What is put right in a filmed clip. Words are enough: "steady", "clean", "even", or several ("steady clean"). In full:
/// { "steady": 0.8, "lens": 0.2, "remove": [{ "box": [0.4, 0.3, 0.1, 0.2] }], "sky": "sunset.jpg" }.
/// </summary>
[JsonConverter(typeof(ClipRepairConverter))]
public sealed class ClipRepair
{
    /// <summary>A shaky shot made steady: true, or how smooth, 0 to 1 (0.5 is usual, 1 floats slowly), or "stand": as still as on a stand.</summary>
    public RepairStrength? Steady { get; set; }
    /// <summary>The most of the width and height that steadying may cut off at the edges, 0.02 to 0.5; 0.2 is usual. With less, more of the shake stays.</summary>
    public double? Crop { get; set; }
    /// <summary>Grain (noise) cleaned by comparing each picture with those just before and after it; what moves stays sharp. True, or how much, 0 to 1 (0.5 is usual).</summary>
    public RepairStrength? Clean { get; set; }
    /// <summary>Flicker taken out: light that jumps from picture to picture is made even, also in bands. True, or how much, 0 to 1 (1 is usual).</summary>
    public RepairStrength? Even { get; set; }
    /// <summary>Lines that the lens bent made straight: above 0 for lines that bulge outwards (a wide lens; 0.2 is common), below 0 for lines that bend inwards; or { "lines": [[[0.1, 0.2], [0.5, 0.17], [0.9, 0.2]]] }, worked out from places along lines that are straight in truth.</summary>
    public LensBend? Lens { get; set; }
    /// <summary>Things painted out: a box round each as [x, y, width, height] in shares of the clip's picture, or { "box": [0.4, 0.3, 0.1, 0.2], "at": 2 }.</summary>
    public List<RemovedThing>? Remove { get; set; }
    /// <summary>Another sky in place of the clip's own: a picture or a clip ("sunset.jpg"), colours from top to bottom (["#1E3A8A", "#FDBA74"]), or { "image": "sunset.jpg", "light": 0.7 }.</summary>
    public NewSky? Sky { get; set; }

    [JsonIgnore] public bool Steadies => Steady is { Value: > 0 } or { Stand: true };
    [JsonIgnore] public bool Any => Steadies || Clean is { Value: > 0 } || Even is { Value: > 0 } || Lens is { Bends: true } || Remove is { Count: > 0 } || Sky is not null;

    /// <summary>Everything a picture's look depends on, but for what is in the files it names.</summary>
    [JsonIgnore] public string Signature => JsonSerializer.Serialize(this, VideoComposition.Json);

    internal IEnumerable<string> Problems(string name)
    {
        foreach (var (strength, what) in new[] { (Steady, "steady"), (Clean, "clean"), (Even, "even") })
        {
            if (strength is null) continue;
            if (strength.Stand && what != "steady") yield return $"\"{name}.{what}\" is true, or a number from 0 to 1.";
            else if (!double.IsFinite(strength.Value) || strength.Value is < 0 or > 1) yield return $"\"{name}.{what}\" must be 0 (nothing) to 1 (as much as can be), or true.";
        }
        if (Crop is { } crop)
        {
            if (crop is < 0.02 or > 0.5 || !double.IsFinite(crop)) yield return $"\"{name}.crop\" is the largest share of the width and height that may be cut off: 0.02 to 0.5 (0.2 is usual).";
            else if (!Steadies) yield return $"\"{name}.crop\" goes with \"steady\": write \"steady\": true as well.";
        }
        if (Lens is { } lens) foreach (var p in lens.Problems(name + ".lens")) yield return p;
        if (Remove is { } things)
        {
            if (things.Count > 12) yield return $"\"{name}.remove\" takes out at most 12 things.";
            for (int i = 0; i < things.Count; i++) foreach (var p in (things[i] ?? new RemovedThing()).Problems(things.Count == 1 ? name + ".remove" : $"{name}.remove[{i + 1}]")) yield return p;
        }
        if (Sky is { } sky) foreach (var p in sky.Problems(name + ".sky")) yield return p;
    }
}

/// <summary>How much something is put right: true (as much as is usual), or 0 to 1.</summary>
[JsonConverter(typeof(RepairStrengthConverter))]
public sealed record RepairStrength([property: JsonIgnore] double Value, [property: JsonIgnore] bool Stand = false)
{
    /// <summary>Written as true: each repair has its own usual strength.</summary>
    [JsonIgnore] public bool Usual { get; init; }

    public double Or(double usual) => Usual ? usual : Value;

    public static implicit operator RepairStrength(double value) => new(value);
    public static implicit operator RepairStrength(bool on) => on ? new(1) { Usual = true } : new(0);
}

public sealed class RepairStrengthConverter : JsonConverter<RepairStrength>
{
    public override RepairStrength? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.True => true,
        JsonTokenType.False => false,
        JsonTokenType.Number => reader.GetDouble(),
        JsonTokenType.String when reader.GetString() is { } word => word.Trim().ToLowerInvariant() switch
        {
            "stand" or "still" or "tripod" => new RepairStrength(1, Stand: true),
            "on" or "yes" or "true" => true,
            "off" or "no" or "none" or "false" => false,
            _ => throw new JsonException($"How much is put right is true or a number from 0 to 1 (for \"steady\" also \"stand\"), not \"{word}\"."),
        },
        _ => throw new JsonException("How much is put right is true, or a number from 0 to 1: \"steady\": 0.5."),
    };

    public override void Write(Utf8JsonWriter writer, RepairStrength value, JsonSerializerOptions options)
    {
        if (value.Stand) writer.WriteStringValue("stand");
        else if (value.Usual) writer.WriteBooleanValue(true);
        else writer.WriteNumberValue(value.Value);
    }
}

/// <summary>How much a lens bends straight lines: a number, or worked out from places along lines that are straight in truth.</summary>
[JsonConverter(typeof(LensBendConverter))]
public sealed class LensBend
{
    /// <summary>Above 0 for lines that bulge outwards (a wide lens), below 0 for lines that bend inwards; -0.25 to 0.6.</summary>
    public double? Bend { get; set; }
    /// <summary>In place of a number: lines that are straight in truth (a wall, a door, the horizon), each as three or more places [x, y] along it, in shares of the picture. Lines near the edges say most.</summary>
    public List<List<double[]>>? Lines { get; set; }
    /// <summary>The second of the clip in which the lines are seen (where the clip starts to play, without one).</summary>
    public double? At { get; set; }

    [JsonIgnore] public bool Bends => Lines is { Count: > 0 } || Bend is { } b && b != 0;

    internal IEnumerable<string> Problems(string name)
    {
        if (Lines is null)
        {
            if (Bend is not { } bend) yield return $"\"{name}\" is a number (0.2 for lines that bulge outwards), or {{ \"lines\": [[[0.1, 0.2], [0.5, 0.17], [0.9, 0.2]]] }}.";
            else if (bend is < -0.25 or > 0.6 || !double.IsFinite(bend)) yield return $"\"{name}\" must be -0.25 (lines bend inwards) to 0.6 (they bulge outwards, as with a very wide lens).";
            if (At is not null) yield return $"\"{name}.at\" goes with \"lines\": the second of the clip in which they are seen.";
            yield break;
        }
        if (Bend is not null) yield return $"\"{name}\": give a number (\"bend\") or \"lines\", not both.";
        if (Lines.Count is < 1 or > 12) yield return $"\"{name}.lines\" takes 1 to 12 lines.";
        for (int i = 0; i < Lines.Count; i++)
        {
            var line = Lines[i];
            if (line is null || line.Count < 3) { yield return $"\"{name}.lines\": line {i + 1} needs three or more places along it, such as [[0.1, 0.2], [0.5, 0.17], [0.9, 0.2]]: two places say nothing about a bend."; continue; }
            if (line.Any(p => p is not { Length: 2 } || p.Any(v => !double.IsFinite(v) || v is < 0 or > 1))) { yield return $"\"{name}.lines\": each place of line {i + 1} is [x, y] in shares of the picture (0 to 1)."; continue; }
            double dx = line[^1][0] - line[0][0], dy = line[^1][1] - line[0][1];
            if (Math.Sqrt(dx * dx + dy * dy) < 0.15) yield return $"\"{name}.lines\": line {i + 1} is too short to show a bend: choose a line that crosses a good part of the picture.";
        }
        if (At is < 0 or > 36_000) yield return $"\"{name}.at\" is a second of the clip.";
    }
}

public sealed class LensBendConverter : JsonConverter<LensBend>
{
    public override LensBend? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.Number) return new LensBend { Bend = reader.GetDouble() };
        if (JsonNode.Parse(ref reader) is not JsonObject full) throw new JsonException("The bend of a lens is a number (0.2), or { \"lines\": [[[0.1, 0.2], [0.5, 0.17], [0.9, 0.2]]] }.");
        return FullForm.Read<LensBend>(full, options, "The bend of a lens");
    }

    public override void Write(Utf8JsonWriter writer, LensBend value, JsonSerializerOptions options)
    {
        if (value is { Bend: { } bend, Lines: null, At: null }) writer.WriteNumberValue(bend);
        else FullForm.Write(writer, value, options);
    }
}

/// <summary>Something painted out of a clip: a box round it at one moment; it is then followed.</summary>
[JsonConverter(typeof(RemovedThingConverter))]
public sealed class RemovedThing
{
    /// <summary>A box round it, its shadow too, as [x, y, width, height] in shares of the clip's picture (0 to 1).</summary>
    public double[]? Box { get; set; }
    /// <summary>The second of the clip at which the box fits (where the clip starts to play, without one).</summary>
    public double? At { get; set; }
    /// <summary>It is painted out from this second of the clip on (from the start, without one).</summary>
    public double? From { get; set; }
    /// <summary>It is painted out up to this second of the clip (to the end, without one).</summary>
    public double? Until { get; set; }
    /// <summary>It is followed as it moves (usual). False for something that stays at its place in the picture: a date, a mark, dirt on the lens.</summary>
    public bool Follow { get; set; } = true;
    /// <summary>Where it is at other moments, when it changes its size or cannot be followed: [{ "at": 3, "box": [0.5, 0.3, 0.2, 0.4] }]. Between the moments the box moves evenly.</summary>
    public List<RemovedPlace>? Also { get; set; }

    internal IEnumerable<string> Problems(string name)
    {
        const string how = "[x, y, width, height] in shares of the clip's picture, such as [0.4, 0.3, 0.1, 0.2]";
        string? Wrong(double[]? b, string what) =>
            b is not { Length: 4 } || b.Any(v => !double.IsFinite(v)) ? $"{what} is {how}."
            : b.Any(v => v > 1.5) ? $"{what} is in shares of the picture (0 to 1), not in pixels: {how}."
            : b[0] + b[2] <= 0 || b[1] + b[3] <= 0 || b[0] >= 1 || b[1] >= 1 ? $"{what} lies outside the picture; it is {how}."
            : b[2] < 0.005 || b[3] < 0.005 ? $"{what} is too small: its width and height are at least 0.005."
            : b[2] * b[3] > 0.5 ? $"{what} covers more than half of the picture: too little is left to fill it from."
            : null;
        if (Box is null) { yield return $"\"{name}\" needs a \"box\" round what is painted out: {how}."; yield break; }
        if (Wrong(Box, $"\"{name}\": the \"box\"") is { } wrong) yield return wrong;
        if (At is < 0 or > 36_000) yield return $"\"{name}.at\" is a second of the clip.";
        if (From is < 0 or > 36_000 || Until is < 0 or > 36_000 || From is { } from && Until is { } until && until <= from) yield return $"\"{name}\": \"from\" and \"until\" are seconds of the clip, \"until\" after \"from\".";
        foreach (var p in Also ?? new())
        {
            if (p is null || p.At is < 0 or > 36_000) { yield return $"\"{name}.also\": each moment has \"at\" (a second of the clip) and \"box\"."; break; }
            if (Wrong(p.Box, string.Create(CultureInfo.InvariantCulture, $"\"{name}.also\": the \"box\" at {p.At:0.##} s")) is { } off) yield return off;
        }
        if (Also is { Count: > 0 } && !Follow) yield return $"\"{name}\": something that moves (\"also\") does not stay at its place; leave out \"follow\": false.";
    }
}

/// <summary>Where something that is painted out is at another moment.</summary>
public sealed class RemovedPlace
{
    /// <summary>The second of the clip.</summary>
    public double At { get; set; }
    /// <summary>A box round it then, as [x, y, width, height] in shares of the clip's picture.</summary>
    public double[]? Box { get; set; }
}

public sealed class RemovedThingConverter : JsonConverter<RemovedThing>
{
    public override RemovedThing? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.StartArray) return new RemovedThing { Box = JsonSerializer.Deserialize<double[]>(ref reader, options) };
        if (reader.TokenType != JsonTokenType.StartObject || JsonNode.Parse(ref reader) is not JsonObject full) throw new JsonException("What is painted out is a box round it ([0.4, 0.3, 0.1, 0.2]), or { \"box\": [0.4, 0.3, 0.1, 0.2], \"at\": 2 }.");
        return FullForm.Read<RemovedThing>(full, options, "What is painted out");
    }

    public override void Write(Utf8JsonWriter writer, RemovedThing value, JsonSerializerOptions options)
    {
        if (value is { Box: { } box, At: null, From: null, Until: null, Follow: true, Also: null }) JsonSerializer.Serialize(writer, box, options);
        else FullForm.Write(writer, value, options);
    }
}

/// <summary>What stands in place of a clip's own sky.</summary>
[JsonConverter(typeof(NewSkyConverter))]
public sealed class NewSky
{
    /// <summary>A picture of a sky (PNG or JPEG).</summary>
    public string? Image { get; set; }
    /// <summary>In place of a picture: a clip of a sky, which plays again and again.</summary>
    public string? Clip { get; set; }
    /// <summary>In place of a picture: colours from the top of the sky to its lowest place, two to five.</summary>
    public List<string>? Colors { get; set; }
    /// <summary>How much the rest of the clip takes on the light of the new sky, 0 (not at all) to 1; 0.5 is usual.</summary>
    public double Light { get; set; } = 0.5;
    /// <summary>How far the new sky moves by itself in a second, in widths of the picture: 0.005 is a slow drift to the right.</summary>
    public double Drift { get; set; }
    /// <summary>How large the new sky is: 1 just covers what is seen of it (usual), 2 shows half of it, twice as large.</summary>
    public double Zoom { get; set; } = 1;
    /// <summary>Places that are sky and were left as they were, each [x, y] in shares of the clip's picture.</summary>
    public List<double[]>? Keep { get; set; }
    /// <summary>Places that are not sky but were taken for it (a white wall, a lake), each [x, y] in shares of the clip's picture.</summary>
    public List<double[]>? Drop { get; set; }
    /// <summary>The second of the clip that the places are seen in (where the clip starts to play, without one).</summary>
    public double? At { get; set; }

    internal IEnumerable<string> Problems(string name)
    {
        int given = (string.IsNullOrWhiteSpace(Image) ? 0 : 1) + (string.IsNullOrWhiteSpace(Clip) ? 0 : 1) + (Colors is null ? 0 : 1);
        if (given == 0) { yield return $"\"{name}\" needs the new sky: a picture or a clip (\"sky\": \"sunset.jpg\"), or colours from top to bottom (\"sky\": [\"#1E3A8A\", \"#FDBA74\"])."; yield break; }
        if (given > 1) yield return $"\"{name}\": give an \"image\", a \"clip\" or \"colors\", one of the three.";
        if (Colors is { } colors)
        {
            if (colors.Count is < 1 or > 5) yield return $"\"{name}.colors\" takes 1 to 5 colours, from top to bottom.";
            foreach (var wrong in colors.Where(k => Colour.Parse(k) is null)) yield return $"\"{name}.colors\": \"{wrong}\" is not a colour; write it as \"#1E3A8A\".";
            if (Drift != 0) yield return $"\"{name}.drift\" is for a picture or a clip; colours do not move.";
        }
        if (Light is < 0 or > 1 || !double.IsFinite(Light)) yield return $"\"{name}.light\" must be 0 (the rest stays as it is) to 1.";
        if (Drift is < -0.2 or > 0.2 || !double.IsFinite(Drift)) yield return $"\"{name}.drift\" must be -0.2 to 0.2 widths a second (0.005 is slow and calm).";
        if (Zoom is < 1 or > 6 || !double.IsFinite(Zoom)) yield return $"\"{name}.zoom\" must be 1 (it just covers) to 6.";
        foreach (var (places, which) in new[] { (Keep, "keep"), (Drop, "drop") })
            if (places?.Any(p => p is not { Length: 2 } || p.Any(v => !double.IsFinite(v) || v is < 0 or > 1)) == true) yield return $"\"{name}.{which}\": each place is [x, y] in shares of the clip's picture (0 to 1), such as [0.5, 0.2].";
        if (At is < 0 or > 36_000) yield return $"\"{name}.at\" is a second of the clip.";
        else if (At is not null && Keep is null && Drop is null) yield return $"\"{name}.at\" goes with \"keep\" or \"drop\": the second of the clip that those places are seen in.";
    }
}

public sealed class NewSkyConverter : JsonConverter<NewSky>
{
    public override NewSky? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null: return null;
            case JsonTokenType.String:
                var one = reader.GetString()!;
                return one.StartsWith('#') ? new NewSky { Colors = one.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList() } : TextFill.IsClip(one) ? new NewSky { Clip = one } : new NewSky { Image = one };
            case JsonTokenType.StartArray: return new NewSky { Colors = JsonSerializer.Deserialize<List<string>>(ref reader, options) };
        }
        if (reader.TokenType != JsonTokenType.StartObject || JsonNode.Parse(ref reader) is not JsonObject full) throw new JsonException("A new sky is a picture or a clip (\"sunset.jpg\"), colours from top to bottom ([\"#1E3A8A\", \"#FDBA74\"]), or { \"image\": \"sunset.jpg\", \"light\": 0.7 }.");
        foreach (var places in new[] { "keep", "drop" })
            if (full[places] is JsonArray { Count: > 0 } a && a[0] is JsonValue) full[places] = new JsonArray(a.DeepClone());   // one place on its own
        return FullForm.Read<NewSky>(full, options, "A new sky");
    }

    public override void Write(Utf8JsonWriter writer, NewSky value, JsonSerializerOptions options)
    {
        bool plain = value is { Light: 0.5, Drift: 0, Zoom: 1, Keep: null, Drop: null, At: null };
        if (plain && value is { Image: { } image, Clip: null, Colors: null } && !TextFill.IsClip(image) && !image.StartsWith('#')) writer.WriteStringValue(image);
        else if (plain && value is { Clip: { } clip, Image: null, Colors: null } && TextFill.IsClip(clip)) writer.WriteStringValue(clip);
        else if (plain && value is { Colors: { } colors, Image: null, Clip: null }) JsonSerializer.Serialize(writer, colors, options);
        else FullForm.Write(writer, value, options);
    }
}

/// <summary>Reads a repair written as words ("steady clean"), or in full.</summary>
public sealed class ClipRepairConverter : JsonConverter<ClipRepair>
{
    public override ClipRepair? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String)
        {
            var made = new ClipRepair();
            foreach (var word in reader.GetString()!.Split(new[] { ' ', ',', '+' }, StringSplitOptions.RemoveEmptyEntries))
                switch (word.ToLowerInvariant())
                {
                    case "steady": made.Steady = true; break;
                    case "stand": made.Steady = new RepairStrength(1, Stand: true); break;
                    case "clean": made.Clean = true; break;
                    case "even": made.Even = true; break;
                    case "and": break;
                    default: throw new JsonException($"A repair in words is \"steady\", \"stand\", \"clean\" and \"even\" (\"steady clean\"), not \"{word}\"; \"lens\", \"remove\" and \"sky\" are written in full: {{ \"steady\": true, \"sky\": \"sunset.jpg\" }}.");
                }
            return made;
        }
        if (reader.TokenType != JsonTokenType.StartObject || JsonNode.Parse(ref reader) is not JsonObject full) throw new JsonException("A clip's repair is words (\"steady clean even\"), or { \"steady\": 0.5, \"lens\": 0.2, \"sky\": \"sunset.jpg\" }.");
        // One thing to take out may stand alone.
        if (full["remove"] is JsonObject alone) full["remove"] = new JsonArray(alone.DeepClone());
        else if (full["remove"] is JsonArray { Count: > 0 } box && box[0] is JsonValue) full["remove"] = new JsonArray(box.DeepClone());
        return FullForm.Read<ClipRepair>(full, options, "A clip's repair");
    }

    public override void Write(Utf8JsonWriter writer, ClipRepair value, JsonSerializerOptions options)
    {
        static bool Plain(RepairStrength? s) => s is null or { Usual: true } or { Stand: true };
        if (value is { Crop: null, Lens: null, Remove: null, Sky: null } && Plain(value.Steady) && Plain(value.Clean) && Plain(value.Even) && (value.Steady ?? value.Clean ?? value.Even) is not null)
            writer.WriteStringValue(string.Join(' ', new[] { value.Steady is null ? null : value.Steady.Stand ? "stand" : "steady", value.Clean is null ? null : "clean", value.Even is null ? null : "even" }.Where(w => w is not null)));
        else FullForm.Write(writer, value, options);
    }
}

/// <summary>Repairs of clips: what is wrong with the settings, and their files.</summary>
internal static class ClipRepairs
{
    public static IEnumerable<string> Problems(Scene s, string at)
    {
        var all = s.Elements ?? new();
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].Repair is not { } repair) continue;
            string where = $"{at}: element {i + 1} ({JsonNamingPolicy.KebabCaseLower.ConvertName(all[i].Type.ToString())})";
            if (string.IsNullOrWhiteSpace(all[i].Clip)) { yield return $"{where}: \"repair\" is for a \"clip\"; a picture is put right with \"fix\"."; continue; }
            foreach (var p in repair.Problems("repair")) yield return $"{where}: {p}";
        }
    }

    public static void Files(int? scene, ClipRepair? repair, Action<int?, NamedFileKind, string, string?, Action<string>> add)
    {
        if (repair?.Sky is not { } sky) return;
        add(scene, NamedFileKind.Picture, "the picture of the new sky", sky.Image, p => sky.Image = p);
        add(scene, NamedFileKind.Clip, "the clip of the new sky", sky.Clip, p => sky.Clip = p);
    }
}

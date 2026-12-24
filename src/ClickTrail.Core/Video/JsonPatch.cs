using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

/// <summary>
/// Brings a file's text to what it should say, changing only what is different: its comments, the order of its settings
/// and how it is laid out stay as the author wrote them. A scene that moved takes its comments along.
/// </summary>
public static class JsonPatch
{
    private static readonly JsonSerializerOptions Short = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const int OneLine = 110;

    private enum Part { Value, Object, List }

    /// <summary>A value where it stands in the file; for an object or a list, what is in it.</summary>
    private sealed class Piece
    {
        public required Part Kind { get; init; }
        public required int Start { get; init; }
        public int End { get; set; }
        public List<Item> Items { get; } = new();
        /// <summary>Where the first item's own text begins: after the opening bracket and a comment on its line.</summary>
        public int Opened { get; set; }
        /// <summary>Where the last item's own text ends.</summary>
        public int Rest { get; set; }
    }

    /// <summary>One item with what stands before it (its comments, its line) and after it on its line.</summary>
    private sealed record Item(string? Name, int From, int Start, Piece Value)
    {
        /// <summary>What follows the value on its line, without the comma.</summary>
        public string After { get; set; } = "";
    }

    /// <summary>The text changed so that it says what <paramref name="target"/> says.</summary>
    public static string Toward(string json, JsonNode? target)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var whole = Read(bytes);
        return Text(bytes, 0, whole.Start) + Made(bytes, whole, target, "") + Text(bytes, whole.End, bytes.Length);
    }

    /// <summary>The text of the value at a place ("scenes[3]"), as it is written; null when there is none.</summary>
    public static string? TextAt(string json, string path)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        return Find(Read(bytes), path) is { } piece ? Text(bytes, piece.Start, piece.End) : null;
    }

    /// <summary>Puts a value written by hand (with its own comments and layout) in the place of the one that is there.</summary>
    public static string PutText(string json, string path, string value)
    {
        _ = Read(Encoding.UTF8.GetBytes(value));   // it must be a value that can be read
        var bytes = Encoding.UTF8.GetBytes(json);
        var piece = Find(Read(bytes), path) ?? throw new InvalidDataException($"\"{path}\" is not in the file.");
        return Text(bytes, 0, piece.Start) + value.Trim() + Text(bytes, piece.End, bytes.Length);
    }

    /// <summary>The line (from 1) a place in the file stands on.</summary>
    public static int? LineOf(string json, string path)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        return Find(Read(bytes), path) is { } piece ? bytes.AsSpan(0, piece.Start).Count((byte)'\n') + 1 : null;
    }

    private static Piece? Find(Piece at, string path)
    {
        foreach (var step in path.Replace("[", ".[", StringComparison.Ordinal).Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = step[0] == '[' && int.TryParse(step.Trim('[', ']'), System.Globalization.CultureInfo.InvariantCulture, out int index)
                ? at.Kind == Part.List && index >= 0 && index < at.Items.Count ? at.Items[index].Value : null
                : at.Kind == Part.Object ? at.Items.LastOrDefault(i => Same(i.Name, step))?.Value : null;
            if (next is null) return null;
            at = next;
        }
        return at;
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string Text(byte[] bytes, int from, int to) => Encoding.UTF8.GetString(bytes, from, to - from);

    // ------------------------------------------------------------------------------------------------ writing

    private static string Made(byte[] bytes, Piece piece, JsonNode? target, string indent)
    {
        string own = Text(bytes, piece.Start, piece.End);
        if (JsonNode.DeepEquals(Node(own), target)) return own;
        return (piece.Kind, target) switch
        {
            (Part.Object, JsonObject o) when piece.Items.Select(i => i.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == piece.Items.Count => Joined(bytes, piece, Members(bytes, piece, o), '{', '}', indent),
            (Part.List, JsonArray a) => Joined(bytes, piece, Listed(bytes, piece, a), '[', ']', indent),
            _ => Written(target, indent),
        };
    }

    private static JsonNode? Node(string text) => JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

    /// <summary>What goes into the new list: an item that was there (with what its value is to be), or a new one.</summary>
    private sealed record Wanted(Item? Was, string? Name, JsonNode? Value);

    /// <summary>The settings that stay, in the author's order; new ones come after the one they follow in the target.</summary>
    private static List<Wanted> Members(byte[] bytes, Piece piece, JsonObject target)
    {
        var made = piece.Items.Where(i => target.Any(t => Same(t.Key, i.Name))).Select(i => new Wanted(i, i.Name, target.First(t => Same(t.Key, i.Name)).Value)).ToList();
        string? before = null;
        foreach (var (name, value) in target)
        {
            if (!piece.Items.Any(i => Same(i.Name, name)))
            {
                int at = before is null ? 0 : made.FindIndex(w => Same(w.Name, before)) + 1;
                made.Insert(at, new Wanted(null, name, value));
            }
            before = name;
        }
        return made;
    }

    /// <summary>
    /// Items that are the same as before keep their text wherever they went; one that changed is matched with the one
    /// that stood in its place, so only what is different in it is written anew.
    /// </summary>
    private static List<Wanted> Listed(byte[] bytes, Piece piece, JsonArray target)
    {
        var before = piece.Items.Select(i => Node(Text(bytes, i.Value.Start, i.Value.End))).ToList();
        var free = Enumerable.Range(0, before.Count).ToHashSet();
        var match = new int[target.Count];
        Array.Fill(match, -1);
        // In order first (most lists only have something put in, taken out or changed), then anywhere (something moved).
        for (int j = 0, from = 0; j < target.Count; j++)
        {
            int at = Enumerable.Range(from, before.Count - from).Where(free.Contains).FirstOrDefault(i => JsonNode.DeepEquals(before[i], target[j]), -1);
            if (at < 0 || at - from > Math.Max(1, before.Count - target.Count)) continue;
            match[j] = at;
            free.Remove(at);
            from = at + 1;
        }
        for (int j = 0; j < target.Count; j++)
            if (match[j] < 0 && free.OrderBy(i => Math.Abs(i - j)).FirstOrDefault(i => JsonNode.DeepEquals(before[i], target[j]), -1) is >= 0 and var at) { match[j] = at; free.Remove(at); }
        for (int j = 0; j < target.Count; j++)
        {
            if (match[j] >= 0) continue;
            // The one that stood between the same neighbours; it must be the same sort of thing.
            int low = match.Take(j).Where(m => m >= 0).DefaultIfEmpty(-1).Max(), high = match.Skip(j + 1).Where(m => m > low).DefaultIfEmpty(before.Count).Min();
            int at = free.Where(i => i > low && i < high && Alike(before[i], target[j])).OrderByDescending(i => Shared(before[i], target[j])).ThenBy(i => i).FirstOrDefault(-1);
            if (at >= 0) { match[j] = at; free.Remove(at); }
        }
        return target.Select((value, j) => new Wanted(match[j] >= 0 ? piece.Items[match[j]] : null, null, value)).ToList();
    }

    private static bool Alike(JsonNode? a, JsonNode? b) => a is JsonObject x && b is JsonObject y ? Shared(x, y) * 2 >= Math.Min(x.Count, y.Count) : a?.GetValueKind() == b?.GetValueKind() && a is not JsonObject;

    /// <summary>How many settings two objects have with the same value.</summary>
    private static int Shared(JsonNode? a, JsonNode? b) => a is JsonObject x && b is JsonObject y ? x.Count(p => y.TryGetPropertyValue(p.Key, out var other) && JsonNode.DeepEquals(p.Value, other)) : 0;

    private static string Joined(byte[] bytes, Piece piece, List<Wanted> wanted, char open, char close, string indent)
    {
        if (piece.Items.Count == 0) return wanted.Count == 0 ? Text(bytes, piece.Start, piece.End) : New(wanted, open, close, indent);
        var leads = piece.Items.Select(i => Text(bytes, i.From, i.Start)).ToList();
        var line = leads.FirstOrDefault(l => l.Contains('\n', StringComparison.Ordinal));
        // The line break and the spaces an item on a line of its own starts with.
        string? gap = line is null ? null : (line.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n") + line[(line.LastIndexOf('\n') + 1)..];
        string inside = gap is null ? indent : gap.TrimStart('\r', '\n');
        string between = leads.Count > 1 && leads[1].Length > 0 && string.IsNullOrWhiteSpace(leads[1]) && gap is null ? leads[1] : " ";
        var made = new StringBuilder(Text(bytes, piece.Start, piece.Opened));
        for (int k = 0; k < wanted.Count; k++)
        {
            var w = wanted[k];
            string lead = w.Was is { } was ? Text(bytes, was.From, was.Start) : gap ?? "";
            // Without a line of its own, what stands before it is only the space the place asks for.
            if (string.IsNullOrWhiteSpace(lead) && !lead.Contains('\n', StringComparison.Ordinal))
                lead = gap is null ? k > 0 ? between : string.IsNullOrWhiteSpace(leads[0]) ? leads[0] : ""
                    : w.Was is not null && ReferenceEquals(w.Was, piece.Items[0]) == (k == 0) ? lead : gap;
            Put(made, lead);
            if (w.Name is { } name && w.Was is null) made.Append(JsonSerializer.Serialize(name, Short)).Append(": ");
            if (w.Was is { } kept)
            {
                made.Append(Text(bytes, kept.Start, kept.Value.Start)).Append(Made(bytes, kept.Value, w.Value, inside));
                if (k + 1 < wanted.Count) made.Append(',');
                made.Append(kept.After);
            }
            else
            {
                made.Append(Written(w.Value, inside));
                if (k + 1 < wanted.Count) made.Append(',');
            }
        }
        var rest = Text(bytes, piece.Rest, piece.End);
        if (wanted.Count == 0) return open + (rest.Contains('/', StringComparison.Ordinal) ? rest[..^1] : "") + close;
        Put(made, rest);
        return made.ToString();

        // A comment to the end of the line must not swallow what comes next.
        static void Put(StringBuilder made, string text)
        {
            int start = made.Length;
            while (start > 0 && made[start - 1] != '\n') start--;
            if (!text.StartsWith('\n') && !text.StartsWith("\r\n", StringComparison.Ordinal) && LineComment(made.ToString(start, made.Length - start))) made.Append('\n');
            made.Append(text);
        }
    }

    /// <summary>Whether a line ends in a "//" comment (one inside a text does not count).</summary>
    private static bool LineComment(string line)
    {
        bool text = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '\\' && text) { i++; continue; }
            if (line[i] == '"') text = !text;
            else if (!text && line[i] == '/' && i + 1 < line.Length)
            {
                if (line[i + 1] == '/') return true;
                if (line[i + 1] == '*' && line.IndexOf("*/", i + 2, StringComparison.Ordinal) is >= 0 and var end) i = end + 1;
            }
        }
        return false;
    }

    /// <summary>An object or a list that was empty: on one line when it fits, over several when not.</summary>
    private static string New(List<Wanted> wanted, char open, char close, string indent)
    {
        JsonNode node = open == '{' ? new JsonObject(wanted.Select(w => KeyValuePair.Create(w.Name!, w.Value?.DeepClone()))) : new JsonArray(wanted.Select(w => w.Value?.DeepClone()).ToArray());
        return Written(node, indent);
    }

    /// <summary>
    /// A value written anew: spaced as people write it on one line when it fits, or each of its parts on a line of its own
    /// (<paramref name="open"/>: always so).
    /// </summary>
    internal static string Written(JsonNode? value, string indent, bool open = false)
    {
        string line = OnOneLine(value);
        if (!open && line.Length <= OneLine || value is not (JsonObject { Count: > 0 } or JsonArray { Count: > 0 })) return line;
        string inside = indent + "  ";
        var parts = value is JsonObject o ? o.Select(p => JsonSerializer.Serialize(p.Key, Short) + ": " + Written(p.Value, inside)) : ((JsonArray)value).Select(x => Written(x, inside));
        var (first, last) = value is JsonObject ? ('{', '}') : ('[', ']');
        return first + "\n" + inside + string.Join(",\n" + inside, parts) + "\n" + indent + last;
    }

    private static string OnOneLine(JsonNode? value) => value switch
    {
        JsonObject { Count: > 0 } o => "{ " + string.Join(", ", o.Select(p => JsonSerializer.Serialize(p.Key, Short) + ": " + OnOneLine(p.Value))) + " }",
        JsonArray { Count: > 0 } a => a.Any(x => x is JsonObject { Count: > 0 }) ? "[ " + string.Join(", ", a.Select(OnOneLine)) + " ]" : "[" + string.Join(", ", a.Select(OnOneLine)) + "]",
        null => "null",
        _ => value.ToJsonString(Short),
    };

    // ------------------------------------------------------------------------------------------------ reading

    private static Piece Read(byte[] bytes)
    {
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!reader.Read()) throw new InvalidDataException("The file is empty.");
            var whole = Value(ref reader, bytes);
            if (reader.Read()) throw new InvalidDataException("There is something after the end of the file's last bracket.");
            return whole;
        }
        catch (JsonException ex) { throw JsonFault.Of("The file", ex, Encoding.UTF8.GetString(bytes)); }
    }

    private static Piece Value(ref Utf8JsonReader reader, byte[] bytes)
    {
        int start = (int)reader.TokenStartIndex;
        if (reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray))
            return new Piece { Kind = Part.Value, Start = start, End = (int)reader.BytesConsumed };
        bool isObject = reader.TokenType == JsonTokenType.StartObject;
        var piece = new Piece { Kind = isObject ? Part.Object : Part.List, Start = start };
        int from = EndOfLine(bytes, (int)reader.BytesConsumed, out _);
        piece.Opened = from;
        while (reader.Read() && reader.TokenType is not (JsonTokenType.EndObject or JsonTokenType.EndArray))
        {
            string? name = null;
            int at = (int)reader.TokenStartIndex;
            if (isObject)
            {
                name = reader.GetString();
                reader.Read();
            }
            var value = Value(ref reader, bytes);
            var item = new Item(name, from, at, value);
            // What stands behind it on its line belongs to it; the comma is put in again where one is needed.
            int comma = Comma(bytes, value.End);
            int end = comma < 0 ? EndOfLine(bytes, value.End, out _) : EndOfLine(bytes, comma + 1, out _);
            item.After = comma < 0 ? Text(bytes, value.End, end) : Text(bytes, value.End, comma) + Text(bytes, comma + 1, end);
            if (string.IsNullOrWhiteSpace(item.After)) (item.After, end) = ("", comma < 0 ? value.End : comma + 1);
            piece.Items.Add(item);
            from = end;
        }
        piece.Rest = from;
        piece.End = (int)reader.BytesConsumed;
        return piece;
    }

    /// <summary>Where the comma after a value stands, past spaces and comments; -1 when there is none.</summary>
    private static int Comma(byte[] bytes, int from)
    {
        for (int i = from; i < bytes.Length; i++)
        {
            if (bytes[i] == ',') return i;
            if (bytes[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') continue;
            if (Comment(bytes, i) is not { } end) return -1;
            i = end - 1;
        }
        return -1;
    }

    /// <summary>The end of a comment that starts here (for a line comment, before its line break); null when none does.</summary>
    private static int? Comment(byte[] bytes, int i)
    {
        if (bytes[i] != '/' || i + 1 >= bytes.Length) return null;
        if (bytes[i + 1] == '/')
        {
            int end = bytes.AsSpan(i).IndexOf((byte)'\n');
            end = end < 0 ? bytes.Length : i + end;
            return end > i && bytes[end - 1] == '\r' ? end - 1 : end;
        }
        int close = bytes.AsSpan(i + 2).IndexOf("*/"u8);
        return close < 0 ? null : i + 2 + close + 2;
    }

    /// <summary>
    /// The end of the line when only spaces and comments are left on it, before its line break; otherwise where it was
    /// asked from.
    /// </summary>
    private static int EndOfLine(byte[] bytes, int from, out bool comment)
    {
        comment = false;
        for (int i = from; i < bytes.Length; i++)
        {
            if (bytes[i] is (byte)'\n' || bytes[i] == '\r') return i;
            if (bytes[i] is (byte)' ' or (byte)'\t') continue;
            if (Comment(bytes, i) is not { } end) return from;
            comment = true;
            i = end - 1;
        }
        return from;
    }
}

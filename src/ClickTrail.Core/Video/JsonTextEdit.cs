using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ClickTrail.Core.Video;

/// <summary>Where a value is in a composition's or playlist's JSON.</summary>
/// <param name="Name">The name it is kept under ("narration"); for an item of a list, the list's name.</param>
/// <param name="Video">The video in a playlist (0-based), or null in a composition of its own.</param>
/// <param name="Scene">The scene (0-based), or null outside the scenes.</param>
public sealed record JsonPlace(string Name, int? Video, int? Scene)
{
    /// <summary>The whole way to it, with the names as they are written: "scenes[3].points[0].text".</summary>
    public string Path { get; init; } = "";

    /// <summary>"Video 2, scene 4: narration", or "title".</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        if (Video is { } v) parts.Add("video " + (v + 1).ToString(CultureInfo.InvariantCulture));
        if (Scene is { } s) parts.Add("scene " + (s + 1).ToString(CultureInfo.InvariantCulture));
        var where = string.Join(", ", parts);
        return where.Length == 0 ? Name : char.ToUpperInvariant(where[0]) + where[1..] + ": " + Name;
    }
}

/// <summary>
/// Changes text inside a composition's file without rewriting the rest of it: comments, the order of its settings and
/// how it is laid out all stay as the author wrote them.
/// </summary>
public static class JsonTextEdit
{
    private static readonly JsonSerializerOptions Written = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Asks <paramref name="change"/> about every text value; where it gives another text, that takes the value's place.
    /// Returns the new JSON and how many values changed.
    /// </summary>
    public static (string Json, int Changed) Replace(string json, Func<JsonPlace, string, string?> change)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var result = new MemoryStream(bytes.Length + 256);
        int copied = 0, changed = 0;
        foreach (var (start, end, place, text) in Texts(bytes))
        {
            if (change(place, text) is not { } now || now == text) continue;
            result.Write(bytes, copied, start - copied);
            result.Write(JsonSerializer.SerializeToUtf8Bytes(now, Written));
            copied = end;
            changed++;
        }
        result.Write(bytes, copied, bytes.Length - copied);
        return (Encoding.UTF8.GetString(result.GetBuffer(), 0, (int)result.Length), changed);
    }

    /// <summary>
    /// Sets one text value inside a top-level part ("brand", "accent"), where the part and the value are added when they
    /// are not there. The rest of the file stays as it is written.
    /// </summary>
    public static string Set(string json, string part, string name, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        string written = JsonSerializer.Serialize(value, Written);
        string Put(int start, int end, string text) => Encoding.UTF8.GetString(bytes, 0, start) + text + Encoding.UTF8.GetString(bytes, end, bytes.Length - end);
        try
        {
            int opened = -1;
            bool empty = true;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.StartObject && opened < 0) { opened = (int)reader.BytesConsumed; continue; }
                if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1) continue;
                empty = false;
                bool found = reader.ValueTextEquals(part);
                reader.Read();
                if (!found) { reader.Skip(); continue; }
                if (reader.TokenType != JsonTokenType.StartObject) return Put((int)reader.TokenStartIndex, (int)reader.BytesConsumed, $"{{ \"{name}\": {written} }}");
                int inside = (int)reader.BytesConsumed;
                bool bare = true;
                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    bare = false;
                    bool here = reader.ValueTextEquals(name);
                    reader.Read();
                    int start = (int)reader.TokenStartIndex;
                    reader.Skip();
                    if (here) return Put(start, (int)reader.BytesConsumed, written);
                }
                return Put(inside, inside, $" \"{name}\": {written}{(bare ? " " : ",")}");
            }
            if (opened < 0) throw new InvalidDataException("The composition is not a JSON object.");
            return Put(opened, opened, $"\n  \"{part}\": {{ \"{name}\": {written} }}{(empty ? "\n" : ",")}");
        }
        catch (JsonException ex) { throw JsonFault.Of("The composition", ex, json); }
    }

    /// <summary>
    /// Puts a value at a place ("scenes[3].translations.fr", "voice.name"), over the one that is there; what is missing on
    /// the way is added, and a list takes a new item at its end. The rest of the file stays as it is written.
    /// </summary>
    public static string Put(string json, string path, System.Text.Json.Nodes.JsonNode? value)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var steps = Steps(path);
        string Made(int from, string gap)
        {
            // What is missing on the way, from the inside out.
            var made = value?.DeepClone();
            for (int k = steps.Count - 1; k >= from; k--)
                made = steps[k].Name is { } name ? new System.Text.Json.Nodes.JsonObject { [name] = made } : new System.Text.Json.Nodes.JsonArray(made);
            if (made is null) return "null";
            string text = made.ToJsonString(Written);
            // Long ones go over several lines, set in as far as the line they start on.
            return text.Length <= 110 || gap.Length == 0 || made is System.Text.Json.Nodes.JsonValue ? text
                : made.ToJsonString(Spread).ReplaceLineEndings("\n").Replace("\n", "\n" + gap[(gap.LastIndexOf('\n') + 1)..], StringComparison.Ordinal);
        }
        string Spliced(int start, int end, string text) => Encoding.UTF8.GetString(bytes, 0, start) + text + Encoding.UTF8.GetString(bytes, end, bytes.Length - end);
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!reader.Read()) throw new InvalidDataException("The file is empty.");
            for (int k = 0; k < steps.Count; k++)
            {
                var (name, index) = steps[k];
                int opened = (int)reader.BytesConsumed;
                bool found = false;
                if (name is not null)
                {
                    if (reader.TokenType != JsonTokenType.StartObject) return Whole(ref reader, k);
                    int end = opened;
                    int? list = null;
                    while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                    {
                        var other = reader.GetString();
                        // Settings of a whole video or playlist are written before its scenes or videos.
                        if (k == 0 && other is "scenes" or "videos") list = (int)reader.TokenStartIndex;
                        bool here = string.Equals(other, name, StringComparison.OrdinalIgnoreCase);
                        reader.Read();
                        if (here) { found = true; break; }
                        reader.Skip();
                        end = (int)reader.BytesConsumed;
                    }
                    if (found) continue;
                    string gap = Gap(bytes, opened), entry = $"{JsonSerializer.Serialize(name, Written)}: {Made(k + 1, gap)}";
                    return list is { } before ? Spliced(before, before, entry + "," + (gap.Length > 0 ? gap : " ")) : Added(opened, end, (int)reader.TokenStartIndex, gap, entry);
                }
                if (reader.TokenType != JsonTokenType.StartArray) return Whole(ref reader, k);
                int at = 0, last = opened;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (at == index) { found = true; break; }
                    reader.Skip();
                    last = (int)reader.BytesConsumed;
                    at++;
                }
                if (found) continue;
                if (index > at) throw new InvalidDataException($"\"{path}\": the list has only {at} items.");
                string line = Gap(bytes, opened);
                return Added(opened, last, (int)reader.TokenStartIndex, line, Made(k + 1, line));
            }
            return Whole(ref reader, steps.Count);
        }
        catch (JsonException ex) { throw JsonFault.Of("The file", ex, Encoding.UTF8.GetString(bytes)); }

        // The value the reader stands at gives way to the new one.
        string Whole(ref Utf8JsonReader reader, int from)
        {
            int start = (int)reader.TokenStartIndex;
            reader.Skip();
            return Spliced(start, (int)reader.BytesConsumed, Made(from, ""));
        }

        // A new last item: after the last one (which ends at "end") and any comment on it, before the closing bracket.
        string Added(int opened, int end, int closing, string gap, string entry)
        {
            if (end == opened) return Spliced(opened, opened, gap.Length > 0 ? gap + entry : bytes[opened - 1] == (byte)'{' ? " " + entry + (closing == opened ? " " : "") : entry);
            var tail = Encoding.UTF8.GetString(bytes, end, closing - end);
            bool comma = CommaIn(tail);
            int turn = gap.Length > 0 ? tail.LastIndexOf('\n') : -1;
            if (turn > 0 && tail[turn - 1] == '\r') turn--;
            // Its closing bracket on a line of its own: what stands before that line (a comment) stays with the item it is about.
            string stays = turn >= 0 ? tail[..turn] : comma ? tail.TrimEnd() : "", after = turn >= 0 ? tail[turn..] : comma ? tail[tail.TrimEnd().Length..] : tail;
            return Spliced(end, closing, (comma ? "" : ",") + stays + (gap.Length > 0 ? gap : " ") + entry + after);
        }
    }

    private static readonly JsonSerializerOptions Spread = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };

    /// <summary>Whether a comma stands in what comes after a value, outside its comments.</summary>
    private static bool CommaIn(string tail)
    {
        for (int i = 0; i < tail.Length; i++)
        {
            if (tail[i] == ',') return true;
            if (tail[i] != '/' || i + 1 >= tail.Length) continue;
            int end = tail[i + 1] == '*' ? tail.IndexOf("*/", i + 2, StringComparison.Ordinal) + 1 : tail.IndexOf('\n', i);
            if (end <= i) return false;
            i = end;
        }
        return false;
    }

    /// <summary>The line break and the spaces after an opening bracket, when what is inside starts on a line of its own.</summary>
    private static string Gap(byte[] bytes, int from)
    {
        int i = from;
        while (i < bytes.Length && bytes[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') i++;
        var gap = Encoding.UTF8.GetString(bytes, from, i - from);
        return gap.Contains('\n', StringComparison.Ordinal) ? gap[..gap.IndexOf('\n', StringComparison.Ordinal)] + gap[gap.LastIndexOf('\n')..] : "";
    }

    /// <summary>"scenes[3].at" as its steps: a name, or a place in a list.</summary>
    private static List<(string? Name, int Index)> Steps(string path)
    {
        var steps = new List<(string?, int)>();
        foreach (var part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            int open = part.IndexOf('[', StringComparison.Ordinal);
            if (open != 0) steps.Add((open < 0 ? part : part[..open], -1));
            while (open >= 0)
            {
                int close = part.IndexOf(']', open);
                if (close < 0 || !int.TryParse(part.AsSpan(open + 1, close - open - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int index)) throw new ArgumentException($"\"{path}\" is not a place in a file.");
                steps.Add((null, index));
                open = part.IndexOf('[', close);
            }
        }
        return steps.Count > 0 ? steps : throw new ArgumentException("Give the place in the file.");
    }

    /// <summary>Every text value of the file with its place, in order.</summary>
    public static IReadOnlyList<(JsonPlace Place, string Text)> All(string json) => Texts(Encoding.UTF8.GetBytes(json)).Select(t => (t.Place, t.Text)).ToList();

    private static List<(int Start, int End, JsonPlace Place, string Text)> Texts(byte[] bytes)
    {
        var found = new List<(int, int, JsonPlace, string)>();
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        // Each level: the name it was opened under, and for a list the item it is at.
        var levels = new Stack<(string Name, int Item)>();
        string name = "";
        try
        {
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName: name = reader.GetString() ?? ""; continue;
                    case JsonTokenType.StartObject: levels.Push((Named(), -1)); continue;
                    case JsonTokenType.StartArray: levels.Push((Named(), 0)); continue;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray: levels.Pop(); Next(); continue;
                    case JsonTokenType.String:
                        found.Add(((int)reader.TokenStartIndex, (int)reader.BytesConsumed, Place(Named()), reader.GetString() ?? ""));
                        break;
                }
                Next();
            }
        }
        catch (JsonException ex) { throw JsonFault.Of("The file", ex, Encoding.UTF8.GetString(bytes)); }
        return found;

        // Inside a list, a value goes by the list's name.
        string Named() => levels.Count > 0 && levels.Peek().Item >= 0 ? levels.Peek().Name : name;
        void Next()
        {
            if (levels.Count > 0 && levels.Peek() is { Item: >= 0 } list) { levels.Pop(); levels.Push((list.Name, list.Item + 1)); }
        }
        JsonPlace Place(string at)
        {
            int? video = null, scene = null;
            foreach (var (n, item) in levels)
            {
                if (item < 0) continue;
                if (n == "scenes") scene = item;
                else if (n == "videos") video = item;
            }
            return new JsonPlace(at, video, scene) { Path = PathTo() };
        }
        // From the outermost level in: a level's name when it was opened under one, then its item when it is a list.
        string PathTo()
        {
            var way = new StringBuilder();
            bool inList = false;
            foreach (var (n, item) in levels.Reverse().Skip(1))
            {
                if (!inList) way.Append(way.Length > 0 ? "." : "").Append(n);
                if (item >= 0) way.Append('[').Append(item.ToString(CultureInfo.InvariantCulture)).Append(']');
                inList = item >= 0;
            }
            if (!inList) way.Append(way.Length > 0 ? "." : "").Append(name);
            return way.ToString();
        }
    }

    /// <summary>Settings whose text is not for viewers: files, kinds, colours and other choices from a list.</summary>
    private static readonly HashSet<string> NotWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "schema", "kind", "type", "template", "persona", "language", "code2", "image", "file", "cube", "logo", "sheet", "art", "tiles", "recording", "recordings",
        "narrationFile", "outputFile", "table", "icon", "layout", "cardLayout", "cardAnimation", "animation", "transition", "place", "corner", "style", "effect",
        "background", "background2", "accent", "color", "colour", "fill", "outline", "resolution", "easing", "backdrop", "codeWindow", "captionStyle", "keyboard", "mood",
        "drawing", "line",
    };

    /// <summary>
    /// Puts <paramref name="with"/> in place of <paramref name="find"/> in everything viewers read or hear (titles,
    /// narration, captions, code, labels), leaving file names and settings alone. Returns the new JSON and where.
    /// </summary>
    /// <param name="wholeWords">Only where it stands as a word of its own ("cat" is not found in "catalogue").</param>
    /// <param name="matchCase">Only where capitals are the same.</param>
    public static (string Json, IReadOnlyList<JsonPlace> Places) FindAndReplace(string json, string find, string with, bool wholeWords, bool matchCase)
    {
        if (find.Length == 0) throw new ArgumentException("Give the words to find.");
        var places = new List<JsonPlace>();
        var how = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var (made, _) = Replace(json, (place, text) =>
        {
            if (NotWords.Contains(place.Name)) return null;
            var sb = new StringBuilder();
            int from = 0;
            bool any = false;
            for (int i = text.IndexOf(find, how); i >= 0; i = text.IndexOf(find, i, how))
            {
                int end = i + find.Length;
                bool word = (i == 0 || !Letter(text[i - 1]) || !Letter(find[0])) && (end == text.Length || !Letter(text[end]) || !Letter(find[^1]));
                if (wholeWords && !word) { i++; if (i >= text.Length) break; continue; }
                sb.Append(text, from, i - from).Append(with);
                (from, i, any) = (end, end, true);
                if (i >= text.Length) break;
            }
            if (!any) return null;
            places.Add(place);
            return sb.Append(text, from, text.Length - from).ToString();
        });
        return (made, places);
    }

    private static bool Letter(char c) => char.IsLetterOrDigit(c) || c == '_';
}

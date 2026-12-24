using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

/// <summary>
/// What is wrong with a JSON file that somebody wrote by hand, said so that it is found and put right: the line (from 1, as
/// editors count), the setting it is about, and what is expected there.
/// </summary>
public static class JsonFault
{
    /// <summary>How such files are read: comments and a comma too many do no harm, a setting that is there twice does.</summary>
    public static readonly JsonDocumentOptions ByHand = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, AllowDuplicateProperties = false };

    private static readonly JsonReaderOptions Reading = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The settings in a file.</summary>
    /// <param name="what">What the file is, for the message: "The playlist".</param>
    /// <exception cref="InvalidDataException">It cannot be read; the message says where and why.</exception>
    public static JsonNode? Nodes(string json, string what)
    {
        try { return JsonNode.Parse(json, documentOptions: ByHand); }
        catch (JsonException ex) { throw Of(what, ex, json); }
    }

    /// <summary>The fault as an error that can be shown.</summary>
    /// <param name="json">The file as it was written.</param>
    /// <param name="type">
    /// What the settings were read as, when something was changed or added before they were read (a template, the playlist's
    /// defaults): the lines are then found by reading them once more as they were written. Null when they were read as they are.
    /// </param>
    /// <param name="under">Where in the file the part stands that was read ("videos[2]"); empty for the whole of it.</param>
    public static InvalidDataException Of(string what, JsonException fault, string json, Type? type = null, string under = "")
    {
        (string part, int above) = under.Length == 0 ? (json, 0)
            : (Look(() => JsonPatch.TextAt(json, under)) ?? "", (Look(() => JsonPatch.LineOf(json, under)) is { } first ? first : 1) - 1);
        bool found = type is null;
        if (type is not null && Again(part, type) is { } again) (fault, found) = (again, true);
        string said = fault.Message;
        foreach (var tail in new[] { " Path: ", " LineNumber: " })
            if (said.IndexOf(tail, StringComparison.Ordinal) is >= 0 and var end) said = said[..end];
        const string wrongKind = "The JSON value could not be converted to ";
        bool kind = said.StartsWith(wrongKind, StringComparison.Ordinal);
        // A reader of ours says what it wants in its own words, and the serializer adds where it was.
        bool ours = !kind && fault.Path is not null && !fault.Message.Contains(" LineNumber: ", StringComparison.Ordinal);
        if (!kind && !ours)
        {
            var (at, words) = Twice(json) ?? Syntax(said, Encoding.UTF8.GetBytes(json), fault);
            return new InvalidDataException($"{what} is not valid JSON. {Sentence(at, words)}", fault);
        }
        var steps = Steps((fault.Path ?? "").TrimStart('$', '.'));
        var place = found ? PlaceAt(Encoding.UTF8.GetBytes(part), fault, steps, kind) : null;
        string thing = Thing(place?.Steps ?? steps);
        string told = kind
            ? $"{(thing.Length == 0 ? "it" : thing)} must be {Wanted(said[wrongKind.Length..].TrimEnd('.', ' '), place?.Value)}"
            : (thing.Length == 0 ? "" : thing + ": ") + said;
        return new InvalidDataException($"{what} cannot be used as it is. {Sentence(place?.Line + above, told)}", fault);
    }

    private static readonly JsonSerializerOptions Once = new(VideoComposition.Json) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>The fault of a part of a file, read as it is written; null when it is fine by itself.</summary>
    private static JsonException? Again(string part, Type type)
    {
        try { JsonSerializer.Deserialize(part, type, Once); }
        catch (JsonException ex) { return ex; }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or NotSupportedException) { }
        return null;
    }

    /// <summary>
    /// The setting at which a reader stopped, the value that is written there, and its line. Where a reader of ours lets the serializer read a
    /// part of its value, path and position are counted from the beginning of that part: both together still belong to one place only.
    /// </summary>
    private static (List<(string? Name, int? Index)> Steps, string Value, int Line)? PlaceAt(byte[] text, JsonException fault, List<(string? Name, int? Index)> steps, bool kind)
    {
        (int lines, int column) = ((int)(fault.LineNumber ?? 0), (int)(fault.BytePositionInLine ?? 0));
        int at = OfLine(text, lines) + column;
        var reader = new Utf8JsonReader(text, Reading);
        // For a list the number of its item, for settings the last name; and where the list or the settings begin.
        var levels = new List<(string? Name, int Index, int From)>();
        bool Same(int from)
        {
            for (int i = 0; i < steps.Count; i++)
            {
                var (name, index, _) = levels[from + i];
                if (steps[i].Index is { } n ? name is not null || index != n : !string.Equals(name, steps[i].Name, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray) { levels.RemoveAt(levels.Count - 1); continue; }
                if (reader.TokenType == JsonTokenType.PropertyName) { levels[^1] = (reader.GetString(), -1, levels[^1].From); continue; }
                if (levels.Count > 0 && levels[^1].Name is null) levels[^1] = (null, levels[^1].Index + 1, levels[^1].From);
                int start = (int)reader.TokenStartIndex, end = (int)reader.BytesConsumed, own = levels.Count - steps.Count;
                if (own >= 0 && Same(own))
                {
                    int from = own < levels.Count ? levels[own].From : start;
                    bool here = own == 0 && (kind ? end == at : start < at)
                        || text.AsSpan(from, end - from).Count((byte)'\n') == lines && end - (lines == 0 ? from : from + OfLine(text.AsSpan(from), lines)) == column;
                    if (here) return (levels.Select(l => (l.Name, l.Name is null ? l.Index : (int?)null)).ToList(), Encoding.UTF8.GetString(text, start, end - start), LineAt(text, start));
                }
                if (reader.TokenType == JsonTokenType.StartObject) levels.Add(("", -1, start));
                else if (reader.TokenType == JsonTokenType.StartArray) levels.Add((null, -1, start));
            }
        }
        catch (JsonException) { }
        return null;
    }

    private static string Sentence(int? line, string words) =>
        (line is { } l ? $"Line {l.ToString(CultureInfo.InvariantCulture)}: {words}" : char.ToUpperInvariant(words[0]) + words[1..]) + (words[^1] is '.' or '?' or '!' ? "" : ".");

    private static T? Look<T>(Func<T?> find) { try { return find(); } catch (Exception ex) when (ex is InvalidDataException or JsonException) { return default; } }

    // ------------------------------------------------------------------------------------------------ values of the wrong kind

    /// <summary>"scenes[1].elements[0].at" in steps.</summary>
    private static List<(string? Name, int? Index)> Steps(string path)
    {
        var steps = new List<(string?, int?)>();
        for (int i = 0; i < path.Length;)
        {
            if (path[i] == '.') { i++; continue; }
            int end;
            if (path[i] != '[')
            {
                end = path.IndexOfAny(new[] { '.', '[' }, i);
                if (end < 0) end = path.Length;
                steps.Add((path[i..end], null));
            }
            else if (i + 1 < path.Length && path[i + 1] == '\'')
            {
                // A name with signs in it: ['C#'].
                end = path.IndexOf("']", i, StringComparison.Ordinal);
                end = end < 0 ? path.Length : end + 2;
                steps.Add((path[(i + 2)..Math.Max(i + 2, end - 2)], null));
            }
            else
            {
                end = path.IndexOf(']', i);
                end = end < 0 ? path.Length : end + 1;
                if (int.TryParse(path[(i + 1)..Math.Max(i + 1, end - 1)], CultureInfo.InvariantCulture, out int n)) steps.Add((null, n));
            }
            i = end;
        }
        return steps;
    }

    /// <summary>"seconds" (scene 2); a thing in a list is told by its number: "tags" 3.</summary>
    private static string Thing(List<(string? Name, int? Index)> own)
    {
        if (own.Count == 0) return "";
        static string Number(string? list, int index) =>
            (list is null ? "number" : list == "scenes" ? "scene" : $"\"{list}\"") + " " + (index + 1).ToString(CultureInfo.InvariantCulture);
        int last = own.Count - 1;
        string name;
        int before;
        if (own[last].Index is { } n) (name, before) = (Number(last > 0 ? own[last - 1].Name : null, n), last - 2);
        else (name, before) = ($"\"{own[last].Name}\"", last - 1);
        var inside = new List<string>();
        for (int i = 0; i <= before; i++)
            if (own[i].Index is { } k) inside.Add(Number(i > 0 ? own[i - 1].Name : null, k));
            else if (i + 1 > before || own[i + 1].Index is null) inside.Add($"in \"{own[i].Name}\"");
        return name + (inside.Count == 0 ? "" : " (" + string.Join(", ", inside) + ")");
    }

    /// <summary>What a setting must be, from the type it is read as, and what it is instead.</summary>
    private static string Wanted(string type, string? there)
    {
        string? value = there?.Trim();
        string? word = value is { Length: > 1 } && value[0] == '"' ? Look(() => JsonSerializer.Deserialize<string>(value)) : null;
        string instead = value switch
        {
            null or "" => "",
            _ when value[0] == '{' => ", not settings in { }",
            _ when value[0] == '[' => ", not a list",
            { Length: > 42 } => "",
            _ => $", not {value}",
        };
        while (Between(type, "System.Nullable`1[", "]") is { } inner) type = inner;
        if (type.EndsWith("[]", StringComparison.Ordinal) || type.StartsWith("System.Collections.Generic.List`1", StringComparison.Ordinal)
            || type.StartsWith("System.Collections.Generic.IReadOnlyList`1", StringComparison.Ordinal)) return "a list in [ ]" + instead;
        if (type.StartsWith("System.Collections.Generic.Dictionary`2", StringComparison.Ordinal)) return "names with their values in { }" + instead;
        switch (type)
        {
            case "System.Double" or "System.Single" or "System.Decimal": return "a number" + (word is not null && double.TryParse(word, CultureInfo.InvariantCulture, out _) ? " without quotes" : "") + instead;
            case "System.Int32" or "System.Int64" or "System.UInt32" or "System.Byte": return "a whole number" + (word is not null && int.TryParse(word, CultureInfo.InvariantCulture, out _) ? " without quotes" : "") + instead;
            case "System.Boolean": return "true or false" + (word is "true" or "false" ? " without quotes" : "") + instead;
            case "System.String": return "a text in double quotes" + instead;
        }
        if (typeof(JsonFault).Assembly.GetType(type) is { IsEnum: true } choice)
        {
            var names = Enum.GetNames(choice).Select(JsonNamingPolicy.KebabCaseLower.ConvertName).ToList();
            var near = word is null ? null : UnknownNames.Nearest(word, names);
            return "one of these: " + string.Join(", ", names) + instead + (near is null ? "" : $". Did you mean \"{near}\"?");
        }
        return "settings in { }" + instead;
    }

    private static string? Between(string text, string before, string after) =>
        text.StartsWith(before, StringComparison.Ordinal) && text.EndsWith(after, StringComparison.Ordinal) ? text[before.Length..^after.Length] : null;

    // ------------------------------------------------------------------------------------------------ what is not JSON

    /// <summary>The first setting that is there twice in the same place, if there is one before anything that cannot be read.</summary>
    private static (int? Line, string Words)? Twice(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var reader = new Utf8JsonReader(bytes, Reading);
        var levels = new Stack<Dictionary<string, int>>();
        try
        {
            while (reader.Read())
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject: levels.Push(new Dictionary<string, int>(StringComparer.Ordinal)); break;
                    case JsonTokenType.EndObject: levels.Pop(); break;
                    case JsonTokenType.PropertyName:
                        string name = reader.GetString()!;
                        int line = LineAt(bytes, (int)reader.TokenStartIndex);
                        if (levels.Peek().TryAdd(name, line)) break;
                        int first = levels.Peek()[name];
                        return (line, $"\"{Short(name)}\" is there twice{(first == line ? "" : $" (first on line {first.ToString(CultureInfo.InvariantCulture)})")}. Keep one of them");
                }
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>What was read before the fault: the last thing, and the brackets that are still open.</summary>
    private readonly record struct Before(int End, JsonTokenType Kind, int? Open);

    private static Before Read(byte[] text)
    {
        var reader = new Utf8JsonReader(text, Reading);
        var open = new Stack<int>();
        (int end, var kind) = (0, JsonTokenType.None);
        try
        {
            while (reader.Read())
            {
                (end, kind) = ((int)reader.BytesConsumed, reader.TokenType);
                if (kind is JsonTokenType.StartObject or JsonTokenType.StartArray) open.Push((int)reader.TokenStartIndex);
                else if (kind is JsonTokenType.EndObject or JsonTokenType.EndArray) open.Pop();
            }
        }
        catch (JsonException) { }
        return new Before(end, kind, open.Count > 0 ? open.Peek() : null);
    }

    private static (int? Line, string Words) Syntax(string said, byte[] text, JsonException fault)
    {
        bool Has(string part) => said.Contains(part, StringComparison.Ordinal);
        if (text.All(Blank)) return (null, "the file is empty");
        var before = Read(text);
        int at = Math.Clamp(OfLine(text, (int)(fault.LineNumber ?? 0)) + (int)(fault.BytePositionInLine ?? 0), 0, text.Length);
        int here = LineAt(text, at);
        char sign = at < text.Length ? (char)text[at] : '\0';
        bool letter = char.IsAsciiLetter(sign) || sign >= 0x80;

        if (Has("Expected depth to be zero") && before.Open is { } open)
            return (LineAt(text, open), $"this {(char)text[open]} is never closed: a {Closing(text[open])} is missing before the end of the file");
        if (Has("Expected end of string"))
            return (LineAt(text, Next(text, before.End)), "the text that begins here never ends: a double quote is missing");
        if (Has("comment") || sign is '#' or '/' && !Has("within a JSON string"))
            return (here, "a comment is written // up to the end of its line, or between /* and */");
        if (before.Kind == JsonTokenType.None && sign is not ('{' or '['))
            return (here, "the file must begin with { and end with }, with the settings in between");
        if (Has("maximum configured depth")) return (here, "there are too many things inside each other");
        if (Has("escapable character") || Has("hex digit"))
            return (here, "a backslash in a text stands for a special sign. Write folders with / (\"C:/pictures/a.png\"), or every backslash twice");
        if (Has("within a JSON string"))
            return sign == '\t' ? (here, "write a tab inside a text as \\t") : (LineAt(text, Next(text, before.End)), "a text must end on the line it begins on: a double quote is missing, or a new line in it has to be written as \\n");
        if (Has("Expected a ':'")) return (here, $"a colon is missing after {Quoted(text, at) ?? "the name"}");
        if (Has("without a matching open"))
            return (here, before.Open is { } inner ? $"this {sign} does not fit: the {(char)text[inner]} of line {LineAt(text, inner).ToString(CultureInfo.InvariantCulture)} must be closed with {Closing(text[inner])} first" : $"this {sign} closes nothing");
        if (Has("Expected end of data")) return (here, "there is something after the end: everything belongs inside the first { }");
        if (Has("invalid after a value"))
        {
            // "A "small" lesson": the text ends at the second quote, and the rest of it follows at once.
            if (at > 0 && text[at - 1] == '"' && sign is not ('"' or '{' or '[' or '}' or ']'))
                return (here, $"the text {Quoted(text, at)} ends too early. Write a quote inside a text as \\\"");
            if (sign == ':') return (here, "a colon belongs between a name and its value only");
            string after = Quoted(text, before.End) ?? (before.End > 0 && text[before.End - 1] is (byte)'}' or (byte)']' ? "the " + (char)text[before.End - 1] : "the value");
            return (LineAt(text, Math.Max(0, before.End - 1)), $"a comma is missing after {after}{(LineAt(text, before.End) == here ? "" : ", at the end of the line")}");
        }
        if (sign == '\'') return (here, "names and texts stand in double quotes (\"), not in single ones");
        if (Has("start of a property name"))
        {
            if (sign == ',') return (here, "there is a comma too many");
            if (char.IsAsciiDigit(sign) && Last(text, at) == ',') return (here, "a number is written with a point, not with a comma: 1.5");
            if (letter) return (here, $"the name {Word(text, at)} must stand in double quotes");
            return (here, "the name of a setting is expected here, in double quotes");
        }
        if (Has("start of a value") || Has("JSON literal"))
        {
            if (sign is ',' or '}' or ']' && before.Kind == JsonTokenType.PropertyName) return (here, $"the value of {Quoted(text, Colon(text, before.End)) ?? "this setting"} is missing");
            if (sign == ',') return (here, "there is a comma too many");
            if (sign is '+' or '.') return (here, "a number begins with a digit or with a minus sign: 0.5, -3");
            int word = at;
            while (word > 0 && char.IsAsciiLetter((char)text[word - 1])) word--;
            if (letter || word < at) return (here, $"{Word(text, word)} is not written right: a text stands in double quotes; true, false and null do not");
            return (here, "a value is expected here: a text in double quotes, a number, true, false, a list in [ ] or settings in { }");
        }
        if (Has("number") || Has("leading zero"))
            return (here, "this number is not written right: 1.5, 0.25 and -3 are, without a unit behind them");
        return (here, said);
    }

    private static bool Blank(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
    private static char Closing(byte open) => open == '{' ? '}' : ']';
    private static int LineAt(byte[] text, int at) => text.AsSpan(0, Math.Clamp(at, 0, text.Length)).Count((byte)'\n') + 1;

    /// <summary>Where a line begins, counted from 0.</summary>
    private static int OfLine(ReadOnlySpan<byte> text, int line)
    {
        int at = 0;
        for (; line > 0; line--)
        {
            int next = text[at..].IndexOf((byte)'\n');
            if (next < 0) break;
            at += next + 1;
        }
        return at;
    }

    /// <summary>Where the next thing begins, past spaces and the comma.</summary>
    private static int Next(byte[] text, int from)
    {
        while (from < text.Length && (Blank(text[from]) || text[from] == ',')) from++;
        return from;
    }

    /// <summary>The last sign before a place that is no space.</summary>
    private static char Last(byte[] text, int at)
    {
        while (--at >= 0) if (!Blank(text[at])) return (char)text[at];
        return '\0';
    }

    /// <summary>The end of the name whose colon was read already.</summary>
    private static int Colon(byte[] text, int end)
    {
        while (end > 0 && (Blank(text[end - 1]) || text[end - 1] == ':')) end--;
        return end;
    }

    /// <summary>The text in quotes that ends here (spaces do not count), cut when it is long; null when something else does.</summary>
    private static string? Quoted(byte[] text, int end)
    {
        while (end > 0 && Blank(text[end - 1])) end--;
        if (end < 2 || text[end - 1] != '"') return end > 0 && char.IsAsciiDigit((char)text[end - 1]) ? Word(text, end - 1) : null;
        int from = end - 2;
        while (from > 0 && (text[from] != '"' || text[from - 1] == '\\')) from--;
        return $"\"{Short(Encoding.UTF8.GetString(text, from + 1, end - from - 2))}\"";
    }

    /// <summary>The word or number around a place.</summary>
    private static string Word(byte[] text, int at)
    {
        static bool Part(byte b) => char.IsAsciiLetterOrDigit((char)b) || b is (byte)'_' or (byte)'-' or (byte)'.' or >= 0x80;
        int from = at, to = at;
        while (from > 0 && Part(text[from - 1])) from--;
        while (to < text.Length && Part(text[to])) to++;
        return Short(Encoding.UTF8.GetString(text, from, to - from));
    }

    private static string Short(string text)
    {
        text = text.ReplaceLineEndings(" ");
        return text.Length <= 32 ? text : text[..30].TrimEnd() + "…";
    }
}

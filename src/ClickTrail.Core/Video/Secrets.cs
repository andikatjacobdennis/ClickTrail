using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ClickTrail.Core.Text;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>
    /// Secrets of this scene: names ("DB_PASSWORD"), or a name with its value. What follows a name in code, in a console or
    /// in a setting is drawn as dots, and so is the value wherever it stands. The whole video can have such a list too.
    /// </summary>
    [JsonConverter(typeof(SecretListConverter))] public List<Secret>? Secrets { get; set; }
}

/// <summary>
/// Something nobody may see: its name is shown, its value never. The value is only needed when it stands somewhere without
/// its name; it is taken out of the video as soon as that is read, and never written again.
/// </summary>
public sealed class Secret
{
    public string? Name { get; set; }
    public string? Value { get; set; }
    /// <summary>The value, for as long as the video is in memory: what comes in later (a block, a console's file) is looked through too.</summary>
    internal string? Kept { get; set; }
    /// <summary>What is wrong with it, as it was read.</summary>
    internal string? Wrong { get; set; }
}

/// <summary>Secrets as they are written: "DB_PASSWORD", a list of names, { "DB_PASSWORD": "value" }, or { "name": …, "value": … } in a list. Only names are written back.</summary>
public sealed class SecretListConverter : JsonConverter<List<Secret>>
{
    public override List<Secret>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        const string how = "Secrets are a list of names: [\"DB_PASSWORD\"], or names with their values: { \"DB_PASSWORD\": \"…\" }.";
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String) return new() { new Secret { Name = reader.GetString() } };
        var made = new List<Secret>();
        if (reader.TokenType == JsonTokenType.StartObject) { foreach (var (name, value) in Map(ref reader, how)) made.Add(new Secret { Name = name, Value = value }); return made; }
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException(how);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.String) { made.Add(new Secret { Name = reader.GetString() }); continue; }
            if (reader.TokenType == JsonTokenType.Null) continue;
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException(how);
            var parts = Map(ref reader, how);
            if (parts.Any(p => p.Name.Equals("name", StringComparison.OrdinalIgnoreCase) || p.Name.Equals("value", StringComparison.OrdinalIgnoreCase)))
                made.Add(new Secret
                {
                    Name = parts.FirstOrDefault(p => p.Name.Equals("name", StringComparison.OrdinalIgnoreCase)).Value,
                    Value = parts.FirstOrDefault(p => p.Name.Equals("value", StringComparison.OrdinalIgnoreCase)).Value,
                });
            else made.AddRange(parts.Select(p => new Secret { Name = p.Name, Value = p.Value }));
        }
        return made;
    }

    private static List<(string Name, string? Value)> Map(ref Utf8JsonReader reader, string how)
    {
        var one = new TextConverter();
        var parts = new List<(string, string?)>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString() ?? "";
            reader.Read();
            if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) throw new JsonException(how);
            parts.Add((name, one.Read(ref reader, typeof(string), JsonSerializerOptions.Default)));
        }
        return parts;
    }

    public override void Write(Utf8JsonWriter writer, List<Secret> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var s in value) if (s.Name is { Length: > 0 } name) writer.WriteStringValue(name);
        writer.WriteEndArray();
    }
}

/// <summary>
/// Takes the values of secrets out of a video, as soon as it is read and again when blocks and files have come in: from then
/// on every picture, caption, handout, report and file made from it has the dots, because nothing else is there any more.
/// The author's own file, and the versions kept of it on this computer, stay as they were written.
/// </summary>
internal static partial class SecretText
{
    /// <summary>What stands in place of a value: always as many, so that they do not tell how long it is.</summary>
    public const string Dots = "••••••••";
    private const int Shortest = 4;

    /// <summary>Texts that are read out: a value in them becomes the secret's name.</summary>
    private static readonly HashSet<string> Spoken = new(StringComparer.Ordinal) { "Narration", "Translations", "Description" };
    /// <summary>Where files are named: a path is not shown, and has to stay as it is to be found.</summary>
    private static readonly HashSet<string> Paths = new(StringComparer.Ordinal)
    {
        "Image", "Image2", "File", "NarrationFile", "OutputFile", "Recording", "Recordings", "Logo", "Cube", "Table", "Clip", "Use", "Sheet", "Tiles", "Backdrop", "Art", "Schema", "Bump", "Normal", "Pictures",
        "Pointer", "Room",
    };

    public static void Hide(VideoComposition c)
    {
        var all = (c.Secrets ?? new()).Concat(c.Scenes.SelectMany(Of)).ToList();
        if (all.Count == 0) return;
        foreach (var s in all) Take(s);
        // A value is hidden everywhere; a name only where its own list counts.
        var values = all.Where(s => s.Kept is not null && s.Wrong is null).ToList();
        IReadOnlyList<string> Names(IEnumerable<Secret>? list) => (list ?? Array.Empty<Secret>()).Select(s => s.Name?.Trim() ?? "").Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var whole = Names(c.Secrets);
        var rules = new Rules(values, whole);
        var scenes = c.Scenes;
        Walk(c, (owner, name, value) => ReferenceEquals(value, scenes) ? null : rules.Of(owner, name, value));
        foreach (var scene in scenes)
        {
            var named = Of(scene).ToList();
            var own = named.Count > 0 ? new Rules(values, whole.Concat(Names(named)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()) : rules;
            Walk(scene, own.Of);
            foreach (var step in scene.Steps)
            {
                step.Hide = text => own.Text(text, "Output");
                // A console's lines that are kept in a file: when a secret is in them, the video keeps the lines without it, not the file.
                if (step.Output is null && step.OutputFile is { Length: > 0 } file && Path.IsPathFullyQualified(file) && File.Exists(file) && Kept(file) is { } raw && own.Text(raw, "Output") is var safe && safe != raw)
                {
                    step.Output = safe.Split('\n').ToList();
                    step.OutputFile = null;
                }
            }
        }
    }

    /// <summary>The secrets a scene names: its own, and those its services are given.</summary>
    private static IEnumerable<Secret> Of(Scene scene) => (scene.Secrets ?? new()).Concat(scene.Services?.Boxes?.SelectMany(b => b?.Secrets ?? new()) ?? Array.Empty<Secret>());

    /// <summary>What is wrong with a video's secrets.</summary>
    public static IEnumerable<string> Problems(VideoComposition c)
    {
        foreach (var s in c.Secrets ?? new()) if (s.Wrong is { } wrong) yield return $"\"secrets\": {wrong}";
        for (int i = 0; i < c.Scenes.Count; i++)
            foreach (var s in c.Scenes[i].Secrets ?? new()) if (s.Wrong is { } wrong) yield return $"Scene {i + 1}: \"secrets\": {wrong}";
    }

    private static string? Kept(string file)
    {
        try { return File.ReadAllText(file).Replace("\r\n", "\n"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Its value leaves the video: what stays is in memory only.</summary>
    private static void Take(Secret s)
    {
        string? value = s.Value?.Trim();
        s.Value = null;
        if (string.IsNullOrWhiteSpace(s.Name) && string.IsNullOrEmpty(value) && s.Kept is null) s.Wrong ??= "each needs its \"name\" (\"DB_PASSWORD\").";
        if (string.IsNullOrEmpty(value) || value == Dots) return;
        s.Kept = value;
        if (value.Length < Shortest) s.Wrong = $"the value of {(s.Name is { Length: > 0 } name ? $"\"{name}\"" : "one")} has fewer than {Shortest} letters, and would be found in other words: give only its name.";
    }

    // ------------------------------------------------------------------ what is hidden in a text

    /// <summary>Texts that are sentences: "Password: use a strong one" is not a value there.</summary>
    private static readonly HashSet<string> Prose = new(StringComparer.Ordinal)
    {
        "Title", "Subtitle", "Kicker", "Text", "Points", "Note", "Notes", "Question", "Answer", "Options", "Explanation", "Caption", "Label", "Labels", "Meaning", "Subject", "Body", "Headline", "Quote", "Summary",
    };
    /// <summary>Words of a program that stand where a value could: the name is a variable there, or the parameter of a type.</summary>
    private static readonly HashSet<string> Program = new(StringComparer.Ordinal)
    {
        "null", "true", "false", "None", "nil", "undefined", "new", "await", "string", "String", "str", "text", "number", "int", "bool", "boolean", "any", "object", "char", "varchar", "bytes", "byte", "SecureString", "unknown",
    };

    internal sealed partial class Rules
    {
        private readonly List<(string Value, string Spoken)> _values = new();
        private readonly List<string> _names;
        private readonly List<(string Name, Regex Rule)> _after = new();

        public Rules(IEnumerable<Secret> values, IReadOnlyList<string> names)
        {
            foreach (var s in values)
            {
                string said = s.Name is { Length: > 0 } name ? name : "the secret";
                // One that has several lines (a key) is hidden line by line; and as it is written in an address, in JSON and in Base64.
                foreach (var line in s.Kept!.Split('\n').Select(l => l.Trim()).Where(l => l.Length >= Shortest).Append(s.Kept.Replace("\r", "")))
                {
                    string coded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(line));
                    foreach (var form in new[] { line, Uri.EscapeDataString(line), JsonEncodedText.Encode(line).ToString(), coded, coded.TrimEnd('=') }.Distinct()) _values.Add((form, said));
                }
            }
            _values.Sort((a, b) => b.Value.Length.CompareTo(a.Value.Length));
            _names = names.ToList();
            const string quoted = """"
                (?:"""(?<v>[^"\n]+)"""|\\"(?<v>[^"\n]*?)\\"|(?:[$@fFrRbBuU]{1,2}(?=["']))?(?:"(?<v>(?:[^"\\\n]|\\.)*)"|'(?<v>[^'\n]*)'|`(?<v>[^`\n]*)`))
                """";
            // Where the value comes from, not the value: ${NAME}, $(name), {{ name }}, %NAME%, <name>, $env:NAME, $NAME.
            const string elsewhere = """(?<ref>["']?(?:\$\{\{.*?\}\}|\$\{[^}\n]*\}|\$\([^)\n]*\)|\{\{.*?\}\}|%\w+%|<[^<>\s]+>|\$env:\w+|(?-i:\$[A-Z_][A-Z0-9_]*\b))["']?)""";
            const string bare = """(?<v>(?<bare>[^\s"'`;,&|)\]}\\]+))""";
            const string start = """(?<![\w\-])""", end = """\\?["']?\]?""", space = """[ \t]*""";
            foreach (var name in _names)
            {
                string n = Regex.Escape(name);
                void Rule(string pattern) => _after.Add((name, new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Multiline, PatternTime.Span)));
                // --password value
                if (name.StartsWith('-')) { Rule($"{start}{n}(?:\\s*=\\s*|[ \\t]+)(?:{elsewhere}|{quoted}|{bare})"); continue; }
                // NAME=value, NAME: value, "NAME": "value", ["NAME"] = "value", name: Type = "value", name ?? "value"
                Rule($"{start}{n}{end}(?<gap>{space}(?:=>|:=|(?::{space}[\\w.<>?]+{space})?=(?![=>~])|:(?!:)|\\?\\?=?|\\|\\|){space})(?<scheme>(?:Bearer|Basic|Token)[ \\t]+)?(?:{elsewhere}|{quoted}|{bare})");
                // PASSWORD 'value', NAME" value="value", <NAME>value</NAME>
                Rule($"{start}{n}(?:[ \\t]+|\\\\?[\"'][ \\t]+value{space}={space})(?:{elsewhere}|{quoted})");
                Rule($"<{n}>(?:{elsewhere}|(?<v>[^<\\n]+))</");
                // Set("NAME", "value"), and "name": "NAME", "value": "value" on one line or two
                Rule($"(?<=\\({space}\\\\?[\"']){n}\\\\?[\"']{space},{space}(?:{elsewhere}|{quoted})");
                Rule($"{start}{n}\\\\?[\"']?{space}(?:,{space}\\n?|\\n){space}\\\\?[\"']?value\\\\?[\"']?{space}[:=]{space}(?:{elsewhere}|{quoted}|{bare})");
                // setx NAME value, set NAME --body value, and lists of a console: NAME   value
                Rule($"\\b(?:setx|setenv)[ \\t]+{n}[ \\t]+(?:{elsewhere}|{quoted}|{bare})");
                Rule($"{start}{n}[ \\t]+(?:--body|--value|-b|-v)(?:=|[ \\t]+)(?:{elsewhere}|{quoted}|{bare})");
                if (name.Any(char.IsLetter) && name == name.ToUpperInvariant()) Rule($"^[ \\t]*(?-i:{n})(?:\\t+|[ ]{{2,}})(?:{elsewhere}|{quoted}|{bare})");
            }
        }

        /// <summary>A property's value as it may stay.</summary>
        /// <param name="owner">What it belongs to: a pair's value is a secret when its name is one, and so are the cells under (or beside) such a name.</param>
        public object? Of(object owner, string property, object? value)
        {
            List<string>? Beside(string name) => property == name ? null : owner.GetType().GetProperty(name) is { } p && typeof(List<string>).IsAssignableFrom(p.PropertyType) ? p.GetValue(owner) as List<string> : null;
            if (property == "Value" && value is string { Length: > 0 } pair && !Reference(pair) && new[] { "Key", "Name" }.Any(n => owner.GetType().GetProperty(n) is { } p && p.PropertyType == typeof(string) && Named(p.GetValue(owner) as string))) return Dots;
            if (Paths.Contains(property) && value is string or List<string>) return value;
            switch (value)
            {
                case string text: return Text(text, property);
                case List<string> lines:
                {
                    // Together: a name can stand on one line and its value on the next.
                    var safe = lines.Any(l => l is null || l.Contains('\n')) ? Array.Empty<string>() : Text(string.Join("\n", lines), property).Split('\n');
                    for (int i = 0; i < lines.Count; i++) lines[i] = safe.Length == lines.Count ? safe[i] : Text(lines[i] ?? "", property);
                    return lines;
                }
                case List<List<string>> rows:
                {
                    var (columns, names) = (Beside("Columns"), Beside("Rows"));
                    for (int r = 0; r < rows.Count; r++) Row(rows[r], columns, names is not null && r < names.Count && Named(names[r]));
                    return rows;
                }
                case Dictionary<string, string> map:
                    foreach (var key in map.Keys.ToList()) map[key] = !Spoken.Contains(property) && Named(key) && map[key] is { Length: > 0 } set && !Reference(set) ? Dots : Text(map[key] ?? "", property);
                    return map;
                case TableScene table: Table(table); return table;
                default: return value;
            }
        }

        private bool Named(string? text) => text is not null && _names.Contains(text.Trim(), StringComparer.OrdinalIgnoreCase);

        /// <summary>A table's row: the cell after a name is its value, and so is every cell of a column with such a name.</summary>
        private void Row(List<string>? row, List<string>? columns, bool all)
        {
            for (int i = 0; i < row?.Count; i++)
            {
                if (row[i] is not { Length: > 0 } cell) continue;
                bool secret = all || i > 0 && Named(row[i - 1]) || columns is not null && i < columns.Count && Named(columns[i]);
                row[i] = secret && !Reference(cell) ? Dots : Text(cell, "");
            }
        }

        /// <summary>A place where the value comes from (${NAME}), not the value.</summary>
        private static bool Reference(string text) => Regex.IsMatch(text.Trim(), """^(?:\$\{\{.*\}\}|\$\{[^}]*\}|\$\([^)]*\)|\{\{.*\}\}|%\w+%|<[^<>\s]+>)$""", RegexOptions.CultureInvariant);

        public string Text(string text, string property)
        {
            if (text.Length == 0) return text;
            bool spoken = Spoken.Contains(property), prose = Prose.Contains(property);
            foreach (var (value, said) in _values) if (text.Contains(value, StringComparison.Ordinal)) text = text.Replace(value, spoken ? said : Dots, StringComparison.Ordinal);
            // What is read out has sentences only: a name before a colon is no setting there.
            if (spoken) return text;
            foreach (var (name, rule) in _after)
            {
                if (!text.Contains(name, StringComparison.OrdinalIgnoreCase)) continue;
                string now = text;
                // Better nothing of a text that cannot be looked through than a secret.
                text = PatternTime.Twice(() => After(rule, now, prose), () => Dots);
            }
            return text;
        }

        /// <summary>A text without the values that a rule finds in it.</summary>
        private string After(Regex rule, string text, bool prose)
        {
            var made = new System.Text.StringBuilder();
            int done = 0;
            for (var m = rule.Match(text); m.Success; m = rule.Match(text, Math.Max(done, m.Index + 1)))
            {
                if (m.Groups["ref"].Success || m.Groups["v"] is not { Success: true, Length: > 0 } v || v.Value == Dots || Named(v.Value)) continue;
                int to = v.Index + v.Length;
                if (m.Groups["bare"].Success)
                {
                    int line = text.IndexOf('\n', to);
                    string gap = m.Groups["gap"].Value, rest = text[to..(line < 0 ? text.Length : line)];
                    if (!m.Groups["scheme"].Success && Code(v.Value, gap, rest)) continue;
                    if (gap.TrimEnd().EndsWith(':') && gap.EndsWith(' ') && Regex.IsMatch(rest, @"^[ \t]+[^\s#]"))
                    {
                        // After a colon and a space the value goes on to the end of the line; in a sentence it is no value.
                        if (prose) continue;
                        to += (Regex.Match(rest, @"^(?:(?![ \t]\#)[^""'`,}\]])*") is { Success: true } more ? more.Value.TrimEnd().Length : 0);
                    }
                }
                made.Append(text, done, v.Index - done).Append(Dots);
                done = to;
            }
            return done == 0 ? text : made.Append(text, done, text.Length - done).ToString();
        }

        /// <summary>Something of the program after the name ("password = ReadPassword();", "password: string"), not a value written there.</summary>
        private static bool Code(string value, string gap, string rest)
        {
            char next = rest.Length > 0 ? rest[0] : '\n';
            if (gap.Contains("=>") || gap.Contains('?') || gap.Contains('|') || value.Contains('(') || value.Contains('[') || next is '(' or '[' || Program.Contains(value.TrimEnd('?'))) return true;
            bool word = value.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '.') && !char.IsDigit(value[0]);
            return word && gap.EndsWith(' ') && (next == ';' || value.Contains('.') && !value.Any(char.IsDigit));
        }
    }

    // ------------------------------------------------------------------ every text of a video

    private static readonly ConcurrentDictionary<Type, IReadOnlyList<PropertyInfo>> Known = new();

    /// <summary>Goes through a video's own objects and lets each value be replaced (null: it is not gone into).</summary>
    private static void Walk(object root, Func<object, string, object?, object?> change)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Go(object? at, string name)
        {
            if (at is null or string || at.GetType().IsValueType || at is Delegate || !seen.Add(at)) return;
            if (at is IDictionary map) { foreach (var v in map.Values) Go(v, name); return; }
            if (at is IEnumerable list) { foreach (var v in list) { if (v is string || v?.GetType().IsValueType == true) return; Go(v, name); } return; }
            if (at.GetType().Namespace != typeof(Secret).Namespace) return;
            foreach (var p in Known.GetOrAdd(at.GetType(), t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                         .Where(p => p.CanRead && p.SetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always }
                             && !p.PropertyType.IsPrimitive && !p.PropertyType.IsEnum && Nullable.GetUnderlyingType(p.PropertyType) is null).ToList()))
            {
                var value = p.GetValue(at);
                if (value is null) continue;
                var now = change(at, p.Name, value);
                if (now is null) continue;
                if (!ReferenceEquals(now, value) && now is string) p.SetValue(at, now);
                Go(now, p.Name);
            }
        }
        Go(root, "");
    }
}

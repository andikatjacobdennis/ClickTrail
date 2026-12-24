using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClickTrail.Core.Video;

namespace ClickTrail.Core.Studio;

/// <summary>How a setting is filled in: words, a number, yes or no, one of a list, a colour, a file, a moment, or a part of its own written as text.</summary>
public enum SettingKind { Text, Number, YesNo, Choice, Colour, File, Moment, Part }

/// <summary>One setting of a part of a video, as a form shows it.</summary>
/// <param name="Value">What the file says, as text; null when it says nothing.</param>
/// <param name="Usual">What it is when the file says nothing.</param>
public sealed record Setting(string Name, SettingKind Kind, string? Value, string? Usual, IReadOnlyList<string> Choices, string? About, double? Least, double? Most)
{
    /// <summary>Its name as people read it ("Pause after").</summary>
    public string Label => SettingsBook.Spaced(Name);
    public bool Given => Value is not null;
}

/// <summary>
/// Every setting there is, for a form in the editor: read from the same schema file that describes compositions for other
/// programs, so the form, the schema and the guide never say different things.
/// </summary>
public static class SettingsBook
{
    private static readonly Lazy<JsonObject?> Schema = new(() =>
    {
        using var file = typeof(SettingsBook).Assembly.GetManifestResourceStream("clicktrail.video.v1.json");
        return file is null ? null : JsonNode.Parse(file) as JsonObject;
    });

    private static readonly HashSet<string> Files = new(StringComparer.Ordinal) { "image", "file", "clip", "logo", "narrationFile", "photo", "picture", "recording", "audio", "signer", "lut" };

    /// <summary>The settings of a part of the video: "" for the video itself, "scenes[2]", "scenes[2].elements[0]", "voice".</summary>
    public static IReadOnlyList<Setting> Of(JsonObject composition, string path)
    {
        if (Part(path) is not { } part || Below(part, "properties") is not { } properties) return Array.Empty<Setting>();
        var here = (path.Length == 0 ? composition : StudioEdits.Find(composition, path)) as JsonObject;
        var made = new List<Setting>();
        foreach (var (name, told) in properties)
        {
            if (name is "schema" or "$schema" || told is null || path.Length == 0 && name == "scenes") continue;
            var value = here?[name];
            var (kind, choices) = KindOf(name, told);
            // What is written another way than the form can show ("a word" where a number is usual) is shown as it is.
            if (value is not null && !Fits(kind, value)) kind = SettingKind.Part;
            var meant = Meant(told);
            made.Add(new Setting(name, kind, value is null ? null : Text(value), Text(told["default"] ?? meant["default"]), choices, (string?)told["description"] ?? (string?)meant["description"], Number(meant["minimum"]), Number(meant["maximum"])));
        }
        return made;
    }

    /// <summary>Writes a setting from what was typed; nothing typed takes it out. Throws an <see cref="ArgumentException"/> that says what is wrong.</summary>
    public static void Set(JsonObject composition, string path, Setting setting, string? typed)
    {
        if (path.Length > 0 && StudioEdits.Find(composition, path) is null && Regex.IsMatch(path, @"^\w+$")) composition[path] = new JsonObject();
        if ((path.Length == 0 ? composition : StudioEdits.Find(composition, path)) is not JsonObject part) throw new ArgumentException("That part of the video is not there any more.");
        typed = typed?.Trim();
        if (string.IsNullOrEmpty(typed)) { part.Remove(setting.Name); return; }
        part[setting.Name] = Read(setting, typed);
    }

    private static JsonNode? Read(Setting s, string typed)
    {
        switch (s.Kind)
        {
            case SettingKind.Number:
                if (!Read(typed, out double n)) throw new ArgumentException($"{s.Label} must be a number.");
                if (n < s.Least || n > s.Most) throw new ArgumentException($"{s.Label} must be " + (s.Least is { } a && s.Most is { } b ? $"from {Shown(a)} to {Shown(b)}." : s.Least is { } least ? $"{Shown(least)} or more." : $"{Shown(s.Most!.Value)} or less."));
                return n == Math.Floor(n) && Math.Abs(n) < 1e9 ? JsonValue.Create((long)n) : JsonValue.Create(n);
            case SettingKind.YesNo: return JsonValue.Create(typed.Equals("true", StringComparison.OrdinalIgnoreCase) || typed.Equals("yes", StringComparison.OrdinalIgnoreCase));
            // A moment is a time in seconds, or a word that is said.
            case SettingKind.Moment when !typed.StartsWith('{'): return Read(typed, out double at) ? JsonValue.Create(at) : JsonValue.Create(typed);
            case SettingKind.Moment or SettingKind.Part:
                try { return JsonNode.Parse(typed, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
                catch (JsonException) when (s.Kind == SettingKind.Part && !typed.StartsWith('{') && !typed.StartsWith('[')) { return JsonValue.Create(typed); }
                catch (JsonException ex) { throw new ArgumentException($"{s.Label} cannot be read: {ex.Message}"); }
            default: return JsonValue.Create(typed);
        }
    }

    private static bool Read(string typed, out double n) => double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out n) || double.TryParse(typed, NumberStyles.Float, CultureInfo.CurrentCulture, out n);
    private static string Shown(double n) => n.ToString("0.####", CultureInfo.InvariantCulture);
    private static double? Number(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    private static string? Text(JsonNode? n) => n switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? "true" : "false",
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => v.ToJsonString(),
        _ => JsonPatch.Written(n, ""),
    };

    private static bool Fits(SettingKind kind, JsonNode value) => kind switch
    {
        SettingKind.Number => value.GetValueKind() == JsonValueKind.Number,
        SettingKind.YesNo => value.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
        SettingKind.Moment or SettingKind.Part => true,
        SettingKind.Text => value.GetValueKind() is JsonValueKind.String,
        _ => value.GetValueKind() == JsonValueKind.String,
    };

    private static (SettingKind, IReadOnlyList<string>) KindOf(string name, JsonNode told)
    {
        var none = Array.Empty<string>();
        if ((string?)told["$ref"] is { } named)
        {
            if (named.EndsWith("/moment", StringComparison.Ordinal)) return (SettingKind.Moment, none);
            if (named.EndsWith("/colour", StringComparison.Ordinal)) return (SettingKind.Colour, none);
        }
        var meant = Meant(told);
        if (meant["enum"] is JsonArray choices) return (SettingKind.Choice, choices.Select(c => Text(c) ?? "").ToList());
        return (meant["type"] is JsonValue v && v.TryGetValue<string>(out var type) ? type : null) switch
        {
            "number" or "integer" => (SettingKind.Number, none),
            "boolean" => (SettingKind.YesNo, none),
            "string" when Files.Contains(name) => (SettingKind.File, none),
            "string" => (SettingKind.Text, none),
            _ => (SettingKind.Part, none),
        };
    }

    // ------------------------------------------------------------------ finding the way in the schema

    /// <summary>The piece of the schema that tells of a part of the video.</summary>
    private static JsonNode? Part(string path)
    {
        JsonNode? at = Schema.Value;
        foreach (Match step in Regex.Matches(path, @"(?<name>[^.\[\]]+)|\[(?<item>\d+)\]"))
        {
            if (at is null) return null;
            at = step.Groups["item"].Success ? BelowNode(at, "items") : Below(at, "properties")?[step.Groups["name"].Value] ?? BelowNode(at, "additionalProperties");
        }
        return at;
    }

    private static JsonNode Meant(JsonNode node) => node is JsonObject o && (string?)o["$ref"] is { } named && Schema.Value?["$defs"]?[named[(named.LastIndexOf('/') + 1)..]] is { } part ? Meant(part) : node;

    private static JsonObject? Below(JsonNode node, string key) => BelowNode(node, key) as JsonObject;

    private static JsonNode? BelowNode(JsonNode node, string key)
    {
        node = Meant(node);
        if (node is not JsonObject o) return null;
        if (o[key] is JsonObject below) return below;
        return (o["anyOf"] ?? o["oneOf"]) is JsonArray ways ? ways.Select(w => BelowNode(w!, key)).FirstOrDefault(x => x is not null) : null;
    }

    /// <summary>A setting's name as people read it: "pauseAfter" is "Pause after".</summary>
    public static string Spaced(string name)
    {
        var words = Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }
}

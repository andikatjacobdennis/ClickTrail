using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The schema files name every setting there is and none that is not there. To add what is missing, with the words of
/// the code's own comments: build ClickTrail.Core with GenerateDocumentationFile, then run
/// <see cref="Every_setting_is_in_its_schema"/> with CT_SCHEMA_XML set to that file and CT_SCHEMA_DIR to docs/schema.
/// </summary>
public sealed class SchemaTests
{
    [Theory]
    [InlineData("clicktrail.video.v1.json", typeof(VideoComposition))]
    [InlineData("clicktrail.playlist.v1.json", typeof(VideoPlaylist))]
    public void Every_setting_is_in_its_schema(string file, Type type)
    {
        string? words = Environment.GetEnvironmentVariable("CT_SCHEMA_XML"), folder = Environment.GetEnvironmentVariable("CT_SCHEMA_DIR");
        var path = folder is { Length: > 0 } ? Path.Combine(folder, file) : FindRepoFile("docs/schema/" + file);
        var text = File.ReadAllText(path);
        var root = (JsonObject)JsonNode.Parse(text)!;
        var walk = new Walk(root, words is { Length: > 0 } ? Comments(words) : null);
        walk.Object(type, root, type.Name);
        if (words is { Length: > 0 })
        {
            File.WriteAllText(path, JsonPatch.Toward(text, root));
            return;
        }
        Assert.True(walk.Missing.Count == 0, $"Not in {file}:\n" + string.Join("\n", walk.Missing));
        Assert.True(walk.Unknown.Count == 0, $"In {file}, but not a setting:\n" + string.Join("\n", walk.Unknown));
        Assert.True(walk.Untold.Count == 0, $"In {file} without a description (write a comment on the setting and run the schema writer):\n" + string.Join("\n", walk.Untold));
    }

    private static string FindRepoFile(string relative)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, relative))) return Path.Combine(d.FullName, relative);
        throw new FileNotFoundException(relative);
    }

    /// <summary>The summaries of the code's comments, by the name of the class or property they are on.</summary>
    private static Dictionary<string, string> Comments(string xml) =>
        XDocument.Load(xml).Descendants("member").Where(m => m.Element("summary") is not null).ToDictionary(m => (string)m.Attribute("name")!, m => Words(m.Element("summary")!), StringComparer.Ordinal);

    private static string Words(XElement e)
    {
        var text = string.Concat(e.Nodes().Select(n => n switch
        {
            XText t => t.Value,
            XElement x when x.Attribute("cref") is { } r => char.ToLowerInvariant(r.Value.Split('.')[^1][0]) + r.Value.Split('.')[^1][1..],
            XElement x when x.Attribute("name") is { } n2 => n2.Value,
            XElement x when x.Attribute("langword") is { } w => w.Value,
            XElement x => Words(x),
            _ => "",
        }));
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    private sealed class Walk(JsonObject root, Dictionary<string, string>? words)
    {
        public readonly List<string> Missing = new(), Unknown = new(), Untold = new();
        private readonly HashSet<(Type, JsonNode)> _seen = new();

        /// <summary>Pieces that many settings share: what they say of themselves ("A colour") does not say what the setting is for.</summary>
        private static readonly HashSet<string> Shared = new(StringComparer.Ordinal) { "moment", "colour", "ease", "corner", "point", "box", "rect" };

        /// <summary>Names that are read by hand, or that every file may have.</summary>
        private static readonly HashSet<string> ByHand = new(StringComparer.Ordinal) { "schema", "$schema", "template", "defaults" };

        /// <summary>Words for settings whose code has no comment, from a file named by CT_SCHEMA_TOLD: ".steps[].note = The words…"; the longest end that fits is used.</summary>
        private static readonly Lazy<List<(string End, string Words)>> Given = new(() => Environment.GetEnvironmentVariable("CT_SCHEMA_TOLD") is { Length: > 0 } file
            ? File.ReadLines(file).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(" = ", 2)).Select(p => (p[0].Trim(), p[1].Trim())).OrderByDescending(p => p.Item1.Length).ToList() : new());

        private static string? ByName(string at) => Given.Value.FirstOrDefault(g => at.EndsWith(g.End, StringComparison.Ordinal)).Words;

        private static string Json(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);

        private static IEnumerable<PropertyInfo> Settings(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() is null or { Condition: not JsonIgnoreCondition.Always } && p.SetMethod is { IsPublic: true });

        private static string NameOf(PropertyInfo p) => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? Json(p.Name);

        private static Type Bare(Type t) => Nullable.GetUnderlyingType(t) ?? t;
        private static bool IsText(Type t) => t == typeof(string);
        private static Type? Items(Type t) => t.IsArray ? t.GetElementType() : t != typeof(string) && t.IsGenericType && t.GetGenericArguments().Length == 1 && typeof(IEnumerable).IsAssignableFrom(t) ? t.GetGenericArguments()[0] : null;
        private static Type? Values(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>) ? t.GetGenericArguments()[1] : null;
        private static bool IsPart(Type t) => t.IsClass && t.Namespace == typeof(Scene).Namespace && t != typeof(SolidPlace);

        /// <summary>Goes through a part of the model and the piece of the schema that tells of it.</summary>
        public void Object(Type type, JsonObject node, string at)
        {
            if (!_seen.Add((type, node))) return;
            var properties = node["properties"] as JsonObject;
            if (properties is null) { if (words is null) { Missing.Add(at + ": all its settings"); return; } node["properties"] = properties = new JsonObject(); }
            object? made = null;
            try { made = Activator.CreateInstance(type); } catch (MissingMethodException) { } catch (TargetInvocationException) { }
            var names = new HashSet<string>(ByHand, StringComparer.Ordinal);
            foreach (var p in Settings(type))
            {
                var name = NameOf(p);
                names.Add(name);
                if (properties[name] is null)
                {
                    if (words is null) { Missing.Add($"{at}.{name}"); continue; }
                    properties[name] = Written(p, made);
                }
                // A setting that is there says what it is for, too: the editor's form and assistants show these words.
                else if (properties[name] is JsonObject told && told["description"] is null && !Elsewhere(told))
                {
                    if (words?.GetValueOrDefault($"P:{p.DeclaringType!.FullName!.Replace('+', '.')}.{p.Name}") is { Length: > 0 } about) told["description"] = about;
                    else if (words is not null && ByName($"{at}.{name}") is { } given) told["description"] = given;
                    else if ((Meant(told) as JsonObject)?["description"] is null || (string?)told["$ref"] is { } named && Shared.Contains(named.Split('/')[^1])) Untold.Add($"{at}.{name}");
                }
                Into(Bare(p.PropertyType), properties[name]!, $"{at}.{name}");
            }
            foreach (var (name, _) in properties) if (!names.Contains(name)) Unknown.Add($"{at}.{name}");
        }

        private void Into(Type type, JsonNode node, string at)
        {
            // A piece that another schema file tells of is checked there.
            if (Elsewhere(node) || node["items"] is { } each && Elsewhere(each)) return;
            if (Items(type) is { } item) { Into(Bare(item), Below(node, "items") ?? node, at + "[]"); return; }
            if (Values(type) is { } value) { Into(Bare(value), Below(node, "additionalProperties") ?? node, at + ".*"); return; }
            if (!IsPart(type)) return;
            if (Object(node) is { } o) Object(type, o, at);
            else if (words is null) Missing.Add(at + ": its settings");
            else if (node is JsonObject own && own["anyOf"] is null && own["oneOf"] is null) { foreach (var (k, v) in Part(type)) own[k] = v?.DeepClone(); if (Object(own) is { } added) Object(type, added, at); }
        }

        private static bool Elsewhere(JsonNode? node) => node is JsonObject o && (o["$ref"] is { } r && !((string)r!).StartsWith('#') || o["allOf"] is JsonArray all && all.Any(Elsewhere));

        /// <summary>What a name stands for, and the branch of a choice that is an object (or has the key).</summary>
        private JsonNode Meant(JsonNode node) => node is JsonObject o && o["$ref"] is { } r ? Meant(root["$defs"]![((string)r!).Split('/')[^1]] ?? throw new InvalidDataException("No " + r)) : node;

        private JsonNode? Below(JsonNode node, string key)
        {
            node = Meant(node);
            if (node is not JsonObject o) return null;
            if (o[key] is JsonObject below) return below;
            return (o["anyOf"] ?? o["oneOf"]) is JsonArray ways ? ways.Select(w => Below(w!, key)).FirstOrDefault(x => x is not null) : null;
        }

        private JsonObject? Object(JsonNode node)
        {
            node = Meant(node);
            if (node is not JsonObject o) return null;
            if (o["properties"] is JsonObject) return o;
            return (o["anyOf"] ?? o["oneOf"]) is JsonArray ways ? ways.Select(w => Object(w!)).FirstOrDefault(x => x is not null) : null;
        }

        // ------------------------------------------------------------------ writing what is missing

        private JsonObject Written(PropertyInfo p, object? made)
        {
            var node = Kind(Bare(p.PropertyType), p.GetCustomAttribute<JsonConverterAttribute>()?.ConverterType);
            if (made is not null && Bare(p.PropertyType) is var t && (t.IsPrimitive || t.IsEnum || IsText(t)) && p.GetValue(made) is { } usual && usual is not (false or "") && !(usual is 0 or 0.0 && p.PropertyType != t))
                node["default"] = JsonSerializer.SerializeToNode(usual, t, VideoComposition.Json);
            if (words!.GetValueOrDefault($"P:{p.DeclaringType!.FullName!.Replace('+', '.')}.{p.Name}") is { } told) node["description"] = told;
            return node;
        }

        private JsonObject Kind(Type t, Type? converter)
        {
            if (converter == typeof(TextConverter)) return new JsonObject { ["type"] = new JsonArray("string", "number", "boolean") };
            // In 3D a place is its numbers, a side or a name; a change is a number or a list for each name, or one number for all.
            JsonObject Numbers() => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "number" } };
            if (t == typeof(SolidPlace)) return new JsonObject { ["anyOf"] = new JsonArray(new JsonObject { ["type"] = new JsonArray("string", "number") }, Numbers()) };
            if (converter == typeof(SolidChangesConverter)) return new JsonObject { ["anyOf"] = new JsonArray(new JsonObject { ["type"] = "number" }, new JsonObject { ["type"] = "object", ["additionalProperties"] = new JsonObject { ["anyOf"] = new JsonArray(new JsonObject { ["type"] = "number" }, Numbers()) } }) };
            if (IsText(t)) return new JsonObject { ["type"] = "string" };
            if (t == typeof(bool)) return new JsonObject { ["type"] = "boolean" };
            if (t == typeof(int) || t == typeof(long)) return new JsonObject { ["type"] = "integer" };
            if (t == typeof(double)) return new JsonObject { ["type"] = "number" };
            if (t.IsEnum) return new JsonObject { ["enum"] = new JsonArray(Enum.GetValues(t).Cast<object>().Select(v => JsonSerializer.SerializeToNode(v, t, VideoComposition.Json)).ToArray()) };
            if (Items(t) is { } item)
            {
                var list = new JsonObject { ["type"] = "array", ["items"] = Kind(Bare(item), null) };
                return converter is null ? list : new JsonObject { ["anyOf"] = new JsonArray(new JsonObject { ["type"] = new JsonArray("string", "number") }, list) };
            }
            if (Values(t) is { } value) return new JsonObject { ["type"] = "object", ["additionalProperties"] = Kind(Bare(value), null) };
            return IsPart(t) ? Part(t) : new JsonObject();
        }

        /// <summary>A part of its own: its name, with what it holds under "$defs".</summary>
        private JsonObject Part(Type t)
        {
            var name = Json(t.Name.EndsWith("Layer", StringComparison.Ordinal) ? t.Name[..^5] : t.Name);
            var parts = (JsonObject)(root["$defs"] ??= new JsonObject());
            if (parts[name] is null)
            {
                var own = new JsonObject { ["type"] = "object" };
                if (words!.GetValueOrDefault("T:" + t.FullName!.Replace('+', '.')) is { } told) own["description"] = told;
                own["properties"] = new JsonObject();
                bool shorter = t.GetCustomAttribute<JsonConverterAttribute>() is not null;
                if (shorter) own.Remove("description");
                parts[name] = shorter ? new JsonObject { ["description"] = words!.GetValueOrDefault("T:" + t.FullName!.Replace('+', '.')) ?? "", ["anyOf"] = new JsonArray(new JsonObject { ["type"] = new JsonArray("string", "number", "boolean") }, own) } : own;
                Object(t, own, t.Name);
            }
            return new JsonObject { ["$ref"] = "#/$defs/" + name };
        }
    }
}

using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>
/// Names in a composition's JSON that mean nothing to ClickTrail ("highlightLine" for "highlightLines"): they are left
/// out when it is read, so without a word about them a setting would seem to do nothing.
/// </summary>
public static class UnknownNames
{
    /// <summary>At most this many are listed; more usually means one mistake made again and again.</summary>
    public const int Most = 12;

    /// <summary>
    /// A sentence for each unknown name, with the closest known one when there is one near. Names starting with "_",
    /// "$" or "//" are the author's own and are left alone.
    /// </summary>
    public static IReadOnlyList<string> Find(JsonNode? root, Type type)
    {
        var found = new List<string>();
        Walk(root, type, "", found);
        return found;
    }

    private static void Walk(JsonNode? node, Type type, string where, List<string> found)
    {
        if (found.Count >= Most || node is null) return;
        type = Nullable.GetUnderlyingType(type) ?? type;
        // A drawing written out has names inside; as the name of its file it has none.
        if (Plain(type) && !(type == typeof(DrawnFilm) && node is JsonObject)) return;
        if (ItemOf(type) is { } item)
        {
            if (node is JsonArray list)
                for (int i = 0; i < list.Count; i++) Walk(list[i], item, Place(where, i), found);
            return;
        }
        if (ValueOf(type) is { } value)
        {
            if (node is JsonObject map)
                foreach (var (key, child) in map) Walk(child, value, where.Length == 0 ? key : where + "." + key, found);
            return;
        }
        if (node is not JsonObject obj) return;
        var known = NamesOf(type);
        foreach (var (name, child) in obj)
        {
            if (name.Length == 0 || name[0] is '_' or '$' || name.StartsWith("//", StringComparison.Ordinal)) continue;
            if (known.TryGetValue(name, out var property))
            {
                // A property with a reader of its own takes other shapes too: what is inside it is its reader's matter.
                if (property.GetCustomAttribute<JsonConverterAttribute>() is null) Walk(child, property.PropertyType, where.Length == 0 ? name : where + "." + name, found);
                continue;
            }
            if (found.Count >= Most) return;
            var near = Nearest(name, known.Keys);
            found.Add($"{(where.Length == 0 ? "" : where + ": ")}\"{name}\" is not known here, so it does nothing." + (near is null ? "" : $" Did you mean \"{near}\"?"));
        }
    }

    /// <summary>"scenes" and 3 make "Scene 4"; other lists keep their name and a number.</summary>
    private static string Place(string where, int i) =>
        where == "scenes" ? "Scene " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
        : where + " " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Types with nothing inside to name: numbers, text, choices, and those with a reader of their own.</summary>
    private static bool Plain(Type t) => t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(object)
        || typeof(JsonNode).IsAssignableFrom(t) || t == typeof(JsonElement) || t.GetCustomAttribute<JsonConverterAttribute>() is not null;

    internal static Type? ItemOf(Type t) => t.IsArray ? t.GetElementType()
        : t.IsGenericType && t.GetGenericTypeDefinition() is var g && (g == typeof(List<>) || g == typeof(IReadOnlyList<>) || g == typeof(IList<>)) ? t.GetGenericArguments()[0] : null;

    internal static Type? ValueOf(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() is var g && (g == typeof(Dictionary<,>) || g == typeof(IReadOnlyDictionary<,>)) ? t.GetGenericArguments()[1] : null;

    private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, PropertyInfo>> Known = new();

    internal static IReadOnlyDictionary<string, PropertyInfo> NamesOf(Type type) => Known.GetOrAdd(type, t =>
    {
        var names = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always } || p.GetIndexParameters().Length > 0) continue;
            names[p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(p.Name)] = p;
        }
        return names;
    });

    /// <summary>The known name closest to <paramref name="name"/>, when it is near enough to be what was meant.</summary>
    internal static string? Nearest(string name, IEnumerable<string> known)
    {
        string? best = null;
        int least = int.MaxValue;
        foreach (var k in known)
        {
            // One is the start of the other ("highlight" for "highlightLines"), or a few letters differ.
            int d = k.StartsWith(name, StringComparison.OrdinalIgnoreCase) && name.Length >= 4 || name.StartsWith(k, StringComparison.OrdinalIgnoreCase) && k.Length >= 4
                ? 1 : Letters(name.ToLowerInvariant(), k.ToLowerInvariant());
            if (d < least) (least, best) = (d, k);
        }
        return least <= Math.Max(1, name.Length / 3) ? best : null;
    }

    /// <summary>How many letters must be put in, taken out, changed or swapped with the next to make one word the other.</summary>
    private static int Letters(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}

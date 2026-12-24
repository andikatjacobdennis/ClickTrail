using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>
/// What stands in front in a picture, cut out so that text can stand behind it: a box round it ([x, y, width, height]), a
/// picture of its shape ("mask.png"), or the full form ({ "box": [0.3, 0.1, 0.4, 0.9], "keep": [[0.5, 0.8]] }).
/// </summary>
[JsonConverter(typeof(SubjectConverter))]
public sealed class PictureSubject
{
    /// <summary>A box round it with a little background on every side, as [x, y, width, height] in shares of the picture (0 to 1).</summary>
    public double[]? Box { get; set; }
    /// <summary>Places that belong to it, each [x, y] in shares of the picture: for a part of it that was left out.</summary>
    public List<double[]>? Keep { get; set; }
    /// <summary>Places that do not belong to it, each [x, y] in shares of the picture: for a part of the background that was taken along.</summary>
    public List<double[]>? Drop { get; set; }
    /// <summary>In place of a box: a picture of its shape, white where it is and black (or clear) where it is not.</summary>
    public string? Mask { get; set; }
    /// <summary>How soft its edge is: 0 is a clean edge (usual), 1 is hair or fur.</summary>
    public double Soft { get; set; }
    /// <summary>The shadow it throws on what stands behind it, 0 (none, usual) to 1.</summary>
    public double Shadow { get; set; }

    /// <summary>Everything the cut depends on, but for the mask's file.</summary>
    [JsonIgnore]
    public string Signature
    {
        get
        {
            static string Of(IEnumerable<double>? n) => string.Join(',', (n ?? Array.Empty<double>()).Select(v => v.ToString("0.#####", CultureInfo.InvariantCulture)));
            static string All(List<double[]>? places) => string.Join(' ', (places ?? new()).Select(p => Of(p)));
            return $"{Of(Box)}|{All(Keep)}|{All(Drop)}|{(Mask is null ? "" : "mask")}|{Soft.ToString("0.###", CultureInfo.InvariantCulture)}";
        }
    }

    internal IEnumerable<string> Problems(string name)
    {
        const string how = "[x, y, width, height] in shares of the picture, such as [0.3, 0.1, 0.4, 0.8]";
        if (Box is null && string.IsNullOrWhiteSpace(Mask)) { yield return $"\"{name}\" needs a \"box\" round what stands in front, {how}, or a \"mask\": a picture that is white where it is and black where it is not."; yield break; }
        if (Box is not null && !string.IsNullOrWhiteSpace(Mask)) yield return $"\"{name}\": give a \"box\" or a \"mask\", not both.";
        if (Box is { } b)
        {
            if (b.Length != 4 || b.Any(v => !double.IsFinite(v))) { yield return $"\"{name}\": a \"box\" is {how}."; yield break; }
            if (b.Any(v => v > 1.5)) { yield return $"\"{name}\": the \"box\" is in shares of the picture (0 to 1), not in pixels: {how}."; yield break; }
            if (b[0] < 0 || b[1] < 0 || b[0] + b[2] > 1.0001 || b[1] + b[3] > 1.0001) yield return $"\"{name}\": the \"box\" goes past the edge of the picture; x + width and y + height are at most 1.";
            if (b[2] < 0.02 || b[3] < 0.02) yield return $"\"{name}\": the \"box\" is too small to find anything in: its width and height are at least 0.02.";
        }
        foreach (var (places, which) in new[] { (Keep, "keep"), (Drop, "drop") })
        {
            if (places is null) continue;
            if (!string.IsNullOrWhiteSpace(Mask)) { yield return $"\"{name}\": \"{which}\" is for a cut from a \"box\"; a \"mask\" says itself what belongs to it."; continue; }
            foreach (var p in places)
            {
                if (p is not { Length: 2 } || p.Any(v => !double.IsFinite(v) || v is < 0 or > 1)) { yield return $"\"{name}\": each place in \"{which}\" is [x, y] in shares of the picture (0 to 1), such as [0.5, 0.8]."; break; }
                if (which == "keep" && Box is { Length: 4 } box && (p[0] < box[0] || p[1] < box[1] || p[0] > box[0] + box[2] || p[1] > box[1] + box[3]))
                { yield return string.Create(CultureInfo.InvariantCulture, $"\"{name}\": the place [{p[0]}, {p[1]}] of \"keep\" is outside the \"box\": make the box larger."); break; }
            }
        }
        if (Soft is < 0 or > 1) yield return $"\"{name}.soft\" must be 0 (a clean edge) to 1 (hair or fur).";
        if (Shadow is < 0 or > 1) yield return $"\"{name}.shadow\" must be 0 (none) to 1.";
    }
}

/// <summary>Reads a subject written as a box, as a mask's file name, or in full.</summary>
public sealed class SubjectConverter : JsonConverter<PictureSubject>
{
    public override PictureSubject? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null: return null;
            case JsonTokenType.String: return new PictureSubject { Mask = reader.GetString() };
            case JsonTokenType.StartArray: return new PictureSubject { Box = JsonSerializer.Deserialize<double[]>(ref reader, options) };
            case JsonTokenType.StartObject: break;
            default: throw new JsonException("A subject is a box round it ([x, y, width, height]), a mask picture's name, or { \"box\": [0.3, 0.1, 0.4, 0.8], \"soft\": 0.5 }.");
        }
        var made = new PictureSubject();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString()?.ToLowerInvariant();
            reader.Read();
            switch (name)
            {
                case "box": made.Box = JsonSerializer.Deserialize<double[]?>(ref reader, options); break;
                case "keep": made.Keep = Places(ref reader, options); break;
                case "drop": made.Drop = Places(ref reader, options); break;
                case "mask": made.Mask = reader.GetString(); break;
                case "soft": made.Soft = reader.GetDouble(); break;
                case "shadow": made.Shadow = reader.GetDouble(); break;
                case { Length: > 0 } own when own[0] is '_' or '$' || own.StartsWith("//", StringComparison.Ordinal): reader.Skip(); break;
                default: throw new JsonException($"A subject has \"box\", \"keep\", \"drop\", \"mask\", \"soft\" and \"shadow\"; \"{name}\" is not known.");
            }
        }
        return made;
    }

    /// <summary>One place ([x, y]) or a list of them.</summary>
    private static List<double[]>? Places(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        var node = JsonSerializer.Deserialize<JsonElement>(ref reader, options);
        if (node.ValueKind != JsonValueKind.Array) throw new JsonException("Places are given as [[x, y], …] in shares of the picture.");
        if (node.GetArrayLength() > 0 && node[0].ValueKind == JsonValueKind.Number) return new() { node.Deserialize<double[]>(options)! };
        return node.Deserialize<List<double[]>>(options);
    }

    public override void Write(Utf8JsonWriter writer, PictureSubject value, JsonSerializerOptions options)
    {
        bool plain = value.Keep is null && value.Drop is null && value.Soft == 0 && value.Shadow == 0;
        if (plain && value.Mask is { } alone && value.Box is null) { writer.WriteStringValue(alone); return; }
        if (plain && value.Box is { } box && value.Mask is null) { JsonSerializer.Serialize(writer, box, options); return; }
        writer.WriteStartObject();
        if (value.Box is not null) { writer.WritePropertyName("box"); JsonSerializer.Serialize(writer, value.Box, options); }
        if (value.Keep is not null) { writer.WritePropertyName("keep"); JsonSerializer.Serialize(writer, value.Keep, options); }
        if (value.Drop is not null) { writer.WritePropertyName("drop"); JsonSerializer.Serialize(writer, value.Drop, options); }
        if (value.Mask is not null) writer.WriteString("mask", value.Mask);
        if (value.Soft != 0) writer.WriteNumber("soft", value.Soft);
        if (value.Shadow != 0) writer.WriteNumber("shadow", value.Shadow);
        writer.WriteEndObject();
    }
}

/// <summary>
/// What an element stands behind: true for all that the scene shows, or the subject of a picture: the id of a picture element
/// that has a "subject", or "subject" for the scene's own picture.
/// </summary>
[JsonConverter(typeof(BehindConverter))]
public readonly record struct ElementBehind(bool Scene, string? Of)
{
    /// <summary>What the scene's own picture is called here.</summary>
    public const string Own = "subject";

    /// <summary>True when it stands behind all that the scene shows.</summary>
    public static implicit operator bool(ElementBehind b) => b.Scene;
    public static implicit operator ElementBehind(bool all) => new(all, null);
    public static implicit operator ElementBehind(string of) => new(false, of);
}

public sealed class BehindConverter : JsonConverter<ElementBehind>
{
    public override ElementBehind Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.True => true,
        JsonTokenType.False or JsonTokenType.Null => false,
        JsonTokenType.String => new ElementBehind(false, reader.GetString()),
        _ => throw new JsonException("\"behind\" is true (behind all that the scene shows), \"subject\" (behind what stands in front in the scene's picture) or the id of a picture element with a \"subject\"."),
    };

    public override void Write(Utf8JsonWriter writer, ElementBehind value, JsonSerializerOptions options)
    {
        if (value.Of is { } of) writer.WriteStringValue(of);
        else writer.WriteBooleanValue(value.Scene);
    }
}

public sealed partial class Scene
{
    /// <summary>
    /// An image or step scene, or a card with the layout "behind": what stands in front in its picture, so that text can stand
    /// behind it: a box round it as [x, y, width, height] in shares of the picture, or a mask picture.
    /// </summary>
    public PictureSubject? Subject { get; set; }
}

/// <summary>What was cut out of a picture.</summary>
/// <param name="Width">The width of the picture it was cut out of; <paramref name="Height"/> its height.</param>
/// <param name="X">Where the cut-out lies in that picture, with <paramref name="Y"/>, and its size (<paramref name="W"/>, <paramref name="H"/>).</param>
/// <param name="Points">Four bytes each: blue, green, red, and how solid it is. The colours are its own: nothing of the background is left in a half-clear edge.</param>
public sealed record CutOut(int Width, int Height, int X, int Y, int W, int H, byte[] Points, CutOutFacts Facts);

/// <summary>What tells whether a cut can be trusted.</summary>
/// <param name="Share">How much of the box (of the whole picture, for a mask) the subject takes up.</param>
/// <param name="Sides">How much of each side of the box it runs along (left, top, right, bottom); -1 for a side that is the picture's own edge.</param>
/// <param name="Alike">How much of it has colours that the background has as well (0 to 1).</param>
/// <param name="Loose">How much of it changes when the box is drawn a little smaller (0 to 1).</param>
public sealed record CutOutFacts(double Share, IReadOnlyList<double> Sides, double Alike, double Loose)
{
    /// <summary>What to say about a cut that may be wrong; nothing when it looks right.</summary>
    /// <param name="picture">The picture's file name.</param>
    public IEnumerable<string> Doubts(string picture, bool mask = false)
    {
        string N(double v) => (v * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
        if (mask)
        {
            if (Share < 0.002) yield return $"the mask of \"{picture}\" has nothing white in it, so nothing is cut out: it is white where the subject is.";
            else if (Share > 0.98) yield return $"the mask of \"{picture}\" is white all over, so the whole picture is the subject: it is black where the background is.";
            yield break;
        }
        if (Share < 0.02) { yield return $"nothing was found that stands out in the box in \"{picture}\": draw the \"box\" round the whole subject with a little background on every side, point to a place on it with \"keep\": [[x, y]], or give a mask picture (\"mask\")."; yield break; }
        var inside = Sides.Where(v => v >= 0).ToList();
        var touched = Sides.Select((v, i) => (v, new[] { "left", "top", "right", "bottom" }[i])).Where(x => x.v > 0.12).Select(x => x.Item2).ToList();
        if (inside.Count > 0 && (inside.All(v => v > 0.12) || touched.Count > 0 && Loose > 0.12))
        {
            string where = touched.Count == inside.Count ? "on every side" : "at its " + (touched.Count == 1 ? touched[0] : string.Join(", ", touched.Take(touched.Count - 1)) + " and " + touched[^1]);
            yield return $"the subject cut out of \"{picture}\" touches its box {where}, so part of it may be cut off, or the background was taken along: make the \"box\" larger, so that background shows all round it.";
            yield break;
        }
        if (Alike > 0.3) yield return $"the subject cut out of \"{picture}\" has much the same colours as the background ({N(Alike)} of it), so its edge may be wrong: look at a frame, and point to places on it (\"keep\": [[x, y]]) and beside it (\"drop\": [[x, y]]), or give a mask picture (\"mask\").";
        else if (Loose > 0.12) yield return $"the subject cut out of \"{picture}\" is not clear: with a box only a little smaller, {N(Loose)} of it would be another. Look at a frame, and point to places on it (\"keep\": [[x, y]]) and beside it (\"drop\": [[x, y]]).";
    }
}

/// <summary>Subjects of a video's pictures: which elements stand behind which, and what is wrong with the settings.</summary>
public static class CutOuts
{
    /// <summary>
    /// The cut-out of a picture file, made or found again: its path, its subject, and the fix the picture is shown with. Null
    /// when the picture cannot be read. Set by the part of the program that reads pictures.
    /// </summary>
    public static Func<string, PictureSubject, PictureFix?, CutOutFacts?>? Make { get; set; }

    /// <summary>True for a scene whose own picture can have a subject.</summary>
    internal static bool HasPicture(Scene s) => s.Kind is SceneKind.Image or SceneKind.Step || s.Kind == SceneKind.Card && s.Layout == CardLayout.Behind;

    internal static IEnumerable<string> Problems(Scene s, string at)
    {
        if (s.Subject is { } own)
        {
            if (!HasPicture(s)) yield return $"{at}: \"subject\" is for the picture of an image or step scene, or of a card with \"layout\": \"behind\"; give an image element its own \"subject\" here.";
            else foreach (var p in own.Problems("subject")) yield return $"{at}: {p}";
        }
        if (s.Kind == SceneKind.Card && s.Layout == CardLayout.Behind)
        {
            if (string.IsNullOrWhiteSpace(s.Image)) yield return $"{at}: a card with \"layout\": \"behind\" needs \"image\": the picture its title stands in.";
            if (s.Subject is null) yield return $"{at}: a card with \"layout\": \"behind\" needs \"subject\": a box round what stands in front in its picture, [x, y, width, height] in shares of the picture.";
            if (s.Points.Count > 0) yield return $"{at}: a card with \"layout\": \"behind\" shows its title alone; leave out \"points\", or use \"layout\": \"picture\".";
        }
        var all = s.Elements ?? new();
        for (int i = 0; i < all.Count; i++)
        {
            var e = all[i];
            string where = $"{at}: element {i + 1} ({JsonNamingPolicy.KebabCaseLower.ConvertName(e.Type.ToString())})";
            if (e.Subject is { } subject)
            {
                if (e.Type != ElementType.Image) yield return $"{where}: \"subject\" is what stands in front in a picture: it is for an \"image\" element.";
                else if (e.Clip is not null) yield return $"{where}: \"subject\" is for a picture, not for a clip.";
                else foreach (var p in subject.Problems("subject")) yield return $"{where}: {p}";
            }
            if (e.Behind.Of is not { } of) continue;
            if (Host(s, of) is { } host)
            {
                if (ReferenceEquals(host, e)) yield return $"{where}: it cannot stand behind its own subject.";
                else if (host.Subject is null) yield return $"{where}: \"behind\": \"{of}\": that element has no \"subject\"; give it a box round what stands in front in its picture, \"subject\": [x, y, width, height].";
                else if (host.Behind.Of is not null) yield return $"{where}: \"behind\": \"{of}\": that picture stands behind a subject itself; one behind another is as far as it goes.";
                else if (host.Repeat is not null) yield return $"{where}: \"behind\": \"{of}\": a picture that is repeated has no one subject to stand behind.";
            }
            else if (of == ElementBehind.Own)
            {
                if (s.Kind == SceneKind.Card && s.Layout == CardLayout.Behind) { }
                else if (!HasPicture(s)) yield return $"{where}: \"behind\": \"subject\" is for a scene with a picture of its own (image or step); name the id of a picture element here.";
                else if (s.Subject is null) yield return $"{where}: \"behind\": \"subject\" needs the scene's \"subject\": a box round what stands in front in its picture, [x, y, width, height] in shares of the picture.";
            }
            else yield return $"{where}: \"behind\": there is no element \"{of}\" in this scene. Write true to stand behind all that the scene shows, \"subject\" for the subject of its picture, or the id of a picture element.";
            if (e.Type == ElementType.Adjust || e.Blend != ElementBlend.Normal) yield return $"{where}: what stands behind a subject is laid on plainly: leave out \"{(e.Type == ElementType.Adjust ? "behind" : "blend")}\".";
            if (e.With == Elements.Pointer) yield return $"{where}: what goes with the pointer cannot be \"behind\" a subject.";
        }
    }

    /// <summary>The picture element of this id.</summary>
    internal static Element? Host(Scene s, string of) => s.Elements?.FirstOrDefault(x => string.Equals(x.Id, of, StringComparison.Ordinal));

    /// <summary>The findings of the full check: cuts that may be wrong.</summary>
    /// <param name="place">Where the author's own scene is in the finished video.</param>
    public static IReadOnlyList<ContentNote> Notes(VideoComposition c, Func<int, int?> place, CancellationToken ct = default)
    {
        var notes = new List<ContentNote>();
        if (Make is not { } make) return notes;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            var cuts = new List<(string Path, PictureSubject Subject, PictureFix? Fix)>();
            if (s.Subject is { } own && HasPicture(s) && s.Image is { } image && s.Kind != SceneKind.Step) cuts.Add((image, own, s.Fix ?? c.Fix));
            foreach (var e in s.Elements ?? new()) if (e.Subject is { } subject && e.Image is { } file) cuts.Add((file, subject, e.Fix));
            foreach (var (path, subject, fix) in cuts)
            {
                ct.ThrowIfCancellationRequested();
                if (!File.Exists(path) || subject.Mask is { } mask && !File.Exists(mask)) continue;
                if (make(path, subject, fix) is not { } facts) continue;
                foreach (var doubt in facts.Doubts(Path.GetFileName(path), subject.Mask is not null)) notes.Add(new ContentNote(place(i), "subject", $"Scene {i + 1}: {doubt}"));
            }
        }
        return notes;
    }

    /// <summary>True when a video has a subject to cut out.</summary>
    public static bool In(VideoComposition c) => c.Scenes.Any(s => s.Subject is not null || s.Elements?.Any(e => e.Subject is not null) == true);
}

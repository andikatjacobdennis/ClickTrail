using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

/// <summary>
/// A series of composed videos (a course or a channel playlist), schema <see cref="SchemaId"/>. Settings shared by
/// every video (canvas, voice, brand, music) are given once under "defaults"; a video's own settings win.
/// </summary>
public sealed partial class VideoPlaylist
{
    public const string SchemaId = "clicktrail.playlist.v1";

    public string Schema { get; set; } = SchemaId;
    public string? Title { get; set; }
    public string? Description { get; set; }
    public List<string>? Tags { get; set; }
    public List<VideoComposition> Videos { get; set; } = new();

    private static readonly string[] Shared = { "canvas", "voice", "brand", "music", "encoding" };

    /// <summary>Reads a playlist from its file; pictures and recordings it names are found next to it.</summary>
    public static VideoPlaylist FromFile(string path)
    {
        var playlist = FromJson(File.ReadAllText(path));
        foreach (var video in playlist.Videos) video.ResolvePaths(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return playlist;
    }

    /// <summary>Reads a playlist, applying its defaults to each video.</summary>
    public static VideoPlaylist FromJson(string json)
    {
        if (JsonFault.Nodes(json, "The playlist") is not JsonObject obj) throw new InvalidDataException("The playlist must be a JSON object.");
        var playlist = new VideoPlaylist
        {
            Schema = TextOf(obj["schema"], "schema") ?? "",
            Title = TextOf(obj["title"], "title"),
            Description = TextOf(obj["description"], "description"),
            Tags = obj["tags"] is JsonArray tags ? tags.Select(t => TextOf(t, "tags") ?? "").Where(t => t.Length > 0).ToList() : null,
        };
        var defaults = obj["defaults"] as JsonObject;
        if (obj["videos"] is not JsonArray videos) throw new InvalidDataException("The playlist needs \"videos\": a list of video compositions.");
        var list = videos.ToList();
        for (int index = 0; index < list.Count; index++)
        {
            var v = list[index];
            if (v is not JsonObject video) throw new InvalidDataException("Each entry of \"videos\" must be a video composition object.");
            var merged = (JsonObject)video.DeepClone();
            merged["schema"] ??= VideoComposition.SchemaId;
            if (defaults is not null)
            {
                foreach (var key in Shared)
                    if (defaults[key] is JsonObject d)
                        merged[key] = JsonMerge.Merge((JsonObject)d.DeepClone(), merged[key] as JsonObject);
                if (defaults["template"] is JsonValue template && !merged.ContainsKey("template")) merged["template"] = template.DeepClone();
            }
            var next = index + 1 < list.Count ? TextOf((list[index + 1] as JsonObject)?["title"], "title") : null;
            try { playlist.Videos.Add(VideoComposition.FromJson(merged.ToJsonString(), new TemplateContext(playlist.Title, index + 1, next))); }
            catch (InvalidDataException ex) when (ex.InnerException is JsonException wrong)
            {
                throw JsonFault.Of($"Video {(index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)} of the playlist", wrong, json, typeof(VideoComposition), $"videos[{index.ToString(System.Globalization.CultureInfo.InvariantCulture)}]");
            }
        }
        Courses.Prepare(playlist, obj["course"], json);
        return playlist;
    }

    /// <summary>A text value, or null when there is none; any other kind of value is a readable error, not a crash.</summary>
    private static string? TextOf(JsonNode? node, string name) =>
        node is null ? null
        : node is JsonValue v && v.TryGetValue<string>(out var text) ? text
        : throw new InvalidDataException($"\"{name}\" must be text.");

    /// <summary>The playlist with every video complete (defaults already applied).</summary>
    public string ToJson() => JsonSerializer.Serialize(this, VideoComposition.Json);


    public IEnumerable<string> Validate()
    {
        if (Schema != SchemaId) yield return $"\"schema\" must be \"{SchemaId}\".";
        if (Videos.Count == 0) yield return "Add at least one video.";
        foreach (var problem in Courses.Problems(this)) yield return problem;
        for (int i = 0; i < Videos.Count; i++)
        {
            var name = Videos[i].Title is { Length: > 0 } t ? $"Video {i + 1} ({t})" : $"Video {i + 1}";
            if (string.IsNullOrWhiteSpace(Videos[i].Title)) yield return name + ": give it a \"title\" (it names the file and the thumbnail).";
            foreach (var problem in Videos[i].Validate()) yield return name + ": " + problem;
        }
    }
}

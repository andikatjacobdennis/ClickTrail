using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

/// <summary>
/// A series of composed videos (a course or a channel playlist), schema <see cref="SchemaId"/>. Settings shared by
/// every video (canvas, voice, brand, music) are given once under "defaults"; a video's own settings win.
/// </summary>
public sealed class VideoPlaylist
{
    public const string SchemaId = "clicktrail.playlist.v1";

    public string Schema { get; set; } = SchemaId;
    public string? Title { get; set; }
    public string? Description { get; set; }
    public List<string>? Tags { get; set; }
    public List<VideoComposition> Videos { get; set; } = new();

    private static readonly string[] Shared = { "canvas", "voice", "brand", "music" };

    /// <summary>Reads a playlist, applying its defaults to each video.</summary>
    public static VideoPlaylist FromJson(string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException ex) { throw new InvalidDataException("The playlist is not valid JSON: " + ex.Message, ex); }
        if (root is not JsonObject obj) throw new InvalidDataException("The playlist must be a JSON object.");
        var playlist = new VideoPlaylist
        {
            Schema = obj["schema"]?.GetValue<string>() ?? "",
            Title = obj["title"]?.GetValue<string>(),
            Description = obj["description"]?.GetValue<string>(),
            Tags = obj["tags"] is JsonArray tags ? tags.Select(t => t?.GetValue<string>() ?? "").Where(t => t.Length > 0).ToList() : null,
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
            var next = index + 1 < list.Count ? (list[index + 1] as JsonObject)?["title"]?.GetValue<string>() : null;
            playlist.Videos.Add(VideoComposition.FromJson(merged.ToJsonString(), new TemplateContext(playlist.Title, index + 1, next)));
        }
        return playlist;
    }

    /// <summary>The playlist with every video complete (defaults already applied).</summary>
    public string ToJson() => JsonSerializer.Serialize(this, VideoComposition.Json);


    public IEnumerable<string> Validate()
    {
        if (Schema != SchemaId) yield return $"\"schema\" must be \"{SchemaId}\".";
        if (Videos.Count == 0) yield return "Add at least one video.";
        for (int i = 0; i < Videos.Count; i++)
        {
            var name = Videos[i].Title is { Length: > 0 } t ? $"Video {i + 1} ({t})" : $"Video {i + 1}";
            if (string.IsNullOrWhiteSpace(Videos[i].Title)) yield return name + ": give it a \"title\" (it names the file and the thumbnail).";
            foreach (var problem in Videos[i].Validate()) yield return name + ": " + problem;
        }
    }
}

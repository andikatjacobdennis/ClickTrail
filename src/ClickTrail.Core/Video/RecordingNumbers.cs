using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>The number in the names of this scene's own recordings ("scene-03.wav"), when the scene has another place in the video now.</summary>
    public int? RecordedAs { get; set; }
}

/// <summary>
/// Your own recordings are found by a scene's number. When scenes are moved, copied or taken out their numbers change;
/// here each scene keeps the recordings it had, and a new one never gets those of another.
/// </summary>
public static class RecordingNumbers
{
    private const string Was = "\u0001was";

    /// <summary>Makes a change to the scenes, and writes "recordedAs" where a scene's number is no longer the one of its recordings.</summary>
    /// <param name="recorded">The scene numbers that the recordings folder has files for (none without a folder).</param>
    /// <param name="file">The composition's file: scenes that it takes from other files are counted too.</param>
    public static void Keep(JsonObject composition, IReadOnlySet<int> recorded, Action<JsonObject> change, string? file = null)
    {
        if (recorded.Count == 0) { change(composition); return; }
        string? home = file is null ? null : Path.GetDirectoryName(Path.GetFullPath(file));
        Each(composition, home, (s, n) => s[Was] = Number(s, "recordedAs") ?? n);
        try { change(composition); }
        finally
        {
            int free = Math.Max(recorded.Max(), (composition["scenes"] as JsonArray)?.OfType<JsonObject>().Sum(s => SceneBlocks.Stands(s, home)) ?? 0);
            Each(composition, home, (s, n) =>
            {
                int? was = Number(s, Was);
                s.Remove(Was);
                // A new scene at a number that has files would speak with another's voice.
                was ??= recorded.Contains(n) ? ++free : n;
                if (was == n || !recorded.Contains(was.Value) && !recorded.Contains(n)) s.Remove("recordedAs");
                else s["recordedAs"] = was;
            });
        }
    }

    private static void Each(JsonObject c, string? home, Action<JsonObject, int> scene)
    {
        if (c["scenes"] is not JsonArray scenes) return;
        int number = 1;
        foreach (var node in scenes)
        {
            if (node is not JsonObject s) { number++; continue; }
            int stands = SceneBlocks.Stands(s, home);
            if (s["use"] is null) scene(s, number); else s.Remove(Was);
            number += stands;
        }
    }

    private static int? Number(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue<int>(out int n) ? n : null;

    /// <summary>The scene numbers a folder has recordings for.</summary>
    /// <param name="folder">As the video names it; from <paramref name="from"/> (the video's own folder) when it is not a whole path.</param>
    public static IReadOnlySet<int> In(string? folder, string? from = null)
    {
        var found = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(folder)) return found;
        try
        {
            if (!Path.IsPathRooted(folder)) { if (from is null) return found; folder = Path.Combine(from, folder); }
            if (!Directory.Exists(folder)) return found;
            foreach (var file in Directory.EnumerateFiles(folder, "scene-*"))
                if (Regex.Match(Path.GetFileName(file), @"^scene-(\d{1,6})\D", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) is { Success: true } m) found.Add(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return found;
    }

    /// <summary>The same for a video's text and the file it is in.</summary>
    public static IReadOnlySet<int> Of(JsonObject composition, string? file) =>
        In((composition["voice"] as JsonObject)?["recordings"] is JsonValue v && v.TryGetValue<string>(out var folder) ? folder : null, file is null ? null : Path.GetDirectoryName(Path.GetFullPath(file)));
}

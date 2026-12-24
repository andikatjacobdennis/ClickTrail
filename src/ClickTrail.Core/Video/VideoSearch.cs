using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

/// <summary>A place in a composition where words were found.</summary>
/// <param name="File">The composition's (or playlist's) file.</param>
/// <param name="Title">The video's title.</param>
/// <param name="Scene">The scene, 1 = first; null for the video itself (its title, its key terms).</param>
/// <param name="Time">About when it is in the video, in seconds (from its words).</param>
/// <param name="What">What held the words: "key term", "title", "narration", "code"…</param>
/// <param name="Text">The sentence or line with the words.</param>
public sealed record VideoFind(string File, string Title, int? Scene, double Time, string What, string Text);

/// <summary>Finds words in every composition and playlist in some folders: which video explained a term, and when.</summary>
public static class VideoSearch
{
    private static readonly EnumerationOptions Everywhere = new()
        { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 14, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
    private static readonly string[] Skipped = { "\\bin\\", "\\obj\\", "\\node_modules\\", "\\.git\\" };

    /// <summary>The compositions and playlists in the folders: JSON files that say they are one.</summary>
    public static IEnumerable<string> Files(IEnumerable<string> folders, CancellationToken ct = default)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
            foreach (var file in System.IO.File.Exists(folder) ? new[] { folder } : Directory.EnumerateFiles(folder, "*.json", Everywhere))
            {
                ct.ThrowIfCancellationRequested();
                // The copy a render leaves beside its video says the same as the composition it was made from.
                if (Skipped.Any(s => file.Contains(s, StringComparison.OrdinalIgnoreCase)) || !seen.Add(Path.GetFullPath(file)) || !Says(file)) continue;
                yield return file;
            }
    }

    private static bool Says(string file)
    {
        try
        {
            using var fs = System.IO.File.OpenRead(file);
            if (fs.Length > 32 << 20) return false;
            var start = new byte[4096];
            int n = fs.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            var text = System.Text.Encoding.UTF8.GetString(start, 0, n);
            return text.Contains(VideoComposition.SchemaId, StringComparison.Ordinal) || text.Contains(VideoPlaylist.SchemaId, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Where the words are: together as written, or else all of them in one scene. Key terms first, then titles, then
    /// what is said, then the rest; at most <paramref name="most"/>.
    /// </summary>
    public static IReadOnlyList<VideoFind> Find(string words, IEnumerable<string> folders, int most = 30, CancellationToken ct = default)
    {
        words = words.Trim();
        if (words.Length == 0) throw new ArgumentException("Give the words to look for.");
        var found = new List<(int Rank, VideoFind Find)>();
        foreach (var file in Files(folders, ct))
        {
            IReadOnlyList<VideoComposition> videos;
            try
            {
                var json = System.IO.File.ReadAllText(file);
                videos = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is JsonObject o && o["videos"] is not null
                    ? VideoPlaylist.FromJson(json).Videos : new[] { VideoComposition.FromJson(json) };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { continue; }
            foreach (var c in videos)
            {
                ct.ThrowIfCancellationRequested();
                found.AddRange(InVideo(c, file, words));
            }
        }
        // One and the same line in two files (a composition and the copy beside its video) is told once.
        return found.OrderBy(f => f.Rank).DistinctBy(f => (f.Find.Title, f.Find.Scene, f.Find.What, f.Find.Text)).Take(most).Select(f => f.Find).ToList();
    }

    private static IEnumerable<(int Rank, VideoFind Find)> InVideo(VideoComposition c, string file, string words)
    {
        string title = c.PlainTitle is { Length: > 0 } t ? t : Path.GetFileNameWithoutExtension(file);
        CompositionTimeline? timeline = null;
        double At(int scene)
        {
            try { timeline ??= new CompositionTimeline(c, Pacing.EstimatedNarration(c)); }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IndexOutOfRangeException or NullReferenceException or FormatException) { return 0; }
            return timeline.Starts[scene];
        }
        if (Holds(title, words)) yield return (1, new VideoFind(file, title, null, 0, "title", title));
        foreach (var term in c.Terms ?? new())
            if (Holds(term.Term, words) || Holds(term.Meaning ?? "", words))
                yield return (Holds(term.Term, words) ? 0 : 4, new VideoFind(file, title, null, 0, "key term", term.Term + ": " + term.Meaning));
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            foreach (var (rank, what, text) in new[]
                     {
                         (1, "chapter", s.Chapter), (1, "title", s.Title), (2, "narration", s.Narration), (3, "caption", s.Caption), (3, "subtitle", s.Subtitle), (3, "rule", s.Rule),
                         (3, "points", string.Join("\n", s.Points)), (4, "code", s.Code), (5, "author's note", s.AuthorNote),
                     })
                if (text is { Length: > 0 } && Holds(text, words))
                {
                    yield return (rank, new VideoFind(file, title, i + 1, At(i), what, Around(text, words)));
                    break;   // once a scene is enough to find it
                }
        }
    }

    private static bool Holds(string text, string words) => text.Contains(words, StringComparison.OrdinalIgnoreCase)
        || words.Contains(' ') && words.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>The sentence or line with the words (or the first of them), at most 160 letters.</summary>
    private static string Around(string text, string words)
    {
        int at = text.IndexOf(words, StringComparison.OrdinalIgnoreCase);
        if (at < 0) at = Math.Max(0, text.IndexOf(words.Split(' ')[0], StringComparison.OrdinalIgnoreCase));
        int from = at, to = at;
        while (from > 0 && text[from - 1] != '\n' && !(text[from - 1] == ' ' && from > 1 && text[from - 2] is '.' or '?' or '!')) from--;
        while (to < text.Length && text[to] != '\n' && !(text[to] is '.' or '?' or '!' && (to + 1 == text.Length || text[to + 1] == ' '))) to++;
        var line = text[from..Math.Min(text.Length, to + 1)].Trim();
        return line.Length <= 160 ? line : line[..157].TrimEnd() + "…";
    }
}

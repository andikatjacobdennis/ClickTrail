using System.Globalization;
using System.Text;

namespace ClickTrail.Export.Ai;

/// <summary>One guide found in a folder.</summary>
public sealed record GuideInfo(string Path, string Title, int Steps, DateTimeOffset? Recorded, string? Summary);

/// <summary>
/// Finds the guides in a folder (projects, Markdown and JSON exports) and writes an index in the plain
/// <c>llms.txt</c> style, so an AI assistant pointed at the folder can find the right guide quickly.
/// </summary>
public static class GuideIndex
{
    public const string FileName = "llms.txt";
    public const int MaxGuides = 2000;

    public static IReadOnlyList<GuideInfo> Find(string folder, bool recursive = true)
    {
        var result = new List<GuideInfo>();
        var options = new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true, MaxRecursionDepth = 6 };
        foreach (var file in Directory.EnumerateFiles(folder, "*", options))
        {
            if (result.Count >= MaxGuides) break;
            var ext = Path.GetExtension(file).ToLowerInvariant();
            try
            {
                if (ext == ProjectFile.Extension)
                {
                    using var doc = ProjectFile.Open(file);
                    var s = doc.Session;
                    result.Add(new GuideInfo(file, s.DisplayTitle, s.Steps.Count, s.StartedAt, FirstLine(s.Summary)));
                }
                else if (file.EndsWith(".steps.json", StringComparison.OrdinalIgnoreCase) || (ext == ".json" && LooksLikeSteps(file)))
                {
                    using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(file));
                    var root = json.RootElement;
                    if (root.TryGetProperty("schema", out var schema) && schema.GetString() == StepsJson.Schema)
                    {
                        result.Add(new GuideInfo(file, root.GetProperty("title").GetString() ?? Path.GetFileNameWithoutExtension(file),
                            root.TryGetProperty("stepCount", out var n) ? n.GetInt32() : 0,
                            root.TryGetProperty("startedAt", out var t) && DateTimeOffset.TryParse(t.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
                            root.TryGetProperty("introduction", out var i) ? FirstLine(i.GetString()) : null));
                    }
                }
                else if (ext == ".md" && File.Exists(Path.ChangeExtension(file, null) + ".steps.json") is false && IsClickTrailMarkdown(file, out var title, out var steps))
                {
                    result.Add(new GuideInfo(file, title, steps, null, null));
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                           or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
            {
                // Not a guide, or damaged: leave it out of the index.
            }
        }
        return result.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// A steps file names its schema at the start: only files whose first few kilobytes do are read whole. A folder
    /// can hold thousands of other JSON files, and reading each of them whole made indexing slow.
    /// </summary>
    private static bool LooksLikeSteps(string file)
    {
        if (new FileInfo(file).Length >= 64L * 1024 * 1024) return false;
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        var head = new byte[4096];
        int read = fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return Encoding.UTF8.GetString(head, 0, read).Contains(StepsJson.Schema, StringComparison.Ordinal);
    }

    private static bool IsClickTrailMarkdown(string file, out string title, out int steps)
    {
        title = "";
        steps = 0;
        if (new FileInfo(file).Length > 32L * 1024 * 1024) return false;
        var lines = File.ReadLines(file).Take(20_000).ToList();
        if (!lines.Any(l => l.StartsWith("## Step ", StringComparison.Ordinal))) return false;
        title = lines.FirstOrDefault(l => l.StartsWith("# ", StringComparison.Ordinal))?[2..].Trim() ?? Path.GetFileNameWithoutExtension(file);
        steps = lines.Count(l => l.StartsWith("## Step ", StringComparison.Ordinal) || l.StartsWith("### Step ", StringComparison.Ordinal));
        return true;
    }

    private static string? FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var line = text.Split('\n')[0].Trim();
        return line.Length > 200 ? line[..200] + "…" : line;
    }

    /// <summary>The index text: a title, a one-line description, and a linked list of guides.</summary>
    public static string Write(string folder, IReadOnlyList<GuideInfo> guides)
    {
        var sb = new StringBuilder();
        var name = new DirectoryInfo(folder).Name;
        sb.Append("# ").Append(name).Append(" — step-by-step guides\n\n");
        sb.Append("> ").Append(guides.Count.ToString(CultureInfo.InvariantCulture))
          .Append(guides.Count == 1 ? " guide" : " guides")
          .Append(" recorded with ClickTrail. Each guide lists numbered steps with screenshots. ")
          .Append(".ctrail files are projects; .steps.json files follow the ").Append(StepsJson.Schema).Append(" schema.\n\n");
        sb.Append("## Guides\n\n");
        foreach (var g in guides)
        {
            var rel = Path.GetRelativePath(folder, g.Path).Replace('\\', '/');
            sb.Append("- [").Append(g.Title.Replace("]", ")")).Append("](").Append(Uri.EscapeDataString(rel).Replace("%2F", "/")).Append("): ");
            sb.Append(g.Steps.ToString(CultureInfo.InvariantCulture)).Append(g.Steps == 1 ? " step" : " steps");
            if (g.Recorded is { } d) sb.Append(", recorded ").Append(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            if (g.Summary is { } s) sb.Append(". ").Append(s);
            sb.Append('\n');
        }
        return sb.ToString();
    }
}

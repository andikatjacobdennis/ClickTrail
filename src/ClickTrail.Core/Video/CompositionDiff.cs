using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

public enum SceneChangeKind { Same, Changed, Added, Removed, Moved }

/// <summary>What became of a scene between two versions: its number before and after (1 = first; null where it is not there) and each thing that changed.</summary>
public sealed record SceneChange(SceneChangeKind Kind, int? Before, int? After, string Name, IReadOnlyList<string> Details);

/// <summary>What changed between two versions of a composition: the video's own settings, then scene by scene.</summary>
public sealed record VersionChanges(IReadOnlyList<string> Video, IReadOnlyList<SceneChange> Scenes)
{
    public bool Any => Video.Count > 0 || Scenes.Any(s => s.Kind != SceneChangeKind.Same);

    /// <summary>The changes as text, for a note with a new upload; "Nothing changed." when there are none.</summary>
    public string Text()
    {
        if (!Any) return "Nothing changed.\n";
        var sb = new StringBuilder();
        if (Video.Count > 0)
        {
            sb.Append("The video:\n");
            foreach (var line in Video) sb.Append("- ").Append(line).Append('\n');
        }
        foreach (var s in Scenes.Where(s => s.Kind != SceneChangeKind.Same))
        {
            if (sb.Length > 0) sb.Append('\n');
            string N(int? n) => n!.Value.ToString(CultureInfo.InvariantCulture);
            sb.Append(s.Kind switch
            {
                SceneChangeKind.Added => $"Scene {N(s.After)} is new: {s.Name}",
                SceneChangeKind.Removed => $"Scene {N(s.Before)} was taken out: {s.Name}",
                SceneChangeKind.Moved => $"Scene {N(s.Before)} is now scene {N(s.After)}: {s.Name}",
                _ => $"Scene {N(s.After)} changed{(s.Before == s.After ? "" : $" (it was scene {N(s.Before)})")}: {s.Name}",
            }).Append('\n');
            foreach (var d in s.Details) sb.Append("- ").Append(d).Append('\n');
        }
        return sb.ToString();
    }
}

/// <summary>
/// Compares two versions of a composition. Scenes that are the same are matched first; between them, a scene is
/// matched with the one most like it (the same kind with much the same words, code or title), so a changed scene is
/// shown as changed rather than as one taken out and another put in.
/// </summary>
public static class CompositionDiff
{
    public static VersionChanges Of(VideoComposition before, VideoComposition after)
    {
        var a = Whole(before);
        var b = Whole(after);
        var video = new List<string>();
        foreach (var key in a.Select(p => p.Key).Union(b.Select(p => p.Key)).Where(k => k is not ("scenes" or "schema")))
            Compare(key, a[key], b[key], video);
        var x = before.Scenes.Select(s => Node(s)).ToList();
        var y = after.Scenes.Select(s => Node(s)).ToList();
        var matches = Match(x, y);
        // In the order of the new version; scenes taken out are listed where they were.
        var list = new List<SceneChange>();
        var from = new Dictionary<int, int>();
        foreach (var (i, j) in matches) from[j] = i;
        var kept = InOrder(matches);
        int next = 0;
        var gone = Enumerable.Range(0, x.Count).Except(matches.Select(m => m.I)).ToList();
        void Gone(int upTo)
        {
            while (next < gone.Count && gone[next] < upTo)
            {
                list.Add(new SceneChange(SceneChangeKind.Removed, gone[next] + 1, null, Name(before.Scenes[gone[next]]), Array.Empty<string>()));
                next++;
            }
        }
        for (int j = 0; j < y.Count; j++)
        {
            if (!from.TryGetValue(j, out int i))
            {
                list.Add(new SceneChange(SceneChangeKind.Added, null, j + 1, Name(after.Scenes[j]), Array.Empty<string>()));
                continue;
            }
            if (kept.Contains((i, j))) Gone(i);
            var details = new List<string>();
            foreach (var key in x[i].Select(p => p.Key).Union(y[j].Select(p => p.Key)).ToList()) Compare(key, x[i][key], y[j][key], details);
            var kind = details.Count > 0 ? SceneChangeKind.Changed : kept.Contains((i, j)) ? SceneChangeKind.Same : SceneChangeKind.Moved;
            list.Add(new SceneChange(kind, i + 1, j + 1, Name(after.Scenes[j]), details));
        }
        Gone(int.MaxValue);
        return new VersionChanges(video, list);
    }

    /// <summary>A scene in a few words: its kind and its title, or the start of its narration.</summary>
    public static string Name(Scene s)
    {
        string kind = s.Kind.ToString().ToLowerInvariant();
        string words = s.Title is { Length: > 0 } t ? TitleMarks.Plain(t) : s.Caption is { Length: > 0 } c ? c : s.Narration ?? "";
        words = words.Replace('\n', ' ').Trim();
        if (words.Length > 60) words = words[..57].TrimEnd() + "…";
        return words.Length == 0 ? kind : $"{kind} “{words}”";
    }

    private static JsonObject Whole(VideoComposition c) => (JsonObject)JsonSerializer.SerializeToNode(c, VideoComposition.Json)!;
    private static JsonObject Node(Scene s) => (JsonObject)JsonSerializer.SerializeToNode(s, VideoComposition.Json)!;

    /// <summary>Pairs of scenes (before, after): the same ones by the longest run they share, then the most alike of the rest.</summary>
    private static List<(int I, int J)> Match(List<JsonObject> x, List<JsonObject> y)
    {
        var a = x.Select(s => s.ToJsonString()).ToList();
        var b = y.Select(s => s.ToJsonString()).ToList();
        var common = new int[a.Count + 1, b.Count + 1];
        for (int i = a.Count - 1; i >= 0; i--)
            for (int j = b.Count - 1; j >= 0; j--)
                common[i, j] = a[i] == b[j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
        var pairs = new List<(int, int)>();
        for (int i = 0, j = 0; i < a.Count && j < b.Count;)
        {
            if (a[i] == b[j]) pairs.Add((i++, j++));
            else if (common[i + 1, j] >= common[i, j + 1]) i++;
            else j++;
        }
        var left = Enumerable.Range(0, a.Count).Except(pairs.Select(p => p.Item1)).ToList();
        var right = Enumerable.Range(0, b.Count).Except(pairs.Select(p => p.Item2)).ToList();
        // One that only moved is the same scene in another place.
        foreach (var i in left.ToList())
            if (right.FirstOrDefault(j => a[i] == b[j], -1) is var j and >= 0) { pairs.Add((i, j)); left.Remove(i); right.Remove(j); }
        var alike = left.SelectMany(i => right.Select(j => (I: i, J: j, Share: Alike(x[i], y[j])))).Where(p => p.Share >= 0.4)
            .OrderByDescending(p => p.Share).ThenBy(p => Math.Abs(p.I - p.J));
        foreach (var (i, j, _) in alike)
            if (left.Contains(i) && right.Contains(j)) { pairs.Add((i, j)); left.Remove(i); right.Remove(j); }
        // What is left in the same place, between the same two scenes, and of the same kind was written anew.
        var kept = pairs.ToList();
        (int, int) Gap(int at, Func<(int I, int J), int> side) => (kept.Where(p => side(p) < at).Select(side).DefaultIfEmpty(-1).Max(), kept.Where(p => side(p) > at).Select(side).DefaultIfEmpty(-1).Min());
        int Other(int at) => at < 0 ? -1 : kept.First(p => p.Item1 == at).Item2;
        foreach (var i in left.ToList())
        {
            var (from, to) = Gap(i, p => p.I);
            int same = right.FirstOrDefault(j => Gap(j, p => p.J) == (Other(from), Other(to)) && x[i]["kind"]?.ToJsonString() == y[j]["kind"]?.ToJsonString(), -1);
            if (same >= 0) { pairs.Add((i, same)); left.Remove(i); right.Remove(same); }
        }
        return pairs;
    }

    /// <summary>The matched pairs that kept their order: the longest run of them (the others moved).</summary>
    private static HashSet<(int, int)> InOrder(List<(int I, int J)> pairs)
    {
        var p = pairs.OrderBy(x => x.J).ToList();
        var best = new int[p.Count];
        var before = new int[p.Count];
        int last = -1;
        for (int k = 0; k < p.Count; k++)
        {
            (best[k], before[k]) = (1, -1);
            for (int m = 0; m < k; m++) if (p[m].I < p[k].I && best[m] + 1 > best[k]) (best[k], before[k]) = (best[m] + 1, m);
            if (last < 0 || best[k] > best[last]) last = k;
        }
        var kept = new HashSet<(int, int)>();
        for (int k = last; k >= 0; k = before[k]) kept.Add(p[k]);
        return kept;
    }

    /// <summary>How alike two scenes are (0 to 1): the share of the words of their titles, narration and code they have in common; 0 for scenes of two kinds.</summary>
    private static double Alike(JsonObject a, JsonObject b)
    {
        if (a["kind"]?.ToJsonString() != b["kind"]?.ToJsonString()) return 0;
        HashSet<string> Words(JsonObject o) => string.Join(" ", new[] { "title", "narration", "code", "caption", "subtitle" }.Select(k => o[k]?.ToString() ?? ""))
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var x = Words(a);
        var y = Words(b);
        if (x.Count == 0 && y.Count == 0) return 0.5;
        int same = x.Count(y.Contains);
        return same * 2.0 / Math.Max(1, x.Count + y.Count);
    }

    private static void Compare(string name, JsonNode? a, JsonNode? b, List<string> changes)
    {
        if (JsonNode.DeepEquals(a, b)) return;
        if (a is null) { changes.Add($"{name} added: {Short(b!)}"); return; }
        if (b is null) { changes.Add($"{name} taken out (it was {Short(a)})"); return; }
        if (a is JsonObject x && b is JsonObject y)
        {
            foreach (var key in x.Select(p => p.Key).Union(y.Select(p => p.Key)).ToList()) Compare(name + "." + key, x[key], y[key], changes);
            return;
        }
        if (a is JsonArray m && b is JsonArray n)
        {
            if (m.Count == n.Count && m.Count <= 40)
            {
                for (int i = 0; i < m.Count; i++) Compare($"{name} {i + 1}", m[i], n[i], changes);
                return;
            }
            changes.Add($"{name}: {m.Count} before, {n.Count} now");
            return;
        }
        if (a is JsonValue va && b is JsonValue vb && va.TryGetValue<string>(out var s) && vb.TryGetValue<string>(out var t) && (s.Contains('\n') || t.Contains('\n')))
        {
            // Text of several lines (code): how many lines went and came.
            var lines = CodeDiff.Of(s.Replace("\r\n", "\n").Split('\n'), t.Replace("\r\n", "\n").Split('\n'));
            int gone = lines.Count(l => l.Kind == DiffKind.Removed), come = lines.Count(l => l.Kind == DiffKind.Added);
            changes.Add($"{name}: {come} line{(come == 1 ? "" : "s")} added, {gone} taken out");
            return;
        }
        changes.Add($"{name}: {Short(a)} → {Short(b)}");
    }

    private static string Short(JsonNode node)
    {
        var text = node is JsonValue v && v.TryGetValue<string>(out var s) ? "“" + s.Replace("\r", "").Replace('\n', ' ') + "”"
            : node is JsonArray list ? $"{list.Count} item{(list.Count == 1 ? "" : "s")}" : node is JsonObject ? "set" : node.ToJsonString();
        return text.Length <= 90 ? text : text[..86].TrimEnd() + "…”";
    }
}

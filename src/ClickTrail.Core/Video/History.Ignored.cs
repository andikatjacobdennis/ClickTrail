using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>A folder with files, and the rules that say which of them version control leaves alone.</summary>
public sealed class HistoryIgnored
{
    /// <summary>The files, with their folders ("src/app.js"); a name that ends in / is an empty folder.</summary>
    [JsonConverter(typeof(NamesConverter))] public List<string> Files { get; set; } = new();
    /// <summary>The rules, one a line, as they stand in the file of rules; lines that start with # say something.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Rules { get; set; } = new();
    /// <summary>When each rule comes (without them: with the sentences).</summary>
    public List<Moment> At { get; set; } = new();
}

/// <summary>The rules of ignored files, read and worked out as the version control program does.</summary>
internal static class IgnoreRules
{
    /// <param name="Back">It brings back what a rule before it ignores ("!keep.log").</param>
    /// <param name="Folders">It is only for folders ("bin/").</param>
    /// <param name="Rooted">It is a path from the folder of the rules, not a name in any folder.</param>
    internal sealed record Rule(string Text, bool Back, bool Folders, bool Rooted, string Body, Regex Match);

    /// <summary>A line as a rule; null for an empty line and for one that starts with #.</summary>
    public static Rule? Read(string line)
    {
        string t = line.TrimEnd('\r');
        // Spaces at the end count only after a backslash.
        while (t.EndsWith(' ') && !t.EndsWith("\\ ", StringComparison.Ordinal)) t = t[..^1];
        if (t.Length == 0 || t[0] == '#') return null;
        bool back = t[0] == '!';
        if (back) t = t[1..];
        bool folders = t.EndsWith('/');
        t = t.TrimEnd('/');
        bool rooted = t.Contains('/');
        t = t.TrimStart('/');
        return t.Length == 0 ? null : new Rule(line.Trim(), back, folders, rooted, t, new Regex(Pattern(t), RegexOptions.NonBacktracking | RegexOptions.CultureInvariant));
    }

    /// <summary>"*.log" as names given to a command stand for files: * goes into folders too.</summary>
    public static bool Glob(string pattern, string path) =>
        Regex.IsMatch(path, "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    private static string Pattern(string glob)
    {
        var r = new StringBuilder("^");
        for (int i = 0; i < glob.Length; i++)
        {
            char c = glob[i];
            if (c == '*')
            {
                int j = i;
                while (j < glob.Length && glob[j] == '*') j++;
                bool alone = j - i >= 2 && (i == 0 || glob[i - 1] == '/');
                if (alone && j < glob.Length && glob[j] == '/') { r.Append("(?:.*/)?"); i = j; }        // "**/": any folders, or none
                else if (alone && j == glob.Length) { r.Append(".+"); i = j - 1; }                      // "/**": all that is in it
                else { r.Append("[^/]*"); i = j - 1; }
            }
            else if (c == '?') r.Append("[^/]");
            else if (c == '[' && glob.IndexOf(']', Math.Min(glob.Length - 1, i + 2)) is var end && end > i + 1)
            {
                string inside = glob[(i + 1)..end];
                bool not = inside[0] is '!' or '^';
                r.Append('[').Append(not ? "^/" : "").Append((not ? inside[1..] : inside).Replace("\\", "\\\\").Replace("[", "\\[").Replace("^", "\\^")).Append(']');
                i = end;
            }
            else if (c == '\\' && i + 1 < glob.Length) r.Append(Regex.Escape(glob[++i].ToString()));
            else r.Append(Regex.Escape(c.ToString()));
        }
        return r.Append('$').ToString();
    }

    private static bool Fits(Rule rule, string path, bool folder)
    {
        if (rule.Folders && !folder) return false;
        return rule.Match.IsMatch(rule.Rooted ? path : path[(path.LastIndexOf('/') + 1)..]);
    }

    /// <summary>What becomes of a file or a folder.</summary>
    /// <param name="Rule">The rule that decides (from 0); null when none says anything.</param>
    /// <param name="Through">The ignored folder it is in, when that is why.</param>
    internal readonly record struct Verdict(bool Ignored, int? Rule, string? Through);

    /// <param name="count">How many of the rules count (the first so many).</param>
    public static Verdict Of(string path, bool folder, IReadOnlyList<Rule?> rules, int count)
    {
        int? Last(string p, bool isFolder)
        {
            for (int k = Math.Min(count, rules.Count) - 1; k >= 0; k--) if (rules[k] is { } rule && Fits(rule, p, isFolder)) return k;
            return null;
        }
        // Once a folder is ignored nobody looks into it, so no rule can bring back what is in it.
        for (int cut = path.IndexOf('/'); cut > 0; cut = path.IndexOf('/', cut + 1))
            if (Last(path[..cut], true) is { } over && !rules[over]!.Back) return new(true, over, path[..cut] + "/");
        var own = Last(path, folder);
        return new(own is { } k2 && !rules[k2]!.Back, own, null);
    }

    /// <summary>What a rule is for, in plain words; null when it is written in a way that is not simply said.</summary>
    public static string? Say(Rule r)
    {
        string body = r.Body;
        bool plain = body.IndexOfAny(new[] { '*', '?', '[', '\\' }) < 0;
        string? what =
            plain && r.Folders && !r.Rooted ? $"every folder called {body}, with all that is in it"
            : plain && r.Folders ? $"the folder {body}, with all that is in it"
            : plain && !r.Rooted ? $"everything called {body}, in any folder"
            : plain && !body.Contains('/') ? $"{body} in this folder, not in those inside it"
            : plain ? $"only {body}"
            : !r.Rooted && !r.Folders && Regex.IsMatch(body, @"^\*\.[\w.-]+$") ? $"every file that ends in {body[1..]}, in any folder"
            : null;
        return what is null ? null : r.Back ? "not ignored after all: " + (plain && !r.Rooted ? body : what) : "ignored: " + what;
    }
}

public sealed partial class HistoryFamily
{
    private const int MostRows = 18;

    /// <summary>One line of the tree: a folder or a file, and how deep it is.</summary>
    internal sealed record TreeRow(string Path, string Name, bool Folder, int Depth);

    /// <summary>The files as a tree: in each folder its folders first, then its files, by name.</summary>
    internal static IReadOnlyList<TreeRow> Tree(IEnumerable<string> files)
    {
        var paths = files.Select(f => f.Replace('\\', '/').Trim().TrimStart('/')).Where(f => f.Length > 0).Distinct().ToList();
        var rows = new List<TreeRow>();
        void Into(string folder, int depth)
        {
            var under = paths.Where(p => p.StartsWith(folder, StringComparison.Ordinal) && p.Length > folder.Length).Select(p => p[folder.Length..]).ToList();
            foreach (var name in under.Where(u => u.Contains('/')).Select(u => u[..u.IndexOf('/')]).Distinct().Order(StringComparer.OrdinalIgnoreCase))
            {
                rows.Add(new TreeRow(folder + name, name + "/", true, depth));
                Into(folder + name + "/", depth + 1);
            }
            foreach (var name in under.Where(u => !u.Contains('/')).Order(StringComparer.OrdinalIgnoreCase)) rows.Add(new TreeRow(folder + name, name, false, depth));
        }
        Into("", 0);
        return rows;
    }

    private static IEnumerable<string> IgnoredProblems(HistoryIgnored g)
    {
        var rows = Tree(g.Files);
        if (rows.Count == 0) yield return "\"ignored\" needs \"files\": [\"src/app.js\", \"app.log\"].";
        if (rows.Count > MostRows) yield return $"\"ignored\" shows {rows.Count} files and folders: keep to {MostRows}.";
        if (rows.FirstOrDefault(r => r.Depth > 5) is { } deep) yield return $"\"ignored\": {deep.Path} is too deep in folders to be shown: at most 5 folders.";
        if (g.Rules.All(r => IgnoreRules.Read(r) is null)) yield return "\"ignored\" needs \"rules\": [\"*.log\", \"bin/\"].";
        if (g.Rules.Count > 14) yield return $"\"ignored\" has {g.Rules.Count} lines of rules: keep to 14.";
        foreach (var rule in g.Rules.Where(r => r.Length > 44)) yield return $"\"ignored\": the rule \"{Cut(rule, 60)}\" is too long to be shown.";
    }

    private static string DescribeIgnored(HistoryIgnored g)
    {
        var rules = g.Rules.Select(IgnoreRules.Read).ToList();
        var files = Tree(g.Files).Where(r => !r.Folder).ToList();
        var ignored = files.Where(f => IgnoreRules.Of(f.Path, false, rules, rules.Count).Ignored).Select(f => f.Path).ToList();
        return $"A folder with {Count(files.Count, "file")} and the rules {And(rules.Where(r => r is not null).Select(r => r!.Text).ToList())}. "
            + (ignored.Count == 0 ? "None of the files is ignored." : $"Ignored: {And(ignored.Take(6).ToList())}{(ignored.Count > 6 ? $" and {ignored.Count - 6} more" : "")}.");
    }

    private static ScenePlan PlanIgnored(HistoryIgnored g, PlanInput input)
    {
        var rows = Tree(g.Files).Take(MostRows).ToList();
        var rules = g.Rules.Take(14).Select(IgnoreRules.Read).ToList();
        bool tall = input.Tall;
        double gap = 36, noteHigh = tall ? 100 : 74;
        // Both are as wide as what they hold, so that a small folder is seen large.
        int longRule = Math.Max(12, g.Rules.Select(r => r.Length).DefaultIfEmpty(0).Max()), longWhy = Math.Max(5, rules.Where(r => r is not null).Select(r => r!.Text.Length + (r.Text.EndsWith('/') ? 3 : 0)).DefaultIfEmpty(5).Max());
        double pillW = Math.Clamp(longWhy * 22 * FigureKit.CodeLetter + 72, 170, tall ? 300 : 340);
        double names1 = rows.Select(r => r.Depth * 38 + r.Name.Length * 27 * 0.55 + 46).DefaultIfEmpty(200).Max(), treeNeeds = names1 + pillW + 24 + 20 + 30;
        double u = 1, rowHigh, treeHigh, rulesHigh;
        do
        {
            rowHigh = 46 * u;
            (treeHigh, rulesHigh) = (rows.Count * rowHigh + 36, Math.Max(tall ? 0 : 240, 42 + 28 + Math.Max(2, rules.Count) * 28 * u * FigureKit.CodeLine));
            // An upright frame has height to spare.
            if (!tall || treeNeeds * (u + 0.05) > 900 || (rulesHigh + treeHigh) * (u + 0.05) / u + gap + noteHigh > 1060 || u > 1.3) break;
            u += 0.05;
        } while (true);
        pillW *= u;
        double treeW = tall ? 900 : Math.Clamp(treeNeeds, 640, 1040), rulesW = tall ? 900 : Math.Clamp((longRule + 3) * 28 * FigureKit.CodeLetter + 44, 380, 640);
        double w = tall ? 900 : rulesW + gap + treeW, high = tall ? rulesHigh + gap + treeHigh : Math.Max(rulesHigh, treeHigh);
        var sheet = new FigureSheet(w, high + noteHigh);
        double rulesTop = tall ? 0 : Math.Max(0, (high - Math.Max(rulesHigh, treeHigh)) / 2), treeLeft = tall ? 0 : rulesW + gap, treeTop = tall ? rulesHigh + gap : rulesTop;

        var window = sheet.CodeWindow(0, rulesTop, rulesW, rulesHigh, Array.Empty<string>(), null, ".gitignore", 28 * u, true, Math.Max(2, rules.Count), longRule);
        var panel = sheet.Area(treeLeft, treeTop, treeW, treeHigh, "", "panel", "line");
        (panel.Corner, panel.Name) = (14, "tree");
        var names = new List<Figure>();
        double Y(int k) => treeTop + 18 + (k + 0.5) * rowHigh;
        for (int k = 0; k < rows.Count; k++)
        {
            var r = rows[k];
            double x = treeLeft + 24 + r.Depth * 38 * u, room = treeW - 48 - r.Depth * 38 * u - pillW - 12;
            var line = sheet.Label(x, Y(k), room, r.Folder ? r.Name : Fitted(r.Name, room - 27 * u - 12, 27 * u, ShortName), 27 * u, "ink", "left", r.Folder ? "semibold" : "regular");
            (line.Icon, line.IconSize, line.Name) = (r.Folder ? "folder" : "file", 27 * u, "file " + r.Path);
            names.Add(line);
        }
        var note = sheet.Label(w / 2, high + noteHigh / 2 + 8, w - 20, "", 28, "soft", "center", "regular", tall ? 2 : 1);
        note.Name = "note";

        // Each rule is a step; a line that only says something comes with the rule after it.
        var real = Enumerable.Range(0, rules.Count).Where(k => rules[k] is not null).ToList();
        double Typing(int k) => Math.Clamp(g.Rules[k].Length * 0.07, 0.35, 1.6);
        var takes = real.Select(k => Typing(k) + 1.3).ToList();
        var times = input.Steps(real.Select((_, i) => i < g.At.Count ? g.At[i] : (Moment?)null).ToList(), takes, start: 0.9);
        var keys = new List<double>();
        var others = new List<(double, KeyKind)>();
        var was = rows.Select(_ => new IgnoreRules.Verdict(false, null, null)).ToList();
        var pills = new Figure?[rows.Count];
        double end = 0.8;
        int shown = 0;
        for (int i = 0; i < real.Count; i++)
        {
            int k = real[i];
            double t = times[i], typed = t + Typing(k);
            for (; shown < k; shown++) { var said = window.Add(g.Rules[shown]); (said.Ink, said.Name) = ("#8492A6", "rule " + (shown + 1)); said.Show(t - 0.1); window.Numbers[^1].Show(t - 0.1); }
            var line = window.Add(g.Rules[k]);
            shown = k + 1;
            line.Name = "rule " + (k + 1);
            if (note.LastText.Length > 0) note.Say(t - 0.1, "", 0.2);
            window.Numbers[^1].Show(t - 0.05, "fade", 0.15);
            line.Show(t, "type", typed - t);
            for (int c = 0; c < g.Rules[k].Length; c++) keys.Add(t + (typed - t) * c / g.Rules[k].Length);
            others.Add((typed + 0.1, KeyKind.Enter));
            window.Mark(k, k, t, i + 1 < times.Length ? times[i + 1] - 0.1 : null);

            // What it changes: files go grey with the rule that did it, or come back.
            int gone = 0, back = 0, changed = 0;
            bool blocked = false;
            for (int r = 0; r < rows.Count; r++)
            {
                var now = IgnoreRules.Of(rows[r].Path, rows[r].Folder, rules, k + 1);
                if (rules[k]!.Back && now is { Ignored: true, Through: { } } && IgnoreRules.Of(rows[r].Path, rows[r].Folder, new[] { rules[k] }, 1).Rule is not null) blocked = true;
                if (now.Equals(was[r])) continue;
                double at = typed + 0.25 + Math.Min(changed++ * 0.09, 0.7);
                if (now.Ignored && !was[r].Ignored && !rows[r].Folder) gone++;
                if (!now.Ignored && was[r].Ignored && !rows[r].Folder) back++;
                pills[r]?.Hide(at, 0.2);
                pills[r] = null;
                names[r].Fade(at, now.Ignored ? 0.42 : 1, 0.4);
                if (now.Rule is { } by)
                {
                    string words = now.Through is { } folder && rows[r].Path + "/" != folder ? "in " + folder : rules[by]!.Text;
                    var pill = sheet.Box(treeLeft + treeW - 20 - pillW / 2, Y(r), pillW, 36 * u, words, now.Ignored ? "warn-soft" : "good-soft", now.Ignored ? "warn" : "good", "ink", 22 * u);
                    (pill.Shape, pill.Font, pill.Name, pill.Pad) = ("pill", "code", "why " + rows[r].Path, 16);
                    (pill.Icon, pill.IconSize) = (now.Ignored ? "eye-off" : "tick", 22 * u);
                    pill.Show(at, "right", 0.35);
                    pills[r] = pill;
                }
                was[r] = now;
            }
            string? means = IgnoreRules.Say(rules[k]!);
            string came = blocked && back == 0 ? "It brings nothing back: its folder is ignored, so nobody looks inside"
                : gone + back + changed == 0 ? "No file here changes with it"
                : back > 0 ? $"{Count(back, "file")} {(back == 1 ? "is" : "are")} back" : gone > 0 ? $"{Count(gone, "file")} ignored" : "";
            note.Say(typed + 0.3, means is null || blocked && back == 0 ? came : char.ToUpperInvariant(means[0]) + means[1..] + (came.Length > 0 ? $" ({came.ToLowerInvariant()})" : ""));
            end = Math.Max(end, typed + 1.3);
        }
        return new FigurePlan(sheet) { Steps = times, Keys = keys, OtherKeys = others, End = end };
    }
}

using System.Globalization;

namespace ClickTrail.Core.Video;

public sealed partial class VoiceLayer
{
    /// <summary>
    /// Describe what is drawn for viewers who cannot see it: scenes with a diagram, a formula, a chart, a structure, memory
    /// or another drawing get a "description" made from what they hold, spoken on the audio-description track. A
    /// scene's own "description" is used where it has one.
    /// </summary>
    public bool Describe { get; set; }
}

/// <summary>
/// What a scene shows, in words, made from what it holds: for the audio-description track, for the pictures of an
/// article, and for notes under slides.
/// </summary>
public static class SceneWords
{
    /// <summary>The longest description: enough to follow the picture, short enough to be said.</summary>
    public const int Longest = 420;

    /// <summary>Whether the scene is a drawing whose meaning is lost to a viewer who only hears the narration.</summary>
    internal static bool Drawn(Scene s) => SceneFamilies.Of(s.Kind) is not null
        || s.Kind is SceneKind.Diagram or SceneKind.Memory or SceneKind.Math or SceneKind.Chart or SceneKind.Structure or SceneKind.Plot or SceneKind.Game or SceneKind.Stage or SceneKind.Layers or SceneKind.Flow;

    /// <summary>The scene's own description, or one made from what it holds; null for a scene with nothing to describe.</summary>
    public static string? For(Scene s)
    {
        if (s.Description is { Length: > 0 } own) return MathInText.Said(own.Trim());
        string? words = SceneFamilies.Of(s.Kind)?.Describe(s) ?? Made(s);
        if (string.IsNullOrWhiteSpace(words)) return null;
        words = MathInText.Said(words.Trim());
        return words.Length <= Longest ? words : Shorter(words);
    }

    /// <summary>A title or a label as it is told: no marks, formulae in words.</summary>
    private static string Told(string text) => TitleMarks.Plain(MathInText.Said(text));

    /// <summary>A long description ends after its last whole sentence that fits.</summary>
    private static string Shorter(string words)
    {
        int end = words.LastIndexOf(". ", Longest, StringComparison.Ordinal);
        return end > Longest / 3 ? words[..(end + 1)] : words[..(Longest - 1)].TrimEnd(' ', ',', ';') + "…";
    }

    private static string? Made(Scene s)
    {
        string? title = s.Title is { Length: > 0 } t ? Told(t).Trim() : null;
        string about = title is null ? "" : $" about {title}";
        switch (s.Kind)
        {
            case SceneKind.Card:
            {
                if (s.Choices is { Count: > 0 } choices)
                    return Sentence(title ?? "A question") + " The choices are: " + string.Join("; ", choices.Select((c, k) => $"{(char)('A' + k)}, {c}")) + "."
                        + (s.Answer is { } right && right >= 1 && right <= choices.Count ? $" The answer is {(char)('A' + right - 1)}." : "");
                string points = s.Points.Count > 0 ? " " + string.Join("; ", s.Points.Select(p => Told(p.Text).Trim())) + "." : "";
                return title is null && points.Length == 0 ? null : (title is null ? "A list:" : Sentence(title)) + points;
            }
            case SceneKind.Code:
                return $"Code{(s.Language is { Length: > 0 } language ? " in " + LanguageName(language) : "")}{(title is null ? "" : ", " + title)}" + (s.Wrong is { Length: > 0 } ? ", the wrong way beside the right way." : ".");
            case SceneKind.Terminal:
            {
                var said = s.Steps.Select((_, k) => TerminalText.Said(s, k)).OfType<string>().ToList();
                return said.Count == 0 ? "A terminal." : "In a terminal, " + string.Join("; then ", said) + ".";
            }
            case SceneKind.Diagram:
            {
                var names = s.Nodes.Select(NameOf).Where(n => n.Length > 0).ToList();
                if (names.Count == 0) return null;
                var by = s.Nodes.GroupBy(n => n.Id).ToDictionary(g => g.Key, g => NameOf(g.First()));
                var links = s.Edges.Select(e => (From: by.GetValueOrDefault(e.From) ?? e.From, To: by.GetValueOrDefault(e.To) ?? e.To, e)).Where(x => x.From.Length > 0 && x.To.Length > 0)
                    .Select(x => $"{x.From} {Verb(x.e)} {x.To}").ToList();
                return $"A diagram{about} with {Listed(names)}." + (links.Count > 0 ? " " + string.Join("; ", links) + "." : "");
            }
            case SceneKind.Memory:
            {
                // As it stands at the end: a step that leaves out the stack or the heap keeps it as it was.
                if (MemoryState.Of(s) is not { Count: > 0 } states || states[^1] is not { } last || last.Stack.Count + last.Heap.Count + last.Statics.Count == 0) return null;
                string Cell(MemoryCell v) => v.IsNull ? $"{v.Name} is null" : v.IsReference ? $"{v.Name} points to {ObjectName(last, v.Ref!)}" : $"{v.Name} is {v.Value}";
                static string OnlyOne(string type) => ("aeiou".Contains(char.ToLowerInvariant(type[0]), StringComparison.Ordinal) ? "an " : "a ") + type;
                var stack = last.Stack.Select(f => (f.Name.Length > 0 ? $"in {f.Name}, " : "") + (f.Variables.Count == 0 ? "nothing yet" : string.Join(", ", f.Variables.Select(Cell)))).ToList();
                var heap = last.Heap.Select(o => (string.IsNullOrWhiteSpace(o.Type) ? "an object" : OnlyOne(o.Type.Trim())) + (o.Value is { Length: > 0 } v ? $" that holds {v}" : o.Fields.Count > 0 ? " whose " + string.Join(", ", o.Fields.Select(Cell)) : "")).ToList();
                return "Memory." + (last.Statics.Count > 0 ? " Static: " + string.Join(", ", last.Statics.Select(Cell)) + "." : "")
                    + (stack.Count > 0 ? " On the stack: " + string.Join("; ", stack) + "." : "") + (heap.Count > 0 ? " On the heap: " + string.Join("; ", heap) + "." : "");
            }
            case SceneKind.Math:
                return s.Math is { Count: > 0 } lines ? "Working on the board: " + string.Join("; ", lines.Select(l => l.Say is { Length: > 0 } own ? own.Trim() : SpokenMath.Say(l.Tex)).Where(l => l.Length > 0)) + "." : null;
            case SceneKind.Chart when s.Chart is { } chart:
            {
                string kind = chart.Type switch { ChartKind.Column => "A column chart", ChartKind.Bar => "A bar chart", ChartKind.Line => "A line chart", ChartKind.Area => "An area chart", ChartKind.Pie => "A pie chart", ChartKind.Donut => "A donut chart", ChartKind.Scatter => "A scatter chart", _ => "A histogram" };
                string Value(double v) => (chart.Prefix ?? "") + v.ToString("#,0.##", CultureInfo.InvariantCulture) + (chart.Suffix ?? "");
                var series = chart.Series.Where(x => x.Values.Count > 0).Take(3).Select(x => (x.Name.Length > 0 && chart.Series.Count > 1 ? x.Name + ": " : "")
                    + string.Join(", ", x.Values.Take(8).Select((v, k) => v is { } n ? $"{(k < chart.Labels.Count ? chart.Labels[k] + " " : "")}{Value(n)}" : null).OfType<string>())).ToList();
                return $"{kind}{about}." + (series.Count > 0 ? " " + string.Join("; ", series) + "." : "");
            }
            case SceneKind.Structure when s.Structure is { } structure:
            {
                string name = System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(structure.Type.ToString()).Replace('-', ' ');
                string article = "aeiou".Contains(name[0], StringComparison.Ordinal) ? "An" : "A";
                return $"{article} {name}{about}" + (structure.Items.Count > 0 ? " with " + Listed(structure.Items.Take(10).ToList()) : "") + ".";
            }
            case SceneKind.Plot when s.Plot is { } plot:
            {
                var curves = plot.Steps.Select(x => x.Curve).OfType<string>().Where(c => c.Length > 0).Distinct().Take(4).ToList();
                return curves.Count == 0 ? $"A plot{about}." : $"A plot{about}: the curve{(curves.Count == 1 ? "" : "s")} {Listed(curves.Select(c => "y = " + c).ToList())}.";
            }
            case SceneKind.Flow when s.Flow is { } flow:
                return $"Work moving through {Listed(flow.Stations.Select(x => x.Name ?? "a station").ToList())}.";
            case SceneKind.Layers: return $"A picture of layers{about}.";
            case SceneKind.Game: return $"A game screen{about}.";
            case SceneKind.Stage: return $"A scene with {Listed((s.Stage?.Characters ?? new()).Keys.ToList())}{about}.";
            case SceneKind.Footage:
            case SceneKind.Image: return (s.Caption is { Length: > 0 } caption ? Told(caption) : title) is { Length: > 0 } shown ? Sentence("A picture: " + shown) : null;
            case SceneKind.Step: return s.Caption is { Length: > 0 } step ? Sentence("The screen: " + Told(step)) : null;
            default: return null;
        }
    }

    private static string NameOf(DiagramNode n) => n.Title.Trim().Length > 0 ? Told(n.Title).Replace("\n", " ", StringComparison.Ordinal).Trim() : n.Lines.FirstOrDefault()?.Trim() ?? "";

    private static string ObjectName(MemoryState state, string id) => state.Heap.FirstOrDefault(o => o.Id == id) is { Type.Length: > 0 } o ? $"the {o.Type}" : id;

    private static string Verb(DiagramEdge e) => e.Label is { Length: > 0 } label ? $"({label.Trim()}) leads to" : e.Style switch
    {
        EdgeStyle.Inherits => "is a kind of", EdgeStyle.Implements => "implements", EdgeStyle.Creates => "creates", EdgeStyle.Contains => "contains", EdgeStyle.Calls => "calls",
        EdgeStyle.Depends => "depends on", EdgeStyle.Aggregates => "has", EdgeStyle.Requires => "requires", EdgeStyle.Line => "is linked to", _ => "points to",
    };

    private static string Listed(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "nothing", 1 => items[0], > 12 => string.Join(", ", items.Take(11)) + $" and {items.Count - 11} more", _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1],
    };

    private static string Sentence(string text) => text.Length > 0 && ".?!…:".Contains(text[^1], StringComparison.Ordinal) ? text : text + ".";

    /// <summary>A programming language's name as people write it ("csharp" is "C#").</summary>
    public static string LanguageName(string id) => id.Trim().ToLowerInvariant() switch
    {
        "csharp" or "cs" or "c#" => "C#", "cpp" or "c++" => "C++", "c" => "C", "fsharp" or "fs" or "f#" => "F#", "js" or "javascript" => "JavaScript", "ts" or "typescript" => "TypeScript",
        "py" or "python" => "Python", "sql" or "tsql" => "SQL", "html" => "HTML", "css" => "CSS", "json" => "JSON", "xml" => "XML", "xaml" => "XAML", "yaml" or "yml" => "YAML",
        "bash" or "sh" or "shell" => "shell", "powershell" or "ps1" => "PowerShell", "php" => "PHP", "go" => "Go", "rb" or "ruby" => "Ruby", "rust" or "rs" => "Rust", "java" => "Java", "kotlin" => "Kotlin", "swift" => "Swift", "dart" => "Dart",
        var other => other.Length > 0 ? char.ToUpperInvariant(other[0]) + other[1..] : other,
    };
}

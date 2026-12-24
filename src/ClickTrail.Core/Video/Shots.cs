namespace ClickTrail.Core.Video;

/// <summary>
/// A ready-made shot by its name, made into elements timed to the narration: a title reveal, a feature list, a before
/// and after, a big number, a quote, two things side by side, a checklist, or numbered steps.
/// </summary>
public sealed class Shot
{
    public string Name { get; set; } = "title-reveal";
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    /// <summary>The features, checks or steps; for "versus", the points of the first side.</summary>
    public List<string>? Items { get; set; }
    /// <summary>"versus": the points of the second side.</summary>
    public List<string>? Items2 { get; set; }
    /// <summary>"before-after": the words on either side; "versus": the two names.</summary>
    public List<string>? Labels { get; set; }
    public string? Image { get; set; }
    public string? Image2 { get; set; }
    public int? Step { get; set; }
    public int? Step2 { get; set; }
    /// <summary>"big-number".</summary>
    public double? Value { get; set; }
    public string? Prefix { get; set; }
    public string? Suffix { get; set; }
    public int? Decimals { get; set; }
    public Moment? At { get; set; }
}

public static class Shots
{
    public static readonly IReadOnlyList<string> Names = new[] { "title-reveal", "feature-list", "before-after", "big-number", "quote", "versus", "checklist", "steps" };

    public static IEnumerable<string> Problems(Shot s)
    {
        string name = s.Name.ToLowerInvariant();
        if (!Names.Contains(name)) { yield return $"there is no shot \"{s.Name}\"; use {string.Join(", ", Names)}."; yield break; }
        if (name is "title-reveal" or "quote" && string.IsNullOrWhiteSpace(s.Title)) yield return $"the shot \"{name}\" needs a \"title\".";
        if (name is "feature-list" or "checklist" or "steps" && s.Items is not { Count: >= 2 and <= 6 }) yield return $"the shot \"{name}\" needs 2 to 6 \"items\".";
        if (name == "versus" && (s.Items is not { Count: >= 1 and <= 5 } || s.Items2 is not { Count: >= 1 and <= 5 } || s.Labels is not { Count: 2 }))
            yield return "the shot \"versus\" needs two \"labels\", and \"items\" and \"items2\" with 1 to 5 points each.";
        if (name == "before-after" && ((s.Image is null) == (s.Step is null) || (s.Image2 is null) == (s.Step2 is null)))
            yield return "the shot \"before-after\" needs two pictures: \"image\" or \"step\", and \"image2\" or \"step2\".";
        if (name == "big-number" && s.Value is null) yield return "the shot \"big-number\" needs a \"value\".";
    }

    /// <summary>The shot as elements.</summary>
    public static IReadOnlyList<Element> Make(Shot s)
    {
        var made = new List<Element>();
        var at = s.At;
        Moment When(string item, double otherwise) => new() { Word = First(item), Seconds = otherwise };
        void Heading(double y = 0.14)
        {
            if (s.Title is { Length: > 0 } title) made.Add(new Element { Type = ElementType.Text, Text = title, X = 0.5, Y = y, Size = 1.25, Font = "bold", At = at, Enter = new Entrance { Kind = "rise", By = PieceBy.Word } });
        }
        switch (s.Name.ToLowerInvariant())
        {
            case "title-reveal":
                made.Add(new Element { Type = ElementType.Text, Text = s.Title, X = 0.5, Y = s.Subtitle is null ? 0.48 : 0.44, Size = 1.9, Font = "bold", Width = 0.86, At = at, Sweep = true, Enter = new Entrance { Kind = "rise", By = PieceBy.Letter, Seconds = 0.6, Ease = new Ease { Name = "snap" } } });
                made.Add(new Element { Type = ElementType.Shape, Shape = "underline", X = 0.5, Y = 0.565, Width = 0.16, At = After(at, 0.5) });
                if (s.Subtitle is { Length: > 0 } sub) made.Add(new Element { Type = ElementType.Text, Text = sub, X = 0.5, Y = 0.645, Size = 0.85, At = After(at, 0.8), Enter = new Entrance { Kind = "rise" } });
                break;
            case "quote":
                made.Add(new Element { Type = ElementType.Text, Text = "“", X = 0.13, Y = 0.3, Size = 5, Color = null, Font = "bold", Opacity = 0.35, At = at, Enter = new Entrance { Kind = "fade" } });
                made.Add(new Element { Type = ElementType.Text, Text = s.Title, Style = "big", X = 0.52, Y = 0.46, Width = 0.74, At = at, Enter = new Entrance { Kind = "rise", By = PieceBy.Word, Gap = 0.09 } });
                if (s.Subtitle is { Length: > 0 } who) made.Add(new Element { Type = ElementType.Text, Text = "— " + who, X = 0.52, Y = 0.72, Size = 0.85, At = After(at, 1.2), Enter = new Entrance { Kind = "fade" } });
                break;
            case "big-number":
                made.Add(new Element { Type = ElementType.Counter, Value = s.Value, Prefix = s.Prefix, Suffix = s.Suffix, Decimals = s.Decimals, X = 0.5, Y = 0.44, Size = 3.6, Seconds = 1.6, At = at, Enter = new Entrance { Kind = "pop" } });
                if (s.Title is { Length: > 0 } what) made.Add(new Element { Type = ElementType.Text, Text = what, X = 0.5, Y = 0.68, Size = 1.05, At = After(at, 0.5), Enter = new Entrance { Kind = "rise" } });
                break;
            case "before-after":
                Heading(0.1);
                made.Add(new Element { Type = ElementType.Compare, Image = s.Image, Step = s.Step, Image2 = s.Image2, Step2 = s.Step2, Labels = s.Labels ?? new() { "Before", "After" }, X = 0.5, Y = s.Title is null ? 0.5 : 0.54, Width = s.Title is null ? 0.8 : 0.72, Value = 0.98, At = at,
                    Moves = new() { new ElementMove { At = After(at, 0.8), Seconds = 1.6, Value = 0.06 }, new ElementMove { Seconds = 1.2, Value = 0.5 } } });
                break;
            case "versus":
            {
                Heading(0.12);
                // The panels are as tall as the longer side needs.
                int rows = Math.Max(s.Items!.Count, s.Items2!.Count);
                double gap = Math.Min(0.105, 0.44 / rows), tall = 0.21 + rows * gap, middle = s.Title is null ? 0.5 : 0.54, top = middle - tall / 2;
                for (int side = 0; side < 2; side++)
                {
                    double x = side == 0 ? 0.26 : 0.74;
                    var items = side == 0 ? s.Items : s.Items2;
                    made.Add(new Element { Type = ElementType.Panel, X = x, Y = middle, Width = 0.4, Height = tall, At = at, Enter = new Entrance { Kind = side == 0 ? "left" : "right" } });
                    made.Add(new Element { Type = ElementType.Text, Text = s.Labels![side], X = x, Y = top + 0.095, Size = 1.2, Font = "bold", Width = 0.36, At = After(at, 0.25) });
                    for (int i = 0; i < items.Count; i++)
                        made.Add(new Element { Type = ElementType.Text, Text = items[i], X = x, Y = top + 0.18 + (i + 0.5) * gap, Size = 0.85, Width = 0.36, At = When(items[i], 0.8 + (side * s.Items.Count + i) * 0.5), Enter = new Entrance { Kind = "rise" } });
                }
                made.Add(new Element { Type = ElementType.Badge, Text = "vs", X = 0.5, Y = middle, Size = 1.3, At = After(at, 0.5) });
                break;
            }
            case "steps":
            {
                Heading();
                int n = s.Items!.Count;
                double wide = 0.8 / n;
                for (int i = 0; i < n; i++)
                {
                    double x = 0.1 + wide * (i + 0.5);
                    var when = When(s.Items[i], 0.5 + i * 0.7);
                    if (i > 0) made.Add(new Element { Type = ElementType.Shape, Shape = "line", X = x - wide + 0.035, Y = 0.45, ToX = x - 0.035, ToY = 0.45, At = when, Thickness = 5 });
                    made.Add(new Element { Type = ElementType.Badge, Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), X = x, Y = 0.45, Size = 1.35, At = when });
                    made.Add(new Element { Type = ElementType.Text, Text = s.Items[i], X = x, Y = 0.6, Size = 0.75, Width = wide * 0.9, At = when, Enter = new Entrance { Kind = "rise" } });
                }
                break;
            }
            default:
            {
                Heading();
                bool ticks = s.Name.Equals("checklist", StringComparison.OrdinalIgnoreCase);
                double gap = Math.Min(0.14, 0.66 / s.Items!.Count), top = 0.55 - gap * (s.Items.Count - 1) / 2;
                // The list as a whole stands about the middle: its width from its longest line (about 0.013 of the frame a letter).
                double longest = Math.Clamp(s.Items.Max(x => TitleMarks.Plain(x).Length) * 0.013, 0.12, 0.66), left = Math.Max(0.12, 0.5 - (longest + 0.07) / 2);
                for (int i = 0; i < s.Items.Count; i++)
                {
                    var when = When(s.Items[i], 0.6 + i * 0.6);
                    double y = top + i * gap;
                    made.Add(ticks
                        ? new Element { Type = ElementType.Icon, Icon = "tick", X = left, Y = y, Size = 0.75, Color = "#4ADE80", At = when, Enter = new Entrance { Kind = "draw" } }
                        : new Element { Type = ElementType.Badge, Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), X = left, Y = y, At = when });
                    made.Add(new Element { Type = ElementType.Text, Text = s.Items[i], X = left + 0.045 + 0.35, Y = y, Width = 0.7, Align = "left", Size = 1.05, At = when, Enter = new Entrance { Kind = "left" } });
                }
                break;
            }
        }
        return made;
    }

    private static string First(string item) => string.Join(' ', TitleMarks.Plain(item).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(2));

    private static Moment After(Moment? at, double seconds) => at is null ? new Moment { Seconds = seconds }
        : new Moment { Seconds = at.Seconds, Word = at.Word, Marker = at.Marker, Occurrence = at.Occurrence, After = (at.After ?? 0) + seconds, Snap = at.Snap };
}

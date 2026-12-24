namespace ClickTrail.Core.Video;

/// <summary>
/// A layers scene: a thing seen from above at an angle as a stack of flat layers (a phone under its glass, the layers
/// of a program, a network's layers, a cake), that lifts apart so every layer can be seen, points each one out in
/// turn with a numbered mark and a line to its name, and, if asked, comes back together.
/// </summary>
public sealed class LayerStack
{
    /// <summary>The layers, the top one first.</summary>
    public List<StackLayer> Items { get; set; } = new();
    /// <summary>Every layer's shape seen from above, [width, depth]: a phone is [1, 2], a layer of a program [2, 1.2].</summary>
    public List<double>? Shape { get; set; }
    /// <summary>When it lifts apart: seconds or a word of the narration. Without it, soon after the scene starts.</summary>
    public Moment? Apart { get; set; }
    /// <summary>When it comes back together: seconds or a word. Without it, it stays apart to the end.</summary>
    public Moment? Together { get; set; }
    /// <summary>Where the names are: "right" (the default) or "left" of the stack.</summary>
    public string? Side { get; set; }
    /// <summary>Something asked of it, that goes down through the layers, and the answer that comes back up.</summary>
    public LayerRequest? Request { get; set; }
}

/// <summary>One layer of a <see cref="LayerStack"/>.</summary>
public sealed class StackLayer
{
    public string? Name { get; set; }
    /// <summary>A few words under its name: what it does.</summary>
    public string? Note { get; set; }
    /// <summary>Its colour ("#2E7D5B"); without it, one of ClickTrail's own in turn.</summary>
    public string? Colour { get; set; }
    /// <summary>"plain" (the default), "glass" (clear, with a shine), "screen" (dark and glossy) or "board" (a circuit board with lines on it).</summary>
    public string? Look { get; set; }
    /// <summary>How thick it is, as a share of the stack's width: 0.01 to 0.3 (0.05 by default).</summary>
    public double? Thickness { get; set; }
    /// <summary>When it is pointed out: seconds or a word. Without it, each in turn after the stack lifts apart.</summary>
    public Moment? At { get; set; }
    /// <summary>
    /// Blocks standing on it, each [x, y, width, depth] as shares of the layer from its back left corner, and a height
    /// as a fifth number if wanted (chips on a board, the parts of a layer of a program).
    /// </summary>
    public List<List<double>>? Blocks { get; set; }
    /// <summary>Its name written on its top, lying flat (on by default for a plain layer with no blocks).</summary>
    public bool? Written { get; set; }
}

/// <summary>When a layers scene lifts apart, points out each layer, and comes back together.</summary>
public sealed class LayerTimes
{
    /// <summary>How long the stack takes to lift apart, and to come back together.</summary>
    public const double LiftSeconds = 1.2;
    /// <summary>How long a layer takes to be pointed out: the mark comes, the line is drawn, the name follows.</summary>
    public const double ShowSeconds = 0.7;

    public double Apart { get; init; }
    public double? Together { get; init; }
    /// <summary>When each layer is pointed out, top first.</summary>
    public IReadOnlyList<double> Shown { get; init; } = Array.Empty<double>();
    /// <summary>When its request passes each layer; null when it has none.</summary>
    public LayerRequestTimes? Request { get; init; }
    /// <summary>When the last of it is over.</summary>
    public double End { get; init; }

    /// <summary>How far apart the stack is at a moment: 0 together, 1 apart (eased).</summary>
    public double Open(double t)
    {
        double open = VideoPlan.Ease(Math.Clamp((t - Apart) / LiftSeconds, 0, 1));
        if (Together is { } close) open *= 1 - VideoPlan.Ease(Math.Clamp((t - close) / LiftSeconds, 0, 1));
        return open;
    }

    /// <summary>
    /// The layer being pointed out at a moment and how much (0 to 1): from its time until the next one's, or for 1.8 s
    /// after the last; then none, so the whole stack is seen with all its names.
    /// </summary>
    public (int Layer, double Amount) Lit(double t)
    {
        for (int i = Shown.Count - 1; i >= 0; i--)
        {
            if (t < Shown[i]) continue;
            double until = i + 1 < Shown.Count ? Shown[i + 1] : Shown[i] + ShowSeconds + 1.8;
            if (Together is { } close) until = Math.Min(until, close);
            if (Request is { } ask) until = Math.Min(until, ask.Start);
            if (t >= until) return Request?.Lit(t) ?? (-1, 0);
            double come = Math.Clamp((t - Shown[i]) / 0.35, 0, 1), go = Math.Clamp((until - t) / 0.35, 0, 1);
            return (i, VideoPlan.Ease(Math.Min(come, go)));
        }
        return (-1, 0);
    }

    /// <summary>How far each layer's mark, line and name have come in (0 to 1): they stay once shown, until it closes.</summary>
    public double Named(int layer, double t)
    {
        if (layer < 0 || layer >= Shown.Count) return 0;
        double came = Math.Clamp((t - Shown[layer]) / ShowSeconds, 0, 1);
        if (Together is { } close) came *= 1 - Math.Clamp((t - close) / 0.5, 0, 1);
        return came;
    }
}

public static class Layered
{
    public static readonly string[] Looks = { "plain", "glass", "screen", "board" };

    /// <summary>ClickTrail's own colours for layers without one, in turn from the top.</summary>
    public static readonly string[] Colours = { "#5B8DEF", "#2FB38E", "#F2A93B", "#E0605E", "#8E6FD8", "#3FB6D3", "#C7824A", "#7A8794" };

    public static (double Width, double Depth) ShapeOf(LayerStack s)
    {
        double w = s.Shape is { Count: 2 } sh && sh[0] > 0 ? sh[0] : 1.6, d = s.Shape is { Count: 2 } sh2 && sh2[1] > 0 ? sh2[1] : 1;
        double big = Math.Max(w, d);
        return (w / big, d / big);
    }

    public static double ThicknessOf(StackLayer l) => Math.Clamp(l.Thickness ?? 0.05, 0.01, 0.3);

    /// <summary>
    /// When it lifts apart, points out each layer and comes back together. Layers with no time of their own are spread
    /// evenly after the lift (1.6 s each, or over the narration when there is more of it); each comes at least a
    /// second after the one above it.
    /// </summary>
    public static LayerTimes Plan(LayerStack s, IReadOnlyList<TimedWord> words)
    {
        double apart = LessonSchedule.Time(s.Apart, words) ?? 0.8;
        int n = s.Items.Count;
        var fixedAt = s.Items.Select(l => LessonSchedule.Time(l.At, words)).ToList();
        double from = apart + LayerTimes.LiftSeconds + 0.2;
        double said = words.Count > 0 ? words[^1].End : 0;
        double? together = LessonSchedule.Time(s.Together, words);
        // A request comes after the layers have been pointed out, while the narration still goes on.
        double told = s.Request is null ? said : LessonSchedule.Time(s.Request.At, words) ?? said - LayerRequestTimes.Seconds(s);
        double to = Math.Max(from + 1.6 * Math.Max(0, n - 1), Math.Min(together ?? double.MaxValue, told) - 2.0);
        var shown = new double[n];
        for (int i = 0; i < n; i++) shown[i] = fixedAt[i] ?? (n == 1 ? from : from + (to - from) * i / (n - 1));
        // Never two at once: each at least a second after the one before it.
        for (int i = 1; i < n; i++) shown[i] = Math.Max(shown[i], shown[i - 1] + 1.0);
        double last = n > 0 ? shown[^1] + LayerTimes.ShowSeconds + 1.8 : apart + LayerTimes.LiftSeconds;
        var request = n > 0 ? LayerRequestTimes.Plan(s, shown[^1] + LayerTimes.ShowSeconds + 0.6, words) : null;
        if (request is not null) (last, together) = (request.Done, together is { } closes ? Math.Max(closes, request.Done) : null);
        double end = Math.Max(Math.Max(last, said + 0.4), (together ?? 0) + LayerTimes.LiftSeconds + 0.4);
        return new LayerTimes { Apart = apart, Together = together, Shown = shown, Request = request, End = end };
    }

    public static IEnumerable<string> Problems(LayerStack s)
    {
        if (s.Items.Count == 0) { yield return "a layers scene needs \"items\": its layers, the top one first ([{ \"name\": \"Glass\" }, { \"name\": \"Screen\" }])."; yield break; }
        if (s.Items.Count > 9) yield return $"{s.Items.Count} layers are too many to name clearly: 9 at most (join some, or use two scenes).";
        if (s.Shape is { } shape && (shape.Count != 2 || shape.Any(v => v <= 0 || v > 20)))
            yield return "\"shape\" is [width, depth] seen from above, both above 0 ([1, 2] for a phone).";
        if (s.Side is { } side && side.ToLowerInvariant() is not ("left" or "right")) yield return "\"side\" is \"left\" or \"right\": where the names go.";
        foreach (var problem in LayerRequest.Problems(s)) yield return problem;
        foreach (var (l, k) in s.Items.Select((l, k) => (l, k)))
        {
            string which = $"layer {k + 1}" + (l.Name is { Length: > 0 } n ? $" (\"{n}\")" : "");
            if (string.IsNullOrWhiteSpace(l.Name)) yield return $"{which} needs a \"name\".";
            if (l.Look is { } look && !Looks.Contains(look, StringComparer.OrdinalIgnoreCase)) yield return $"{which}: \"look\" is one of {string.Join(", ", Looks)}.";
            if (l.Colour is { } colour && Colour.Parse(colour) is null) yield return $"{which}: \"{colour}\" is not a colour like \"#2E7D5B\".";
            if (l.Thickness is { } t && t is < 0.01 or > 0.3) yield return $"{which}: \"thickness\" is a share of the stack's width, 0.01 to 0.3.";
            foreach (var (b, j) in (l.Blocks ?? new()).Select((b, j) => (b, j)))
                if (b.Count is not (4 or 5) || b.Take(4).Any(v => v is < 0 or > 1) || b[0] + b[2] > 1.001 || b[1] + b[3] > 1.001 || (b.Count == 5 && b[4] is <= 0 or > 1))
                    yield return $"{which}: block {j + 1} is [x, y, width, depth] as shares of the layer (0 to 1, inside it), and a height if wanted.";
        }
    }
}

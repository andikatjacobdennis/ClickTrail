namespace ClickTrail.Core.Video;

/// <summary>
/// Something asked of a <see cref="LayerStack"/>: it goes down beside the layers, stops at each one it passes, turns
/// round at the layer that answers, and the answer comes back up through the same layers.
/// </summary>
public sealed class LayerRequest
{
    /// <summary>The words it takes down ("Show my orders").</summary>
    public string? Text { get; set; }
    /// <summary>The words the answer brings up ("3 orders").</summary>
    public string? Answer { get; set; }
    /// <summary>The layer that answers, by its name; the lowest one when left out (a cache answers without the data under it).</summary>
    public string? To { get; set; }
    /// <summary>When it sets off: seconds or a word of the narration. Without it, once every layer has been pointed out.</summary>
    public Moment? At { get; set; }
    /// <summary>When the answer sets off: seconds or a word. Without it, a moment after the request has reached the layer that answers.</summary>
    public Moment? Back { get; set; }

    /// <summary>The number of the layer that answers (0 = the top one), or -1 when none has that name.</summary>
    public int AnswersAt(LayerStack s) => string.IsNullOrWhiteSpace(To) ? s.Items.Count - 1
        : s.Items.FindIndex(l => string.Equals(l.Name?.Trim(), To.Trim(), StringComparison.OrdinalIgnoreCase));

    public static IEnumerable<string> Problems(LayerStack s)
    {
        if (s.Request is not { } r) yield break;
        if (string.IsNullOrWhiteSpace(r.Text)) yield return "\"request\" needs a \"text\": what is asked for (\"Show my orders\").";
        if (string.IsNullOrWhiteSpace(r.Answer)) yield return "\"request\" needs an \"answer\": what comes back up (\"3 orders\").";
        foreach (var (words, name) in new[] { (r.Text, "text"), (r.Answer, "answer") })
            if (words is { Length: > 36 }) yield return $"\"request\": its \"{name}\" is up to 36 characters: it stands on a small sign beside the layers.";
        if (s.Items.Count > 0 && r.AnswersAt(s) < 0)
            yield return $"\"request\": there is no layer \"{r.To}\" to answer it" + (UnknownNames.Nearest(r.To!, s.Items.Select(l => l.Name ?? "")) is { } near ? $"; did you mean \"{near}\"?" : $": \"to\" is one of {string.Join(", ", s.Items.Select(l => $"\"{l.Name}\""))}.");
        foreach (var (moment, name) in new[] { (r.At, "at"), (r.Back, "back") })
            if (VideoComposition.MomentProblem(moment, $"the request's \"{name}\"") is { } problem) yield return problem;
    }
}

/// <summary>When a request is at each layer on its way down, and its answer at each on the way up.</summary>
public sealed class LayerRequestTimes
{
    /// <summary>A place where it stops: a layer (0 = the top one), or -1 above them all, from and to when, and whether it is the answer there.</summary>
    public readonly record struct Stop(int Layer, double From, double To, bool Answer);

    public IReadOnlyList<Stop> Stops { get; init; } = Array.Empty<Stop>();
    public double Start => Stops[0].From;
    /// <summary>When the layer that answers has its answer, and the words change.</summary>
    public double Turns { get; init; }
    /// <summary>When the answer is back above the layers and has been read.</summary>
    public double Done { get; init; }

    /// <summary>How long it all takes when no time is given for the answer.</summary>
    public static double Seconds(LayerStack s) => Plan(s, 0, Array.Empty<TimedWord>()) is { } plan ? plan.Done : 0;

    /// <summary>The stops of a stack's request, from <paramref name="free"/> (when every layer has been pointed out) at the earliest; null when it has none.</summary>
    public static LayerRequestTimes? Plan(LayerStack s, double free, IReadOnlyList<TimedWord> words)
    {
        if (s.Request is not { } r || s.Items.Count == 0) return null;
        int turn = r.AnswersAt(s) is >= 0 and var found ? found : s.Items.Count - 1;
        // A few layers are passed at a pace that can be followed; many a little faster, so that nobody waits.
        double pace = Math.Min(1, 5.0 / (turn + 1)), move = 0.55 * pace, stay = 0.6 * pace, pass = 0.35 * pace;
        double t = Math.Max(free, LessonSchedule.Time(r.At, words) ?? free);
        double? back = LessonSchedule.Time(r.Back, words);
        // When the answer is spoken of sooner than it would be there, the way down is quicker: up to twice as quick.
        double down = 1.1 + turn * (move + stay) + move + 1.4, quick = back is { } said ? Math.Clamp((said - t) / down, 0.5, 1) : 1;
        var stops = new List<Stop> { new(-1, t, t += 1.1 * quick, false) };
        for (int k = 0; k < turn; k++) stops.Add(new(k, t += move * quick, t += stay * quick, false));
        t += move * quick;
        double turns = Math.Max(t + 0.7 * quick, (back ?? 0) - 0.7 * quick);
        stops.Add(new(turn, t, turns, false));
        stops.Add(new(turn, turns, t = turns + 0.7 * quick, true));
        for (int k = turn - 1; k >= 0; k--) stops.Add(new(k, t += move, t += pass, true));
        stops.Add(new(-1, t += move, double.MaxValue, true));
        return new LayerRequestTimes { Stops = stops, Turns = turns, Done = t + 1.4 };
    }

    /// <summary>Where it is at a moment, as the number of a layer with the share of the way to the next (-1: above them all), and how far it has come in.</summary>
    public (double Place, double Shown) At(double t)
    {
        double shown = Math.Clamp((t - Start) / 0.35, 0, 1);
        for (int i = Stops.Count - 1; i >= 0; i--)
        {
            if (t < Stops[i].From) continue;
            if (t <= Stops[i].To || i + 1 == Stops.Count) return (Stops[i].Layer, shown);
            double way = VideoPlan.Ease((t - Stops[i].To) / Math.Max(1e-6, Stops[i + 1].From - Stops[i].To));
            return (Stops[i].Layer + (Stops[i + 1].Layer - Stops[i].Layer) * way, shown);
        }
        return (-1, 0);
    }

    /// <summary>The layer it stops at, and how much that layer is lit (0 to 1): none between two layers.</summary>
    public (int Layer, double Amount) Lit(double t)
    {
        foreach (var layer in Stops.Where(x => x.Layer >= 0).GroupBy(x => (x.Layer, Down: x.From < Turns || x.Layer == Stops.Max(y => y.Layer))))
        {
            double from = layer.Min(x => x.From) - 0.12, to = layer.Max(x => x.To) + 0.12;
            if (t > from && t < to) return (layer.Key.Layer, VideoPlan.Ease(Math.Clamp(Math.Min(t - from, to - t) / 0.24, 0, 1)));
        }
        return (-1, 0);
    }
}

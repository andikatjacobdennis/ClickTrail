using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>What a plot scene draws on: axes with a grid (x and y), or a number line.</summary>
public enum PlotKind { Axes, Line }

/// <summary>A list of numbers, or one number on its own (5 is [5]).</summary>
public sealed class NumberListConverter : JsonConverter<List<double>>
{
    public override List<double>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.Number) return new List<double> { reader.GetDouble() };
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Write a number, or numbers in a list: [2, 4].");
        var list = new List<double>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.Number) throw new JsonException("Write a number, or numbers in a list: [2, 4].");
            list.Add(reader.GetDouble());
        }
        return list;
    }

    public override void Write(Utf8JsonWriter writer, List<double> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var v in value) writer.WriteNumberValue(v);
        writer.WriteEndArray();
    }
}

/// <summary>One step of a plot: a curve drawn, a point marked, a tangent, an area, a line segment, a jump or an interval.</summary>
public sealed class PlotStep
{
    /// <summary>When: seconds, or a word of the narration. Without it, step N comes with sentence N + 1.</summary>
    public Moment? At { get; set; }
    /// <summary>A curve, drawn from left to right: "x^2 - 3x + 2", "sin(x)", "n log2(n)".</summary>
    public string? Curve { get; set; }
    /// <summary>A point: [x, y]; or [x] alone, on the curve (axes) or on the line (a number line).</summary>
    [JsonConverter(typeof(NumberListConverter))]
    public List<double>? Point { get; set; }
    /// <summary>The tangent to the curve where x is this, with its slope.</summary>
    public double? Tangent { get; set; }
    /// <summary>The area under the curve from x = a to x = b, shaded, with its size.</summary>
    [JsonConverter(typeof(NumberListConverter))]
    public List<double>? Area { get; set; }
    /// <summary>A line segment from [x1, y1] to [x2, y2]; with <see cref="Arrow"/>, an arrow (a vector).</summary>
    public List<List<double>>? Segment { get; set; }
    /// <summary>A segment drawn as an arrow, with a head at its end.</summary>
    public bool Arrow { get; set; }
    /// <summary>A number line: a jump from one number to another, drawn as an arc over the line (-2 + 5 = 3).</summary>
    [JsonConverter(typeof(NumberListConverter))]
    public List<double>? Jump { get; set; }
    /// <summary>A number line: the numbers from one to another, lit along the line; null for no end (on to ∞).</summary>
    public List<double?>? Interval { get; set; }
    /// <summary>An interval's ends that are left out (open, drawn hollow): [false, true] leaves out the right end.</summary>
    public List<bool>? Open { get; set; }
    /// <summary>A point: dashed lines to the axes, so that its x and y can be read off.</summary>
    public bool Guides { get; set; }
    /// <summary>Words beside what is drawn; for a point, its coordinates when left out; for a curve, the formula.</summary>
    public string? Label { get; set; }
    /// <summary>Its colour; for a curve, else the next of the chart colours.</summary>
    public string? Color { get; set; }
    /// <summary>Which curve a point, tangent or area belongs to, from 1; else the last one drawn.</summary>
    public int? Of { get; set; }
    /// <summary>Words under the plot while this step shows.</summary>
    public string? Note { get; set; }
}

/// <summary>A plot scene's plot: axes or a number line, their ranges, and the steps drawn on them as they are said.</summary>
public sealed class Plot
{
    public PlotKind Type { get; set; } = PlotKind.Axes;
    /// <summary>The x range, [from, to]: -5 to 5 when left out.</summary>
    [JsonConverter(typeof(NumberListConverter))]
    public List<double>? X { get; set; }
    /// <summary>The y range, [from, to]: from the curves and points when left out.</summary>
    [JsonConverter(typeof(NumberListConverter))]
    public List<double>? Y { get; set; }
    /// <summary>The space between ticks along x and up y; as reads well when left out.</summary>
    public double? XStep { get; set; }
    public double? YStep { get; set; }
    /// <summary>Faint grid lines at the ticks (on unless false).</summary>
    public bool Grid { get; set; } = true;
    /// <summary>The names of the axes (x and y when left out).</summary>
    public string? XTitle { get; set; }
    public string? YTitle { get; set; }
    /// <summary>Seconds to draw each curve, from left to right.</summary>
    public double? Speed { get; set; }
    public List<PlotStep> Steps { get; set; } = new();
}

/// <summary>A plot step worked out: what it draws on, when it starts and how long it takes.</summary>
public sealed record PlotItem(PlotStep Step, int Number, Formula? Curve, int Colour, double Start, double Seconds)
{
    public double End => Start + Seconds;
}

/// <summary>A plot worked out: its ranges, its ticks, and each step with its time.</summary>
public sealed record PlotPlan(Plot Plot, (double Min, double Max) X, (double Min, double Max) Y, double XStep, double YStep, IReadOnlyList<PlotItem> Items)
{
    /// <summary>When the last step is drawn.</summary>
    public double Last => Items.Count == 0 ? AxesSeconds : Math.Max(AxesSeconds, Items.Max(i => i.End));

    /// <summary>How long the axes take to draw at the start.</summary>
    public const double AxesSeconds = 0.8;
}

/// <summary>Checking plot scenes and working out their ranges and timing.</summary>
public static class Plots
{
    public const int MostCurves = 6, MostSteps = 30, MostTicks = 40;
    public const double CurveSeconds = 1.8;

    /// <summary>The curves of a plot, read; null where one cannot be read.</summary>
    public static List<Formula?> Curves(Plot p) =>
        p.Steps.Where(s => s.Curve is not null).Select(s => Formula.TryParse(s.Curve, out var f, out _) ? f : null).ToList();

    /// <summary>A number as a plot writes it: as few decimals as it needs, up to 2.</summary>
    public static string Show(double v)
    {
        if (Math.Abs(v) < 1e-9) v = 0;
        return v.ToString("0.##", CultureInfo.InvariantCulture).Replace("-", "−");
    }

    /// <summary>What is wrong with a plot, for <paramref name="at"/> ("Scene 3").</summary>
    public static IEnumerable<string> Problems(Plot p, string at)
    {
        var problems = new List<string>();
        bool line = p.Type == PlotKind.Line;
        void Range(List<double>? r, string name)
        {
            if (r is null) return;
            if (r.Count != 2 || !(r[0] < r[1]) || r.Any(v => !double.IsFinite(v))) problems.Add($"{at}: \"{name}\" is a range, [from, to], from the smaller number to the larger.");
        }
        Range(p.X, "x");
        Range(p.Y, "y");
        if (line && (p.Y is not null || p.YStep is not null || p.YTitle is not null)) problems.Add($"{at}: a number line has no y: leave out \"y\", \"yStep\" and \"yTitle\".");
        if (p.Speed is { } speed && !(speed >= 0.4 && speed <= 6)) problems.Add($"{at}: \"speed\" is 0.4 to 6 seconds for each curve.");
        if (p.Steps.Count > MostSteps) problems.Add($"{at}: a plot has up to {MostSteps} steps.");
        var (x, y, xStep, yStep) = Ranges(p);
        foreach (var (step, span, name) in new[] { (p.XStep, x.Max - x.Min, "xStep"), (p.YStep, y.Max - y.Min, "yStep") })
            if (step is { } s && (!(s > 0) || span / s > MostTicks)) problems.Add($"{at}: \"{name}\" is a number above 0 that gives up to {MostTicks} ticks.");

        int curves = 0;
        for (int k = 0; k < p.Steps.Count; k++)
        {
            var s = p.Steps[k];
            string where = $"{at}: step {k + 1}";
            var made = new List<string>();
            void Made(bool set, string name) { if (set) made.Add(name); }
            Made(s.Curve is not null, "curve"); Made(s.Point is not null, "point"); Made(s.Tangent is not null, "tangent"); Made(s.Area is not null, "area");
            Made(s.Segment is not null, "segment"); Made(s.Jump is not null, "jump"); Made(s.Interval is not null, "interval");
            if (made.Count > 1) problems.Add($"{where}: one thing at a time: {string.Join(", ", made.Select(m => $"\"{m}\""))} are in one step.");
            if (made.Count == 0 && s.Note is null) problems.Add($"{where}: it draws nothing: give it a curve, point, tangent, area, segment, jump, interval or note.");
            foreach (var m in made.Where(m => line ? m is "curve" or "tangent" or "area" or "segment" : m is "jump" or "interval").Take(1))
                problems.Add(line ? $"{where}: \"{m}\" is for axes; a number line has points, jumps and intervals."
                    : $"{where}: \"{m}\" is for a number line (\"type\": \"line\").");
            if (s.Curve is { } curve)
            {
                curves++;
                if (!Formula.TryParse(curve, out _, out var problem)) problems.Add($"{where}: {problem}");
            }
            bool onCurve = s.Tangent is not null || s.Area is not null || (s.Point is { Count: 1 } && !line);
            if (onCurve && curves == 0) problems.Add($"{where}: it belongs to a curve: draw the curve in an earlier step.");
            if (s.Of is { } of && (of < 1 || of > curves)) problems.Add($"{where}: \"of\" names curve {of}, but {(curves == 0 ? "no curve is drawn before it" : $"the curves drawn before it are 1 to {curves}")}.");
            bool Inside(double v, (double Min, double Max) r) => v >= r.Min - 1e-9 && v <= r.Max + 1e-9;
            if (s.Point is { } point)
            {
                if (point.Count is < 1 or > 2 || (line && point.Count != 1)) problems.Add($"{where}: a point is {(line ? "[x] on a number line" : "[x, y], or [x] on the curve")}.");
                else if (!Inside(point[0], x) || (point.Count == 2 && !Inside(point[1], y))) problems.Add($"{where}: the point is outside the plot.");
            }
            if (s.Tangent is { } t && !Inside(t, x)) problems.Add($"{where}: the tangent is at x = {Show(t)}, outside the plot.");
            if (s.Area is { } area && (area.Count != 2 || !(area[0] < area[1]) || !Inside(area[0], x) || !Inside(area[1], x)))
                problems.Add($"{where}: \"area\" is [from, to] along x, inside the plot.");
            if (s.Segment is { } seg && (seg.Count != 2 || seg.Any(q => q.Count != 2) || seg.Any(q => !Inside(q[0], x) || !Inside(q[1], y))))
                problems.Add($"{where}: \"segment\" is [[x1, y1], [x2, y2]], inside the plot.");
            if (s.Jump is { } jump && (jump.Count != 2 || jump[0] == jump[1] || jump.Any(v => !Inside(v, x))))
                problems.Add($"{where}: \"jump\" is [from, to], two numbers on the line.");
            if (s.Interval is { } interval)
            {
                if (interval.Count != 2 || interval.All(v => v is null) || (interval[0] is { } a && interval[1] is { } b && !(a < b)) || interval.Any(v => v is { } n && !Inside(n, x)))
                    problems.Add($"{where}: \"interval\" is [from, to] on the line, null for no end (on to ∞).");
            }
            if (s.Open is { } open && (s.Interval is null || open.Count != 2)) problems.Add($"{where}: \"open\" is [left, right] for an interval: true leaves that end out.");
            if (s.Arrow && s.Segment is null) problems.Add($"{where}: \"arrow\" is for a segment.");
            if (s.Guides && s.Point is null) problems.Add($"{where}: \"guides\" is for a point.");
            if (s.Color is { } colour && Colour.Parse(colour) is null) problems.Add($"{where}: \"{colour}\" is not a colour (#RGB or #RRGGBB).");
            if (s.Label is { Length: > 40 }) problems.Add($"{where}: a label is up to 40 characters.");
        }
        if (curves > MostCurves) problems.Add($"{at}: a plot draws up to {MostCurves} curves, each in a colour of its own.");
        return problems;
    }

    /// <summary>The ranges along x and up y, with their tick steps: as given, or from what is drawn.</summary>
    public static ((double Min, double Max) X, (double Min, double Max) Y, double XStep, double YStep) Ranges(Plot p)
    {
        var x = p.X is { Count: 2 } gx && gx[0] < gx[1] ? (gx[0], gx[1]) : (-5.0, 5.0);
        double xStep = p.XStep is double xs && xs > 0 && (x.Item2 - x.Item1) / xs <= MostTicks ? xs : Whole(x.Item2 - x.Item1, 10);
        if (p.Type == PlotKind.Line) return (x, (-1, 1), xStep, 1);
        (double, double) y;
        if (p.Y is { Count: 2 } gy && gy[0] < gy[1]) y = (gy[0], gy[1]);
        else
        {
            // From the curves (leaving out the far ends of curves that run off to infinity), the points and the segments.
            var values = new List<double>();
            foreach (var f in Curves(p).OfType<Formula>())
            {
                var seen = Enumerable.Range(0, 201).Select(i => f.At(x.Item1 + (x.Item2 - x.Item1) * i / 200)).Where(double.IsFinite).Order().ToList();
                if (seen.Count == 0) continue;
                double low = seen[(int)(seen.Count * 0.03)], high = seen[(int)Math.Min(seen.Count - 1, seen.Count * 0.97)];
                bool runsOff = seen[^1] - seen[0] > 12 * Math.Max(1e-9, high - low);
                values.Add(runsOff ? low : seen[0]);
                values.Add(runsOff ? high : seen[^1]);
            }
            foreach (var s in p.Steps)
            {
                if (s.Point is { Count: 2 } pt) values.Add(pt[1]);
                foreach (var q in s.Segment ?? new()) if (q.Count == 2) values.Add(q[1]);
            }
            if (values.Count == 0) y = (-5, 5);
            else
            {
                double lo = values.Min(), hi = values.Max();
                if (hi - lo < 1e-9) { lo -= 1; hi += 1; }
                double span = hi - lo;
                // The x axis shows when it is near; a little room is left above and below.
                if (lo > 0 && lo < span * 0.6) lo = 0;
                if (hi < 0 && -hi < span * 0.6) hi = 0;
                span = hi - lo;
                if (lo != 0) lo -= span * 0.08;
                if (hi != 0) hi += span * 0.08;
                double step0 = Nice((hi - lo) / 6);
                y = (Math.Floor(lo / step0 + 1e-9) * step0, Math.Ceiling(hi / step0 - 1e-9) * step0);
            }
        }
        double yStep = p.YStep is double ys && ys > 0 && (y.Item2 - y.Item1) / ys <= MostTicks ? ys : Whole(y.Item2 - y.Item1, 6);
        return (x, y, xStep, yStep);
    }

    /// <summary>A tick step for a span, about <paramref name="ticks"/> ticks: whole numbers when the span is 4 or more.</summary>
    private static double Whole(double span, int ticks)
    {
        double step = Nice(span / ticks);
        return step < 1 && span >= 4 ? 1 : step;
    }

    /// <summary>A tick step near <paramref name="rough"/>: 1, 2 or 5 times a power of ten.</summary>
    public static double Nice(double rough)
    {
        if (!(rough > 0) || !double.IsFinite(rough)) return 1;
        double power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        double r = rough / power;
        return (r < 1.5 ? 1 : r < 3.5 ? 2 : r < 7.5 ? 5 : 10) * power;
    }

    /// <summary>The ticks from <paramref name="min"/> to <paramref name="max"/>, every <paramref name="step"/>.</summary>
    public static IReadOnlyList<double> Ticks(double min, double max, double step)
    {
        var ticks = new List<double>();
        if (!(step > 0)) return ticks;
        for (double k = Math.Ceiling(min / step - 1e-9); k * step <= max + step * 1e-9 && ticks.Count <= MostTicks; k++) ticks.Add(Math.Round(k * step, 10));
        return ticks;
    }

    /// <summary>Works out a plot's ranges and when each step comes: step N with sentence N + 1 (or at its own moment).</summary>
    public static PlotPlan Plan(Plot p, IReadOnlyList<TimedWord> words, IReadOnlyList<double> sentences)
    {
        var (x, y, xStep, yStep) = Ranges(p);
        var items = new List<PlotItem>();
        var curves = new List<(Formula? F, int Colour)>();
        double previous = PlotPlan.AxesSeconds;
        for (int k = 0; k < p.Steps.Count; k++)
        {
            var s = p.Steps[k];
            Formula? f = null;
            int colour = 0;
            if (s.Curve is not null)
            {
                Formula.TryParse(s.Curve, out f, out _);
                colour = curves.Count;
                curves.Add((f, colour));
            }
            else if (curves.Count > 0 && (s.Tangent is not null || s.Area is not null || s.Point is not null))
                (f, colour) = curves[Math.Clamp((s.Of ?? curves.Count) - 1, 0, curves.Count - 1)];
            double seconds = s.Curve is not null ? Math.Clamp(p.Speed ?? CurveSeconds, 0.4, 6)
                : s.Area is not null ? 1.2
                : s.Tangent is not null || s.Jump is not null ? 0.9
                : s.Segment is not null || s.Interval is not null ? 0.8
                : s.Point is not null ? 0.5
                : 0.4;
            double start = LessonSchedule.Time(s.At, words) ?? (k + 1 < sentences.Count ? sentences[k + 1] : k == 0 ? 1.0 : previous + 0.6);
            start = Math.Max(start, previous);
            items.Add(new PlotItem(s, k, f, colour, start, seconds));
            previous = start + seconds;
        }
        return new PlotPlan(p, x, y, xStep, yStep, items);
    }
}

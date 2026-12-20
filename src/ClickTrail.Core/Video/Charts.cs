using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>The kinds of chart a chart scene draws.</summary>
public enum ChartKind { Column, Bar, Line, Area, Pie, Donut, Scatter, Histogram }

/// <summary>One series of figures: a value for each label, or for a scatter its points.</summary>
public sealed class ChartSeries
{
    public string Name { get; set; } = "";
    /// <summary>A value for each of the chart's labels, in order (null: no value there). A histogram: the raw values to count.</summary>
    public List<double?> Values { get; set; } = new();
    /// <summary>Scatter: the points, as [x, y], or [x, y, z] for a chart drawn in depth.</summary>
    public List<List<double>>? Points { get; set; }
    /// <summary>Its own colour; else the next colour of the chart palette, in order.</summary>
    public string? Color { get; set; }
}

/// <summary>A value called out as it is said: the bar, point or slice is marked and its value (or words) shown beside it.</summary>
public sealed class ChartCallout
{
    /// <summary>The label (a bar, a point of a line, a slice) called out: "2023" or "Rent".</summary>
    public string? Label { get; set; }
    /// <summary>Scatter: the point called out, from 1.</summary>
    public int? Point { get; set; }
    /// <summary>Which series, by its name; the first when left out.</summary>
    public string? Series { get; set; }
    /// <summary>When: seconds, or a word of the narration. Without it, callout N comes with sentence N + 1.</summary>
    public Moment? At { get; set; }
    /// <summary>When it goes (seconds into the scene); else when the next one comes, the last staying to the end.</summary>
    public double? End { get; set; }
    /// <summary>The words shown; the value when left out.</summary>
    public string? Text { get; set; }
}

/// <summary>A chart scene's chart: its type, its figures (here or in a CSV file) and how it is told.</summary>
public sealed class Chart
{
    public ChartKind Type { get; set; } = ChartKind.Column;
    /// <summary>The labels along the chart (the bars, the points of a line, the slices of a pie).</summary>
    public List<string> Labels { get; set; } = new();
    public List<ChartSeries> Series { get; set; } = new();
    /// <summary>A CSV file of the figures: the first row names the series, the first column holds the labels. It takes the place of labels and series.</summary>
    public string? Table { get; set; }
    /// <summary>Columns, bars and areas: the series stacked on one another instead of side by side.</summary>
    public bool Stacked { get; set; }
    /// <summary>Drawn in depth: columns on a floor grid, a tilted pie with thickness, a scatter in a box that turns.</summary>
    public bool Depth { get; set; }
    /// <summary>Drawn in depth: the camera moves slowly round the chart (on unless false).</summary>
    public bool Turn { get; set; } = true;
    /// <summary>Written before every value ("₹"), and after it ("%").</summary>
    public string? Prefix { get; set; }
    public string? Suffix { get; set; }
    /// <summary>Decimal places for values; as few as the figures need when left out.</summary>
    public int? Decimals { get; set; }
    /// <summary>The names of the axes: along the bottom, and up the side.</summary>
    public string? XTitle { get; set; }
    public string? YTitle { get; set; }
    /// <summary>A scatter drawn in depth: the name of its third measure, going back.</summary>
    public string? ZTitle { get; set; }
    /// <summary>The value axis's range; from zero (bars and columns) or from the figures when left out.</summary>
    public double? Min { get; set; }
    public double? Max { get; set; }
    /// <summary>Histogram: how many bins the values are counted into (as many as reads well when left out).</summary>
    public int? Bins { get; set; }
    /// <summary>Scatter and line: a trend line (the line of best fit) drawn in after the points.</summary>
    public bool Trend { get; set; }
    /// <summary>When the trend line is drawn in: seconds, or a word of the narration.</summary>
    public Moment? TrendAt { get; set; }
    /// <summary>Every value written at its bar, point or slice, not only those called out.</summary>
    public bool Values { get; set; }
    /// <summary>How long the chart takes to build in, its parts one after another (seconds; by how many there are when left out).</summary>
    public double? Build { get; set; }
    public List<ChartCallout> Callouts { get; set; } = new();
    /// <summary>"sketch": drawn by hand, its shapes filled with pencil strokes and every line a little wobbly.</summary>
    public string? Style { get; set; }
}

/// <summary>A series as drawn: its name, its values (or points) and its colour.</summary>
public sealed record SeriesFigures(string Name, IReadOnlyList<double?> Values, IReadOnlyList<(double X, double Y, double Z)> Points, string? Color);

/// <summary>A chart's figures, read and made ready to draw: the labels and series, with a histogram already counted.</summary>
public sealed record ChartFigures(ChartKind Kind, IReadOnlyList<string> Labels, IReadOnlyList<SeriesFigures> Series)
{
    /// <summary>How many parts build in one after another: the labels (bars, points, slices), or a scatter's points.</summary>
    public int Parts => Kind == ChartKind.Scatter ? Math.Max(1, Series.Max(x => x.Points.Count)) : Math.Max(1, Labels.Count);
}

/// <summary>When a chart scene's parts come: the build, each callout, the trend line.</summary>
public sealed record ChartTimes(double BuildStart, double BuildEnd, IReadOnlyList<(double Start, double End)> Callouts, double? Trend)
{
    /// <summary>How far part <paramref name="i"/> of <paramref name="parts"/> has grown in at <paramref name="local"/> (0 to 1).</summary>
    public double Grown(int i, int parts, double local)
    {
        double each = parts <= 1 ? 0 : (BuildEnd - BuildStart - PartSeconds) / (parts - 1);
        double start = BuildStart + Math.Max(0, each) * i;
        return Math.Clamp((local - start) / PartSeconds, 0, 1);
    }

    /// <summary>How long one part takes to grow in.</summary>
    public const double PartSeconds = 0.5;
    /// <summary>How long the trend line takes to draw.</summary>
    public const double TrendSeconds = 0.9;
}

/// <summary>Reading, checking and working out chart scenes' figures.</summary>
public static class Charts
{
    /// <summary>The most series a chart shows: each has a colour of its own, and past eight they cannot be told apart.</summary>
    public const int MostSeries = 8;
    /// <summary>The most slices a pie or donut reads well with.</summary>
    public const int MostSlices = 6;
    /// <summary>The most labels (bars, points) a chart may have.</summary>
    public const int MostLabels = 60;

    /// <summary>Figures already read, with what they were read from: a table moved or the figures changed reads them again.</summary>
    private static readonly ConditionalWeakTable<Chart, Tuple<string, ChartFigures>> Read = new();

    private static string ReadKey(Chart c) =>
        string.Join("|", c.Type, c.Table, c.Bins, c.Labels.Count, c.Series.Count, c.Series.Sum(s => s.Values.Count + (s.Points?.Count ?? 0)));

    /// <summary>
    /// The series colours on a dark background, in this order: each pair next to one another can be told apart by most
    /// people and by people with colour blindness, and each stands out from the background.
    /// </summary>
    public static readonly IReadOnlyList<string> Palette = new[] { "#338CED", "#E76624", "#00A888", "#D28E05", "#E24D8B", "#0AAC23", "#9887EF", "#EB6263" };
    /// <summary>The same colours, stepped for a light background.</summary>
    public static readonly IReadOnlyList<string> LightPalette = new[] { "#257DE0", "#F47230", "#00B894", "#F2A600", "#EE7FAC", "#008A17", "#6A4CE2", "#EC4647" };

    /// <summary>Series <paramref name="i"/>'s colour: its own, else the palette's, in order.</summary>
    public static string ColourOf(ChartFigures f, int i, bool light) => f.Series[i].Color ?? (light ? LightPalette : Palette)[i % Palette.Count];

    /// <summary>What is wrong with a chart's figures (or its table), for <paramref name="at"/> ("Scene 3").</summary>
    public static IEnumerable<string> Problems(Chart chart, string at)
    {
        if (chart.Style is { } style && !string.Equals(style, "sketch", StringComparison.OrdinalIgnoreCase))
            yield return $"{at}: the chart's \"style\" is \"sketch\" (drawn by hand), or leave it out.";
        if (chart.Table is { Length: > 0 } table)
        {
            if (chart.Labels.Count > 0 || chart.Series.Count > 0)
                yield return $"{at}: a chart takes its figures from \"table\" or from \"labels\" and \"series\", not both.";
            if (!File.Exists(table)) { yield return $"{at}: the chart's table \"{table}\" was not found."; yield break; }
            if (TableProblem(table) is { } bad) { yield return $"{at}: the chart's table: {bad}"; yield break; }
        }
        var f = Figures(chart);
        if (f.Series.Count == 0) { yield return $"{at}: a chart needs \"series\" (or a \"table\"): its figures."; yield break; }
        if (f.Series.Count > MostSeries) yield return $"{at}: a chart shows up to {MostSeries} series: past that their colours cannot be told apart. Put the rest together as \"Other\".";
        if (chart.Type is ChartKind.Pie or ChartKind.Donut && f.Series.Count > 1) yield return $"{at}: a pie or donut shows one series.";
        if (chart.Type == ChartKind.Histogram && f.Series.Count > 1) yield return $"{at}: a histogram counts one series of values.";
        if (chart.Type == ChartKind.Scatter)
        {
            foreach (var s in chart.Series)
                if (s.Points is not { Count: > 0 } pts) yield return $"{at}: scatter series \"{s.Name}\" needs \"points\": [[x, y], …].";
                else if (pts.Any(p => p.Count is < 2 or > 3 || p.Any(v => !double.IsFinite(v)))) yield return $"{at}: scatter series \"{s.Name}\": each point is [x, y] or [x, y, z].";
                else if (pts.Count > 2000) yield return $"{at}: scatter series \"{s.Name}\" has more than 2000 points.";
        }
        else if (chart.Type != ChartKind.Histogram)
        {
            if (f.Labels.Count == 0) yield return $"{at}: a chart needs \"labels\": what each value is for.";
            if (f.Labels.Count > MostLabels) yield return $"{at}: a chart shows up to {MostLabels} labels.";
            foreach (var s in f.Series)
                if (s.Values.Count != f.Labels.Count)
                    yield return $"{at}: series \"{s.Name}\" has {s.Values.Count} values for {f.Labels.Count} labels.";
            if (f.Series.SelectMany(s => s.Values).OfType<double>().Any(v => !double.IsFinite(v))) yield return $"{at}: a chart's values must be numbers.";
            if (chart.Type is ChartKind.Pie or ChartKind.Donut && f.Series.Count == 1 && f.Series[0].Values.OfType<double>().Any(v => v < 0))
                yield return $"{at}: a pie's slices cannot be less than zero.";
            else if (chart.Type is ChartKind.Pie or ChartKind.Donut && f.Series.Count == 1 && !(f.Series[0].Values.OfType<double>().Sum() > 0))
                yield return $"{at}: a pie's slices add up to nothing: give them values above zero.";
            if (chart.Stacked && f.Series.SelectMany(s => s.Values).OfType<double>().Any(v => v < 0))
                yield return $"{at}: stacked series cannot have values less than zero.";
        }
        else if (f.Labels.Count == 0) yield return $"{at}: a histogram needs values to count.";
        if (chart.Stacked && chart.Type is not (ChartKind.Column or ChartKind.Bar or ChartKind.Area)) yield return $"{at}: \"stacked\" is for column, bar and area charts.";
        if (chart.Depth && chart.Type is not (ChartKind.Column or ChartKind.Pie or ChartKind.Donut or ChartKind.Scatter))
            yield return $"{at}: \"depth\" is for column, pie, donut and scatter charts.";
        if (chart.Trend && chart.Type is not (ChartKind.Scatter or ChartKind.Line)) yield return $"{at}: \"trend\" is for scatter and line charts.";
        if (chart.Bins is < 2 or > 40) yield return $"{at}: \"bins\" must be 2 to 40.";
        if (chart.Decimals is < 0 or > 6) yield return $"{at}: \"decimals\" must be 0 to 6.";
        if (chart.Build is { } b && (!double.IsFinite(b) || b < 0 || b > 30)) yield return $"{at}: \"build\" must be 0 to 30 seconds.";
        if (chart.Min is { } lo && chart.Max is { } hi && hi <= lo) yield return $"{at}: a chart's \"max\" must be more than its \"min\".";
        if (chart.Prefix is { Length: > 6 } || chart.Suffix is { Length: > 12 }) yield return $"{at}: a chart's \"prefix\" is up to 6 characters and its \"suffix\" up to 12.";
        if (chart.Callouts.Count > 12) yield return $"{at}: a chart calls out up to 12 values: show the rest with \"values\": true, or in another scene.";
        foreach (var c in chart.Callouts)
        {
            string which = c.Label ?? (c.Point is { } p ? $"point {p}" : "a callout");
            if (chart.Type == ChartKind.Scatter)
            {
                int most = f.Series.FirstOrDefault(x => c.Series is null || x.Name == c.Series)?.Points.Count ?? 0;
                if (c.Point is not { } n || n < 1 || n > most) yield return $"{at}: a scatter callout needs \"point\": 1 to {most}.";
            }
            else if (c.Label is null || !f.Labels.Contains(c.Label, StringComparer.Ordinal))
                yield return $"{at}: the callout \"{which}\" names a label the chart does not have.";
            if (c.Series is { } name && f.Series.All(x => x.Name != name)) yield return $"{at}: the callout \"{which}\" names the series \"{name}\", which the chart does not have.";
            if (c.Text is { Length: > 60 }) yield return $"{at}: a callout's \"text\" is up to 60 characters.";
        }
    }

    /// <summary>A chart's figures, read from its table or taken as written, with a histogram counted into bins.</summary>
    public static ChartFigures Figures(Chart chart)
    {
        string key = ReadKey(chart);
        if (Read.TryGetValue(chart, out var known) && known.Item1 == key) return known.Item2;
        List<string> labels;
        List<SeriesFigures> series;
        if (chart.Table is { Length: > 0 } table && File.Exists(table) && TableProblem(table) is null)
            (labels, series) = FromTable(table, chart.Type == ChartKind.Scatter);
        else
        {
            labels = chart.Labels.ToList();
            series = chart.Series.Select(s => new SeriesFigures(s.Name, s.Values.ToList(),
                (s.Points ?? new()).Where(p => p.Count >= 2).Select(p => (p[0], p[1], p.Count > 2 ? p[2] : 0.0)).ToList(), s.Color)).ToList();
        }
        if (chart.Type == ChartKind.Histogram && series.Count > 0)
            (labels, series) = Counted(series[0], chart.Bins);
        var figures = new ChartFigures(chart.Type, labels, series);
        Read.AddOrUpdate(chart, Tuple.Create(key, figures));
        return figures;
    }

    // ------------------------------------------------------------------ tables

    /// <summary>What is wrong with a CSV table, or null.</summary>
    private static string? TableProblem(string path)
    {
        List<List<string>> rows;
        try { rows = Rows(File.ReadAllText(path)); }
        catch (IOException ex) { return ex.Message; }
        catch (UnauthorizedAccessException ex) { return ex.Message; }
        if (rows.Count < 2 || rows[0].Count < 2) return "it needs a first row naming the series and at least one row of figures, with the labels in the first column.";
        for (int r = 1; r < rows.Count; r++)
            for (int k = 1; k < rows[r].Count; k++)
                if (rows[r][k].Trim() is { Length: > 0 } cell && !double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                    return $"row {r + 1}, column {k + 1}: \"{cell}\" is not a number (write numbers like 1234.5, without separators).";
        return null;
    }

    private static (List<string> Labels, List<SeriesFigures> Series) FromTable(string path, bool scatter)
    {
        var rows = Rows(File.ReadAllText(path));
        var head = rows[0];
        double? Cell(List<string> row, int k) =>
            k < row.Count && double.TryParse(row[k].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        if (scatter)
        {
            // x in the first column, and a series of y values in each of the others.
            var series = Enumerable.Range(1, head.Count - 1).Select(k => new SeriesFigures(head[k].Trim(), Array.Empty<double?>(),
                rows.Skip(1).Where(r => Cell(r, 0) is not null && Cell(r, k) is not null).Select(r => (Cell(r, 0)!.Value, Cell(r, k)!.Value, 0.0)).ToList(), null)).ToList();
            return (new List<string>(), series);
        }
        var labels = rows.Skip(1).Select(r => r[0].Trim()).ToList();
        var all = Enumerable.Range(1, head.Count - 1)
            .Select(k => new SeriesFigures(head[k].Trim(), rows.Skip(1).Select(r => Cell(r, k)).ToList(), Array.Empty<(double, double, double)>(), null)).ToList();
        return (labels, all);
    }

    /// <summary>The rows of a CSV text: fields split on commas, a field in quotes may hold commas and doubled quotes.</summary>
    internal static List<List<string>> Rows(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else field.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { row.Add(field.ToString()); field.Clear(); }
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString()); field.Clear();
                if (row.Any(x => x.Trim().Length > 0)) rows.Add(row);
                row = new List<string>();
            }
            else field.Append(ch);
        }
        row.Add(field.ToString());
        if (row.Any(x => x.Trim().Length > 0)) rows.Add(row);
        return rows;
    }

    // ------------------------------------------------------------------ histograms

    /// <summary>Raw values counted into bins of one width on round edges: the labels are the bins ("10–20"), the values the counts.</summary>
    private static (List<string> Labels, List<SeriesFigures> Series) Counted(SeriesFigures raw, int? bins)
    {
        var values = raw.Values.OfType<double>().Where(double.IsFinite).ToList();
        if (values.Count == 0) return (new List<string>(), new List<SeriesFigures> { raw with { Values = Array.Empty<double?>() } });
        double lo = values.Min(), hi = values.Max();
        int want = bins ?? Math.Clamp((int)Math.Ceiling(Math.Log2(values.Count) + 1), 4, 12);   // Sturges' rule
        double width = Nice((hi - lo) / want);
        if (width <= 0) width = 1;
        double start = Math.Floor(lo / width) * width;
        // Each bin holds from its start up to (not including) its end; the last also holds a value on its end, so the
        // largest value does not start a bin of its own.
        int count = Math.Max(1, (int)Math.Ceiling((hi - start) / width - 1e-9));
        if (start + count * width < hi) count++;
        var counts = new double?[count];
        for (int k = 0; k < count; k++) counts[k] = 0;
        foreach (var v in values) counts[Math.Clamp((int)Math.Floor((v - start) / width), 0, count - 1)]++;
        var labels = Enumerable.Range(0, count).Select(k => $"{Plain(start + k * width)}–{Plain(start + (k + 1) * width)}").ToList();
        return (labels, new List<SeriesFigures> { raw with { Values = counts } });
    }

    private static string Plain(double v) => Math.Round(v, 6).ToString("0.######", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ axes and values

    /// <summary>A round step near <paramref name="rough"/>: 1, 2, 2.5 or 5 times a power of ten.</summary>
    public static double Nice(double rough)
    {
        if (!(rough > 0) || !double.IsFinite(rough)) return 1;
        double power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        double f = rough / power;
        return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10) * power;
    }

    /// <summary>
    /// The value axis: from <paramref name="lo"/> to <paramref name="hi"/> widened to round ticks, about
    /// <paramref name="ticks"/> of them; from zero when <paramref name="zero"/> and the figures allow.
    /// </summary>
    public static (double Min, double Max, double Step) Axis(double lo, double hi, bool zero, int ticks = 5, double? min = null, double? max = null)
    {
        if (zero) { lo = Math.Min(0, lo); hi = Math.Max(0, hi); }
        if (min is { } a) lo = a;
        if (max is { } b) hi = b;
        if (hi <= lo) hi = lo + 1;
        double step = Nice((hi - lo) / Math.Max(1, ticks));
        double from = min ?? Math.Floor(lo / step + 1e-9) * step, to = max ?? Math.Ceiling(hi / step - 1e-9) * step;
        if (to <= from) to = from + step;
        return (from, to, step);
    }

    /// <summary>
    /// A value as written on the chart: its prefix and suffix, decimals as asked (else as few as it needs), and big
    /// values short (12.5K, 3.2M) when <paramref name="compact"/>.
    /// </summary>
    public static string Format(double v, Chart c, bool compact = false)
    {
        string sign = v < 0 ? "-" : "";
        double a = Math.Abs(v);
        string number;
        if (compact && a >= 10_000)
        {
            var (div, unit) = a >= 1e9 ? (1e9, "B") : a >= 1e6 ? (1e6, "M") : (1e3, "K");
            number = (a / div).ToString(a / div >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture) + unit;
        }
        else number = c.Decimals is { } d ? a.ToString("N" + d, CultureInfo.InvariantCulture) : a.ToString(a >= 1000 ? "#,0.##" : "0.##", CultureInfo.InvariantCulture);
        return sign + (c.Prefix ?? "") + number + (c.Suffix ?? "");
    }

    /// <summary>The line of best fit through points (least squares): its slope and where it crosses x = 0; null for fewer than two different x.</summary>
    public static (double Slope, double Intercept)? Fit(IReadOnlyList<(double X, double Y)> points)
    {
        if (points.Count < 2) return null;
        double mx = points.Average(p => p.X), my = points.Average(p => p.Y);
        double sxx = points.Sum(p => (p.X - mx) * (p.X - mx)), sxy = points.Sum(p => (p.X - mx) * (p.Y - my));
        if (sxx <= 1e-12) return null;
        double slope = sxy / sxx;
        return (slope, my - slope * mx);
    }

    /// <summary>When a chart scene's parts come, from its narration's words.</summary>
    public static ChartTimes Times(Chart chart, IReadOnlyList<TimedWord> words, IReadOnlyList<double> sentences, double voice)
    {
        var f = Figures(chart);
        double start = Math.Max(0.3, voice);
        double build = chart.Build ?? Math.Clamp(0.3 * f.Parts, 1.0, 3.5);
        if (f.Kind == ChartKind.Scatter) build = chart.Build ?? Math.Clamp(0.02 * f.Parts, 1.0, 2.5);
        double end = start + Math.Max(ChartTimes.PartSeconds, build);
        var starts = new List<double>();
        for (int k = 0; k < chart.Callouts.Count; k++)
        {
            double at = LessonSchedule.Time(chart.Callouts[k].At, words)
                ?? (k + 1 < sentences.Count ? sentences[k + 1] : (starts.Count > 0 ? starts[^1] + 2.5 : end + 0.5));
            starts.Add(Math.Max(at, starts.Count > 0 ? starts[^1] + 0.6 : 0));
        }
        var callouts = starts.Select((s, k) => (s, chart.Callouts[k].End ?? (k + 1 < starts.Count ? starts[k + 1] : double.PositiveInfinity))).ToList();
        double? trend = chart.Trend ? LessonSchedule.Time(chart.TrendAt, words) ?? end + 0.4 : null;
        return new ChartTimes(start, end, callouts, trend);
    }

    /// <summary>When everything of a chart scene has come: the build, the callouts and the trend line.</summary>
    public static double Last(ChartTimes t) =>
        new[] { t.BuildEnd, t.Trend is { } tr ? tr + ChartTimes.TrendSeconds : 0 }.Concat(t.Callouts.Select(c => c.Start + 1.5)).Max();
}

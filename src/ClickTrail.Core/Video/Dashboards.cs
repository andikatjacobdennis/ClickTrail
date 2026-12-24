using System.Text.Json;
using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A dashboard scene: tiles with a number each, and line, bar and ring charts, laid out by themselves and changed by steps.</summary>
    public Dashboard? Dashboard { get; set; }
}

public sealed class Dashboard
{
    /// <summary>One number each, with how it has changed.</summary>
    public List<DashboardTile> Tiles { get; set; } = new();
    public List<DashboardChart> Charts { get; set; } = new();
    public List<DashboardStep> Steps { get; set; } = new();
}

/// <summary>Which way a number should go.</summary>
public enum DashboardGood { Up, Down, Neither }

public sealed class DashboardTile
{
    public string Name { get; set; } = "";
    /// <summary>The number now (or give "values").</summary>
    public double? Value { get; set; }
    /// <summary>What it is compared with; how much it has changed is worked out.</summary>
    public double? Before { get; set; }
    /// <summary>The numbers up to now, drawn as a small line: the last one is the number now, and it is compared with the one before it.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Values { get; set; }
    /// <summary>It follows this line chart: the tile shows where its line has got to.</summary>
    public string? Of { get; set; }
    /// <summary>Since when it has changed: "yesterday", "last week".</summary>
    public string? Since { get; set; }
    /// <summary>Which way is good: up, down or neither.</summary>
    public DashboardGood Good { get; set; } = DashboardGood.Up;
    public string? Prefix { get; set; }
    public string? Suffix { get; set; }
    public int? Decimals { get; set; }
}

public enum DashboardChartKind { Line, Bar, Ring }

public sealed class DashboardChart
{
    public DashboardChartKind Type { get; set; } = DashboardChartKind.Line;
    public string Name { get; set; } = "";
    /// <summary>The words under a line's values, beside the bars, or of a ring's parts.</summary>
    [JsonConverter(typeof(TextListConverter))] public List<string> Labels { get; set; } = new();
    [JsonConverter(typeof(NumberListConverter))] public List<double> Values { get; set; } = new();
    public string? Prefix { get; set; }
    public string? Suffix { get; set; }
    public int? Decimals { get; set; }
    /// <summary>A line or bars: the most a value should be. Where it is passed is worked out.</summary>
    public double? Limit { get; set; }
    /// <summary>What the limit is called ("Promised"); "Limit" without it.</summary>
    public string? LimitName { get; set; }
    /// <summary>The limit is the least a value should be.</summary>
    public bool Below { get; set; }
    /// <summary>The message that comes when the limit is passed.</summary>
    public DashboardAlert? Alert { get; set; }
    /// <summary>A line: how much of it is there at the start (a label); steps let it go on.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Until { get; set; }
}

public sealed class DashboardAlert
{
    /// <summary>What it says: "Answers take too long".</summary>
    public string Text { get; set; } = "";
    /// <summary>Who gets it: "the person on call".</summary>
    public string? To { get; set; }
    /// <summary>A line: how many values in a row have to be beyond the limit before it comes.</summary>
    public int After { get; set; } = 1;
}

/// <summary>One thing that happens.</summary>
public sealed class DashboardStep
{
    public Moment? At { get; set; }
    /// <summary>The lines go on to this label, "all": to their end.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Run { get; set; }
    /// <summary>New numbers: { "Orders": 1310 } for a tile, { "Orders by city": { "Pune": 320 } } for bars or a ring.</summary>
    [JsonConverter(typeof(DashboardSetConverter))] public Dictionary<string, Dictionary<string, double>>? Set { get; set; }
    /// <summary>The value that matters, called out until the next step: { "Answer time": "12:00" }; also "highest", "lowest" and "last".</summary>
    [JsonConverter(typeof(TextMapConverter))] public Dictionary<string, string>? Mark { get; set; }
    /// <summary>What the words are about: the others step back until the next step.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Focus { get; set; }
    public string? Note { get; set; }
}

/// <summary>New numbers for tiles (a number each) and for the parts of charts (a number for each label).</summary>
public sealed class DashboardSetConverter : JsonConverter<Dictionary<string, Dictionary<string, double>>>
{
    private const string Written = "New numbers are written { \"Orders\": 1310 } for a tile, and { \"Orders by city\": { \"Pune\": 320 } } for a chart.";

    public override Dictionary<string, Dictionary<string, double>>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException(Written);
        var made = new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString() ?? "";
            reader.Read();
            if (reader.TokenType == JsonTokenType.Null) continue;
            if (reader.TokenType == JsonTokenType.Number) { made[name] = new() { [""] = reader.GetDouble() }; continue; }
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException(Written);
            var parts = made[name] = new Dictionary<string, double>(StringComparer.Ordinal);
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string label = reader.GetString() ?? "";
                reader.Read();
                if (reader.TokenType != JsonTokenType.Number) throw new JsonException(Written);
                parts[label] = reader.GetDouble();
            }
        }
        return made;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, Dictionary<string, double>> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (name, parts) in value)
        {
            if (parts.Count == 1 && parts.TryGetValue("", out double one)) { writer.WriteNumber(name, one); continue; }
            writer.WriteStartObject(name);
            foreach (var (label, number) in parts) writer.WriteNumber(label, number);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }
}

/// <summary>Dashboard scenes: numbers and charts on one screen, as they change, pass a limit and raise an alert.</summary>
public sealed partial class DashboardFamily : SceneFamily<Dashboard>
{
    private const int MostTiles = 6, MostCharts = 4, MostBars = 8, MostParts = 6, MostPoints = 60;

    public override SceneKind Kind => SceneKind.Dashboard;
    public override string Summary => N("numbers and charts on one screen: tiles with their change, lines, bars and rings; the value that matters called out, a limit passed and the alert that comes");
    public override string Example => """{ "tiles": [{ "name": "Orders today", "value": 1284, "before": 1140, "since": "yesterday" }], "charts": [{ "name": "Answer time", "labels": ["08:00", "10:00", "12:00", "14:00"], "values": [120, 180, 340, 210], "suffix": " ms", "limit": 300, "alert": { "text": "Answers take too long" } }], "steps": [{ "run": "12:00" }, { "run": "all" }] }""";
    public override string Guide => """
        dashboard { tiles [{ name, value, before, since: "yesterday", good: "up" | "down" | "neither", prefix: "₹", suffix: "%", decimals }], charts […], steps […] }: up to 6 tiles and 4 charts, laid out for you.
        A tile's change in per cent is worked out from value and before. values [980, 1140, 1284] in place of value draws a small line: the last is the number now, compared with the one before it.
        of: "Answer time" lets a tile follow a line chart.
        charts [{ type: "line" | "bar" | "ring", name: "Answer time", labels ["08:00", …], values [120, …], prefix, suffix: " ms", decimals }]. A ring shows each part's share of the whole.
        A line or bars can have a limit: 300, limitName: "Promised", below: true (values should stay over it), and alert { text: "Answers take too long", to: "the person on call", after: 2 (values in a row) }:
        where the limit is passed and when the alert comes and ends are worked out from the values.
        steps [{ at, run: "12:00" (the lines go on to that label; "all": to the end) | set { "Orders today": 1310, "Orders by city": { "Pune": 320 } } |
        mark { "Answer time": "12:00" } (called out until the next step; also "highest", "lowest", "last") | focus: "Orders today" (the others step back), note }].
        Without a "run" step a line is drawn to its end at the start; with one it starts at its first value, or at until: "10:00".
        """;

    protected override Dashboard? In(Scene s) => s.Dashboard;

    protected override IEnumerable<string?> Words(Dashboard v) =>
        v.Tiles.SelectMany(t => new[] { t.Name, t.Since }).Concat(v.Charts.SelectMany(c => c.Labels.Prepend(c.Name).Append(c.LimitName).Append(c.Alert?.Text).Append(c.Alert?.To))).Concat(v.Steps.Select(s => s.Note));

    protected override IEnumerable<string> Problems(Dashboard v, Scene s) => Wrong(v).Select(p => "\"dashboard\": " + p);

    private static IEnumerable<string> Wrong(Dashboard v)
    {
        if (v.Tiles.Count + v.Charts.Count == 0) { yield return "it needs \"tiles\" ([{ \"name\": \"Orders\", \"value\": 120 }]), \"charts\", or both."; yield break; }
        if (v.Tiles.Count > MostTiles) yield return $"it has {v.Tiles.Count} tiles, and up to {MostTiles} can be read at once.";
        if (v.Charts.Count > MostCharts) yield return $"it has {v.Charts.Count} charts, and up to {MostCharts} can be read at once.";
        var names = v.Tiles.Select(t => t.Name).Concat(v.Charts.Select(c => c.Name)).ToList();
        if (names.Any(string.IsNullOrWhiteSpace)) yield return "every tile and every chart needs a \"name\".";
        if (names.Where(n => !string.IsNullOrWhiteSpace(n)).GroupBy(n => n.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice) yield return $"two things are named \"{twice.Key}\": give each a name of its own.";
        bool sound = true;
        foreach (var t in v.Tiles)
        {
            int ways = (t.Value is not null ? 1 : 0) + (t.Values is not null ? 1 : 0) + (t.Of is not null ? 1 : 0);
            if (ways != 1) yield return $"the tile \"{t.Name}\" needs one of \"value\" (its number), \"values\" (its numbers up to now) and \"of\" (the line chart it follows).";
            if (t.Values is { Count: < 2 }) yield return $"\"values\" of the tile \"{t.Name}\" needs two or more numbers; one goes in \"value\".";
            if (t.Values is { Count: > MostPoints }) yield return $"\"values\" of the tile \"{t.Name}\" has {t.Values.Count} numbers, and up to {MostPoints} can be seen in a small line.";
            if ((t.Values ?? new()).Append(t.Value ?? 0).Append(t.Before ?? 0).Any(x => !double.IsFinite(x))) yield return $"the tile \"{t.Name}\" has something that is not a number.";
            if (t.Of is { } of && !v.Charts.Any(c => c.Type == DashboardChartKind.Line && DashboardStory.Same(c.Name, of))) yield return $"the tile \"{t.Name}\" follows \"{of}\", which is not a line chart of this dashboard.";
            if (t.Decimals is < 0 or > 4) yield return $"\"decimals\" of the tile \"{t.Name}\" is 0 to 4.";
        }
        foreach (var c in v.Charts)
        {
            string name = $"the chart \"{c.Name}\"";
            int most = c.Type switch { DashboardChartKind.Line => MostPoints, DashboardChartKind.Bar => MostBars, _ => MostParts };
            if (c.Values.Count == 0) { yield return $"{name} needs \"labels\" and \"values\" ([120, 180, 340])."; sound = false; continue; }
            if (c.Labels.Count != c.Values.Count) { yield return $"{name} has {Many(c.Labels.Count, "label")} for {Many(c.Values.Count, "value")}: give one for each."; sound = false; continue; }
            if (c.Values.Any(x => !double.IsFinite(x))) { yield return $"{name} has something that is not a number."; sound = false; continue; }
            if (c.Values.Count > most) yield return $"{name} has {c.Values.Count} values, and up to {most} can be read in a {c.Type.ToString().ToLowerInvariant()} chart this size.";
            if (c.Type != DashboardChartKind.Bar && c.Values.Count < 2) yield return $"{name} needs two or more values; one number reads better as a tile.";
            if (c.Labels.Where(l => l.Length > 0).GroupBy(l => l.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } same) yield return $"{name} has the label \"{same.Key}\" twice: steps could not tell the two apart.";
            if (c.Type != DashboardChartKind.Line && c.Values.Any(x => x < 0)) { yield return $"{name} has a value below 0, which a {c.Type.ToString().ToLowerInvariant()} chart cannot show: use a line."; sound = false; }
            if (c.Type == DashboardChartKind.Ring && !(c.Values.Sum() > 0)) { yield return $"{name} has only zeros, and a ring shows parts of a whole."; sound = false; }
            if (c.Decimals is < 0 or > 4) yield return $"\"decimals\" of {name} is 0 to 4.";
            if (c.Type == DashboardChartKind.Ring && c.Limit is not null) yield return $"{name} is a ring, which has no \"limit\": use a line or bars.";
            if (c.Type != DashboardChartKind.Line && c.Until is not null) yield return $"{name} has \"until\", which goes with a line.";
            if (c.Limit is null && (c.Alert is not null || c.LimitName is not null || c.Below)) yield return $"{name} needs its \"limit\" (300) for {(c.Alert is not null ? "the alert" : c.LimitName is not null ? "\"limitName\"" : "\"below\"")}.";
            if (c.Limit is { } l && !double.IsFinite(l)) { yield return $"the \"limit\" of {name} is not a number."; sound = false; }
            if (c.Limit is < 0 && c.Type == DashboardChartKind.Bar) { yield return $"the \"limit\" of {name} is below 0, where no bar can be."; sound = false; }
            if (c.Alert is { } a && string.IsNullOrWhiteSpace(a.Text)) yield return $"the \"alert\" of {name} needs its \"text\" (\"Answers take too long\").";
            if (c.Alert is { After: < 1 or > 20 }) yield return $"\"after\" of the alert of {name} is how many values in a row have to be beyond the limit: 1 to 20.";
            if (c.Alert is { After: > 1 } && c.Type != DashboardChartKind.Line) yield return $"\"after\" of the alert of {name} goes with a line, which has values one after another.";
        }
        if (v.Charts.Count(c => c.Alert is not null) > 2) yield return "up to two charts can have an \"alert\": more would not be read.";
        if (!sound) yield break;
        var story = DashboardStory.Follow(v);
        foreach (var problem in story.Problems) yield return problem;
        // An alert that never comes would leave the story without its point.
        for (int c = 0; c < v.Charts.Count; c++)
        {
            var chart = v.Charts[c];
            if (chart is not { Alert: { } alert, Limit: { } limit } || story.Alarms.Any(a => a.Chart == c)) continue;
            string over = chart.Below ? "under" : "over";
            if (chart.Type == DashboardChartKind.Bar) yield return $"the alert of \"{chart.Name}\" never comes: no bar goes {over} the limit of {Said(chart, limit)}.";
            else if (DashboardStory.AtLimit(chart) is var at && at.Over.Count == 0) yield return $"the alert of \"{chart.Name}\" never comes: its {(chart.Below ? "lowest" : "highest")} value is {Said(chart, chart.Below ? chart.Values.Min() : chart.Values.Max())}, and the limit {Said(chart, limit)}.";
            else if (at.Alerts.Count == 0) yield return $"the alert of \"{chart.Name}\" never comes: it waits for {alert.After} values in a row {over} the limit of {Said(chart, limit)}.";
            else yield return $"the alert of \"{chart.Name}\" never comes: the line would have to go on to \"{chart.Labels[at.Alerts[0].At]}\" ({{ \"run\": \"all\" }}).";
        }
    }

    private static string Many(int n, string one) => n == 1 ? $"1 {one}" : $"{n} {one}s";

    /// <summary>A chart's or a tile's number as it is written.</summary>
    private static string Said(DashboardChart c, double value, NumberStyle? style = null) => Elements.Number(value, c.Decimals ?? DashboardStory.Places(c.Values.Append(value)), c.Prefix, c.Suffix, style);

    protected override string? Describe(Dashboard v, Scene s)
    {
        if (Wrong(v).Any()) return null;
        var story = DashboardStory.Follow(v);
        var (first, last) = (story.States[0], story.States[^1]);
        var said = new List<string>();
        for (int i = 0; i < v.Tiles.Count; i++)
        {
            var t = v.Tiles[i];
            if (t.Of is not null) continue;
            string Num(double x) => Elements.Number(x, t.Decimals ?? DashboardStory.Places(story.States.Select(z => z.Tiles[i].Value)), t.Prefix, t.Suffix);
            string one = $"{t.Name}: {Num(first.Tiles[i].Value)}";
            if (first.Tiles[i].Before is { } before) one += ChangeWords(DashboardStory.Change(first.Tiles[i].Value, before, t.Suffix, Num, NumberStyle.Plain), t.Since, ", ");
            if (Math.Abs(last.Tiles[i].Value - first.Tiles[i].Value) > 1e-9) one += $", then {Num(last.Tiles[i].Value)}";
            said.Add(one + ".");
        }
        for (int c = 0; c < v.Charts.Count; c++)
        {
            var chart = v.Charts[c];
            var values = last.Charts[c];
            if (chart.Type == DashboardChartKind.Ring)
            {
                var shares = DashboardStory.Shares(values);
                said.Add($"{chart.Name}: {string.Join(", ", chart.Labels.Select((l, i) => $"{l} {shares[i]}%"))}.");
                continue;
            }
            if (chart.Type == DashboardChartKind.Bar) said.Add($"{chart.Name}: {string.Join(", ", chart.Labels.Select((l, i) => $"{l} {Said(chart, values[i])}"))}.");
            else
            {
                int to = last.Reached[c];
                said.Add($"{chart.Name} from {chart.Labels[0]} to {chart.Labels[to]}: between {Said(chart, chart.Values.Take(to + 1).Min())} and {Said(chart, chart.Values.Take(to + 1).Max())}.");
            }
            foreach (var a in story.Alarms.Where(a => a.Chart == c))
                said.Add($"{chart.Labels[a.At]}: {Said(chart, a.Value)}, {(chart.Below ? "under" : "over")} the limit of {Said(chart, chart.Limit!.Value)}{(chart.Alert is { } alert ? $", and an alert comes: {alert.Text.TrimEnd('.')}" : "")}.");
        }
        return string.Join(" ", said);
    }

    /// <summary>"up 12.6% since yesterday", "no change".</summary>
    private static string ChangeWords((int Way, string By) change, string? since, string before = "") =>
        before + (change.Way == 0 ? "no change" : $"{(change.Way > 0 ? "up" : "down")} {change.By}") + (since is { Length: > 0 } ? $" since {since}" : "");
}

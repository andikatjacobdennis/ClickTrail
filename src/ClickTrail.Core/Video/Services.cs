using System.Globalization;
using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A services scene: the parts of a system and how they do, a request through them, containers, or copies that come and go with the load.</summary>
    public Services? Services { get; set; }
}

public sealed class Services
{
    /// <summary>The parts of the system. Those that only stand in "links" or in the request are added.</summary>
    public List<ServiceBox> Boxes { get; set; } = new();
    /// <summary>Who calls whom, one a line: "Web -> Orders: reads"; "--&gt;" is drawn dashed, "&lt;-&gt;" goes both ways.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Links { get; set; } = new();
    /// <summary>One request, followed through every service it touches, with the time spent at each.</summary>
    public ServiceCall? Request { get; set; }
    /// <summary>What the boxes cost, listed beside them with their sum.</summary>
    public ServiceCost? Cost { get; set; }
    /// <summary>An image built layer by layer, and the containers started from it (instead of boxes).</summary>
    public ServiceImage? Image { get; set; }
    /// <summary>Copies of a service added and taken away as its load rises and falls (instead of boxes).</summary>
    public ServiceScale? Scale { get; set; }
    public List<ServiceStep> Steps { get; set; } = new();
}

public sealed class ServiceBox
{
    public string Name { get; set; } = "";
    /// <summary>An icon's name; chosen by the box's name without it ("Orders database": a database).</summary>
    public string? Icon { get; set; }
    /// <summary>A few words under its name.</summary>
    public string? Text { get; set; }
    /// <summary>What one copy costs.</summary>
    public double? Cost { get; set; }
    public int Copies { get; set; } = 1;
    /// <summary>How it does: "up", "slow", "down" or "starting", with words of your own after a colon ("down: disk full"); "none" for a box that has no health.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Health { get; set; }
    /// <summary>Settings shown in it: names and values.</summary>
    [JsonConverter(typeof(TextMapConverter))] public Dictionary<string, string>? Settings { get; set; }
    /// <summary>Secrets it is given: their names, with dots for the values.</summary>
    [JsonConverter(typeof(SecretListConverter))] public List<Secret>? Secrets { get; set; }
}

/// <summary>A call to a service: how long it works itself, and what it calls in turn.</summary>
public sealed class ServiceCall
{
    /// <summary>The request itself: who sends it ("Phone").</summary>
    public string? From { get; set; }
    public string To { get; set; } = "";
    /// <summary>What is asked ("GET /basket").</summary>
    public string? Text { get; set; }
    /// <summary>Its own work before it calls others, in milliseconds (all of it when it calls none).</summary>
    public double Ms { get; set; }
    /// <summary>Its own work after they have answered.</summary>
    public double After { get; set; }
    public List<ServiceCall> Calls { get; set; } = new();
    /// <summary>Its calls are made at the same time, not one after another.</summary>
    public bool Together { get; set; }
}

public sealed class ServiceCost
{
    public string? Prefix { get; set; }
    public string? Suffix { get; set; }
    /// <summary>What it is for: "a month", "an hour".</summary>
    public string? Per { get; set; }
    public int Decimals { get; set; }
}

public sealed class ServiceImage
{
    public string Name { get; set; } = "";
    /// <summary>The lines of the file it is built from, in order.</summary>
    public List<ImageLayer> Layers { get; set; } = new();
    public List<ServiceContainer> Containers { get; set; } = new();
}

public sealed class ImageLayer
{
    /// <summary>The line of the file: "FROM base:22", "COPY . .", "RUN npm ci".</summary>
    public string Text { get; set; } = "";
    /// <summary>What it puts in the image, in a few words.</summary>
    public string? Adds { get; set; }
    /// <summary>How big its layer is, in MB.</summary>
    public double? Size { get; set; }
    /// <summary>How long it takes to build.</summary>
    public double? Seconds { get; set; }
}

public sealed class ServiceContainer
{
    public string Name { get; set; } = "";
    /// <summary>The port outside and the one inside: "8080:80".</summary>
    [JsonConverter(typeof(TextConverter))] public string? Port { get; set; }
}

public sealed class ServiceScale
{
    public string Service { get; set; } = "";
    /// <summary>The load at each moment ("requests a second").</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double> Load { get; set; } = new();
    /// <summary>The words under them: the times of a day.</summary>
    [JsonConverter(typeof(TextListConverter))] public List<string>? Labels { get; set; }
    /// <summary>How much one copy can carry.</summary>
    public double Each { get; set; }
    public int Min { get; set; } = 1;
    public int Max { get; set; } = 10;
    /// <summary>What the load is counted in.</summary>
    public string? Unit { get; set; }
}

/// <summary>One thing that happens.</summary>
public sealed class ServiceStep
{
    public Moment? At { get; set; }
    /// <summary>Boxes that come in.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Add { get; set; }
    /// <summary>Boxes that go.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Remove { get; set; }
    /// <summary>How boxes do from now on: { "Orders": "down: disk full" }.</summary>
    [JsonConverter(typeof(TextMapConverter))] public Dictionary<string, string>? Health { get; set; }
    /// <summary>How many copies of boxes run from now on: { "Web": 3 }.</summary>
    public Dictionary<string, int>? Copies { get; set; }
    /// <summary>Boxes the words are about: the others step back until the next step.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Focus { get; set; }
    /// <summary>The request goes on until this service has answered, the load until this label; "all": to the end.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Run { get; set; }
    /// <summary>The image is built: up to this line, or all of it ("all" or true).</summary>
    [JsonConverter(typeof(TextConverter))] public string? Build { get; set; }
    /// <summary>What this line puts in has changed: its layer and those over it have to be built again.</summary>
    public string? Change { get; set; }
    public string? Start { get; set; }
    public string? Stop { get; set; }
    public string? Note { get; set; }
}

/// <summary>Services scenes: systems made of parts, as they work, slow down, fail, grow and cost.</summary>
public sealed partial class ServicesFamily : SceneFamily<Services>
{
    public override SceneKind Kind => SceneKind.Services;
    public override string Summary => N("the parts of a system: how they do, one request through them with the time at each, their cost, containers, and copies that follow the load");
    public override string Example => """{ "links": ["Phone -> Web", "Web -> Orders", "Orders -> Database"], "steps": [{ "health": { "Database": "down: disk full" } }, { "health": { "Database": "up" } }] }""";
    public override string Guide => """
        services { boxes [{ name, icon, text, cost, copies, health, settings { "PORT": "80" }, secrets ["DB_PASSWORD"] }], links ["Web -> Orders: reads", "Orders --> Queue"],
        cost { prefix: "₹", suffix, per: "a month", decimals }, steps [{ at, add: "Cache", remove, health { "Orders": "down: disk full" }, copies { "Web": 3 }, focus: "Web", note }] }.
        The boxes are laid out for you, and those that only stand in links are added. health is "up", "slow", "down" or "starting", with words of your own after a colon;
        each has a dot with a word. secrets shows the names, with dots for the values. With costs the sum of what is running (cost × copies) stands beside the boxes.
        One request: request { from: "Phone", to: "Web", ms: 20, after: 5, calls [{ to: "Orders", ms: 15, calls […] }], together: true (its calls at the same time) }:
        a dot goes through the services while a bar for each call grows below: solid while it works itself, pale while it waits. Times and the slowest are worked out.
        { "run": "Orders" } lets it go on until that service has answered, "all" to the end; run again, it starts anew. A service that is down answers with an error.
        Containers: services { image { name: "shop:1.0", layers [{ text: "FROM base:22", size: 180 (MB), seconds: 20, adds: "System and runtime" }], containers [{ name: "web", port: "8080:80" }] },
        steps [{ build: "all" or a line | change: "COPY . ." | start: "web" | stop: "web", note }] }. FROM, RUN, COPY and ADD make layers; after a change only that layer and those
        over it are built again; a port that is taken stops a container from starting.
        Copies that follow the load: services { scale { service: "Web", load [120, 480, 900], labels ["08:00", …], each: 200 (what one copy carries), min: 1, max: 5, unit: "requests a second" },
        steps [{ run: "12:00", note }] }: how many copies run is worked out from the load.
        """;

    protected override Services? In(Scene s) => s.Services;

    protected override IEnumerable<string?> Words(Services v) =>
        v.Steps.Select(s => s.Note).Concat(v.Boxes.SelectMany(b => new[] { b.Name, b.Text })).Concat(v.Image?.Layers.Select(l => l.Adds) ?? Array.Empty<string?>()).Append(v.Scale?.Unit);

    private static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string Quoted(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"\"{n}\""));
    internal static bool All(string? text) => Same(text, "all") || Same(text, "true");

    protected override IEnumerable<string> Problems(Services v, Scene s)
    {
        bool boxes = v.Boxes.Count > 0 || v.Links.Any(l => !string.IsNullOrWhiteSpace(l)) || v.Request is not null;
        int views = (boxes ? 1 : 0) + (v.Image is not null ? 1 : 0) + (v.Scale is not null ? 1 : 0);
        if (views != 1)
        {
            yield return views == 0
                ? "\"services\": it needs \"boxes\" or \"links\" ([\"Web -> Orders\"]), an \"image\", or \"scale\"."
                : "\"services\": it shows boxes, an \"image\" or \"scale\", one at a time: use a scene for each.";
            yield break;
        }
        foreach (var problem in v.Image is { } image ? ImageProblems(image, v) : v.Scale is { } scale ? ScaleProblems(scale, v) : NetProblems(v)) yield return "\"services\": " + problem;
    }

    /// <summary>Step k may only say what goes with this view.</summary>
    private static IEnumerable<string> Strangers(Services v, string view, params string[] known)
    {
        for (int k = 0; k < v.Steps.Count; k++)
        {
            var s = v.Steps[k];
            var given = new (string Name, bool Set)[]
            {
                ("add", s.Add is not null), ("remove", s.Remove is not null), ("health", s.Health is not null), ("copies", s.Copies is not null), ("focus", s.Focus is not null), ("run", s.Run is not null),
                ("build", s.Build is not null), ("change", s.Change is not null), ("start", s.Start is not null), ("stop", s.Stop is not null),
            };
            if (given.FirstOrDefault(g => g.Set && !known.Contains(g.Name)) is { Name: not null } odd) yield return $"step {k + 1}: \"{odd.Name}\" does not go with {view}, which has {Quoted(known)}.";
            else if (!given.Any(g => g.Set) && s.Note is null) yield return $"step {k + 1} says nothing: give it one of {Quoted(known)} or a \"note\".";
        }
    }

    protected override ScenePlan Plan(Services v, Scene s, PlanInput input) => v.Image is { } image ? PlanImage(image, v, input) : v.Scale is { } scale ? PlanScale(scale, v, input) : PlanNet(v, input);

    protected override string? Describe(Services v, Scene s) => v.Image is { } image ? DescribeImage(image, v) : v.Scale is { } scale ? DescribeScale(scale, v) : DescribeNet(v);

    // ------------------------------------------------------------------ small things all views use

    internal static string Number(double value, int decimals = 0) => NumberStyle.Plain.Write(Math.Round(value, decimals), decimals);

    /// <summary>A few words at the bottom of the sheet that change with the steps.</summary>
    private static void Notes(FigureSheet sheet, Services v, double[] at)
    {
        if (v.Steps.All(s => s.Note is null)) return;
        var words = sheet.Label(sheet.Width / 2, sheet.Height - 48, sheet.Width - 80, "", 30, "soft", "center", "regular", 2);
        words.Name = "note";
        for (int k = 0; k < v.Steps.Count && k < at.Length; k++) if (v.Steps[k].Note is { } text) words.Say(at[k], text);
    }

    private static bool Noted(Services v) => v.Steps.Any(s => s.Note is not null);
}

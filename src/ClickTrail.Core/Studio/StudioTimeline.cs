using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Studio;

/// <summary>The tracks of the timeline, from the top.</summary>
public enum StudioTrack { Scenes, Words, Happens, Elements, Overlays, Sounds, Music, Markers }

/// <summary>One thing on the timeline: a scene, a word, a step, an overlay, a sound, a marker.</summary>
public sealed record StudioItem
{
    public required StudioTrack Track { get; init; }
    /// <summary>Its line in the track, when several are there at once (from 0).</summary>
    public int Row { get; init; }
    /// <summary>The scene as the file numbers it (from 1); 0 for a card that ClickTrail adds.</summary>
    public int Scene { get; init; }
    /// <summary>Which of the video's scenes it is in (from 0), with the cards that ClickTrail adds.</summary>
    public int Place { get; init; }
    /// <summary>When it starts and ends, in seconds of the video.</summary>
    public double Start { get; init; }
    public double End { get; init; }
    public string Text { get; init; } = "";
    /// <summary>Where it is in the file ("scenes[2].overlays[0]"); null for what has no place of its own there.</summary>
    public string? Path { get; init; }
    /// <summary>The setting that holds when it starts ("at", "start"), and the one that holds its end ("end") or how long it lasts ("seconds").</summary>
    public string? StartKey { get; init; }
    public string? EndKey { get; init; }
    /// <summary>What sets when it is, in words: "Comes with the word …", "Comes in its turn"; null for a time of its own.</summary>
    public string? Follows { get; init; }
    /// <summary>For a word: which of the narration's words it is (from 0).</summary>
    public int? Word { get; init; }

    public bool CanMove => StartKey is not null || Word is not null || Track == StudioTrack.Scenes && Scene > 0;
    public bool CanStretch => EndKey is not null;
}

/// <summary>
/// A video laid out on tracks for the editor: every scene, word, step, element, overlay, sound and marker, with when it is
/// and where it is written in the file.
/// </summary>
public sealed class StudioTimeline
{
    private readonly CompositionTimeline _t;
    private readonly List<StudioItem> _items = new();

    public double Duration => _t.Duration;
    public CompositionTimeline Laid => _t;
    public IReadOnlyList<StudioItem> Items { get; }
    /// <summary>The chapters, for the ruler.</summary>
    public IReadOnlyList<(double Start, double End, string Label)> Chapters { get; }

    /// <param name="json">The composition as it is written.</param>
    /// <param name="laid">The same, laid out in time (after <see cref="Restructure.Apply"/>).</param>
    public StudioTimeline(string json, CompositionTimeline laid) : this(SceneEdits.Read(json), laid) { }

    public StudioTimeline(JsonObject json, CompositionTimeline laid)
    {
        _t = laid;
        var scenes = (JsonArray)json["scenes"]!;
        var c = laid.Composition;
        string? playing = null;
        double from = 0;
        void Music(double until)
        {
            if (playing is not null and not "none" && until > from) _items.Add(new StudioItem { Track = StudioTrack.Music, Start = from, End = until, Text = playing });
            from = until;
        }
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            int number = laid.NumberOf(i) is { } n && n <= scenes.Count ? n : 0;
            var node = number > 0 ? scenes[number - 1] as JsonObject : null;
            _items.Add(new StudioItem
            {
                Track = StudioTrack.Scenes, Scene = number, Place = i, Start = laid.Starts[i], End = laid.Starts[i] + laid.Lengths[i], Text = NameOf(s),
                Path = node is null ? null : $"scenes[{number - 1}]", EndKey = node is null ? null : "seconds",
            });
            string style = s.Music is { } own && !string.IsNullOrWhiteSpace(own) ? MusicLayer.IsNone(own) ? "none" : own.Trim()
                : c.Music is not { } music ? "none" : music.File.Length > 0 ? System.IO.Path.GetFileName(music.File) : music.Style ?? "none";
            if (style != playing) { Music(laid.Starts[i]); playing = style; }
            var words = laid.NarrationWords(i);
            for (int k = 0; k < words.Count; k++)
                Add(i, StudioTrack.Words, words[k].Start, words[k].End, words[k].Text, number > 0 && s.Narration is not null ? $"scenes[{number - 1}].narration" : null, seen: true, word: k);
            if (c.Voice.Effects)
                foreach (var (at, effect) in CompositionSound.EffectTimes(laid, i)) Add(i, StudioTrack.Sounds, Math.Max(0, at), Math.Max(0, at) + 0.15, effect.ToString().ToLowerInvariant());
            if (node is not null) Scene(node, s, i, number - 1);
        }
        Music(laid.Duration);
        Chapters = laid.ChapterList();
        Items = Rows(_items);
    }

    /// <summary>A scene's name on its bar: its title, or what it is about.</summary>
    public static string NameOf(Scene s)
    {
        string? name = new[] { s.Title, s.Chapter, s.Source, s.Caption }.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        if (name is null && s.Narration is { } said) name = string.Join(" ", VoiceMarks.WordList(said).Take(6).Select(w => w.Text));
        name = TitleMarks.Plain(name).Trim();
        return name.Length > 0 ? name : KindOf(s.Kind);
    }

    /// <summary>A kind of scene as people read it.</summary>
    public static string KindOf(SceneKind kind) => PartNames.Of(kind);

    /// <param name="start">Seconds into the scene: of its action, or as they are seen.</param>
    private void Add(int i, StudioTrack track, double start, double end, string text, string? path = null, string? startKey = null, string? endKey = null, string? follows = null, bool seen = false, int? word = null)
    {
        double Seen(double t) => _t.Starts[i] + (seen || double.IsInfinity(t) ? Math.Min(t, _t.Lengths[i]) : _t.SeenTime(i, t));
        double a = Seen(start), b = Math.Max(a, Seen(end));
        _items.Add(new StudioItem
        {
            Track = track, Scene = _t.NumberOf(i) ?? 0, Place = i, Start = a, End = b, Text = text.ReplaceLineEndings(" ").Trim(), Path = path, StartKey = startKey, EndKey = endKey, Follows = follows, Word = word,
        });
    }

    private void Scene(JsonObject node, Scene s, int i, int n)
    {
        string at = $"scenes[{n}]";
        double end = double.PositiveInfinity;
        // Overlays, zooms, freezes and faster stretches: each from its start to its end.
        for (int k = 0; k < s.Overlays.Count && node["overlays"] is JsonArray list && k < list.Count; k++)
        {
            var o = s.Overlays[k];
            Add(i, StudioTrack.Overlays, o.Start, o.End ?? end, With(PartNames.Of(o.Type), o.Text), $"{at}.overlays[{k}]", (list[k] as JsonObject)?["at"] is null ? "start" : "at", "end", Told(o.At));
        }
        for (int k = 0; k < s.Zooms.Count; k++) Add(i, StudioTrack.Overlays, s.Zooms[k].Start, s.Zooms[k].End ?? end, T("Zoom"), $"{at}.zooms[{k}]", "start", "end");
        for (int k = 0; k < s.SpeedUps.Count; k++) Add(i, StudioTrack.Overlays, s.SpeedUps[k].Start, s.SpeedUps[k].End, T("Faster"), $"{at}.speedUps[{k}]", "start", "end");
        for (int k = 0; k < s.Freezes.Count; k++)
        {
            double from = _t.SeenTime(i, s.Freezes[k].At);
            Add(i, StudioTrack.Overlays, from, from + s.Freezes[k].Seconds, With(T("Freeze"), s.Freezes[k].Text), $"{at}.freezes[{k}]", "at", "seconds", seen: true);
        }
        for (int k = 0; k < s.Sounds.Count; k++) Add(i, StudioTrack.Sounds, s.Sounds[k].At, s.Sounds[k].At + 0.4, s.Sounds[k].Effect ?? Path.GetFileName(s.Sounds[k].File ?? ""), $"{at}.sounds[{k}]", "at", seen: true);
        for (int k = 0; k < (s.Markers?.Count ?? 0); k++)
            if (_t.When(i, s.Markers![k].At) is { } marked) Add(i, StudioTrack.Markers, marked, marked, s.Markers[k].Name + (s.Markers[k].Note is { Length: > 0 } note ? ": " + note : ""), $"{at}.markers[{k}]", "at", follows: Told(s.Markers[k].At));
        // Elements: from when they come to when they are gone.
        if (_t.Elements(i) is { } plan && s.Elements is { } own)
            foreach (var p in plan.Items)
                if (own.IndexOf(p.Element) is >= 0 and var k)
                    Add(i, StudioTrack.Elements, p.Start, p.End, ElementName(p.Element), $"{at}.elements[{k}]", "at", p.Element.Until is null && node["elements"]?[k]?["seconds"] is not null ? "seconds" : "until", Told(p.Element.At));
        Happens(node, s, i, at);
    }

    /// <summary>An element's name in the editor: its id, its words, or its kind.</summary>
    public static string ElementName(Element e) => e.Text is not { Length: > 0 } && e.Id is { } id ? PartNames.Of(e.Type) + " " + id : With(PartNames.Of(e.Type), e.Text);

    private static string With(string name, string? text) => text is { Length: > 0 } ? T($"{name}: {text}") : name;

    private static string Spaced(string name)
    {
        var words = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>What a moment waits for, in words; null for a time in seconds.</summary>
    public static string? Told(Moment? m) => m?.Marker is { } marker ? T($"Comes with the marker \"{marker}\"") : m?.Word is { } word ? T($"Comes with the word \"{word}\"") : null;

    // ------------------------------------------------------------------ what happens in a scene

    /// <summary>The names of the settings that hold a moment, over all kinds of scene ("at", "until", "sortAt").</summary>
    public static readonly IReadOnlySet<string> MomentNames = typeof(Moment).Assembly.GetTypes().Where(t => t.Namespace == typeof(Moment).Namespace)
        .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)).Where(p => p.PropertyType == typeof(Moment))
        .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).Where(n => n is "at" or "until" || n.EndsWith("At", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);

    /// <summary>Parts of a scene that have tracks of their own.</summary>
    private static readonly HashSet<string> Apart = new(StringComparer.Ordinal) { "overlays", "zooms", "speedUps", "freezes", "sounds", "markers", "elements", "wordTimes", "voiceCuts", "translations", "presenterCues", "pins" };

    private void Happens(JsonObject node, Scene s, int i, string at)
    {
        var lesson = _t.Lesson(i);
        // Steps, points, boxes and arrows without a moment of their own come when ClickTrail works it out; moved by hand they get one.
        var timed = new Dictionary<string, (double At, string Key, string Follows)>(StringComparer.Ordinal);
        void Listed(JsonNode? list, string path, IReadOnlyList<double> times, string key = "at", string? follows = null)
        {
            if (list is not JsonArray items || items.Count != times.Count) return;
            follows ??= T("Comes with its sentence, or after the one before");
            for (int k = 0; k < items.Count; k++)
                if (double.IsFinite(times[k])) timed[$"{path}[{k}]"] = (times[k], key, follows);
        }
        if (lesson is not null)
        {
            string part = SceneFamilies.Of(s.Kind)?.Name ?? s.Kind.ToString().ToLowerInvariant();
            Listed((node[part] as JsonObject)?["steps"], $"{at}.{part}.steps", lesson.Steps);
            if (node[part] is not JsonObject) Listed(node["steps"], $"{at}.steps", lesson.Steps);
            if (s.Kind == SceneKind.Math) Listed(node["math"], $"{at}.math", lesson.Steps);
            Listed(node["focus"], $"{at}.focus", lesson.Focus.Select(f => f.Start).ToList(), follows: T("Comes when its lines have come"));
            if (lesson.Diagram is { } diagram)
            {
                Listed(node["nodes"], $"{at}.nodes", diagram.Nodes, follows: T("Comes in its turn"));
                Listed(node["edges"], $"{at}.edges", diagram.Rows.Count > 0 ? diagram.Rows : diagram.Edges, follows: T("Comes in its turn"));
            }
        }
        if (s.Kind == SceneKind.Card && s.Points.Count > 0) Listed(node["points"], $"{at}.points", Enumerable.Range(0, s.Points.Count).Select(k => _t.PointStart(i, k)).ToList(), "start");
        Walk(node, at, true);

        void Walk(JsonNode? n, string path, bool top)
        {
            if (n is JsonArray list) { for (int k = 0; k < list.Count; k++) Walk(list[k], $"{path}[{k}]", false); return; }
            if (n is not JsonObject o)
            {
                // A point or a line of maths written as its text alone.
                if (timed.TryGetValue(path, out var alone)) Add(i, StudioTrack.Happens, alone.At, alone.At, NameOf(n, path), path, null, follows: alone.Follows);
                return;
            }
            bool placed = false;
            foreach (var (name, value) in o)
            {
                if (MomentNames.Contains(name) && value is not (null or JsonArray) && Read(value) is { } moment && _t.When(i, moment) is { } when)
                {
                    if (name == "until") continue;
                    if (name == "at") placed = true;
                    double from = name == "at" && timed.TryGetValue(path, out var known) ? known.At : when, till = name == "at" && Read(o["until"]) is { } until && _t.When(i, until) is { } last ? last : from;
                    Add(i, StudioTrack.Happens, from, till, name == "at" ? NameOf(o, path) : Spaced(name[..^2]) + (top ? "" : ": " + NameOf(o, path)), path, name, till > from ? "until" : null, Told(moment));
                }
                else if (!(top && Apart.Contains(name))) Walk(value, $"{path}.{name}", false);
            }
            if (!placed && timed.TryGetValue(path, out var t))
                Add(i, StudioTrack.Happens, t.At, t.At, NameOf(o, path), path, t.Key, follows: o[t.Key] is null ? t.Follows : null);
        }
    }

    internal static Moment? Read(JsonNode? value)
    {
        if (value is null) return null;
        try { return value.Deserialize<Moment>(VideoComposition.Json); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    private static readonly string[] Telling = { "text", "title", "label", "say", "note", "command", "name", "do", "run", "word", "caption", "id", "type", "kind", "tex", "latex" };

    /// <summary>What to call a part of the file: its words, else its place ("step 3").</summary>
    private static string NameOf(JsonNode? node, string path)
    {
        if (node is JsonValue v && v.TryGetValue<string>(out var text)) return Short(text);
        if (node is JsonObject o)
        {
            foreach (var name in Telling) if (o[name] is JsonValue value && value.TryGetValue<string>(out var said) && said.Length > 0) return Short(said);
            foreach (var (name, value) in o)
                if (value is JsonValue one && !MomentNames.Contains(name))
                    return one.TryGetValue<string>(out var said) ? Short(said.Length > 0 ? said : name) : one.TryGetValue<bool>(out _) ? Spaced(name) : $"{Spaced(name)} {one.ToJsonString()}";
                else if (value is JsonObject && !MomentNames.Contains(name)) return $"{Spaced(name)}: {NameOf(value, path)}";
        }
        var m = System.Text.RegularExpressions.Regex.Match(path, @"(\w+?)s?\[(\d+)\]$");
        return m.Success ? $"{Spaced(m.Groups[1].Value)} {(int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture)}" : Spaced(path[(path.LastIndexOf('.') + 1)..]);
    }

    private static string Short(string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length > 60 ? text[..57].TrimEnd() + "…" : text;
    }

    /// <summary>Puts things that are there at once on lines of their own.</summary>
    private static List<StudioItem> Rows(List<StudioItem> items)
    {
        var made = new List<StudioItem>();
        foreach (var track in items.GroupBy(x => x.Track).OrderBy(g => g.Key))
        {
            var free = new List<double>();
            foreach (var item in track.OrderBy(x => x.Start).ThenByDescending(x => x.End))
            {
                // A point in time is drawn as a small mark, so it needs some room too.
                int row = track.Key is StudioTrack.Scenes or StudioTrack.Words or StudioTrack.Music ? 0 : free.FindIndex(end => end <= item.Start + 1e-6);
                if (row < 0) { row = free.Count; free.Add(0); }
                if (row < free.Count) free[row] = Math.Max(item.End, item.Start + 0.12);
                made.Add(item with { Row = row });
            }
        }
        return made;
    }

    /// <summary>The scene shown at a time: its place in the video, and the seconds into it.</summary>
    public (int Place, double Local) At(double time) => _t.At(time);

    /// <summary>
    /// The times that something dragged can jump to: the start and end of every scene, what happens, words, markers, and
    /// the playhead, without what belongs to <paramref name="but"/> itself.
    /// </summary>
    public IReadOnlyList<double> Snaps(StudioItem? but = null, double? playhead = null, bool words = true) =>
        Items.Where(x => x != but && (but?.Path is null || x.Path != but.Path) && (words || x.Track != StudioTrack.Words) && x.Track is not StudioTrack.Music)
            .SelectMany(x => x.Track == StudioTrack.Words ? new[] { x.Start } : new[] { x.Start, x.End }).Concat(playhead is { } p ? new[] { p } : Array.Empty<double>())
            .Where(double.IsFinite).Distinct().OrderBy(x => x).ToList();
}

/// <summary>Jumps to what is near: other things on the timeline first, else whole frames.</summary>
public static class Snap
{
    /// <param name="within">How near something must be, in seconds (a few pixels at the zoom there is).</param>
    public static double To(double time, IReadOnlyList<double> places, double within, double fps, out bool onPlace)
    {
        double best = double.NaN;
        foreach (var p in places) if (Math.Abs(p - time) <= within && !(Math.Abs(best - time) <= Math.Abs(p - time))) best = p;
        onPlace = !double.IsNaN(best);
        return onPlace ? best : Math.Round(time * fps) / fps;
    }
}

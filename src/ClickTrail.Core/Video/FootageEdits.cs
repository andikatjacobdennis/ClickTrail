using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

/// <summary>Changes to the footage scenes of a composition's file: parting and joining them, taking a stretch out, the automatic zooms, cuts and covers, and a part recorded again.</summary>
public static class FootageEdits
{
    private static JsonObject Scene(JsonObject c, int scene) => (JsonObject)((JsonArray)c["scenes"]!)[scene - 1]!;
    private static double? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<double>(out double x) ? x : null;
    private static double Tidy(double t) => Math.Round(t, 3);

    /// <summary>True for a scene that shows a recorded screen.</summary>
    public static bool IsFootage(JsonObject scene) => scene["kind"]?.ToString() == "footage" && scene["footage"] is JsonObject;

    private static readonly string[] Spans = { "cuts", "speedUps", "zooms", "overlays" };

    /// <summary>
    /// Parts the picture of a scene that is split, at a second of its action: the first half shows the recording up to there, the second from there. What lasts over the
    /// split (a zoom, a cover, a faster part) is in both halves. Returns the lists that are done.
    /// </summary>
    internal static IReadOnlyCollection<string> Divide(JsonObject a, JsonObject b, double at)
    {
        var (first, second) = ((JsonObject)a["footage"]!, (JsonObject)b["footage"]!);
        double from = Number(first["from"]) ?? 0;
        first["to"] = Tidy(from + at);
        first.Remove("hold");
        second["from"] = Tidy(from + at);
        Look(first, Looked(first).Select(l => (l.From, Math.Min(l.To, from + at))));
        Look(second, Looked(second).Select(l => (Math.Max(l.From, from + at), l.To)));
        foreach (var name in Spans)
        {
            if (a[name] is not JsonArray before || b[name] is not JsonArray after) continue;
            for (int i = before.Count - 1; i >= 0; i--)
            {
                if (before[i] is not JsonObject x || after[i] is not JsonObject y) continue;
                if (x["at"] is not null && Number(x["at"]) is null) continue;   // it waits for a word: it goes with the word
                double start = Number(x["start"]) ?? 0, end = Number(x["end"]) ?? double.MaxValue;
                // A zoom that is moving out at the split goes on doing so in the second half.
                if (end + (name == "zooms" ? Number(x["ease"]) ?? 0.6 : 0) <= at + 0.02) { after.RemoveAt(i); continue; }
                if (start < at - 0.02)
                {
                    // It is there on both sides. The second half shows it from the start, without coming in again.
                    if (name is "cuts" or "speedUps") x["end"] = Tidy(at); else if (end > at) x.Remove("end");
                    y["start"] = name == "zooms" ? Tidy(Math.Max(start - at, -(Number(y["ease"]) ?? 0.6) - 0.5)) : 0;
                }
                else
                {
                    before.RemoveAt(i);
                    y["start"] = Tidy(start - at);
                }
                if (end < double.MaxValue) y["end"] = Tidy(end - at);
                if (start < at - 0.02) { Way(x, double.MinValue, at, 0); Way(y, at, double.MaxValue, at); }
                else Way(y, double.MinValue, double.MaxValue, at);
            }
            // What waits for a word is left for the rule of words.
            foreach (var half in new[] { a, b }) if (half[name] is JsonArray { Count: 0 }) half.Remove(name);
        }
        if (a["webcam"] is JsonObject camera && camera["moves"] is JsonArray moves && b["webcam"] is JsonObject later && later["moves"] is JsonArray rest)
        {
            for (int i = moves.Count - 1; i >= 0; i--)
            {
                if (moves[i] is not JsonObject x || rest[i] is not JsonObject y || Number(x["at"]) is not { } when) continue;
                if (when >= at) { moves.RemoveAt(i); y["at"] = Tidy(when - at); }
                else
                {
                    // The second half begins the way the last move before it left it.
                    foreach (var key in new[] { "layout", "corner", "size" }) if (y[key] is { } set && later["_" + key] is null) { later[key] = set.DeepClone(); later["_" + key] = true; }
                    rest.RemoveAt(i);
                }
            }
            foreach (var key in new[] { "_layout", "_corner", "_size" }) later.Remove(key);
            if (moves.Count == 0) camera.Remove("moves");
            if (rest.Count == 0) later.Remove("moves");
        }
        return Spans;
    }

    /// <summary>The stretches of its recording a scene was looked through in for private text.</summary>
    private static List<(double From, double To)> Looked(JsonObject footage) => (footage["looked"] as JsonArray)?.OfType<JsonArray>().Where(l => l.Count == 2)
        .Select(l => (Number(l[0]) ?? 0, Number(l[1]) ?? 0)).ToList() ?? new();

    private static void Look(JsonObject footage, IEnumerable<(double From, double To)> stretches)
    {
        var all = new List<(double From, double To)>();
        foreach (var l in stretches.Where(l => l.To > l.From + 0.001).OrderBy(l => l.From))
            if (all.Count > 0 && l.From <= all[^1].To + 0.002) all[^1] = (all[^1].From, Math.Max(all[^1].To, l.To)); else all.Add(l);
        if (all.Count == 0) footage.Remove("looked"); else footage["looked"] = new JsonArray(all.Select(l => (JsonNode)new JsonArray(Tidy(l.From), Tidy(l.To))).ToArray());
    }

    private static bool Hides(JsonObject overlay) => overlay["type"]?.ToString() is "cover" or "blur" && overlay["at"] is null;

    /// <summary>What belongs to the picture of a recording besides its covers, and not to the scene that shows it.</summary>
    private static readonly string[] Picture = { "cuts", "speedUps", "zooms" };

    /// <summary>
    /// What covers private text goes with the part of the recording that moves from one scene to the other as the cut between them is moved. Between scenes that do not follow
    /// each other directly nobody looked: a cover at the border then stays on. When the second goes on where the first ends, what is cut out, plays faster or is zoomed to
    /// goes along as well.
    /// </summary>
    private static void Carry(JsonObject a, JsonObject b, double first, double second, bool goesOn, Action move)
    {
        JsonObject Only(JsonObject s)
        {
            var o = new JsonObject { ["kind"] = "footage", ["footage"] = s["footage"]!.DeepClone() };
            if ((s["overlays"] as JsonArray)?.OfType<JsonObject>().Where(Hides).Select(x => (JsonNode)x.DeepClone()).ToArray() is { Length: > 0 } covers) o["overlays"] = new JsonArray(covers);
            if (goesOn) foreach (var name in Picture) if (s[name] is JsonArray { Count: > 0 } list) o[name] = list.DeepClone();
            return o;
        }
        var (x, y) = (Only(a), Only(b));
        double length = (Number(x["footage"]!["to"]) ?? 0) - (Number(x["footage"]!["from"]) ?? 0);
        double by = Joined(x, y, 1);
        foreach (var o in ((x["overlays"] as JsonArray)?.OfType<JsonObject>() ?? Array.Empty<JsonObject>()).Where(o => Number(o["end"]) is { } e && Math.Abs(e - length) < 0.02 && first > length)) o["end"] = Tidy(Math.Min(first, by));
        foreach (var o in ((y["overlays"] as JsonArray)?.OfType<JsonObject>() ?? Array.Empty<JsonObject>()).ToList())
        {
            double start = Number(o["start"]) ?? 0;
            ((JsonArray)y["overlays"]!).Remove(o);
            o["start"] = Tidy(start <= 0.02 ? Math.Min(by, Math.Max(length, second)) : start + by);
            if (Number(o["end"]) is { } end) o["end"] = Tidy(end + by);
            Add(x, "overlays", o);
        }
        foreach (var name in Picture)
            foreach (var o in ((y[name] as JsonArray)?.OfType<JsonObject>() ?? Array.Empty<JsonObject>()).ToList())
            {
                ((JsonArray)y[name]!).Remove(o);
                foreach (var key in new[] { "start", "end" }) if (Number(o[key]) is { } when) o[key] = Tidy(when + by);
                Add(x, name, o);
            }
        var z = (JsonObject)x.DeepClone();
        Divide(x, (JsonObject)x.DeepClone(), first);
        Divide((JsonObject)z.DeepClone(), z, second);
        move();
        foreach (var (to, from) in new[] { (a, x), (b, z) })
        {
            foreach (var o in ((to["overlays"] as JsonArray)?.OfType<JsonObject>().Where(Hides) ?? Array.Empty<JsonObject>()).ToList()) ((JsonArray)to["overlays"]!).Remove(o);
            foreach (var o in ((from["overlays"] as JsonArray)?.OfType<JsonObject>() ?? Array.Empty<JsonObject>()).ToList()) Add(to, "overlays", (JsonObject)o.DeepClone());
            if (to["overlays"] is JsonArray { Count: 0 }) to.Remove("overlays");
            if (goesOn) foreach (var name in Picture) if (from[name] is JsonArray { Count: > 0 } list) to[name] = list.DeepClone(); else to.Remove(name);
            Look((JsonObject)to["footage"]!, Looked((JsonObject)from["footage"]!));
        }
    }

    /// <summary>What happens at a moment goes to the scene in which that moment is after the cut between two was moved.</summary>
    /// <param name="length">Where the second began, on the clock of the first.</param>
    /// <param name="border">Where it begins now.</param>
    private static void Moments(JsonObject a, JsonObject b, string name, double length, double border)
    {
        var all = new List<(double At, JsonObject Item)>();
        foreach (var (scene, by) in new[] { (a, 0), (b, length) })
        {
            if (scene[name] is not JsonArray list) continue;
            foreach (var o in list.OfType<JsonObject>().ToList()) if (Number(o["at"]) is { } at) { list.Remove(o); all.Add((at + by, o)); }
            if (list.Count == 0) scene.Remove(name);
        }
        foreach (var (at, o) in all.OrderBy(x => x.At))
        {
            bool before = at < border - 1e-6;
            o["at"] = Tidy(before ? at : at - border);
            Add(before ? a : b, name, o);
        }
    }

    /// <summary>
    /// Leaves of the way of a cover or blur what lies between two times, with the places it has got to at both, and counts the times from another moment.
    /// </summary>
    private static void Way(JsonObject overlay, double from, double to, double zero)
    {
        if (overlay["points"] is not JsonArray given || overlay["type"]?.ToString() is not ("cover" or "blur")) return;
        var all = given.OfType<JsonArray>().Where(p => p.Count == 3).Select(p => (X: Number(p[0]) ?? 0, Y: Number(p[1]) ?? 0, At: Number(p[2]) ?? 0)).ToList();
        if (all.Count < 2) return;
        (double X, double Y, double At) Place(double t)
        {
            int k = 1;
            while (k < all.Count - 1 && all[k].At < t) k++;
            var (a, b) = (all[k - 1], all[k]);
            double share = b.At > a.At ? Math.Clamp((t - a.At) / (b.At - a.At), 0, 1) : 1;
            return (Math.Round(a.X + (b.X - a.X) * share, 2), Math.Round(a.Y + (b.Y - a.Y) * share, 2), t);
        }
        var kept = all.Where(p => p.At > from && p.At < to).ToList();
        if (from > double.MinValue) kept.Insert(0, Place(from));
        if (to < double.MaxValue) kept.Add(Place(to));
        Write(overlay, kept.Select(p => p with { At = p.At - zero }).ToList());
    }

    /// <summary>Writes a way: a place that lies on the straight way between its neighbours says nothing, and one that stays needs no way at all.</summary>
    private static void Write(JsonObject overlay, List<(double X, double Y, double At)> way)
    {
        for (int i = way.Count - 2; i > 0; i--)
        {
            var (a, b, c) = (way[i - 1], way[i], way[i + 1]);
            double share = c.At > a.At ? (b.At - a.At) / (c.At - a.At) : 0;
            if (Math.Abs(a.X + (c.X - a.X) * share - b.X) < 0.35 && Math.Abs(a.Y + (c.Y - a.Y) * share - b.Y) < 0.35) way.RemoveAt(i);
        }
        if (way.All(p => p.X == way[0].X && p.Y == way[0].Y))
        {
            (overlay["x"], overlay["y"]) = (Tidy(way[0].X), Tidy(way[0].Y));
            overlay.Remove("points");
            return;
        }
        overlay["points"] = new JsonArray(way.Select(p => (JsonNode)new JsonArray(Tidy(p.X), Tidy(p.Y), Tidy(p.At))).ToArray());
    }

    /// <summary>
    /// Makes two scenes that show parts of one recording one: what lies between them in the recording is a cut. Returns how far the second's times move along.
    /// </summary>
    /// <exception cref="ArgumentException">They do not show parts of one recording, the second later than the first.</exception>
    internal static double Joined(JsonObject a, JsonObject b, int scene)
    {
        var (first, second) = ((JsonObject)a["footage"]!, (JsonObject)b["footage"]!);
        string Name(JsonObject f) => (f["clip"] ?? f["of"])?.ToString() ?? "";
        double from = Number(first["from"]) ?? 0, next = Number(second["from"]) ?? 0;
        if (Name(first) != Name(second) || Number(first["to"]) is not { } to || next < to - 0.02)
            throw new ArgumentException($"Scenes {scene} and {scene + 1} do not show parts of one recording that follow each other, so they cannot be joined.");
        double by = next - from, length = to - from;
        if (Number(first["hold"]) is > 0 and { } held) Add(a, "freezes", new JsonObject { ["at"] = Tidy(length), ["seconds"] = held });
        if (second["to"] is { } end) first["to"] = end.DeepClone(); else first.Remove("to");
        if (second["hold"] is { } hold) first["hold"] = hold.DeepClone(); else first.Remove("hold");
        Look(first, Looked(first).Concat(Looked(second)));
        // What went on over the border is one again; what ended with the first scene still ends there.
        foreach (var name in new[] { "zooms", "overlays", "cuts", "speedUps" })
        {
            if (a[name] is not JsonArray mine) continue;
            // The rest of a zoom's way out belongs to the zoom.
            if (name == "zooms" && b[name] is JsonArray leaving)
                foreach (var y in leaving.OfType<JsonObject>().Where(y => Number(y["end"]) is <= 0.02).ToList())
                    if (mine.OfType<JsonObject>().Any(x => Number(x["end"]) is { } e && Math.Abs(e - length - Number(y["end"])!.Value) < 0.02 && new[] { "x", "y", "width", "height" }.All(k => JsonNode.DeepEquals(x[k], y[k])))) leaving.Remove(y);
            foreach (var x in mine.OfType<JsonObject>().ToList())
            {
                if (x["at"] is not null) continue;
                // What would only have begun after the scene's end was never seen.
                if (Number(x["start"]) >= length - 0.02) { mine.Remove(x); continue; }
                if (Number(x["end"]) is { } stops && stops < length - 0.02) continue;
                var same = (b[name] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(y => (Number(y["start"]) ?? 0) <= 0.02 && next <= to + 0.02 &&
                    new[] { "type", "width", "height", "rate", "text" }.All(k => JsonNode.DeepEquals(x[k], y[k])) && Meet(Last(x), First(y)));
                if (same is null) { x["end"] = Tidy(length); continue; }
                if (same["points"] is not null || x["points"] is not null)
                {
                    var (before, after) = (Places(x, length), Places(same, 0));
                    Write(x, before.Concat(after.Skip(1).Select(p => p with { At = p.At + by })).ToList());
                }
                if (Number(same["end"]) is { } until) x["end"] = Tidy(until + by); else x.Remove("end");
                ((JsonArray)b[name]!).Remove(same);
            }
            if (mine.Count == 0) a.Remove(name);
        }
        // What neither of them shows stays out.
        if (next > to + 0.02) Add(a, "cuts", new JsonObject { ["start"] = Tidy(length), ["end"] = Tidy(by) });
        foreach (var y in (b["overlays"] as JsonArray)?.OfType<JsonObject>() ?? Array.Empty<JsonObject>())
            Way(y, double.MinValue, double.MaxValue, -by);
        if (b["cuts"] is JsonArray cuts)
            foreach (var x in cuts.OfType<JsonObject>().ToList()) { cuts.Remove(x); x["start"] = Tidy((Number(x["start"]) ?? 0) + by); x["end"] = Tidy((Number(x["end"]) ?? 0) + by); Add(a, "cuts", x); }
        b.Remove("cuts");
        b.Remove("footage");
        return by;
    }

    /// <summary>The places of a cover's way (of one that stays: its own, at one moment).</summary>
    private static List<(double X, double Y, double At)> Places(JsonObject o, double at) => o["points"] is JsonArray way && way.Count > 1
        ? way.OfType<JsonArray>().Where(p => p.Count == 3).Select(p => (Number(p[0]) ?? 0, Number(p[1]) ?? 0, Number(p[2]) ?? 0)).ToList()
        : new() { (Number(o["x"]) ?? 0, Number(o["y"]) ?? 0, at) };

    private static (double X, double Y, double At) First(JsonObject o) => Places(o, 0)[0];
    private static (double X, double Y, double At) Last(JsonObject o) => Places(o, 0)[^1];
    private static bool Meet((double X, double Y, double At) a, (double X, double Y, double At) b) => Math.Abs(a.X - b.X) < 0.6 && Math.Abs(a.Y - b.Y) < 0.6;

    private static void Add(JsonObject scene, string list, JsonObject item)
    {
        if (scene[list] is not JsonArray all) scene[list] = all = new JsonArray();
        all.Add(item);
    }

    /// <summary>Takes a stretch out of a scene, in seconds of its action: the picture, the pointer and the recorded sound leave together. A faster part it touches gives way.</summary>
    public static void CutOut(JsonObject scene, double from, double to)
    {
        if (to - from < 0.02) return;
        var cuts = (scene["cuts"] as JsonArray)?.OfType<JsonObject>().Select(x => (From: Number(x["start"]) ?? 0, To: Number(x["end"]) ?? 0)).ToList() ?? new();
        cuts.Add((from, to));
        var whole = new List<(double From, double To)>();
        foreach (var x in cuts.OrderBy(x => x.From))
        {
            if (whole.Count > 0 && x.From <= whole[^1].To + 0.02) whole[^1] = (whole[^1].From, Math.Max(whole[^1].To, x.To));
            else whole.Add(x);
        }
        scene["cuts"] = new JsonArray(whole.Select(x => (JsonNode)new JsonObject { ["start"] = Tidy(x.From), ["end"] = Tidy(x.To) }).ToArray());
        if (scene["speedUps"] is not JsonArray ups) return;
        foreach (var up in ups.OfType<JsonObject>().ToList())
        {
            double a = Number(up["start"]) ?? 0, b = Number(up["end"]) ?? 0;
            if (b <= from || a >= to) continue;
            ups.Remove(up);
            foreach (var (x, y) in new[] { (a, from), (to, b) })
            {
                if (y - x < 0.3) continue;
                var part = (JsonObject)up.DeepClone();
                (part["start"], part["end"]) = (Tidy(x), Tidy(y));
                ups.Add(part);
            }
        }
        if (ups.Count == 0) scene.Remove("speedUps");
    }

    /// <summary>Makes a scene end earlier or later in its recording; past the recording's end, its last picture stays.</summary>
    internal static void End(JsonObject scene, ShownFootage shown, double action, double more)
    {
        var f = (JsonObject)scene["footage"]!;
        double last = Mp4Facts.Of(shown.Recording.Clip)?.Seconds ?? double.MaxValue, to = shown.From + Math.Min(action, shown.Seconds);
        double hold = more > 0 ? shown.Hold : Math.Max(0, action - shown.Seconds);
        if (more > 0) { double room = Math.Max(0, Math.Min(more, last - to)); to += room; hold += more - room; }
        f["to"] = Tidy(to);
        if (hold > 0.02) f["hold"] = Tidy(hold); else f.Remove("hold");
    }

    /// <summary>
    /// Moves the cut between two scenes that show parts of a recording: the first ends, and the second begins, later or earlier. When the second goes on where the first ends,
    /// nothing else changes: what is cut out stays out, and zooms, faster parts, stops, sounds and markers stay where they are in the video, whichever scene that is now in.
    /// Returns by how many seconds of the video it moved.
    /// </summary>
    internal static double Roll(JsonObject a, JsonObject b, double by, CompositionTimeline t, int i)
    {
        if (t.FootageOf(i) is not { } first || t.FootageOf(i + 1) is not { } second)
            throw new ArgumentException("The cut beside a recorded screen moves with \"from\" and \"to\" of its \"footage\": change those.");
        bool follow = string.Equals(first.Recording.Clip, second.Recording.Clip, StringComparison.OrdinalIgnoreCase) && second.From >= first.To - 0.002;
        bool goesOn = follow && first.Hold <= 0 && second.From <= first.To + 0.002;
        double least = StudioLeast - t.Lengths[i], most = t.Lengths[i + 1] - second.Hold - StudioLeast;
        if (!goesOn) least = Math.Max(least, -second.From);
        if (least > most) throw new ArgumentException("These two scenes are too short to move the cut between them.");
        by = Math.Clamp(by, least, most);
        // Where a part is cut out or plays faster, the cut moves further in the recording than in the video.
        double end = by > 0 ? first.Seconds : t.ActionTime(i, t.Lengths[i] + by), gone = by > 0 ? t.ActionTime(i + 1, by) : Math.Max(0, first.Seconds - end);
        double longer = by > 0 ? goesOn ? gone : by : -gone, later = by > 0 ? gone : goesOn ? -gone : by;
        void Move()
        {
            End(a, first, end, Math.Max(0, longer));
            Begin(b, second.From + later, later, by, goesOn ? new[] { "overlays" } : new[] { "cuts", "speedUps", "zooms", "overlays", "freezes", "markers", "sounds" });
        }
        if (goesOn)
        {
            foreach (var name in new[] { "freezes", "markers" }) Moments(a, b, name, first.Seconds, first.Seconds + longer);
            Moments(a, b, "sounds", t.Lengths[i], t.Lengths[i] + by);
        }
        if (follow) Carry(a, b, first.Seconds + longer, second.From + later - first.From, goesOn, Move); else Move();
        return by;
    }

    /// <summary>Makes a scene begin later (or earlier) in its recording; what is timed in it stays where it is in the recording.</summary>
    /// <param name="seen">By how much later in seconds of the video.</param>
    /// <param name="lists">The lists of the scene whose times are moved.</param>
    private static void Begin(JsonObject scene, double from, double later, double seen, string[] lists)
    {
        ((JsonObject)scene["footage"]!)["from"] = Tidy(from);
        foreach (var move in ((scene["webcam"] as JsonObject)?["moves"] as JsonArray)?.OfType<JsonObject>() ?? Array.Empty<JsonObject>())
            if (Number(move["at"]) is { } when) move["at"] = Tidy(Math.Max(0, when - later));
        foreach (var name in lists)
        {
            if (scene[name] is not JsonArray list) continue;
            double by = name == "sounds" ? seen : later;
            foreach (var x in list.OfType<JsonObject>().ToList())
            {
                foreach (var key in new[] { "start", "end", "at" }) if (Number(x[key]) is { } when) x[key] = Tidy(name == "zooms" ? when - by : Math.Max(0, when - by));
                if (x["points"] is JsonArray way) foreach (var p in way.OfType<JsonArray>()) if (p.Count == 3 && Number(p[2]) is { } when) p[2] = Tidy(when - by);
                if (name is "cuts" or "speedUps" && Number(x["end"]) - Number(x["start"]) < 0.05) list.Remove(x);
            }
            if (list.Count == 0) scene.Remove(name);
        }
    }

    private const double StudioLeast = 0.3;

    // ------------------------------------------------------------------ what is worked out for the author

    private static void Set<T>(JsonObject scene, string name, IReadOnlyList<T>? list)
    {
        if (list is not { Count: > 0 }) scene.Remove(name);
        else scene[name] = JsonSerializer.SerializeToNode(list, VideoComposition.Json);
    }

    /// <summary>
    /// Works out the zooms, cuts and faster parts of the footage scenes and writes them into the file as plain settings. A scene that has some of its own keeps them,
    /// unless <paramref name="again"/> asks for new ones. Returns what was done, a line for each scene.
    /// </summary>
    /// <param name="c">The file.</param>
    /// <param name="read">The same composition, read.</param>
    /// <param name="seen">What was seen in a recording's clip.</param>
    /// <param name="voiced">Where a recording's voice speaks.</param>
    /// <param name="which">Only these scenes, from 1; null for all.</param>
    public static IReadOnlyList<string> Tighten(JsonObject c, VideoComposition read, Func<ScreenRecording, WatchedClip?> seen, Func<ScreenRecording, IReadOnlyList<(double Start, double End)>?> voiced,
        RecordingVideoOptions o, bool again, IReadOnlySet<int>? which = null)
    {
        var told = new List<string>();
        var known = new Dictionary<string, (FootagePlan Plan, IReadOnlyList<QuietStretch> Quiet, List<double[]> Typing)>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < read.Scenes.Count; i++)
        {
            if (read.PlaceInFile(i) is not { } number || which is not null && !which.Contains(number) || Footages.Of(read, read.Scenes[i]) is not { } shown || Mp4Facts.Of(shown.Recording.Clip) is not { } facts) continue;
            if (!known.TryGetValue(shown.Recording.Clip, out var made))
            {
                var quiet = QuietFinder.Find(facts.Seconds, Footages.TrackOf(shown.Recording), seen(shown.Recording)?.Changes, voiced(shown.Recording), null, shown.Recording.Typing, o.Quiet);
                var typing = shown.Recording.Typing ?? quiet.Where(q => q.Kind == QuietKind.Typing).Select(q => new[] { q.From, q.To }).ToList();
                known[shown.Recording.Clip] = made = (RecordingVideo.Plan(shown.Recording, facts, read.Pointer), quiet, typing);
            }
            var (was, scene) = (read.Scenes[i], Scene(c, number));
            var now = new Scene { Kind = SceneKind.Footage, Footage = new FootageStretch { From = shown.From, To = shown.To } };
            RecordingVideo.Shape(now, made.Plan, made.Quiet, made.Typing, o, RecordingVideo.Shaped(read, facts), null, seen(shown.Recording)?.Changes);
            var done = new List<string>();
            string Many(int n, string what) => $"{n.ToString(CultureInfo.InvariantCulture)} {what}{(n == 1 ? "" : "s")}";
            bool timed = again || was.Cuts is not { Count: > 0 } && was.SpeedUps.Count == 0;
            if (timed)
            {
                // What is left out is quiet, so no word goes: they only come sooner or later.
                var text = Footages.Speaks(read, i) ? Studio.SpokenText.Of(scene, was, shown.To) : null;
                Set(scene, "cuts", now.Cuts);
                Set(scene, "speedUps", now.SpeedUps);
                text?.Stay();
                if (now.Cuts is { Count: > 0 } cuts) done.Add($"{Many(cuts.Count, "cut")} ({cuts.Sum(x => x.End - x.Start).ToString("0.0", CultureInfo.InvariantCulture)} s left out)");
                if (now.SpeedUps.Count > 0) done.Add($"{Many(now.SpeedUps.Count, "faster part")}");
            }
            if (o.Zooms is not null && (again || was.Zooms.Count == 0))
            {
                Set(scene, "zooms", now.Zooms);
                if (now.Zooms.Count > 0) done.Add(Many(now.Zooms.Count, "zoom"));
            }
            told.Add($"Scene {number.ToString(CultureInfo.InvariantCulture)}: {(done.Count > 0 ? string.Join(", ", done) : timed || was.Zooms.Count == 0 ? "nothing to change" : "keeps what it has")}.");
        }
        return told;
    }

    /// <summary>Writes covers for places that should be hidden into the footage scenes. A place that a scene hides already is left as it is. Returns how many were written.</summary>
    public static int Hide(JsonObject c, VideoComposition read, Func<ScreenRecording, WatchedClip?> seen, bool blur)
    {
        int written = 0;
        for (int i = 0; i < read.Scenes.Count; i++)
        {
            if (read.PlaceInFile(i) is not { } number || Footages.Of(read, read.Scenes[i]) is not { } shown || seen(shown.Recording) is not { } found) continue;
            var scene = Scene(c, number);
            if (found.Looked) Look((JsonObject)scene["footage"]!, new[] { (shown.From, shown.To) });
            foreach (var cover in HiddenCovers.For(found.Hidden, shown.From, shown.To, blur))
            {
                bool Same(Overlay o) => o.Type is OverlayType.Cover or OverlayType.Blur && Math.Abs((o.X ?? 0) - cover.X!.Value) < 12 && Math.Abs((o.Y ?? 0) - cover.Y!.Value) < 12
                    && (o.Width ?? 0) >= cover.Width - 12 && (o.Height ?? 0) >= cover.Height - 12 && o.Start <= cover.Start + 0.1 && (o.End ?? double.MaxValue) >= (cover.End ?? double.MaxValue) - 0.1;
                if (read.Scenes[i].Overlays.Any(Same)) continue;
                Add(scene, "overlays", (JsonObject)JsonSerializer.SerializeToNode(cover, VideoComposition.Json)!);
                written++;
            }
        }
        return written;
    }

    /// <summary>
    /// Puts another recording in the place of a scene's: its picture, pointer and sounds. What was worked out for the old one (cuts, faster parts, zooms, covers and key marks) is
    /// taken out; the words, boxes and arrows stay. Returns what the scene's new recording is called, and how many marks stay that should be looked at.
    /// </summary>
    public static (string Name, int Marks) Retake(JsonObject c, int scene, ScreenRecording recording, double from, double to)
    {
        if (scene < 1 || scene > ((JsonArray)c["scenes"]!).Count) throw new ArgumentException($"There is no scene {scene}.");
        var s = Scene(c, scene);
        if (!IsFootage(s)) throw new ArgumentException($"Scene {scene} shows no recorded screen (\"kind\": \"footage\"), so nothing can be put in its place.");
        if (c["screenRecordings"] is not JsonArray all) c["screenRecordings"] = all = new JsonArray();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (r, n) in all.OfType<JsonObject>().Select((r, n) => (r, n + 1)))
        {
            // With more than one, each needs a name.
            if (r["name"] is null) r["name"] = n == 1 ? "recording" : "recording " + n.ToString(CultureInfo.InvariantCulture);
            names.Add(r["name"]!.ToString());
        }
        string name = "take 2";
        for (int k = 3; !names.Add(name); k++) name = "take " + k.ToString(CultureInfo.InvariantCulture);
        recording.Name = name;
        all.Add(JsonSerializer.SerializeToNode(recording, VideoComposition.Json));
        var f = (JsonObject)s["footage"]!;
        f.Remove("clip");
        f.Remove("pointer");
        f.Remove("looked");
        (f["of"], f["from"], f["to"]) = (name, Tidy(from), Tidy(to));
        foreach (var gone in new[] { "cuts", "speedUps", "zooms", "freezes" }) s.Remove(gone);
        int marks = 0;
        if (s["overlays"] is JsonArray overlays)
        {
            foreach (var o in overlays.OfType<JsonObject>().ToList())
                if (o["type"]?.ToString() is "cover" or "blur" or "keys" || Number(o["start"]) is { } start && start >= to - from) overlays.Remove(o);
                else marks++;
            if (overlays.Count == 0) s.Remove("overlays");
        }
        return (name, marks);
    }
}

public static partial class Footages
{
    /// <summary>
    /// Scenes that are taken into another video bring along the recordings they show, under names that are free there, and how their own video draws the pointer and the camera.
    /// </summary>
    internal static void Carry(VideoComposition from, List<ScreenRecording> into, IEnumerable<Scene> scenes, string prefix)
    {
        var named = new Dictionary<ScreenRecording, string>();
        foreach (var s in scenes)
        {
            if (s.Kind != SceneKind.Footage || s.Footage is not { } f) continue;
            if (from.Pointer is not null) s.Pointer = PointerStyle.Of(s.Pointer, from.Pointer);
            if (from.Webcam is not null) s.Webcam = WebcamLayer.Of(s.Webcam, from.Webcam);
            if (f.Clip is { Length: > 0 } || RecordingOf(from, s) is not { } recording) continue;
            if (!named.TryGetValue(recording, out var name))
            {
                if (into.FirstOrDefault(r => string.Equals(r.Clip, recording.Clip, StringComparison.OrdinalIgnoreCase) && r.Name is { Length: > 0 }) is { } there) name = there.Name!;
                else
                {
                    string wanted = (prefix + (recording.Name ?? "recording")).Trim();
                    name = wanted;
                    for (int k = 2; into.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)); k++) name = $"{wanted} {k.ToString(CultureInfo.InvariantCulture)}";
                    var copy = JsonSerializer.Deserialize<ScreenRecording>(JsonSerializer.Serialize(recording, VideoComposition.Json), VideoComposition.Json)!;
                    copy.Name = name;
                    into.Add(copy);
                }
                named[recording] = name;
            }
            f.Of = name;
        }
    }
}

using System.Text.Json.Nodes;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Studio;

/// <summary>One movement of a thing: a key on the timeline that can be dragged, and its length.</summary>
/// <param name="Move">Which of its moves (from 0).</param>
/// <param name="Start">Seconds into the scene's action.</param>
/// <param name="Values">What it changes, in words ("x 0.2, y 0.7").</param>
/// <param name="Path">Where it is in the file ("scenes[0].elements[1].moves[2]").</param>
public sealed record MoveKey(int Move, double Start, double End, string Values, string Path);

/// <summary>Everything that moves on one line of the key view: an element, an overlay, or the scene's camera.</summary>
/// <param name="From">When it comes (seconds into the scene's action).</param>
/// <param name="To">When it is gone; the end of the scene when it stays.</param>
public sealed record KeyRow(string Name, string Path, double From, double To, IReadOnlyList<MoveKey> Keys, Motion Motion);

/// <summary>A value over time, for a graph: the value and how fast it changes, at even steps.</summary>
public sealed record ValueGraph(MotionValue Value, double From, double To, double[] Values, double[] Speeds)
{
    public double Least => Values.Length == 0 ? 0 : Values.Min();
    public double Most => Values.Length == 0 ? 0 : Values.Max();
}

/// <summary>The moves of a scene's elements, overlays and camera: shown, graphed, dragged and recorded.</summary>
public static class MoveKeys
{
    /// <summary>A line for each thing of the scene that has moves (or could have), in the order of the file.</summary>
    public static IReadOnlyList<KeyRow> Of(CompositionTimeline t, int place)
    {
        var s = t.Composition.Scenes[place];
        if (t.NumberOf(place) is not { } number) return Array.Empty<KeyRow>();
        string at = $"scenes[{number - 1}]";
        double end = t.ActionTime(place, t.Lengths[place]);
        var rows = new List<KeyRow>();
        if (t.Elements(place) is { } plan)
        {
            if (plan.Camera is { } camera && s.Camera?.Moves is { Count: > 0 } moves) rows.Add(new KeyRow(T("Camera"), at + ".camera", 0, end, Keys(camera, moves, at + ".camera"), camera));
            foreach (var p in plan.Items)
                if (s.Elements?.IndexOf(p.Element) is >= 0 and var k)
                    rows.Add(new KeyRow(StudioTimeline.ElementName(p.Element), $"{at}.elements[{k}]", p.Start, Math.Min(end, p.End), Keys(p.Motion, p.Element.Moves ?? new(), $"{at}.elements[{k}]"), p.Motion));
        }
        for (int k = 0; k < s.Overlays.Count; k++)
            if (s.Overlays[k].Moves is { Count: > 0 } moves)
            {
                var motion = Elements.OverlayMotion(s.Overlays[k], t.Heard(place));
                rows.Add(new KeyRow(s.Overlays[k].Text ?? PartNames.Of(s.Overlays[k].Type), $"{at}.overlays[{k}]", s.Overlays[k].Start, s.Overlays[k].End ?? end, Keys(motion, moves, $"{at}.overlays[{k}]"), motion));
            }
        return rows;
    }

    private static List<MoveKey> Keys(Motion motion, IReadOnlyList<ElementMove> moves, string at) =>
        motion.Spans.Take(moves.Count).Select((span, k) => new MoveKey(k, span.Start, span.End, Told(moves[k]), $"{at}.moves[{k}]")).ToList();

    private static string Told(ElementMove m)
    {
        var parts = Enum.GetValues<MotionValue>().Where(v => m[v] is not null).Select(v => $"{Motion.Name(v)} {(m.By && m[v] > 0 ? "+" : "")}{m[v]!.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}").ToList();
        if (m.Path is not null) parts.Add(T("along a way"));
        if (m.Color is { } colour) parts.Add(colour);
        return string.Join(", ", parts);
    }

    /// <summary>The values that a movement changes: those worth a graph.</summary>
    public static IReadOnlyList<MotionValue> Changing(KeyRow row)
    {
        var times = Enumerable.Range(0, 60).Select(k => row.From + (row.To - row.From) * k / 59).Concat(row.Keys.SelectMany(k => new[] { k.Start, (k.Start + k.End) / 2, k.End })).ToList();
        var first = row.Motion.At(times[0]);
        return Enum.GetValues<MotionValue>().Where(v => times.Any(time => Math.Abs(row.Motion.At(time)[v] - first[v]) > 1e-6)).ToList();
    }

    /// <summary>A value and its speed over a stretch of the scene.</summary>
    public static ValueGraph Graph(Motion motion, MotionValue value, double from, double to, int points = 200)
    {
        points = Math.Max(2, points);
        double step = (to - from) / (points - 1), half = Math.Max(1e-4, Math.Min(step, 0.02)) / 2;
        var values = Enumerable.Range(0, points).Select(k => motion.At(from + step * k)[value]).ToArray();
        var speeds = Enumerable.Range(0, points).Select(k => (motion.At(from + step * k + half)[value] - motion.At(from + step * k - half)[value]) / (2 * half)).ToArray();
        return new ValueGraph(value, from, to, values, speeds);
    }

    /// <summary>Puts a move at another time (seconds of the scene's action); a move that starts after the one before it gets a time of its own.</summary>
    public static void Shift(JsonObject c, MoveKey key, double start, HeardWords words)
    {
        if (StudioEdits.Find(c, key.Path) is not JsonObject move) throw new ArgumentException("This move is not in the file any more.");
        move["at"] = StudioEdits.Moment(move["at"], start, words);
    }

    /// <summary>Makes a move longer or shorter.</summary>
    public static void Stretch(JsonObject c, MoveKey key, double seconds)
    {
        if (StudioEdits.Find(c, key.Path) is not JsonObject move) throw new ArgumentException("This move is not in the file any more.");
        int times = move["times"] is JsonValue t && t.TryGetValue<int>(out int n) ? Math.Max(1, n) : 1;
        bool back = move["back"] is JsonValue b && b.TryGetValue<bool>(out bool there) && there;
        move["seconds"] = Math.Round(Math.Clamp(seconds / times / (back ? 2 : 1), 0.02, 600), 3);
    }

    /// <summary>
    /// Adds a move to an element: to these values at this time. When the element has a move that ends just there, its values
    /// are set instead, as a second key at the same place would be.
    /// </summary>
    public static void Set(JsonObject c, KeyRow row, double at, IReadOnlyDictionary<MotionValue, double> values, double seconds = 0.6)
    {
        if (StudioEdits.Find(c, row.Path) is not JsonObject o) throw new ArgumentException("This is not in the file any more.");
        if (o["moves"] is not JsonArray moves) o["moves"] = moves = new JsonArray();
        var there = row.Keys.LastOrDefault(k => Math.Abs(k.End - at) < 0.05);
        JsonObject move;
        if (there is not null && moves[there.Move] is JsonObject old && old["path"] is null && old["by"] is null && old["back"] is null) move = old;
        else
        {
            double start = Math.Max(row.From, at - seconds);
            move = new JsonObject { ["at"] = StudioEdits.Round(start), ["seconds"] = StudioEdits.Round(Math.Max(0.05, at - start)) };
            // In the order of time, so that a move without a time of its own still follows the right one.
            int place = row.Keys.Count(k => k.Start <= start);
            moves.Insert(Math.Min(place, moves.Count), move);
        }
        foreach (var (value, to) in values) move[Motion.Name(value)] = Math.Round(to, 4);
    }

    // ------------------------------------------------------------------ recorded by hand

    /// <summary>
    /// Turns a drag recorded while the video plays into moves that follow it: a straight move from each turning point to
    /// the next, in the time the hand took, never further from the hand than <paramref name="near"/> (shares of the frame).
    /// </summary>
    /// <param name="hand">When (seconds of the scene's action) and where (shares of the frame) the hand was.</param>
    public static JsonArray Recorded(IReadOnlyList<(double At, double X, double Y)> hand, double near = 0.006)
    {
        var moves = new JsonArray();
        var points = Smoothed(hand);
        if (points.Count < 2) return moves;
        var keep = new bool[points.Count];
        keep[0] = keep[^1] = true;
        Split(0, points.Count - 1);
        int last = 0;
        for (int k = 1; k < points.Count; k++)
        {
            if (!keep[k]) continue;
            var (a, b) = (points[last], points[k]);
            last = k;
            if (Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < 1e-4) continue;   // the hand rested: nothing moves
            moves.Add(new JsonObject { ["at"] = Math.Round(a.At, 3), ["seconds"] = Math.Round(Math.Max(0.02, b.At - a.At), 3), ["ease"] = "line", ["x"] = Math.Round(b.X, 4), ["y"] = Math.Round(b.Y, 4) });
        }
        return moves;

        // The point furthest from the straight move becomes a turning point, and so on in both halves.
        void Split(int from, int to)
        {
            if (to - from < 2) return;
            double far = 0;
            int at = -1;
            for (int k = from + 1; k < to; k++)
            {
                double share = (points[k].At - points[from].At) / Math.Max(1e-9, points[to].At - points[from].At);
                double dx = points[from].X + (points[to].X - points[from].X) * share - points[k].X, dy = points[from].Y + (points[to].Y - points[from].Y) * share - points[k].Y;
                if (Math.Sqrt(dx * dx + dy * dy) is var off && off > far) (far, at) = (off, k);
            }
            if (far <= near) return;
            keep[at] = true;
            Split(from, at);
            Split(at, to);
        }
    }

    /// <summary>The hand's way without its trembling, and only where time goes on.</summary>
    private static List<(double At, double X, double Y)> Smoothed(IReadOnlyList<(double At, double X, double Y)> hand)
    {
        var kept = new List<(double At, double X, double Y)>();
        foreach (var p in hand) if (kept.Count == 0 || p.At > kept[^1].At + 1e-6) kept.Add(p);
        return kept.Select((p, k) =>
        {
            if (k == 0 || k == kept.Count - 1) return p;
            var (a, b) = (kept[k - 1], kept[k + 1]);
            return (p.At, (a.X + 2 * p.X + b.X) / 4, (a.Y + 2 * p.Y + b.Y) / 4);
        }).ToList();
    }
}

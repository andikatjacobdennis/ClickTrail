namespace ClickTrail.Core.Video;

/// <summary>How zooms are made from presses. The usual values suit a screen of 1080 lines watched on a computer or a phone.</summary>
public sealed record ZoomRules
{
    /// <summary>The closest it goes: 2.2 shows things a little more than twice as large.</summary>
    public double Most { get; init; } = 2.2;
    /// <summary>A zoom that would show things less than this much larger is not worth a move: what was pressed is large enough.</summary>
    public double Least { get; init; } = 1.3;
    /// <summary>Presses within this many seconds of each other share one zoom, when one shows them all.</summary>
    public double Near { get; init; } = 5;
    /// <summary>The fewest seconds from the start of one move to the start of the next.</summary>
    public double Calm { get; init; } = 3;
    /// <summary>How long it stays after the last press.</summary>
    public double Stay { get; init; } = 1.5;
    /// <summary>How long before a press the picture has arrived.</summary>
    public double Lead { get; init; } = 0.35;
    /// <summary>How long a move takes.</summary>
    public double Ease { get; init; } = 0.7;
}

/// <summary>Zooms worked out from where the pointer pressed and how large the thing it pressed is.</summary>
public static class FootageZooms
{
    /// <summary>Something to look at: when, for how long, and where in the clip.</summary>
    /// <param name="Opens">What was pressed changes much of the picture at once (a window opens or closes): the whole of it is then worth seeing.</param>
    public sealed record Goal(double At, double Until, ViewRect Area, bool Opens = false);

    /// <summary>Marks the presses after which much more of the picture changes than what was pressed.</summary>
    public static List<Goal> Opening(IEnumerable<Goal> goals, IReadOnlyList<PictureChange>? changes)
    {
        var large = PictureChange.Together(changes).Where(c => c.Share >= 0.12).ToList();
        return goals.Select(g => g with { Opens = large.Any(c => c.At > g.Until - 0.02 && c.At < g.Until + 1.2) }).ToList();
    }

    /// <summary>What a recording's presses are about, in the pixels of the clip and the seconds of the recording.</summary>
    /// <param name="f">The recording and its pointer.</param>
    /// <param name="typing">Stretches in which text was typed: what was pressed just before stays in view while it is.</param>
    /// <param name="presses">The presses, when they were not recorded with the pointer (in the clip's pixels).</param>
    public static List<Goal> Goals(FootagePlan f, IReadOnlyList<double[]>? typing = null, IReadOnlyList<PointerPress>? presses = null)
    {
        var goals = new List<Goal>();
        double unit = f.Width / 1920.0;
        foreach (var p in (f.Track is null ? presses ?? Array.Empty<PointerPress>() : f.Presses).Where(p => p.At >= f.Shown.From - 1e-6 && p.At <= f.Shown.To))
        {
            var (x, y) = f.OnClip(p.X, p.Y);
            var area = f.BoundsOf(p) ?? new ViewRect(x - 60 * unit, y - 24 * unit, 120 * unit, 48 * unit);
            // Only the part that is on the screen counts, and the place pressed always does.
            area = Union(Within(area, f.Width, f.Height), new ViewRect(x - 2, y - 2, 4, 4));
            double until = p.Until ?? p.At;
            if (until - p.At > 0.25 && f.Track?.At(until) is { } let) { var (lx, ly) = f.OnClip(let.X, let.Y); area = Union(area, new ViewRect(lx - 2, ly - 2, 4, 4)); }   // a drag: where it ends too
            foreach (var t in typing ?? Array.Empty<double[]>()) if (t[0] >= p.At - 0.2 && t[0] <= until + 2.5) until = Math.Max(until, Math.Min(t[1], until + 30));
            goals.Add(new Goal(p.At, until, area));
        }
        return goals;
    }

    /// <summary>
    /// The zooms for a stretch of a recording, in the recording's own seconds: near presses share one, each has room round what was
    /// pressed, things that are large already get none, and two moves never start sooner after each other than <see cref="ZoomRules.Calm"/>.
    /// </summary>
    /// <param name="goals">What was pressed (see <see cref="Goals"/>), in order.</param>
    /// <param name="width">The clip's width.</param>
    /// <param name="height">The clip's height.</param>
    /// <param name="shape">The width over the height of the part of the frame the screen fills.</param>
    /// <param name="seen">When a second of the recording is seen by the viewer (played faster, or after a cut); null when it plays as it is.</param>
    public static List<Zoom> Plan(IReadOnlyList<Goal> goals, double width, double height, double shape, ZoomRules? rules = null, Func<double, double>? seen = null)
    {
        var r = rules ?? new ZoomRules();
        seen ??= t => t;
        // The whole view, in the frame's shape.
        double vw = Math.Min(width, height * shape), vh = vw / shape;
        double Closer(ViewRect a) => Math.Min(r.Most, Math.Min(vw / Needed(a.Width, vw), vh / Needed(a.Height, vh)));
        static double Needed(double size, double view) => size + 2 * Math.Max(view * 0.07, size * 0.3);
        double Begins(Goal g) => seen(g.At) - r.Lead - r.Ease;

        var groups = new List<Goal>();
        var whole = new ViewRect(0, 0, width, height);
        foreach (var g in goals.OrderBy(g => g.At))
        {
            if (groups.Count > 0 && groups[^1] is var last && seen(g.At) - seen(last.Until) <= r.Near && Union(last.Area, g.Area) is var both && Closer(both) >= r.Least) groups[^1] = new Goal(last.At, Math.Max(last.Until, g.Until), both, g.Opens);
            else groups.Add(g);
        }
        // Two moves too soon after each other become one view of both; when that is nearly everything, the picture simply stays as it is.
        for (int i = 1; i < groups.Count;)
        {
            if (groups[i - 1].Area == whole || Begins(groups[i]) - Begins(groups[i - 1]) >= r.Calm) { i++; continue; }
            // Something that lasts (text is typed there) is worth the move more than what was only pressed just before it: that is seen in the whole picture.
            if (Closer(Union(groups[i - 1].Area, groups[i].Area)) < r.Least && seen(groups[i].Until) - seen(groups[i].At) >= r.Calm)
            {
                groups[i - 1] = groups[i - 1] with { Area = whole };
                i++;
                continue;
            }
            groups[i - 1] = new Goal(groups[i - 1].At, Math.Max(groups[i - 1].Until, groups[i].Until), Union(groups[i - 1].Area, groups[i].Area), groups[i].Opens);
            groups.RemoveAt(i);
            i = Math.Max(1, i - 1);
        }
        var zooms = new List<Zoom>();
        for (int i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            double closer = Closer(g.Area);
            if (closer < r.Least) continue;
            double w = vw / closer, h = vh / closer, x = Math.Clamp(g.Area.X + g.Area.Width / 2 - w / 2, 0, width - w), y = Math.Clamp(g.Area.Y + g.Area.Height / 2 - h / 2, 0, height - h);
            var zoom = new Zoom { Start = Math.Round(g.At - r.Lead - r.Ease, 2), End = Math.Round(g.Until + (g.Opens ? Math.Min(0.4, r.Stay) : r.Stay), 2), X = Math.Round(x), Y = Math.Round(y), Width = Math.Round(w), Height = Math.Round(h), Ease = r.Ease };
            // When the next begins soon, the picture goes straight there instead of back out and in again; and it does not
            // go back out and at once in.
            if (i + 1 < groups.Count && Begins(groups[i + 1]) - seen(zoom.End.Value) < r.Calm)
            {
                double next = groups[i + 1].At - r.Lead - r.Ease;
                bool larger = Closer(groups[i + 1].Area) >= r.Least;
                zoom.End = Math.Round(larger ? next + r.Ease : Math.Max(g.Until + 0.3, Math.Min(zoom.End.Value, next)), 2);
            }
            zooms.Add(zoom);
        }
        return zooms;
    }

    /// <summary>The zooms that show between two seconds of a recording, on the clock of a scene that begins at the first.</summary>
    public static List<Zoom> Slice(IEnumerable<Zoom> zooms, double from, double to) => zooms
        .Where(z => z.Start < to - 0.05 && (z.End ?? double.MaxValue) + z.Ease > from + 0.05)
        .Select(z => new Zoom
        {
            Start = Math.Round(Math.Max(z.Start - from, -z.Ease - 0.5), 2), End = z.End is { } e && e < to - 0.05 ? Math.Round(Math.Max(e - from, -z.Ease + 0.01), 2) : null,
            X = z.X, Y = z.Y, Width = z.Width, Height = z.Height, Ease = z.Ease,
        }).ToList();

    internal static ViewRect Union(ViewRect a, ViewRect b)
    {
        double x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new ViewRect(x, y, Math.Max(a.X + a.Width, b.X + b.Width) - x, Math.Max(a.Y + a.Height, b.Y + b.Height) - y);
    }

    private static ViewRect Within(ViewRect a, double width, double height)
    {
        double x = Math.Clamp(a.X, 0, width), y = Math.Clamp(a.Y, 0, height);
        return new ViewRect(x, y, Math.Clamp(a.X + a.Width, x, width) - x, Math.Clamp(a.Y + a.Height, y, height) - y);
    }
}

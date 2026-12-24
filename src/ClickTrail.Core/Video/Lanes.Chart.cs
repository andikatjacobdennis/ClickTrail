namespace ClickTrail.Core.Video;

/// <summary>
/// Lanes against a time that runs to the right, or downwards where the picture is upright and the words need the room. What
/// happens grows with the line that says "now"; everything stands on one frame, which comes and goes as a whole.
/// </summary>
internal sealed class LaneChart
{
    private readonly FigureSheet _sheet;
    private readonly LaneClock _clock;
    private readonly double _a0, _a1, _c0;

    public Figure Frame { get; }
    public Figure Now { get; }
    public bool Down { get; }
    /// <summary>How much room a lane has across.</summary>
    public double Room { get; }
    public double Total { get; }
    public int Count { get; }
    /// <summary>How long one unit of time is on the sheet.</summary>
    public double Unit => (_a1 - _a0) / Total;
    /// <summary>Where the lanes start and end across.</summary>
    public double Across(double lane) => _c0 + Room * lane;
    public double Along(double value) => _a0 + (_a1 - _a0) * value / Total;

    public static double NameRoom(IEnumerable<string> names, double size = 28) => Math.Min(260, names.Select(n => FigureKit.WidthOf(n, size)).DefaultIfEmpty(0).Max() + 34);

    /// <param name="left">The whole room it may take, with the names and the numbers of the time.</param>
    /// <param name="unit">"ms": written behind the time.</param>
    /// <param name="under">A few small words under each name.</param>
    public LaneChart(FigureSheet sheet, LaneClock clock, double left, double top, double wide, double high, IReadOnlyList<string> names, double total, NumberStyle numbers, string? unit, bool down = false, IReadOnlyList<string>? under = null, string tag = "")
    {
        (_sheet, _clock, Down, Total, Count) = (sheet, clock, down, Math.Max(0.001, total), names.Count);
        double nameRoom = NameRoom(names.Concat(under?.Select(u => u + "  ") ?? Array.Empty<string>()));
        if (down) { (_a0, _a1, _c0) = (top + 46, top + high - 6, left + 58); Room = (wide - 58 - 66) / names.Count; }
        else { (_a0, _a1, _c0) = (left + nameRoom, left + wide - 26, top + 40); Room = (high - 40 - 36) / names.Count; }
        double c1 = _c0 + Room * names.Count;
        string Time(double v) => LaneThreads.Number(v, numbers) + (unit is { Length: > 0 } ? " " + unit : "");

        Frame = sheet.Area(left, top, wide, high, "", "none", "none");
        (Frame.Flat, Frame.Layer, Frame.Name) = (true, -5, tag + "chart");
        if (clock.Shown > 0) Frame.Show(clock.Shown, "fade", 0.5);
        if (double.IsFinite(clock.Gone)) Frame.Hide(clock.Gone, 0.3);
        for (int i = 0; i < names.Count; i++)
        {
            var ground = down ? sheet.Area(Across(i) + 3, _a0, Room - 6, _a1 - _a0, "", "head", "none") : sheet.Area(_a0, Across(i) + 3, _a1 - _a0, Room - 6, "", "head", "none");
            (ground.Flat, ground.Layer, ground.Corner) = (true, -4, 8);
            ground.On(Frame);
            bool two = under is not null && under[i].Length > 0 && !down;
            var name = down ? sheet.Label(Across(i) + Room / 2, top + 20, Room - 8, names[i], Fit(names[i], 27, Room - 12), "ink", "center", "semibold")
                : sheet.Label(left, Across(i) + Room / 2 - (two ? 14 : 0), nameRoom - 8, names[i], Fit(names[i], 28, nameRoom - 12), "ink", "left", "semibold");
            name.On(Frame).Name = $"{tag}lane {names[i]}";
            if (two) sheet.Label(left, Across(i) + Room / 2 + 16, nameRoom - 8, under![i], Fit(under[i], 22, nameRoom - 10), "soft", "left").On(Frame);
        }
        double tick = NetworkFamily.NiceTick(Total, down ? (int)Math.Clamp((_a1 - _a0) / 46, 2, 12) : (int)Math.Clamp((_a1 - _a0) / (unit is { Length: > 0 } ? 84 : 62), 2, 14));
        if (Total >= 3) tick = Math.Max(1, tick);
        for (double v = 0; v <= Total + 1e-6; v += tick)
        {
            var grid = down ? sheet.Line(_c0, Along(v), c1, Along(v), "line", 1.2) : sheet.Line(Along(v), _c0, Along(v), c1, "line", 1.2);
            (grid.Layer, grid.Opacity) = (-3, 0.4);
            grid.On(Frame);
            var number = down ? sheet.Label(left + 48, Along(v), 48, LaneThreads.Number(v, numbers), Fit(LaneThreads.Number(v, numbers), 22, 46), "soft", "right") : sheet.Label(Along(v), c1 + 19, Math.Max(44, tick * Unit - 4), Time(v), 22, "soft", "center");
            number.On(Frame).Name = $"{tag}tick {LaneThreads.Number(v)}";
        }

        // The line that says how far the time is.
        double start = Along(Math.Max(0, clock.Parts.Count > 0 ? clock.Parts[0].V0 : 0));
        Now = down ? sheet.Line(_c0 - 4, start, c1 + 6, start, "ink", 3) : sheet.Line(start, _c0 - 6, start, c1 + 4, "ink", 3);
        (Now.Layer, Now.Name) = (6, tag + "now");
        Now.On(Frame);
        string longest = Time(Total);
        double pillWide = Math.Max(48, FigureKit.WidthOf(longest, 24) + 26);
        if (down) pillWide = Math.Min(62, pillWide);
        var pill = down ? sheet.Box(c1 + 4 + pillWide / 2, start, pillWide, 32, "", "ink", "none", "on-ink", down ? Fit(longest, 23, 56) : 24) : sheet.Box(start, top + 18, pillWide, 34, "", "ink", "none", "on-ink", 24);
        (pill.Shape, pill.Layer, pill.Font, pill.Pad, pill.Name) = ("pill", 7, "bold", 2, tag + "time");
        bool whole = Math.Abs(Total - Math.Round(Total)) < 1e-6;
        pill.Words = t => clock.V(t) is var v && whole ? Time(Math.Floor(v + 1e-6)) : Time(Math.Round(v, 1));
        pill.On(Frame);
        foreach (var p in clock.Parts)
        {
            if (p.V1 <= p.V0) continue;
            foreach (var f in new[] { Now, pill }) if (down) f.YTrack.Set(p.T0, Along(p.V1), p.T1 - p.T0, Ease.Line); else f.XTrack.Set(p.T0, Along(p.V1), p.T1 - p.T0, Ease.Line);
        }
        if (double.IsFinite(clock.Done)) { Now.Fade(clock.Done + 0.3, 0.35, 0.4); }
    }

    private static double Fit(string text, double size, double room) => Math.Min(size, room / Math.Max(1, FigureKit.WidthOf(text, 1)));

    /// <summary>A place on the sheet: a piece of a lane from one moment to another, from here to there across it.</summary>
    public (double X, double Y, double W, double H) Place(double lane, double from, double to, double c0, double c1)
    {
        double a0 = Along(from), a1 = Along(to), s = Across(lane);
        return Down ? (s + (c0 + c1) / 2, (a0 + a1) / 2, c1 - c0, a1 - a0) : ((a0 + a1) / 2, s + (c0 + c1) / 2, a1 - a0, c1 - c0);
    }

    /// <summary>A bar that grows with the time; null when the time never gets there.</summary>
    public Figure? Bar(int lane, double from, double to, double c0, double c1, string fill, string edge, string name, double thick = 2, double gap = 1.5)
    {
        double at = _clock.T(from);
        if (double.IsInfinity(at) || _clock.Reached <= from + 1e-9) return null;
        double inset = Math.Min(gap / Unit, (to - from) * 0.2), a = from + inset, b = to - inset;
        var p = Place(lane, a, a + 0.5 / Unit, c0, c1);
        var bar = _sheet.Box(p.X, p.Y, Math.Max(0.5, p.W), Math.Max(0.5, p.H), "", fill, edge);
        (bar.Thick, bar.Corner, bar.Flat, bar.Name) = (thick, 7, true, name);
        bar.On(Frame);
        double begins = _clock.T(a);
        bar.Show(Math.Max(0.01, double.IsInfinity(begins) ? at : begins), "none");
        foreach (var part in _clock.Parts)
        {
            double v0 = Math.Max(a, part.V0), v1 = Math.Min(b, part.V1);
            if (v1 <= v0 + 1e-9) continue;
            double t0 = part.T0 + (v0 - part.V0) / (part.V1 - part.V0) * (part.T1 - part.T0), t1 = part.T0 + (v1 - part.V0) / (part.V1 - part.V0) * (part.T1 - part.T0);
            var q = Place(lane, a, v1, c0, c1);
            if (Down) { bar.YTrack.Set(t0, q.Y, t1 - t0, Ease.Line); bar.HTrack.Set(t0, q.H, t1 - t0, Ease.Line); }
            else { bar.XTrack.Set(t0, q.X, t1 - t0, Ease.Line); bar.WTrack.Set(t0, q.W, t1 - t0, Ease.Line); }
        }
        return bar;
    }

    /// <summary>Words on a bar, once it has grown far enough to carry them; on two lines where that lets them be bigger.</summary>
    /// <param name="least">Words that would have to be smaller than this are left out.</param>
    public Figure? Words(int lane, double from, double to, double c0, double c1, string text, string ink = "ink", double size = 25, string font = "semibold", string? name = null, double least = 12)
    {
        if (text.Length == 0) return null;
        var p = Place(lane, from, to, c0, c1);
        double One(string s) => Math.Min(size, (p.W - 10) / Math.Max(1, FigureKit.WidthOf(s, 1)));
        (string says, double letters, int lines) = (text, Math.Min(One(text), p.H / 1.4), 1);
        if (letters < size - 0.5 && text.Contains(' '))
        {
            var cuts = Enumerable.Range(1, text.Length - 1).Where(i => text[i] == ' ').Select(i => text[..i] + "\n" + text[(i + 1)..]).OrderBy(s => s.Split('\n').Max(l => l.Length)).First();
            double two = Math.Min(One(cuts.Split('\n').OrderByDescending(l => l.Length).First()), p.H / 2.7);
            if (two > letters + 0.4) (says, letters, lines) = (cuts, two, 2);
        }
        if (letters < least) return null;
        double needs = Down ? letters * 0.7 * lines : FigureKit.WidthOf(says.Split('\n').OrderByDescending(l => l.Length).First(), letters) / 2 + 2, middle = Down ? p.Y : p.X;
        double shown = _clock.T(Math.Min(to - 1.5 / Unit, (middle + needs - _a0) / Unit));
        if (double.IsInfinity(shown)) return null;
        var words = _sheet.Label(p.X, p.Y, Math.Max(20, p.W - 2), says, letters, ink, "center", font, lines).Show(Math.Max(0.01, shown), "fade", 0.2);
        (words.Layer, words.Name) = (2, name ?? $"says {text}");
        words.On(Frame);
        return words;
    }

    /// <summary>A bar with its words.</summary>
    public (Figure? Bar, Figure? Words) Block(LaneBlock b, double c0, double c1, string text, string fill, string edge, string ink = "ink", bool dashed = false, double size = 25, double least = 12)
    {
        var bar = Bar(b.Lane, b.From, b.To, c0, c1, fill, edge, $"{b.Kind} {b.Lane + 1} at {LaneThreads.Number(b.From)}");
        if (bar is null) return (null, null);
        bar.Dashed = dashed;
        return (bar, Words(b.Lane, b.From, b.To, c0, c1, text, ink, size, least: least));
    }
}

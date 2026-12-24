using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>Arrows over the code: calls and returns, an error on its way up, and which class uses which.</summary>
internal sealed partial class EditorDrawing
{
    /// <summary>Lines that belong to the step before and go when the next one starts.</summary>
    private readonly List<Figure> _ways = new();

    private void ForgetUses(double at)
    {
        foreach (var w in _ways) w.Hide(at, 0.25);
        _ways.Clear();
        foreach (var d in _rows.Values) d.Behind = 0;
    }

    /// <summary>A line through points, its corners rounded, with an arrow's head at its end.</summary>
    private Figure Way(Figure on, IReadOnlyList<(double X, double Y)> points, string colour, double thick, bool dashed = false, bool head = true, double from = 12)
    {
        var way = points.Where((p, i) => i == 0 || Math.Abs(p.X - points[i - 1].X) + Math.Abs(p.Y - points[i - 1].Y) > 0.5).ToList();
        var data = new StringBuilder();
        data.Append(CultureInfo.InvariantCulture, $"M{way[0].X:0.#},{way[0].Y:0.#}");
        for (int i = 1; i < way.Count; i++)
        {
            var (x, y) = way[i];
            if (i == way.Count - 1) { data.Append(CultureInfo.InvariantCulture, $" L{x:0.#},{y:0.#}"); break; }
            (double X, double Y) before = way[i - 1], after = way[i + 1];
            double a = Math.Abs(x - before.X) + Math.Abs(y - before.Y), b = Math.Abs(after.X - x) + Math.Abs(after.Y - y), r = Math.Min(from, Math.Min(a, b) / 2);
            (double X, double Y) enter = (x + Math.Sign(before.X - x) * r, y + Math.Sign(before.Y - y) * r), leave = (x + Math.Sign(after.X - x) * r, y + Math.Sign(after.Y - y) * r);
            data.Append(CultureInfo.InvariantCulture, $" L{enter.X:0.#},{enter.Y:0.#} Q{x:0.#},{y:0.#} {leave.X:0.#},{leave.Y:0.#}");
        }
        var f = _sheet.Lines(data.ToString(), colour, "none", thick).On(on);
        (f.Layer, f.Dashed, f.Name) = (5, dashed, "way");
        if (head && way.Count > 1)
        {
            // The head is a figure of its own, so that a dashed line has a whole one.
            (double X, double Y) tip = way[^1], tail = way[^2];
            double far = Math.Max(1e-6, Math.Sqrt((tip.X - tail.X) * (tip.X - tail.X) + (tip.Y - tail.Y) * (tip.Y - tail.Y))), ux = (tip.X - tail.X) / far, uy = (tip.Y - tail.Y) / far, s = 9 + thick * 1.6;
            var h = _sheet.Lines(FormattableString.Invariant($"M{tip.X - ux * s - uy * s * 0.6:0.#},{tip.Y - uy * s + ux * s * 0.6:0.#} L{tip.X:0.#},{tip.Y:0.#} L{tip.X - ux * s + uy * s * 0.6:0.#},{tip.Y - uy * s - ux * s * 0.6:0.#}"), colour, "none", thick).On(on);
            (h.Layer, h.Name) = (5, "head");
            _ways.Add(h);
        }
        _ways.Add(f);
        return f;
    }

    /// <summary>A way draws itself; its head comes at the end.</summary>
    private double DrawWay(Figure way, double at, double seconds)
    {
        way.Show(at, "draw", seconds);
        int i = _ways.IndexOf(way);
        if (i > 0 && _ways[i - 1].Name == "head") _ways[i - 1].Show(at + seconds * 0.85, "fade", 0.15);
        return at + seconds;
    }

    /// <summary>What a step leaves behind the lines: an arrow stops in front of what will stand there, too.</summary>
    private IReadOnlyDictionary<int, string> _coming = new Dictionary<int, string>();

    /// <summary>Where a line's words end, with what stands behind them now and after this step.</summary>
    private double Right(Drawn d)
    {
        double words = _codeLeft + d.Now.Length * _letter, right = words;
        foreach (var text in new[] { d.ValueText, _coming.GetValueOrDefault(d.Id) })
            if (text is not null) right = Math.Max(right, words + 1.6 * _letter + PlateWide(text));
        if (d.Fold is { } fold) right = Math.Max(right, words + 1.4 * _letter + fold.W);
        return Math.Max(right, d.Behind) + 10;
    }

    /// <summary>Room for a line that runs up or down: right of every line of code it passes.</summary>
    private double Lane(int file, double y1, double y2)
    {
        double most = 0;
        foreach (var d in _rows.Values)
            if (d.File == file && d.Seen > 0.1 && d.Y >= Math.Min(y1, y2) - 1 && d.Y <= Math.Max(y1, y2) + 1) most = Math.Max(most, Right(d));
        return Math.Max(most + 8, Math.Min(most + 24, _w - 16 - (_map ? 64 : 0)));
    }

    /// <summary>
    /// From one line to another: beside the code when both are in one file; else up to the other file's tab, which comes to the
    /// front, and from there down to the line. Says when it has arrived.
    /// </summary>
    private double Jump(int from, int to, double at, string colour, bool dashed)
    {
        Drawn a = _rows[from], b = _rows[to];
        if (from == to) return at;
        if (a.File == b.File)
        {
            double lane = Lane(a.File, a.Y, b.Y);
            // Of several on the way up, the one that is drawn now is the one to look at.
            foreach (var w in _ways.Where(w => w.Name is "way" or "head")) w.Fade(at, 0.3, 0.3);
            DrawWay(Way(_pages[a.File].Paper, new[] { (Right(a), a.Y), (lane, a.Y), (lane, b.Y), (Right(b), b.Y) }, colour, 3, dashed), at, 0.55);
            return at + Math.Max(0.6, 0.25 + Scroll(a.File, new[] { to }, at + 0.25));
        }
        double gap = _bar + 6, tab = _tabs[b.File].X, y = a.Y - _pages[a.File].Scroll, lane1 = Lane(a.File, a.Y, _viewTop + _pages[a.File].Scroll);
        var up = Way(_window, new[] { (Right(a), y), (lane1, y), (lane1, gap), (tab, gap), (tab, _bar - 4) }, colour, 3, dashed, true, 8);
        double t = DrawWay(up, at, 0.6);
        Front(b.File, t);
        foreach (var w in _ways) w.Hide(t + 0.15, 0.2);
        _ways.Clear();
        Scroll(b.File, new[] { to }, t);
        y = b.Y - _pages[b.File].Scroll;
        double lane2 = Lane(b.File, b.Y, _viewTop + _pages[b.File].Scroll);
        DrawWay(Way(_window, new[] { (tab, gap), (lane2, gap), (lane2, y), (Right(b), y) }, colour, 3, dashed, true, 8), t + 0.35, 0.5);
        return t + 0.85;
    }

    private static int IndexOfWord(string text, string word)
    {
        for (int i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.Ordinal))
            if ((i == 0 || !char.IsLetterOrDigit(text[i - 1])) && (i + word.Length >= text.Length || !char.IsLetterOrDigit(text[i + word.Length]))) return i;
        return -1;
    }

    /// <summary>A ring round a word of a line, for as long as the step takes.</summary>
    private void Ring(Drawn d, string word, double at, string colour)
    {
        int letter = IndexOfWord(d.Now, word);
        if (letter < 0) return;
        var ring = _sheet.Area(_codeLeft + letter * _letter - 5, d.Row.Y - _lh * 0.42, word.Length * _letter + 10, _lh * 0.84, "", "none", colour).On(d.Row);
        (ring.Corner, ring.Thick, ring.Layer, ring.Name) = (7, 2.5, 4, "ring " + word);
        ring.Show(at, "fade", 0.2);
        _ways.Add(ring);
    }

    /// <summary>A method that waits for the one it called: a hollow arrow stays on its line.</summary>
    private void Wait(int row, double at)
    {
        var page = _pages[_rows[row].File];
        if (page.Waiting.ContainsKey(row)) return;
        var hollow = ArrowShape(_rows[row].Y, true).On(page.Paper);
        hollow.Name = "waiting";
        hollow.Show(at, "fade", 0.2);
        page.Waiting[row] = hollow;
    }

    private void Waits(int row, double at)
    {
        if (_pages[_rows[row].File].Waiting.Remove(row, out var hollow)) hollow.Hide(at, 0.2);
    }

    private double Call((int From, int To, string Method) c, EditorState before, EditorState after, double at)
    {
        int from = _rows[c.From].File, to = _rows[c.To].File;
        string word = c.Method[(c.Method.LastIndexOf('.') + 1)..];
        Ring(_rows[c.From], IndexOfWord(_rows[c.From].Now, word) >= 0 ? word : c.Method.Split('.')[0], at, WarnInk);
        double t = at + 0.35, done = Jump(c.From, c.To, t, WarnInk, false);
        Wait(c.From, t + 0.1);
        if (from != to) Arrow(from, null, t + 0.1);
        Arrow(to, c.To, from == to ? t + 0.2 : done - 0.35);
        Follow(after, before, t + 0.3);
        return done + 0.1;
    }

    private double Return((int From, int To, string? Value) r, EditorState before, EditorState after, double at)
    {
        int from = _rows[r.From].File, to = _rows[r.To].File;
        // What stood behind the call goes when something else will stand there, so that the way back ends in front of that.
        if (_rows[r.To] is { Value: { } old } d && d.ValueText != after.Ran.GetValueOrDefault(r.To)) { old.Hide(at, 0.2); (d.Value, d.ValueText) = (null, null); }
        double done = Jump(r.From, r.To, at, WarnInk, true);
        if (from != to) Arrow(from, null, at + 0.1);
        Waits(r.To, done - 0.35);
        Arrow(to, r.To, from == to ? at + 0.2 : done - 0.35);
        Follow(after, before, at + 0.3);
        return done + 0.1;
    }

    // ------------------------------------------------------------------ an error on its way up

    private double Throw((int From, string Error, IReadOnlyList<EditorFrame> Passed, int? Caught) e, EditorState before, EditorState after, double at)
    {
        void Trouble(int row, double when)
        {
            var d = _rows[row];
            var band = _sheet.Box(_w / 2, d.Row.Y, _w, _lh, "", BadInk, "none").On(d.Row);
            (band.Corner, band.Opacity, band.Layer, band.Name) = (0, 0.22, 0, "trouble");
            band.Show(when, "fade", 0.2);
            _ways.Add(band);
        }
        var raised = _rows[e.From];
        var chip = Snug(raised, raised.Now.Length + 1.6 + (raised.ValueText is { } value ? PlateWide(value) / _letter + 1 : 0), e.Error, "#FECACA", "error", "cross", "#43202A").Plate;
        chip.Show(at, "pop", 0.3);
        _ways.Add(chip);
        raised.Behind = chip.X + chip.W / 2;
        Trouble(e.From, at);
        double t = at + 0.7;
        ErrorOnStack(e.Error, before.Stack.Count - 1, t - 0.4);
        int row_ = e.From;
        for (int i = 0; i < e.Passed.Count; i++)
        {
            int depth = before.Stack.Count - 1 - i;
            t = NoHandler(depth, t);
            // The line the call was made on is where the error comes out.
            int? next = depth > 0 ? before.Stack[depth - 1].Row : null;
            if (next is not { } to) continue;
            int from = _rows[row_].File, target = _rows[to].File;
            double done = Jump(row_, to, t, BadInk, false);
            if (from != target) Arrow(from, null, t + 0.1);
            Waits(to, done - 0.35);
            Arrow(target, to, from == target ? t + 0.2 : done - 0.35);
            Trouble(to, done - 0.1);
            FollowFrames(before with { Stack = before.Stack.Take(depth).ToList(), Arrow = to, Front = target }, t + 0.2);
            ErrorDown(depth - 1, t + 0.2);
            row_ = to;
            t = done + 0.5;
        }
        if (e.Caught is { } handler)
        {
            var d = _rows[handler];
            var good = Snug(d, d.Now.Length + 1.6, "caught here", "#BBF7D0", "caught", "tick", "#14432A").Plate;
            d.Behind = good.X + good.W / 2;
            double done = Jump(row_, handler, t, GoodInk, false);
            Arrow(d.File, handler, t + 0.2);
            good.Show(done, "pop", 0.3);
            _ways.Add(good);
            Follow(after, before, t + 0.3);
            CaughtOnStack(after.Stack.Count - 1, done);
            return done + 0.5;
        }
        Arrow(_rows[row_].File, null, t);
        Follow(after, before, t);
        StoppedOnStack(t);
        return t + 0.5;
    }

    // ------------------------------------------------------------------ which class uses which

    private const int MostWays = 5;
    private static readonly string[] Pairs = { "#7DD3FC", "#F9A8D4", "#FCD34D", "#86EFAC", "#C4B5FD" };

    private static string Times(CodeUse u) => u.Style == EdgeStyle.Uses ? u.Count == 1 ? "1 use" : $"{u.Count} uses" : u.Style == EdgeStyle.Inherits ? "inherits" : "implements";
    private static double Thick(int count) => Math.Min(9, 2.4 + (Math.Max(1, count) - 1) * 1.3);

    /// <summary>From every place where a class is named or called, a line beside the code to where that class is written.</summary>
    private double Uses(EditorState s, double at)
    {
        var reader = _walk.ReaderOf(s);
        int file = s.Front;
        var page = _pages[file];
        double Y(int line) => page.Places[s.Files[file][line - 1].Id];
        bool Seen(int line) => !s.Files[file][line - 1].Hidden;
        var here = reader.Uses.Where(u => (s.Uses == "true" || s.Uses == "True" || u.From == s.Uses) && u.Places.Count > 0 && u.Places[0].File == file)
            .Select(u => (Use: u, To: reader.Classes.First(c => c.Name == u.To))).Where(x => x.To.File == file && Seen(x.To.From))
            .Select(x => (x.Use, Line: x.To.From, Places: x.Use.Places.Where(p => Seen(p.Line)).ToList())).Where(x => x.Places.Count > 0)
            .OrderBy(x => x.Places.Max(p => Math.Abs(p.Line - x.Line))).ToList();
        if (here.Count == 0) return at;
        if (here.Count > MostWays)
        {
            _notes.Add($"\"uses\" would draw {here.Count} arrows over the code; the first {MostWays} are drawn. Name one class (\"uses\": \"{here[0].Use.From}\").");
            here = here.Take(MostWays).ToList();
        }
        // A pair keeps its colour from step to step, and two ways at one line stand one under the other.
        var pairs = reader.Uses.Where(u => u.Places.Count > 0 && u.Places[0].File == file).ToList();
        double Level(int i, int n)
        {
            var both = Enumerable.Range(0, here.Count).Where(j => here[j].Line == n || here[j].Places.Any(p => p.Line == n)).ToList();
            return Y(n) + (both.IndexOf(i) - (both.Count - 1) / 2.0) * Math.Min(14, _lh / (both.Count + 1));
        }
        var rows = here.SelectMany(x => x.Places.Select(p => p.Line).Append(x.Line)).Distinct().Select(n => s.Files[file][n - 1].Id).ToList();
        double t = at + Scroll(file, rows, at), lane = 0;
        var labels = new List<(double Left, double Top, double Right, double Bottom)>();
        for (int i = 0; i < here.Count; i++)
        {
            var (use, line, places) = here[i];
            string colour = Pairs[pairs.IndexOf(use) % Pairs.Length];
            double to = Level(i, line), first = Math.Min(to, places.Min(p => Y(p.Line))), last = Math.Max(to, places.Max(p => Y(p.Line)));
            lane = Math.Min(Math.Max(Lane(file, first, last) + 8, i == 0 ? 0 : lane + 60), _w - 20 - (_map ? 64 : 0));
            double thick = use.Style == EdgeStyle.Uses ? Thick(use.Count) : 2.4;
            foreach (var p in places)
            {
                var d = _rows[s.Files[file][p.Line - 1].Id];
                var under = _sheet.Line(_codeLeft + p.Letter * _letter, d.Row.Y + _lh * 0.4, _codeLeft + (p.Letter + p.Length) * _letter, d.Row.Y + _lh * 0.4, colour, 3).On(d.Row);
                (under.Layer, under.Name) = (4, "use of " + use.To);
                under.Show(t, "draw", 0.2);
                _ways.Add(under);
            }
            // The way from the farthest place carries the head; the nearer ones join it. Lines of one row join once.
            var far = places.OrderByDescending(p => Math.Abs(Y(p.Line) - to)).First();
            double End(int n) => Right(_rows[s.Files[file][n - 1].Id]);
            foreach (int n in places.Select(p => p.Line).Distinct().Where(n => n != far.Line && n != line))
                DrawWay(Way(page.Paper, new[] { (End(n), Level(i, n)), (lane, Level(i, n)) }, colour, thick, use.Style != EdgeStyle.Uses, false), t + 0.2, 0.25);
            var trunk = Way(page.Paper, new[] { (End(far.Line), Level(i, far.Line)), (lane, Level(i, far.Line)), (lane, to), (End(line), to) }, colour, thick, use.Style != EdgeStyle.Uses);
            trunk.Name = $"use {use.From} {use.To}";
            DrawWay(trunk, t + 0.2, 0.6);
            // Its count stands on the way, beside a line that is short enough and away from the counts of the others.
            string says = Times(use);
            double w = FigureKit.WidthOf(says, 20) + 22, x = lane, y = (first + last) / 2, middle = y;
            bool Free(double cx, double cy) => !labels.Any(l => l.Left < cx + w / 2 && l.Right > cx - w / 2 && l.Top < cy + 19 && l.Bottom > cy - 19);
            var beside = s.Files[file].Where(r => !r.Hidden).Select(r => _rows[r.Id]).Where(d => d.Y > first + _lh * 0.6 && d.Y < last - _lh * 0.6 && Right(d) < lane - w / 2 && Free(lane, d.Y)).OrderBy(d => Math.Abs(d.Y - middle)).FirstOrDefault();
            if (beside is not null) y = beside.Y;
            else
            {
                x = Math.Min(lane + w / 2 + 8, _w - (_map ? 64 : 0) - w / 2 - 6);
                while (!Free(x, y)) y += 38;
            }
            labels.Add((x - w / 2, y - 18, x + w / 2, y + 18));
            var label = _sheet.Box(x, y, w, 36, says, "window", colour, colour, 20).On(page.Paper);
            (label.Corner, label.Pad, label.Thick, label.Layer, label.Name) = (8, 6, 1.5, 6, $"times {use.From} {use.To}");
            label.Show(t + 0.6, "fade", 0.25);
            _ways.Add(label);
            t += 0.55;
        }
        return t + 0.5;
    }
}

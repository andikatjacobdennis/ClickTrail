using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>What stands beside the code: watch, call stack, tests, comments, classes and resources; and the output under it.</summary>
internal sealed partial class EditorDrawing
{
    private const double Gap = 26;

    private sealed class Side
    {
        public required string Name { get; init; }
        /// <summary>The height it needs, the most it makes use of, and whether it takes what is left over.</summary>
        public double Wants { get; init; }
        public double Most { get; init; }
        public bool Stretches { get; init; }
        public double Left { get; set; }
        public double Top { get; set; }
        public double W { get; set; }
        public double H { get; set; }
    }

    private readonly List<Side> _sides = new();
    private double _panelsW, _watchName, _watchValue, _watchWas;

    private const double WatchRow = 46, FrameHigh = 54, FrameGap = 8, TestRow = 46, Head = 54, CardText = 25;

    // ------------------------------------------------------------------ where they stand

    /// <summary>Which panels there are, how wide the column of them is, and how high it wants to be.</summary>
    private void PlacePanels(double full, out double codeMost, out double columnH)
    {
        var states = _walk.States;
        static double Code(double letters, double size) => letters * size * FigureKit.CodeLetter;
        static double Longest(IEnumerable<string> words) => words.Select(w => w.Length).DefaultIfEmpty(0).Max();
        var frames = states.SelectMany(s => s.Stack).ToList();
        double wide = 0;
        void Add(string name, double wants, double most, double w, bool stretches = false)
        {
            _sides.Add(new Side { Name = name, Wants = wants, Most = Math.Max(wants, most), Stretches = stretches });
            wide = Math.Max(wide, w);
        }
        if (_stack)
        {
            int high = states.Max(s => s.Stack.Count) + (_walk.Moves.Any(m => m.Thrown is not null) ? 1 : 0);
            Add("stack", Head + high * (FrameHigh + FrameGap) + 10, Head + high * 74 + 10, Code(Longest(frames.Select(f => f.Method)), 23) + 250);
        }
        if (_watch)
        {
            int rows = Math.Max(1, frames.Max(f => f.Values.Count));
            _watchName = Math.Max(110, Code(Longest(frames.SelectMany(f => f.Values).Select(v => v.Name)), 24) + 30);
            _watchValue = Code(Longest(frames.SelectMany(f => f.Values).Select(v => v.Value)), 24) + 30;
            _watchWas = Longest(frames.SelectMany(f => f.Values).Select(v => v.Was is null ? "" : "was " + v.Was)) * 20 * 0.52 + 6;
            Add("watch", Head + rows * WatchRow + 12, Head + rows * 62 + 12, 52 + _watchName + _watchValue + _watchWas);
        }
        if (_tests)
        {
            double fixedH = Head + (_e.TestFirst ? 72 : 0) + (_cover ? 50 : 0) + 12;
            Add("tests", fixedH + _e.Tests.Count * TestRow, fixedH + _e.Tests.Count * 60, Math.Max(_e.TestFirst ? 530 : 0, Longest(_e.Tests.Select(t => t.Name)) * 23 * 0.52 + 200));
        }
        if (_classes) Add("classes", (_classGraph = ClassGraph()).High(_tall ? 960 : 560, _tall ? 240 : 340), 900, 560, true);
        if (_resources) Add("resources", (_resourceGraph = ResourceGraph()).High(_tall ? 960 : 560, _tall ? 240 : 340), 900, 560, true);
        if (_remarks)
        {
            double inner = (_tall ? 960 : 600) - 84;
            double high = Head + states[^1].Remarks.Max(r => CardHigh(r, inner) + (r.Answer is null ? 0 : AnswerHigh(r, inner))) + 20;
            Add("remarks", high, high, 600, true);
        }
        columnH = 0;
        codeMost = full;
        if (_sides.Count == 0) return;
        if (_tall)
        {
            _panelsW = 960;
            codeMost = Math.Max(440, full - Rows().Sum(row => Gap + row.Max(s => s.Wants)));
            return;
        }
        _panelsW = Math.Clamp(wide, 400, 620);
        columnH = _sides.Sum(s => s.Wants) + Gap * (_sides.Count - 1);
        // With a little less air a full column still fits.
        if (columnH > full && columnH - full < 90) columnH = full;
    }

    /// <summary>In an upright frame small panels stand side by side, two in a row.</summary>
    private List<List<Side>> Rows()
    {
        var rows = new List<List<Side>>();
        foreach (var s in _sides)
        {
            bool small = s.Name is "stack" or "watch";
            if (small && rows.Count > 0 && rows[^1].Count == 1 && rows[^1][0].Name is "stack" or "watch") rows[^1].Add(s);
            else rows.Add(new() { s });
        }
        return rows;
    }

    private double PanelsUnder(double codeH, double full)
    {
        double y = codeH;
        var rows = Rows();
        double spare = Math.Max(0, full - codeH - rows.Sum(r => Gap + r.Max(s => s.Wants)));
        int open = rows.Count(r => r.Any(s => s.Stretches && s.Most > s.Wants));
        foreach (var row in rows)
        {
            y += Gap;
            double h = row.Max(s => s.Wants) + (row.Any(s => s.Stretches && s.Most > s.Wants) ? Math.Min(spare / open, 160) : 0), w = (960 - Gap * (row.Count - 1)) / row.Count;
            for (int i = 0; i < row.Count; i++) (row[i].Left, row[i].Top, row[i].W, row[i].H) = (i * (w + Gap), y, w, h);
            y += h;
        }
        return y;
    }

    /// <summary>
    /// Beside the code, one under the other: a diagram takes what is left over, a list grows a little and then stays as high
    /// as it needs to be, so that no panel is a large empty box.
    /// </summary>
    private void FitPanels(double total)
    {
        if (_sides.Count == 0) return;
        double spare = total - _sides.Sum(s => s.Wants) - Gap * (_sides.Count - 1), y = 0;
        int open = _sides.Count(s => s.Stretches);
        double grow = _sides.Sum(s => s.Most - s.Wants), share = open > 0 || grow <= 0 ? 0 : Math.Clamp(spare / grow, 0, 1);
        foreach (var s in _sides)
        {
            double h = s.Wants + (spare < 0 ? spare / _sides.Count : s.Stretches ? spare / open : (s.Most - s.Wants) * share);
            (s.Left, s.Top, s.W, s.H) = (_w + Gap, y, _panelsW, h);
            y += h + Gap;
        }
    }

    private Side? Of(string name) => _sides.FirstOrDefault(s => s.Name == name);

    private Figure PanelBox(Side s, string title, string icon)
    {
        var box = _sheet.Area(s.Left, s.Top, s.W, s.H, "", "panel", "line");
        (box.Corner, box.Name) = (14, "panel " + s.Name);
        var label = _sheet.Label(s.Left + 22, s.Top + 29, s.W * 0.55, title, 23, "soft", "left", "semibold").On(box);
        (label.Icon, label.IconSize, label.Layer, label.Name) = (icon, 25, 1, "title " + s.Name);
        return box;
    }

    private void DrawPanels()
    {
        foreach (var s in _sides)
            switch (s.Name)
            {
                case "stack":
                    _stackBox = PanelBox(s, "Call stack", "layers");
                    _frameHigh = (s.H - Head - 10) / (_walk.States.Max(x => x.Stack.Count) + (_walk.Moves.Any(m => m.Thrown is not null) ? 1 : 0)) - FrameGap;
                    break;
                case "watch":
                    _watchBox = PanelBox(s, "Watch", "eye");
                    _watchOf = _sheet.Label(s.Left + s.W - 20, s.Top + 29, s.W * 0.55, "", 20, "soft", "right", "code").On(_watchBox);
                    (_watchOf.Layer, _watchOf.Name) = (1, "watch of");
                    break;
                case "tests": TestsPanel(s); break;
                case "classes": ClassesPanel(s); break;
                case "resources": ResourcesPanel(s); break;
                case "remarks":
                    _remarksBox = PanelBox(s, "Comments", "comment");
                    _remarksSay = _sheet.Label(s.Left + s.W - 22, s.Top + 29, s.W * 0.5, "", 21, "soft", "right").On(_remarksBox);
                    (_remarksSay.Layer, _remarksSay.Name) = (1, "comments say");
                    break;
            }
    }

    /// <summary>This step types: the classes are lit line by line.</summary>
    private bool _typing;

    /// <summary>The panels go along with where the program or the lesson is.</summary>
    private void Follow(EditorState s, EditorState? before, double at)
    {
        FollowFrames(s, at);
        if (!_typing) LitClass(s, at);
        LitResource(s, at);
    }

    // ------------------------------------------------------------------ call stack

    private Figure? _stackBox, _errorOn;
    private double _frameHigh = FrameHigh;
    private readonly List<(Figure Box, Figure Line, string Method)> _frames = new();

    private double FrameY(int depth) { var s = Of("stack")!; return s.Top + s.H - 14 - _frameHigh / 2 - depth * (_frameHigh + FrameGap); }

    /// <summary>The frames on the stack and the watch's title are those of a state.</summary>
    private void FollowFrames(EditorState s, double at)
    {
        WatchFrames(s, at);
        if (_stackBox is null) return;
        while (_frames.Count > s.Stack.Count || _frames.Count > 0 && _frames.Count <= s.Stack.Count && _frames[^1].Method != s.Stack[_frames.Count - 1].Method)
        {
            var (box, _, _) = _frames[^1];
            box.Hide(at, 0.3);
            box.Move(at, box.LastX + 40, seconds: 0.3);
            _frames.RemoveAt(_frames.Count - 1);
        }
        var side = Of("stack")!;
        while (_frames.Count < s.Stack.Count)
        {
            var frame = s.Stack[_frames.Count];
            double y = FrameY(_frames.Count);
            var box = _sheet.Box(side.Left + side.W / 2, y, side.W - 32, _frameHigh, "", "head", "line").On(_stackBox);
            (box.Corner, box.Layer, box.Name) = (9, 2, $"frame {_frames.Count + 1}");
            double left = side.Left + 34;
            var name = _sheet.Label(left, y, side.W - 70 - 170, frame.Method, 23, "ink", "left", "code").On(box);
            var line = _sheet.Label(side.Left + side.W - 34, y, 165, "", 21, "ink", "right").On(box);
            (name.Layer, line.Layer, name.Name, line.Name) = (3, 3, $"frame {_frames.Count + 1} method", $"frame {_frames.Count + 1} line");
            if (at > 0) box.Show(at, "drop", 0.35);
            _frames.Add((box, line, frame.Method));
        }
        for (int i = 0; i < _frames.Count; i++)
        {
            string line = s.Stack[i].Row is { } row && s.Place(row) is var (_, n) ? $"line {n}" : "";
            if (_frames[i].Line.LastText != line) _frames[i].Line.Say(at, line, 0.2);
            bool top = i == _frames.Count - 1;
            _frames[i].Box.Paint(at, top ? "accent-soft" : "head", top ? "accent" : "line", thick: top ? 3 : 2);
        }
    }

    /// <summary>What the error says stands over the frame it is in.</summary>
    private void ErrorOnStack(string error, int depth, double at)
    {
        if (_stackBox is null) return;
        var side = Of("stack")!;
        _errorOn = _sheet.Box(side.Left + side.W / 2, FrameY(depth + 1), side.W - 32, _frameHigh - 6, error, "bad-soft", "bad", "ink", 22).On(_stackBox);
        (_errorOn.Icon, _errorOn.Layer, _errorOn.Name) = ("cross", 4, "error on stack");
        _errorOn.Show(at, "pop", 0.3);
    }

    private void ErrorDown(int depth, double at) => _errorOn?.Move(at, y: FrameY(depth + 1), seconds: 0.4);

    /// <summary>The frame an error is in has no handler for it: it says so, then leaves.</summary>
    private double NoHandler(int depth, double at)
    {
        if (_stackBox is not null && depth < _frames.Count)
        {
            _frames[depth].Line.Say(at, "no handler", 0.2);
            _frames[depth].Box.Paint(at, "bad-soft", "bad");
        }
        return at + 0.8;
    }

    private void CaughtOnStack(int depth, double at)
    {
        if (_stackBox is null || depth < 0 || depth >= _frames.Count) return;
        _frames[depth].Line.Say(at, _frames[depth].Line.LastText.Replace("line", "caught on line", StringComparison.Ordinal), 0.2);
        _frames[depth].Box.Paint(at, "good-soft", "good");
        _errorOn?.Hide(at + 0.1, 0.3);
    }

    private void StoppedOnStack(double at)
    {
        if (_errorOn is null) return;
        _errorOn.Say(at, "The program stops", 0.2);
        _errorOn.Move(at, y: FrameY(0), seconds: 0.4);
    }

    // ------------------------------------------------------------------ watch

    private Figure? _watchBox, _watchOf;

    private sealed class Watched
    {
        public required string Method { get; init; }
        public required Figure Group { get; init; }
        public Dictionary<string, (Figure Value, Figure Was, Figure Flash)> Rows { get; } = new(StringComparer.Ordinal);
        public bool Seen { get; set; } = true;
    }

    private readonly List<Watched> _watched = new();

    /// <summary>Each method that runs has variables of its own: those of the one on top are seen.</summary>
    private void WatchFrames(EditorState s, double at)
    {
        if (_watchBox is null) return;
        while (_watched.Count > s.Stack.Count || _watched.Count > 0 && _watched[^1].Method != s.Stack[_watched.Count - 1].Method)
        {
            _watched[^1].Group.Hide(at, 0.2);
            _watched.RemoveAt(_watched.Count - 1);
        }
        while (_watched.Count < s.Stack.Count)
        {
            var group = _sheet.Box(_watchBox.X, _watchBox.Y, _watchBox.W, _watchBox.H, "", "none", "none").On(_watchBox);
            (group.Shape, group.Layer) = ("none", 1);
            _watched.Add(new Watched { Method = s.Stack[_watched.Count].Method, Group = group });
        }
        for (int i = 0; i < _watched.Count; i++)
        {
            bool seen = i == _watched.Count - 1;
            if (seen != _watched[i].Seen) _watched[i].Group.Fade(seen ? at + 0.1 : at, seen ? 1 : 0, 0.2);
            _watched[i].Seen = seen;
        }
        string of = _watched.Count > 0 && (_stack || _walk.States.SelectMany(x => x.Stack).Select(f => f.Method).Distinct().Count() > 1) ? _watched[^1].Method : "";
        if (_watchOf!.LastText != of) _watchOf.Say(at, of, 0.2);
    }

    private bool Watch(EditorState s, double at)
    {
        WatchFrames(s, at);
        if (_watchBox is null || _watched.Count == 0) return false;
        var side = Of("watch")!;
        var group = _watched[^1];
        bool any = false;
        double row = Math.Min(62, (side.H - Head - 12) / Math.Max(1, _walk.States.SelectMany(x => x.Stack).Max(f => f.Values.Count))), size = 24 * Math.Clamp(row / WatchRow, 1, 1.12);
        // Names, values and what they were before each get the room their longest needs.
        double inner = side.W - 52, share = Math.Min(1, inner / (_watchName + _watchValue + _watchWas)), rest = Math.Max(0, inner - _watchName - _watchValue - _watchWas);
        double left = side.Left + 26, mid = left + _watchName * share + rest * 0.3;
        foreach (var v in s.Watch)
        {
            if (group.Rows.TryGetValue(v.Name, out var known))
            {
                string was = v.Was is null ? "" : "was " + v.Was;
                if (known.Was.LastText != was) known.Was.Say(at, was, 0.2);
                if (known.Value.LastText == v.Value) continue;
                known.Value.Say(at, v.Value, 0.2);
                known.Flash.Fade(at, 1, 0.12).Fade(at + 1.1, 0, 0.6);
                any = true;
                continue;
            }
            double y = side.Top + Head + (group.Rows.Count + 0.5) * row;
            var flash = _sheet.Box(side.Left + side.W / 2, y, side.W - 28, row - 7, "", "accent-soft", "accent").On(group.Group);
            (flash.Corner, flash.Opacity, flash.Layer, flash.Name) = (8, 0, 1, "flash " + v.Name);
            var name = _sheet.Label(left, y, mid - left - 12, v.Name, size, "ink", "left", "code").On(group.Group);
            var value = _sheet.Label(mid, y, Math.Max(60, side.Left + side.W - 26 - _watchWas * share - 10 - mid), v.Value, size, "ink", "left", "code").On(group.Group);
            var old = _sheet.Label(side.Left + side.W - 26, y, Math.Max(40, _watchWas * share), "", 20, "soft", "right").On(group.Group);
            (name.Layer, value.Layer, old.Layer, value.Name, old.Name) = (2, 2, 2, "watch " + v.Name, "was " + v.Name);
            name.Show(at, "fade", 0.25);
            value.Show(at, "fade", 0.25);
            flash.Fade(at, 1, 0.12).Fade(at + 1.1, 0, 0.6);
            group.Rows[v.Name] = (value, old, flash);
            any = true;
        }
        return any;
    }

    // ------------------------------------------------------------------ output

    private Figure? _printed;
    private double _printTop;

    private void OutputPanel()
    {
        double top = _h - _outputH;
        var panel = _sheet.Area(0, top, _w, _outputH, "", "#0A1020", "none").On(_window);
        (panel.Corner, panel.Layer, panel.Name) = (0, 3, "panel output");
        var rule = _sheet.Line(0, top, _w, top, Rule, 1.5).On(panel);
        rule.Layer = 4;
        var title = _sheet.Label(18, top + 23, 220, "Output", 20, SoftInk, "left", "semibold").On(panel);
        (title.Icon, title.IconSize, title.Layer) = ("terminal", 22, 4);
        _printTop = top + 44;
        var view = _sheet.Area(0, _printTop - 2, _w, _outputLines * 31 + 6, "", "none", "none").On(panel);
        (view.Corner, view.Clips, view.Layer) = (0, true, 4);
        _printed = _sheet.Area(0, _printTop, _w, _outputLines * 31, "", "none", "none").On(view);
        (_printed.Shape, _printed.Name) = ("none", "printed");
    }

    private double Print(int from, IReadOnlyList<string> output, double at)
    {
        if (_printed is null) return at;
        double t = at;
        for (int i = from; i < output.Count; i++)
        {
            if (i >= _outputLines) _printed.Move(t, y: _printed.Y - (i - _outputLines + 1) * 31, seconds: 0.25);
            var line = _sheet.Code(24, _printTop + (i + 0.5) * 31, _w - 44, output[i], "", 22).On(_printed);
            (line.Ink, line.Layer, line.H, line.Name) = (TextInk, 1, 32, "output " + (i + 1));
            line.Show(t + 0.05, "fade", 0.2);
            t += 0.22;
        }
        return t + 0.25;
    }

    // ------------------------------------------------------------------ tests

    private Figure? _testsSays, _coverSays;
    private readonly List<Figure> _testMarks = new();
    private readonly List<(Figure Pill, Figure Sign)> _phases = new();
    private double _testsTop;
    private static readonly string[] Phases = { "Failing", "Passing", "Tidied up" };

    private void TestsPanel(Side s)
    {
        var box = PanelBox(s, "Tests", "test");
        _testsSays = _sheet.Label(s.Left + s.W - 22, s.Top + 29, s.W * 0.6, "not run yet", 21, "soft", "right").On(box);
        (_testsSays.Layer, _testsSays.Name) = (1, "tests say");
        double y = s.Top + Head;
        if (_e.TestFirst)
        {
            // Three steps in the order they are taken; each is marked when the tests have run for it.
            int runs = Math.Clamp(_walk.States[^1].Runs, 2, 3);
            double w = (s.W - 40 - (runs - 1) * 34) / runs;
            for (int i = 0; i < runs; i++)
            {
                double x = s.Left + 20 + i * (w + 34) + w / 2;
                var pill = _sheet.Box(x, y + 26, w, 46, $"{i + 1} {Phases[i]}", "head", "line", "ink", 22).On(box);
                (pill.Shape, pill.Font, pill.Layer, pill.Name) = ("pill", "semibold", 1, "phase " + (i + 1));
                if (i > 0) { var link = _sheet.Link(_phases[^1].Pill, pill, "straight", "line", 2.5); link.Layer = 1; }
                _phases.Add((pill, pill));
            }
            y += 72;
        }
        _testsTop = y;
        _testRow = (s.Top + s.H - 12 - (_cover ? 50 : 0) - y) / _e.Tests.Count;
        for (int i = 0; i < _e.Tests.Count; i++)
        {
            double at = y + (i + 0.5) * _testRow;
            var waiting = _sheet.Box(s.Left + 38, at, 17, 17, "", "none", "line").On(box);
            (waiting.Shape, waiting.Layer, waiting.Name) = ("circle", 1, $"waiting {i + 1}");
            _testMarks.Add(waiting);
            var name = _sheet.Label(s.Left + 64, at, s.W - 64 - 116, _e.Tests[i].Name, 23, "ink", "left").On(box);
            (name.Layer, name.Name) = (1, $"test {i + 1}");
        }
        if (_cover)
        {
            _coverSays = _sheet.Label(s.Left + 24, y + _e.Tests.Count * _testRow + 26, s.W - 48, "", 22, "ink", "left").On(box);
            (_coverSays.Layer, _coverSays.Name) = (1, "covered");
        }
        _testsBox = box;
    }

    private Figure? _testsBox;
    private double _testRow = TestRow;
    private readonly List<Figure> _times = new();

    private static string Long(double seconds) => seconds < 1 ? $"{Math.Round(seconds * 1000):0} ms" : string.Create(CultureInfo.InvariantCulture, $"{seconds:0.0#} s");

    /// <summary>The tests run one after another: each gets its tick or cross, and then the panel says how many passed.</summary>
    private double RunTests(EditorState after, double at)
    {
        double t = at;
        if (_testsBox is null) { if (_cover && after.Runs == _walk.States[^1].Runs) Cover(after, t); return t + 0.3; }
        var side = Of("tests")!;
        foreach (var old in _times) old.Hide(t, 0.15);
        _times.Clear();
        _testsSays!.Say(t, "running…", 0.15).Paint(t, ink: "soft", seconds: 0.1);
        for (int i = 0; i < _testMarks.Count; i++)
        {
            double y = _testsTop + (i + 0.5) * _testRow;
            if (after.Runs == 1) continue;
            _testMarks[i].Hide(t, 0.15);
            var waiting = _sheet.Box(side.Left + 38, y, 17, 17, "", "none", "line").On(_testsBox);
            (waiting.Shape, waiting.Layer) = ("circle", 1);
            waiting.Show(t + 0.1, "fade", 0.15);
            _testMarks[i] = waiting;
        }
        t += 0.45;
        int pass = 0, fail = 0, skip = 0;
        double each = Math.Clamp(2.4 / Math.Max(1, _testMarks.Count), 0.26, 0.45);
        for (int i = 0; i < _testMarks.Count; i++)
        {
            var test = _e.Tests[i];
            string result = test.In(after.Runs), ink = result == "pass" ? "good" : result == "fail" ? "bad" : "soft";
            if (result == "pass") pass++; else if (result == "fail") fail++; else skip++;
            double y = _testsTop + (i + 0.5) * _testRow;
            _testMarks[i].Hide(t, 0.1);
            var sign = _sheet.Icon(side.Left + 38, y, 30, result == "pass" ? "tick" : result == "fail" ? "cross" : "minus", ink).On(_testsBox);
            (sign.Layer, sign.Name) = (1, $"{result} {i + 1}");
            sign.Show(t, "pop", 0.25);
            _testMarks[i] = sign;
            string says = result == "skip" ? "skipped" : test.Seconds is { } s ? Long(s) : result == "pass" ? "passed" : "failed";
            var time = _sheet.Label(side.Left + side.W - 24, y, 110, says, 20, "soft", "right").On(_testsBox);
            (time.Layer, time.Name) = (1, $"time {i + 1}");
            time.Show(t, "fade", 0.2);
            _times.Add(time);
            _sounds.Add((t, "tick"));
            t += each;
        }
        var parts = new List<string>();
        if (pass > 0) parts.Add($"{pass} passed");
        if (fail > 0) parts.Add($"{fail} failed");
        if (skip > 0) parts.Add($"{skip} skipped");
        _testsSays.Say(t, string.Join(", ", parts), 0.2).Paint(t, ink: "ink");
        if (after.Runs <= _phases.Count)
        {
            var (pill, _) = _phases[after.Runs - 1];
            string colour = after.Runs == 1 ? "bad" : "good";
            pill.Icon = null;
            pill.Paint(t, colour + "-soft", colour, "ink").Say(t, $"{(after.Runs == 1 ? "✗" : "✓")} {Phases[after.Runs - 1]}", 0.2).Pulse(t, 1.06);
        }
        t += 0.3;
        if (_cover && after.Runs == _walk.States[^1].Runs) { Cover(after, t); t += 0.7; }
        return t + 0.2;
    }

    // ------------------------------------------------------------------ in the margin: which lines ran, and who wrote them

    private readonly HashSet<int> _neverRan = new();

    /// <summary>A solid bar beside each line the tests ran, a cross beside each they never ran.</summary>
    private void Cover(EditorState s, double at)
    {
        var reader = _walk.ReaderOf(s);
        int ran = 0, all = 0;
        for (int f = 0; f < _walk.Files.Count; f++)
        {
            if (_walk.Files[f].Covered is not { } covered) continue;
            var lines = CodeReader.Lines(covered)?.ToHashSet() ?? new HashSet<int>();
            for (int n = 1; n <= s.Files[f].Count; n++)
            {
                if (!reader.Runs(f, n)) continue;
                all++;
                var d = _rows[s.Files[f][n - 1].Id];
                double t = at + n * 0.02;
                if (lines.Contains(n))
                {
                    ran++;
                    var bar = _sheet.Box(_coverLeft + 12, d.Row.Y, 7, _lh * 0.86, "", GoodInk, "none").On(d.Row);
                    (bar.Corner, bar.Layer, bar.Name) = (3, 2, "ran " + n);
                    if (at > 0) bar.Show(t, "fade", 0.2);
                    continue;
                }
                var cross = _sheet.Icon(_coverLeft + 12, d.Row.Y, Math.Min(22, _lh * 0.6), "cross", BadInk).On(d.Row);
                var band = _sheet.Box(_w / 2, d.Row.Y, _w, _lh, "", BadInk, "none").On(d.Row);
                (cross.Layer, cross.Name, band.Corner, band.Opacity, band.Layer) = (2, "never ran " + n, 0, 0.13, 0);
                _neverRan.Add(d.Id);
                Bright(d, true, at > 0 ? t : 0);
                if (at > 0) { cross.Show(t, "fade", 0.2); band.Show(t, "fade", 0.2); }
            }
        }
        if (_coverSays is null || all == 0) return;
        string says = $"The tests ran {ran} of {all} lines ({Math.Round(100.0 * ran / all):0} %)";
        if (at > 0) _coverSays.Say(at + 0.3, says); else _coverSays.Text = says;
    }

    private static readonly string[] AuthorInks = { "#7DD3FC", "#F9A8D4", "#FCD34D", "#86EFAC", "#C4B5FD", "#FDBA74" };

    /// <summary>Who last changed the lines: the name and the date beside the first of them, a bar along them all.</summary>
    private void Blame(int file)
    {
        if (!_blame) return;
        var people = _walk.Files.SelectMany(f => f.Authors).Select(a => a.By).Distinct().ToList();
        var rows = _walk.States[0].Files[file];
        foreach (var a in _walk.Files[file].Authors)
        {
            string ink = AuthorInks[people.IndexOf(a.By) % AuthorInks.Length];
            foreach (var (from, to) in EditorRun.Runs(CodeReader.Lines(a.Lines) ?? Array.Empty<int>()))
            {
                var first = rows.Skip(from - 1).Take(to - from + 1).FirstOrDefault(r => !r.Hidden);
                if (first is null) continue;
                var d = _rows[first.Id];
                var label = _sheet.Label(14, d.Row.Y, _blameW - 26, AuthorLabel(a), 20, ink, "left").On(d.Row);
                (label.Layer, label.Name) = (2, $"author {from}");
                for (int n = from; n <= Math.Min(to, rows.Count); n++)
                {
                    var row = _rows[rows[n - 1].Id].Row;
                    double cut = n == from ? 3 : 0, end = n == to ? 3 : 0;
                    var bar = _sheet.Box(14 + _blameW - 18, row.Y + (cut - end) / 2, 5, _lh - cut - end + 0.5, "", ink, "none").On(row);
                    (bar.Corner, bar.Layer) = (0, 2);
                }
            }
        }
    }

    // ------------------------------------------------------------------ comments

    private sealed class Card { public required int Number { get; init; } public required Figure Box { get; init; } public Figure? Link { get; init; } public double Bottom { get; init; } }
    private Card? _card;
    private Figure? _remarksBox, _remarksSay;
    private readonly Dictionary<int, Figure> _badges = new();

    private static double CardHigh(EditorRemark r, double inner) => 62 + Math.Min(6, LinesOf(r.Text, CardText, inner)) * CardText * 1.38 + 14;
    private static double AnswerHigh(EditorRemark r, double inner) => 12 + 58 + Math.Min(5, LinesOf(r.Answer?.Text ?? "", CardText, inner - 40)) * CardText * 1.38 + 12;

    private void CountRemarks(EditorState s, double at) => _remarksSay?.Say(at, $"{s.Remarks.Count(r => r.Answer is not null)} of {s.Remarks.Count} answered", 0.2);

    /// <summary>How many lines words take in a width, about.</summary>
    private static int LinesOf(string text, double size, double w)
    {
        int lines = 1;
        double x = 0;
        foreach (var word in text.Split(' '))
        {
            double one = (word.Length + 1) * size * 0.5;
            if (x > 0 && x + one > w) { lines++; x = 0; }
            x += one;
        }
        return lines;
    }

    /// <summary>A comment's card beside its line, and its number on the line.</summary>
    private Card CardOf(EditorRemark r, double at)
    {
        if (_card is { } old)
        {
            if (old.Number == r.Number) return old;
            old.Box.Hide(at, 0.25);
            old.Link?.Hide(at, 0.2);
        }
        var side = Of("remarks")!;
        var d = _rows[r.Row];
        if (!_badges.TryGetValue(r.Number, out var badge))
        {
            badge = _sheet.Box(_w - (_map ? 64 : 0) - 34, d.Row.Y, 34, 34, r.Number.ToString(CultureInfo.InvariantCulture), NameInk, "none", "#0B1220", 20).On(d.Row);
            (badge.Shape, badge.Font, badge.Pad, badge.Layer, badge.Name) = ("circle", "bold", 2, 4, $"comment {r.Number} on line");
            badge.Show(at, "pop", 0.3);
            _badges[r.Number] = badge;
        }
        const double size = CardText;
        double w = side.W - 32, left = side.Left + 16, inner = w - 52, first = side.Top + Head + 4;
        // Room for the answer is kept from the start, so that nothing moves when it comes.
        var last = _walk.States[^1].Remarks.FirstOrDefault(x => x.Number == r.Number) ?? r;
        int lines = Math.Min(6, LinesOf(r.Text, size, inner));
        double h = CardHigh(r, inner), more = last.Answer is null ? 0 : AnswerHigh(last, inner);
        double screen = d.Y - _pages[d.File].Scroll, top = _tall ? first : Math.Clamp(screen - 40, first, Math.Max(first, side.Top + side.H - 14 - h - more));
        var box = _sheet.Area(left, top, w, h, "", "head", "accent").On(_remarksBox!);
        (box.Corner, box.Thick, box.Layer, box.Name) = (12, 2.5, 1, $"comment {r.Number}");
        var by = _sheet.Label(left + 24, top + 33, inner, string.IsNullOrWhiteSpace(r.By) ? $"Comment {r.Number}" : r.By!, 23, "ink", "left", "bold").On(box);
        (by.Icon, by.IconSize, by.Layer, by.Name) = ("user", 25, 1, $"comment {r.Number} by");
        var text = _sheet.Area(left + 24, top + 58, inner, lines * size * 1.38 + 6, r.Text, "none", "none", "ink", size).On(box);
        (text.Shape, text.Align, text.Rise, text.Pad, text.Lines, text.Layer, text.Name) = ("none", "left", "top", 0, lines + 1, 1, $"comment {r.Number} text");
        box.Show(at + 0.15, "fade", 0.35);
        Figure? link = null;
        if (!_tall)
        {
            link = _sheet.Link(badge, box, "elbow", "accent", 2.5, "none");
            (link.FromSide, link.ToSide, link.ToShift, link.Layer) = ("right", "left", Math.Clamp((screen - top - h / 2) / (h / 2), -0.8, 0.8), 2);
            link.Show(at + 0.3, "draw", 0.3);
        }
        return _card = new Card { Number = r.Number, Box = box, Link = link, Bottom = top + h };
    }

    private double Comment(EditorRemark r, double at)
    {
        int file = _rows[r.Row].File;
        double t = Front(file, at);
        t += Scroll(file, new[] { r.Row }, t);
        CardOf(r, t);
        CountRemarks(_walk.States.First(s => s.Remarks.Count >= r.Number), t);
        return t + 0.7;
    }

    private double Answer(EditorRemark r, double at)
    {
        int file = _rows[r.Row].File;
        double t = Front(file, at);
        t += Scroll(file, new[] { r.Row }, t);
        bool shown = _card?.Number == r.Number;
        var card = CardOf(r, t);
        if (!shown) t += 0.8;
        var side = Of("remarks")!;
        const double size = CardText;
        double w = side.W - 72, left = side.Left + 56, inner = w - 52, top = card.Bottom + 12;
        int lines = Math.Min(5, LinesOf(r.Answer!.Text, size, inner));
        var box = _sheet.Area(left, top, w, AnswerHigh(r, inner + 40) - 12, "", "good-soft", "good").On(card.Box);
        (box.Corner, box.Layer, box.Name) = (12, 1, $"answer {r.Number}");
        var by = _sheet.Label(left + 22, top + 31, inner, string.IsNullOrWhiteSpace(r.Answer.By) ? "Answered" : r.Answer.By!, 23, "ink", "left", "bold").On(box);
        (by.Icon, by.IconSize, by.Layer) = ("tick", 26, 2);
        var text = _sheet.Area(left + 22, top + 54, inner, lines * size * 1.38 + 6, r.Answer.Text, "none", "none", "ink", size).On(box);
        (text.Shape, text.Align, text.Rise, text.Pad, text.Lines, text.Layer, text.Name) = ("none", "left", "top", 0, lines + 1, 2, $"answer {r.Number} text");
        box.Show(t, "rise", 0.35);
        CountRemarks(_walk.States.First(s => s.Remarks.Count >= r.Number && s.Remarks[r.Number - 1].Answer is not null), t);
        _badges[r.Number].Paint(t + 0.3, GoodInk, ink: "#052E16").Say(t + 0.3, "✓", 0.2);
        return t + 0.7;
    }
}

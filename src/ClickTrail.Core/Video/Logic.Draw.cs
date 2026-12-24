using System.Globalization;

namespace ClickTrail.Core.Video;

public sealed partial class LogicFamily
{
    /// <summary>What a step does to the table: the rows it fills, and the row whose values are followed.</summary>
    private readonly record struct Going(int From, int To, bool Slowly);

    /// <summary>How long one part takes to be worked out when a row is followed.</summary>
    private static double Beat(int parts) => parts <= 3 ? 0.75 : parts <= 5 ? 0.6 : 0.48;
    private static double Slow(int parts) => 0.45 + parts * Beat(parts) + 0.35;
    private static double Quick(int rows) => Math.Clamp(3.2 / Math.Max(1, rows), 0.2, 0.5);

    private static IReadOnlyList<LogicStep> StepsOf(Logic l, LogicTable table) =>
        l.Steps.Any(s => s.Run is not null) ? l.Steps
        : l.Steps.Count > 0 ? l.Steps.Append(new LogicStep { Run = "end" }).ToList()
        : table.Rows <= 4 ? Enumerable.Range(0, table.Rows).Select(_ => new LogicStep { Run = "next" }).Append(new LogicStep { Run = "end" }).ToList()
        : new[] { new LogicStep { Run = "next" }, new LogicStep { Run = "next" }, new LogicStep { Run = "end" } };

    private static List<Going?> GoingsOf(IReadOnlyList<LogicStep> steps, int rows)
    {
        var made = new List<Going?>();
        int filled = 0;
        foreach (var step in steps)
        {
            if (step.Run is null || Target(step.Run, filled, rows) is not { } target) { made.Add(null); continue; }
            target = Math.Clamp(target, 1, rows);
            bool end = Clean(step.Run) == "end";
            // The last rows go by quickly; any other row that is named is followed through its parts.
            made.Add(end ? new Going(filled, rows, false) : target > filled ? new Going(filled, target, true) : new Going(target - 1, target, true));
            filled = Math.Max(filled, target);
        }
        return made;
    }

    protected override ScenePlan Plan(Logic l, Scene s, PlanInput input)
    {
        var table = TableOf(l);
        string style = StyleOf(l);
        var columns = ColumnsOf(l, table);
        var parts = table.Parts.Count == 0 ? columns : table.Parts.ToList();
        bool tall = input.Tall, hasTable = HasTable(l), hasGates = HasGates(l), noted = l.Steps.Any(x => x.Note is { Length: > 0 });
        var sheet = LanesFamily.Sheet(input);
        double W = sheet.Width, H = sheet.Height;

        // ---------------------------------------------------------------- when things happen
        var steps = StepsOf(l, table);
        var goings = GoingsOf(steps, table.Rows);
        double beat = Beat(parts.Count), slow = Slow(parts.Count);
        double Takes(Going? g) => g is not { } x ? 0.8 : x.Slowly ? (x.To - x.From - 1) * Quick(x.To - x.From - 1) + slow : (x.To - x.From) * Quick(x.To - x.From) + 0.7;
        var at = input.Steps(steps.Select(x => x.At).ToList(), goings.Select(Takes).ToList(), 1, 1.0, 0.7);
        var sounds = new List<(double, string)>();

        // ---------------------------------------------------------------- the expression, and what it comes to
        string first = LogicText.Write(table.First, style), second = table.Second is { } other ? LogicText.Write(other, style) : "";
        double headHigh = 62;
        Figure? asked = null;
        if (second.Length == 0) sheet.Label(W / 2, 30, W - 20, first, LanesFamily.Fit(first, 40, W - 30), "ink", "center", "semibold").Name = "expression";
        else
        {
            double size = Math.Min(38, (W - 110) / FigureKit.WidthOf(first + second, 1));
            if (size >= 27 || !tall)
            {
                double one = FigureKit.WidthOf(first, size), two = FigureKit.WidthOf(second, size), left = (W - one - two - 90) / 2;
                sheet.Label(left + one / 2, 30, one + 24, first, size, "ink", "center", "semibold").Name = "expression";
                asked = sheet.Label(left + one + 45, 30, 66, "= ?", 34, "soft", "center", "bold");
                sheet.Label(left + one + 90 + two / 2, 30, two + 24, second, size, "ink", "center", "semibold").Name = "with";
            }
            else
            {
                // One under the other: side by side they would be too small.
                headHigh = 112;
                sheet.Label(W / 2 + 30, 28, W - 90, first, LanesFamily.Fit(first, 36, W - 100), "ink", "center", "semibold").Name = "expression";
                asked = sheet.Label(38, 54, 66, "= ?", 34, "soft", "center", "bold");
                sheet.Label(W / 2 + 30, 80, W - 90, second, LanesFamily.Fit(second, 36, W - 100), "ink", "center", "semibold").Name = "with";
            }
            asked.Name = "same?";
        }
        double foot = H - (noted ? 92 : 8), verdictY = foot - 24, bodyTop = headHigh + 14, bodyHigh = foot - 56 - bodyTop;
        var (verdict, colour) = Verdict(l);

        // ---------------------------------------------------------------- how much room each of the two gets
        var circuits = new List<LogicCircuit>();
        if (hasGates)
        {
            circuits.Add(new LogicCircuit(table.First, table.Names));
            if (table.Second is { } two) circuits.Add(new LogicCircuit(two, table.Names));
        }
        double gatesWide = circuits.Select(c => c.Width).DefaultIfEmpty(0).Max(), gatesHigh = circuits.Sum(c => c.Height) + Math.Max(0, circuits.Count - 1) * 40;
        var grid = hasTable ? new Grid(l, table, columns, style) : null;
        double unit = 1, gridUnit = 1, gatesLeft = 0, gatesTop = bodyTop, gridLeft = 0, gridTop = bodyTop, gridHigh = bodyHigh;
        if (grid is null) unit = Math.Min(1.5, Math.Min(W / gatesWide, bodyHigh / gatesHigh));
        else if (!hasGates) gridUnit = Math.Min(1.35, W / grid.Wide);
        else if (tall)
        {
            // The gates over the table. The rows keep the height they need to be read; the gates get the rest.
            gridHigh = Math.Min(bodyHigh * 0.68, grid.High(46));
            unit = Math.Min(1.25, Math.Min(W / gatesWide, (bodyHigh - gridHigh - 26) / gatesHigh));
            gridTop = bodyTop + gatesHigh * unit + 26;
            gridHigh = bodyTop + bodyHigh - gridTop;
            gridUnit = Math.Min(1.25, W / grid.Wide);
        }
        else
        {
            const double Between = 56;
            unit = gridUnit = Math.Min(1.25, (W - Between) / (grid.Wide + gatesWide));
            unit = Math.Min(unit, bodyHigh / gatesHigh);
            gridUnit = Math.Min(1.25, (W - Between - gatesWide * unit) / grid.Wide);
        }
        if (grid is not null)
        {
            double wide = grid.Wide * gridUnit, all = hasGates && !tall ? wide + 56 + gatesWide * unit : wide;
            gridLeft = (W - all) / 2;
            gatesLeft = hasGates && !tall ? gridLeft + wide + 56 : (W - gatesWide * unit) / 2;
            grid.Lay(sheet, gridLeft, gridTop, gridHigh, gridUnit);
        }
        else gatesLeft = (W - gatesWide * unit) / 2;
        if (hasGates && !tall || grid is null) gatesTop = bodyTop + Math.Max(0, (bodyHigh - gatesHigh * unit) / 2);
        // What it comes to stands under the table, or under the gates where they are alone.
        double verdictLeft = grid?.TableLeft ?? Math.Max(4, W / 2 - FigureKit.WidthOf(verdict, 30) / 2 - 24);
        verdictY = Math.Min(verdictY, (grid?.Bottom ?? gatesTop + gatesHigh * unit) + 40);
        var gates = new List<Gates>();
        double down = gatesTop;
        foreach (var circuit in circuits)
        {
            gates.Add(new Gates(sheet, l, table, circuit, gatesLeft + (gatesWide - circuit.Width) * unit / 2, down, unit, circuits.Count > 1 ? $"{gates.Count + 1} " : ""));
            down += (circuit.Height + 40) * unit;
        }

        // ---------------------------------------------------------------- row by row
        var done = new bool[table.Rows];
        double end = 1, said = double.PositiveInfinity;
        string? lit = null;
        void Fill(int row, double t, double each, bool followed)
        {
            bool again = done[row];
            done[row] = true;
            grid?.On(row, t);
            foreach (var g in gates) g.Start(row, t, followed);
            // The values are there first; then one part after another, in the order they are needed.
            double begin = t + (followed ? 0.45 : 0.04);
            for (int p = 0; p < parts.Count; p++)
            {
                double when = begin + p * each;
                foreach (var g in gates) g.Work(row, parts[p], when, followed);
                grid?.Set(row, parts[p], when + (followed ? 0.34 : 0), again);
            }
            double last = begin + (parts.Count - 1) * each + (followed ? 0.34 : 0);
            foreach (var g in gates) g.Show(row, last + (followed ? 0.18 : 0), followed);
            grid?.Same(row, last + (followed ? 0.25 : 0.02), again);
            sounds.Add((last, "tick"));
        }
        void Unlight(double t) { if (lit is null) return; grid?.Light(lit, t, false); foreach (var g in gates) g.Light(lit, t, false); lit = null; }
        for (int k = 0; k < steps.Count; k++)
        {
            double t = at[k];
            Unlight(t);
            if (steps[k].Light is { } text && PartOf(table, text) is { } part)
            {
                lit = part.Key;
                grid?.Light(lit, t, true);
                foreach (var g in gates) g.Light(lit, t, true);
                end = Math.Max(end, t + 0.6);
            }
            if (goings[k] is not { } going) continue;
            int quick = going.Slowly ? going.To - going.From - 1 : going.To - going.From;
            double each = Quick(quick);
            for (int r = 0; r < quick; r++, t += each) Fill(going.From + r, t, Math.Min(0.05, each / (parts.Count + 1)), false);
            if (going.Slowly) { Fill(going.To - 1, t, beat, true); t += slow; }
            if (done.All(d => d) && double.IsInfinity(said))
            {
                // Every row is there: what it comes to.
                said = t + 0.1;
                grid?.Off(said);
                var words = new LanesFamily.Verdict(sheet, verdictLeft, verdictY, W - verdictLeft - 16, 1);
                words.Say(said, verdict, colour);
                asked?.Say(said, colour == "good" ? "=" : "≠").Paint(said, ink: colour).Pulse(said, 1.25);
                if (table.Second is not null) grid?.Tell(said, table.Differ);
                sounds.Add((said, table.Second is not null && colour == "bad" ? "hit" : "ding"));
                t = said + 0.5;
            }
            end = Math.Max(end, t);
        }
        if (noted)
        {
            var words = sheet.Label(W / 2, H - 42, W - 60, "", 29, "soft", "center", "regular", 2);
            words.Name = "note";
            for (int k = 0; k < steps.Count; k++) if (steps[k].Note is { } text) words.Say(at[k], text);
        }
        return new FigurePlan(sheet) { Steps = at.Take(Math.Max(l.Steps.Count, l.Steps.Count == 0 ? at.Length : 0)).ToArray(), End = end + 0.3, Sounds = sounds.OrderBy(x => x.Item1).ToList() };
    }

    // ------------------------------------------------------------------ the table

    /// <summary>The table: a number for each row, the inputs, every part, and for two expressions whether they are the same.</summary>
    private sealed class Grid
    {
        private const double Size = 27, Number = 44;
        private readonly Logic _logic;
        private readonly LogicTable _table;
        private readonly List<LogicPart> _columns;
        private readonly List<string> _heads;
        private readonly List<double> _widths;
        private readonly Dictionary<(int Row, string Key), Figure> _cells = new();
        private readonly Dictionary<string, Figure> _bands = new();
        private readonly List<Figure> _numbers = new();
        private readonly List<Figure?> _same = new();
        private readonly List<List<Figure>> _inputs = new();
        private FigureSheet _sheet = null!;
        private Figure? _band;
        private double _left, _wide, _rowHigh, _firstY, _unit;

        public Grid(Logic l, LogicTable table, List<LogicPart> columns, string style)
        {
            (_logic, _table, _columns) = (l, table, columns);
            _heads = columns.Select(c => LogicText.Write(c, style)).ToList();
            _widths = table.Names.Select(n => Math.Max(58, FigureKit.WidthOf(n, Size) + 26)).ToList();
            // A long heading is set in two lines.
            foreach (var head in _heads) _widths.Add(Math.Max(76, HeadWidth(head) + 26));
            if (table.Second is not null) _widths.Add(104);
            Wide = Number + _widths.Sum();
        }

        /// <summary>How wide it is when nothing has to be made smaller, and how high with rows of that height.</summary>
        public double Wide { get; }
        public double High(double row) => HeadHigh + row * _table.Rows;
        /// <summary>Where its first column starts, and where its last row ends.</summary>
        public double TableLeft => _left + Number * _unit;
        public double Bottom => _firstY + (_table.Rows - 0.5) * _rowHigh;
        private double HeadHigh => _heads.Any(TwoLines) ? 82 : 58;
        private static bool TwoLines(string head) => FigureKit.WidthOf(head, Size) > 190 && head.Contains(' ');

        /// <summary>A long heading in two lines, broken where they are most alike and where it is read best: before "and", never after "not".</summary>
        private static string Broken(string head)
        {
            if (!TwoLines(head)) return head;
            var words = head.Split(' ');
            int at = Enumerable.Range(1, words.Length - 1).Where(k => words[k - 1] != "not").OrderBy(k =>
                Math.Abs(string.Join(' ', words[..k]).Length - string.Join(' ', words[k..]).Length) + 14 * words[..k].Sum(w => w.Count(c => c == '(') - w.Count(c => c == ')')) + (char.IsLetterOrDigit(words[k][0]) && words[k].Length > 1 && words[k] != "not" || !char.IsLetterOrDigit(words[k][0]) && words[k][0] is not ('(' or '¬' or '!') ? 0 : 5)).FirstOrDefault();
            return at == 0 ? head : string.Join(' ', words[..at]) + "\n" + string.Join(' ', words[at..]);
        }

        private static double HeadWidth(string head) => Broken(head).Split('\n').Max(line => FigureKit.WidthOf(line, Size * 0.92)) + 4;

        public void Lay(FigureSheet sheet, double left, double top, double room, double unit)
        {
            (_sheet, _left, _unit, _wide) = (sheet, left, unit, Wide * unit);
            double head = HeadHigh * Math.Min(unit, 1.15);
            _rowHigh = Math.Min(62, (room - head) / _table.Rows);
            double size = Math.Min(Size * unit, _rowHigh * 0.62), high = head + _rowHigh * _table.Rows;
            // In the middle of its room, but never far below the top.
            top += Math.Max(0, (room - high) / 2);
            _firstY = top + head + _rowHigh / 2;
            var plate = sheet.Area(left + Number * unit, top, _wide - Number * unit, head, "", "head", "none");
            (plate.Corner, plate.Name, plate.Layer) = (8, "head", -3);
            double x = left + Number * unit;
            var keys = _table.Names.Select(n => n.ToLowerInvariant()).Concat(_columns.Select(c => c.Key)).ToList();
            for (int c = 0; c < _widths.Count; c++)
            {
                double w = _widths[c] * unit;
                bool input = c < _table.Names.Count, last = c == _widths.Count - 1 && _table.Second is not null;
                string text = input ? _table.Names[c] : last ? "same?" : _heads[c - _table.Names.Count];
                var label = sheet.Box(x + w / 2, top + head / 2, w - 8, head - 6, Broken(text), "none", "none", "ink", Size * 0.92 * unit);
                (label.Shape, label.Font, label.Pad, label.Lines, label.Name) = ("none", "semibold", 4, TwoLines(text) ? 2 : 1, "heading " + text);
                if (!last)
                {
                    // A band behind the column, seen while it is talked about.
                    var band = sheet.Area(x + 2, top, w - 4, high, "", "accent", "accent");
                    (band.Corner, band.Opacity, band.Layer, band.Name) = (8, 0, -2, "column " + text);
                    _bands[keys[c]] = band;
                    bool result = !input && (_columns[c - _table.Names.Count].Key == _table.First.Key || _columns[c - _table.Names.Count].Key == _table.Second?.Key);
                    if (result)
                    {
                        var ground = sheet.Area(x + 2, top + head, w - 4, high - head, "", "head", "none");
                        (ground.Corner, ground.Opacity, ground.Layer) = (0, 0.6, -4);
                    }
                }
                for (int r = 0; r < _table.Rows; r++)
                {
                    double y = _firstY + r * _rowHigh;
                    if (input)
                    {
                        var given = sheet.Box(x + w / 2, y, w - 10, _rowHigh - 4, Value(_logic, _table.Input(r, _table.Names[c])), "none", "none", "soft", size);
                        (given.Shape, given.Font, given.Pad, given.Name) = ("none", "code", 0, $"input {r + 1},{_table.Names[c]}");
                        if (c == 0) _inputs.Add(new List<Figure>());
                        _inputs[r].Add(given);
                    }
                    else if (last)
                    {
                        bool same = _table.Value(r, _table.First) == _table.Value(r, _table.Second!);
                        var sign = sheet.Icon(x + w / 2, y, Math.Min(32, _rowHigh * 0.66), same ? "tick" : "cross", same ? "good" : "bad");
                        sign.Name = $"{(same ? "same" : "differs")} {r + 1}";
                        _same.Add(sign);
                    }
                    else
                    {
                        var part = _columns[c - _table.Names.Count];
                        bool on = _table.Value(r, part);
                        var cell = sheet.Box(x + w / 2, y, Math.Min(w - 12, _rowHigh * 1.25), _rowHigh - (_rowHigh < 42 ? 4 : 8), Value(_logic, on), on ? "accent-soft" : "none", "none", on ? "ink" : "soft", size);
                        (cell.Font, cell.Pad, cell.Corner, cell.Name) = ("code", 0, 7, $"{_heads[c - _table.Names.Count]} {r + 1}");
                        _cells[(r, part.Key)] = cell;
                    }
                }
                x += w;
            }
            for (int r = 0; r < _table.Rows; r++)
            {
                double y = _firstY + r * _rowHigh;
                var number = sheet.Label(left + (Number - 10) * unit, y, (Number - 8) * unit, (r + 1).ToString(CultureInfo.InvariantCulture), Math.Min(21 * unit, _rowHigh * 0.5), "soft", "right");
                number.Name = "number " + (r + 1);
                _numbers.Add(number);
                var line = sheet.Line(left + Number * unit, y + _rowHigh / 2, left + _wide, y + _rowHigh / 2, "line", 1);
                (line.Opacity, line.Layer) = (0.5, -3);
            }
        }

        private int _row = -1;

        /// <summary>The row that is worked out now: a frame round it, and its values stand out.</summary>
        public void On(int row, double at)
        {
            double y = _firstY + row * _rowHigh;
            if (_band is null)
            {
                _band = _sheet.Box(_left + _wide / 2, y, _wide + 4, _rowHigh - 1, "", "none", "accent").Show(at, "fade", 0.2);
                (_band.Corner, _band.Thick, _band.Layer, _band.Name) = (9, 3, 1, "row");
            }
            else _band.Move(at, y: y, seconds: 0.14);
            Quiet(at);
            foreach (var f in _inputs[row]) f.Paint(at, ink: "ink", seconds: 0.15);
            _numbers[row].Paint(at, ink: "accent", seconds: 0.15);
            _row = row;
        }

        private void Quiet(double at)
        {
            if (_row < 0) return;
            foreach (var f in _inputs[_row]) f.Paint(at, ink: "soft", seconds: 0.15);
            _numbers[_row].Paint(at, ink: "soft", seconds: 0.15);
        }

        public void Off(double at) { Quiet(at); _band?.Hide(at, 0.25); }

        public void Set(int row, LogicPart part, double at, bool again)
        {
            if (!_cells.TryGetValue((row, part.Key), out var cell)) return;
            if (again) cell.Pulse(at, 1.3); else cell.Show(at, "pop", 0.25);
        }

        public void Same(int row, double at, bool again)
        {
            if (row >= _same.Count || _same[row] is not { } sign) return;
            if (again) sign.Pulse(at, 1.3); else sign.Show(at, "pop", 0.25);
        }

        public void Light(string key, double at, bool on)
        {
            if (!_bands.TryGetValue(key, out var band)) return;
            band.Fade(at, on ? 0.24 : 0, 0.3);
        }

        /// <summary>The rows in which the two are not the same get a frame of their own.</summary>
        public void Tell(double at, IReadOnlyList<int> rows)
        {
            foreach (int r in rows)
            {
                var frame = _sheet.Box(_left + _wide / 2, _firstY + (r - 1) * _rowHigh, _wide + 4, _rowHigh - 3, "", "none", "bad").Show(at, "fade", 0.3);
                (frame.Corner, frame.Thick, frame.Layer, frame.Name) = (9, 3, 1, $"differs in {r}");
            }
        }
    }

    // ------------------------------------------------------------------ the gates

    /// <summary>The gates and their wires; a wire is lit while it carries a 1, and each says its value.</summary>
    private sealed class Gates
    {
        private readonly Logic _logic;
        private readonly LogicTable _table;
        private readonly LogicCircuit _circuit;
        private readonly Dictionary<LogicSpot, (Figure Body, Figure? Back, Figure? Ball, Figure Digit)> _gates = new();
        private readonly List<(LogicSpot Gate, LogicSpot From, Figure Lit)> _wires = new();
        private readonly Dictionary<string, (Figure Value, Figure? Lit)> _inputs = new(StringComparer.OrdinalIgnoreCase);
        private readonly Figure _lamp, _outLit;

        public Gates(FigureSheet sheet, Logic l, LogicTable table, LogicCircuit circuit, double left, double top, double unit, string which)
        {
            (_logic, _table, _circuit) = (l, table, circuit);
            double X(double x) => left + x * unit;
            double Y(double y) => top + (y - circuit.Top) * unit;
            Figure Way(IReadOnlyList<(double X, double Y)> way, string edge, double thick, int layer)
            {
                var placed = way.Select(p => (X(p.X), Y(p.Y))).ToList();
                double x0 = placed.Min(p => p.Item1), y0 = placed.Min(p => p.Item2), w = Math.Max(1, placed.Max(p => p.Item1) - x0), h = Math.Max(1, placed.Max(p => p.Item2) - y0);
                var f = sheet.Path(x0 + w / 2, y0 + h / 2, w, h, LogicShapes.Way(placed.Select(p => (p.Item1 - x0, p.Item2 - y0)).ToList()), w, h, edge, "none", thick * unit);
                f.Layer = layer;
                return f;
            }
            Figure Lit(IReadOnlyList<(double X, double Y)> way, string name)
            {
                var f = Way(way, "accent", 6, -1).Draw(0, 0, 0);
                f.Name = name;
                return f;
            }

            // The inputs: a name and its value; those that are used more than once are lines the wires are taken from.
            for (int i = 0; i < circuit.Names.Count; i++)
            {
                string name = circuit.Names[i];
                var uses = circuit.Spots.Where(s => s.Part.Op == LogicOp.Input && s.Part.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                double x = circuit.Tapped ? circuit.RailX[i] : uses[0].X - 58 - FigureKit.WidthOf(name, 30) / 2 + 14, y = circuit.Tapped ? circuit.Top + 20 : uses[0].Y;
                sheet.Label(X(x), Y(y), Math.Max(40, FigureKit.WidthOf(name, 34)) * unit, name, 30 * unit, "ink", "center", "semibold").Name = $"{which}in {name}";
                var value = sheet.Box(X(circuit.Tapped ? x : uses[0].X - 24), Y(circuit.Tapped ? y + 38 : y), 32 * unit, 34 * unit, "", "none", "none", "ink", 27 * unit);
                (value.Font, value.Pad, value.Corner, value.Name) = ("code", 1, 6, $"{which}value {name}");
                Figure? rail = null;
                if (circuit.Tapped)
                {
                    var way = new[] { (x, circuit.Top + 78), (x, uses.Max(u => u.Y)) };
                    Way(way, "line", 3.5, -3);
                    rail = Lit(way, $"{which}rail {name}");
                    foreach (var use in uses.SkipLast(uses.Count > 0 ? 1 : 0))
                    {
                        var dot = sheet.Box(X(use.X), Y(use.Y), 13 * unit, 13 * unit, "", "line", "none");
                        (dot.Shape, dot.Layer) = ("circle", 0);
                    }
                }
                _inputs[name] = (value, rail);
            }
            foreach (var spot in circuit.Spots)
            {
                if (spot.Part.Op == LogicOp.Constant)
                {
                    sheet.Label(X(spot.X - 24), Y(spot.Y), 34 * unit, Value(l, spot.Part.Name == "1"), 27 * unit, "soft", "center", "code");
                    continue;
                }
                if (spot.Part.Leaf) continue;
                for (int k = 0; k < spot.From.Count; k++)
                {
                    var way = circuit.Wire(spot, k);
                    Way(way, "line", 3.5, -3);
                    _wires.Add((spot, spot.From[k], Lit(way, $"{which}wire")));
                }
                double x = X(spot.X), y = Y(spot.Y), w = spot.W * unit, h = spot.H * unit;
                var op = spot.Part.Op;
                Figure? back = null, ball = null;
                bool twice = op is LogicOp.Xor or LogicOp.Xnor or LogicOp.Same;
                if (twice)
                {
                    back = sheet.Path(x - 14 * unit, y, w, h, LogicShapes.Back(spot.W, spot.H), spot.W, spot.H, "ink", "none", 3 * unit);
                    back.Layer = 1;
                }
                var body = sheet.Path(x, y, w, h, LogicShapes.Body(op, spot.W, spot.H), spot.W, spot.H, "ink", "panel", 3 * unit);
                (body.Layer, body.Name) = (1, $"{which}gate {LogicText.Said(spot.Part)}");
                string label = op switch { LogicOp.Implies => "OR", LogicOp.Same => "XNOR", _ => LogicText.Named(op).ToUpperInvariant() };
                double middle = op == LogicOp.Not ? -spot.W * 0.19 : op is LogicOp.And or LogicOp.Nand ? -spot.W * 0.06 : spot.W * 0.02;
                var words = sheet.Label(x + middle * unit, y, spot.W * 0.62 * unit, label, (op == LogicOp.Not ? 20 : 22) * unit, "ink", "center", "semibold");
                (words.Layer, words.Name) = (2, $"{which}name {label}");
                if (spot.Bubble)
                {
                    ball = sheet.Box(x + w / 2 + LogicCircuit.Ball / 2 * unit, y, LogicCircuit.Ball * unit, LogicCircuit.Ball * unit, "", "panel", "ink");
                    (ball.Shape, ball.Thick, ball.Layer) = ("circle", 3 * unit, 1);
                }
                if (op == LogicOp.Implies)
                {
                    // "If A then B" is "not A, or B": the first way in is turned round.
                    var turned = sheet.Box(x - w / 2 + 3 * unit, Y(spot.Pin(0)), LogicCircuit.Ball * unit, LogicCircuit.Ball * unit, "", "panel", "ink");
                    (turned.Shape, turned.Thick, turned.Layer) = ("circle", 3 * unit, 2);
                }
                var digit = sheet.Label(X(spot.Out + 21), y - 25 * unit, 32 * unit, "", 27 * unit, "ink", "center", "code");
                (digit.Layer, digit.Name) = (2, $"{which}out {LogicText.Said(spot.Part)}");
                _gates[spot] = (body, back, ball, digit);
            }
            // The end of the last wire: a lamp that says what it comes to.
            var root = circuit.Root;
            var outWay = new[] { (root.Out, root.Y), (root.Out + 58, root.Y) };
            Way(outWay, "line", 3.5, -3);
            _outLit = Lit(outWay, $"{which}wire out");
            _lamp = sheet.Box(X(root.Out + 86), Y(root.Y), 56 * unit, 56 * unit, "", "panel", "ink", "ink", 31 * unit);
            (_lamp.Shape, _lamp.Font, _lamp.Thick, _lamp.Pad, _lamp.Name) = ("circle", "code", 3 * unit, 4, $"{which}lamp");
        }

        private bool _worked;

        /// <summary>The values of a row are put on the inputs; everything after them is dark again.</summary>
        public void Start(int row, double at, bool followed)
        {
            foreach (var (name, (value, rail)) in _inputs)
            {
                bool on = _table.Input(row, name);
                value.Say(at, Value(_logic, on), 0.12).Paint(at, on ? "accent-soft" : "none", ink: on ? "ink" : "soft", seconds: 0.12);
                if (rail is not null) { if (on) Lead(rail, at + 0.08, 0.3); else Dark(rail, at, followed); }
            }
            if (_worked)
            {
                foreach (var (_, _, lit) in _wires) Dark(lit, at, followed);
                Dark(_outLit, at, followed);
                foreach (var (body, _, ball, digit) in _gates.Values)
                {
                    body.Paint(at, "panel", "ink", seconds: 0.12);
                    ball?.Paint(at, "panel", "ink", seconds: 0.12);
                    digit.Say(at, "", 0.1);
                }
                _lamp.Say(at, "", 0.1).Paint(at, "panel", "ink", seconds: 0.12);
            }
            _worked = true;
        }

        /// <summary>A wire that carries nothing: it goes out softly, or at once when one row follows the other quickly.</summary>
        private static void Dark(Figure lit, double at, bool softly) { if (softly) lit.Fade(at, 0, 0.1).Draw(at + 0.1, 0, 0); else lit.Draw(at, 0, 0); }
        private static void Lead(Figure lit, double at, double seconds) => lit.Draw(at, 0, 0).Fade(at, 1, 0).Draw(at + 0.001, 1, seconds);

        /// <summary>A part is worked out: its values come along their wires, and the gate says what it makes of them.</summary>
        public void Work(int row, LogicPart part, double at, bool followed)
        {
            foreach (var (gate, from, lit) in _wires)
                if (gate.Part.Key == part.Key && _table.Value(row, from.Part)) Lead(lit, at, followed ? 0.32 : 0.02);
            foreach (var (spot, (body, _, ball, digit)) in _gates)
            {
                if (spot.Part.Key != part.Key) continue;
                bool on = _table.Value(row, part);
                double when = at + (followed ? 0.34 : 0.02);
                string fill = on ? "accent-soft" : "panel", edge = on ? "accent" : "ink";
                body.Paint(when, fill, edge, seconds: 0.15);
                ball?.Paint(when, fill, edge, seconds: 0.15);
                digit.Say(when, Value(_logic, on), 0.12).Paint(when, ink: on ? "accent" : "soft", seconds: 0.05);
                if (followed) body.Pulse(when, 1.06);
            }
        }

        public void Show(int row, double at, bool followed)
        {
            bool on = _table.Value(row, _circuit.Root.Part);
            if (on) Lead(_outLit, at - (followed ? 0.18 : 0), followed ? 0.2 : 0.02);
            _lamp.Say(at, Value(_logic, on), 0.12).Paint(at, on ? "accent-soft" : "panel", on ? "accent" : "ink", on ? "ink" : "soft", on ? 5 : 3, 0.15);
        }

        public void Light(string key, double at, bool on)
        {
            foreach (var (spot, (body, _, _, _)) in _gates) if (spot.Part.Key == key) { if (on) body.Light(at); else body.Light(at, strength: 0); }
        }
    }
}

namespace ClickTrail.Core.Video;

/// <summary>The pipeline as its stages: boxes in the order they run, each job filling as its time passes.</summary>
public sealed partial class PipelineFamily
{
    /// <summary>Where a stage stands: its frame, its name (null for a stage that is one box) and its jobs.</summary>
    private sealed record Place(DiagramBox Frame, DiagramBox? Title, IReadOnlyList<DiagramBox> Boxes);

    private const double OneLine = 82, TwoLines = 108, WholeBox = 104, GateRoom = 178;

    private static bool Chained(Shape shape, int s) => shape.Of(s).Any(i => shape.Jobs[i].Waits.Any(w => shape.Jobs[w].Stage == s));

    /// <summary>The stages whose line has to go past a column (or a row): it gets a way of its own there, beside the stages.</summary>
    private static List<int> Passing(Shape shape, int[] rank, int between) =>
        Enumerable.Range(0, rank.Length).Where(from => rank[from] < between && Enumerable.Range(0, rank.Length).Any(to => rank[to] > between && Direct(shape, to).Contains(from))).ToList();

    /// <summary>The ways past columns and rows: by the stage a line comes from and the column it goes past.</summary>
    private sealed class Ways : Dictionary<(int From, int Rank), DiagramBox> { }

    /// <summary>Stages from left to right, a column for each that has to wait for the last, with the jobs one under another.</summary>
    private static (List<Place> Places, double Width, double Height) InColumns(Shape shape, int[] rank, bool[] gated, Ways ways)
    {
        const double past = 10;
        int columns = rank.Max() + 1;
        var gap = Enumerable.Range(0, columns).Select(c => Enumerable.Range(0, rank.Length).Any(s => rank[s] == c && gated[s]) ? GateRoom : c == 0 ? 0.0 : 66).ToArray();
        double wide = Math.Clamp((1560 - gap.Sum()) / columns, 196, 330);
        double high = shape.Jobs.Any(j => !shape.Whole(j.Stage) && FigureKit.WidthOf(j.Name, 24) > wide - 28 - 72) ? TwoLines : OneLine;
        double High(int s) => shape.Whole(s) ? WholeBox : 56 + shape.Stages[s].Jobs.Count * high + (shape.Stages[s].Jobs.Count - 1) * (Chained(shape, s) ? 30 : 12) + 16;
        double Column(int c)
        {
            var own = Enumerable.Range(0, rank.Length).Where(s => rank[s] == c).ToList();
            return own.Sum(High) + (own.Count - 1) * 36 + Passing(shape, rank, c).Count * (past + 36);
        }
        double tallest = Enumerable.Range(0, columns).Max(Column);
        var places = new Place[rank.Length];
        double x = 0;
        for (int c = 0; c < columns; c++)
        {
            x += gap[c];
            double y = (tallest - Column(c)) / 2;
            foreach (int s in Enumerable.Range(0, rank.Length).Where(s => rank[s] == c))
            {
                var frame = new DiagramBox(x, y, wide, High(s));
                double step = high + (Chained(shape, s) ? 30 : 12);
                places[s] = shape.Whole(s) ? new Place(frame, null, new[] { frame })
                    : new Place(frame, new DiagramBox(x + 18, y + 8, wide - 36, 42), shape.Stages[s].Jobs.Select((_, j) => new DiagramBox(x + 14, y + 56 + j * step, wide - 28, high)).ToList());
                y += frame.H + 36;
            }
            foreach (int from in Passing(shape, rank, c)) { ways[(from, c)] = new DiagramBox(x, y, wide, past); y += past + 36; }
            x += wide;
        }
        return (places.ToList(), x, tallest);
    }

    /// <summary>Stages one under another, with the jobs side by side: beside a file, and in an upright frame.</summary>
    private static (List<Place> Places, double Width, double Height) InRows(Shape shape, int[] rank, bool[] gated, double width, Ways ways)
    {
        const double least = 214, past = 10;
        double high = OneLine;
        (bool Beside, int Columns, double Name, double Wide, double High) Arrange(int s, double w)
        {
            if (shape.Whole(s)) return (false, 1, 0, w, WholeBox);
            int n = shape.Stages[s].Jobs.Count;
            double gap = Chained(shape, s) ? 34 : 12, down = Chained(shape, s) ? 30 : 12;
            (int Columns, double Wide, double High) In(double room, double extra)
            {
                int c = Math.Clamp((int)Math.Floor((room + gap) / (least + gap)), 1, n), rows = (n + c - 1) / c;
                return (c, (room - (c - 1) * gap) / c, extra + rows * high + (rows - 1) * down);
            }
            double name = Math.Clamp(w * 0.24, 130, 210);
            var over = In(w - 28, 56 + 16);
            var side = In(w - name - 32, 30);
            return w >= 560 && side.High <= over.High ? (true, side.Columns, name, side.Wide, side.High) : (false, over.Columns, 0, over.Wide, over.High);
        }
        int rows = rank.Max() + 1;
        List<int> Row(int r) => Enumerable.Range(0, rank.Length).Where(s => rank[s] == r).ToList();
        double Each(int r) => (width - (Row(r).Count - 1) * 24 - Passing(shape, rank, r).Count * (past + 24)) / Row(r).Count;
        if (Enumerable.Range(0, rows).Any(r => Row(r).Any(s => !shape.Whole(s) && shape.Stages[s].Jobs.Any(j => FigureKit.WidthOf(j.Name, 24) > Arrange(s, Each(r)).Wide - 72)))) high = TwoLines;
        var places = new Place[rank.Length];
        double y = 0;
        for (int r = 0; r < rows; r++)
        {
            var row = Row(r);
            if (r > 0 || row.Any(s => gated[s])) y += row.Any(s => gated[s]) ? 122 : 48;
            double each = Each(r), tall = row.Max(s => Arrange(s, each).High), x = 0;
            foreach (int s in row)
            {
                var (beside, columns, name, wide, _) = Arrange(s, each);
                var frame = new DiagramBox(x, y, each, tall);
                if (shape.Whole(s)) places[s] = new Place(frame, null, new[] { frame });
                else
                {
                    double gap = Chained(shape, s) ? 34 : 12, down = Chained(shape, s) ? 30 : 12, left = beside ? x + name + 18 : x + 14, top = beside ? y + 15 : y + 56;
                    places[s] = new Place(frame, beside ? new DiagramBox(x + 16, y + 10, name - 8, tall - 20) : new DiagramBox(x + 18, y + 8, each - 36, 42),
                        shape.Stages[s].Jobs.Select((_, j) => new DiagramBox(left + j % columns * (wide + gap), top + j / columns * (high + down), wide, high)).ToList());
                }
                x += each + 24;
            }
            foreach (int from in Passing(shape, rank, r)) { ways[(from, r)] = new DiagramBox(x, y, past, tall); x += past + 24; }
            y += tall;
        }
        return (places.ToList(), width, y);
    }

    /// <summary>A window with a file that scrolls to the lines that are lit.</summary>
    private sealed class FileView
    {
        private readonly FigureSheet _sheet;
        private readonly CodePanel _panel;
        private readonly Figure _paper;
        private readonly int _room, _count;
        private int _top;

        public FileView(FigureSheet sheet, DiagramBox at, PipelineFile file, double least = 20)
        {
            double bar = file.Name is null ? 0 : 42;
            _count = file.Code.Count;
            _room = Math.Max(3, (int)Math.Floor((at.H - bar - 28) / (least * FigureKit.CodeLine)));
            _sheet = sheet;
            _panel = sheet.CodeWindow(at.X, at.Y, at.W, at.H, file.Code, "yaml", file.Name, 24, true, Math.Min(_count, _room));
            // The lines stand on a paper of their own that moves under the window, and never over its title.
            var glass = sheet.Area(at.X, at.Y + bar, at.W, at.H - bar, "", "none", "none").On(_panel.Window);
            (glass.Corner, glass.Clips, glass.Layer) = (0, true, 1);
            _paper = sheet.Area(at.X, at.Y, at.W, at.H, "", "none", "none").On(glass);
            _paper.Shape = "none";
            foreach (var line in _panel.Lines.Concat(_panel.Numbers)) line.On(_paper);
        }

        /// <summary>The widest the window has to be for its lines in this size.</summary>
        public static double WideFor(PipelineFile file, double size) =>
            (file.Code.Select(l => l.Length).DefaultIfEmpty(1).Max() + file.Code.Count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length + 1.8) * size * FigureKit.CodeLetter + 44;

        public void Light(IReadOnlyList<(int From, int To)> blocks, double at, double? until)
        {
            if (blocks.Count == 0) return;
            int from = blocks[0].From - 1, to = blocks[^1].To - 1;
            if (_count > _room && (from < _top || to >= _top + _room))
            {
                _top = Math.Clamp(to - from + 1 >= _room ? from : from - 1, 0, _count - _room);
                _paper.Move(at, y: _paper.Y - _top * _panel.LineHeight, seconds: 0.55);
            }
            foreach (var (first, last) in blocks)
            {
                double top = _panel.Y(first - 1) - _panel.LineHeight / 2, high = (last - first + 1) * _panel.LineHeight, left = _panel.Window.X - _panel.Window.W / 2;
                foreach (var (wide, strong) in new[] { (_panel.Window.W, 0.16), (6.0, 1.0) })
                {
                    var band = _sheet.Area(left, top, wide, high, "", "accent", "none").On(_paper);
                    (band.Corner, band.Opacity, band.Layer, band.Name) = (0, strong, 1, wide > 6 ? $"lines {first}-{last}" : "");
                    band.Show(at, "fade", 0.3);
                    if (until is { } end) band.Hide(end);
                }
                // The numbers of the lines, else quiet, are read on the light as well.
                foreach (var number in _panel.Numbers.Skip(first - 1).Take(last - first + 1))
                {
                    number.Paint(at, ink: "#CBD5E1");
                    if (until is { } end) number.Paint(end, ink: "#8492A6");
                }
            }
        }
    }

    /// <summary>A door across the way: closed until someone allows what is behind it.</summary>
    private sealed class Gate
    {
        private readonly Figure _hinge, _waits, _open;

        /// <param name="across">The way goes from left to right; else down.</param>
        public Gate(FigureSheet sheet, double x, double y, string who, bool across, double wide, string name, double half = 46)
        {
            foreach (int side in new[] { -1, 1 })
            {
                var post = across ? sheet.Box(x, y + side * (half + 7), 16, 16, "", "soft", "none") : sheet.Box(x + side * (half + 7), y, 16, 16, "", "soft", "none");
                (post.Shape, post.Layer) = ("circle", 2);
            }
            // The door turns about one of its ends.
            _hinge = across ? sheet.Box(x, y - half - 4, 2, 2, "", "none", "none") : sheet.Box(x - half - 4, y, 2, 2, "", "none", "none");
            _hinge.Shape = "none";
            var door = (across ? sheet.Box(x, y, 12, half * 2, "", "warn", "none") : sheet.Box(x, y, half * 2, 12, "", "warn", "none")).On(_hinge);
            (door.Corner, door.Layer, door.Name) = (6, 2, "gate " + name);
            string wait = who.Length == 0 ? "Waits for approval" : "Waits for " + who, passed = who.Length == 0 ? "Approved" : "Approved by " + who;
            Figure Words(string text, string icon, string ink, string kind)
            {
                double iconX = across ? x : x + half + 44, textX = across ? x : x + half + 66;
                double iconY = across ? y + half + 36 : y;
                var sign = sheet.Icon(iconX, iconY, 30, icon, ink);
                var words = across ? sheet.Label(x, iconY + 20 + 21 * 1.4 * 1.5, wide, text, 21, "ink", "center", "regular", 3) : sheet.Label(textX, y, wide, text, 22, "ink", "left", "regular", 2);
                if (across) words.Rise = "top";
                words.Name = $"{kind} {name}";
                sign.On(words);
                return words;
            }
            _waits = Words(wait, "lock", "warn", "waits");
            _open = Words(passed, "tick", "good", "approved");
            _open.Opacity = 0;
        }

        public void Notice(double at) => _waits.Pulse(at, 1.08);

        public void Open(double at, bool across)
        {
            _hinge.Rotate(at, across ? 82 : -82, 0.6);
            _waits.Hide(at + 0.1, 0.2);
            _open.Fade(at + 0.3, 1, 0.3);
        }

        public void Close(double at)
        {
            _hinge.Rotate(at, 0, 0.4);
            _open.Hide(at, 0.2);
            _waits.Fade(at + 0.2, 1, 0.3);
        }
    }

    private static ScenePlan PlanStages(Pipeline p, PlanInput input)
    {
        var shape = Read(p);
        int n = shape.Stages.Count;
        if (n == 0) return new FigurePlan(new FigureSheet()) { End = 1 };
        var story = Tell(p, shape);
        var rank = Rank(shape);
        var who = shape.Stages.Select(s => Who(s.Approval)).ToArray();
        var gated = who.Select(w => w is not null).ToArray();
        bool tall = input.Tall, beside = p.File is { Code.Count: > 0 }, across = !tall && !beside;

        // Where everything stands: the clock on top, the stages (and the file beside or over them), a note at the bottom.
        bool noted = p.Steps.Any(s => s.Note is not null);
        double note = noted ? 96 : 20;
        FigureSheet sheet;
        List<Place> places;
        var ways = new Ways();
        void MoveWays(double dx, double dy) { foreach (var key in ways.Keys.ToList()) ways[key] = ways[key] with { X = ways[key].X + dx, Y = ways[key].Y + dy }; }
        DiagramBox? window = null;
        double headX, headY;
        if (across)
        {
            (places, double w, double h) = InColumns(shape, rank, gated, ways);
            double wide = Math.Max(1080, w + 60), high = Math.Max(h + 104 + note, wide * 0.47);
            sheet = new FigureSheet(wide, high);
            places = Moved(places, (wide - w) / 2, 92 + (high - 92 - note - h) / 2);
            MoveWays((wide - w) / 2, 92 + (high - 92 - note - h) / 2);
            (headX, headY) = (wide / 2, 46);
        }
        else if (tall)
        {
            (places, _, double h) = InRows(shape, rank, gated, 960, ways);
            double file = beside ? Math.Min(p.File!.Code.Count * 22 * FigureKit.CodeLine + 78, 520) : 0, top = beside ? file + 40 : 10;
            sheet = new FigureSheet(1000, top + 88 + h + note + 10);
            if (beside) window = new DiagramBox(20, 12, 960, file);
            places = Moved(places, 20, top + 84);
            MoveWays(20, top + 84);
            (headX, headY) = (500, top + 38);
        }
        else
        {
            double file = Math.Clamp(FileView.WideFor(p.File!, 22), 460, 780), room = 1600 - file - 76;
            (places, _, double h) = InRows(shape, rank, gated, room, ways);
            double high = Math.Max(760, h + 96 + note);
            sheet = new FigureSheet(1600, high);
            window = new DiagramBox(16, 14, file, high - note - 22);
            places = Moved(places, file + 60, 88 + (high - 88 - note - h) / 2);
            MoveWays(file + 60, 88 + (high - 88 - note - h) / 2);
            (headX, headY) = (file + 60 + room / 2, 46);
        }
        var view = window is { } win ? new FileView(sheet, win, p.File!, tall ? 22 : 20) : null;

        // How long each step is seen, and the pipeline's clock over them; a gate that opens on the way holds the clock.
        const double hold = 0.95;
        var beats = story.Beats;
        double Lasts(Beat b)
        {
            if (b.To - b.From < 1e-9) return 0;
            var run = story.Runs[b.Run];
            int done = run.Stages.Count(s => s.State != JobEnd.Skipped && s.End > b.From + 1e-9 && s.End <= b.To + 1e-9);
            return Math.Clamp(10 * (b.To - b.From) / Math.Max(1e-9, run.Total), 1.4, 1.6 + 1.5 * Math.Max(1, done));
        }
        var takes = beats.Select(b => b.Approves ? 1.1 : b.Again ? 0.9 : b.To - b.From < 1e-9 && b.Opens.Count == 0 ? 0.6 : 0.35 + Lasts(b) + hold * b.Opens.Count + 0.4).ToList();
        var at = input.Steps(story.Given, takes, 1, 0.9, 0.9);
        var clocks = story.Runs.Select(_ => new StoryClock()).ToList();
        var opened = new List<(int Stage, double At, int Run)>();
        for (int k = 0; k < beats.Count; k++)
        {
            var b = beats[k];
            var run = story.Runs[b.Run];
            if (b.Approves) opened.Add((b.Stage, at[k] + 0.15, b.Run));
            double t = at[k] + 0.35, from = b.From, whole = Lasts(b);
            foreach (int g in b.Opens.OrderBy(g => run.Stages[g].Start))
            {
                double until = Math.Clamp(run.Stages[g].Start, from, b.To), part = whole <= 0 ? 0 : whole * (until - from) / (b.To - b.From);
                if (part > 0) clocks[b.Run].Add(t, part, from, until);
                (t, from) = (t + part, until);
                opened.Add((g, t + 0.05, b.Run));
                t += hold;
            }
            if (b.To - from > 1e-9) clocks[b.Run].Add(t, whole * (b.To - from) / (b.To - b.From), from, b.To);
        }
        var again = Enumerable.Range(0, beats.Count).Where(k => beats[k].Again && beats[k].Run > 0).Select(k => (At: at[k], beats[k].Run)).ToList();
        double Until(int run) => again.FirstOrDefault(a => a.Run == run + 1).At is > 0 and var next ? next : double.PositiveInfinity;

        // The stages, each with its jobs; what has not run yet is quiet.
        var sounds = new List<(double, string)>();
        var frames = new Figure[n];
        var boxes = new Figure[shape.Jobs.Count];
        // A stage's own box has its name on one line, or all of them have it on two.
        bool wrapped = Enumerable.Range(0, n).Any(s => shape.Whole(s) && FigureKit.WidthOf(shape.Stages[s].Name, 28) > places[s].Frame.W - 80);
        for (int s = 0; s < n; s++)
        {
            var place = places[s];
            bool whole = shape.Whole(s);
            var frame = frames[s] = sheet.Area(place.Frame.X, place.Frame.Y, place.Frame.W, place.Frame.H, "", whole ? "none" : "panel", whole ? "none" : "line");
            (frame.Corner, frame.Opacity, frame.Name) = (14, 0.62, "stage " + shape.Stages[s].Name);
            if (place.Title is { } title)
            {
                bool besideIt = title.H > 60;
                var name = besideIt ? sheet.Label(title.X, title.CY, title.W, shape.Stages[s].Name, 26, "ink", "left", "semibold", 2) : sheet.Label(title.X, title.CY, title.W, shape.Stages[s].Name, 26, "ink", "left", "semibold");
                name.On(frame).Name = "name " + shape.Stages[s].Name;
            }
            for (int j = 0; j < place.Boxes.Count; j++) boxes[shape.First[s] + j] = Job(sheet, shape, shape.First[s] + j, place.Boxes[j], frame, whole, wrapped, story, clocks, again, sounds);
            // Inside a stage, an arrow from a job to the one beside or under it that waits for it.
            for (int j = 1; j < place.Boxes.Count; j++)
            {
                int i = shape.First[s] + j;
                if (!shape.Jobs[i].Waits.Contains(i - 1)) continue;
                if (Math.Abs(place.Boxes[j].Y - place.Boxes[j - 1].Y) > 1 && Math.Abs(place.Boxes[j].X - place.Boxes[j - 1].X) > 1) continue;
                sheet.Link(boxes[i - 1], boxes[i], "straight", "soft", 2.5).On(frame).Gap = 3;
            }
            for (int r = 0; r < story.Runs.Count; r++)
            {
                var time = story.Runs[r].Stages[s];
                if (time.State == JobEnd.Skipped || clocks[r].Starts(time.Start) is not { } from) continue;
                frame.Fade(from - 0.15, 1, 0.3);
                if (!whole && clocks[r].Ends(time.End) is { } to) frame.Paint(to + 0.1, edge: time.State == JobEnd.Failed ? "bad" : "good", thick: 3);
            }
            foreach (var (t, _) in again) { frame.Fade(t, 0.62, 0.3); if (!whole) frame.Paint(t, edge: "line", thick: 2); }
        }

        // The ways between them, and the gates.
        var bends = ways.ToDictionary(w => w.Key, w =>
        {
            // Nothing is seen of the place itself: the line goes through it.
            var bend = sheet.Area(w.Value.X, w.Value.Y, w.Value.W, w.Value.H, "", "none", "none");
            bend.Shape = "none";
            return bend;
        });
        for (int s = 0; s < n; s++)
        {
            foreach (int from in Direct(shape, s))
            {
                var stops = Enumerable.Range(rank[from] + 1, Math.Max(0, rank[s] - rank[from] - 1)).Select(r => bends[(from, r)]).Prepend(frames[from]).Append(frames[s]).ToList();
                var lines = new List<Figure>();
                for (int k = 1; k < stops.Count; k++)
                {
                    bool last = k == stops.Count - 1;
                    var link = sheet.Link(stops[k - 1], stops[k], "elbow", "soft", 4, last ? "arrow" : "none");
                    (link.FromSide, link.ToSide, link.Layer) = across ? ("right", "left", -1) : ("bottom", "top", -1);
                    lines.Add(link);
                    if (last) continue;
                    var (a, b) = (ways[(from, rank[from] + k)], stops[k]);
                    lines.Add(across ? sheet.Line(b.X - a.W / 2 - 4, b.Y, b.X + a.W / 2 + 4, b.Y, "soft", 4) : sheet.Line(b.X, b.Y - a.H / 2 - 4, b.X, b.Y + a.H / 2 + 4, "soft", 4));
                    lines[^1].Name = $"past {shape.Stages[from].Name} {shape.Stages[s].Name}";
                }
                foreach (var link in lines)
                {
                    link.Layer = -1;
                    for (int r = 0; r < story.Runs.Count; r++)
                        if (story.Runs[r].Stages[s] is { State: not JobEnd.Skipped } time && clocks[r].Starts(time.Start) is { } go) link.Paint(go - 0.1, edge: "accent");
                    foreach (var (t, _) in again) link.Paint(t, edge: "soft");
                }
            }
            if (who[s] is not { } person) continue;
            var f = places[s].Frame;
            var gate = across ? new Gate(sheet, f.X - GateRoom * 0.42, f.CY, person, true, GateRoom - 22, shape.Stages[s].Name)
                : new Gate(sheet, f.CX, f.Y - 52, person, false, places.Max(x => x.Frame.Right) - f.CX - 110, shape.Stages[s].Name, 34);
            foreach (var (stage, t, _) in opened) if (stage == s) { gate.Open(t, across); sounds.Add((t, "click")); }
            foreach (var (t, _) in again) gate.Close(t);
            // It is noticed when the pipeline gets there and someone still has to say yes.
            for (int r = 0; r < story.Runs.Count; r++)
                if (shape.Needs[s].Count > 0 && clocks[r].Ends(shape.Needs[s].Max(k => story.Runs[r].Stages[k].End)) is { } there && !opened.Any(o => o.Stage == s && o.Run == r && o.At < there + 0.8)) gate.Notice(there + 0.3);
        }

        // What each step is about is lit, with its lines in the file.
        for (int k = 0; k < beats.Count; k++)
        {
            var b = beats[k];
            double? until = k + 1 < beats.Count ? at[k + 1] : null;
            if (b.Stage >= 0 && !b.Again)
            {
                var lit = b.Job >= 0 || shape.Whole(b.Stage) ? boxes[b.Job >= 0 ? b.Job : shape.First[b.Stage]] : frames[b.Stage];
                lit.Light(at[k], until ?? at[k] + takes[k] + 1);
                view?.Light(shape.Blocks[b.Stage], at[k], until);
            }
            else if (b.Stage < 0 && b.To > b.From)
                foreach (int s in Enumerable.Range(0, n))
                    if (story.Runs[b.Run].Stages[s] is { State: not JobEnd.Skipped } time && time.Start >= b.From - 1e-9 && clocks[b.Run].Starts(time.Start) is { } from && clocks[b.Run].Ends(time.End) is { } to)
                        view?.Light(shape.Blocks[s], from, to);
        }

        // The clock, and how it went.
        if (p.Machines is { } machines && machines < shape.Jobs.Count)
        {
            string many = machines == 1 ? "1 machine" : $"{machines} machines";
            var label = sheet.Label(across ? places.Min(x => x.Frame.X) : headX - (tall ? 480 : 380), headY, 240, many, 24, "soft", "left");
            (label.Icon, label.Name) = ("server", "machines");
        }
        int RunAt(double t) => again.LastOrDefault(a => a.At <= t).Run;
        double end = beats.Count > 0 ? at[^1] + takes[^1] : 1;
        var clock = shape.Timed ? sheet.Label(headX - 96, headY, 260, "", 34, "ink", "left", "semibold") : null;
        if (clock is not null)
        {
            (clock.Icon, clock.Name) = ("clock", "clock");
            clock.Words = t => PipelineRuns.Time(clocks[RunAt(t)].At(t));
        }
        for (int r = 0; r < story.Runs.Count; r++)
        {
            var run = story.Runs[r];
            double? done = run.Total <= 0 ? null : clocks[r].Ends(run.Total);
            if (done is not { } t) continue;
            string took = shape.Timed ? (run.Passed ? " in " : " after ") + PipelineRuns.Time(run.Total) : "";
            var result = sheet.Label(headX, headY, 560, (run.Passed ? "Passed" : "Failed") + took, 34, run.Passed ? "good" : "bad", "center", "semibold");
            (result.Icon, result.Name) = (run.Passed ? "tick" : "cross", $"result {r + 1}");
            result.Show(t + 0.25, "pop");
            clock?.Fade(t + 0.1, 0, 0.15);
            if (double.IsFinite(Until(r))) { result.Hide(Until(r)); clock?.Fade(Until(r) + 0.2, 1, 0.2); }
            sounds.Add((t + 0.25, run.Passed ? "chime" : "hit"));
            end = Math.Max(end, t + 0.8);
        }
        if (noted)
        {
            var words = sheet.Label(sheet.Width / 2, sheet.Height - 48, sheet.Width - 80, "", 30, "soft", "center", "regular", 2);
            words.Name = "note";
            for (int k = 0; k < story.Notes.Count; k++) if (story.Notes[k] is { } text) words.Say(at[k], text);
        }
        return new FigurePlan(sheet) { Steps = at, End = end, Notes = shape.Notes, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }

    private static List<Place> Moved(List<Place> places, double dx, double dy)
    {
        DiagramBox M(DiagramBox b) => b with { X = b.X + dx, Y = b.Y + dy };
        return places.Select(p => new Place(M(p.Frame), p.Title is { } t ? M(t) : null, p.Boxes.Select(M).ToList())).ToList();
    }

    /// <summary>The stages a stage waits for, without those that one of the others already waits for: one line says it.</summary>
    private static IEnumerable<int> Direct(Shape shape, int s)
    {
        bool Before(int a, int b, int deep = 0) => deep < 20 && shape.Needs[b].Any(k => k == a || Before(a, k, deep + 1));
        return shape.Needs[s].Where(a => !shape.Needs[s].Any(b => b != a && Before(a, b)));
    }

    /// <summary>A job's box: a dot that says how it stands, its name, and its time; it fills from the left as it runs.</summary>
    private static Figure Job(FigureSheet sheet, Shape shape, int i, DiagramBox at, Figure frame, bool whole, bool wrapped, Story story, IReadOnlyList<StoryClock> clocks, IReadOnlyList<(double At, int Run)> again, List<(double, string)> sounds)
    {
        var job = shape.Jobs[i];
        var box = sheet.Area(at.X, at.Y, at.W, at.H, "", whole ? "panel" : "back", "line").On(frame);
        (box.Corner, box.Clips, box.Name) = (whole ? 14 : 10, true, "job " + job.Name);
        var fill = sheet.Box(at.X - at.W / 2, at.CY, at.W, at.H, "", "accent", "none").On(box);
        (fill.Corner, fill.Opacity, fill.Name) = (0, 0.24, "progress " + job.Name);
        bool two = whole ? wrapped : at.H > OneLine + 1;
        double size = whole && !wrapped ? 28 : 24, dotX = at.X + (whole ? 38 : 32), left = at.X + (whole ? 68 : 58), up = two ? 17 : whole ? 18 : 15, down = two ? 34 : whole ? 22 : 19;
        var dot = sheet.Box(dotX, at.CY, whole ? 38 : 32, whole ? 38 : 32, "", "none", "soft").On(box);
        (dot.Shape, dot.Thick, dot.Layer) = ("circle", 2.5, 1);
        var name = sheet.Label(left, at.CY, at.Right - 12 - left, job.Name, size, "ink", "left", "semibold", two ? 2 : 1).On(box);
        (name.Layer, name.Name) = (2, "job name " + job.Name);
        var time = sheet.Label(left, at.CY + down, at.Right - 12 - left, "", 21, "ink", "left").On(box);
        (time.Layer, time.Name) = (2, "time " + job.Name);
        void Sign(string icon, string ink, double from, double? until)
        {
            var sign = sheet.Icon(dotX, at.CY, whole ? 24 : 20, icon, ink).On(box);
            (sign.Layer, sign.Name) = (3, $"{icon} {job.Name}");
            sign.Show(from, "pop", 0.3);
            if (until is { } end) sign.Hide(end, 0.15);
        }
        // What the line under the name says: the time as it runs, then the time it took.
        var said = new List<(double At, Func<double, string> Words)>();
        time.Words = t => said.LastOrDefault(x => x.At <= t).Words?.Invoke(t) ?? "";
        for (int r = 0; r < story.Runs.Count; r++)
        {
            var one = story.Runs[r].Times[i];
            var clock = clocks[r];
            double? next = again.FirstOrDefault(a => a.Run == r + 1).At is > 0 and var reset ? reset : null;
            if (one.State == JobEnd.Skipped)
            {
                if (clock.Ends(one.Start) is not { } known) continue;
                said.Add((known + 0.2, _ => "skipped"));
                name.Move(known + 0.15, y: at.CY - up, seconds: 0.25);
                Sign("minus", "soft", known + 0.2, next);
            }
            else if (clock.Starts(one.Start) is { } from)
            {
                name.Move(from - 0.1, y: at.CY - up, seconds: 0.25);
                box.Paint(from, edge: "accent", thick: 3);
                dot.Paint(from, fill: "accent", edge: "accent");
                double start = one.Start, long_ = one.End - one.Start;
                said.Add((from, shape.Timed ? t => PipelineRuns.Time(Math.Clamp(clock.At(t) - start, 0, long_)) : _ => "running"));
                foreach (var (t, seconds, share) in clock.Between(one.Start, one.End)) fill.Move(t, x: at.X - at.W / 2 + at.W * share, seconds: seconds, ease: Ease.Line);
                double? to = long_ < 1e-9 ? from + 0.2 : clock.Ends(one.End);
                Sign("play", "on-accent", from, to ?? next);
                if (to is { } done)
                {
                    bool failed = one.State == JobEnd.Failed;
                    string tone = failed ? "bad" : "good", took = PipelineRuns.Time(long_);
                    said.Add((done, _ => failed ? job.MayFail ? "failed (allowed)" : shape.Timed ? "failed after " + took : "failed" : shape.Timed ? took : "passed"));
                    box.Paint(done, fill: tone + "-soft", edge: tone, thick: 2.5);
                    dot.Paint(done, fill: tone, edge: tone);
                    fill.Hide(done, 0.25);
                    Sign(failed ? "cross" : "tick", "on-" + tone, done, next);
                    if (failed) box.Pulse(done, 1.04);
                    sounds.Add((done, failed ? "hit" : "tick"));
                }
            }
            if (next is not { } clear) continue;
            said.Add((clear, _ => ""));
            name.Move(clear + 0.1, y: at.CY, seconds: 0.25);
            box.Paint(clear, fill: whole ? "panel" : "back", edge: "line", thick: 2);
            dot.Paint(clear, fill: "none", edge: "soft");
            fill.Hide(clear, 0.1).Move(clear + 0.15, x: at.X - at.W / 2, seconds: 0).Fade(clear + 0.2, 0.24, 0.05);
        }
        return box;
    }
}

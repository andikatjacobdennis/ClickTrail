using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>
/// Draws an editor scene: the window with its tabs, margin, code and output on one side, and the panels that go with it
/// beside it (or under it in an upright frame). It goes through the steps in time order; each part says when it is done, so
/// the next one starts after it.
/// </summary>
internal sealed partial class EditorDrawing
{
    // The window is dark on every background, so what stands in it has colours of its own.
    private const string TextInk = "#E2E8F0", SoftInk = "#8FA0B8", Chip = "#1E293B", Rule = "#475569", GoodInk = "#4ADE80", BadInk = "#FA8080", WarnInk = "#FBBF24", NameInk = "#7DD3FC";
    // An upright sheet 960 wide has about this much height under the title before it gets narrower than the frame.
    private const double Bar = 46, Quiet = 0.45, TallMost = 1140;

    private readonly Editor _e;
    private readonly Scene _scene;
    private readonly PlanInput _in;
    private readonly EditorWalk _walk;
    private readonly bool _tall;
    private readonly FigureSheet _sheet = new();
    private readonly List<string> _notes = new();
    private readonly List<double> _keys = new();
    private readonly List<(double At, KeyKind Kind)> _otherKeys = new();
    private readonly List<(double At, string Sound)> _sounds = new();

    /// <summary>A line on the sheet: what stands on its row moves and fades with it.</summary>
    private sealed class Drawn
    {
        public required int Id { get; init; }
        public required int File { get; init; }
        public required Figure Row { get; init; }
        public required Figure Line { get; init; }
        public required Figure Number { get; init; }
        public required string First { get; init; }
        public Figure? Value { get; set; }
        public Figure? ValueWords { get; set; }
        public Figure? Fold { get; set; }
        public Figure? Stop { get; set; }
        public string? ValueText { get; set; }
        public int Folds { get; set; }
        public double Y { get; set; }
        public double Seen { get; set; } = 1;
        /// <summary>Its number is as bright as its words: the lesson is on this line.</summary>
        public bool Bright { get; set; }
        /// <summary>How far to the right the signs of an error behind it reach.</summary>
        public double Behind { get; set; }
        /// <summary>Its text as it is typed and changed.</summary>
        public List<(double At, string Text)> Said { get; } = new();
        public string Now => Said.Count > 0 ? Said[^1].Text : First;
    }

    /// <summary>A file's lines on a page that moves up and down behind the window.</summary>
    private sealed class Page
    {
        public required int File { get; init; }
        public required Figure Paper { get; init; }
        public required Figure Side { get; init; }
        public double Scroll { get; set; }
        public double Height { get; set; }
        public Dictionary<int, double> Places { get; } = new();
        public Figure? Arrow { get; set; }
        public int? ArrowOn { get; set; }
        public List<(Figure Bar, Figure Band)> Bands { get; } = new();
        public int BandsLit { get; set; }
        public Dictionary<int, Figure> Waiting { get; } = new();
        public Figure? Map { get; set; }
        public string MapData { get; set; } = "";
        public Figure? MapBox { get; set; }
    }

    private readonly List<Page> _pages = new();
    private readonly Dictionary<int, Drawn> _rows = new();
    /// <summary>When each line this step changes is done.</summary>
    private readonly Dictionary<int, double> _doneAt = new();
    private readonly List<(double At, int File)> _fronts = new();
    private readonly List<Figure> _tabs = new();
    private Figure _window = null!, _view = null!;
    private Figure? _tabLight, _caret, _note;
    private int _front;

    private double _w, _h, _size, _lh, _letter, _chip, _count, _viewTop, _viewH, _codeLeft, _numberLeft, _numberW, _marginLeft, _coverLeft, _blameW, _lineW, _tipH, _bar;
    private bool _map, _margin;
    private int _longest, _digits;

    public EditorDrawing(Editor e, Scene scene, PlanInput input)
    {
        (_e, _scene, _in, _tall) = (e, scene, input, input.Tall);
        _walk = Editors.Walk(e);
    }

    public FigurePlan Plan()
    {
        if (_walk.Files.Count == 0) return new FigurePlan(_sheet);
        Measure();
        Frame();
        DrawPanels();
        var first = _walk.States[0];
        for (int f = 0; f < _pages.Count; f++) Map(f, first, 0);
        Follow(first, null, 0);
        var steps = _walk.Steps;
        var given = steps.Select(s => s.At).ToList();
        var takes = new List<double>();
        var times = new List<double>();
        double end = 0.8;
        for (int k = 0; k < steps.Count; k++)
        {
            // Each step's time depends only on those before it, so it is asked for once they are drawn and how long they take is known.
            double at = _in.Steps(given.Take(k + 1).ToList(), takes)[k];
            times.Add(at);
            double done = Step(k, at);
            takes.Add(Math.Max(0.4, done - at));
            end = Math.Max(end, done);
        }
        foreach (var d in _rows.Values.Where(d => d.Said.Count > 0))
        {
            var said = d.Said.OrderBy(x => x.At).ToArray();
            string start = d.First;
            d.Line.Words = t =>
            {
                string now = start;
                foreach (var (at, text) in said) { if (at > t) break; now = text; }
                return now;
            };
        }
        NameWords(times);
        return new FigurePlan(_sheet) { Steps = times, Keys = _keys, OtherKeys = _otherKeys, Sounds = _sounds, Notes = _notes, End = end + 0.2 };
    }

    // ------------------------------------------------------------------ how large everything is

    private bool Has(string panel, bool used) => used && Editors.Shows(_e, panel, true);

    private bool _watch, _output, _stack, _tests, _blame, _cover, _classes, _resources, _remarks;
    private double _outputH;
    private int _outputLines;

    private static string AuthorLabel(EditorAuthor a) => string.IsNullOrWhiteSpace(a.Date) ? a.By : $"{a.By} · {a.Date}";

    /// <summary>How many rows a tip takes: one line of words, or two when it is long.</summary>
    private double TipLines(double w) => _walk.States.Any(s => s.Mistake is { } m && FigureKit.WidthOf(m.Message, TipSize) + 70 > w * 0.8) ? 2.85 : 1.75;

    private double TipSize => _tall ? 20 : 22;

    private void Measure()
    {
        var states = _walk.States;
        var last = states[^1];
        var fronts = states.Select(s => s.Front).Concat(_walk.Moves.SelectMany(m => m.Thrown?.Passed.Select(p => p.File) ?? Array.Empty<int>())).ToHashSet();
        _watch = Has("watch", states.Any(s => s.Watch.Count > 0));
        _output = Has("output", last.Output.Count > 0);
        _stack = Has("stack", states.Any(s => s.Stack.Count > 1));
        _tests = Has("tests", _e.Tests.Count > 0);
        _blame = Has("blame", _walk.Files.Any(f => f.Authors.Count > 0));
        _cover = Has("coverage", _walk.Files.Any(f => f.Covered is not null));
        _classes = Editors.Shows(_e, "classes", _e.Classes is not null) && (_e.Classes is { Count: > 0 } || _walk.Readers.Any(r => r.Classes.Count > 0));
        _resources = Has("resources", _walk.Readers.Any(r => Editors.Resources(_e, r).Count > 0));
        _remarks = last.Remarks.Count > 0;
        _bar = _walk.Files.All(f => f.Name.Length == 0) ? 0 : Bar;
        _margin = _e.Debug || states.Any(s => s.Arrow is not null || s.Stops.Count > 0);

        double tip = states.Any(s => s.Mistake is not null) ? TipLines(_tall ? 960 : 1000) : 0;
        double most = Longest(fronts, tip);

        _outputLines = Math.Clamp(last.Output.Count, 1, _tall ? 4 : 5);
        _outputH = _output ? 44 + _outputLines * 31 + 10 : 0;
        _blameW = _blame ? Math.Clamp(_walk.Files.SelectMany(f => f.Authors).Select(a => AuthorLabel(a).Length).DefaultIfEmpty(1).Max() * 20 * 0.52 + 30, 110, 250) : 0;
        double noteH = _walk.Steps.Any(s => !string.IsNullOrWhiteSpace(s.Note)) ? 66 : 0, full = _tall ? TallMost : 820;

        PlacePanels(full - noteH, out double codeMost, out double columnH);
        double beside = _panelsW > 0 ? _panelsW + Gap : 0, biggest = _tall ? 25 : 28;
        double digits = _digits + 1.0, fixedW = 16 + _blameW + (_cover ? 28 : 0) + (_margin ? 50 : 0) + (_remarks ? 60 : 0) + 36;
        // The window is as wide as its code asks for, so that short code is not a small thing in a large empty window.
        _w = _tall ? 960 : Math.Clamp((_longest + digits) * FigureKit.CodeLetter * biggest + fixedW, Math.Max(560, 1160 - beside), 1600 - beside);
        double least = _tall ? 17.5 : 20.5 * (_w + beside) / 1600;
        double ForWidth(bool map) => (_w - fixedW - (map ? 64 : 0)) / ((_longest + digits) * FigureKit.CodeLetter);
        double room = codeMost - _bar - 24 - _outputH, byHeight = room / (most * FigureKit.CodeLine), usual = _tall ? 22 : 24.5;
        double size = Math.Min(biggest, ForWidth(false));
        bool scrolls = false;
        if (byHeight < size)
        {
            if (byHeight >= (_tall ? 20 : 22)) size = byHeight;
            else
            {
                scrolls = true;
                // A file that is only a line or two too long needs no map.
                _map = _e.Panels is null ? most > room / (usual * FigureKit.CodeLine) * 1.5 : Editors.Shows(_e, "map", true);
                size = Math.Min(Math.Min(size, usual), ForWidth(_map));
            }
        }
        if (size < least)
        {
            _notes.Add($"A line of code is {_longest} letters long with what stands behind it: it is cut off at the window's edge. Break it, or show less beside the code.");
            size = least;
        }
        _size = Math.Round(size * 4) / 4;
        _lh = Math.Round(_size * FigureKit.CodeLine * 2) / 2;
        _letter = _size * FigureKit.CodeLetter;
        _chip = Math.Max(_size * 0.88, least);
        _count = Math.Max(_size * 0.82, least);
        _tipH = tip * _lh;
        double natural = _bar + 24 + _outputH + (scrolls ? Math.Floor(room / _lh) : most) * _lh;
        _h = _tall ? natural : Math.Max(natural, Math.Min(columnH, codeMost));
        _viewTop = _bar + 12;
        _viewH = _h - _bar - 24 - _outputH;
        if (scrolls) _viewH = Math.Floor(_viewH / _lh + 0.01) * _lh;
        double x = 16 + _blameW;
        _coverLeft = x;
        if (_cover) x += 28;
        _marginLeft = x;
        if (_margin) x += 50;
        _numberLeft = x;
        _numberW = _digits * _count * FigureKit.CodeLetter + 2;
        _codeLeft = x + _numberW + _size * 0.85;
        _lineW = (_longest + 6) * _letter;
        double total = _tall ? PanelsUnder(_h, full - noteH) : Math.Max(_h, columnH);
        (_sheet.Width, _sheet.Height) = (_tall ? 960 : _w + beside, total + noteH);
        if (noteH > 0)
        {
            _note = _sheet.Label(_sheet.Width / 2, total + noteH - 24, _sheet.Width - 40, "", 28, "ink", "center", "regular");
            _note.Name = "note";
        }
        if (!_tall) FitPanels(total);
    }

    /// <summary>The longest line there is at any time, with what stands behind it, in letters; and the most rows.</summary>
    private double Longest(HashSet<int> fronts, double tip)
    {
        var states = _walk.States;
        _longest = 1;
        double most = 1;
        for (int k = 0; k < states.Count; k++)
        {
            var s = states[k];
            for (int f = 0; f < s.Files.Count; f++)
            {
                if (!fronts.Contains(f)) continue;
                double rows = s.Files[f].Count(r => !r.Hidden);
                if (s.Mistake is { } m && s.Files[f].Any(r => r.Id == m.Row)) rows += tip;
                // A list of suggestions needs its room under the line.
                if (k > 0 && _walk.Moves[k - 1].Pick is { } pick && s.Files[f].Any(r => r.Id == pick.Row))
                    rows = Math.Max(rows, s.Files[f].TakeWhile(r => r.Id != pick.Row).Count(r => !r.Hidden) + 1.5 + pick.Items.Count);
                most = Math.Max(most, rows);
                _digits = Math.Max(_digits, s.Files[f].Count.ToString(CultureInfo.InvariantCulture).Length);
                // Arrows of uses run beside the code, with their counts.
                int beside = s.Uses is not null && f == s.Front ? 6 + 4 * Math.Min(MostWays, _walk.ReaderOf(s).Uses.Count(u => u.Places.Count > 0 && u.Places[0].File == f)) : 0;
                foreach (var r in s.Files[f])
                {
                    if (r.Hidden) continue;
                    int letters = r.Text.Length + beside;
                    if (s.Ran.TryGetValue(r.Id, out var ran)) letters += (int)Math.Ceiling(ran.Length * 0.9) + 4;
                    if (r.Folds > 0) letters += 13;
                    _longest = Math.Max(_longest, letters);
                }
            }
        }
        var last = states[^1];
        foreach (var m in _walk.Moves)
            if (m.Thrown is { } thrown)
            {
                if (last.Row(thrown.From) is { } raised) _longest = Math.Max(_longest, raised.Text.Length + (int)(thrown.Error.Length * 0.95) + 6);
                if (thrown.Caught is { } handler && last.Row(handler) is { } takes) _longest = Math.Max(_longest, takes.Text.Length + 17);
            }
        // Room for the arrows beside the code.
        if (_walk.Moves.Any(m => m.Called is not null || m.Returned is not null || m.Thrown is not null)) _longest += 3;
        return most;
    }

    // ------------------------------------------------------------------ the window

    private void Frame()
    {
        _window = _sheet.Area(0, 0, _w, _h, "", "window", "line");
        (_window.Corner, _window.Shadow, _window.Clips, _window.Name) = (14, true, true, "window");
        var states = _walk.States;
        if (_bar > 0)
        {
            var band = _sheet.Area(0, 0, _w, _bar, "", Chip, "none").On(_window);
            band.Corner = 0;
            var wide = _walk.Files.Select(f => Math.Clamp(f.Name.Length * 20 * 0.55 + 44, 96, 300)).ToList();
            double fit = Math.Min(1, (_w - 24) / wide.Sum()), x = 12;
            for (int f = 0; f < wide.Count; f++)
            {
                double w = wide[f] * fit;
                bool front = f == states[0].Front;
                var tab = _sheet.Area(x, 6, w, _bar - 6, _walk.Files[f].Name, front ? "window" : "none", "none", front ? TextInk : SoftInk, 20).On(_window);
                (tab.Shape, tab.Corner, tab.Font, tab.Layer, tab.Name) = ("tab", 9, "semibold", 1, "tab " + _walk.Files[f].Name);
                _tabs.Add(tab);
                x += w;
            }
            var lit = _tabs[states[0].Front];
            _tabLight = _sheet.Area(lit.X - lit.W / 2 + 9, 6, lit.W - 18, 3, "", "accent", "none").On(_window);
            (_tabLight.Corner, _tabLight.Layer, _tabLight.Name) = (1.5, 2, "tab light");
        }
        _view = _sheet.Area(0, _viewTop - 4, _w, _viewH + 8, "", "none", "none").On(_window);
        (_view.Corner, _view.Clips, _view.Layer, _view.Name) = (0, true, 1, "view");
        _front = states[0].Front;
        _fronts.Add((0, _front));
        for (int f = 0; f < _walk.Files.Count; f++)
        {
            Figure Unseen(Figure on)
            {
                var u = _sheet.Area(0, _viewTop, _w, _viewH, "", "none", "none").On(on);
                (u.Shape, u.Opacity) = ("none", f == _front ? 1 : 0);
                return u;
            }
            var paper = Unseen(_view);
            paper.Name = "page " + (f + 1);
            var side = Unseen(_window);
            side.Layer = 2;
            _pages.Add(new Page { File = f, Paper = paper, Side = side });
            Arrange(f, states[0], 0, 0);
            Blame(f);
        }
        if (_cover && _walk.States[^1].Runs == 0) Cover(states[0], 0);
        if (_output) OutputPanel();
    }

    private Drawn AddRow(int file, EditorRow row, int number, double y, bool typed)
    {
        var line = _walk.Files[file];
        var unseen = _sheet.Box(_w / 2, y, _w, _lh, "", "none", "none").On(_pages[file].Paper);
        (unseen.Shape, unseen.Layer) = ("none", 2);
        string name = (file == 0 ? "" : line.Name + " ") + (typed ? "typed " : "line ") + number;
        var code = _sheet.Code(_codeLeft, y, _lineW, row.Text, line.Language, _size).On(unseen);
        (code.Ink, code.Layer, code.H, code.Name) = (TextInk, 2, _lh, name);
        var count = _sheet.Label(_numberLeft, y, _numberW, number.ToString(CultureInfo.InvariantCulture), _count, SoftInk, "left", "code").On(unseen);
        (count.Align, count.Layer, count.Name) = ("right", 2, (file == 0 ? "" : line.Name + " ") + "number " + number);
        return _rows[row.Id] = new Drawn { Id = row.Id, File = file, Row = unseen, Line = code, Number = count, First = typed ? "" : row.Text, Y = y };
    }

    /// <summary>Puts every line of a file where a state has it: new ones make room, folded ones go behind their first line.</summary>
    private void Arrange(int file, EditorState s, double at, double seconds)
    {
        var page = _pages[file];
        double y = _viewTop + _lh / 2, head = y;
        int number = 0;
        page.Places.Clear();
        foreach (var r in s.Files[file])
        {
            number++;
            double place = r.Hidden ? head : y;
            if (!_rows.TryGetValue(r.Id, out var d))
            {
                bool typed = at > 0;
                d = AddRow(file, r, number, place, typed);
                if (typed || r.Hidden) (d.Row.Opacity, d.Seen) = (0, 0);
            }
            else
            {
                if (Math.Abs(d.Y - place) > 0.01) { d.Row.Move(at, y: place, seconds: seconds); d.Y = place; }
                string n = number.ToString(CultureInfo.InvariantCulture);
                if (d.Number.LastText != n) d.Number.Say(at, n, 0.2);
            }
            if (r.Folds != d.Folds)
            {
                d.Fold?.Hide(at, 0.2);
                d.Fold = null;
                if (r.Folds > 0)
                {
                    d.Fold = Snug(d, d.Now.Length + 1.4, $"… {r.Folds} {(r.Folds == 1 ? "line" : "lines")}", SoftInk, "fold " + number).Plate;
                    if (at > 0) d.Fold.Show(at + seconds * 0.5);
                }
                d.Folds = r.Folds;
            }
            page.Places[r.Id] = place;
            if (r.Hidden) continue;
            head = y;
            y += _lh;
            if (s.Mistake?.Row == r.Id) y += _tipH;
        }
        page.Height = y - _lh / 2 - _viewTop;
        if (page.Arrow is { } arrow && page.ArrowOn is { } on && page.Places.TryGetValue(on, out double to) && Math.Abs(arrow.LastY - to) > 0.01) arrow.Move(at, y: to, seconds: seconds);
        foreach (var (row, waiting) in page.Waiting) if (page.Places.TryGetValue(row, out double w) && Math.Abs(waiting.LastY - w) > 0.01) waiting.Move(at, y: w, seconds: seconds);
    }

    /// <summary>How wide words are on their small plate.</summary>
    private double PlateWide(string text, bool icon = false) => text.Length * _chip * FigureKit.CodeLetter + (icon ? _chip * 1.7 : 0) + 18;

    /// <summary>Words on a small plate behind a line's code, that many letters from its start.</summary>
    private (Figure Plate, Figure Words) Snug(Drawn d, double letters, string text, string ink, string name, string? icon = null, string fill = Chip)
    {
        double wide = PlateWide(text, icon is not null), left = _codeLeft + letters * _letter;
        var plate = _sheet.Area(left, d.Row.Y - _lh * 0.44, wide, _lh * 0.88, "", fill, "none").On(d.Row);
        (plate.Corner, plate.Layer, plate.Name) = (7, 3, name + " plate");
        // Its words are a figure of their own: a plate no higher than a line would make them smaller.
        var words = _sheet.Label(left + 9, d.Row.Y, wide, text, _chip, ink, "left", "code").On(plate);
        (words.Layer, words.Name, words.Icon) = (4, name, icon);
        return (plate, words);
    }

    /// <summary>Lines that are not talked about step back; folded ones are not seen.</summary>
    private void Dim(EditorState s, int file, double at, double seconds = 0.35)
    {
        foreach (var r in s.Files[file])
        {
            var d = _rows[r.Id];
            if (d.Line.Name.Contains("typed ", StringComparison.Ordinal) && d.Said.Count == 0) continue;   // it has not been typed yet
            See(d, at, r.Hidden ? 0 : s.Lit.Count > 0 && s.Lit.Any(l => s.Files[file].Any(x => x.Id == l)) && !s.Lit.Contains(r.Id) ? Quiet : 1, seconds);
            Bright(d, s.Lit.Contains(r.Id) || _pages[file].ArrowOn == r.Id || _neverRan.Contains(r.Id), at);
        }
    }

    /// <summary>The number of a line that is lit is as bright as its words, so that it reads on the light behind it.</summary>
    private static void Bright(Drawn d, bool wanted, double at)
    {
        if (d.Bright == wanted) return;
        d.Number.Paint(at, ink: wanted ? TextInk : SoftInk, seconds: 0.25);
        d.Bright = wanted;
    }

    private static void See(Drawn d, double at, double opacity, double seconds)
    {
        if (Math.Abs(d.Seen - opacity) < 0.001) return;
        d.Row.Fade(at, opacity, seconds);
        d.Seen = opacity;
    }

    // ------------------------------------------------------------------ moving about in it

    /// <summary>A file's tab comes to the front.</summary>
    private double Front(int file, double at)
    {
        if (file == _front) return at;
        foreach (var (page, share) in new[] { (_pages[_front], 0.0), (_pages[file], 1.0) })
        {
            page.Paper.Fade(at + share * 0.12, share, 0.2);
            page.Side.Fade(at + share * 0.12, share, 0.2);
        }
        if (_tabs.Count > file)
        {
            _tabs[_front].Paint(at, "none", ink: SoftInk, seconds: 0.2);
            _tabs[file].Paint(at, "window", ink: TextInk, seconds: 0.2);
            _tabLight?.Move(at, _tabs[file].X, seconds: 0.3).Resize(at, _tabs[file].W - 18, seconds: 0.3);
        }
        _front = file;
        _fronts.Add((at, file));
        return at + 0.35;
    }

    /// <summary>The page moves until these lines are in the window; how long that takes (0 when they are).</summary>
    private double Scroll(int file, IReadOnlyCollection<int> rows, double at, double under = 0)
    {
        var page = _pages[file];
        double most = Math.Max(0, page.Height - _viewH), target = page.Scroll;
        var at_ = rows.Where(page.Places.ContainsKey).Select(r => page.Places[r]).ToList();
        if (at_.Count > 0)
        {
            double top = at_.Min() - _lh / 2 - _viewTop, bottom = at_.Max() + _lh / 2 - _viewTop + under, free = Math.Clamp((_viewH - (bottom - top)) / 2, 0, 1.6 * _lh);
            if (top - free < page.Scroll - 1 || bottom + free > page.Scroll + _viewH + 1)
                target = bottom - top > _viewH * 0.75 ? top - Math.Min(free, _lh) : (top + bottom) / 2 - _viewH * 0.42;
        }
        target = Math.Clamp(Math.Round(target / _lh) * _lh, 0, most);
        if (Math.Abs(target - page.Scroll) < 1) return 0;
        double seconds = Math.Clamp(0.5 + Math.Abs(target - page.Scroll) / 2600, 0.5, 1.1);
        page.Paper.Move(at, y: page.Paper.Y - target, seconds: seconds);
        page.Scroll = target;
        page.MapBox?.Move(at, y: MapTop(page, target), seconds: seconds);
        return seconds;
    }

    // ---- the small map

    private const double MapW = 44;
    private double _pitch;

    private double MapTop(Page page, double scroll) => _viewTop + 4 + (scroll + Math.Min(_viewH, page.Height)) / _lh * _pitch - Math.Min(_viewH, page.Height) / _lh * _pitch / 2;

    /// <summary>Every line as a small bar at the window's right side, and a frame round those that are seen.</summary>
    private void Map(int file, EditorState s, double at)
    {
        if (!_map) return;
        var page = _pages[file];
        if (_pitch == 0) _pitch = Math.Min(5.5, (_viewH - 8) / _walk.States.SelectMany(x => x.Files).Max(f => f.Count(r => !r.Hidden)));
        double left = _w - MapW - 12, y = _viewTop + 4 + _pitch / 2, share = MapW / Math.Max(50.0, _longest);
        var data = new StringBuilder();
        foreach (var r in s.Files[file].Where(r => !r.Hidden))
        {
            int indent = r.Text.Length - r.Text.TrimStart().Length;
            if (r.Text.Trim().Length > 0) data.Append(CultureInfo.InvariantCulture, $"M{left + indent * share:0.#},{y:0.#} h{Math.Max(2, (r.Text.Length - indent) * share):0.#} ");
            y += _pitch;
        }
        string now = data.ToString();
        if (now == page.MapData) return;
        page.Map?.Hide(at, 0.2);
        page.MapData = now;
        page.Map = _sheet.Lines(now, "#64748B", "none", Math.Max(1.4, _pitch * 0.5)).On(page.Side);
        page.Map.Name = $"map {file + 1}";
        if (at > 0) page.Map.Show(at, "fade", 0.2);
        double high = Math.Min(_viewH, page.Height) / _lh * _pitch + 4;
        if (page.MapBox is null)
        {
            page.MapBox = _sheet.Box(left + MapW / 2, MapTop(page, page.Scroll), MapW + 10, high, "", "#94A3B8", "none").On(page.Side);
            (page.MapBox.Opacity, page.MapBox.Corner, page.MapBox.Layer, page.MapBox.Name) = (0.22, 5, 1, "map window");
        }
        else page.MapBox.Resize(at, h: high, seconds: 0.3).Move(at, y: MapTop(page, page.Scroll), seconds: 0.3);
    }

    // ---- what is talked about

    private Figure ArrowShape(double y, bool hollow)
    {
        var a = _sheet.Path(_marginLeft + 34, y, 22, 22, "M2,8.5 H11 V3.5 L21,12 L11,20.5 V15.5 H2 Z", 24, 24, WarnInk, hollow ? "none" : WarnInk, hollow ? 2 : 1);
        a.Layer = 4;
        return a;
    }

    /// <summary>The debugger's arrow and the light on its line go to a row (or away).</summary>
    private void Arrow(int file, int? row, double at)
    {
        var page = _pages[file];
        if (page.ArrowOn is { } was && was != row) Bright(_rows[was], _neverRan.Contains(was), at);
        if (row is { } lit) Bright(_rows[lit], true, at);
        if (row is not { } to || !page.Places.TryGetValue(to, out double y))
        {
            if (page.ArrowOn is not null) page.Arrow!.Fade(at, 0, 0.2);
            page.ArrowOn = null;
            return;
        }
        if (page.Arrow is null)
        {
            page.Arrow = ArrowShape(y, false).On(page.Paper);
            page.Arrow.Name = file == 0 ? "arrow" : _walk.Files[file].Name + " arrow";
            var light = _sheet.Box(_w / 2, y, _w, _lh, "", WarnInk, "none").On(page.Arrow);
            (light.Corner, light.Opacity, light.Layer) = (0, 0.15, 0);
            page.Arrow.Show(at, "fade", 0.3);
        }
        else if (page.ArrowOn is null) page.Arrow.Move(at, y: y, seconds: 0).Fade(at, 1, 0.25);
        else if (page.ArrowOn != to) page.Arrow.Move(at, y: y, seconds: 0.35);
        page.ArrowOn = to;
    }

    /// <summary>Bands of light behind the lines that are lit; each goes over to where it is needed next.</summary>
    private void Bands(int file, EditorState s, double at)
    {
        var page = _pages[file];
        var wanted = new List<(double Top, double High)>();
        foreach (var r in s.Files[file].Where(r => !r.Hidden && s.Lit.Contains(r.Id)))
        {
            double top = page.Places[r.Id] - _lh / 2;
            if (wanted.Count > 0 && Math.Abs(wanted[^1].Top + wanted[^1].High - top) < 1) wanted[^1] = (wanted[^1].Top, wanted[^1].High + _lh);
            else wanted.Add((top, _lh));
        }
        for (int i = 0; i < Math.Max(wanted.Count, page.BandsLit); i++)
        {
            if (i >= wanted.Count) { page.Bands[i].Bar.Fade(at, 0, 0.25); continue; }
            var (top, high) = wanted[i];
            double y = top + high / 2;
            if (i >= page.Bands.Count)
            {
                var bar = _sheet.Box(4, y, 8, high, "", "accent", "none").On(page.Paper);
                var band = _sheet.Box(_w / 2 + 4, y, _w - 8, high, "", "accent", "none").On(bar);
                (bar.Corner, band.Corner, band.Opacity, bar.Layer, bar.Name) = (0, 0, 0.17, 0, file == 0 ? $"light {i + 1}" : $"{_walk.Files[file].Name} light {i + 1}");
                page.Bands.Add((bar, band));
                bar.Show(at, "fade", 0.3);
            }
            else
            {
                var (bar, band) = page.Bands[i];
                double seconds = i < page.BandsLit ? 0.4 : 0;
                bar.Move(at, y: y, seconds: seconds).Resize(at, h: high, seconds: seconds);
                band.Resize(at, h: high, seconds: seconds);
                // The band keeps its place on the bar, which is as high as it is.
                if (i >= page.BandsLit) bar.Fade(at, 1, 0.25);
            }
        }
        page.BandsLit = wanted.Count;
    }

    // ------------------------------------------------------------------ one step

    private double Step(int k, double at)
    {
        var step = _walk.Steps[k];
        var move = _walk.Moves[k];
        EditorState before = _walk.States[k], after = _walk.States[k + 1];
        double t = at;
        _note?.Say(t, step.Note ?? "");
        _typing = move.Edits.Any(e => e.Kind != EditKind.Remove);
        ForgetUses(t);
        _coming = after.Ran;
        _doneAt.Clear();
        // Where the step itself happens: a call, a return and an error leave from there.
        int? here = move.Called?.From ?? move.Returned?.From ?? move.Thrown?.From;
        int file = here is { } from && before.Place(from) is var (hf, _) ? hf : after.Front;
        t = Front(file, t);

        var gone = move.Edits.Where(e => e.Kind == EditKind.Remove).ToList();
        if (gone.Count > 0) t = TakeOut(gone, t);
        // A word that is typed over keeps its tip until it is right.
        bool late = before.Mistake is not null && after.Mistake is null && move.Edits.Count > 0 && move.Edits.All(e => e.Kind == EditKind.Change);
        bool moved = false;
        if (!late) { moved = Changes(before, after, file); Arrange(file, after, t, 0.4); }
        if (before.Mistake is not null && after.Mistake != before.Mistake && !late) DropMistake(t, move.Edits.Count == 0);

        var look = here is { } h ? new List<int> { h } : after.Arrow is { } a && step.Line is not null ? new List<int> { a } : after.Lit.Count > 0 && (step.Line ?? step.Lines ?? (object?)step.Open) is not null ? after.Lit.ToList()
            : move.Edits.Where(e => e.Kind != EditKind.Remove).Select(e => e.Row).Concat(move.Pick is { } p ? new[] { p.Row } : Array.Empty<int>()).ToList();
        double scrolled = Scroll(file, look, t);
        Map(file, after, t);
        if (here is { } leave) { Arrow(file, leave, t); Bands(file, after with { Lit = Array.Empty<int>() }, t); Dim(after with { Lit = Array.Empty<int>() }, file, t); }
        else { Arrow(file, after.Arrow is { } on && after.Place(on)?.File == file ? on : null, t); Bands(file, after, t); Dim(after, file, t); }
        Stops(before, after, t);
        _typedLast = move.Pick?.Row ?? move.Edits.Where(e => e.Kind != EditKind.Remove).Select(e => (int?)e.Row).LastOrDefault();
        bool walked = here is not null ? before.Arrow != here : before.Arrow != after.Arrow || !before.Lit.SequenceEqual(after.Lit);
        t += Math.Max(scrolled, moved ? 0.45 : walked ? 0.4 : 0);
        Follow(here is { } calling ? before with { Arrow = calling, Front = file } : after, before, at + 0.1);

        if (_typing) t = TypeIn(move, step, after, file, t);
        if (move.Pick is { } pick) t = PickOne(pick, after, file, t);
        if (late)
        {
            DropMistake(t, true);
            Arrange(file, after, t + 0.1, 0.4);
            t += 0.5;
        }
        else if (before.Mistake is not null && after.Mistake != before.Mistake) _wave?.Hide(t, 0.2);
        if (after.Mistake is { } wrong && after.Mistake != before.Mistake) t = ShowMistake(wrong, after, t);
        if (move.Edits.Count > 0 || move.Pick is not null) ClassesNow(before, after, t);

        if (move.Called is { } called) t = Call(called, before, after, t);
        else if (move.Returned is { } returned) t = Return(returned, before, after, t);
        else if (move.Thrown is { } thrown) t = Throw(thrown, before, after, t);
        t = ValuesNow(before, after, move, t);
        if (after.Output.Count > before.Output.Count) t = Print(before.Output.Count, after.Output, t);
        if (after.Runs > before.Runs) t = RunTests(after, t);
        if (move.Remark is { } remark) t = Comment(after.Remarks[remark - 1], t);
        if (move.Answered is { } answered) t = Answer(after.Remarks[answered - 1], t);
        if (after.Uses is not null) t = Uses(after, t);
        return Math.Max(t, at + 0.6);
    }

    private bool Changes(EditorState before, EditorState after, int file) =>
        before.Mistake != after.Mistake || !before.Files[file].Select(r => (r.Id, r.Hidden)).SequenceEqual(after.Files[file].Select(r => (r.Id, r.Hidden)));

    private void Stops(EditorState before, EditorState after, double at)
    {
        foreach (int row in after.Stops.Except(before.Stops))
        {
            var d = _rows[row];
            d.Stop = _sheet.Box(_marginLeft + 12, d.Row.Y, 18, 18, "", BadInk, "none").On(d.Row);
            (d.Stop.Shape, d.Stop.Layer, d.Stop.Name) = ("circle", 3, $"stop {after.Place(row)!.Value.Number}");
            d.Stop.Show(at + 0.1, "pop", 0.3);
        }
        foreach (int row in before.Stops.Except(after.Stops)) _rows[row].Stop?.Hide(at, 0.2);
    }

    // ------------------------------------------------------------------ typing

    /// <summary>Lines that go are struck out, then leave.</summary>
    private double TakeOut(IReadOnlyList<EditorEdit> gone, double at)
    {
        for (int i = 0; i < gone.Count; i++)
        {
            var d = _rows[gone[i].Row];
            double t = at + Math.Min(0.12, 0.8 / gone.Count) * i;
            int indent = d.Now.Length - d.Now.TrimStart().Length;
            if (d.Now.Trim().Length > 0)
            {
                var strike = _sheet.Line(_codeLeft + indent * _letter, d.Row.Y, _codeLeft + d.Now.Length * _letter, d.Row.Y, BadInk, 2.5).On(d.Row);
                strike.Layer = 3;
                strike.Show(t, "draw", 0.25);
            }
            See(d, t + 0.35, 0, 0.25);
            _doneAt[gone[i].Row] = t + 0.35;
        }
        return at + Math.Min(0.12, 0.8 / gone.Count) * (gone.Count - 1) + 0.6;
    }

    private Figure Caret(int file)
    {
        if (_caret is not null && _caret.Parent == _pages[file].Paper) return _caret;
        _caret = _sheet.Box(_codeLeft, _viewTop, 3, _lh * 0.74, "", TextInk, "none").On(_pages[file].Paper);
        (_caret.Corner, _caret.Opacity, _caret.Layer, _caret.Name) = (1, 0, 5, "caret");
        return _caret;
    }

    private void Press(EditorKeys.Key key)
    {
        if (key.Pressed == ' ') _otherKeys.Add((key.At, KeyKind.Space));
        else if (key.Pressed != '\0') _keys.Add(key.At);
    }

    private double TypeIn(EditorMove move, EditorStep step, EditorState after, int file, double at)
    {
        var caret = Caret(file);
        double t = at;
        bool changing = step.Type is null;
        var edits = move.Edits.Where(e => e.Kind != EditKind.Remove).ToList();
        string all = string.Join('\n', edits.Select(e => e.After));
        var slip = step.Type?.Slip is { } wanted ? EditorKeys.Slip(all, wanted) : null;
        // A change is shown, not acted out: its lines are typed faster than new code is.
        double usual = changing ? 0.03 : 0.055, letters = edits.Sum(e => Math.Max(0, e.After.Trim().Length - e.Keep - e.KeepEnd)), per = Math.Min(usual, (changing ? 4.5 : 7.5) / Math.Max(1, letters));
        int offset = 0;
        caret.Fade(t, 1, 0);
        foreach (var edit in edits)
        {
            var d = _rows[edit.Row];
            string start = edit.Before[..edit.Keep], end = edit.Before[(edit.Before.Length - edit.KeepEnd)..], old = edit.Before[edit.Keep..(edit.Before.Length - edit.KeepEnd)];
            string add = edit.After[edit.Keep..(edit.After.Length - edit.KeepEnd)];
            void CaretAt(double when, int letter) => caret.Move(when, _codeLeft + letter * _letter + 1, d.Y, 0);
            LitClassOf(edit.Row, after, t);
            if (d.Seen < 0.5) See(d, t, 1, 0.15);
            CaretAt(t, edit.Keep + old.Length);
            if (old.Length > 0)
            {
                // What is there is marked, then typed over.
                var marked = _sheet.Area(_codeLeft + edit.Keep * _letter - 2, d.Row.Y - _lh * 0.43, old.Length * _letter + 4, _lh * 0.86, "", "#3B5B8C", "none").On(d.Row);
                (marked.Corner, marked.Layer, marked.Opacity) = (3, 1, 0.85);
                marked.Show(t, "fade", 0.12).Hide(t + 0.4, 0.05);
                t += 0.42;
                CaretAt(t, edit.Keep);
            }
            d.Said.Add((t, start + end));
            var own = slip is var (slipAt, wrong) && slipAt >= offset + edit.Keep && slipAt < offset + edit.After.Length - edit.KeepEnd ? (slipAt - offset - edit.Keep, wrong) : ((int, string)?)null;
            foreach (var key in EditorKeys.Of(add, t, per, own))
            {
                d.Said.Add((key.At, start + key.Text + end));
                CaretAt(key.At, edit.Keep + key.Text.Length);
                Press(key);
                t = key.At + per;
            }
            offset += edit.After.Length + 1;
            _doneAt[edit.Row] = t;
            if (edit != edits[^1]) { if (!changing) _otherKeys.Add((t, KeyKind.Enter)); t += changing ? 0.12 : 0.16; }
        }
        if (move.Pick is null) caret.Fade(t + 0.35, 0, 0.1);
        return t + 0.15;
    }

    /// <summary>A list opens under the line, the light on it goes down to the one that is taken, and that is put in.</summary>
    private double PickOne(EditorPick pick, EditorState after, int file, double at)
    {
        var d = _rows[pick.Row];
        var page = _pages[file];
        var caret = Caret(file);
        double high = Math.Min(_lh * 0.98, 38), size = _size * 0.92, w = Math.Clamp(pick.Items.Max(i => FigureKit.WidthOf(i, size, true)) + 36, 170, _w * 0.6), listH = pick.Items.Count * high + 10;
        double t = at + Scroll(file, new[] { pick.Row }, at, Math.Min(listH, _viewH * 0.7));
        double left = Math.Min(_codeLeft + pick.From * _letter - 14, _w - w - 20), top = d.Y + _lh / 2 + 2;
        caret.Move(t, _codeLeft + (pick.From + pick.Typed.Length) * _letter + 1, d.Y, 0).Fade(t, 1, 0.1);
        // The lines under the list step back while it is open, so that nothing shows through or beside it.
        var under = after.Files[file].Where(r => !r.Hidden && page.Places[r.Id] > d.Y + 1 && page.Places[r.Id] - _lh / 2 < top + listH).Select(r => _rows[r.Id]).ToList();
        var were = under.Select(u => u.Seen).ToList();
        foreach (var u in under) See(u, t, 0.06, 0.2);
        var list = _sheet.Area(left, top, w, listH, "", Chip, Rule).On(page.Paper);
        (list.Corner, list.Shadow, list.Layer, list.Name) = (8, true, 6, "list");
        var light = _sheet.Area(left + 4, top + 5, w - 8, high, "", "#475569", "none").On(list);
        (light.Corner, light.Layer, light.Name) = (5, 7, "list light");
        for (int i = 0; i < pick.Items.Count; i++)
        {
            var item = _sheet.Label(left + 18, top + 5 + (i + 0.5) * high, w - 30, pick.Items[i], size, TextInk, "left", "code").On(list);
            (item.Layer, item.Name) = (8, "item " + pick.Items[i]);
        }
        list.Show(t + 0.1, "fade", 0.18);
        t += 0.55;
        for (int i = 1; i <= pick.Pick; i++) { light.Move(t, y: top + 5 + (i + 0.5) * high, seconds: 0.12); _keys.Add(t); t += 0.26; }
        t += 0.35;
        _otherKeys.Add((t, KeyKind.Enter));
        list.Hide(t, 0.12);
        string start = after.Row(pick.Row)!.Text[..pick.From] + pick.Items[pick.Pick];
        d.Said.Add((t, start));
        caret.Move(t, _codeLeft + start.Length * _letter + 1, d.Y, 0);
        for (int i = 0; i < under.Count; i++) See(under[i], t + 0.05, were[i], 0.2);
        t += 0.2;
        foreach (var key in EditorKeys.Of(pick.Then, t, 0.08))
        {
            d.Said.Add((key.At, start + key.Text));
            caret.Move(key.At, _codeLeft + (start.Length + key.Text.Length) * _letter + 1, d.Y, 0);
            Press(key);
            t = key.At + 0.08;
        }
        caret.Fade(t + 0.35, 0, 0.1);
        return t + 0.15;
    }

    // ------------------------------------------------------------------ an error in the code

    private Figure? _wave, _tip;

    private double ShowMistake(EditorMistake m, EditorState s, double at)
    {
        var d = _rows[m.Row];
        int file = d.File;
        double left = _codeLeft + m.Letter * _letter, w = Math.Max(1, m.Length) * _letter, y = d.Row.Y;
        var data = new StringBuilder("M0,4 q2.5,-5 5,0");
        for (double x = 10; x <= w; x += 5) data.Append(" t5,0");
        _wave = _sheet.Path(left + w / 2, y + _lh * 0.40, w, 8, data.ToString(), w, 8, BadInk, "none", 2.4).On(d.Row);
        (_wave.Layer, _wave.Name) = (4, "wave");
        double scrolled = Scroll(file, new[] { m.Row }, at, _tipH);
        double t = at + Math.Max(0.25, scrolled);
        _wave.Show(t, "draw", 0.35);
        double wide = Math.Min(FigureKit.WidthOf(m.Message, TipSize) + 74, _w - _codeLeft - 26 - (_map ? 60 : 0)), tipLeft = Math.Clamp(left - 16, _codeLeft - 10, Math.Max(_codeLeft - 10, _w - 20 - (_map ? 60 : 0) - wide)), top = y + _lh / 2 + 7;
        _tip = _sheet.Area(tipLeft, top - 1, wide, _tipH - 12, m.Message, "#43202A", BadInk, "#FEE2E2", TipSize).On(d.Row);
        (_tip.Corner, _tip.Icon, _tip.Align, _tip.Lines, _tip.Layer, _tip.Name) = (8, "cross", "left", _tipH > _lh * 2 ? 2 : 1, 4, "tip");
        _tip.Show(t + 0.3, "fade", 0.25);
        return t + 0.6;
    }

    private void DropMistake(double at, bool wave)
    {
        _tip?.Hide(at, 0.2);
        if (wave) _wave?.Hide(at, 0.2);
    }

    // ------------------------------------------------------------------ values

    /// <summary>What a line gave stands behind it, bright at first and then quiet.</summary>
    private double ValuesNow(EditorState before, EditorState after, EditorMove move, double at)
    {
        double t = at;
        foreach (int row in before.Ran.Keys.Where(r => !after.Ran.ContainsKey(r)))
            if (_rows.TryGetValue(row, out var d) && d.Value is not null) { d.Value.Hide(move.Edits.Count > 0 ? t - 0.1 : t, 0.2); (d.Value, d.ValueText) = (null, null); }
        bool any = false;
        foreach (var (row, text) in after.Ran)
        {
            var d = _rows[row];
            bool again = move.Step.Values is { Count: > 0 } && row == (after.Arrow ?? after.Lit.Cast<int?>().LastOrDefault());
            if (d.ValueText == text && !again) continue;
            if (d.ValueText == text) { d.ValueWords!.Paint(t, ink: "#FDE68A", seconds: 0.15).Paint(t + 1.4, ink: SoftInk, seconds: 0.5); any = true; continue; }
            d.Value?.Hide(t, 0.1);
            (d.Value, d.ValueWords) = Snug(d, d.Now.Length + 1.6, text, "#FDE68A", $"value {after.Place(row)!.Value.Number}");
            d.Value.Show(t, "fade", 0.25);
            d.ValueWords.Paint(t + 1.4, ink: SoftInk, seconds: 0.6);
            d.ValueText = text;
            any = true;
        }
        if (Watch(after, t)) any = true;
        return any ? t + 0.45 : t;
    }

    // ------------------------------------------------------------------ names the narration says

    /// <summary>Words that are said all the time: a name in the code that is one of them is underlined only when the narration writes it as code.</summary>
    private static readonly HashSet<string> Everyday = new((
        "a about above after again all also always an and another any are as ask at away back base be because before below best between big body both bring but by call called calls can case catch change changes " +
        "check class code come comes could count data day do does done down each easy else empty end entry error even every exit false field file files find first fix for from get gets give gives go goes good got had has have he her here " +
        "high him his how i id if in index info inside instead int into is it item items its just keep key kind know last left less let line lines list little long look looks low made main make makes many may me mean means " +
        "method might more most move much must my name named names need needs never new next no not nothing now null number numbers object of off old on once one only open or order other our out over own part place " +
        "point print prints program public put reads read record result return returns right run runs said same save say says see self set sets she should show shows side simple single small so some " +
        "start starts state step still stop string such take takes text than that the their them then there these they thing things this those three through throw time times to together too top true try two type under until up us use used " +
        "user uses using value values var very void wait want was way we well were what when where which while who why will with without word words work works would write writes wrong x yes yet you your zero").Split(' '), StringComparer.OrdinalIgnoreCase);

    /// <summary>A name in the code is underlined while the narration says it: on the line that is talked about when it is there.</summary>
    private void NameWords(IReadOnlyList<double> times)
    {
        var words = _in.Words;
        var marked = _scene.Narration is { Length: > 0 } said ? VoiceMarks.WordList(said) : Array.Empty<(string Text, bool Code)>();
        bool known = marked.Count == words.Count;
        double free = 0;
        var lately = new Dictionary<string, double>(StringComparer.Ordinal);
        for (int i = 0; i < words.Count; i++)
        {
            double t = words[i].Start;
            if (t < free) continue;
            bool code = known && marked[i].Code;
            // "order total" is the name orderTotal, too; the longest that fits is taken.
            (Figure Row, double Left, double Wide, string Name)? found = null;
            int used = 0;
            for (int n = Math.Min(3, words.Count - i); n >= 1 && found is null; n--)
            {
                string spoken = string.Concat(words.Skip(i).Take(n).Select(w => LessonSchedule.Plain(w.Text)));
                spoken = spoken.TrimEnd('(', ')').Replace("_", "", StringComparison.Ordinal);
                if (spoken.Length < (code ? 1 : 2) || n == 1 && !code && Everyday.Contains(spoken)) continue;
                found = NameAt(spoken, words[i].Text.Trim('.', ',', ';', ':', '!', '?', '"', '\'', '(', ')'), t + 0.05, times);
                used = n;
            }
            if (found is not var (row, left, wide, name)) continue;
            if (lately.TryGetValue(name, out double before) && t - before < 4) continue;
            lately[name] = t;
            double end = words[i + used - 1].End;
            var line = _sheet.Line(left, row.Y + _lh * 0.40, left + wide, row.Y + _lh * 0.40, NameInk, 3).On(row);
            (line.Layer, line.Name) = (4, "named " + name);
            line.Show(t, "draw", 0.25).Hide(Math.Max(t + 1.0, end + 0.5), 0.25);
            free = Math.Max(t + 0.7, end);
        }
    }

    /// <summary>Where a name stands in the lines that are seen at a moment and stay where they are for a while.</summary>
    private (Figure Row, double Left, double Wide, string Name)? NameAt(string spoken, string written, double t, IReadOnlyList<double> times)
    {
        int file = _fronts.Last(f => f.At <= t).File, step = -1;
        while (step + 1 < times.Count && times[step + 1] <= t) step++;
        var state = _walk.States[step + 1];
        var source = new CodeText(_walk.Files[file].Name, _walk.Files[file].Language, Array.Empty<string>());
        (Figure, double, double, string)? best = null;
        int rank = int.MaxValue;
        bool number = spoken.All(char.IsDigit);
        foreach (var (id, d) in _rows)
        {
            if (d.File != file) continue;
            FigureNow now = d.Row.At(t), later = d.Row.At(t + 0.9);
            if (now.Opacity < 0.4 || later.Opacity < 0.4 || Math.Abs(now.Y - later.Y) > 1 || now.Y < _viewTop || now.Y > _viewTop + _viewH) continue;
            // The line that is talked about comes first; then a name written just as it is said ("total" is not the method Total).
            int own = state.Arrow == id ? 0 : state.Lit.Contains(id) ? 2 : 4;
            if (own >= rank || number && own == 4) continue;
            string text = TextAt(d, t);
            if (text != TextAt(d, t + 0.9)) continue;
            foreach (var token in CodeReader.NamesIn(source, text))
                if (token.Text.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).Equals(spoken, StringComparison.OrdinalIgnoreCase) && (token.Word || number)
                    && own + (token.Text == written ? 0 : 1) is var place && place < rank)
                    (best, rank) = ((d.Row, _codeLeft + token.Letter * _letter, token.Text.Length * _letter, token.Text), place);
        }
        return best;
    }

    private static string TextAt(Drawn d, double t)
    {
        string now = d.First;
        foreach (var (at, text) in d.Said) { if (at > t) break; now = text; }
        return now;
    }
}

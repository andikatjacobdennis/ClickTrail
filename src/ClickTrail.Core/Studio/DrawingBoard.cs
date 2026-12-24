using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Studio;

/// <summary>What the hand holds at the drawing board.</summary>
public enum DrawTool { Pen, Eraser, Fill, Picker, Move }

/// <summary>One drawing in its turn on the board.</summary>
/// <param name="Picture">Its lines; never changed, only put in the place of another. Two turns can show the same one: then a change shows in both.</param>
/// <param name="Hold">How many pictures it stays for, when that is not the usual number.</param>
public sealed record BoardPage(DrawnFrame Picture, int? Hold = null, string? Note = null);

/// <summary>A drawing shown faintly beside the one that is worked on.</summary>
/// <param name="Away">−1 for the one before, −2 for the one before that, 1 for the one after.</param>
public readonly record struct FaintPage(DrawnFrame Picture, int Away);

/// <summary>
/// A film that is drawn by hand, drawing by drawing (<see cref="DrawnFilm"/>): the pages, what the pen, the eraser and the paint
/// bucket do, how long each drawing stays, and which others are seen faintly while one is drawn. Everything can be undone.
/// The window only shows it and hands on where the pen is.
/// </summary>
public sealed class DrawingBoard
{
    /// <summary>All that can be undone; what it holds is never changed.</summary>
    private sealed record State(IReadOnlyList<BoardPage> Pages, int At, int Hold);

    private const int MostSteps = 400;
    private readonly List<(string Name, State Before)> _undo = new();
    private readonly List<(string Name, State After)> _redo = new();
    private readonly double _fps;
    private State _now, _saved;

    /// <param name="film">What to go on with; it stays as it is. Without drawings the paper is empty.</param>
    /// <param name="fps">The video's pictures a second.</param>
    public DrawingBoard(DrawnFilm film, double fps)
    {
        (Width, Height, Fps, _fps) = (film.Width, film.Height, film.Fps, fps);
        var pages = new List<BoardPage>();
        if (film.Open(out _) is { } reel && reel.Turns.Count > 0)
        {
            var own = new Dictionary<DrawnFrame, DrawnFrame>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < reel.Turns.Count; i++)
            {
                var shown = reel.Turns[i].Frame;
                if (!own.TryGetValue(shown, out var picture)) own[shown] = picture = Picture(shown.Strokes ?? new());
                pages.Add(new BoardPage(picture, film.Frames![i].Hold, film.Frames[i].Note));
            }
        }
        if (pages.Count == 0) pages.Add(new BoardPage(Picture(new List<DrawnStroke>())));
        _now = _saved = new State(pages, 0, Math.Clamp(film.Hold ?? DrawnFilm.UsualHold, 1, 600));
    }

    private static DrawnFrame Picture(IEnumerable<DrawnStroke> strokes) => new() { Strokes = strokes.ToList() };

    /// <summary>Something is to be drawn again.</summary>
    public event EventHandler? Changed;
    private void Tell(string? notice = null) { Notice = notice; Changed?.Invoke(this, EventArgs.Empty); }

    /// <summary>What there is to know about the last thing that was done: why no colour was poured, for one.</summary>
    public string? Notice { get; private set; }

    public double Width { get; }
    public double Height { get; }
    public double? Fps { get; }

    // ------------------------------------------------------------------ the drawings

    public IReadOnlyList<BoardPage> Pages => _now.Pages;
    /// <summary>The drawing that is worked on, from 0.</summary>
    public int At => _now.At;
    public BoardPage Page => _now.Pages[_now.At];
    /// <summary>How many pictures a drawing stays for that has no number of its own.</summary>
    public int Hold => _now.Hold;
    /// <summary>How many pictures a drawing stays for.</summary>
    public int HoldOf(int page) => _now.Pages[page].Hold ?? _now.Hold;
    /// <summary>How often the drawing that is worked on is shown.</summary>
    public int Shown => _now.Pages.Count(p => ReferenceEquals(p.Picture, Page.Picture));
    /// <summary>How long it takes to see every drawing once.</summary>
    public double Seconds => Reel.Seconds(_fps);
    /// <summary>How many pictures there are in a second, as the holds count them.</summary>
    public double Rate => Reel.Rate(_fps);

    /// <summary>Goes to a drawing.</summary>
    public void Go(int page)
    {
        Finish();
        page = Math.Clamp(page, 0, _now.Pages.Count - 1);
        if (page == _now.At) return;
        _now = _now with { At = page };
        Tell();
    }

    /// <summary>An empty drawing after this one (or before it).</summary>
    public void Add(bool before = false)
    {
        Finish();
        int at = before ? _now.At : _now.At + 1;
        Put(T("New drawing"), Inserted(at, new BoardPage(Picture(new List<DrawnStroke>()))), at);
    }

    /// <summary>A copy of this drawing after it, to be changed a little.</summary>
    public void Copy()
    {
        Finish();
        Put(T("Copy the drawing"), Inserted(_now.At + 1, new BoardPage(Picture(Page.Picture.Strokes!), Page.Hold)), _now.At + 1);
    }

    /// <summary>This same drawing once more, at the end: a change in one shows in the other.</summary>
    public void Again()
    {
        Finish();
        Put(T("Show the drawing again"), Inserted(_now.Pages.Count, new BoardPage(Page.Picture, Page.Hold)), _now.Pages.Count);
    }

    /// <summary>A drawing that is shown several times becomes one of its own here.</summary>
    public void Separate()
    {
        Finish();
        if (Shown > 1) Put(T("Make it a drawing of its own"), With(_now.At, Page with { Picture = Picture(Page.Picture.Strokes!) }), _now.At);
    }

    public void Delete()
    {
        Finish();
        if (_now.Pages.Count == 1) { Clear(); return; }
        Put(T("Delete the drawing"), _now.Pages.Where((_, i) => i != _now.At).ToList(), Math.Min(_now.At, _now.Pages.Count - 2));
    }

    /// <summary>Takes everything off the paper; the drawing stays, empty.</summary>
    public void Clear()
    {
        Finish();
        if (Page.Picture.Strokes!.Count > 0) Draw(T("Clear the drawing"), new List<DrawnStroke>());
    }

    /// <summary>Gives this drawing another turn.</summary>
    /// <param name="to">Its new place, from 0.</param>
    public void Shift(int to)
    {
        Finish();
        to = Math.Clamp(to, 0, _now.Pages.Count - 1);
        if (to == _now.At) return;
        var pages = _now.Pages.ToList();
        var page = Page;
        pages.RemoveAt(_now.At);
        pages.Insert(to, page);
        Put(T("Move the drawing in time"), pages, to);
    }

    /// <summary>How long this drawing stays: a number of pictures, or null for the usual one.</summary>
    public void Stay(int? pictures)
    {
        Finish();
        int? hold = pictures is { } n ? Math.Clamp(n, 1, 600) : null;
        if (hold == _now.Hold) hold = null;
        if (hold != Page.Hold) Put(T("How long the drawing stays"), With(_now.At, Page with { Hold = hold }), _now.At);
    }

    /// <summary>How long each drawing stays that has no number of its own.</summary>
    public void StayUsually(int pictures)
    {
        Finish();
        pictures = Math.Clamp(pictures, 1, 600);
        if (pictures != _now.Hold) Put(T("How long drawings stay"), _now.Pages, _now.At, pictures);
    }

    private List<BoardPage> Inserted(int at, BoardPage page) { var pages = _now.Pages.ToList(); pages.Insert(at, page); return pages; }
    private List<BoardPage> With(int at, BoardPage page) { var pages = _now.Pages.ToList(); pages[at] = page; return pages; }

    // ------------------------------------------------------------------ undo

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoName => _undo.Count > 0 ? _undo[^1].Name : null;
    public string? RedoName => _redo.Count > 0 ? _redo[^1].Name : null;
    /// <summary>There is something that is not in the video yet.</summary>
    public bool IsChanged => StartsChanged || !Same(_now, _saved);
    /// <summary>What was on the board from the start is not in the video either: it was brought back.</summary>
    public bool StartsChanged { get; set; }
    /// <summary>What is on the board now is kept.</summary>
    public void Saved() { _saved = _now; StartsChanged = false; }

    private static bool Same(State a, State b) => ReferenceEquals(a.Pages, b.Pages) && a.Hold == b.Hold;

    private void Put(string name, IReadOnlyList<BoardPage> pages, int at, int? hold = null, string? notice = null)
    {
        if (pages.Count > DrawnFilm.MostFrames) { Tell(T($"{DrawnFilm.MostFrames} drawings are the most.")); return; }
        _undo.Add((name, _now));
        if (_undo.Count > MostSteps) _undo.RemoveAt(0);
        _redo.Clear();
        _now = new State(pages, Math.Clamp(at, 0, pages.Count - 1), hold ?? _now.Hold);
        Tell(notice);
    }

    /// <summary>Puts other strokes into the drawing that is worked on, wherever it is shown.</summary>
    private void Draw(string name, List<DrawnStroke> strokes)
    {
        if (strokes.Count > DrawnFilm.MostStrokes) { Tell(T($"{DrawnFilm.MostStrokes} lines are the most in one drawing.")); return; }
        DrawnFrame old = Page.Picture, made = Picture(strokes);
        int times = Shown;
        Put(name, _now.Pages.Select(p => ReferenceEquals(p.Picture, old) ? p with { Picture = made } : p).ToList(), _now.At,
            notice: times > 1 ? T($"This drawing is shown {times} times: the change shows each time.") : null);
    }

    public void Undo() => Turn(_undo, _redo);
    public void Redo() => Turn(_redo, _undo);

    private void Turn(List<(string Name, State State)> from, List<(string Name, State State)> to)
    {
        // While the pen is on the paper, what it does is what goes.
        if (IsBusy) { Drop(); return; }
        if (from.Count == 0) return;
        var (name, state) = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add((name, _now));
        IReadOnlyList<BoardPage> then = state.Pages, now = _now.Pages;
        // One sees what came back: the drawing it happened to.
        if (!ReferenceEquals(then, now) && !(then.Count == now.Count && !ReferenceEquals(then[state.At], now[state.At])))
        {
            int first = 0;
            while (first < then.Count && first < now.Count && ReferenceEquals(then[first], now[first])) first++;
            state = state with { At = Math.Min(first, then.Count - 1) };
        }
        _now = state;
        Tell();
    }

    // ------------------------------------------------------------------ what the hand holds

    public DrawTool Tool { get; set; } = DrawTool.Pen;
    /// <summary>The colour of new lines and patches; null for that of the video's text.</summary>
    public string? Colour { get; set; }
    /// <summary>How wide new lines are, on the paper.</summary>
    public double PenWidth { get; set; } = DrawnStroke.UsualWidth;
    /// <summary>How wide the eraser is, on the paper.</summary>
    public double EraserWidth { get; set; } = 40;
    /// <summary>How much of the hand's trembling is taken out: 0 none, 1 what is usual, 3 a lot.</summary>
    public double Steadies { get; set; } = 1;
    /// <summary>Lines begin and end thinner, as with a brush.</summary>
    public bool Tapers { get; set; }
    /// <summary>Gaps between lines up to this wide do not let colour out, on the paper.</summary>
    public double Gap { get; set; } = 16;
    /// <summary>How much of the paper a point of the screen covers: the window says so, for a hand trembles on the screen, not on the paper.</summary>
    public double Unit { get; set; } = 1;

    private enum Doing { Nothing, Drawing, Rubbing, Moving }
    private readonly List<PenPoint> _way = new();
    private Doing _doing;
    private bool _straight, _patches;
    private DrawnStroke? _made;
    private DrawnFrame? _working;
    private DrawnStroke? _moved;

    /// <summary>The pen is on the paper.</summary>
    public bool IsBusy => _doing != Doing.Nothing;

    /// <summary>The line that is being drawn, as it will be.</summary>
    public DrawnStroke? InHand => _doing != Doing.Drawing ? null : _made ??= Made();

    /// <summary>The drawing that is worked on, as it is while the eraser or the hand is at it.</summary>
    public DrawnFrame Working => _working ?? Page.Picture;

    /// <summary>The pen touches the paper.</summary>
    /// <param name="with">Another tool for this once: the eraser with the right button or the pen's other end.</param>
    /// <param name="shift">A straight line; colour that may run to the paper's edge; only the thing under the pointer is moved.</param>
    public void Down(PenPoint at, DrawTool? with = null, bool shift = false)
    {
        Finish();
        Notice = null;
        _straight = shift;
        _way.Clear();
        _way.Add(at);
        switch (with ?? Tool)
        {
            case DrawTool.Pen: _doing = Doing.Drawing; _made = null; break;
            case DrawTool.Eraser:
                _doing = Doing.Rubbing;
                _working = Page.Picture;
                // On a patch of colour, with no line near, the patch is meant.
                _patches = !Page.Picture.Strokes!.Any(s => Touches(s, at, at));
                Rub(at, at);
                break;
            case DrawTool.Move:
                _moved = shift ? Page.Picture.Strokes!.LastOrDefault(s => On(s, at)) : null;
                if (shift && _moved is null) { Tell(T("There is nothing under the pointer. Without Shift the whole drawing is moved.")); return; }
                _doing = Doing.Moving;
                break;
            case DrawTool.Fill: Pour(at, shift); return;
            case DrawTool.Picker: Pick(at); return;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The pen goes on.</summary>
    public void To(PenPoint at)
    {
        if (_doing == Doing.Nothing || DrawnLines.Far(at, _way[^1]) < 0.05) return;
        var before = _way[^1];
        switch (_doing)
        {
            case Doing.Drawing:
                if (_straight && _way.Count > 1) _way.RemoveAt(_way.Count - 1);
                if (_way.Count >= DrawnLines.Most * 4) return;
                _way.Add(_straight ? Straightened(_way[0], at) : at);
                _made = null;
                break;
            case Doing.Rubbing: _way.Add(at); Rub(before, at); break;
            case Doing.Moving:
                if (_way.Count > 1) _way.RemoveAt(_way.Count - 1);
                _way.Add(at);
                Follow();
                break;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The pen is lifted: what it did stays, as one step.</summary>
    public void Up()
    {
        var (doing, line, working) = (_doing, InHand, _working);
        (_doing, _made, _working, _moved) = (Doing.Nothing, null, null, null);
        switch (doing)
        {
            case Doing.Drawing: Draw(T("Draw a line"), Page.Picture.Strokes!.Append(line!).ToList()); break;
            case Doing.Rubbing when !ReferenceEquals(working, Page.Picture): Draw(T("Rub out"), working!.Strokes!); break;
            case Doing.Moving when working is not null: Draw(T("Move what is drawn"), working.Strokes!); break;
            default: Changed?.Invoke(this, EventArgs.Empty); break;
        }
    }

    private void Finish() { if (IsBusy) Up(); }

    /// <summary>The pen is lifted and nothing of what it did stays.</summary>
    public void Drop()
    {
        if (_doing == Doing.Nothing) return;
        (_doing, _made, _working, _moved) = (Doing.Nothing, null, null, null);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ the pen

    /// <summary>What was drawn as a line: steadier, with the points that matter.</summary>
    private DrawnStroke Made()
    {
        IReadOnlyList<PenPoint> way = _way;
        if (!_straight && way.Count > 2 && DrawnLines.Length(way) > Unit * 2)
        {
            if (Steadies > 0) way = DrawnLines.Steady(way, 14 * Unit * Steadies);
            if (Tapers) way = Tapered(way);
            way = DrawnLines.Thin(way, Math.Clamp(0.4 * Unit, 0.15, 1.5));
        }
        else if (way.Count > 1) way = DrawnLines.Length(way) <= Unit * 2 ? new[] { way[0] } : Tapers ? Tapered(DrawnLines.Even(way, DrawnLines.Length(way) / 12)) : way;
        return new DrawnStroke { Line = DrawnLines.Write(way.Take(DrawnLines.Most).ToList()), Color = Colour, Width = Math.Round(PenWidth, 1), Straight = _straight };
    }

    /// <summary>The same way, pressed less at both ends.</summary>
    private List<PenPoint> Tapered(IReadOnlyList<PenPoint> way)
    {
        double all = DrawnLines.Length(way), reach = Math.Min(all * 0.35, PenWidth * 6), at = 0;
        var made = new List<PenPoint>(way.Count);
        for (int i = 0; i < way.Count; i++)
        {
            if (i > 0) at += DrawnLines.Far(way[i - 1], way[i]);
            double near = Math.Clamp(Math.Min(at, all - at) / Math.Max(1e-6, reach), 0, 1);
            made.Add(way[i] with { Press = way[i].Press * (0.2 + 0.8 * Math.Sin(near * Math.PI / 2)) });
        }
        return made;
    }

    /// <summary>A straight line that is nearly level, upright or at 45 degrees becomes just that.</summary>
    private static PenPoint Straightened(PenPoint from, PenPoint to)
    {
        double length = DrawnLines.Far(from, to), angle = Math.Atan2(to.Y - from.Y, to.X - from.X), near = Math.Round(angle / (Math.PI / 4)) * (Math.PI / 4);
        return Math.Abs(angle - near) > 0.06 ? to with { Press = from.Press } : new PenPoint(from.X + Math.Cos(near) * length, from.Y + Math.Sin(near) * length, from.Press);
    }

    // ------------------------------------------------------------------ the eraser

    private bool Touches(DrawnStroke s, PenPoint from, PenPoint to) => !s.IsPatch && s.Ways().Any(w => DrawnLines.Rub(w, from, to, EraserWidth / 2 + s.Width / 2) is not null);

    private void Rub(PenPoint from, PenPoint to)
    {
        var left = new List<DrawnStroke>();
        bool changed = false;
        foreach (var s in _working!.Strokes!)
        {
            if (s.IsPatch)
            {
                if (_patches && DrawnLines.Inside(s.Ways(), to.X, to.Y)) changed = true; else left.Add(s);
                continue;
            }
            var pieces = s.Ways().Select(w => (Way: w, Left: DrawnLines.Rub(w, from, to, EraserWidth / 2 + s.Width / 2))).ToList();
            if (pieces.All(p => p.Left is null)) { left.Add(s); continue; }
            changed = true;
            // Its colour stays where it is: only the line goes.
            if (s.Fill is not (null or "none")) left.Add(s with { Color = "none" });
            foreach (var (way, rest) in pieces)
            {
                if (rest is null) { left.Add(s with { Line = way.Closed ? DrawnLines.WritePath(new[] { way }) : DrawnLines.Write(Few(way.Points)), Closed = false, Fill = null }); continue; }
                foreach (var piece in rest) left.Add(s with { Line = DrawnLines.Write(Few(piece)), Closed = false, Fill = null });
            }
        }
        if (changed) _working = Picture(left);

        List<PenPoint> Few(IReadOnlyList<PenPoint> way) => DrawnLines.Thin(way, 0.25).Take(DrawnLines.Most).ToList();
    }

    // ------------------------------------------------------------------ colour

    private void Pour(PenPoint at, bool everywhere)
    {
        var strokes = Page.Picture.Strokes!;
        // On a line, the line gets the colour.
        int on = strokes.FindLastIndex(s => !s.IsPatch && s.Ways().Any(w => Near(w, at) <= s.Width / 2 + Unit));
        if (on >= 0)
        {
            if (strokes[on].Color != Colour) Draw(T("Colour a line"), strokes.Select((s, i) => i == on ? s with { Color = Colour } : s).ToList());
            return;
        }
        var lines = strokes.Where(s => !s.IsPatch).Select(s => (s.Ways(), s.Width)).ToList();
        string? area = null;
        var found = FillFound.OnALine;
        // Where gaps count as closed, a small place can be closed altogether: then with smaller ones.
        foreach (double gap in new[] { Gap, Gap / 2, Gap / 4, 0 }.Distinct())
        {
            area = DrawnFill.Area(lines, Width, Height, at.X, at.Y, gap, out found);
            if (area is not null && DrawnLines.Inside(DrawnLines.Read(area, true, true, out _)!, at.X, at.Y)) break;
            area = null;
        }
        if (area is null) { Tell(T("There is no room for colour here.")); return; }
        if (found == FillFound.ToTheEdge && lines.Count > 0 && !everywhere)
        {
            Tell(T("The colour would run out over the paper: the lines round this place have a gap. Close it, choose larger gaps, or hold Shift to fill all of it."));
            return;
        }
        var patch = new DrawnStroke { Line = area, Color = "none", Fill = Colour ?? "text" };
        // The same area once more: it only changes its colour. A patch lies under all lines, and over the patches before it.
        double size = Size(patch);
        int same = strokes.FindLastIndex(s => s.IsPatch && DrawnLines.Inside(s.Ways(), at.X, at.Y) && Math.Abs(Size(s) - size) < size * 0.08);
        if (same >= 0) { Draw(T("Fill with colour"), strokes.Select((s, i) => i == same ? patch : s).ToList()); return; }
        int under = strokes.FindIndex(s => !s.IsPatch);
        var made = strokes.ToList();
        made.Insert(under < 0 ? made.Count : under, patch);
        Draw(T("Fill with colour"), made);
    }

    private static double Size(DrawnStroke patch)
    {
        double all = 0;
        foreach (var way in patch.Ways())
            for (int i = 0, j = way.Points.Count - 1; i < way.Points.Count; j = i++) all += way.Points[j].X * way.Points[i].Y - way.Points[i].X * way.Points[j].Y;
        return Math.Abs(all / 2);
    }

    private static double Near(PenRun way, PenPoint at)
    {
        var p = way.Points;
        if (p.Count == 0) return double.MaxValue;
        double near = DrawnLines.Far(p[0], at);
        for (int i = 1; i < p.Count; i++) near = Math.Min(near, DrawnLines.Away(at, p[i - 1], p[i]));
        return way.Closed && p.Count > 2 ? Math.Min(near, DrawnLines.Away(at, p[^1], p[0])) : near;
    }

    private bool On(DrawnStroke s, PenPoint at) => !s.IsPatch && s.Ways().Any(w => Near(w, at) <= s.Width / 2 + 4 * Unit) || s.Fill is not (null or "none") && DrawnLines.Inside(s.Ways(), at.X, at.Y);

    private void Pick(PenPoint at)
    {
        if (Page.Picture.Strokes!.LastOrDefault(s => On(s, at)) is not { } found) { Tell(T("There is no colour here.")); return; }
        bool line = !found.IsPatch && found.Ways().Any(w => Near(w, at) <= found.Width / 2 + 4 * Unit);
        Colour = line ? found.Color : found.Fill is "text" ? null : found.Fill;
        if (line) PenWidth = Math.Max(0.5, found.Width);
        // What it was taken for is what comes next.
        if (Tool == DrawTool.Picker) Tool = DrawTool.Pen;
        Tell();
    }

    // ------------------------------------------------------------------ the hand

    private void Follow()
    {
        double dx = _way[^1].X - _way[0].X, dy = _way[^1].Y - _way[0].Y;
        _working = Picture(Page.Picture.Strokes!.Select(s => _moved is null || ReferenceEquals(s, _moved) ? s with { Line = DrawnLines.Moved(s.Line, dx, dy) } : s));
    }

    // ------------------------------------------------------------------ faint drawings

    /// <summary>Whether drawings before and after this one are seen faintly.</summary>
    public bool ShowsFaint { get; set; } = true;
    /// <summary>How many of the drawings before this one are seen (0 to 3).</summary>
    public int Earlier { get; set; } = 1;
    /// <summary>How many of the drawings after this one are seen (0 to 3).</summary>
    public int Later { get; set; } = 1;
    /// <summary>The film goes round: before the first drawing comes the last one.</summary>
    public bool GoesRound { get; set; }

    /// <summary>The drawings to be seen faintly, the farthest first, so that the nearest lies on top.</summary>
    public IReadOnlyList<FaintPage> Faint()
    {
        var made = new List<FaintPage>();
        if (!ShowsFaint) return made;
        var seen = new HashSet<DrawnFrame>(ReferenceEqualityComparer.Instance) { Page.Picture };
        // From near to far, so that a drawing that is shown twice counts where it is nearest.
        for (int away = 1; away <= Math.Max(Earlier, Later); away++)
            foreach (int side in new[] { -away, away })
            {
                if (side < 0 ? away > Earlier : away > Later) continue;
                int i = _now.At + side, n = _now.Pages.Count;
                if (i < 0 || i >= n) { if (!GoesRound || away >= n) continue; i = (i + n) % n; }
                if (_now.Pages[i].Picture is { Strokes.Count: > 0 } picture && seen.Add(picture)) made.Add(new FaintPage(picture, side));
            }
        made.Reverse();
        return made;
    }

    // ------------------------------------------------------------------ playing and keeping

    private (State Of, DrawnReel Reel)? _reel;
    private DrawnReel Reel
    {
        get
        {
            if (_reel is { } kept && Same(kept.Of, _now)) return kept.Reel;
            _reel = (_now, Film().Open(out _)!);
            return _reel.Value.Reel;
        }
    }

    /// <summary>Which drawing is seen some time after the film began, played again and again.</summary>
    /// <param name="play">"back-and-forth" for a film that turns round at its end.</param>
    public int Playing(double seconds, string? play = null) => Reel.At(seconds, _fps, play == "back-and-forth" ? ToAndFro : Round);
    private static readonly ClipPlay Round = new() { Play = "loop" }, ToAndFro = new() { Play = "back-and-forth" };

    /// <summary>The film as it is on the board.</summary>
    public DrawnFilm Film()
    {
        var first = new Dictionary<DrawnFrame, int>(ReferenceEqualityComparer.Instance);
        var frames = new List<DrawnFrame>();
        foreach (var page in _now.Pages)
        {
            bool shown = first.TryGetValue(page.Picture, out int number);
            if (!shown) first[page.Picture] = frames.Count + 1;
            frames.Add(new DrawnFrame { Hold = page.Hold, Note = page.Note, Same = shown ? number : null, Strokes = shown || page.Picture.Strokes!.Count == 0 ? null : page.Picture.Strokes.ToList() });
        }
        return new DrawnFilm { Width = Width, Height = Height, Hold = _now.Hold, Fps = Fps, Frames = frames };
    }

    /// <summary>The colours in the film, those used most first.</summary>
    public IReadOnlyList<string> Colours() => _now.Pages.Select(p => p.Picture).Distinct(ReferenceEqualityComparer.Instance).Cast<DrawnFrame>().SelectMany(p => p.Strokes!)
        .SelectMany(s => new[] { s.Color, s.Fill }).Where(c => c is not (null or "none" or "text")).GroupBy(c => c!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
}

/// <summary>Where the video editor keeps what is drawn in it: in a folder beside the video, a new file each time, so an older video still finds its own.</summary>
public static class DrawingFiles
{
    /// <summary>The folder of a video's drawings.</summary>
    public static string FolderOf(string videoFile)
    {
        var name = Path.GetFileNameWithoutExtension(videoFile);
        if (name.EndsWith(".video", StringComparison.OrdinalIgnoreCase)) name = name[..^6];
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(videoFile))!, name + " drawings");
    }

    /// <summary>What is on the board while it is worked on: only there when ClickTrail ended before it was put into the video.</summary>
    /// <param name="changed">The name of the drawing that is changed; null for a new one. Each has a file of its own, so that it is only brought back where it belongs.</param>
    public static string UnfinishedOf(string videoFile, string? changed = null) => Path.Combine(FolderOf(videoFile), "unfinished" + (changed is { Length: > 0 } ? " " + changed : "") + DrawnFilm.Extension);

    /// <summary>Saves a film as the next one of the video; returns its file.</summary>
    public static string Save(string videoFile, DrawnFilm film)
    {
        string folder = FolderOf(videoFile);
        int next = 1;
        if (Directory.Exists(folder))
            foreach (var file in Directory.EnumerateFiles(folder, "drawing-*" + DrawnFilm.Extension))
                if (int.TryParse(Path.GetFileName(file)[8..^DrawnFilm.Extension.Length], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number)) next = Math.Max(next, number + 1);
        var path = Path.Combine(folder, $"drawing-{next.ToString(System.Globalization.CultureInfo.InvariantCulture)}{DrawnFilm.Extension}");
        DrawnFiles.Save(path, film);
        return path;
    }
}

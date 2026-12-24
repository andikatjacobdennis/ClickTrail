namespace ClickTrail.Core.Video;

/// <summary>Where the pointer is and how it looks at one moment of a scene.</summary>
/// <param name="Press">0 when the button is up, 1 when it is down (a click's quick press, or held while drawing).</param>
public readonly record struct HandState(double X, double Y, double Opacity, double Press, CursorShape Cursor);

/// <summary>A drawn stroke placed in its scene: the pen goes down at <see cref="Start"/>.</summary>
public sealed record PlacedStroke(Overlay Overlay, Stroke Stroke, double Start)
{
    public double End => Start + Stroke.Seconds;
}

/// <summary>A click the hand makes: when (seconds into the scene), where (screenshot pixels) and what kind.</summary>
public readonly record struct HandClick(double At, double X, double Y, PointerClick Kind);

/// <summary>A click that changes the screen: from <see cref="At"/> on, the screen shows the pointer overlay's picture.</summary>
public readonly record struct ScreenChange(double At, Overlay Pointer);

/// <summary>
/// The pointer through one screen scene, as a person's hand moves it (see <see cref="CanvasLayer.Hand"/>): it starts
/// where the scene before left it (or appears and rests near the middle), reaches each pointer overlay's target on a
/// gentle curve in a person's time, clicks with a short press (and the screen changes as the button comes up, when the
/// overlay gives the screen after the click), moves to the start of each drawing and draws it with the button held, and
/// rests where it ends. Times are seconds into the scene; positions are screenshot pixels.
/// </summary>
public sealed class HandTrack
{
    private readonly List<(double Start, double End, Reach? Reach, PlacedStroke? Stroke, CursorShape Cursor)> _moves = new();
    private readonly List<double> _presses = new();
    private readonly List<HandClick> _clicks = new();
    private readonly List<PlacedStroke> _strokes = new();
    private readonly List<ScreenChange> _changes = new();
    private readonly List<(double At, double X, double Y)> _goals = new();
    private readonly (double X, double Y) _first;
    private readonly CursorShape _firstCursor;

    private HandTrack(Scene scene, double width, double height, (double X, double Y, CursorShape Cursor)? entry, bool hand)
    {
        Visible = hand;
        Carried = entry is not null;
        (double X, double Y)? at = entry is { } e ? (e.X, e.Y) : null;
        var cursor = entry?.Cursor ?? CursorShape.Arrow;
        _firstCursor = cursor;
        double appear = Carried ? 0 : double.NaN, free = 0;
        (double X, double Y) rest = (width * 0.5, height * 0.6);
        foreach (var o in scene.Overlays.Where(o => o.Type is OverlayType.Pointer or OverlayType.Draw).OrderBy(o => o.Start))
        {
            if (o.Type == OverlayType.Pointer && hand)
            {
                double tx = o.ToX ?? o.X ?? 0, ty = o.ToY ?? o.Y ?? 0;
                // An explicit start is where the hand starts (it jumps there if it was elsewhere); otherwise it carries on.
                var from = o.ToX is not null && o.X is { } x0 && o.Y is { } y0 ? (x0, y0) : at ?? rest;
                double start = Math.Max(o.Start, free);
                if (double.IsNaN(appear)) appear = start;
                if (o.Cursor is { } shape) cursor = shape;
                // In a hand's video "end" is when the pointer arrives; it then rests there.
                var reach = new Reach(from.Item1, from.Item2, tx, ty, width, o.End is { } end ? Math.Max(0.15, end - start) : null);
                _moves.Add((start, start + reach.Seconds, reach, null, cursor));
                _goals.Add((start, tx, ty));
                at = (tx, ty);
                free = start + reach.Seconds;
                if (o.Click is { } click)
                {
                    double press = free + 0.12; // the hand settles a moment before it presses
                    _clicks.Add(new HandClick(press, tx, ty, click));
                    _presses.Add(press);
                    if (click == PointerClick.Double) _presses.Add(press + 0.16);
                    // The screen answers as the button comes up.
                    if (ChangesScreen(o)) _changes.Add(new ScreenChange(_presses[^1] + 0.1, o));
                    free = _presses[^1] + 0.15;
                }
            }
            else if (o.Type == OverlayType.Pointer)
            {
                // No hand: the pointer glides in on its own and the screen changes when it is there.
                if (ChangesScreen(o)) _changes.Add(new ScreenChange(o.End ?? o.Start, o));
            }
            else if (o.Type == OverlayType.Draw && o.Points is { Count: >= 1 } raw && raw.Where(p => p is { Length: >= 2 }).ToList() is { Count: >= 1 } pts)
            {
                bool timed = pts.All(p => p.Length > 2);
                var points = pts.Select(p => new HandPoint(p[0], p[1], timed ? p[2] : 0)).ToList();
                var stroke = new Stroke(points, o.Smooth, timed, o.End is { } end && end > o.Start ? end - o.Start : null, width);
                double penDown = o.Start;
                if (o.Cursor is { } shape) cursor = shape;
                if (hand)
                {
                    // The hand first goes to where the stroke begins, in time to put the pen down at the overlay's start.
                    var from = at ?? rest;
                    var reach = new Reach(from.Item1, from.Item2, stroke.First.X, stroke.First.Y, width);
                    double settle = reach.Seconds > 0 ? 0.12 : 0;
                    double reachStart = Math.Max(free, o.Start - reach.Seconds - settle);
                    if (double.IsNaN(appear)) appear = reachStart;
                    if (reach.Seconds > 0) _moves.Add((reachStart, reachStart + reach.Seconds, reach, null, cursor));
                    penDown = Math.Max(o.Start, reachStart + reach.Seconds + settle);
                    _presses.Add(penDown);
                }
                var placed = new PlacedStroke(o, stroke, penDown);
                // The whole stroke matters: its corners, from when the hand sets off for it.
                double goal = hand ? Math.Min(penDown, Math.Max(free, o.Start - 1)) : penDown;
                foreach (var p in points.Count > 0 ? new[] { (points.Min(q => q.X), points.Min(q => q.Y)), (points.Max(q => q.X), points.Max(q => q.Y)) } : [])
                    _goals.Add((goal, p.Item1, p.Item2));
                _strokes.Add(placed);
                _moves.Add((penDown, placed.End, null, placed, cursor));
                at = (stroke.Last.X, stroke.Last.Y);
                free = placed.End + 0.1;
            }
        }
        Appear = appear;
        Busy = free;
        Exit = at;
        ExitCursor = cursor;
        _first = entry is { } en ? (en.X, en.Y)
            : _moves.Count > 0 ? _moves[0].Reach is { } r ? (r.FromX, r.FromY) : (_moves[0].Stroke!.Stroke.First.X, _moves[0].Stroke!.Stroke.First.Y)
            : rest;
    }

    /// <summary>The pointer is drawn (a hand's video); otherwise the track only times the strokes.</summary>
    public bool Visible { get; }
    /// <summary>The pointer carried on from the scene before: it is there from the first frame.</summary>
    public bool Carried { get; }
    /// <summary>When the pointer appears (it fades in quickly); NaN when it never does.</summary>
    public double Appear { get; }
    /// <summary>When the hand's last move, click or stroke is over.</summary>
    public double Busy { get; }
    /// <summary>Where the pointer is when the scene ends (null when it never appears).</summary>
    public (double X, double Y)? Exit { get; }
    public CursorShape ExitCursor { get; }
    public IReadOnlyList<HandClick> Clicks => _clicks;
    /// <summary>Every moment the button goes down (each click of a double-click, and each stroke): a click sound.</summary>
    public IReadOnlyList<double> Presses => _presses;
    public IReadOnlyList<PlacedStroke> Strokes => _strokes;
    /// <summary>
    /// Where the hand is going, and when it sets off: each pointer's target, and the corners of each stroke. A screen
    /// cut to a narrower frame keeps them in view (see <see cref="CompositionTimeline.Camera(int, double, int, int, PixelPoint?, double?)"/>).
    /// </summary>
    public IReadOnlyList<(double At, double X, double Y)> Goals => _goals;
    /// <summary>The clicks that change the screen, in time order.</summary>
    public IReadOnlyList<ScreenChange> Changes => _changes;

    /// <summary>A pointer overlay that clicks and gives the screen after the click (its step or image).</summary>
    public static bool ChangesScreen(Overlay o) =>
        o.Type == OverlayType.Pointer && o.Click is not null && (o.Step is not null || !string.IsNullOrWhiteSpace(o.Image));

    public PlacedStroke? StrokeOf(Overlay draw) => _strokes.FirstOrDefault(s => ReferenceEquals(s.Overlay, draw));

    /// <summary>The pointer at <paramref name="local"/> seconds into the scene, or null while it is not on the screen.</summary>
    public HandState? At(double local)
    {
        if (!Visible || double.IsNaN(Appear)) return null;
        double opacity = Carried ? 1 : Math.Clamp((local - Appear) / 0.2, 0, 1);
        if (opacity <= 0) return null;
        var (x, y) = _first;
        var cursor = _firstCursor;
        double press = 0;
        foreach (var m in _moves)
        {
            if (local < m.Start) break;
            cursor = m.Cursor;
            if (m.Reach is { } r) (x, y) = r.At(local - m.Start);
            else if (m.Stroke is { } s)
            {
                var p = s.Stroke.At(local - s.Start);
                (x, y) = (p.X, p.Y);
                if (local <= s.End) press = 1;
            }
        }
        foreach (var p in _presses)
        {
            double d = local - p;
            if (d is >= 0 and < 0.14) press = Math.Max(press, Math.Sin(Math.PI * d / 0.14));
        }
        return new HandState(x, y, opacity, press, cursor);
    }

    /// <summary>
    /// Each scene's track (null for scenes without one). A screen scene carries the pointer on from the scene just
    /// before when that is a screen of the same size; <paramref name="screenSize"/> gives a scene's picture size
    /// (null when unknown: a full-HD screen's pace is used, and screens of unknown size count as the same).
    /// </summary>
    public static IReadOnlyList<HandTrack?> Build(VideoComposition c, Func<int, (int Width, int Height)?>? screenSize = null)
    {
        var tracks = new HandTrack?[c.Scenes.Count];
        (int Width, int Height)? sizeBefore = null;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            if (s.Kind is not (SceneKind.Step or SceneKind.Image or SceneKind.Footage)) continue;
            var size = screenSize?.Invoke(i);
            (double, double, CursorShape)? entry = null;
            if (c.Canvas.Hand && i > 0 && s.Kind != SceneKind.Footage && tracks[i - 1] is { Exit: { } exit } before && sizeBefore == size)
                entry = (exit.X, exit.Y, before.ExitCursor);
            bool draws = s.Overlays.Any(o => o.Type == OverlayType.Draw);
            bool points = s.Overlays.Any(o => o.Type == OverlayType.Pointer);
            if (draws || s.Overlays.Any(ChangesScreen) || c.Canvas.Hand && (points || entry is not null))
                tracks[i] = new HandTrack(s, size?.Width ?? 1920, size?.Height ?? 1080, entry, c.Canvas.Hand);
            sizeBefore = size;
        }
        return tracks;
    }
}

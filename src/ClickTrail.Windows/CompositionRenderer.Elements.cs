using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// A scene's elements (see <see cref="Element"/>): where each is at a moment, how it comes in and leaves, its copies,
/// trail, mask, shadow and glow, the scene's camera, and the steps that need the pixels of what is beneath.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>One moment of a scene, for its elements.</summary>
    private sealed class SceneNow
    {
        public required int Index { get; init; }
        public required Scene Scene { get; init; }
        public required ElementPlan Plan { get; init; }
        /// <summary>Seconds into the scene, on the clock of its action, and as the viewer sees them.</summary>
        public required double T { get; init; }
        public required double Seen { get; init; }
        public required double Length { get; init; }
    }

    /// <summary>One element at one moment: what its drawing needs to know.</summary>
    private sealed class ElementNow
    {
        public required SceneNow Scene { get; init; }
        public required PlannedElement P { get; init; }
        public Element E => P.Element;
        /// <summary>Seconds into the scene for this copy.</summary>
        public required double T { get; init; }
        public required MotionState S { get; set; }
        public int Copy { get; init; }
        /// <summary>Seconds since it came in.</summary>
        public double Age => T - P.Start;
        /// <summary>How far it has come in and gone out (0 to 1 of the time each takes).</summary>
        public double In { get; init; } = 1;
        public double Out { get; init; }
        /// <summary>How much of its line is drawn.</summary>
        public double Draw { get; set; } = 1;
        /// <summary>Its text comes and goes piece by piece: the whole stays where it is.</summary>
        public bool ByPieces { get; init; }
    }

    /// <summary>How something stands part of the way in or out: moved, sized, turned, faded.</summary>
    private struct Pose
    {
        public double Dx, Dy, Scale, Rotation, Opacity, Blur, Tilt, Draw, Wipe;
        public bool FromTop;
        public static Pose Rest => new() { Scale = 1, Opacity = 1, Draw = 1, Wipe = 1 };
    }

    private const int MostLeaders = 8;

    /// <summary>True when the element needs the pixels of what is under it at this moment.</summary>
    private static bool NeedsBeneath(PlannedElement p, double t) =>
        t >= p.Start && t < p.End && (p.Element.Type == ElementType.Adjust || p.Element.Blend != ElementBlend.Normal || p.Element.Type == ElementType.Panel && p.Element.Style is not "plain");

    // ------------------------------------------------------------------ the scene

    /// <summary>A scene with elements or a camera of its own: its layers in order, from the backdrop to the front.</summary>
    private void DrawLayeredScene(DrawingContext dc, int index, Scene s, double local, double seen, ElementPlan plan)
    {
        var now = new SceneNow { Index = index, Scene = s, Plan = plan, T = local, Seen = seen, Length = _timeline.Lengths[index] };
        var moved = CameraAt(now, 1);
        _sceneView = moved;
        bool still = moved.IsIdentity;
        bool pixels = plan.Items.Any(p => NeedsBeneath(p, local));
        var sheet = pixels ? new Sheet(this) : null;
        var into = sheet?.Dc ?? dc;
        if (!still)
        {
            // The camera moves the backdrop too (less, the more depth it has).
            into.PushTransform(new MatrixTransform(CameraAt(now, 1 - Math.Clamp(s.Camera?.Depth ?? 0, 0, 1))));
            DrawBackground(into);
            into.Pop();
            (_shadowDrawn, _base, _under) = (null, null, null);
        }
        else if (sheet is not null)
        {
            var (under, first) = (_under, _base);
            DrawBase(into, index);
            _under = under is null ? null : _base ?? first;
        }
        if (OnlyOne(index))
        {
            DrawSquares(into);
            if (Alone!.Value.Element < plan.Items.Count) DrawElement(ref into, sheet, now, plan.Items[Alone.Value.Element]);
            if (sheet is not null) dc.DrawDrawing(sheet.Close());
            return;
        }
        foreach (var p in plan.Items.Where(p => p.Element.Behind)) DrawElement(ref into, sheet, now, p);
        if (plan.Items.Any(p => p.Element.Behind && local >= p.Start && local < p.End)) _under = null;   // its shadow is no longer drawn on the bare backdrop
        if (!DrawInParts(into, now, moved, d => DrawContent(d, index, s, local)))
        {
            if (!still) { _offGrid++; into.PushTransform(new MatrixTransform(moved)); }
            DrawContent(into, index, s, local);
            if (!still) { into.Pop(); _offGrid--; }
        }
        foreach (var p in plan.Items.Where(p => !p.Element.Behind && p.Element.Behind.Of is null))
        {
            DrawElement(ref into, sheet, now, p);
            if (p.Element.Subject is not null) DrawBehindSubject(ref into, sheet, now, p);
        }
        if (WayOf is not null) DrawWay(into, now);
        if (sheet is not null) dc.DrawDrawing(sheet.Close());
    }

    /// <summary>
    /// What a scene has drawn so far, when a later part needs its pixels: a drawing that can be made into a picture,
    /// changed, and drawn on again.
    /// </summary>
    private sealed class Sheet
    {
        private readonly CompositionRenderer _r;
        private DrawingGroup _group = new();
        private int _step;

        public Sheet(CompositionRenderer r) => (_r, Dc) = (r, _group.Open());

        public DrawingContext Dc { get; private set; }

        public DrawingGroup Close() { Dc.Close(); return _group; }

        /// <summary>What has been drawn so far as a picture; what is drawn next goes on a new sheet, over it.</summary>
        public Under Flatten()
        {
            Dc.Close();
            var under = _r.Beneath(_group, _step++);
            _group = new DrawingGroup();
            Dc = _group.Open();
            return under;
        }
    }

    /// <summary>What lies under a part of a scene: its picture and pixels, or only its fingerprint while the frame is described.</summary>
    private sealed record Under(BitmapSource Picture, byte[]? Pixels, string? Id);

    private readonly List<(DrawingKey? Key, Under Under, FrameCanvas Canvas)?> _sheets = new();
    private readonly Dictionary<string, (object From, string Recipe, BitmapSource Picture)> _worked = new(StringComparer.Ordinal);

    private Under Beneath(DrawingGroup drawn, int step)
    {
        var key = DrawingKey.Of(drawn);
        if (_describing && key is not null)
        {
            long fresh = 0;
            if (key.Fingerprint(ref fresh) is { } id)
            {
                _standIn = true;
                string name = Convert.ToHexString(id);
                return new Under(PictureFingerprint.StandIn("beneath|" + name), null, name);
            }
        }
        while (_sheets.Count <= step) _sheets.Add(null);
        if (_sheets[step] is { } kept && key is not null && key.Equals(kept.Key)) return kept.Under;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen()) dc.DrawDrawing(drawn);
        var canvas = _sheets[step]?.Canvas ?? new FrameCanvas(_width, _height);
        var pixels = canvas.Paint(visual, PaintInPlaces ? DrawingKey.Of(VisualTreeHelper.GetDrawing(visual)) : null);
        var picture = Picture(pixels);
        // Known by the same name as its stand-in, so a frame is the same frame described or painted.
        long seen = 0;
        string? known = key?.Fingerprint(ref seen) is { } mark ? Convert.ToHexString(mark) : null;
        if (known is not null) PictureFingerprint.NameAs(picture, "beneath|" + known);
        var under = new Under(picture, pixels, known);
        _sheets[step] = (key, under, canvas);
        return under;
    }

    /// <summary>
    /// A picture of the whole frame made from what is beneath; kept while neither what is beneath nor the recipe changes.
    /// </summary>
    /// <param name="slot">What asks for it: each keeps its last picture.</param>
    /// <param name="recipe">Everything else the picture is made from.</param>
    private BitmapSource Worked(Under under, string slot, string recipe, Func<byte[], byte[]> work)
    {
        if (under.Pixels is null) return PictureFingerprint.StandIn("worked|" + under.Id + "|" + recipe);
        if (_worked.TryGetValue(slot, out var kept) && ReferenceEquals(kept.From, under) && kept.Recipe == recipe) return kept.Picture;
        var made = Picture(work(under.Pixels));
        if (under.Id is { } from) PictureFingerprint.NameAs(made, "worked|" + from + "|" + recipe);
        if (_worked.Count > 6) _worked.Clear();
        _worked[slot] = (under, recipe, made);
        return made;
    }

    // ------------------------------------------------------------------ the camera

    /// <summary>Where the scene's camera takes a layer that moves <paramref name="share"/> as much as the content.</summary>
    private Matrix CameraAt(SceneNow now, double share)
    {
        if (now.Scene.Camera is not { } cam) return Matrix.Identity;
        double t = now.T;
        var s = now.Plan.Camera?.At(t) ?? new MotionState { X = 0.5, Y = 0.5 };
        double through = now.Length <= 0 ? 0 : Math.Clamp(now.Seen / now.Length, 0, 1);
        double k = Math.Max(0.05, s.Scale) * (cam.Push >= 0 ? 1 + cam.Push * through : 1 - cam.Push * (1 - through)), turn = s.Rotation;
        double half = 0.5 / Math.Max(1, k), x = Math.Clamp(s.X, half, 1 - half), y = Math.Clamp(s.Y, half, 1 - half);
        double dx = (0.5 - x) * k * _width, dy = (0.5 - y) * k * _height;
        double shake = 0;
        if (cam.Handheld > 0)
        {
            // A person holding it: a slow sway, with the finer tremble of the hands on top.
            double a = cam.Handheld * _height;
            dx += a * (0.012 * Motion.Wander(t * 0.55, 11) + 0.0022 * Motion.Wander(t * 3.1, 12));
            dy += a * (0.010 * Motion.Wander(t * 0.5, 13) + 0.0022 * Motion.Wander(t * 3.3, 14));
            turn += cam.Handheld * (0.5 * Motion.Wander(t * 0.4, 15));
            shake += cam.Handheld * 0.018;
        }
        foreach (var (at, strength, seconds) in now.Plan.Jolts)
        {
            double since = t - at;
            if (since < 0 || since > seconds) continue;
            double left = Math.Pow(1 - since / seconds, 2) * strength;
            dx += left * _height * 0.022 * Math.Sin(since * 71);
            dy += left * _height * 0.034 * Math.Cos(since * 83);
            turn += left * 0.9 * Math.Sin(since * 59);
            shake += left * 0.05;
        }
        // Turned or shaken, the frame must still be filled to its corners.
        double r = Math.Abs(turn) * Math.PI / 180, wide = Math.Max(_width / (double)_height, _height / (double)_width);
        k *= (Math.Cos(Math.Min(r, 1.5)) + Math.Sin(Math.Min(r, 1.5)) * wide) * (1 + shake * 2);
        if (Math.Abs(k - 1) < 1e-9 && Math.Abs(dx) + Math.Abs(dy) < 1e-6 && turn == 0) return Matrix.Identity;
        var m = Matrix.Identity;
        double q = 1 + (k - 1) * share;
        m.Translate(-_width / 2.0, -_height / 2.0);
        m.Scale(q, q);
        m.Rotate(turn * share);
        m.Translate(_width / 2.0 + dx * share, _height / 2.0 + dy * share);
        return m;
    }

    // ------------------------------------------------------------------ where an element is

    /// <summary>How loud a sound is at a moment of the scene (0 to 1).</summary>
    private double Level(SceneNow now, string sound, double t)
    {
        if (sound == "beat")
        {
            if (_timeline.Beat(now.Index) is not { Seconds: > 0.05 } beat) return 0;
            double phase = (t - beat.Origin) / beat.Seconds;
            phase -= Math.Floor(phase);
            return Math.Exp(-phase * beat.Seconds * 7) * Math.Min(1, phase * beat.Seconds / 0.012 + 0.4);
        }
        var levels = sound == "music" ? _music : _speech;
        if (levels is not { Length: > 0 }) return 0;
        double at = (_timeline.Starts[now.Index] + _timeline.SeenTime(now.Index, t)) * C.Canvas.Fps;
        int i = Math.Clamp((int)Math.Floor(at), 0, levels.Length - 1), j = Math.Min(levels.Length - 1, i + 1);
        return levels[i] + (levels[j] - levels[i]) * Math.Clamp(at - i, 0, 1);
    }

    /// <summary>An element's values at a moment: its moves, its formulas, its drift, the sounds it follows, and the one it goes with.</summary>
    private MotionState StateOf(SceneNow now, PlannedElement p, double t, int copy = 0, int depth = 0)
    {
        var e = p.Element;
        var s = p.Motion.At(t);
        s = Motion.With(s, e.Drift, e.Follow, t, e.Follow is null ? null : sound => Level(now, sound, t));
        if (p.Formulas is { } formulas && depth < MostLeaders)
            foreach (var (v, formula) in formulas)
            {
                double worked = formula.At(name =>
                {
                    if (name == "t") return t;
                    if (name == "i") return copy;
                    if (name == "n") return e.Repeat?.Count ?? 1;
                    int dot = name.LastIndexOf('.');
                    if (dot <= 0 || now.Plan.Find(name[..dot]) is not { } other || !Enum.TryParse<MotionValue>(name[(dot + 1)..], true, out var value)) return 0;
                    double n = StateOf(now, other, t, 0, depth + 1)[value];
                    return double.IsFinite(n) ? n : 0;
                });
                if (double.IsFinite(worked)) s[v] = worked;
            }
        if (p.Leader is { } leader && depth < MostLeaders)
        {
            var l = StateOf(now, leader, t - e.Lag, 0, depth + 1);
            s.X += l.X;
            s.Y += l.Y;
            (s.LeadX, s.LeadY) = (l.X, l.Y);
            if (e.Lag > 0) s.Rotation += Swing(now, leader, t - e.Lag * 0.5, depth + 1) * Math.Min(1, e.Lag * 4);
        }
        else if (e.With == Elements.Pointer)
        {
            // The scene's own pointer: where it is, and gone when it is.
            var (px, py, seen) = PointerAt(now, t - e.Lag) ?? (0.5, 0.5, 0);
            s.X += px;
            s.Y += py;
            (s.LeadX, s.LeadY) = (px, py);
            s.Opacity *= seen;
        }
        if (e.Track is { OnSurface: false } track && depth < MostLeaders && now.Plan.Find(track.On) is { Element.Clip: { Length: > 0 } } film)
        {
            var (tx, ty) = Tracked(now, film, track, t, depth + 1);
            s.X += tx;
            s.Y += ty;
            (s.LeadX, s.LeadY) = (tx, ty);
        }
        s.Opacity = Math.Clamp(s.Opacity, 0, 1);
        return s;
    }

    /// <summary>Where something in a clip is on the screen, in shares of the frame: found in the clip, then placed as the clip is.</summary>
    private (double X, double Y) Tracked(SceneNow now, PlannedElement film, ElementTrack track, double t, int depth)
    {
        var f = StateOf(now, film, t, 0, depth);
        string path = film.Element.Clip!;
        if (Clips.Facts(path) is not { } facts) return (f.X, f.Y);
        var play = film.Element.Play ?? new ClipPlay();
        double shown = (double.IsInfinity(film.End) ? now.Length : film.End) - film.Start, ends = play.To ?? facts.Seconds;
        if (play.Play is "once" or "hold" && play.Speed > 0) ends = Math.Min(ends, play.From + shown * play.Speed + 0.1);
        var at = play.At(Math.Max(0, t - film.Start), facts.Seconds, facts.Rate);
        var (u, v) = OnFilm(now, film, facts, Clips.Way(path, track, play.From, ends), track, at);
        var (w, h) = PictureSize(film.Element, f, facts.Width, facts.Height);
        double dx = (u - 0.5) * w * f.Scale * f.ScaleX, dy = (v - 0.5) * h * f.Scale * f.ScaleY, a = f.Rotation * Math.PI / 180;
        return (f.X + (dx * Math.Cos(a) - dy * Math.Sin(a)) / _width, f.Y + (dx * Math.Sin(a) + dy * Math.Cos(a)) / _height);
    }

    /// <summary>
    /// How far something hung on a moving thing swings, in degrees: it stays behind when the other starts, and swings on
    /// when it stops, dying away.
    /// </summary>
    private double Swing(SceneNow now, PlannedElement leader, double t, int depth)
    {
        const double step = 1 / 90.0, back = 1.8, pull = 90, damp = 5.5;
        double angle = 0, speed = 0, from = Math.Max(0, t - back);
        double before = StateOf(now, leader, from - step, 0, depth).X, at = StateOf(now, leader, from, 0, depth).X, aspect = _width / (double)_height;
        for (double x = from; x < t; x += step)
        {
            double next = StateOf(now, leader, x + step, 0, depth).X;
            double push = (next - 2 * at + before) / (step * step) * aspect;
            speed += (push * 36 - pull * angle - damp * speed) * step;
            angle += speed * step;
            (before, at) = (at, next);
        }
        return Math.Clamp(angle, -35, 35);
    }

    /// <summary>How it is stretched along the way it goes, and squashed as it stops: the two sizes and the direction (degrees).</summary>
    private (double Along, double Across, double Angle) Squashed(SceneNow now, PlannedElement p, double t, int copy)
    {
        double k = p.Element.Squash, aspect = _width / (double)_height;
        const double d = 0.016;
        (double X, double Y) Speed(double at)
        {
            var (a, b) = (StateOf(now, p, at - d, copy), StateOf(now, p, at + d, copy));
            return ((b.X - a.X) * aspect / (2 * d), (b.Y - a.Y) / (2 * d));
        }
        var (vx, vy) = Speed(t);
        double v = Math.Sqrt(vx * vx + vy * vy);
        // It has just stopped, or turned: the speed it had a moment ago presses it together.
        double hit = 0, hx = vx, hy = vy;
        for (double ago = 0.03; ago <= 0.2; ago += 0.034)
        {
            var (ox, oy) = Speed(t - ago);
            double lost = Math.Sqrt((ox - vx) * (ox - vx) + (oy - vy) * (oy - vy)), old = Math.Sqrt(ox * ox + oy * oy);
            double press = lost * (1 - ago / 0.24);
            if (old > v * 1.15 && press > hit) (hit, hx, hy) = (press, ox, oy);
        }
        double stretch = Math.Min(0.45, v * 0.16) * k, squash = Math.Min(0.4, hit * 0.17) * k;
        if (squash > stretch) return (1 - squash, 1 / (1 - squash), Math.Atan2(hy, hx) * 180 / Math.PI);
        return (1 + stretch, 1 / (1 + stretch), Math.Atan2(vy, vx) * 180 / Math.PI);
    }

    // ------------------------------------------------------------------ coming in and leaving

    /// <param name="p">How far it has come, 0 to 1 of its time.</param>
    /// <param name="unit">How far it travels.</param>
    private Pose Arriving(Entrance e, double p, double unit)
    {
        var pose = Pose.Rest;
        if (p >= 1 || e.Kind == "none") return pose;
        p = Math.Max(0, p);
        // The video's usual easing; a lively one leaves a pop its little overshoot.
        double Eased(string otherwise) => (e.Ease ?? (C.Canvas.Ease is { } usual && !(otherwise is "back" or "bounce" or "spring" && usual.Name?.ToLowerInvariant() is not ("smooth" or "out" or "line")) ? usual : new Ease { Name = otherwise })).At(p);
        switch (e.Kind.ToLowerInvariant())
        {
            case "pop": pose.Scale = Math.Max(0, 0.4 + 0.6 * Eased("back")); pose.Opacity = Math.Min(1, p * 3.5); break;
            case "rise": pose.Dy = (1 - Eased("snap")) * unit; pose.Opacity = Math.Min(1, p * 2); break;
            case "drop": pose.Dy = -(1 - Eased("snap")) * unit; pose.Opacity = Math.Min(1, p * 2); break;
            case "left": pose.Dx = -(1 - Eased("snap")) * unit * 1.6; pose.Opacity = Math.Min(1, p * 2); break;
            case "right": pose.Dx = (1 - Eased("snap")) * unit * 1.6; pose.Opacity = Math.Min(1, p * 2); break;
            case "zoom": pose.Scale = 1 + 0.55 * (1 - Eased("snap")); pose.Opacity = Math.Min(1, p * 1.6); break;
            case "spin": { double k = Eased("back"); pose.Rotation = -200 * (1 - k); pose.Scale = Math.Max(0, 0.2 + 0.8 * k); pose.Opacity = Math.Min(1, p * 3); break; }
            case "swing": pose.Rotation = -55 * (1 - Eased("spring")); pose.Opacity = Math.Min(1, p * 3.5); pose.FromTop = true; break;
            case "flip": pose.Tilt = 88 * (1 - Eased("out")); pose.Opacity = Math.Min(1, p * 5); break;
            case "blur": pose.Blur = 22 * (1 - Eased("out")); pose.Opacity = Math.Min(1, p * 1.4); break;
            case "bounce": pose.Dy = -(1 - Eased("bounce")) * unit * 4; pose.Opacity = Math.Min(1, p * 8); break;
            case "draw": pose.Draw = Eased("smooth"); break;
            case "wipe": pose.Wipe = Eased("smooth"); break;
            case "type": break;
            default: pose.Opacity = e.Ease is null ? p : Math.Clamp(e.Ease.At(p), 0, 1); break;
        }
        return pose;
    }

    /// <param name="q">How far it has gone, 0 to 1.</param>
    private static Pose Leaving(Entrance e, double q, double unit)
    {
        var pose = Pose.Rest;
        if (q <= 0 || e.Kind == "none") return pose;
        q = Math.Min(1, q);
        double k = (e.Ease ?? new Ease { Name = "in" }).At(q), fade = Math.Clamp(1 - q * 1.05, 0, 1);
        switch (e.Kind.ToLowerInvariant())
        {
            case "pop": pose.Scale = Math.Max(0, 1 - 0.6 * k); pose.Opacity = Math.Clamp((1 - q) * 2.5, 0, 1); break;
            case "rise": pose.Dy = -k * unit; pose.Opacity = fade; break;
            case "drop" or "bounce": pose.Dy = k * unit * 1.5; pose.Opacity = fade; break;
            case "left": pose.Dx = -k * unit * 1.6; pose.Opacity = fade; break;
            case "right": pose.Dx = k * unit * 1.6; pose.Opacity = fade; break;
            case "zoom": pose.Scale = 1 + 0.5 * k; pose.Opacity = fade; break;
            case "spin": pose.Rotation = 200 * k; pose.Scale = Math.Max(0, 1 - 0.8 * k); pose.Opacity = Math.Clamp((1 - q) * 2.5, 0, 1); break;
            case "swing": pose.Rotation = 40 * k; pose.Opacity = fade; pose.FromTop = true; break;
            case "flip": pose.Tilt = -88 * k; pose.Opacity = Math.Clamp((1 - q) * 5, 0, 1); break;
            case "blur": pose.Blur = 22 * k; pose.Opacity = fade; break;
            case "draw": pose.Draw = 1 - k; break;
            case "wipe": pose.Wipe = -(1 - k); break;   // uncovered from its left: below 0, the left part has gone
            default: pose.Opacity = 1 - q; break;
        }
        return pose;
    }

    // ------------------------------------------------------------------ one element

    private void DrawElement(ref DrawingContext dc, Sheet? sheet, SceneNow now, PlannedElement p)
    {
        var e = p.Element;
        double delay = e.Repeat?.Delay ?? 0;
        int copies = e.Repeat?.Count ?? 1;
        if (now.T < p.Start || now.T >= p.End + delay * (copies - 1)) return;
        if (_onSurface == 0 && LiesOn(e)) { DrawInItsClip(ref dc, sheet, now, p); return; }
        if (e.Type == ElementType.Adjust)
        {
            if (sheet is null) return;
            DrawAdjust(sheet, now, p);
            dc = sheet.Dc;
            return;
        }
        for (int i = 0; i < copies; i++)
        {
            double t = now.T - i * delay;
            if (t < p.Start || t >= p.End) continue;
            if (e.Trail is { } trail)
                for (int c = trail.Copies; c >= 1; c--)
                {
                    double then = t - c * trail.Gap;
                    if (then < p.Start) continue;
                    // Only while it moves: where it stands still its copies would lie on it.
                    var (was, next) = (StateOf(now, p, then, i), StateOf(now, p, then + trail.Gap, i));
                    double far = Math.Abs(was.X - next.X) * _width + Math.Abs(was.Y - next.Y) * _height + Math.Abs(was.Rotation - next.Rotation) * 2 * U + Math.Abs(was.Scale - next.Scale) * 200 * U;
                    if (far < 0.6 * U) continue;
                    DrawCopy(ref dc, sheet, now, p, then, i, trail.Strength * (1 - c / (trail.Copies + 1.0)), faint: true);
                }
            DrawCopy(ref dc, sheet, now, p, t, i, 1, faint: false);
        }
    }

    private void DrawCopy(ref DrawingContext dc, Sheet? sheet, SceneNow now, PlannedElement p, double t, int copy, double strength, bool faint)
    {
        var e = p.Element;
        if (Stand(now, p, t, copy) is not { } made) return;
        var (placed, opacity) = made;
        opacity *= strength;
        if (opacity <= 0.002) return;
        if (e.Mask?.With is { } with && now.Plan.Find(with) is { } matte && Stand(now, matte, t, 0, asMatte: true) is { } shape)
        {
            var whole = new Rect(0, 0, _width, _height);
            var mask = new DrawingBrush(shape.Drawing) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = whole, ViewportUnits = BrushMappingMode.Absolute, Viewport = whole, Stretch = Stretch.None };
            // Something the size of the frame keeps the brush's place, whatever the matte covers.
            var masked = new DrawingGroup();
            using (var m = masked.Open())
            {
                m.PushOpacityMask(mask);
                m.DrawRectangle(Brushes.Transparent, null, whole);
                m.DrawDrawing(placed);
                m.Pop();
            }
            placed = masked;
        }
        if (e.Blend != ElementBlend.Normal && !faint && sheet is not null)
        {
            var under = sheet.Flatten();
            var over = new DrawingGroup();
            using (var o = over.Open()) { o.PushOpacity(Math.Min(1, opacity)); o.DrawDrawing(placed); o.Pop(); }
            string what = DrawingName(over) ?? Guid.NewGuid().ToString("N");
            var mode = e.Blend;
            DrawExact(sheet.Dc, Worked(under, "blend " + ItemName(now, p), $"blend|{mode}|{what}", pixels => PixelEffectWork.Blended(pixels, Pixels(d => d.DrawDrawing(over)), mode)), new Int32Rect(0, 0, _width, _height));
            dc = sheet.Dc;
            return;
        }
        if (e.Type == ElementType.Panel && e.Style is not "plain" && !faint && sheet is not null && _frost is { } frost)
        {
            // Frosted glass: what is beneath, softened, seen through the panel's shape; then the panel itself.
            var under = sheet.Flatten();
            var into = sheet.Dc;
            DrawExact(into, under.Picture, new Int32Rect(0, 0, _width, _height));
            double soft = Math.Round(Math.Max(2, (e.Settings?.GetValueOrDefault("size", 20) ?? 20) * U), 2);
            into.PushClip(frost);
            into.PushOpacity(Math.Min(1, opacity * 1.6));
            DrawExact(into, Worked(under, "frost " + ItemName(now, p), FormattableString.Invariant($"frost|{soft:R}"), pixels => PixelBlur.Blur(pixels, _width, _height, soft)), new Int32Rect(0, 0, _width, _height));
            into.Pop();
            into.Pop();
            dc = into;
        }
        if (opacity < 0.998) dc.PushOpacity(opacity);
        dc.DrawDrawing(placed);
        if (opacity < 0.998) dc.Pop();
    }

    private static string ItemName(SceneNow now, PlannedElement p)
    {
        for (int i = 0; i < now.Plan.Items.Count; i++) if (ReferenceEquals(now.Plan.Items[i], p)) return i.ToString(CultureInfo.InvariantCulture);
        return "?";
    }

    /// <summary>A drawing's fingerprint in letters, or null when it cannot be known.</summary>
    private static string? DrawingName(Drawing d)
    {
        long fresh = 0;
        return DrawingKey.Of(d)?.Fingerprint(ref fresh) is { } id ? Convert.ToHexString(id) : null;
    }

    /// <summary>The shape of the frosted panel just placed, in the frame.</summary>
    private Geometry? _frost;

    /// <summary>
    /// One copy of an element placed in the frame, with its shadow, glow and blur, and how strong it is; null when it is
    /// not seen at this moment.
    /// </summary>
    private (DrawingGroup Drawing, double Opacity)? Stand(SceneNow now, PlannedElement p, double t, int copy, bool asMatte = false)
    {
        var e = p.Element;
        _frost = null;
        var s = StateOf(now, p, t, copy);
        if (LiesOn(e)) LaidOn(e, ref s);
        double age = t - p.Start;
        double come = p.EnterSeconds <= 0 ? 1 : Math.Clamp(age / p.EnterSeconds, 0, 1), gone = p.ExitSeconds <= 0 || double.IsInfinity(p.End) ? 0 : Math.Clamp((t - (p.End - p.ExitSeconds)) / p.ExitSeconds, 0, 1);
        var enter = e.Enter ?? Elements.Usual(e.Type);
        var exit = e.Exit ?? new Entrance { Kind = "fade" };
        // Text that comes in by its letters, words or lines, chips one by one, and typed text do it themselves.
        bool pieces = e.Type is ElementType.Text or ElementType.Bubble && (enter.By != PieceBy.Whole || enter.Kind == "type" || e.Spoken) || e.Type == ElementType.Chips;
        double unit = 52 * U * Math.Clamp(s.Size, 0.6, 2.2);
        var pose = pieces ? Pose.Rest : Arriving(enter, come, unit);
        bool leavesByPieces = e.Type == ElementType.Text && exit.By != PieceBy.Whole;
        var leave = leavesByPieces ? Pose.Rest : Leaving(exit, gone, unit);
        var n = new ElementNow
        {
            Scene = now, P = p, T = t, S = s, Copy = copy, In = come, Out = gone, ByPieces = pieces, Draw = Math.Clamp(Math.Min(pose.Draw, leave.Draw), 0, 1),
        };
        double opacity = (asMatte ? 1 : s.Opacity) * pose.Opacity * leave.Opacity;
        if (e.Repeat is { Count: > 1 } fading) opacity *= 1 + (fading.EndOpacity - 1) * copy / (fading.Count - 1.0);
        if (opacity <= 0.002) return null;

        var local = new DrawingGroup();
        Rect box;
        using (var d = local.Open()) box = DrawKind(d, n);
        if (box.IsEmpty || box.Width <= 0 || box.Height <= 0) return local.Children.Count == 0 ? null : (local, opacity);

        // What shows of it: wiped in from its left, or cut to a shape.
        double wipeIn = pose.Wipe, wipeOut = leave.Wipe;
        if (wipeIn < 1 || wipeOut < 0)
        {
            var wide = box;
            wide.Inflate(box.Width * 0.03 + 8 * U, box.Height * 0.2 + 8 * U);
            double from = wipeOut < 0 ? wide.X + wide.Width * (1 + wipeOut) : wide.X, to = wide.X + wide.Width * Math.Clamp(wipeIn, 0, 1);
            local = Around(local, d => d.PushClip(new RectangleGeometry(new Rect(from, wide.Y, Math.Max(0, to - from), wide.Height))));
        }
        if (e.Mask is { Shape: { } cut } mask) local = Around(local, d => d.PushOpacityMask(MaskOf(mask, cut, box)));

        // Where it stands.
        var origin = e.Origin ?? (pose.FromTop || leave.FromTop ? new ElementOrigin(0.5, 0) : ElementOrigin.Center);
        double ox = box.X + box.Width * origin.X, oy = box.Y + box.Height * origin.Y;
        double scale = Math.Max(0, s.Scale) * pose.Scale * leave.Scale * (LiesOn(e) ? FitOn(now, p) : 1), sx = scale * s.ScaleX, sy = scale * s.ScaleY, turn = s.Rotation + pose.Rotation + leave.Rotation;
        double cx = s.X * _width + pose.Dx + leave.Dx, cy = s.Y * _height + pose.Dy + leave.Dy;
        if (e.Repeat is { } r)
        {
            double share = r.Count > 1 ? copy / (r.Count - 1.0) : 0;
            double grow = 1 + (r.EndScale - 1) * share;
            sx *= grow; sy *= grow;
            switch (r.In)
            {
                case "grid":
                {
                    int columns = Math.Max(1, r.Columns ?? (int)Math.Ceiling(Math.Sqrt(r.Count))), rows = (r.Count + columns - 1) / columns;
                    double gx = r.Dx ?? box.Width * 1.25 / _width, gy = r.Dy ?? box.Height * 1.25 / _height;
                    cx += (copy % columns - (columns - 1) / 2.0) * gx * _width;
                    cy += (copy / columns - (rows - 1) / 2.0) * gy * _height;
                    break;
                }
                case "ring":
                {
                    bool round = Math.Abs(r.Sweep) >= 359.9;
                    double angle = r.From + r.Sweep * (round ? copy / (double)r.Count : share), far = (r.Radius ?? 0.25) * _height;
                    cx += Math.Sin(angle * Math.PI / 180) * far;
                    cy -= Math.Cos(angle * Math.PI / 180) * far;
                    if (r.Turn) turn += angle;
                    break;
                }
                default:
                    cx += copy * (r.Dx ?? (r.Dy is null ? box.Width * 1.25 / _width : 0)) * _width;
                    cy += copy * (r.Dy ?? 0) * _height;
                    break;
            }
        }
        if (Math.Abs(sx) < 1e-4 || Math.Abs(sy) < 1e-4) return null;
        var place = Matrix.Identity;
        place.Translate(-ox, -oy);
        place.Scale(sx, sy);
        if (e.Squash > 0)
        {
            var (along, across, angle) = Squashed(now, p, t, copy);
            if (Math.Abs(along - 1) > 1e-4) { place.Rotate(turn - angle); place.Scale(along, across); place.Rotate(angle); turn = 0; }
        }
        place.Rotate(turn);
        place.Translate(ox + cx, oy + cy);
        // A name plate or a reminder belongs to the screen, not to the scene: the camera passes it by.
        if (!(e.Fixed ?? e.Type is ElementType.LowerThird or ElementType.Reminder) && !LiesOn(e))
        {
            double near = 1 + e.Depth * Math.Clamp(now.Scene.Camera?.Depth ?? 0, 0, 1);
            place.Append(CameraAt(now, e.Behind && e.Depth == 0 ? 1 - Math.Clamp(now.Scene.Camera?.Depth ?? 0, 0, 1) * 0.5 : near));
        }

        double tilt = s.Tilt + pose.Tilt + leave.Tilt, lean = s.Lean, blur = (s.Blur + pose.Blur + leave.Blur) * U;
        var placed = new DrawingGroup();
        using (var d = placed.Open())
        {
            // A subject drawn again over the text behind it throws its own shadow, on that text alone.
            bool shadow = (e.Shadow || e.Frame is not null) && !_onlySubject;
            double light = _onlySubject ? 0 : e.Glow;
            string slot = ItemName(now, p) + (_onlySubject ? "+" : "");
            if (Math.Abs(tilt) > 0.05 || Math.Abs(lean) > 0.05)
                DrawTilted(d, local, box, place, tilt, lean, blur, shadow, light, e, slot);
            else
            {
                if (shadow || light > 0) DrawHalo(d, local, place, shadow, light, e, slot + "/" + copy);
                if (blur >= 0.6) DrawSoft(d, local, place, blur, slot + "/" + copy);
                else
                {
                    d.PushTransform(new MatrixTransform(place));
                    d.DrawDrawing(local);
                    d.Pop();
                }
            }
        }
        if (e.Type == ElementType.Panel)
            _frost = new RectangleGeometry(box, PanelRadius(e), PanelRadius(e), new MatrixTransform(place));
        return (placed, opacity);
    }

    private static DrawingGroup Around(DrawingGroup inner, Action<DrawingContext> push)
    {
        var g = new DrawingGroup();
        using (var d = g.Open()) { push(d); d.DrawDrawing(inner); d.Pop(); }
        return g;
    }

    // ------------------------------------------------------------------ masks

    private readonly Dictionary<string, Brush> _masks = new(StringComparer.Ordinal);

    /// <summary>A mask as a brush over the element's box: white where it shows, clear where it does not, soft between.</summary>
    private Brush MaskOf(ElementMask m, string shape, Rect box)
    {
        string name = FormattableString.Invariant($"{shape}|{m.X:R}|{m.Y:R}|{m.Width:R}|{m.Height:R}|{m.Soft:R}|{m.Outside}|{box.X:F2}|{box.Y:F2}|{box.Width:F2}|{box.Height:F2}");
        if (_masks.TryGetValue(name, out var known)) return known;
        Brush made;
        if (shape is "left" or "right" or "top" or "bottom")
        {
            // It fades out towards that side, over "soft" of the way (all of it without one).
            double over = m.Soft > 0 ? m.Soft : 1;
            var (a, b) = shape switch { "left" => (new Point(1, 0), new Point(0, 0)), "right" => (new Point(0, 0), new Point(1, 0)), "top" => (new Point(0, 1), new Point(0, 0)), _ => (new Point(0, 0), new Point(0, 1)) };
            var line = new LinearGradientBrush { StartPoint = a, EndPoint = b };
            var (shown, hidden) = m.Outside ? (Colors.Transparent, Colors.White) : (Colors.White, Colors.Transparent);
            line.GradientStops.Add(new GradientStop(shown, 0));
            line.GradientStops.Add(new GradientStop(shown, 1 - over));
            line.GradientStops.Add(new GradientStop(hidden, 1));
            made = line;
        }
        else
        {
            var at = new Rect(box.X + box.Width * (m.X - m.Width / 2), box.Y + box.Height * (m.Y - m.Height / 2), box.Width * m.Width, box.Height * m.Height);
            // A soft edge lies inside the shape: at its outline nothing is left.
            double edge = m.Soft * Math.Min(at.Width, at.Height) / 2, soft = edge * 0.42;
            if (edge > 0) at.Inflate(-edge * 0.6, -edge * 0.6);
            Geometry g = ShapeOf(shape, at, shape == "round" ? Math.Min(at.Width, at.Height) * 0.18 : 0);
            var room = box;
            room.Inflate(4, 4);
            if (m.Outside) g = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(Rect.Inflate(room, soft * 3 + 8, soft * 3 + 8)), g);
            double k = Math.Min(1, 900 / Math.Max(room.Width, room.Height));
            int w = Math.Max(2, (int)Math.Ceiling(room.Width * k)), h = Math.Max(2, (int)Math.Ceiling(room.Height * k));
            var pixels = Raster(d => d.DrawGeometry(Brushes.White, null, g), w, h, new Matrix(k, 0, 0, k, -room.X * k, -room.Y * k));
            if (soft * k >= 1) pixels = PixelBlur.Blur(pixels, w, h, soft * k);
            var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
            picture.Freeze();
            made = new ImageBrush(picture) { ViewportUnits = BrushMappingMode.Absolute, Viewport = room, Stretch = Stretch.Fill };
        }
        made.Freeze();
        if (_masks.Count > 60) _masks.Clear();
        return _masks[name] = made;
    }

    // ------------------------------------------------------------------ pictures of one element

    /// <summary>Draws into a picture of its own size, and gives its pixels.</summary>
    private static byte[] Raster(Action<DrawingContext> draw, int w, int h, Matrix to)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new MatrixTransform(to));
            draw(dc);
            dc.Pop();
        }
        var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = GC.AllocateUninitializedArray<byte>(w * h * 4);
        target.CopyPixels(pixels, w * 4, 0);
        return pixels;
    }

    /// <summary>Pictures of elements made by working on their pixels, each kept while it is made from the same things.</summary>
    private readonly Dictionary<string, (DrawingKey? Key, string Recipe, BitmapSource Picture, Rect At, long Used)> _own = new(StringComparer.Ordinal);
    private long _ownClock;

    /// <summary>
    /// A picture made from a drawing: its pixels, given room round them, worked on. In the drawing's own coordinates; kept
    /// while the drawing and the recipe stay the same.
    /// </summary>
    /// <param name="scale">Pixels for each unit of the drawing.</param>
    private (BitmapSource Picture, Rect At)? OwnPicture(Drawing drawing, string slot, string recipe, double room, double scale, Func<byte[], int, int, byte[]> work)
    {
        var bounds = drawing.Bounds;
        if (bounds.IsEmpty || !double.IsFinite(bounds.Width + bounds.Height + bounds.X + bounds.Y)) return null;
        var at = Rect.Inflate(bounds, room + 1, room + 1);
        // Never larger than about four frames: a huge element is made at a lower size.
        scale = Math.Min(scale, Math.Sqrt(4.0 * _width * _height / Math.Max(1, at.Width * at.Height)));
        int w = Math.Max(2, (int)Math.Ceiling(at.Width * scale)), h = Math.Max(2, (int)Math.Ceiling(at.Height * scale));
        at = new Rect(at.X, at.Y, w / scale, h / scale);
        recipe += FormattableString.Invariant($"|{scale:R}|{room:R}");
        var key = DrawingKey.Of(drawing);
        if (_own.TryGetValue(slot, out var kept) && key is not null && key.Equals(kept.Key) && kept.Recipe == recipe)
        {
            _own[slot] = kept with { Used = ++_ownClock };
            return (kept.Picture, kept.At);
        }
        if (_describing && key is not null)
        {
            long fresh = 0;
            if (key.Fingerprint(ref fresh) is { } id)
            {
                _standIn = true;
                return (PictureFingerprint.StandIn("own|" + Convert.ToHexString(id) + "|" + recipe), at);
            }
        }
        var pixels = work(Raster(d => d.DrawDrawing(drawing), w, h, new Matrix(scale, 0, 0, scale, -at.X * scale, -at.Y * scale)), w, h);
        var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        picture.Freeze();
        // While describing, nothing real is kept: the picture must have the same fingerprint whichever way it was met.
        PictureFingerprintOf(picture, key, recipe);
        if (_own.Count > 80) foreach (var old in _own.OrderBy(o => o.Value.Used).Take(30).Select(o => o.Key).ToList()) _own.Remove(old);
        _own[slot] = (key, recipe, picture, at, ++_ownClock);
        return (picture, at);
    }

    /// <summary>Gives a picture made here the fingerprint its stand-in has, so a frame is known by the same name described or drawn.</summary>
    private static void PictureFingerprintOf(BitmapSource picture, DrawingKey? key, string recipe)
    {
        long fresh = 0;
        if (key?.Fingerprint(ref fresh) is { } id) PictureFingerprint.NameAs(picture, "own|" + Convert.ToHexString(id) + "|" + recipe);
    }

    /// <summary>How much larger the frame shows a drawing's unit.</summary>
    private static double ScaleOf(Matrix m) => Math.Clamp(Math.Sqrt(Math.Abs(m.M11 * m.M22 - m.M12 * m.M21)), 0.05, 12);

    /// <summary>The element out of focus.</summary>
    private void DrawSoft(DrawingContext dc, DrawingGroup local, Matrix place, double blur, string slot)
    {
        double scale = ScaleOf(place) * (blur > 8 ? 0.5 : 1);
        double r = Math.Round(blur * (blur > 8 ? 0.5 : 1), 2);
        if (OwnPicture(local, "soft " + slot, FormattableString.Invariant($"soft|{r:R}"), blur * 2.6 / ScaleOf(place), scale, (px, w, h) => PixelBlur.Blur(px, w, h, r)) is not { } soft) return;
        dc.PushTransform(new MatrixTransform(place));
        dc.DrawImage(soft.Picture, soft.At);
        dc.Pop();
    }

    /// <summary>Its shadow, falling to where the video's light sends it, and its glow, in its own colour.</summary>
    private void DrawHalo(DrawingContext dc, DrawingGroup local, Matrix place, bool shadow, double glow, Element e, string slot)
    {
        double scale = ScaleOf(place) * 0.5;
        if (shadow)
        {
            double r = 20 * U * 0.5;
            if (OwnPicture(local, "shadow " + slot, FormattableString.Invariant($"shadow|{r:R}"), 60 * U / ScaleOf(place), scale, (px, w, h) => PixelBlur.Blur(PixelEffectWork.Tinted(px, 0, 0, 0, 0.5), w, h, r)) is { } dark)
            {
                var (dx, dy) = LightFall(16 * U);
                dc.PushTransform(new TranslateTransform(dx, dy));
                dc.PushTransform(new MatrixTransform(place));
                dc.DrawImage(dark.Picture, dark.At);
                dc.Pop();
                dc.Pop();
            }
        }
        if (glow > 0)
        {
            var c = ColourOf(e.Color, e.Fill is { } f && f != "none" ? ColourOf(f, Accent) : Accent);
            double r = 26 * U * 0.5;
            if (OwnPicture(local, "glow " + slot, FormattableString.Invariant($"glow|{c}|{r:R}"), 80 * U / ScaleOf(place), scale, (px, w, h) => PixelBlur.Blur(PixelEffectWork.Tinted(px, c.R, c.G, c.B, 1.35), w, h, r)) is { } light)
            {
                dc.PushTransform(new MatrixTransform(place));
                for (double left = glow * 1.6; left > 0.01; left -= 1)
                {
                    dc.PushOpacity(Math.Min(1, left));
                    dc.DrawImage(light.Picture, light.At);
                    dc.Pop();
                }
                dc.Pop();
            }
        }
    }

    /// <summary>Where shadows fall: to the side away from the video's one light (straight down without one).</summary>
    private (double X, double Y) LightFall(double far)
    {
        double angle = (C.Canvas.Light ?? 90) * Math.PI / 180;
        return (Math.Cos(angle) * far, Math.Sin(angle) * far);
    }

    /// <summary>The element turned in depth, seen by a camera in front of it: its picture warped into place.</summary>
    private void DrawTilted(DrawingContext dc, DrawingGroup local, Rect box, Matrix place, double tilt, double lean, double blur, bool shadow, double glow, Element e, string slot)
    {
        double scale = ScaleOf(place);
        if (OwnPicture(local, "flat " + slot, "flat", 2, scale, (px, _, _) => px) is not { } flat) return;
        // Its four corners in the frame: turned about the middle of its box, then seen from a distance.
        double a = tilt * Math.PI / 180, b = lean * Math.PI / 180, far = 2.3 * _height / Math.Max(0.05, scale);
        double mx = box.X + box.Width / 2, my = box.Y + box.Height / 2;
        Point Seen(double x, double y)
        {
            double px = x - mx, py = y - my;
            double x1 = px * Math.Cos(a), z = px * Math.Sin(a), y1 = py * Math.Cos(b) - z * Math.Sin(b), z1 = py * Math.Sin(b) + z * Math.Cos(b);
            double k = far / Math.Max(far * 0.2, far + z1);
            return place.Transform(new Point(mx + x1 * k, my + y1 * k));
        }
        var at = flat.At;
        var corners = new[] { Seen(at.Left, at.Top), Seen(at.Right, at.Top), Seen(at.Right, at.Bottom), Seen(at.Left, at.Bottom) };
        double room = (shadow ? 90 * U : 0) + (glow > 0 ? 80 * U : 0) + blur * 2.6;
        int x0 = (int)Math.Floor(Math.Max(-room, corners.Min(c => c.X)) - 1), y0 = (int)Math.Floor(Math.Max(-room, corners.Min(c => c.Y)) - 1);
        int x1 = (int)Math.Ceiling(Math.Min(_width + room, corners.Max(c => c.X)) + 1), y1 = (int)Math.Ceiling(Math.Min(_height + room, corners.Max(c => c.Y)) + 1);
        if (x1 - x0 < 2 || y1 - y0 < 2) return;
        string how = string.Join(";", corners.Select(c => FormattableString.Invariant($"{c.X:F3},{c.Y:F3}")));
        BitmapSource warped;
        if (_describing && PictureFingerprint.NameOf(flat.Picture) is { } name)
        {
            _standIn = true;
            warped = PictureFingerprint.StandIn($"tilted|{name}|{how}|{x0},{y0},{x1},{y1}");
        }
        else
        {
            var from = new byte[flat.Picture.PixelWidth * flat.Picture.PixelHeight * 4];
            flat.Picture.CopyPixels(from, flat.Picture.PixelWidth * 4, 0);
            var moved = corners.Select(c => (c.X - x0, c.Y - y0)).ToArray();
            var pixels = PerspectiveWarp.Into(from, flat.Picture.PixelWidth, flat.Picture.PixelHeight, moved, x1 - x0, y1 - y0);
            warped = BitmapSource.Create(x1 - x0, y1 - y0, 96, 96, PixelFormats.Pbgra32, null, pixels, (x1 - x0) * 4);
            warped.Freeze();
            if (_onlySubject) PictureCuts.Told(warped);
            if (PictureFingerprint.NameOf(flat.Picture) is { } known) PictureFingerprint.NameAs(warped, $"tilted|{known}|{how}|{x0},{y0},{x1},{y1}");
        }
        var seen = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(seen, BitmapScalingMode.NearestNeighbor);
        using (var g = seen.Open()) g.DrawImage(warped, new Rect(x0, y0, x1 - x0, y1 - y0));
        // The further it is turned, the further it stands off what is behind it.
        if (shadow || glow > 0)
        {
            double off = (Math.Abs(tilt) + Math.Abs(lean)) / 40;
            var shift = new Matrix(1, 0, 0, 1, Math.Sign(tilt) * -18 * U * Math.Min(1, Math.Abs(tilt) / 25), 14 * U * Math.Min(1.5, off));
            if (shadow) DrawHalo(dc, seen, shift, true, 0, e, "tilted " + slot);
            if (glow > 0) DrawHalo(dc, seen, Matrix.Identity, false, glow, e, "tilted glow " + slot);
        }
        if (blur >= 0.6) DrawSoft(dc, seen, Matrix.Identity, blur, "tilted " + slot);
        else dc.DrawDrawing(seen);
    }

    // ------------------------------------------------------------------ adjustments

    /// <summary>Everything beneath an "adjust" element, changed: all of the frame, or its box or mask.</summary>
    /// <summary>Where the scene's pointer is, in shares of the frame before the scene's camera, and how well it is seen; null when it is not there.</summary>
    private (double X, double Y, double Seen)? PointerAt(SceneNow now, double t)
    {
        if (_screenMap is not { } map) return null;
        if (_timeline.Hands.Count > now.Index && _timeline.Hands[now.Index] is { Visible: true } hand)
            return hand.At(t) is { Opacity: > 0 } h ? In(map(h.X, h.Y), h.Opacity) : null;
        foreach (var given in now.Scene.Overlays.Where(o => o.Type == OverlayType.Pointer))
        {
            var (o, moved) = _timeline.Moved(given, t);
            double a = _timeline.OverlayOpacity(now.Index, o, t) * Math.Clamp(moved?.Opacity ?? 1, 0, 1);
            if (a <= 0) continue;
            var (x, y, _) = PointerWay(o, now.Index, t);
            return In(map(x, y), a);
        }
        return null;
        (double, double, double)? In(Point at, double seen) => (at.X / _width, at.Y / _height, seen);
    }

    /// <summary>
    /// Where an effect's point is when its settings do not say (in shares of the frame): the middle of its shape, or where
    /// the element is. Null when it is given in the settings, or nothing says where.
    /// </summary>
    private static (double X, double Y)? PointOf(Element e, string effect, MotionState s, Rect box, double w, double h)
    {
        static bool Says(Dictionary<string, double>? settings) => settings?.Keys.Any(k => k.Equals("x", StringComparison.OrdinalIgnoreCase) || k.Equals("y", StringComparison.OrdinalIgnoreCase)) == true;
        if (!PixelEffects.HasPoint(effect) || Says(e.Settings) || e.Moves?.Any(m => Says(m.Settings)) == true) return null;
        if (e.Mask is { Shape: { } shape } mask && shape is not ("left" or "right" or "top" or "bottom")) return ((box.X + box.Width * mask.X) / w, (box.Y + box.Height * mask.Y) / h);
        bool placed = e.X is not null || e.Y is not null || e.With is not null || e.Track is not null || e.Width is not null || e.Height is not null || e.Moves?.Any(m => m.X is not null || m.Y is not null || m.Path is not null) == true;
        return placed ? ((box.X + box.Width / 2) / w, (box.Y + box.Height / 2) / h) : null;
    }

    private void DrawAdjust(Sheet sheet, SceneNow now, PlannedElement p)
    {
        var e = p.Element;
        var s = StateOf(now, p, now.T);
        double come = p.EnterSeconds <= 0 ? 1 : Math.Clamp((now.T - p.Start) / p.EnterSeconds, 0, 1), gone = p.ExitSeconds <= 0 || double.IsInfinity(p.End) ? 0 : Math.Clamp((now.T - (p.End - p.ExitSeconds)) / p.ExitSeconds, 0, 1);
        double much = Math.Clamp(s.Value, 0, 4) * VideoPlan.Ease(come) * (1 - VideoPlan.Ease(gone)), opacity = s.Opacity;
        string effect = e.Effect!.ToLowerInvariant();
        if (much <= 0.001 || opacity <= 0.002) return;
        var under = sheet.Flatten();
        var dc = sheet.Dc;
        var whole = new Int32Rect(0, 0, _width, _height);
        double w = (e.Width ?? 1) * _width, h = (e.Height ?? 1) * _height;
        if (e.Width is not null && double.IsFinite(s.Width)) w = s.Width * _width;
        if (e.Height is not null && double.IsFinite(s.Height)) h = s.Height * _height;
        var box = new Rect(s.X * _width - w / 2, s.Y * _height - h / 2, w, h);
        // What it goes with is seen through the scene's camera, so it is too.
        if ((e.With is not null || e.Track is not null) && e.Fixed != true && CameraAt(now, 1) is { IsIdentity: false } camera)
        {
            var (at, k) = (camera.Transform(new Point(s.X * _width, s.Y * _height)), Math.Sqrt(Math.Abs(camera.Determinant)));
            box = new Rect(at.X - w * k / 2, at.Y - h * k / 2, w * k, h * k);
        }
        // What moves on its own goes on while the action is frozen; what runs at a speed goes from its own beginning.
        double age = Math.Round(now.T - p.Start, 4), seconds = effect == "glitch" ? age : Math.Round(_timeline.Starts[now.Index] + now.Seen, 4);
        bool runs = PixelEffects.HasSpeed(effect);
        var point = PointOf(e, effect, s, box, _width, _height);
        double Setting(string name) => name == "x" && point is { } px ? px.X : name == "y" && point is { } py ? py.Y : p.Motion.Named(name, now.T) ?? PixelEffects.Setting(effect, e.Settings, name);
        (byte, byte, byte)? tint = s.Colour is { } c ? ((byte)Math.Round(c.R), (byte)Math.Round(c.G), (byte)Math.Round(c.B)) : Colour.Parse(e.Color) is { } own ? (own.R, own.G, own.B) : null;
        var settings = new PixelEffectWork.Recipe(effect, Math.Round(much, 4), _width, _height, U, PixelEffectWork.Moves(effect) && (!runs || effect == "glitch") ? seconds : 0, runs ? Math.Round(GlitchBursts.RunOf(p, effect, age), 5) : 0, Setting,
            effect == "look" ? _looks.TableOf(e.Look) : null, tint);
        var changed = effect == "shader" ? Shaded(under, now, p, much, tint is { } hue ? Color.FromRgb(hue.Item1, hue.Item2, hue.Item3) : null) : Worked(under, "adjust " + ItemName(now, p), settings.Name(PixelEffects.All.First(x => x.Name == effect).Settings.Select(x => x.Name)) + (effect == "look" ? "|" + _looks.IdOf(e.Look) : ""),
            pixels => PixelEffectWork.Apply(pixels, settings));
        bool part = e.Width is not null || e.Height is not null || e.Mask is not null;
        if (!part && opacity >= 0.998)
        {
            DrawExact(dc, changed, whole);
            return;
        }
        DrawExact(dc, under.Picture, whole);
        int pushed = 0;
        if (part && e.Mask?.Shape is null && e.Mask?.With is null) { dc.PushClip(new RectangleGeometry(box, (e.Radius ?? 0) * U, (e.Radius ?? 0) * U)); pushed++; }
        if (e.Mask is { Shape: { } shape } mask) { dc.PushOpacityMask(MaskOf(mask, shape, box)); pushed++; }
        else if (e.Mask?.With is { } with && now.Plan.Find(with) is { } matte && Stand(now, matte, now.T, 0, asMatte: true) is { } cut)
        {
            var all = new Rect(0, 0, _width, _height);
            dc.PushOpacityMask(new DrawingBrush(cut.Drawing) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = all, ViewportUnits = BrushMappingMode.Absolute, Viewport = all, Stretch = Stretch.None });
            pushed++;
        }
        if (opacity < 0.998) { dc.PushOpacity(opacity); pushed++; }
        DrawExact(dc, changed, whole);
        for (int i = 0; i < pushed; i++) dc.Pop();
    }

    /// <summary>A file and when it last changed, for recipes.</summary>
    private static string FileName(string path)
    {
        try { var f = new FileInfo(path); return f.Exists ? FormattableString.Invariant($"{path}|{f.Length}|{f.LastWriteTimeUtc.Ticks}") : path; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return path; }
    }
}

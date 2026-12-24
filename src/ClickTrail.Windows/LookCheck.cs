using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// How the text of a video will read, checked on drawn frames before rendering: text too small for a phone, text that
/// something drawn later covers (a label, a countdown, a caption), text with too little contrast against what is
/// behind it, and code drawn small because of one long line. Each scene is drawn at a few moments, and at every key
/// term, countdown and overlay. Only the text ClickTrail draws is read, not text inside screenshots and pictures.
/// </summary>
internal static class LookCheck
{
    /// <summary>A finding: the scene (from 0), when, what kind ("small", "covered", "overlap", "contrast", "long line") and what to do.</summary>
    internal sealed record Problem(int Scene, double Time, string Kind, string Text);

    /// <summary>Text under this many pixels (at 1080 high) cannot be read on a phone.</summary>
    public const double Tiny = 16;
    /// <summary>Most of a scene's text should be at least this high (at 1080 high) to read well on a phone.</summary>
    public const double Readable = 26;
    /// <summary>The least contrast for ordinary text; large text (32 pixels and over) may have 3 : 1.</summary>
    public const double LeastContrast = 4.5;

    /// <summary>Something drawn in a frame: a line of text, or a filled shape or picture, with how much it hides.</summary>
    private sealed record Item(Rect Box, string? Text, double Em, Color[] Inks, double Cover, bool Fill)
    {
        /// <summary>Text: points spread over its letters, in the frame (turned text's box is much larger than its letters).</summary>
        public Point[]? Samples { get; init; }
        /// <summary>A filled shape: its outline and what places it in the frame, to tell whether it covers a point.</summary>
        public Geometry? Shape { get; init; }
        public Matrix ShapeToFrame { get; init; } = Matrix.Identity;
        /// <summary>A shape filled with one colour: that colour (how much it hides is <see cref="Cover"/>).</summary>
        public Color? Paint { get; init; }
        /// <summary>Text: each piece of the line in one colour, with points over its letters (a line is drawn a word at a time).</summary>
        public (Color Ink, Point[] Samples)[] Parts { get; init; } = Array.Empty<(Color, Point[])>();
        /// <summary>Text filled with a picture: the colour it has at a place of the frame.</summary>
        public Func<Point, Color?>? Filled { get; init; }
        /// <summary>The subject of a picture, drawn again over the text behind it: the places it hides.</summary>
        public Func<Point, bool>? Hides { get; init; }
    }

    /// <summary>
    /// What is right behind some letters, when one colour is: the last shape drawn before the text (index
    /// <paramref name="before"/>) that covers them, filled with one colour that hides nearly all under it. A word on its
    /// own pill sits on the pill, not on the box round it. Null when a picture, a shaded or see-through shape, or a shape
    /// covering only some of the letters is behind them; the band round the text then tells.
    /// </summary>
    private static Color? RightBehind(List<Item> items, int before, Point[] samples, Color band)
    {
        if (samples.Length == 0) return null;
        for (int j = before - 1; j >= 0; j--)
        {
            var s = items[j];
            if (s.Text is not null) continue;
            int inside = s.Shape is { } outline && s.ShapeToFrame.HasInverse
                ? samples.Count(p => s.Box.Contains(p) && outline.FillContains(Inverse(s.ShapeToFrame).Transform(p)))
                : samples.Count(s.Box.Contains);
            double share = (double)inside / samples.Length;
            if (share <= 0.1) continue;                                       // beside the letters, not behind them
            if (share < 0.9 || s.Paint is not { } paint || s.Cover < 0.9) return null;
            double a = s.Cover;
            return Color.FromRgb((byte)(paint.R * a + band.R * (1 - a)), (byte)(paint.G * a + band.G * (1 - a)), (byte)(paint.B * a + band.B * (1 - a)));
        }
        return null;
    }

    private static Matrix Inverse(Matrix m)
    {
        m.Invert();
        return m;
    }

    /// <summary>
    /// How much of a piece of text a shape really covers, from points spread over its letters: a slanted shape or turned
    /// text can share a box without one hiding the other. Null when it cannot be told, and the boxes are trusted.
    /// </summary>
    private static double? ReallyCovered(Item text, Item shape)
    {
        if (text.Samples is not { Length: > 0 } points || shape.Shape is not { } outline || !shape.ShapeToFrame.HasInverse) return null;
        var back = shape.ShapeToFrame;
        back.Invert();
        int inside = points.Count(p => shape.Box.Contains(p) && outline.FillContains(back.Transform(p)));
        return (double)inside / points.Length;
    }

    public static List<Problem> Find(CompositionTimeline timeline, CompositionRenderer renderer, CancellationToken ct = default)
    {
        renderer.GridPictures = false;
        renderer.KeepDrawing = true;
        renderer.ReuseRepeats = false;
        renderer.Guides = false;
        renderer.PrintHands = true;
        var c = timeline.Composition;
        var (w, h) = c.Size;
        int fps = c.Canvas.Fps;
        var problems = new List<Problem>();
        var said = new HashSet<string>(StringComparer.Ordinal);
        // Each scene's text, by size and how many letters, to judge the size most of it is.
        var sizes = new Dictionary<int, List<(double Em, int Letters)>>();
        // The same while a code close-up is pushed in (it enlarges the marked lines): said beside the size of the rest.
        var closeUp = new Dictionary<int, List<(double Em, int Letters)>>();
        var smallest = new Dictionary<int, (double Em, string Text, double Time)>();
        int lastFrame = -1;
        foreach (var (scene, time) in Moments(timeline))
        {
            ct.ThrowIfCancellationRequested();
            int frame = Math.Clamp((int)Math.Floor(time * fps), 0, Math.Max(0, timeline.FrameCount - 1));
            if (frame == lastFrame) continue;
            lastFrame = frame;
            var pixels = renderer.RenderAsync(frame).GetAwaiter().GetResult();
            if (renderer.LastDrawing is not { } drawing) continue;
            double at = frame / (double)fps;
            var (found, texts) = Read(drawing, pixels, w, h, renderer.LinkPlaces(scene));
            var into = renderer.LastCodeScale > 1.15 ? closeUp : sizes;
            foreach (var (text, em) in texts)
            {
                if (!into.TryGetValue(scene, out var list)) into[scene] = list = new();
                list.Add((em, text.Length));
                // The smallest text, named by the longest piece of it (a line of code, not its line number).
                if (em < Tiny && (!smallest.TryGetValue(scene, out var least) || em < least.Em - 0.5 || em < least.Em + 0.5 && text.Length > least.Text.Length))
                    smallest[scene] = (em, text, at);
            }
            foreach (var (kind, text, words) in found)
                if (said.Add(kind + "|" + scene + "|" + text)) problems.Add(new(scene, at, kind, words));
            // A diagram: its boxes, its labels and its lines, each in its own place.
            if (c.Scenes[scene].Kind == SceneKind.Diagram && renderer.LastDiagram is { } diagram)
                foreach (string note in Overlaps.Of(diagram, c.Scenes[scene].Nodes.Where(n => n.X is not null || n.Y is not null).Select(n => n.Id).ToHashSet(), 3 * Math.Min(w, h) / 1080.0))
                    if (said.Add("overlap|" + scene + "|" + note)) problems.Add(new(scene, at, "overlap", note));
        }

        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (smallest.TryGetValue(i, out var least))
                problems.Add(new(i, least.Time, "small", string.Create(CultureInfo.InvariantCulture,
                    $"\"{Short(least.Text)}\" is {least.Em:0} pixels high (at 1080 high): under {Tiny:0} it cannot be read on a phone.")));
            if (sizes.TryGetValue(i, out var list) && Middle(list) is var most && most < Readable)
                problems.Add(new(i, timeline.Starts[i], "small", closeUp.TryGetValue(i, out var near) && Middle(near) is var big && big >= Readable
                    ? string.Create(CultureInfo.InvariantCulture,
                        $"Most of the text is {most:0} pixels high (at 1080 high) while the whole code shows; the close-ups bring the marked lines to {big:0}. {Readable:0} or more reads well on a phone: mark lines from the start, or show less code.")
                    : string.Create(CultureInfo.InvariantCulture,
                        $"Most of the text is {most:0} pixels high (at 1080 high): {Readable:0} or more reads well on a phone. Show less at once, or let the content fill more of the frame.")));
            else if (!sizes.ContainsKey(i) && closeUp.TryGetValue(i, out var only) && Middle(only) is var onlyClose && onlyClose < Readable)
                problems.Add(new(i, timeline.Starts[i], "small", string.Create(CultureInfo.InvariantCulture,
                    $"Most of the text is {onlyClose:0} pixels high (at 1080 high): {Readable:0} or more reads well on a phone. Show less at once, or let the content fill more of the frame.")));
            // Working that has been made small to fit: formulae are drawn as shapes, so their size is asked for.
            if (renderer.FormulaSize(i) is { } em && em * 1080 / Math.Min(w, h) is var formulae && formulae < Readable)
                problems.Add(new(i, timeline.Starts[i], "small", string.Create(CultureInfo.InvariantCulture,
                    $"The working is {formulae:0} pixels high (at 1080 high): {Readable:0} or more reads well on a phone. {(Boards.Shared(c, i).Count > 1 ? "Wipe the board (\"wipes\"), or let a scene begin a new one." : "Show fewer lines at once, or wipe the board (\"wipes\") on the way.")}")));
            if (renderer.LongestLine(i) is { } line && line.Size < 34 && line.Broken > line.Size * 1.12)
                problems.Add(new(i, timeline.Starts[i], "long line", string.Create(CultureInfo.InvariantCulture,
                    $"Line {line.Line} has {line.Length} characters, so the code is {line.Size:0} pixels high; broken in two after \"{line.BreakAfter}\" near its middle, it could be {line.Broken:0}.")));
        }
        // At most three of a kind a scene: the rest are said as a number.
        var kept = new List<Problem>();
        foreach (var group in problems.GroupBy(p => (p.Scene, p.Kind)))
        {
            var list = group.OrderBy(p => p.Time).ToList();
            kept.AddRange(list.Take(3));
            if (list.Count > 3) kept.Add(list[2] with { Text = $"…and {list.Count - 3} more like it in this scene." });
        }
        return kept.OrderBy(p => p.Scene).ThenBy(p => p.Time).ToList();
    }

    /// <summary>
    /// One drawn frame, read: its text covered by something drawn later or too faint on what is behind it (the kind,
    /// the text and what to say), and every piece of text with its size at 1080 high.
    /// </summary>
    /// <param name="links">Places a video site's links will cover (an end screen's): nothing should be there.</param>
    internal static (List<(string Kind, string Text, string Words)> Found, List<(string Text, double Em)> Texts) Read(DrawingGroup drawing, byte[] pixels, int w, int h, IReadOnlyList<Rect>? links = null)
    {
        double toHd = 1080.0 / Math.Min(w, h), frameArea = (double)w * h;
        var found = new List<(string, string, string)>();
        var texts = new List<(string, double)>();
        var items = Lines(Walked(drawing));
        foreach (var link in links ?? Array.Empty<Rect>())
        {
            // What the end screen draws there itself is faint; a background is larger than a place.
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                double size = it.Box.Width * it.Box.Height;
                if (it.Cover < 0.6 || size <= 0 || size > frameArea * 0.4) continue;
                var both = Rect.Intersect(it.Box, link);
                if (both.IsEmpty || both.Width * both.Height < Math.Min(size * 0.2, link.Width * link.Height * 0.1)) continue;
                string what = it.Text is { } words ? $"\"{Short(words)}\"" : What(items, i);
                found.Add(("end screen", it.Text ?? what, $"{char.ToUpper(what[0], CultureInfo.InvariantCulture)}{what[1..]} is where the video site puts its links over the end screen: move it, or leave it out of this card."));
                break;
            }
        }
        for (int i = 0; i < items.Count; i++)
        {
            var t = items[i];
            if (t.Text is not { } text || t.Cover < 0.5 || !t.Box.IntersectsWith(new Rect(0, 0, w, h))) continue;
            double em = t.Em * toHd;
            texts.Add((text, em));
            if (em < Tiny) continue;

            // Covered: something filled, drawn later, over a quarter of the text or more.
            double area = t.Box.Width * t.Box.Height;
            bool covered = false;
            for (int j = i + 1; j < items.Count && area > 0; j++)
            {
                var s = items[j];
                if (s.Hides is { } hides)
                {
                    // Text stands behind it on purpose: said only when it can no longer be read.
                    if (s.Cover < 0.6 || CompositionRenderer.TooHidden(text, t.Box, hides) is not { } hidden) continue;
                    found.Add(("covered", text, hidden));
                    covered = true;
                    break;
                }
                if (!s.Fill || s.Cover < 0.6 || s.Box.Width * s.Box.Height > frameArea * 0.4) continue;
                var both = Rect.Intersect(t.Box, s.Box);
                if (both.IsEmpty || both.Width * both.Height < area * 0.25) continue;
                if (ReallyCovered(t, s) is { } really && really < 0.25) continue;
                if (s.Text is { } same && same == text && Near(s.Box, t.Box)) continue;   // drawn twice in one place (an outline)
                found.Add(("covered", text, $"\"{Short(text)}\" is covered by {What(items, j)} drawn over it."));
                covered = true;
                break;
            }

            // Two pieces of text partly on each other, with nothing between them.
            for (int j = i + 1; j < items.Count && !covered && t.Cover >= 0.9 && area > 0; j++)
            {
                var s = items[j];
                if (s.Text is not { } other || s.Cover < 0.9 || other == text && Near(s.Box, t.Box)) continue;
                var both = Rect.Intersect(t.Box, s.Box);
                double least = Math.Min(t.Em, s.Em);
                if (both.IsEmpty || both.Width < 0.3 * least || both.Height < 0.2 * least || both.Width * both.Height < 0.05 * Math.Min(area, s.Box.Width * s.Box.Height)) continue;
                static double Share(Item of, Rect inside) => of.Samples is { Length: > 0 } points ? points.Count(inside.Contains) / (double)points.Length : 1;
                if (Share(t, s.Box) < 0.03 || Share(s, t.Box) < 0.03) continue;   // turned words: their boxes meet, their letters do not
                if (items.Skip(i + 1).Take(j - i - 1).Any(x => x.Text is null && x.Fill && x.Cover >= 0.6 && x.Box.Contains(both))) continue;
                found.Add(("overlap", text, $"\"{Short(text)}\" and \"{Short(other)}\" lie over each other: move one, or make it shorter."));
                break;
            }

            // Letters filled with a picture: how much of them is too near to what is behind them.
            if (!covered && t.Filled is { } seen && t.Samples is { Length: > 0 } places && t.Cover >= 0.95 && Behind(pixels, w, h, t.Box, t.Em * 0.3) is { } round)
            {
                var back = RightBehind(items, i, places, round) ?? round;
                double need = em >= 32 ? 3 : LeastContrast, faint = places.Count(p => seen(p) is { } ink && Contrast(ink, back) < need) / (double)places.Length;
                if (faint > 0.25)
                    found.Add(("contrast", text, string.Create(CultureInfo.InvariantCulture,
                        $"\"{Short(text)}\": {faint * 100:0} % of the picture in its letters is as {(PictureInk.Light(back.R, back.G, back.B) < 0.2 ? "dark" : "light")} as what is behind them. Leave \"readable\" on, show another part of the picture (\"x\", \"y\", \"zoom\"), or give the text \"style\": \"outline\".")));
            }

            // Contrast: each colour of the text (the faintest of them) against what is right behind its letters, or the
            // colour of the band round it (text already found covered is not judged again on what covers it).
            if (!covered && t.Inks.Length > 0 && t.Cover >= 0.95 && Behind(pixels, w, h, t.Box, t.Em * 0.3) is { } band)
            {
                var parts = t.Parts.Length > 0 ? t.Parts : t.Inks.Select(ink => (ink, t.Samples ?? Array.Empty<Point>())).ToArray();
                double ratio = parts.Min(part =>
                {
                    var (ink, samples) = part;
                    var back = RightBehind(items, i, samples, band) ?? band;
                    double a = ink.A / 255.0 * t.Cover;
                    return Contrast(Color.FromRgb((byte)(ink.R * a + back.R * (1 - a)), (byte)(ink.G * a + back.G * (1 - a)), (byte)(ink.B * a + back.B * (1 - a))), back);
                });
                double need = em >= 32 ? 3 : LeastContrast;
                if (ratio < need)
                    found.Add(("contrast", text, string.Create(CultureInfo.InvariantCulture,
                        $"\"{Short(text)}\" has a contrast of {Math.Floor(ratio * 10) / 10:0.0} : 1 with what is behind it (at least {need:0.0} : 1 reads for everyone).")));
            }
        }
        return (found, texts);
    }

    private static List<Item> Walked(DrawingGroup drawing)
    {
        var items = new List<Item>();
        Walk(drawing, Matrix.Identity, 1, null, items);
        return items;
    }

    /// <summary>
    /// Pieces of text drawn one after another on one line at one size (code is drawn a word at a time, in its colours)
    /// joined into the line they make, with every colour used in it.
    /// </summary>
    private static List<Item> Lines(List<Item> items)
    {
        var joined = new List<Item>();
        foreach (var it in items)
        {
            if (it.Text is { } words && joined.Count > 0 && joined[^1] is { Text: { } before } last
                && Math.Abs(last.Em - it.Em) < 0.5 && Math.Abs(last.Box.Top - it.Box.Top) < it.Em * 0.3
                && it.Box.Left - last.Box.Right is var gap && gap > -it.Em * 0.3 && gap < it.Em * 0.75 && Math.Abs(last.Cover - it.Cover) < 0.1)
            {
                var box = Rect.Union(last.Box, it.Box);
                joined[^1] = last with
                {
                    Box = box, Text = before + (gap > it.Em * 0.3 ? " " : "") + words, Inks = last.Inks.Union(it.Inks).ToArray(),
                    Samples = last.Samples is { } a && it.Samples is { } b ? a.Concat(b).ToArray() : null,
                    Parts = last.Parts.Concat(it.Parts).ToArray(),
                    Filled = last.Filled is { } one && it.Filled is { } other ? p => it.Box.Contains(p) ? other(p) : one(p) : last.Filled ?? it.Filled,
                };
                continue;
            }
            joined.Add(it);
        }
        return joined;
    }

    /// <summary>
    /// The moments to draw: in each scene once the transition is over, its middle and its end; a second into every key
    /// term; a second and a half into every countdown; the middle of every overlay.
    /// </summary>
    private static IEnumerable<(int Scene, double Time)> Moments(CompositionTimeline t)
    {
        var c = t.Composition;
        var list = new List<(int, double)>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            double start = t.Starts[i], length = t.Lengths[i];
            foreach (double local in new[] { Math.Min(length / 2, t.TransitionLength(i) + 0.2), length / 2, Math.Max(0, length - 0.15) })
                list.Add((i, start + local));
            foreach (var mark in t.Countdowns(i)) list.Add((i, start + Math.Clamp(mark.Start + 1.5, 0, Math.Max(0, length - 0.15))));
            // The middle of each code close-up, where the marked lines are largest.
            foreach (var f in t.Lesson(i)?.Focus ?? Array.Empty<FocusSpan>())
                if (f.Zoom && f.Start < length)
                    list.Add((i, start + t.SeenTime(i, Math.Clamp((f.Start + Math.Min(f.End, length)) / 2, 0, Math.Max(0, length - 0.15)))));
            foreach (var o in c.Scenes[i].Overlays)
            {
                double from = t.SeenTime(i, o.Start), to = o.End is { } end ? t.SeenTime(i, end) : length;
                if (to > from) list.Add((i, start + Math.Clamp((from + to) / 2, 0, Math.Max(0, length - 0.15))));
            }
        }
        foreach (var (_, at) in t.TermTimes())
            if (at is { } when && when + 1 < t.Duration)
            {
                int scene = 0;
                while (scene + 1 < t.Starts.Count && t.Starts[scene + 1] <= when + 1) scene++;
                list.Add((scene, when + 1));
            }
        return list.OrderBy(x => x.Item2);
    }

    private static void Walk(Drawing d, Matrix toFrame, double opacity, Rect? clip, List<Item> found)
    {
        switch (d)
        {
            case DrawingGroup g:
                double seen = opacity * g.Opacity;
                if (seen < 0.05) return;
                var m = g.Transform is { } t ? t.Value * toFrame : toFrame;
                if (g.ClipGeometry is { } edge)
                {
                    var cut = edge.Bounds;
                    cut.Transform(m);
                    clip = clip is { } outer ? Rect.Intersect(outer, cut) : cut;
                    if (clip.Value.IsEmpty) return;
                }
                foreach (var child in g.Children) Walk(child, m, seen, clip, found);
                break;
            case GlyphRunDrawing text when text.GlyphRun is { } run:
            {
                var box = text.Bounds;
                if (box.IsEmpty) return;
                box.Transform(toFrame);
                if (clip is { } within) box.Intersect(within);
                if (box.IsEmpty) return;
                string words = CompositionRenderer.WordsOf(run);
                if (words.Length == 0) return;
                var ink = (text.ForegroundBrush as SolidColorBrush)?.Color;
                double scale = Math.Sqrt(Math.Abs(toFrame.M11 * toFrame.M22 - toFrame.M12 * toFrame.M21));
                // The colour's own alpha is part of the ink; the cover is how much the group and brush let through.
                // Points over the letters: a grid over the run's own box, placed in the frame, inside what is seen of it.
                var own = text.Bounds;
                var seenBox = box;
                var samples = new List<Point>();
                for (int sx = 0; sx < 8; sx++)
                    for (int sy = 0; sy < 3; sy++)
                    {
                        var p = toFrame.Transform(new Point(own.X + own.Width * (sx + 0.5) / 8, own.Y + own.Height * (sy + 0.5) / 3));
                        if (seenBox.Contains(p)) samples.Add(p);
                    }
                var points = samples.ToArray();
                found.Add(new Item(box, words, run.FontRenderingEmSize * scale, ink is { } solid ? new[] { solid } : Array.Empty<Color>(),
                    opacity * (text.ForegroundBrush?.Opacity ?? 1), true)
                {
                    Samples = points, Filled = CompositionRenderer.PictureOfInk(text.ForegroundBrush, toFrame),
                    Parts = ink is { } one ? new[] { (one, points) } : Array.Empty<(Color, Point[])>(),
                });
                break;
            }
            case GeometryDrawing shape when shape.Brush is { } brush && shape.Geometry is { } geometry:
            {
                var box = geometry.Bounds;
                if (box.IsEmpty) return;
                box.Transform(toFrame);
                if (clip is { } within) box.Intersect(within);
                if (box.IsEmpty) return;
                double alpha = brush switch
                {
                    SolidColorBrush solid => solid.Color.A / 255.0,
                    GradientBrush gradient => gradient.GradientStops.Count == 0 ? 0 : gradient.GradientStops.Min(s => s.Color.A) / 255.0,
                    _ => 1,
                };
                found.Add(new Item(box, null, 0, Array.Empty<Color>(), opacity * alpha * brush.Opacity, true)
                {
                    Shape = geometry, ShapeToFrame = toFrame, Paint = (brush as SolidColorBrush)?.Color,
                });
                break;
            }
            case ImageDrawing picture:
            {
                var box = picture.Rect;
                box.Transform(toFrame);
                if (clip is { } within) box.Intersect(within);
                if (!box.IsEmpty) found.Add(new Item(box, null, 0, Array.Empty<Color>(), opacity, true) { Hides = CompositionRenderer.HidesOf(picture, toFrame) });
                break;
            }
        }
    }

    /// <summary>What a covering item is, by its own words or the first words drawn on it.</summary>
    private static string What(List<Item> items, int j)
    {
        if (items[j].Text is { } own) return "\"" + Short(own) + "\"";
        var box = items[j].Box;
        for (int k = j + 1; k < items.Count; k++)
            if (items[k].Text is { } words && box.Contains(new Point(items[k].Box.X + items[k].Box.Width / 2, items[k].Box.Y + items[k].Box.Height / 2)))
                return words.All(char.IsDigit) ? "a countdown" : "the label \"" + Short(words) + "\"";
        return "a shape or picture";
    }

    /// <summary>
    /// The colour most of the band round a box is (<paramref name="band"/> wide), from the drawn frame (Pbgra32): what
    /// the text sits on, without the text's own letters. Null when the band is off the frame.
    /// </summary>
    private static Color? Behind(byte[] pixels, int w, int h, Rect box, double band)
    {
        var outer = box;
        outer.Inflate(Math.Max(3, band), Math.Max(3, band));
        int x0 = Math.Max(0, (int)outer.Left), y0 = Math.Max(0, (int)outer.Top), x1 = Math.Min(w - 1, (int)outer.Right), y1 = Math.Min(h - 1, (int)outer.Bottom);
        if (x1 <= x0 || y1 <= y0 || pixels.Length < w * h * 4) return null;
        var counts = new Dictionary<int, (int N, long R, long G, long B)>();
        int stepX = Math.Max(1, (x1 - x0) / 48), stepY = Math.Max(1, (y1 - y0) / 16);
        for (int y = y0; y <= y1; y += stepY)
            for (int x = x0; x <= x1; x += stepX)
            {
                if (x > box.Left && x < box.Right && y > box.Top && y < box.Bottom) continue;
                int k = (y * w + x) * 4;
                byte b = pixels[k], g = pixels[k + 1], r = pixels[k + 2];
                int key = (r >> 3) << 10 | (g >> 3) << 5 | b >> 3;
                var v = counts.GetValueOrDefault(key);
                counts[key] = (v.N + 1, v.R + r, v.G + g, v.B + b);
            }
        if (counts.Count == 0) return null;
        var most = counts.Values.MaxBy(v => v.N);
        return Color.FromRgb((byte)(most.R / most.N), (byte)(most.G / most.N), (byte)(most.B / most.N));
    }

    /// <summary>The contrast ratio of two colours, as the web's accessibility rules work it out (1 to 21).</summary>
    internal static double Contrast(Color a, Color b)
    {
        static double Lum(Color c)
        {
            static double Lin(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        }
        double la = Lum(a), lb = Lum(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>The size most of the letters are: the middle size, counted by letters.</summary>
    private static double Middle(List<(double Em, int Letters)> list)
    {
        var sorted = list.OrderBy(x => x.Em).ToList();
        long total = sorted.Sum(x => (long)x.Letters), half = (total + 1) / 2, run = 0;
        foreach (var (em, letters) in sorted)
            if ((run += letters) >= half) return em;
        return sorted.Count == 0 ? double.MaxValue : sorted[^1].Em;
    }

    private static bool Near(Rect a, Rect b) => Math.Abs(a.X - b.X) < 4 && Math.Abs(a.Y - b.Y) < 4;

    private static string Short(string text) => text.Length > 40 ? text[..37] + "…" : text;
}

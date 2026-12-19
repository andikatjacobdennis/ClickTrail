using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Scenes that ask the viewer to take part: a question with choices whose answer is marked after a time to think, a
/// gap in code that is filled in after the viewer has guessed, and a bug to spot before it is fixed.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>The colour that marks a right answer: green, always with a ✓ and the other choices dimmed as well.</summary>
    private Color Right => ((SolidColorBrush)CardText).Color.R > 0x80 ? Color.FromRgb(0x4A, 0xDE, 0x80) : Color.FromRgb(0x15, 0x80, 0x3D);

    /// <summary>The thinking time's ring is drawn in the bottom-right corner when the question has a countdown: the choices keep clear of it.</summary>
    private void DrawQuiz(DrawingContext dc, int index, Scene s, double local)
    {
        var choices = s.Choices!;
        int answer = Math.Clamp((s.Answer ?? 1) - 1, 0, choices.Count - 1);
        double reveal = _timeline.RevealAt(index) ?? double.PositiveInfinity;
        double shown = _poster ? 0 : Math.Clamp((local - reveal) / 0.45, 0, 1);
        double appear = _poster ? 1 : VideoPlan.Ease(Math.Clamp(local / 0.6, 0, 1));
        bool ring = s.Countdown is > 0;
        double left = _width * 0.07, right = Math.Min(_width * 0.93, SafeRight - 40 * U) - (ring ? 300 * U : 0);
        double width = right - left;
        var ink = CardText;
        var accent = new SolidColorBrush(Accent);
        var eyebrow = Text((s.Subtitle is { Length: > 0 } sub ? sub : "Question").ToUpperInvariant(), 26 * U, AccentOn(4.5), Bold, width, 1);
        var question = Text(TitleMarks.Plain(s.Title ?? "").Length > 0 ? TitleMarks.Plain(s.Title!) : " ", 54 * U, ink, Bold, width, 3);

        // Short choices go two to a row; long ones one to a row, so every choice keeps a large size.
        bool two = choices.Count >= 4 && choices.All(x => x.Length <= 32);
        double gap = 18 * U, badge = 46 * U, pad = 22 * U;
        double cellW = two ? (width - gap) / 2 : width;
        var texts = choices.Select(x => Text(x, 34 * U, ink, SemiBold, cellW - badge - pad * 3, 2)).ToList();
        int rows = two ? (choices.Count + 1) / 2 : choices.Count;
        var rowH = Enumerable.Range(0, rows).Select(r => (two ? Enumerable.Range(r * 2, Math.Min(2, choices.Count - r * 2)) : new[] { r })
            .Max(k => Math.Max(texts[k].Height, badge) + pad * 1.4)).ToList();
        var note = s.AnswerNote is { Length: > 0 } words ? Text(words, 30 * U, AccentOn(4.5), SemiBold, width, 2) : null;
        double total = eyebrow.Height + 14 * U + question.Height + 40 * U + rowH.Sum() + gap * (rows - 1) + (note is null ? 0 : 30 * U + note.Height);
        double top = SafeTop + 70 * U, bottom = SafeBottom - (C.Canvas.Captions ? 150 * U : 80 * U);
        double y = Math.Max(top, top + (bottom - top - total) / 2);

        dc.PushOpacity(appear);
        dc.PushTransform(new TranslateTransform(0, (1 - appear) * 20 * U));
        dc.DrawRoundedRectangle(accent, null, new Rect(left, y + 4 * U, 6 * U, eyebrow.Height - 8 * U), 3 * U, 3 * U);
        dc.DrawText(eyebrow, new Point(left + 20 * U, y));
        y += eyebrow.Height + 14 * U;
        dc.DrawText(question, new Point(left, y));
        y += question.Height + 40 * U;
        dc.Pop();
        dc.Pop();

        var inkColour = ((SolidColorBrush)ink).Color;
        var good = Right;
        for (int k = 0; k < choices.Count; k++)
        {
            int row = two ? k / 2 : k, col = two ? k % 2 : 0;
            double cy = y + rowH.Take(row).Sum() + gap * row;
            var cell = new Rect(left + col * (cellW + gap), cy, cellW, rowH[row]);
            // One after another, in from the left, once the question is up.
            double a = _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - 0.5 - 0.22 * k) / 0.4, 0, 1));
            if (a <= 0) continue;
            bool isRight = k == answer;
            double fade = isRight ? 1 : 1 - 0.5 * shown;   // dimmed, still readable: the viewer looks for the one they chose
            double pop = isRight && shown > 0 && shown < 1 ? 1 + 0.035 * Math.Sin(shown * Math.PI) : 1;
            dc.PushOpacity(a * fade);
            dc.PushTransform(new TranslateTransform((1 - a) * -30 * U, 0));
            dc.PushTransform(new ScaleTransform(pop, pop, cell.X + cell.Width / 2, cell.Y + cell.Height / 2));
            var fill = Color.FromArgb((byte)(isRight ? 0x14 + 0x1C * shown : 0x14), isRight && shown > 0 ? good.R : inkColour.R, isRight && shown > 0 ? good.G : inkColour.G, isRight && shown > 0 ? good.B : inkColour.B);
            var edge = isRight && shown > 0
                ? new Pen(new SolidColorBrush(good), (2 + 2 * shown) * U)
                : new Pen(new SolidColorBrush(Color.FromArgb(0x40, inkColour.R, inkColour.G, inkColour.B)), 2 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(fill), edge, cell, 14 * U, 14 * U);
            // The badge: the letter, then ✓ on the right answer and ✗ on the others.
            var centre = new Point(cell.X + pad + badge / 2, cell.Y + cell.Height / 2);
            var badgeColour = shown > 0.5 ? (isRight ? good : Color.FromArgb(0x90, inkColour.R, inkColour.G, inkColour.B)) : Accent;
            dc.DrawEllipse(new SolidColorBrush(badgeColour), null, centre, badge / 2, badge / 2);
            string mark = shown > 0.5 ? (isRight ? "✓" : "✗") : ((char)('A' + k)).ToString();
            var letter = Text(mark, 24 * U, ContrastOn(badgeColour), Bold, badge, 1);
            dc.DrawText(letter, new Point(centre.X - letter.Width / 2, centre.Y - letter.Height / 2));
            dc.DrawText(texts[k], new Point(cell.X + pad * 2 + badge, cell.Y + (cell.Height - texts[k].Height) / 2));
            dc.Pop();
            dc.Pop();
            dc.Pop();
        }
        if (note is not null && shown > 0)
        {
            double n = _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - reveal - 0.4) / 0.5, 0, 1));
            dc.PushOpacity(n);
            dc.DrawText(note, new Point(left, y + rowH.Sum() + gap * (rows - 1) + 30 * U + (1 - n) * 12 * U));
            dc.Pop();
        }
    }

    /// <summary>
    /// A gap in a code line: a box where the hidden text goes, "?" in it while the viewer thinks, then the text typed
    /// in and kept marked. <paramref name="x"/> is where the line's text starts.
    /// </summary>
    private void DrawGap(DrawingContext dc, int index, Scene s, string line, double x, double y, double size, double local, bool plain)
    {
        if (s.Gap is not { } gap || gap.Text.Length == 0) return;
        int at = line.IndexOf(gap.Text, StringComparison.Ordinal);
        if (at < 0) return;
        double before = Text(line[..at].Length == 0 ? " " : line[..at], size, Brushes.White, Code, 100000, 1).WidthIncludingTrailingWhitespace * (at == 0 ? 0 : 1);
        double width = Text(gap.Text, size, Brushes.White, Code, 100000, 1).WidthIncludingTrailingWhitespace;
        double reveal = _timeline.RevealAt(index) ?? double.PositiveInfinity;
        // Just round the hidden letters: the code's own characters either side stay clear of it.
        var box = new Rect(x + before + size * 0.02, y - size * 0.1, Math.Max(size * 0.6, width - size * 0.06), size * 1.32);
        var mark = plain ? Accent : Amber;
        double into = _poster ? -1 : local - reveal;
        if (into < 0)
        {
            var dash = new Pen(new SolidColorBrush(mark), Math.Max(1.5, size * 0.07)) { DashStyle = new DashStyle(new[] { 2.5, 1.5 }, 0) };
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x22, mark.R, mark.G, mark.B)), dash, box, size * 0.2, size * 0.2);
            var q = Text("?", size, new SolidColorBrush(mark), Bold, size * 2, 1);
            dc.DrawText(q, new Point(box.X + (box.Width - q.Width) / 2, y));
            return;
        }
        // Typed in at a steady pace, then kept in a tinted box so the eye finds it.
        int typed = Math.Clamp((int)Math.Floor(into / 0.06) + 1, 0, gap.Text.Length);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x38, mark.R, mark.G, mark.B)), new Pen(new SolidColorBrush(mark), Math.Max(1.5, size * 0.07)), box, size * 0.2, size * 0.2);
        var answer = Text(gap.Text[..typed], size, new SolidColorBrush(plain ? Color.FromRgb(0x11, 0x11, 0x11) : Colors.White), Code, 100000, 1);
        dc.DrawText(answer, new Point(x + before, y));
    }

    private readonly Dictionary<int, Scene> _wrongWays = new();

    /// <summary>
    /// The two halves of a wrong-and-right scene (the right way on the right), and the lines both windows are sized
    /// for: the longer of each pair, so the two share one text size and one height.
    /// </summary>
    private (Rect Right, Rect Wrong, string[] Fit) WrongAndRight(int index, Scene s)
    {
        if (_wrongAreas.TryGetValue(index, out var known)) return known;
        var area = LessonArea(index);
        var wrong = CompositionTimeline.CodeLines(WrongWay(index, s));
        var right = CompositionTimeline.CodeLines(s);
        var fit = Enumerable.Range(0, Math.Max(wrong.Length, right.Length))
            .Select(i => (i < wrong.Length ? wrong[i] : "").Length >= (i < right.Length ? right[i] : "").Length ? (i < wrong.Length ? wrong[i] : "") : right[i])
            .ToArray();
        // Side by side, or one above the other: whichever gives the larger text. Each window keeps room above it for its tag.
        double gap = 36 * U, tagRoom = 56 * U;
        double half = (area.Width - gap) / 2;
        var leftHalf = new Rect(area.X, area.Y + tagRoom, half, Math.Max(1, area.Height - tagRoom));
        double tall = Math.Max(1, (area.Height - gap - tagRoom * 2) / 2);
        var upper = new Rect(area.X, area.Y + tagRoom, area.Width, tall);
        double sideSize = CodeWindowFor(s, fit, leftHalf).Size, stackSize = CodeWindowFor(s, fit, upper).Size;
        (Rect, Rect, string[]) found;
        if (stackSize > sideSize * 1.15)
        {
            // One above the other, the pair kept together in the middle of the space.
            double panel = CodeWindowFor(s, fit, upper).Panel.Height;
            double total = tagRoom * 2 + panel * 2 + gap * 1.5;
            double y = area.Y + Math.Max(0, (area.Height - total) / 2);
            var top = new Rect(area.X, y + tagRoom, area.Width, panel);
            found = (new Rect(area.X, top.Bottom + gap * 1.5 + tagRoom, area.Width, panel), top, fit);
        }
        else found = (new Rect(area.X + half + gap, leftHalf.Y, half, leftHalf.Height), leftHalf, fit);
        _wrongAreas[index] = found;
        return found;
    }

    private readonly Dictionary<int, (Rect Right, Rect Wrong, string[] Fit)> _wrongAreas = new();

    /// <summary>The wrong way as a scene of its own, drawn in the left window: its code shown whole, nothing marked.</summary>
    private Scene WrongWay(int index, Scene s)
    {
        if (_wrongWays.TryGetValue(index, out var known)) return known;
        var copy = new Scene
        {
            Kind = SceneKind.Code, Title = s.Title, Language = s.Language, Code = s.Wrong, FirstLineNumber = s.FirstLineNumber,
        };
        _wrongWays[index] = copy;
        return copy;
    }

    /// <summary>The wrong way on the left, marked ✗, then the right way on the right, marked ✓, a moment later.</summary>
    private void DrawWrongAndRight(DrawingContext dc, int index, Scene s, double local)
    {
        var (rightArea, wrongArea, fit) = WrongAndRight(index, s);
        var wrongPanel = DrawCode(dc, index, WrongWay(index, s), local, wrongArea, fit, whole: true);
        DrawSideTag(dc, wrongPanel, "✗ Avoid this", Removed, 1);
        double a = _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - 0.8) / 0.5, 0, 1));
        if (a <= 0) return;
        dc.PushOpacity(a);
        dc.PushTransform(new TranslateTransform((1 - a) * 30 * U, 0));
        var rightPanel = DrawCode(dc, index, s, local, rightArea, fit);
        DrawSideTag(dc, rightPanel, "✓ Do this", Right, 1);
        dc.Pop();
        dc.Pop();
    }

    /// <summary>A tag in a colour (always with its sign) just above a code window's left edge.</summary>
    private void DrawSideTag(DrawingContext dc, Rect panel, string words, Color colour, double appear)
    {
        var t = Text(words, 26 * U, ContrastOn(colour), Bold, 600 * U, 1);
        var tag = new Rect(panel.X, panel.Y - t.Height - 26 * U, t.Width + 32 * U, t.Height + 14 * U);
        if (tag.Y < SafeTop + 8 * U) tag.Y = panel.Y + 8 * U;
        dc.PushOpacity(appear);
        dc.DrawRoundedRectangle(new SolidColorBrush(colour), null, tag, tag.Height / 2, tag.Height / 2);
        dc.DrawText(t, new Point(tag.X + 16 * U, tag.Y + 7 * U));
        dc.Pop();
    }

    /// <summary>
    /// Pause and try: a pause mark, "Pause and try", the task in large letters and its hints, with a bar along the
    /// bottom that runs down over the scene, so the viewer knows how long the video waits.
    /// </summary>
    private void DrawPauseAndTry(DrawingContext dc, int index, Scene s, double local)
    {
        double appear = _poster ? 1 : VideoPlan.Ease(Math.Clamp(local / 0.6, 0, 1));
        double left = _width * 0.08, width = _width * 0.84;
        var ink = CardText;
        var accent = new SolidColorBrush(Accent);
        var eyebrow = Text((s.Subtitle is { Length: > 0 } sub ? sub : "Pause and try").ToUpperInvariant(), 30 * U, AccentOn(4.5), Bold, width, 1);
        var task = Text(TitleMarks.Plain(s.Title ?? "") is { Length: > 0 } words ? words : " ", 58 * U, ink, Bold, width - 150 * U, 3);
        var hints = s.Points.Select(p => Text("• " + p.Text, 32 * U, ink, Regular, width - 150 * U, 2)).ToList();
        double mark = 96 * U, gap = 22 * U;
        double total = Math.Max(mark, eyebrow.Height + 16 * U + task.Height) + (hints.Count > 0 ? 34 * U + hints.Sum(h => h.Height + 12 * U) : 0);
        double top = SafeTop + 80 * U, bottom = SafeBottom - (C.Canvas.Captions ? 170 : 110) * U;
        double y = Math.Max(top, top + (bottom - top - total) / 2);

        dc.PushOpacity(appear);
        dc.PushTransform(new TranslateTransform(0, (1 - appear) * 20 * U));
        // The pause mark: two bars on an accent disc, pulsing once as it lands.
        double pulse = _poster ? 1 : 1 + 0.08 * Math.Sin(Math.Clamp((local - 0.3) / 0.5, 0, 1) * Math.PI);
        var centre = new Point(left + mark / 2, y + mark / 2);
        dc.DrawEllipse(accent, null, centre, mark / 2 * pulse, mark / 2 * pulse);
        var bars = ContrastOn(Accent);
        double bw = mark * 0.13, bh = mark * 0.42;
        dc.DrawRoundedRectangle(bars, null, new Rect(centre.X - bw * 1.6, centre.Y - bh / 2, bw, bh), bw / 3, bw / 3);
        dc.DrawRoundedRectangle(bars, null, new Rect(centre.X + bw * 0.6, centre.Y - bh / 2, bw, bh), bw / 3, bw / 3);
        double x = left + mark + 34 * U;
        dc.DrawText(eyebrow, new Point(x, y));
        dc.DrawText(task, new Point(x, y + eyebrow.Height + 16 * U));
        y += Math.Max(mark, eyebrow.Height + 16 * U + task.Height) + 34 * U;
        dc.Pop();
        dc.Pop();
        for (int k = 0; k < hints.Count; k++)
        {
            double a = _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - _timeline.PointStart(index, k)) / 0.45, 0, 1));
            if (a > 0)
            {
                dc.PushOpacity(a);
                dc.DrawText(hints[k], new Point(x + (1 - a) * 24 * U, y));
                dc.Pop();
            }
            y += hints[k].Height + 12 * U;
        }
        if (_poster) return;
        // The time left: a bar along the bottom that empties over the scene, with the seconds left beside it.
        double length = _timeline.Lengths[index];
        double left2 = Math.Clamp(1 - local / Math.Max(0.1, length - 0.4), 0, 1);
        var track = new Rect(left, bottom + 40 * U, width, 10 * U);
        var inkColour = ((SolidColorBrush)ink).Color;
        dc.PushOpacity(appear);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x30, inkColour.R, inkColour.G, inkColour.B)), null, track, 5 * U, 5 * U);
        dc.DrawRoundedRectangle(accent, null, new Rect(track.X, track.Y, track.Width * left2, track.Height), 5 * U, 5 * U);
        var seconds = Text(Math.Ceiling(left2 * Math.Max(0.1, length - 0.4)).ToString(CultureInfo.InvariantCulture) + " s", 26 * U, ink, SemiBold, 200 * U, 1);
        dc.DrawText(seconds, new Point(track.Right - seconds.Width, track.Y - seconds.Height - 8 * U));
        dc.Pop();
    }

    /// <summary>A viewer's question: who asked, by a round badge with their first letter, and the question in a speech bubble that pops in.</summary>
    private void DrawViewerQuestion(DrawingContext dc, Scene s, double local)
    {
        string name = s.Asked is { Length: > 0 } n ? n.Trim() : "";
        double appear = _poster ? 1 : VideoPlan.Ease(Math.Clamp(local / 0.5, 0, 1));
        double pop = _poster ? 1 : Math.Clamp((local - 0.35) / 0.45, 0, 1);
        double grow = pop < 1 ? 0.92 + 0.08 * (1 + 2.2 * Math.Pow(pop - 1, 3) + 1.2 * Math.Pow(pop - 1, 2)) : 1;   // a little overshoot
        var ink = CardText;
        var inkColour = ((SolidColorBrush)ink).Color;
        double left = _width * 0.1, width = _width * 0.8;
        var eyebrow = Text((s.Subtitle is { Length: > 0 } sub ? sub : "Your questions").ToUpperInvariant(), 28 * U, AccentOn(4.5), Bold, width, 1);
        var who = Text(name.Length > 0 ? name + " asked" : "A viewer asked", 30 * U, ink, SemiBold, width, 1);
        var question = Text(TitleMarks.Plain(s.Title ?? ""), 50 * U, ink, SemiBold, width - 120 * U, 5);
        double badge = 64 * U, pad = 44 * U;
        double bubbleH = question.Height + pad * 2;
        double total = eyebrow.Height + 26 * U + bubbleH + 30 * U + badge;
        double top = SafeTop + 70 * U, bottom = SafeBottom - (C.Canvas.Captions ? 160 : 90) * U;
        double y = Math.Max(top, top + (bottom - top - total) / 2);

        dc.PushOpacity(appear);
        dc.DrawRoundedRectangle(new SolidColorBrush(Accent), null, new Rect(left, y + 4 * U, 6 * U, eyebrow.Height - 8 * U), 3 * U, 3 * U);
        dc.DrawText(eyebrow, new Point(left + 20 * U, y));
        y += eyebrow.Height + 26 * U;
        dc.Pop();
        var bubble = new Rect(left, y, Math.Min(width, question.Width + pad * 2), bubbleH);
        if (pop > 0)
        {
            dc.PushOpacity(Math.Min(1, pop * 1.6));
            dc.PushTransform(new ScaleTransform(grow, grow, bubble.X + 60 * U, bubble.Bottom));
            var fill = new SolidColorBrush(Color.FromArgb(0x1C, inkColour.R, inkColour.G, inkColour.B));
            var edge = new Pen(new SolidColorBrush(Color.FromArgb(0x55, inkColour.R, inkColour.G, inkColour.B)), 2 * U);
            // The bubble and its tail, pointing down at who asked.
            var shape = new PathGeometry();
            var outline = new PathFigure { StartPoint = new Point(bubble.X + 70 * U, bubble.Bottom), IsClosed = true };
            outline.Segments.Add(new LineSegment(new Point(bubble.X + 40 * U, bubble.Bottom + 30 * U), true));
            outline.Segments.Add(new LineSegment(new Point(bubble.X + 104 * U, bubble.Bottom), true));
            shape.Figures.Add(outline);
            var whole = new CombinedGeometry(GeometryCombineMode.Union, new RectangleGeometry(bubble, 26 * U, 26 * U), shape);
            dc.DrawGeometry(fill, edge, whole);
            dc.DrawText(question, new Point(bubble.X + pad, bubble.Y + pad));
            dc.Pop();
            dc.Pop();
        }
        y = bubble.Bottom + 30 * U + 10 * U;
        dc.PushOpacity(appear);
        var centre = new Point(left + 20 * U + badge / 2, y + badge / 2);
        dc.DrawEllipse(new SolidColorBrush(Accent), null, centre, badge / 2, badge / 2);
        var letter = Text(name.Length > 0 ? char.ToUpper(name[0], CultureInfo.CurrentCulture).ToString() : "?", 30 * U, ContrastOn(Accent), Bold, badge, 1);
        dc.DrawText(letter, new Point(centre.X - letter.Width / 2, centre.Y - letter.Height / 2));
        dc.DrawText(who, new Point(centre.X + badge / 2 + 18 * U, centre.Y - who.Height / 2));
        dc.Pop();
    }

    private int? _opening;

    /// <summary>The video's opening card: its intro, or its first scene when that is a card; -1 when there is none.</summary>
    private int OpeningCard => _opening ??= C.Scenes.FindIndex(s => s.Role == "intro") is var intro and >= 0 ? intro
        : C.Scenes.Count > 0 && C.Scenes[0].Kind == SceneKind.Card ? 0 : -1;

    /// <summary>The video's length for the opening card: "45 s" under a minute, otherwise whole minutes.</summary>
    internal static string LengthText(double seconds) => seconds < 59.5
        ? Math.Max(1, Math.Round(seconds)).ToString(CultureInfo.InvariantCulture) + " s"
        : Math.Round(seconds / 60).ToString(CultureInfo.InvariantCulture) + " min";

    /// <summary>
    /// The level and the length on the opening card, as tags under the title, and what to know first under them.
    /// Shown when the video gives a "level" or "needs".
    /// </summary>
    private void DrawOpeningFacts(DrawingContext dc, Scene s, double local)
    {
        if (_poster || C.Level is not { Length: > 0 } && C.Needs is not { Count: > 0 }) return;
        double a = VideoPlan.Ease(Math.Clamp((local - 0.7) / 0.5, 0, 1));
        if (a <= 0) return;
        var tags = new List<string>();
        if (C.Level is { Length: > 0 } level) tags.Add(level.Trim());
        tags.Add(LengthText(_timeline.Duration));
        var ink = CardText;
        var inkColour = ((SolidColorBrush)ink).Color;
        var texts = tags.Select((x, k) => Text(x, 26 * U, k == 0 && C.Level is { Length: > 0 } ? ContrastOn(Accent) : ink, SemiBold, 500 * U, 1)).ToList();
        double padX = 18 * U, padY = 8 * U, gap = 14 * U;
        double rowWidth = texts.Sum(x => x.Width + padX * 2) + gap * (texts.Count - 1);
        double tagHeight = texts.Max(x => x.Height) + padY * 2;
        var needs = C.Needs is { Count: > 0 } list ? Text("Before this: " + string.Join(", ", list.Select(x => x.Trim())), 26 * U, ink, Regular, _width * 0.8, 2) : null;
        double height = tagHeight + (needs is null ? 0 : 14 * U + needs.Height);
        bool centred = (s.Layout ?? C.Canvas.CardLayout) == CardLayout.Centered && s.Points.Count == 0;
        double x = centred ? (_width - rowWidth) / 2 : _width * (s.Points.Count > 0 || (s.Layout ?? C.Canvas.CardLayout) == CardLayout.Picture ? 0.07 : 0.08);
        double y = SafeBottom - (C.Canvas.Captions ? 170 : 90) * U - height + (1 - a) * 12 * U;
        dc.PushOpacity(a);
        for (int k = 0; k < texts.Count; k++)
        {
            var box = new Rect(x, y, texts[k].Width + padX * 2, tagHeight);
            bool filled = k == 0 && C.Level is { Length: > 0 };
            dc.DrawRoundedRectangle(filled ? new SolidColorBrush(Accent) : null,
                filled ? null : new Pen(new SolidColorBrush(Color.FromArgb(0x70, inkColour.R, inkColour.G, inkColour.B)), 2 * U),
                box, tagHeight / 2, tagHeight / 2);
            dc.DrawText(texts[k], new Point(box.X + padX, box.Y + padY));
            x = box.Right + gap;
        }
        if (needs is not null)
            dc.DrawText(needs, new Point(centred ? (_width - needs.Width) / 2 : _width * (s.Points.Count > 0 || (s.Layout ?? C.Canvas.CardLayout) == CardLayout.Picture ? 0.07 : 0.08), y + tagHeight + 14 * U));
        dc.Pop();
    }

    /// <summary>A small tag above a code window: "Spot the bug" while the viewer looks, "Fixed" once the change has been made.</summary>
    private void DrawBugTag(DrawingContext dc, int index, Rect panel, double local)
    {
        double change = _timeline.Lesson(index)?.Diff?.ChangeAt ?? double.PositiveInfinity;
        bool fixedNow = !_poster && local >= change + 0.4;
        string words = fixedNow ? "✓ Fixed" : "Spot the bug";
        var colour = fixedNow ? Right : Removed;
        var t = Text(words, 26 * U, ContrastOn(colour), Bold, 600 * U, 1);
        var tag = new Rect(panel.X, panel.Y - t.Height - 26 * U, t.Width + 32 * U, t.Height + 14 * U);
        if (tag.Y < SafeTop + 8 * U) tag.Y = panel.Y + 8 * U;   // no room above: just inside the window
        dc.DrawRoundedRectangle(new SolidColorBrush(colour), null, tag, tag.Height / 2, tag.Height / 2);
        dc.DrawText(t, new Point(tag.X + 16 * U, tag.Y + 7 * U));
    }
}

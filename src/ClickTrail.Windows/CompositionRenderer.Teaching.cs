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

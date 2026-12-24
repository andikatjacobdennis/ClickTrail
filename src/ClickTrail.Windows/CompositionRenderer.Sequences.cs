using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Sequence diagrams: participants across the top (boxes, or stick figures for actors) with dashed lifelines, then each
/// message drawn across in its turn — calls solid with a filled head, replies dashed with an open one, messages to
/// itself as a loop — with bars on the lifelines while a participant is busy, notes, and loop, alt, opt and par frames
/// traced round the messages they hold.
/// </summary>
public sealed partial class CompositionRenderer
{
    private void DrawSequence(DrawingContext dc, int index, Scene s, double local)
    {
        if (s.Diagram?.Text is not { Count: > 0 } lines) return;
        var plan = Sequences.Parse(lines);
        var times = _timeline.Lesson(index)?.Diagram;
        int n = plan.Participants.Count, rowCount = plan.Rows.Count;
        if (n == 0) return;
        var area = LessonArea(index);
        if (s.Title is { Length: > 0 } heading)
        {
            var t = Text(TitleWords(heading), 40 * U, CardText, Bold, _width * 0.8, 1);
            Put(dc, t, new Point((_width - t.Width) / 2, s.Board is null ? 40 * U : UnderFrame));
            // Below the title.
            double below = (s.Board is null ? 40 * U : UnderFrame) + t.Height + 24 * U;
            if (area.Y < below) area = new Rect(area.X, below, area.Width, Math.Max(100 * U, area.Bottom - below));
        }
        bool actors = plan.Participants.Any(p => p.Actor);
        double header = actors ? 150 * U : 64 * U;
        // Rows: a message or a note a whole row, a frame's top or else most of one, a frame's end half of one.
        double Weight(SequenceRow row) => row.Kind switch
        {
            SequenceRowKind.Close => 0.6,
            SequenceRowKind.Open or SequenceRowKind.Else => 0.8,
            SequenceRowKind.Note => 1.15,
            _ when row.From == row.To => 1.4,   // a message to itself goes out and comes back below
            _ => 1,
        };
        double units = plan.Rows.Sum(Weight);
        double rowH = Math.Clamp((area.Height - header - 50 * U) / Math.Max(1, units), 76 * U, 96 * U);
        double needed = header + 50 * U + units * rowH;
        double scale = Math.Min(1, area.Height / needed);
        dc.PushTransform(new ScaleTransform(scale, scale, area.X + area.Width / 2, area.Y));
        double col = area.Width / n;
        double X(int p) => area.X + col * (p + 0.5);
        double lifeTop = area.Y + header;
        var tops = new double[rowCount + 1];
        for (int r = 0; r < rowCount; r++) tops[r + 1] = tops[r] + Weight(plan.Rows[r]) * rowH;
        // A message a little below the middle of its row, so that its words above it stand clear of the row before
        // (a frame's edge, say) and the arrow clear of the row after.
        double Y(int r) => lifeTop + 30 * U + tops[r] + (tops[r + 1] - tops[r]) * (SequencePlan.Event(plan.Rows[r]) && plan.Rows[r].Kind != SequenceRowKind.Note ? 0.6 : 0.5);
        double lifeBottom = lifeTop + 30 * U + tops[rowCount] + 10 * U;
        double RowAt(int r) => times is { } t && r < t.Rows.Count ? t.Rows[r] : 0;
        double PersonAt(int p) => times is { } t && p < t.Nodes.Count ? t.Nodes[p] : 0;
        double Done(double start, double seconds) => _poster ? 1 : Math.Clamp((local - start) / seconds, 0, 1);
        // The last row drawn so far, so that bars grow down with the messages.
        int reached = -1;
        for (int r = 0; r < rowCount; r++) if (_poster || local >= RowAt(r)) reached = r;

        bool light = Luminance(ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B))) > 0.5;
        var lineBrush = new SolidColorBrush(light ? Color.FromRgb(0x33, 0x41, 0x55) : Color.FromRgb(0xCB, 0xD5, 0xE1));
        var lifePen = new Pen(new SolidColorBrush(light ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0x64, 0x74, 0x8B)), 2 * U) { DashStyle = new DashStyle(new[] { 3.0, 3.0 }, 0) };
        var framePen = new SolidColorBrush(light ? Color.FromRgb(0x64, 0x74, 0x8B) : Color.FromRgb(0x94, 0xA3, 0xB8));
        var tabBack = new SolidColorBrush(light ? Color.FromRgb(0xE2, 0xE8, 0xF0) : Color.FromRgb(0x33, 0x41, 0x55));
        var a0 = Accent;
        static byte Tint(byte c) => (byte)(255 + (c - 255) * 0.35);   // a third of the accent on white, solid so that the lifeline does not show through
        var barBack = new SolidColorBrush(light ? Color.FromRgb(Tint(a0.R), Tint(a0.G), Tint(a0.B)) : Color.FromRgb(0x33, 0x41, 0x55));
        // On a light page the accent is darkened for the bars' edges, so that they stand out.
        var barEdge = light ? new SolidColorBrush(Color.FromRgb((byte)(a0.R * 0.7), (byte)(a0.G * 0.7), (byte)(a0.B * 0.7))) : new SolidColorBrush(a0);
        var tagBack = new SolidColorBrush(light ? Color.FromArgb(0xE6, 0xF8, 0xFA, 0xFC) : Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C));
        var accent = new SolidColorBrush(Accent);

        // Frames first, under everything: traced round their rows when they open, their else lines drawn in later.
        foreach (var f in plan.Frames.OrderBy(f => f.Depth))
        {
            double g = Done(RowAt(f.First), 0.7);
            if (g <= 0) continue;
            double inset = 12 * U + f.Depth * 16 * U;
            double frameTop = lifeTop + 30 * U + tops[f.First] + 4 * U, frameBottom = lifeTop + 30 * U + tops[f.Last + 1] - 4 * U;
            var box = new Rect(area.X + inset, frameTop, Math.Max(10, area.Width - 2 * inset), Math.Max(10, frameBottom - frameTop));
            Trace(dc, new RectangleGeometry(box), framePen, 2 * U, g);
            // The kind in a tab with a cut corner, the guard beside it.
            var kind = Text(f.Kind, 22 * U, CardText, Bold, 200 * U, 1);
            double tabW = kind.Width + 28 * U, tabH = kind.Height + 8 * U;
            var tab = new StreamGeometry();
            using (var c = tab.Open())
            {
                c.BeginFigure(box.TopLeft, true, true);
                c.LineTo(new Point(box.X + tabW, box.Y), true, true);
                c.LineTo(new Point(box.X + tabW, box.Y + tabH - 10 * U), true, true);
                c.LineTo(new Point(box.X + tabW - 10 * U, box.Y + tabH), true, true);
                c.LineTo(new Point(box.X, box.Y + tabH), true, true);
            }
            dc.PushOpacity(Math.Clamp(g * 2, 0, 1));
            dc.DrawGeometry(tabBack, new Pen(framePen, 2 * U), tab);
            Put(dc, kind, new Point(box.X + 10 * U, box.Y + 4 * U));
            if (f.Guard.Length > 0)
            {
                var guard = Text($"[{f.Guard}]", 22 * U, CardText, SemiBold, area.Width * 0.6, 1);
                Put(dc, guard, new Point(box.X + tabW + 12 * U, box.Y + 4 * U));
            }
            dc.Pop();
            foreach (int e in f.Elses)
            {
                double ge = Done(RowAt(e), 0.5);
                if (ge <= 0) continue;
                double y = lifeTop + 30 * U + tops[e] + 6 * U;
                dc.DrawLine(new Pen(framePen, 2 * U) { DashStyle = new DashStyle(new[] { 4.0, 3.0 }, 0) }, new Point(box.X, y), new Point(box.X + box.Width * ge, y));
                if (plan.Rows[e].Text.Length > 0)
                {
                    var guard = Text($"[{plan.Rows[e].Text}]", 22 * U, CardText, SemiBold, area.Width * 0.6, 1);
                    dc.PushOpacity(ge);
                    Put(dc, guard, new Point(box.X + 12 * U, y + 4 * U));
                    dc.Pop();
                }
            }
        }

        // Participants: each box traced and named, then its lifeline drawn down.
        for (int p = 0; p < n; p++)
        {
            var who = plan.Participants[p];
            double g = Done(PersonAt(p), Sequences.ParticipantSeconds);
            if (g <= 0) continue;
            var name = Text(who.Title, 26 * U, who.Actor ? CardText : Brushes.White, Bold, col - 30 * U, 2);
            double x = X(p);
            if (who.Actor)
            {
                // A stick figure, drawn head first, with the name under it.
                var ink = new Pen(CardText, 3.5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                // Standing on the same line as the boxes' bottoms, the name under the feet.
                double headR = 13 * U, top = lifeTop - (headR * 2 + 30 * U + 22 * U + 8 * U + name.Height), neck = top + headR * 2, hip = neck + 30 * U;
                dc.PushOpacity(Math.Clamp(g * 1.5, 0, 1));
                dc.DrawEllipse(null, ink, new Point(x, top + headR), headR, headR);
                dc.DrawLine(ink, new Point(x, neck), new Point(x, hip));
                dc.DrawLine(ink, new Point(x - 22 * U, neck + 12 * U), new Point(x + 22 * U, neck + 12 * U));
                dc.DrawLine(ink, new Point(x, hip), new Point(x - 18 * U, hip + 22 * U));
                dc.DrawLine(ink, new Point(x, hip), new Point(x + 18 * U, hip + 22 * U));
                dc.Pop();
                Reveal(dc, name, new Point(x - name.Width / 2, hip + 22 * U + 4 * U), Math.Clamp((g - 0.4) / 0.6, 0, 1));
            }
            else
            {
                double w = Math.Min(col - 24 * U, Math.Max(name.Width + 40 * U, 140 * U)), h = 64 * U;
                var box = new Rect(x - w / 2, lifeTop - h, w, h);
                // A lifeline's head is a plain rectangle in UML (rounded corners are for states and actions).
                var shape = new RectangleGeometry(box);
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(255 * VideoPlan.Ease(g)), NodeBack.R, NodeBack.G, NodeBack.B)), null, shape);
                Trace(dc, shape, accent, 2.5 * U, g);
                Reveal(dc, name, new Point(x - name.Width / 2, box.Y + (h - name.Height) / 2), Math.Clamp((g - 0.5) / 0.5, 0, 1));
            }
            double line = Done(PersonAt(p) + Sequences.ParticipantSeconds * 0.6, 0.6);
            if (line > 0) dc.DrawLine(lifePen, new Point(x, lifeTop + 4 * U), new Point(x, lifeTop + 4 * U + (lifeBottom - lifeTop) * line));
        }

        // Busy bars, growing down as the rows are drawn.
        bool Busy(int p, int r) => plan.Activations.Any(a => a.Participant == p && a.First <= r && r <= a.Last && a.First <= reached);
        foreach (var a in plan.Activations.OrderBy(a => a.Depth))
        {
            if (a.First > reached) continue;
            bool self = a.First == a.Last && plan.Rows[a.First] is { From: var f, To: var t } && f == t;
            double top = self ? Y(a.First) - rowH * 0.25 - 4 * U
                : plan.Rows[a.First].Kind == SequenceRowKind.Else ? lifeTop + 30 * U + tops[a.First] + 6 * U   // from the "else" line
                : Y(a.First) - 6 * U;
            double bottom = self ? Y(a.First) + rowH * 0.25 + 8 * U : Y(Math.Min(a.Last, reached)) + 6 * U;
            var bar = new Rect(X(a.Participant) - 9 * U + a.Depth * 9 * U, top, 18 * U, Math.Max(4 * U, bottom - top));
            dc.DrawRectangle(barBack, new Pen(barEdge, 2 * U), bar);
        }

        // Messages and notes, each in its turn.
        for (int r = 0; r < rowCount; r++)
        {
            var row = plan.Rows[r];
            if (!SequencePlan.Event(row)) continue;
            double g = VideoPlan.Ease(Done(RowAt(r), Sequences.MessageSeconds));
            if (g <= 0) continue;
            double y = Y(r);
            if (row.Kind == SequenceRowKind.Note)
            {
                var words = Text(row.Text, 24 * U, new SolidColorBrush(Color.FromRgb(0x1F, 0x29, 0x37)), Regular, col * 1.6, 2);
                double w = words.Width + 34 * U, h = words.Height + 14 * U;
                double left = row.Side switch
                {
                    -1 => X(row.From) - 18 * U - w,
                    1 => X(row.To) + 18 * U,
                    _ => (X(row.From) + X(row.To)) / 2 - Math.Max(w, X(row.To) - X(row.From) + 120 * U) / 2,
                };
                if (row.Side == 0) w = Math.Max(w, X(row.To) - X(row.From) + 120 * U);
                var box = new Rect(left, y - h / 2, w, h);
                double fold = 14 * U;
                var shape = new StreamGeometry();
                using (var c = shape.Open())
                {
                    c.BeginFigure(box.TopLeft, true, true);
                    c.LineTo(new Point(box.Right - fold, box.Top), true, true);
                    c.LineTo(new Point(box.Right, box.Top + fold), true, true);
                    c.LineTo(box.BottomRight, true, true);
                    c.LineTo(box.BottomLeft, true, true);
                }
                dc.PushOpacity(g);
                dc.DrawGeometry(new SolidColorBrush(NodeNote), null, shape);
                dc.Pop();
                Reveal(dc, words, new Point(box.X + (box.Width - words.Width) / 2, box.Y + (box.Height - words.Height) / 2), Math.Clamp((g - 0.3) / 0.7, 0, 1));
                continue;
            }
            bool reply = row.Kind == SequenceRowKind.Reply;
            var pen = new Pen(lineBrush, 2.5 * U)
            {
                DashStyle = reply ? new DashStyle(new[] { 3.0, 2.4 }, 0) : DashStyles.Solid,
                StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, LineJoin = PenLineJoin.Round,
            };
            var label = Text(row.Text, 24 * U, CardText, SemiBold, Math.Max(col * 1.8, 200 * U), 1);
            double head = 16 * U;
            if (row.From == row.To)
            {
                // To itself: out to the right, down, and back into its own bar.
                double x0 = X(row.From) + (Busy(row.From, r) ? 9 * U : 0), x1 = x0 + 56 * U;
                y -= rowH * 0.25;
                double y1 = y + rowH * 0.5;
                int depth = plan.Activations.FirstOrDefault(a => a.Participant == row.From && a.First == r && a.Last == r)?.Depth ?? 0;
                var path = new List<Point> { new(x0, y), new(x1, y), new(x1, y1), new(X(row.From) + depth * 9 * U + 9 * U, y1) };
                var shown = Along(path, g);
                var geo = new StreamGeometry();
                using (var c = geo.Open())
                {
                    c.BeginFigure(shown[0], false, false);
                    foreach (var q in shown.Skip(1)) c.LineTo(q, true, true);
                }
                dc.DrawGeometry(null, pen, geo);
                if (g >= 1) MessageHead(dc, lineBrush, path[^1], new Vector(-1, 0), head, row.Kind);
                else if (_tips is { } tipsHere) tipsHere.Add(shown[^1]);
                else if (!_poster) dc.DrawEllipse(lineBrush, null, shown[^1], 4.5 * U, 4.5 * U);
                Tagged(dc, label, new Point(x1 + 16 * U, (y + y1) / 2 - label.Height / 2), Math.Clamp((g - 0.3) / 0.7, 0, 1), tagBack);
                continue;
            }
            double dir = Math.Sign(X(row.To) - X(row.From));
            double from = X(row.From) + dir * (Busy(row.From, r) ? 9 * U : 0);
            double to = X(row.To) - dir * (Busy(row.To, r) ? 9 * U : 0);
            double end = from + (to - from) * g;
            dc.DrawLine(pen, new Point(from, y), new Point(g >= 1 && row.Kind == SequenceRowKind.Call ? to - dir * head * 0.8 : end, y));
            if (g >= 1) MessageHead(dc, lineBrush, new Point(to, y), new Vector(dir, 0), head, row.Kind);
            else if (_tips is { } tipsThere) tipsThere.Add(new Point(end, y));
            else if (!_poster) dc.DrawEllipse(lineBrush, null, new Point(end, y), 4.5 * U, 4.5 * U);
            if (row.Text.Length > 0)
                Tagged(dc, label, new Point((from + to) / 2 - label.Width / 2, y - label.Height - 7 * U), Math.Clamp((g - 0.3) / 0.7, 0, 1), tagBack);
        }
        dc.Pop();
    }

    /// <summary>A message's head: filled for a call, open for a reply or a message sent without waiting.</summary>
    private void MessageHead(DrawingContext dc, Brush brush, Point tip, Vector way, double size, SequenceRowKind kind)
    {
        var side = new Vector(-way.Y, way.X);
        var geo = new StreamGeometry();
        bool filled = kind == SequenceRowKind.Call;
        using (var c = geo.Open())
        {
            c.BeginFigure(tip - way * size + side * size * 0.5, filled, filled);
            c.LineTo(tip, true, true);
            c.LineTo(tip - way * size - side * size * 0.5, true, true);
        }
        dc.DrawGeometry(filled ? brush : null, new Pen(brush, 2.5 * U) { LineJoin = PenLineJoin.Miter }, geo);
    }

    /// <summary>A message's words on a dark tag, so that lifelines and bars behind them do not cross them.</summary>
    private void Tagged(DrawingContext dc, FormattedText t, Point at, double share, Brush back)
    {
        if (share <= 0) return;
        var tag = new Rect(at.X - 8 * U, at.Y - 2 * U, t.Width + 16 * U, t.Height + 4 * U);
        dc.PushOpacity(Math.Min(1, share * 3));
        dc.DrawRoundedRectangle(back, null, tag, 6 * U, 6 * U);
        dc.Pop();
        Reveal(dc, t, at, share);
    }

    /// <summary>Words written in from left to right: the first <paramref name="share"/> of them.</summary>
    private void Reveal(DrawingContext dc, FormattedText t, Point at, double share)
    {
        if (share <= 0) return;
        if (share >= 1 || _poster)
        {
            Put(dc, t, at);
            return;
        }
        _tips?.Add(new Point(at.X + t.Width * share, at.Y + t.Height * (0.6 + 0.12 * Math.Sin(t.Width * share / (7 * U)))));
        dc.PushClip(new RectangleGeometry(new Rect(at.X - 2 * U, at.Y - 6 * U, t.Width * share + 2 * U, t.Height + 12 * U)));
        Put(dc, t, at);
        dc.Pop();
    }
}
